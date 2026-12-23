"""Vietnamese and English speech on this PC, with voices cloned only from people who agreed.

python -m launcher.voice status
python -m launcher.voice voices
python -m launcher.voice try "Ngọc Huyền"
python -m launcher.voice read --voice "Ngọc Huyền" --check vi --out loi-doc.wav < loi-doc.txt
python -m launcher.voice enroll giong-toi --sample mau.wav --owner "Họ tên" --self
python -m launcher.voice forget giong-toi
"""

import argparse
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
from collections.abc import Iterator
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

from launcher.setup_voice import HOME, MODELS, PYTHON

WORKER = Path(__file__).with_name("voice_worker.py")
WORDS = Path(__file__).with_name("voice_words.json")
VOICES = HOME / "voices"
FFMPEG = HOME / "ffmpeg/ffmpeg.exe"
FFPROBE = HOME / "ffmpeg/ffprobe.exe"
DEFAULT = "Ngọc Huyền"
# Trong 12 giọng đã đo, giọng này đọc tiếng Anh rõ nhất: máy nghe lại lệch 3% số từ, Ngọc Huyền lệch 13%.
ENGLISH = "Adam"
# Thư mục ngoài của dự án: mọi bản làm việc dùng chung, không lẫn vào Git.
OUTPUT = Path(__file__).resolve().parents[2] / "Video"
TRIAL = "Xin chào, đây là giọng đọc của X-Enterprise. Hello, this voice also reads English."
# Đo được 702 MiB lúc chạy; phần dư dành cho Windows và ứng dụng đang mở.
NEED_VRAM = 2000
# Whisper giữ tới 4,8 GB khi tính mốc từng từ.
NEED_LISTEN = 5000
# Whisper cũng nghe nhầm, nên chỉ đọc lại khi sai quá một phần tám số từ.
MOST_ERRORS = 0.125
ATTEMPTS = 3
SAMPLE_SECONDS = (3.0, 60.0)
MOST_TEXT = 20_000
MARK = "Giọng đọc do AI tạo (VieNeu-TTS v3 Turbo)"


class VoiceError(RuntimeError):
    """A problem already written for the user."""


# ---- Máy ----


def free_vram() -> int | None:
    """Free NVIDIA memory in MiB, or None when there is no usable card."""
    tool = shutil.which("nvidia-smi")
    if not tool:
        return None
    try:
        found = subprocess.run(  # noqa: S603 - fixed query of the installed driver
            [tool, "--query-gpu=memory.free", "--format=csv,noheader,nounits"],
            capture_output=True,
            text=True,
            timeout=15,
        )
        return max((int(line) for line in found.stdout.splitlines() if line.strip().isdigit()), default=None)
    except (OSError, subprocess.TimeoutExpired):
        return None


def choose(device: str, need: int = NEED_VRAM) -> tuple[str, str]:
    """Pick GPU or CPU, with a reason the user can act on."""
    if device == "cpu":
        return "cpu", "Bạn đã chọn CPU."
    free = free_vram()
    if free is not None and free >= need:
        return "gpu", f"GPU còn trống {free} MiB."
    why = (
        "Không thấy GPU NVIDIA."
        if free is None
        else f"GPU chỉ còn trống {free} MiB, cần {need} MiB. Có thể Qwen đang chiếm."
    )
    if device == "gpu":
        raise VoiceError(why)
    return "cpu", why + " Chuyển sang CPU."


def installed() -> bool:
    pinned = json.loads(MODELS.read_text(encoding="utf-8"))
    refs = (HOME / "models/hub" / f"models--{repo.replace('/', '--')}" / "refs/main" for repo in pinned)
    return PYTHON.is_file() and FFMPEG.is_file() and all(ref.is_file() for ref in refs)


def require() -> None:
    if not installed():
        raise VoiceError("Chưa cài giọng đọc. Chạy: python launcher/setup_voice.py")


# ---- Giọng ----


def presets() -> list[dict[str, str]]:
    """Built-in voices, read from the installed package without loading the model."""
    path = HOME / "venv/Lib/site-packages/vieneu/assets/voices_v3_turbo.json"
    data = json.loads(path.read_text(encoding="utf-8"))["presets"]
    # Giọng mặc định đứng đầu, vì ứng dụng chọn giọng đầu tiên khi người dùng chưa chọn.
    ordered = sorted(
        data.items(),
        key=lambda item: (item[0] != DEFAULT, item[1].get("featured") is None, item[1].get("featured") or 0),
    )
    return [
        {
            "id": name,
            "about": voice.get("description", "")
            + (" · Rõ nhất khi đọc tiếng Anh" if name == ENGLISH else ""),
        }
        for name, voice in ordered
    ]


def profiles() -> list[dict[str, Any]]:
    found = []
    for path in sorted(VOICES.glob("*/profile.json")):
        try:
            found.append(json.loads(path.read_text(encoding="utf-8")))
        except (OSError, ValueError):
            print(f"Bỏ qua hồ sơ giọng hỏng: {path.parent.name}", file=sys.stderr)
    return found


def digest(path: Path) -> str:
    return hashlib.sha256(path.read_bytes()).hexdigest()


def profile_folder(name: str) -> Path:
    # Tên thành thư mục, nên chỉ nhận chữ thường, số và gạch nối.
    if not re.fullmatch(r"[a-z0-9]+(-[a-z0-9]+)*", name) or len(name) > 40:
        raise VoiceError("Mã giọng chỉ gồm chữ thường không dấu, số và dấu gạch nối, ví dụ giong-toi.")
    return VOICES / name


def ffmpeg(*args: str | Path) -> str:
    try:
        done = subprocess.run(  # noqa: S603 - pinned local binary, arguments never reach a shell
            [FFMPEG, "-hide_banner", "-nostdin", "-y", *args],
            capture_output=True,
            text=True,
            encoding="utf-8",
            errors="replace",
            timeout=600,
        )
    except subprocess.TimeoutExpired:
        raise VoiceError("FFmpeg chạy quá 10 phút nên đã dừng. Kiểm lại tệp âm thanh.") from None
    if done.returncode:
        raise VoiceError(
            "FFmpeg không xử lý được âm thanh: " + (done.stderr.strip().splitlines() or ["không rõ"])[-1]
        )
    return done.stderr


def seconds(path: Path) -> float:
    try:
        done = subprocess.run(  # noqa: S603 - pinned local binary
            [FFPROBE, "-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path],
            capture_output=True,
            text=True,
            timeout=60,
        )
        return float(done.stdout)
    except (ValueError, subprocess.TimeoutExpired):
        raise VoiceError(f"Không đọc được âm thanh trong {path.name}.") from None


def enroll(name: str, sample: Path, owner: str, consent: Path | None) -> dict[str, Any]:
    """Save a cloning profile. `consent` is None only when the owner is the person at the keyboard."""
    require()
    folder = profile_folder(name)
    owner = " ".join(owner.split())
    if not owner:
        raise VoiceError("Cần ghi tên chủ giọng.")
    if folder.exists():
        raise VoiceError(f"Đã có giọng {name}. Xoá bằng lệnh forget trước khi tạo lại.")
    if not sample.is_file():
        raise VoiceError(f"Không thấy tệp mẫu {sample}.")
    if consent is not None and (not consent.is_file() or not consent.stat().st_size):
        raise VoiceError("Tệp đồng ý không tồn tại hoặc trống.")
    length = seconds(sample)
    low, high = SAMPLE_SECONDS
    if not low <= length <= high:
        raise VoiceError(
            f"Mẫu dài {length:.1f} giây. Cần từ {low:.0f} đến {high:.0f} giây, một người nói, ít tiếng ồn."
        )
    volume = re.search(
        r"mean_volume: (-?[\d.]+|-inf) dB", ffmpeg("-i", sample, "-af", "volumedetect", "-f", "null", "-")
    )
    if not volume or float(volume[1]) < -50:
        raise VoiceError("Mẫu gần như im lặng. Thu lại gần micro hơn.")
    VOICES.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=VOICES, prefix=".tao-") as made:
        temp = Path(made) / name
        temp.mkdir()
        # Model chỉ dùng 8 giây đầu sau khi bỏ khoảng lặng, nên không giữ phần thừa của giọng người thật.
        trim = "silenceremove=start_periods=1:start_threshold=-45dB,atrim=duration=8.5"
        ffmpeg(
            "-i",
            sample,
            "-vn",
            "-map_metadata",
            "-1",
            "-af",
            trim,
            "-ac",
            "1",
            "-ar",
            "48000",
            temp / "sample.wav",
        )
        proof: dict[str, str] = {"kind": "self"}
        if consent is not None:
            proof = {"kind": "file", "name": "consent" + consent.suffix.lower(), "sha256": digest(consent)}
            shutil.copyfile(consent, temp / proof["name"])
        profile = {
            "id": name,
            "owner": owner,
            "consent": proof,
            "sample_sha256": digest(temp / "sample.wav"),
            "created": datetime.now(UTC).isoformat(timespec="seconds"),
        }
        (temp / "profile.json").write_text(
            json.dumps(profile, ensure_ascii=False, indent=2), encoding="utf-8"
        )
        temp.rename(folder)
    return profile


def forget(name: str) -> None:
    """Withdraw consent: remove the sample, the proof and the profile."""
    folder = profile_folder(name)
    if not (folder / "profile.json").is_file():
        raise VoiceError(f"Không có giọng {name}.")
    shutil.rmtree(folder)


def speaker(name: str) -> dict[str, str]:
    """Turn a voice name into what the worker needs. A changed sample is refused."""
    if name in {voice["id"] for voice in presets()}:
        return {"voice": name}
    folder = profile_folder(name)
    if not (folder / "profile.json").is_file():
        raise VoiceError(f"Không có giọng “{name}”. Xem danh sách bằng lệnh voices.")
    profile = json.loads((folder / "profile.json").read_text(encoding="utf-8"))
    if digest(folder / "sample.wav") != profile["sample_sha256"]:
        raise VoiceError(f"Mẫu của giọng {name} đã bị thay sau khi chủ giọng đồng ý. Xoá và tạo lại.")
    return {"sample": str(folder / "sample.wav")}


# ---- Đọc ----


def sentences(text: str) -> list[str]:
    """Split into sentences. “TP. Hồ Chí Minh”, “Q. 7” and decimals stay whole."""
    found = []
    for line in text.splitlines():
        for part in re.split(
            r"(?<![\s.(][A-ZĐ]\.)(?<!\bTP\.)(?<!\bTS\.)(?<!\bKS\.)(?<!\bMr\.)(?<!\bDr\.)(?<=[.!?…])\s+",
            " " + line,
        ):
            if re.search(r"\w", part):
                found.append(" ".join(part.split()))
    return found


def words() -> dict[str, str]:
    """How to say abbreviations of this trade. The user's own file wins over the shipped one."""
    table: dict[str, str] = {}
    for path in (WORDS, HOME / "words.json"):
        if path.is_file():
            table |= json.loads(path.read_text(encoding="utf-8"))
    return table


def worker(task: str, device: str, jobs: list[dict[str, Any]]) -> Iterator[dict[str, Any]]:
    env = {
        key: value
        for key, value in os.environ.items()
        if not key.upper().startswith(("XMCP_", "HF_", "PYTHON"))
    }
    env |= {"HF_HOME": str(HOME / "models"), "HF_HUB_OFFLINE": "1", "HF_HUB_DISABLE_TELEMETRY": "1"}
    request = {"task": task, "device": device, "jobs": jobs, "words": words()}
    with tempfile.TemporaryFile() as log:
        process = subprocess.Popen(  # noqa: S603 - private runtime and a script from this repository
            [PYTHON, "-I", "-X", "utf8", WORKER],
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=log,
            env=env,
            cwd=HOME,
        )
        try:
            assert process.stdin and process.stdout  # noqa: S101 - both are pipes
            process.stdin.write(json.dumps(request, ensure_ascii=False).encode())
            process.stdin.close()
            for raw in process.stdout:
                line = json.loads(raw)
                if "error" in line:
                    raise VoiceError(line["error"])
                yield line
            if process.wait():
                log.seek(0)
                raise VoiceError(
                    "Bộ đọc dừng đột ngột: " + log.read()[-400:].decode("utf-8", "replace").strip()
                )
        finally:
            if process.poll() is None:
                process.kill()
            process.wait()


def perform(
    task: str, jobs: list[dict[str, Any]], device: str = "auto", need: int = NEED_VRAM
) -> Iterator[dict[str, Any]]:
    """Run jobs on the best device. A GPU that fills up midway hands the rest to the CPU."""
    chosen, reason = choose(device, need)
    yield {"device": chosen, "reason": reason}
    left = list(jobs)
    try:
        for line in worker(task, chosen, left):
            if "id" in line:
                left = [job for job in left if job["id"] != line["id"]]
            yield line
    except VoiceError as problem:
        if chosen != "gpu" or device == "gpu" or "out of memory" not in str(problem).lower():
            raise
        yield {"device": "cpu", "reason": "GPU hết bộ nhớ giữa chừng. Làm tiếp bằng CPU."}
        yield from worker(task, "cpu", left)


def speak(jobs: list[dict[str, Any]], device: str = "auto") -> Iterator[dict[str, Any]]:
    """Read jobs of {id, voice, sentences, out, seed}."""
    require()
    known = {name: speaker(name) for name in {job["voice"] for job in jobs}}
    ready = [
        {key: value for key, value in job.items() if key != "voice"} | known[job["voice"]] for job in jobs
    ]
    yield from perform("read", ready, device)


def narrate(jobs: list[dict[str, Any]], lang: str, device: str = "auto") -> Iterator[dict[str, Any]]:
    """Read, listen back with Whisper, and read again whatever came out wrong. Ends with {"checked": …}."""
    best: dict[str, dict[str, Any]] = {}
    waiting = jobs
    for attempt in range(ATTEMPTS):
        takes = [
            {
                **job,
                "lang": lang,
                "seed": job.get("seed", 7) + attempt,
                "out": f"{Path(job['out']).with_suffix('')}-{attempt}.wav",
            }
            for job in waiting
        ]
        made = {}
        for line in speak(takes, device):
            if "id" in line:
                made[line["id"]] = line
            yield line
        listening = [
            {
                "id": job["id"],
                "wav": made[job["id"]]["out"],
                # Thẻ sắc thái như [cười] được diễn, không được đọc, nên không có trong phụ đề.
                "text": re.sub(r"\[[^\]]*\]", " ", " ".join(job["sentences"])),
                "lang": lang,
            }
            for job in waiting
        ]
        for line in perform("listen", listening, device, NEED_LISTEN):
            if "id" in line:
                take = made[line["id"]] | {key: line[key] for key in ("heard", "errors", "words")}
                if line["id"] not in best or take["errors"] < best[line["id"]]["errors"]:
                    best[line["id"]] = take
            yield line
        waiting = [job for job in jobs if best[job["id"]]["errors"] > MOST_ERRORS]
        if not waiting:
            break
    for job in jobs:
        shutil.copyfile(best[job["id"]]["out"], job["out"])
        best[job["id"]]["out"] = job["out"]
    yield {"checked": best}


def writable(folder: Path) -> None:
    """Try the target before minutes of work. Windows can refuse personal folders such as Videos."""
    try:
        folder.mkdir(parents=True, exist_ok=True)
        with tempfile.TemporaryFile(dir=folder):
            pass
    except OSError as problem:
        raise VoiceError(
            f"Không ghi được vào {folder}. Windows có thể đang bảo vệ thư mục này. Chọn thư mục khác."
        ) from problem


def publish(raw: Path, out: Path, voice: str, marks: list[dict[str, Any]]) -> None:
    """Level the loudness, mark the file as AI speech, and keep a machine-readable record beside it."""
    codec = {
        ".wav": ["-c:a", "pcm_s16le"],
        ".mp3": ["-c:a", "libmp3lame", "-b:a", "192k"],
        ".m4a": ["-c:a", "aac", "-b:a", "192k"],
    }
    if out.suffix.lower() not in codec:
        raise VoiceError("Tệp ra phải là .wav, .mp3 hoặc .m4a.")
    ffmpeg(
        "-i",
        raw,
        "-af",
        "loudnorm=I=-16:TP=-1.5:LRA=11",
        "-ar",
        "48000",
        *codec[out.suffix.lower()],
        "-metadata",
        f"comment={MARK}",
        out,
    )
    pinned = json.loads(MODELS.read_text(encoding="utf-8"))
    record = {
        "ai_generated": True,
        "tool": MARK,
        "models": {repo: model["revision"] for repo, model in pinned.items()},
        "voice": voice,
        "created": datetime.now(UTC).isoformat(timespec="seconds"),
        "audio_sha256": digest(out),
        "sentences": marks,
    }
    out.with_name(out.name + ".json").write_text(
        json.dumps(record, ensure_ascii=False, indent=2), encoding="utf-8"
    )


def read(
    text: str, voice: str, out: Path, device: str = "auto", seed: int = 7, check: str | None = None
) -> Iterator[dict[str, Any]]:
    """Read text into one file. `check` names the language to listen back in."""
    if len(text) > MOST_TEXT:
        raise VoiceError(f"Văn bản dài {len(text)} ký tự, tối đa {MOST_TEXT}. Chia thành nhiều tệp.")
    parts = sentences(text)
    if not parts:
        raise VoiceError("Chưa có nội dung để đọc.")
    writable(out.parent)
    with tempfile.TemporaryDirectory(prefix="xmcp-giong-") as folder:
        raw = Path(folder) / "doc.wav"
        jobs = [{"id": "doc", "voice": voice, "sentences": parts, "out": str(raw), "seed": seed}]
        take: dict[str, Any] = {}
        # Nghe lại là bước không đo được dọc đường, nên dành sẵn phần cuối thanh tiến độ cho nó.
        share = 0.7 if check else 1.0
        for line in narrate(jobs, check, device) if check else speak(jobs, device):
            if "said" in line:
                note = f"Đọc câu {line['said']}/{line['of']}"
                yield {"progress": round(share * line["said"] / line["of"], 3), "note": note}
            elif "checked" in line:
                take = line["checked"]["doc"]
            elif "id" in line:
                take = take or line
                if check and "heard" not in line:
                    yield {"progress": share, "note": "Nghe lại để kiểm"}
            else:
                yield line
        publish(raw, out, voice, take["sentences"])
        measured = {key: take[key] for key in ("duration", "errors", "heard") if key in take}
        yield {"file": str(out), **measured}


def trial(name: str, device: str = "auto") -> Iterator[dict[str, Any]]:
    """A short sample of a voice, made once. A cloned voice keeps it in its own folder, so forget removes it."""
    known = speaker(name)
    folder = Path(known["sample"]).parent if "sample" in known else HOME / "thu"
    made = folder / f"nghe-thu-{hashlib.sha256(name.encode()).hexdigest()[:12]}.mp3"
    if made.is_file():
        yield {"file": str(made)}
    else:
        yield from read(TRIAL, name, made, device)


# ---- Dòng lệnh ----


def show(line: dict[str, Any]) -> None:
    if "reason" in line:
        print(f"Chạy bằng {line['device'].upper()}. {line['reason']}", file=sys.stderr)
    elif "ready" in line:
        print(f"Nạp model xong sau {line['seconds']} giây.", file=sys.stderr)
    elif "progress" in line:
        print(f"{line['progress']:4.0%} {line['note']}", file=sys.stderr)
    elif "file" in line:
        length = f" · {line['duration']} giây âm thanh" if "duration" in line else ""
        checked = f" · nghe lại sai {line['errors']:.0%} số từ" if "errors" in line else ""
        print(f"{line['file']}{length}{checked}")


def main() -> None:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("--json", action="store_true", help="mỗi dòng kết quả là một JSON, dành cho Explorer")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("status")
    commands.add_parser("voices")
    commands.add_parser("try").add_argument("id")
    reading = commands.add_parser("read")
    reading.add_argument("--voice", default=DEFAULT)
    reading.add_argument("--out", type=Path, required=True)
    reading.add_argument("--device", choices=["auto", "gpu", "cpu"], default="auto")
    reading.add_argument("--seed", type=int, default=7)
    reading.add_argument(
        "--check", choices=["vi", "en"], help="nghe lại bằng Whisper theo ngôn ngữ này, sai nhiều thì đọc lại"
    )
    enrolling = commands.add_parser("enroll")
    enrolling.add_argument("id")
    enrolling.add_argument("--sample", type=Path, required=True)
    enrolling.add_argument("--owner", required=True)
    agreed = enrolling.add_mutually_exclusive_group(required=True)
    agreed.add_argument(
        "--self", action="store_true", dest="mine", help="tôi là chủ giọng và đồng ý nhân bản"
    )
    agreed.add_argument("--consent", type=Path, help="tệp ghi âm hoặc văn bản đồng ý của chủ giọng")
    commands.add_parser("forget").add_argument("id")
    args = parser.parse_args()

    def emit(line: dict[str, Any], text: str | None = None) -> None:
        if args.json:
            print(json.dumps(line, ensure_ascii=False), flush=True)
        elif text is None:
            show(line)
        else:
            print(text)

    try:
        if args.command == "status":
            device, reason = choose("auto")
            ready = installed()
            emit(
                {"installed": ready, "device": device, "reason": reason, "folder": str(OUTPUT)},
                f"{'Đã cài' if ready else 'Chưa cài'} · {reason}",
            )
        elif args.command == "voices":
            require()
            for profile in profiles():
                emit(
                    {"id": profile["id"], "about": f"Nhân bản · {profile['owner']}", "cloned": True},
                    f"{profile['id']} — nhân bản, {profile['owner']}",
                )
            for voice in presets():
                emit({**voice, "cloned": False}, f"{voice['id']} — {voice['about']}")
        elif args.command == "try":
            require()
            for line in trial(args.id):
                emit(line)
        elif args.command == "read":
            for line in read(
                sys.stdin.buffer.read().decode("utf-8-sig"),
                args.voice,
                args.out.resolve(),
                args.device,
                args.seed,
                args.check,
            ):
                emit(line)
        elif args.command == "enroll":
            made = enroll(args.id, args.sample, args.owner, args.consent)
            emit(made, f"Đã tạo giọng {made['id']} của {made['owner']}.")
        else:
            forget(args.id)
            emit({"forgotten": args.id}, f"Đã xoá mẫu và hồ sơ của giọng {args.id}.")
    except (VoiceError, UnicodeDecodeError) as problem:
        text = "Văn bản phải là UTF-8." if isinstance(problem, UnicodeDecodeError) else str(problem)
        if args.json:
            print(json.dumps({"error": text}, ensure_ascii=False), flush=True)
            raise SystemExit(1) from None
        raise SystemExit(text) from None


if __name__ == "__main__":
    main()
