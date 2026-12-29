"""Vietnamese and English speech on this PC, with voices cloned only from people who agreed.

python -m launcher.voice status
python -m launcher.voice voices
python -m launcher.voice try "Ngọc Huyền"
python -m launcher.voice read --voice "Ngọc Huyền" --check vi --out loi-doc.wav < loi-doc.txt
python -m launcher.voice enroll giong-toi --sample mau.wav --owner "Họ tên" --self
python -m launcher.voice forget giong-toi
python -m launcher.voice words
python -m launcher.voice teach --word AHU --say "a hát u"
python -m launcher.voice unteach --word AHU
"""

import argparse
import contextlib
import hashlib
import json
import os
import re
import shutil
import subprocess
import sys
import tempfile
import time
import unicodedata
import wave
from collections.abc import Iterator
from datetime import UTC, datetime
from pathlib import Path
from typing import Any

from launcher.setup_voice import HOME, INSTALLED, MODELS, PYTHON, ffmpeg_ready, lock_id, matches, snapshot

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
# Văn bản dài được đọc và nghe lại theo từng đoạn chừng này ký tự, dưới một phút mỗi đoạn.
PASSAGE = 700
# Cùng khoảng nghỉ giữa hai câu trong voice_worker.py.
PAUSE = 0.32
MARK = "Giọng đọc do AI tạo (VieNeu-TTS v3 Turbo)"
CODECS = {
    ".wav": ["-c:a", "pcm_s16le"],
    ".mp3": ["-c:a", "libmp3lame", "-b:a", "192k"],
    ".m4a": ["-c:a", "aac", "-b:a", "192k"],
}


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
    """Everything is present and is the version this source tree pins."""

    def says(path: Path, wanted: str) -> bool:
        return path.is_file() and path.read_text(encoding="ascii").strip() == wanted

    pinned = json.loads(MODELS.read_text(encoding="utf-8"))
    return (
        PYTHON.is_file()
        and ffmpeg_ready(FFMPEG.parent)
        and says(INSTALLED, lock_id())
        and all(
            says(snapshot(repo, model["revision"]).parents[1] / "refs/main", model["revision"])
            for repo, model in pinned.items()
        )
    )


def require() -> None:
    if not installed():
        raise VoiceError("Chưa cài giọng đọc, hoặc bản cài đã cũ. Chạy: python launcher/setup_voice.py")
    for repo, model in json.loads(MODELS.read_text(encoding="utf-8")).items():
        for name, file in model["files"].items():
            # Model kèm mã Python được chạy lúc nạp, nên kiểm lại ngay trước khi dùng chứ không chỉ lúc cài.
            path = snapshot(repo, model["revision"]) / name
            if path.suffix == ".py" and not matches(path, file["size"], file["hash"]):
                raise VoiceError(
                    f"Tệp mã {name} của model đã bị thay đổi. Chạy lại: python launcher/setup_voice.py"
                )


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


def profile_in(folder: Path) -> dict[str, Any]:
    """The profile kept in a folder. Anything but a complete one is a ValueError."""
    try:
        profile = json.loads((folder / "profile.json").read_text(encoding="utf-8"))
    except RecursionError:
        raise ValueError("lồng quá sâu") from None
    if (
        not isinstance(profile, dict)
        or profile.get("id") != folder.name
        or not all(isinstance(profile.get(key), str) for key in ("owner", "sample_sha256"))
    ):
        raise ValueError("thiếu thông tin")
    return profile


def profiles() -> list[dict[str, Any]]:
    found = []
    for path in sorted(VOICES.glob("*/profile.json")):
        # Thư mục có dấu chấm ở đầu là phần đang tạo dở hoặc đang xoá.
        if path.parent.name.startswith("."):
            continue
        try:
            found.append(profile_in(path.parent))
        except (OSError, ValueError):
            print(f"Bỏ qua hồ sơ giọng hỏng: {path.parent.name}", file=sys.stderr)
    return found


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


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
    # Làm trong thư mục tạm của hệ thống: bị dừng giữa chừng thì mẫu giọng người thật không nằm lại trong kho giọng.
    sweep()
    with tempfile.TemporaryDirectory(prefix="xmcp-mau-") as made:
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
        kept = seconds(temp / "sample.wav")
        if kept < low:
            raise VoiceError(
                f"Bỏ khoảng lặng ở đầu thì mẫu chỉ còn {kept:.1f} giây tiếng nói, cần ít nhất {low:.0f}. Thu lại."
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
        store(temp, folder)
    return profile


def store(made: Path, folder: Path) -> None:
    """Move a finished profile into the collection in one step, also from another drive."""
    VOICES.mkdir(parents=True, exist_ok=True)
    try:
        made.rename(folder)
    except OSError:
        # Thư mục tạm nằm ở ổ đĩa khác thì phải chép, rồi mới đổi tên trong cùng ổ.
        with tempfile.TemporaryDirectory(dir=VOICES, prefix=".tao-") as near:
            shutil.copytree(made, Path(near) / folder.name)
            (Path(near) / folder.name).rename(folder)


def sweep() -> None:
    """Remove half-made voices that a killed run left behind an hour ago or more. Never looks in the user's folders."""
    for left in [*VOICES.glob(".tao-*"), *Path(tempfile.gettempdir()).glob("xmcp-mau-*")]:
        with contextlib.suppress(OSError):
            if time.time() - left.stat().st_mtime > 3600:
                shutil.rmtree(left, ignore_errors=True)
    # Chủ giọng đã rút lại đồng ý, nên phần còn sót được xoá ngay lần đầu có thể.
    for left in VOICES.glob(".xoa-*"):
        shutil.rmtree(left, ignore_errors=True)


def forget(name: str) -> None:
    """Withdraw consent: remove the sample, the proof and the profile."""
    folder = profile_folder(name)
    sweep()
    if not folder.is_dir():
        raise VoiceError(f"Không có giọng {name}.")
    # Đổi tên cả thư mục trước: Windows từ chối khi có tệp đang mở, lúc đó chưa mất tệp nào.
    gone = VOICES / f".xoa-{name}-{time.time_ns()}"
    try:
        folder.rename(gone)
    except OSError as problem:
        raise VoiceError(
            f"Chưa xoá được giọng {name} vì có tệp đang phát hoặc đang mở. Dừng tiếng rồi xoá lại."
        ) from problem
    try:
        shutil.rmtree(gone)
    except OSError as problem:
        raise VoiceError(
            f"Giọng {name} đã được gỡ, nhưng chưa xoá hết tệp trong {gone}. "
            "Ứng dụng xoá tiếp ở lần tạo hoặc xoá giọng sau, hoặc bạn tự xoá thư mục đó."
        ) from problem


def speaker(name: str) -> dict[str, str]:
    """Turn a voice name into what the worker needs. A changed sample is refused."""
    if name in {voice["id"] for voice in presets()}:
        return {"voice": name}
    folder = profile_folder(name)
    if not (folder / "profile.json").is_file():
        raise VoiceError(f"Không có giọng “{name}”. Xem danh sách bằng lệnh voices.")
    try:
        profile, sample = profile_in(folder), digest(folder / "sample.wav")
    except (FileNotFoundError, ValueError) as problem:
        raise VoiceError(f"Hồ sơ của giọng {name} bị hỏng. Xoá và tạo lại.") from problem
    except OSError as problem:
        raise VoiceError(
            f"Chưa đọc được mẫu của giọng {name}. Tệp có thể đang bị khoá, thử lại."
        ) from problem
    if sample != profile["sample_sha256"]:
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


def own_words() -> dict[str, str]:
    """The user's part of the dictionary. A damaged file is reported, never silently ignored or replaced."""
    path = HOME / "words.json"
    if not path.is_file():
        return {}
    try:
        table = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError) as problem:
        raise VoiceError(f"Không đọc được từ điển riêng {path}: {problem}") from None
    if not isinstance(table, dict) or not all(
        word.strip() and isinstance(said, str) and said.strip() for word, said in table.items()
    ):
        raise VoiceError(f"Từ điển riêng {path} phải gồm các cặp “từ”: “cách đọc”, không để trống.")
    return table


def words() -> dict[str, str]:
    """How to say abbreviations of this trade. The user's own words win over the shipped ones."""
    return json.loads(WORDS.read_text(encoding="utf-8")) | own_words()


@contextlib.contextmanager
def dictionary_lock() -> Iterator[None]:
    # Khóa trên tệp cố định, vì words.json được thay nguyên tệp mỗi lần ghi.
    try:
        HOME.mkdir(parents=True, exist_ok=True)
        with (HOME / "words.lock").open("a+b") as lock:
            if sys.platform == "win32":
                import msvcrt

                lock.seek(0)
                msvcrt.locking(lock.fileno(), msvcrt.LK_LOCK, 1)
            else:
                import fcntl

                fcntl.flock(lock, fcntl.LOCK_EX)
            yield
    except OSError as problem:
        raise VoiceError(f"Không cập nhật được từ điển riêng: {problem}") from None


def keep_words(table: dict[str, str]) -> None:
    path = HOME / "words.json"
    # Ghi cạnh rồi mới thay, để mất điện giữa chừng không làm mất cả từ điển.
    with tempfile.NamedTemporaryFile(
        mode="w", encoding="utf-8", dir=HOME, suffix=".tam", delete_on_close=False
    ) as output:
        made = Path(output.name)
        output.write(json.dumps(table, ensure_ascii=False, indent=2) + "\n")
        output.close()
        made.replace(path)


def saying(text: str) -> str:
    """A reading as typed by the user, tidied."""
    text = " ".join(unicodedata.normalize("NFC", text).split())
    if len(text) > 120 or not text.isprintable() or not re.search(r"\w", text):
        raise VoiceError("Cách đọc phải có chữ và không dài quá 120 ký tự.")
    return text


def teach(word: str, say: str) -> dict[str, str]:
    """Remember how to say a word, for every voice and every video."""
    word = " ".join(unicodedata.normalize("NFC", word).split())
    # Dạy cách đọc cho riêng dấu câu thì mọi câu sau đó đều hỏng.
    if len(word) > 40 or not word.isprintable() or not re.search(r"[^\s.,;:!?…'\"()\[\]-]", word):
        raise VoiceError("Từ cần sửa phải có chữ, số hoặc ký hiệu và không dài quá 40 ký tự.")
    said = saying(say)
    with dictionary_lock():
        keep_words(own_words() | {word: said})
    return {"word": word, "say": said}


def unteach(word: str) -> None:
    with dictionary_lock():
        table = own_words()
        if table.pop(word, None) is None:
            raise VoiceError(f"Từ điển riêng không có “{word}”.")
        keep_words(table)


def worker(task: str, device: str, jobs: list[dict[str, Any]]) -> Iterator[dict[str, Any]]:
    env = {
        key: value
        for key, value in os.environ.items()
        if not key.upper().startswith(("XMCP_", "HF_", "PYTHON"))
    }
    env |= {"HF_HOME": str(HOME / "models"), "HF_HUB_OFFLINE": "1", "HF_HUB_DISABLE_TELEMETRY": "1"}
    request = {"task": task, "device": device, "jobs": jobs, "words": words()}
    with (
        tempfile.TemporaryFile() as log,
        tempfile.TemporaryDirectory(prefix="xmcp-ma-", ignore_cleanup_errors=True) as code,
    ):
        # transformers chạy bản sao của tệp mã đi kèm model, và chỉ chép khi chưa có bản sao.
        # Thư mục mới mỗi lượt buộc nó chép lại từ bản mà require() vừa kiểm mã băm.
        env["HF_MODULES_CACHE"] = code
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
            if process.stdout:
                process.stdout.close()


def perform(
    task: str, jobs: list[dict[str, Any]], device: str = "auto", need: int = NEED_VRAM
) -> Iterator[dict[str, Any]]:
    """Auto mode falls back to CPU if CUDA is unavailable or runs out of memory."""
    chosen, reason = choose(device, need)
    yield {"device": chosen, "reason": reason}
    left = list(jobs)
    try:
        for line in worker(task, chosen, left):
            if line.get("cuda_unavailable"):
                why = "PyTorch không dùng được CUDA. Kiểm tra driver NVIDIA."
                if device == "gpu" or chosen != "gpu":
                    raise VoiceError(why)
                break
            if "id" in line:
                left = [job for job in left if job["id"] != line["id"]]
            yield line
        else:
            return
    except VoiceError as problem:
        if chosen != "gpu" or device == "gpu" or "out of memory" not in str(problem).lower():
            raise
        why = "GPU hết bộ nhớ giữa chừng."
    yield {"device": "cpu", "reason": why + " Làm tiếp bằng CPU."}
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


def record_of(out: Path) -> Path:
    return out.with_name(out.name + ".json")


def fresh(out: Path, *beside: Path) -> dict[Path, str]:
    """Refuse to replace anything except files that an earlier run made and nobody has changed since."""
    record = record_of(out)
    known: dict[str, str] = {}
    previous: dict[Path, str] = {}
    with contextlib.suppress(OSError, ValueError, KeyError, TypeError):
        data = record.read_bytes()
        found = json.loads(data.decode("utf-8"))
        if found["ai_generated"] is True:
            # Windows coi BAI.mp4 và bai.mp4 là một tệp.
            known = {name.casefold(): sha for name, sha in dict(found["files"]).items()}
            if known:
                previous[record] = hashlib.sha256(data).hexdigest()
    for path in (record, out, *beside):
        try:
            if path != record and path.is_file() and known.get(path.name.casefold()) == digest(path):
                previous[path] = known[path.name.casefold()]
            ours = path in previous
        except OSError:
            ours = False
        if path.is_symlink() or (path.exists() and not ours):
            raise VoiceError(
                f"Đã có tệp {path.name} không phải do lần trước tạo ra, hoặc đã được sửa sau đó. "
                "Chọn tên khác, hoặc chuyển tệp đó đi."
            )
    return previous


def _publish(source: Path, target: Path) -> None:
    """Đặt tệp hoàn chỉnh vào chỗ trống, từ chối nếu tên vừa bị chiếm."""
    if os.name == "nt":
        source.rename(target)
    else:
        target.hardlink_to(source)


def _install(parts: dict[Path, Path], previous: dict[Path, str], stage: Path) -> None:
    old = stage / "old"
    old.mkdir()
    withdrawn = stage / "withdrawn"
    withdrawn.mkdir()
    backups: dict[Path, Path] = {}
    installed: dict[Path, tuple[os.stat_result, str]] = {}
    try:
        for target, part in parts.items():
            fingerprint = part.stat(), digest(part)
            if target in previous:
                backup = old / target.name
                target.replace(backup)
                backups[target] = backup
                # Kiểm chính tệp vừa chuyển để bắt cả chỉnh sửa sau lần kiểm trước.
                if backup.is_symlink() or digest(backup) != previous[target]:
                    raise VoiceError(f"Tệp {target.name} vừa thay đổi. Chọn tên khác.")
            _publish(part, target)
            installed[target] = fingerprint
    except BaseException as problem:
        blocked = target
        failed = False
        for target in reversed(parts):
            try:
                if target in installed:
                    removed = withdrawn / target.name
                    target.rename(removed)
                    identity, expected = installed[target]
                    if not os.path.samestat(identity, removed.lstat()) or digest(removed) != expected:
                        _publish(removed, target)
                    removed.unlink(missing_ok=True)
                if target in backups:
                    _publish(backups[target], target)
                    backups[target].unlink(missing_ok=True)
            except OSError:
                failed = True
        if failed:
            raise VoiceError(f"Không phục hồi được toàn bộ tệp. Giữ bản cứu tại {stage}.") from problem
        if isinstance(problem, OSError):
            raise VoiceError(
                f"Không ghi được {blocked.name}. Tệp có thể đang mở hoặc vừa thay đổi."
            ) from problem
        raise
    else:
        for backup in backups.values():
            with contextlib.suppress(OSError):
                backup.unlink()
    finally:
        with contextlib.suppress(OSError):
            withdrawn.rmdir()
        with contextlib.suppress(OSError):
            old.rmdir()


def deliver(made: Path, out: Path, facts: dict[str, Any], beside: dict[Path, Path] | None = None) -> None:
    """Publish the main file last. Restore earlier files on failure or report the recovery folder."""
    beside = beside or {}
    # Trong lúc làm, người dùng có thể vừa sửa tệp cũ.
    previous = fresh(out, *beside)
    record = {
        "ai_generated": True,
        "tool": MARK,
        "created": datetime.now(UTC).isoformat(timespec="seconds"),
        **facts,
        # Lần sau chỉ ghi đè tệp còn đúng mã băm này.
        "files": {target.name: digest(source) for target, source in {**beside, out: made}.items()},
    }
    # Desktop biết tên riêng để dọn khi phải dừng hẳn Python. Không nhận đường dẫn tùy ý.
    name = os.environ.get("XE_EXPORT_STAGE")
    if name and not re.fullmatch(r"\.xe-export-[0-9a-f]{32}", name):
        raise VoiceError("Tên thư mục tạm không hợp lệ.")
    target = out
    try:
        if name:
            stage = out.parent / name
            stage.mkdir()
        else:
            stage = Path(tempfile.mkdtemp(prefix=".xe-export-", dir=out.parent))
    except OSError as problem:
        raise VoiceError(f"Không tạo được thư mục tạm cho {out.name}.") from problem
    files = {**beside, out: made}
    parts = {target: stage / target.name for target in (record_of(out), *files)}
    try:
        parts[record_of(out)].write_text(json.dumps(record, ensure_ascii=False, indent=2), encoding="utf-8")
        for target, source in files.items():
            shutil.copyfile(source, parts[target])
        # Kiểm sau khi chép xong tất cả, để từ lúc kiểm tới lúc thay chỉ còn vài lần đổi tên.
        for target in parts:
            if target.exists():
                # Tệp chỉ đọc hoặc đang mở trong chương trình khác thì dừng ngay ở đây, khi chưa thay tệp nào.
                if not os.access(target, os.W_OK):
                    raise PermissionError(f"{target.name} is read-only")
                target.replace(target)
        _install(parts, previous, stage)
    except OSError as problem:
        raise VoiceError(
            f"Không ghi được {target.name}. Tệp có thể chỉ cho đọc hoặc đang mở trong chương trình khác."
        ) from problem
    finally:
        for part in parts.values():
            with contextlib.suppress(OSError):
                part.unlink(missing_ok=True)
        with contextlib.suppress(OSError):
            stage.rmdir()


def passages(parts: list[str]) -> list[list[str]]:
    """Group sentences so that each group is checked, and read again, on its own."""
    groups: list[list[str]] = [[]]
    for part in parts:
        if groups[-1] and sum(map(len, groups[-1])) + len(part) > PASSAGE:
            groups.append([])
        groups[-1].append(part)
    return groups


def join(takes: list[dict[str, Any]], out: Path) -> dict[str, Any]:
    """Put the passages together with the usual pause and move their marks along."""
    marks, starts, frames = [], [], 0
    with wave.open(str(out), "wb") as whole:
        for number, take in enumerate(takes):
            with wave.open(str(take["out"])) as piece:
                rate = piece.getframerate()
                if number == 0:
                    whole.setparams(piece.getparams())
                else:
                    gap = round(PAUSE * rate)
                    whole.writeframes(bytes(gap * piece.getsampwidth() * piece.getnchannels()))
                    frames += gap
                starts.append(round(frames / rate, 3))
                marks += [
                    {**mark, "start": round(mark["start"] + frames / rate, 3)} for mark in take["sentences"]
                ]
                whole.writeframes(piece.readframes(piece.getnframes()))
                frames += piece.getnframes()
    made: dict[str, Any] = {"sentences": marks, "duration": round(frames / rate, 3)}
    if all("heard" in take for take in takes):
        counts = [max(len(take["words"]), 1) for take in takes]
        wrong = sum(take["errors"] * count for take, count in zip(takes, counts, strict=True))
        made |= {
            "errors": round(wrong / sum(counts), 3),
            "heard": " ".join(take["heard"] for take in takes),
            # Tỷ lệ chung có thể che mất một đoạn hỏng hẳn, nên giữ số đo của từng đoạn.
            "passages": [
                {"start": start, "errors": take["errors"]} for start, take in zip(starts, takes, strict=True)
            ],
        }
    return made


def publish(raw: Path, out: Path, voice: str, take: dict[str, Any]) -> None:
    """Level the loudness, mark the file as AI speech, and keep a machine-readable record beside it."""
    made = raw.with_name("xong" + out.suffix.lower())
    ffmpeg(
        "-i",
        raw,
        "-af",
        "loudnorm=I=-16:TP=-1.5:LRA=11",
        "-ar",
        "48000",
        *CODECS[out.suffix.lower()],
        "-metadata",
        f"comment={MARK}",
        made,
    )
    pinned = json.loads(MODELS.read_text(encoding="utf-8"))
    models = {repo: model["revision"] for repo, model in pinned.items()}
    measured = {key: take[key] for key in ("sentences", "passages") if key in take}
    deliver(made, out, {"models": models, "voice": voice, **measured})


def read(
    text: str, voice: str, out: Path, device: str = "auto", seed: int = 7, check: str | None = None
) -> Iterator[dict[str, Any]]:
    """Read text into one file. `check` names the language to listen back in."""
    if len(text) > MOST_TEXT:
        raise VoiceError(f"Văn bản dài {len(text)} ký tự, tối đa {MOST_TEXT}. Chia thành nhiều tệp.")
    parts = sentences(text)
    if not parts:
        raise VoiceError("Chưa có nội dung để đọc.")
    if out.suffix.lower() not in CODECS:
        raise VoiceError("Tệp ra phải là .wav, .mp3 hoặc .m4a.")
    fresh(out)
    writable(out.parent)
    with tempfile.TemporaryDirectory(prefix="xmcp-giong-") as folder:
        jobs = [
            {
                "id": str(number),
                "voice": voice,
                "sentences": group,
                "out": str(Path(folder) / f"{number}.wav"),
                "seed": seed,
            }
            for number, group in enumerate(passages(parts))
        ]
        takes: dict[str, dict[str, Any]] = {}
        said = {job["id"]: 0 for job in jobs}
        heard: set[str] = set()
        share, reached = 0.7 if check else 1.0, 0.0
        for line in narrate(jobs, check, device) if check else speak(jobs, device):
            if "said" in line:
                # Đọc lại một đoạn thì số câu đã đọc không lùi.
                said[line["job"]] = max(said[line["job"]], line["said"])
                done = sum(said.values())
                reached = max(reached, round(share * done / len(parts), 3))
                yield {"progress": reached, "note": f"Đọc câu {done}/{len(parts)}"}
            elif "checked" in line:
                takes = line["checked"]
            elif "id" in line and "heard" in line:
                heard.add(line["id"])
                reached = max(reached, round(share + (0.98 - share) * len(heard) / len(jobs), 3))
                yield {"progress": reached, "note": f"Nghe lại đoạn {len(heard)}/{len(jobs)}"}
            elif "id" in line:
                takes[line["id"]] = line
                if check and len(takes) == len(jobs) and not heard:
                    yield {"progress": share, "note": "Nghe lại để kiểm"}
            else:
                yield line
        raw = Path(folder) / "doc.wav"
        take = join([takes[job["id"]] for job in jobs], raw)
        publish(raw, out, voice, take)
        measured = {key: take[key] for key in ("duration", "errors", "heard") if key in take}
        if len(take.get("passages", [])) > 1:
            measured["worst"] = max(take["passages"], key=lambda passage: passage["errors"])
        yield {"file": str(out), **measured}


def trial(name: str, device: str = "auto", text: str = TRIAL) -> Iterator[dict[str, Any]]:
    """A short sample of a voice, made once. A cloned voice keeps it in its own folder, so forget removes it."""
    known = speaker(name)
    folder = Path(known["sample"]).parent if "sample" in known else HOME / "thu"
    asked = name if text == TRIAL else name + "\n" + text
    made = folder / f"nghe-thu-{hashlib.sha256(asked.encode()).hexdigest()[:12]}.mp3"
    if made.is_file() and made.stat().st_size:
        yield {"file": str(made)}
    else:
        # Bản nghe thử là của riêng mô-đun này; phần sót lại của một lượt hỏng thì làm lại.
        for left in (made, record_of(made)):
            left.unlink(missing_ok=True)
        yield from read(text, name, made, device)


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
        if line.get("errors") and "worst" in line:
            minutes, rest = divmod(round(line["worst"]["start"]), 60)
            checked += f", nhiều nhất ở đoạn từ {minutes}:{rest:02} ({line['worst']['errors']:.0%})"
        print(f"{line['file']}{length}{checked}")


def main() -> None:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("--json", action="store_true", help="mỗi dòng kết quả là một JSON, dành cho Explorer")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("status")
    commands.add_parser("voices")
    trying = commands.add_parser("try")
    trying.add_argument("id")
    trying.add_argument("--text", help="câu ngắn để nghe thử, mặc định là câu chào")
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
    commands.add_parser("words")
    teaching = commands.add_parser("teach")
    teaching.add_argument("--word", required=True, help="từ trong văn bản, phân biệt chữ hoa và chữ thường")
    teaching.add_argument("--say", required=True, help="cách đọc, viết như đánh vần: “bê ô cu”")
    commands.add_parser("unteach").add_argument("--word", required=True)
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
            for line in trial(args.id, text=TRIAL if args.text is None else saying(args.text)):
                emit(line)
        elif args.command == "read":
            # Một ký tự UTF-8 dài tối đa 4 byte, cộng 3 byte BOM.
            most = 4 * MOST_TEXT + 3
            given = sys.stdin.buffer.read(most + 1)
            if len(given) > most:
                raise VoiceError(f"Văn bản dài hơn mức tối đa {MOST_TEXT} ký tự. Chia thành nhiều tệp.")
            for line in read(
                given.decode("utf-8-sig"),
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
        elif args.command == "words":
            mine = own_words()
            for word, said in sorted(
                words().items(), key=lambda pair: (pair[0] not in mine, pair[0].lower())
            ):
                emit(
                    {"word": word, "say": said, "own": word in mine},
                    f"{word} → {said}{' (của bạn)' if word in mine else ''}",
                )
        elif args.command == "teach":
            taught = teach(args.word, args.say)
            emit(taught, f"Từ nay “{taught['word']}” đọc là “{taught['say']}”.")
        elif args.command == "unteach":
            unteach(args.word)
            emit({"removed": args.word}, f"Đã bỏ cách đọc riêng của “{args.word}”.")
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
