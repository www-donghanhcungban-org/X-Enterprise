"""Turn a lesson (screenshots and sentences) into a narrated tutorial video, rendered by X-Studio.

python -m launcher.tutorial list
python -m launcher.tutorial build launcher/lessons/explorer/vi.json --voice "Ngọc Huyền"
python -m launcher.tutorial build launcher/lessons/explorer/vi.json --kind meo
python -m launcher.tutorial preview launcher/lessons/explorer/vi.json --scene 2 --at 2.5 --out thu.png
python -m launcher.tutorial bloodshot video.mp4
"""

import argparse
import json
import math
import os
import re
import subprocess
import sys
import tempfile
from collections.abc import Iterable, Iterator
from pathlib import Path
from typing import Any

from launcher import voice
from launcher.voice import VoiceError

LESSONS = Path(__file__).with_name("lessons")
RENDERER = Path(__file__).with_name("tutorial_render.py")
# Bài của riêng người dùng, cùng dạng <chủ đề>/<bài>.json với bài mẫu.
OWN = voice.OUTPUT / "bai-hoc"
IMAGES = {".png", ".jpg", ".jpeg", ".webp"}
KINDS = {
    "huong-dan": "Hướng dẫn từng bước: chữ bên trái, máy quay phóng tới chỗ đang nói",
    "gioi-thieu": "Giới thiệu: ảnh lớn ở giữa, nền mờ theo ảnh, chuyển cảnh phóng to",
    "meo": "Mẹo nhanh: khung dọc 9:16, phụ đề lớn",
    "co-gi-moi": "Có gì mới: từng ý hiện ra theo lời đọc",
    "so-sanh": "Trước và sau: thanh trượt giữa hai ảnh",
}
TRANSITIONS = {"fade", "slide", "push", "zoom", "wipe", "none"}
# X-Studio chừa 0,75 giây mỗi cảnh; thêm một phần tư giây để lời đọc không bị dồn nhanh lên.
AIR = 1.0
# X-Studio từ chối cảnh quá 20 giây. Video làm tròn lên giây chẵn, phần lẻ chia đều cho từ 3 cảnh trở lên.
MOST_SCENE = 20 - AIR - 0.5
MOST_AT = 20
# X-Studio cũng từ chối video mà lời đọc chiếm chưa tới 55% thời lượng.
LEAST_SPOKEN = 0.55
# Phần của thanh tiến độ dành cho lời đọc; còn lại là dựng hình.
VOICED = 0.4
PNG = b"\x89PNG\r\n\x1a\n"


def studio() -> Path:
    """X-Studio stays its own repository; only its location is configured here."""
    home = Path(os.environ.get("XSTUDIO_HOME") or "C:/X-Studio/X-Studio")
    if not (home / "src/studio/website_render.py").is_file():
        raise VoiceError(f"Chưa thấy X-Studio ở {home}. Clone về đó hoặc đặt biến XSTUDIO_HOME.")
    python = home / ".venv/Scripts/python.exe"
    if not python.is_file():
        raise VoiceError(f"X-Studio chưa cài phụ thuộc. Chạy “uv sync --no-dev” trong {home}.")
    return python


def shape(picture: Path) -> tuple[int, int] | None:
    """Width and height. None on an install without Pillow, where the preview still shows a wrong picture."""
    try:
        from PIL import Image
    except ImportError:
        return None
    try:
        with Image.open(picture) as opened:
            return opened.size
    except (OSError, Image.DecompressionBombError):
        raise VoiceError(f"không mở được ảnh {picture.name}.") from None


def load(path: Path) -> dict[str, Any]:
    """Read and check a lesson. Every problem names the scene, so the author can fix it."""
    try:
        lesson = json.loads(path.read_text(encoding="utf-8-sig"))
    except (OSError, ValueError, RecursionError) as problem:
        raise VoiceError(f"Không đọc được bài {path.name}: {problem}") from None

    def need(ok: bool, message: str) -> None:
        if not ok:
            raise VoiceError(f"{path.name}: {message}")

    def one_of(value: object, options: Iterable[str]) -> bool:
        return isinstance(value, str) and value in options

    need(isinstance(lesson, dict) and one_of(lesson.get("lang"), ("vi", "en")), "“lang” phải là vi hoặc en.")
    need(isinstance(lesson.get("title"), str) and 0 < len(lesson["title"]) <= 140, "thiếu “title”.")
    need(one_of(lesson.setdefault("kind", "huong-dan"), KINDS), "“kind” phải là " + ", ".join(KINDS) + ".")
    size = lesson.get("size")
    need(
        isinstance(size, list) and len(size) == 2 and all(isinstance(n, int) and n > 0 for n in size),
        "“size” là bề rộng và cao của ảnh, ví dụ [1180, 780].",
    )
    scenes = lesson.get("scenes")
    need(isinstance(scenes, list) and 3 <= len(scenes) <= 30, "cần từ 3 đến 30 cảnh.")
    for number, scene in enumerate(scenes, 1):
        where = f"cảnh {number}"
        need(isinstance(scene, dict), f"{where} không đúng dạng.")
        # Cảnh không có ảnh là một dòng chữ lớn, dùng để mở đầu và kết thúc.
        for key in ("image", "after"):
            image = scene.get(key)
            if image is None:
                continue
            # Chỉ tên tệp nằm cạnh bài, để một bài lạ không kéo được ảnh ở nơi khác vào video.
            need(
                isinstance(image, str) and Path(image).name == image and Path(image).suffix.lower() in IMAGES,
                f"{where}: “{key}” phải là tên ảnh nằm cạnh tệp bài.",
            )
            need((path.parent / image).is_file(), f"{where}: không thấy ảnh {image}.")
            try:
                wide, high = shape(path.parent / image) or size
            except VoiceError as problem:
                raise VoiceError(f"{path.name}: {where}: {problem}") from None
            # Vùng nhấn và máy quay tính theo “size”; ảnh khác tỷ lệ thì chỉ sai chỗ.
            need(
                abs(wide * size[1] / (high * size[0]) - 1) < 0.02,
                f"{where}: ảnh {image} là {wide}×{high}, khác tỷ lệ với “size” {size[0]}×{size[1]}.",
            )
        need("after" not in scene or "image" in scene, f"{where}: có “after” thì cần “image”.")
        need(
            scene.get("transition") is None or one_of(scene["transition"], TRANSITIONS),
            f"{where}: “transition” phải là " + ", ".join(sorted(TRANSITIONS)) + ".",
        )
        points = scene.get("points", [])
        need(
            isinstance(points, list)
            and len(points) <= 5
            and all(isinstance(point, str) and 0 < len(point) <= 90 for point in points),
            f"{where}: “points” có tối đa 5 ý, mỗi ý tối đa 90 ký tự.",
        )
        click = scene.get("click")
        need(
            click is None
            or isinstance(click, list)
            and len(click) == 2
            and all(isinstance(n, int | float) for n in click)
            and 0 <= click[0] <= size[0]
            and 0 <= click[1] <= size[1],
            f"{where}: “click” là [ngang, dọc] nằm trong ảnh.",
        )
        for key, most in (("title", 100), ("tip", 180)):
            need(isinstance(scene.get(key), str) and 0 < len(scene[key]) <= most, f"{where}: thiếu “{key}”.")
        say = scene.get("say")
        need(isinstance(say, str) and bool(voice.sentences(say)), f"{where}: thiếu lời đọc “say”.")
        focus = scene.get("focus")
        need(
            focus is None
            or isinstance(focus, list)
            and len(focus) == 4
            and all(isinstance(n, int | float) for n in focus)
            and 0 <= focus[0] < focus[2] <= size[0]
            and 0 <= focus[1] < focus[3] <= size[1],
            f"{where}: “focus” là [trái, trên, phải, dưới] nằm trong ảnh.",
        )
    return lesson


def render(request: dict[str, Any]) -> Iterator[dict[str, Any]]:
    env = os.environ | {
        "STUDIO_WEBSITE_FFMPEG": str(voice.FFMPEG),
        "STUDIO_WEBSITE_FFPROBE": str(voice.FFPROBE),
    }
    with tempfile.TemporaryFile() as log:
        process = subprocess.Popen(  # noqa: S603 - the configured X-Studio runtime and our own script
            [studio(), "-X", "utf8", RENDERER],
            stdin=subprocess.PIPE,
            stdout=subprocess.PIPE,
            stderr=log,
            env=env,
        )
        try:
            assert process.stdin and process.stdout  # noqa: S101 - both are pipes
            process.stdin.write(json.dumps(request, ensure_ascii=False).encode())
            process.stdin.close()
            for raw in process.stdout:
                yield json.loads(raw)
            if process.wait():
                log.seek(0)
                reason = log.read().decode("utf-8", "replace").strip().splitlines() or ["không rõ"]
                raise VoiceError("X-Studio chưa dựng được video: " + reason[-1])
        finally:
            if process.poll() is None:
                process.kill()
            process.wait()
            if process.stdout:
                process.stdout.close()


def pictures(path: Path, scene: dict[str, Any]) -> dict[str, str]:
    return {key: str((path.parent / scene[key]).resolve()) for key in ("image", "after") if scene.get(key)}


def replaceable(path: Path, out: Path, lesson: dict[str, Any]) -> None:
    """Refuse a preview target that is not a PNG, or is one of the pictures the lesson is made of."""
    if out.suffix.lower() != ".png":
        raise VoiceError("Khung hình thử phải là tệp .png.")
    if not out.exists():
        return
    try:
        with out.open("rb") as stream:
            head = stream.read(len(PNG))
        used = any(
            out.samefile(name) for scene in lesson["scenes"] for name in pictures(path, scene).values()
        )
    except OSError as problem:
        raise VoiceError(f"Không ghi được {out.name}. Chọn tên khác.") from problem
    if head != PNG:
        raise VoiceError(f"Đã có tệp {out.name} không phải ảnh PNG. Chọn tên khác.")
    if used:
        raise VoiceError(f"{out.name} là ảnh của bài. Chọn tên khác.")


def preview(path: Path, number: int, at: float, out: Path, kind: str | None) -> None:
    """One frame without voice or encoding, to check a layout in seconds."""
    lesson = load(path)
    if not 1 <= number <= len(lesson["scenes"]):
        raise VoiceError(f"Bài có {len(lesson['scenes'])} cảnh.")
    # NaN không nằm trong khoảng nào nên cũng bị từ chối ở đây.
    if not 0 <= at <= MOST_AT:
        raise VoiceError(f"--at là số giây tính từ đầu cảnh, từ 0 đến {MOST_AT}.")
    replaceable(path, out, lesson)
    with tempfile.TemporaryDirectory(prefix="xmcp-video-") as folder:
        scenes = [{**scene, **pictures(path, scene), "slot": 8.0} for scene in lesson["scenes"]]
        request = lesson | {
            "root": folder,
            "quality": "1080p",
            "scenes": scenes,
            "stills": [[number - 1, at]],
        }
        for _ in render(request | {"kind": kind or lesson["kind"]}):
            pass
        out.parent.mkdir(parents=True, exist_ok=True)
        frame = (Path(folder) / "still-0.png").read_bytes()
        try:
            with out.open("xb") as target:
                target.write(frame)
        except FileExistsError as error:
            # Vẽ lại cùng khung hình là thao tác lặp an toàn, không thay ảnh khác.
            with out.open("rb") as current:
                if current.read(len(frame) + 1) != frame:
                    raise VoiceError(f"Đã có ảnh khác tại {out.name}. Chọn tên khác.") from error


def build(
    path: Path,
    speaker: str | None,
    out: Path,
    *,
    device: str = "auto",
    quality: str = "1080p",
    kind: str | None = None,
    music: Path | None = None,
    effects: bool = True,
    bloodshot: bool = False,
) -> Iterator[dict[str, Any]]:
    lesson = load(path)
    studio()
    voice.require()
    if music and not music.is_file():
        raise VoiceError(f"Không thấy tệp nhạc {music}.")
    voice.fresh(out, out.with_suffix(".srt"), out.with_suffix(".jpg"))
    voice.writable(out.parent)
    speaker = speaker or (voice.ENGLISH if lesson["lang"] == "en" else voice.DEFAULT)
    scenes = lesson["scenes"]
    with tempfile.TemporaryDirectory(prefix="xmcp-video-") as folder:
        root = Path(folder)
        jobs = [
            {
                "id": str(number),
                "voice": speaker,
                "sentences": voice.sentences(scene["say"]),
                "out": str(root / f"{number}.wav"),
            }
            for number, scene in enumerate(scenes)
        ]
        takes: dict[str, dict[str, Any]] = {}
        spoken_once: set[str] = set()
        listened: set[str] = set()
        for line in voice.narrate(jobs, lesson["lang"], device):
            if "checked" in line:
                takes = line["checked"]
            elif "id" in line:
                heard = "heard" in line
                (listened if heard else spoken_once).add(line["id"])
                share = (len(spoken_once) + len(listened)) / (2 * len(jobs))
                note = f"{'Nghe lại' if heard else 'Đọc'} cảnh {int(line['id']) + 1}/{len(jobs)}"
                if line.get("errors"):
                    note += f", lệch {line['errors']:.0%} số từ"
                yield {"progress": round(VOICED * share, 3), "note": note}
            elif "reason" in line:
                yield line
        plan = []
        for number, scene in enumerate(scenes):
            take = takes[str(number)]
            if take["duration"] > MOST_SCENE:
                raise VoiceError(
                    f"Cảnh {number + 1} đọc mất {take['duration']:.0f} giây, tối đa {MOST_SCENE:.1f}. Tách thành hai cảnh."
                )
            timing = {"audio": take["out"], "duration": take["duration"], "words": take["words"]}
            plan.append({**scene, **pictures(path, scene), **timing})
        spoken = sum(take["duration"] for take in takes.values())
        target = math.ceil(spoken + AIR * len(scenes))
        if spoken < LEAST_SPOKEN * target:
            raise VoiceError(
                f"Lời đọc chỉ dài {spoken:.1f} giây cho {len(scenes)} cảnh, video sẽ trống. Viết thêm lời hoặc bớt cảnh."
            )
        for line in render(
            {
                "root": str(root),
                "quality": quality,
                "seconds": target,
                "kind": kind or lesson["kind"],
                "lang": lesson["lang"],
                "size": lesson["size"],
                "scenes": plan,
                "effects": effects,
                "music": str(music.resolve()) if music else None,
            }
        ):
            limit = 0.95 if bloodshot else 1
            yield {**line, "progress": round(VOICED + (limit - VOICED) * line["progress"], 3)}
        result = finish(root, out, lesson, speaker, takes)
    if bloodshot:
        from launcher.bloodshot import package

        yield {
            "progress": 0.95,
            "indeterminate": True,
            "saved": result.copy(),
            "note": "Đã lưu MP4. Đang tạo dự án phim Bloodshot…",
        }
        try:
            result.update(package(out))
        except VoiceError as error:
            result["warning"] = f"Đã lưu MP4 nhưng chưa tạo được dự án Bloodshot. {error}"
    yield result


def finish(
    root: Path, out: Path, lesson: dict[str, Any], speaker: str, takes: dict[str, dict[str, Any]]
) -> dict[str, Any]:
    """Mark the video as AI narrated and move it out with its subtitles, poster and record."""
    marked = root / "marked.mp4"
    voice.ffmpeg(
        *("-i", root / "tutorial.mp4", "-c", "copy", "-movflags", "+faststart"),
        *("-metadata", f"title={lesson['title']}", "-metadata", f"comment={voice.MARK}", marked),
    )
    report = json.loads((root / "tutorial-report.json").read_text(encoding="utf-8"))
    facts = {
        "voice": speaker,
        "title": lesson["title"],
        "lang": lesson["lang"],
        "kind": report["kind"],
        "duration_s": report["duration_s"],
        "size": [report["width"], report["height"]],
        "scenes": [
            {"errors": take["errors"], "heard": take["heard"], "duration": take["duration"]}
            for take in takes.values()
        ],
    }
    companions = {
        out.with_suffix(".srt"): root / "tutorial.srt",
        out.with_suffix(".jpg"): root / "tutorial.jpg",
    }
    voice.deliver(marked, out, facts, companions)
    return {
        "video": str(out),
        "duration": report["duration_s"],
        "errors": max(t["errors"] for t in takes.values()),
    }


def lessons() -> list[dict[str, str]]:
    found = []
    for path in [*sorted(OWN.glob("*/*.json")), *sorted(LESSONS.glob("*/*.json"))]:
        try:
            lesson = load(path)
        except VoiceError as problem:
            print(f"Bỏ qua bài lỗi. {problem}", file=sys.stderr)
            continue
        found.append({"path": str(path)} | {key: lesson[key] for key in ("title", "lang", "kind")})
    return found


def main() -> None:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("--json", action="store_true", help="mỗi dòng kết quả là một JSON, dành cho Explorer")
    commands = parser.add_subparsers(dest="command", required=True)
    commands.add_parser("list")
    commands.add_parser("kinds")
    export = commands.add_parser("bloodshot", help="xuất MP4 thành dự án Bloodshot và bảng hình")
    export.add_argument("video", type=Path)
    looking = commands.add_parser("preview")
    looking.add_argument("lesson", type=Path)
    looking.add_argument("--scene", type=int, default=1)
    looking.add_argument("--at", type=float, default=3.0)
    looking.add_argument("--kind", choices=KINDS)
    looking.add_argument("--out", type=Path, required=True)
    building = commands.add_parser("build")
    building.add_argument("lesson", type=Path)
    building.add_argument("--voice", help=f"mặc định: {voice.DEFAULT}, bài tiếng Anh là {voice.ENGLISH}")
    building.add_argument("--out", type=Path, help="mặc định: Video/<bài>.mp4 trong thư mục ngoài của dự án")
    building.add_argument("--device", choices=["auto", "gpu", "cpu"], default="auto")
    building.add_argument("--quality", choices=["1080p", "4k"], default="1080p")
    building.add_argument("--kind", choices=KINDS, help="dựng bài này theo thể loại khác")
    building.add_argument("--music", type=Path, help="nhạc nền bạn có quyền dùng, tự nhỏ lại khi có lời đọc")
    building.add_argument("--no-effects", action="store_true", help="tắt tiếng lướt và tiếng bấm")
    building.add_argument(
        "--bloodshot", action="store_true", help="tạo thêm dự án phim Bloodshot và bảng hình"
    )
    args = parser.parse_args()
    try:
        if args.command == "bloodshot":
            from launcher.bloodshot import package

            files = package(args.video)
            print(json.dumps(files, ensure_ascii=False) if args.json else "\n".join(files.values()))
            return
        if args.command == "list":
            for lesson in lessons():
                print(
                    json.dumps(lesson, ensure_ascii=False)
                    if args.json
                    else f"{lesson['path']} — {lesson['title']}"
                )
            return
        if args.command == "kinds":
            for kind, about in KINDS.items():
                print(
                    json.dumps({"id": kind, "about": about}, ensure_ascii=False)
                    if args.json
                    else f"{kind} — {about}"
                )
            return
        if args.command == "preview":
            preview(args.lesson, args.scene, args.at, args.out.resolve(), args.kind)
            print(json.dumps({"image": str(args.out.resolve())}) if args.json else args.out)
            return
        parts = [args.lesson.resolve().parent.name, args.lesson.stem, args.kind or ""]
        name = re.sub(r"[^\w-]+", "-", "-".join(part for part in parts if part))
        out = (args.out or voice.OUTPUT / f"{name}.mp4").resolve()
        if out.suffix.lower() != ".mp4":
            raise VoiceError("Tệp ra phải là .mp4.")
        for line in build(
            args.lesson,
            args.voice,
            out,
            device=args.device,
            quality=args.quality,
            kind=args.kind,
            music=args.music,
            effects=not args.no_effects,
            bloodshot=args.bloodshot,
        ):
            if args.json:
                print(json.dumps(line, ensure_ascii=False), flush=True)
            elif "video" in line:
                print(
                    f"{line['video']} · {line['duration']:.0f} giây · lời đọc sai nhiều nhất {line['errors']:.0%} số từ"
                )
                if "project" in line:
                    print(line["project"], line["sheet"], sep="\n")
                if "warning" in line:
                    print(line["warning"], file=sys.stderr)
            else:
                voice.show(line)
    except VoiceError as problem:
        if args.json:
            print(json.dumps({"error": str(problem)}, ensure_ascii=False), flush=True)
            raise SystemExit(1) from None
        raise SystemExit(str(problem)) from None


if __name__ == "__main__":
    main()
