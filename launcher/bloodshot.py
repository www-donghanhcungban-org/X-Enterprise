"""Hand off a local X-Studio movie to the independent Bloodshot CLI."""

import json
import os
import shutil
import subprocess
import tempfile
from pathlib import Path
from typing import Any

from launcher.voice import VoiceError


def run(folder: Path, command: list[str]) -> str:
    result = subprocess.run(  # noqa: S603 - fixed commands, never a shell
        command,
        cwd=folder,
        stdin=subprocess.DEVNULL,
        capture_output=True,
        encoding="utf-8",
        errors="replace",
        timeout=300,
    )
    if result.returncode:
        detail = (result.stderr.strip() or result.stdout.strip())[:400]
        raise VoiceError(f"Bloodshot gặp lỗi. Kiểm tra Bloodshot và FFmpeg. {detail}")
    return result.stdout.strip()


def executable(folder: Path) -> list[str]:
    if os.name == "nt":
        wsl = [str(Path(os.environ["SystemRoot"]) / "System32" / "wsl.exe"), "-d", "Ubuntu", "--exec"]
        home = run(folder, [*wsl, "/usr/bin/printenv", "HOME"])
        return [*wsl, f"{home}/.local/bin/bloodshot"]
    return [str(Path.home() / ".local/bin/bloodshot")]


def export(folder: Path) -> None:
    cli = executable(folder)

    def project(*args: str) -> dict[str, Any]:
        data = json.loads(run(folder, [*cli, "project", *args]))
        if not isinstance(data, dict) or data.get("ok") is not True:
            raise VoiceError("Bloodshot không xác nhận được dự án.")
        return data

    source = project("probe", "video.mp4")["sources"][0]
    if not source["video"]:
        raise VoiceError("MP4 không có hình.")
    width, height = source["display_size"]
    project(
        "init", "video.mp4", "--size", f"{width}x{height}", "--rate", source["rate"], "--out", "film.json"
    )
    checked = project("validate", "film.json")
    if not (folder / "film.json").is_file():
        raise VoiceError("Bloodshot chưa tạo tệp dự án.")
    if checked["size"] != [width, height] or checked["frames"] < 1:
        raise VoiceError("Kích thước hoặc số khung hình không hợp lệ.")
    run(
        folder,
        [
            *cli,
            "sheet",
            "--in",
            "video.mp4",
            "--count",
            str(min(6, checked["frames"])),
            "--cols",
            "3",
            "--tile-w",
            "320",
            "--labels",
            "--out",
            "sheet.png",
        ],
    )
    with (folder / "sheet.png").open("rb") as image:
        if image.read(8) != b"\x89PNG\r\n\x1a\n":
            raise VoiceError("Bloodshot không tạo được bảng hình PNG.")


def package(video: Path) -> dict[str, str]:
    if video.suffix.lower() != ".mp4" or not video.is_file():
        raise VoiceError("Chọn một video .mp4 có sẵn.")
    try:
        # Keep paths relative inside a fresh directory. Never overwrite an edited project.
        folder = Path(tempfile.mkdtemp(prefix="bloodshot-", dir=video.absolute().parent))
        try:
            shutil.copyfile(video, folder / "video.mp4")
            export(folder)
            return {"project": str(folder / "film.json"), "sheet": str(folder / "sheet.png")}
        except Exception:
            shutil.rmtree(folder, ignore_errors=True)
            raise
    except subprocess.TimeoutExpired:
        raise VoiceError("Bloodshot quá hạn 5 phút ở một bước xuất.") from None
    except OSError as error:
        raise VoiceError(f"Không thể xuất sang Bloodshot. {error}") from None
    except (ValueError, KeyError, TypeError, IndexError):
        raise VoiceError("Dữ liệu từ Bloodshot không đúng định dạng của bản 0.1.1.") from None
