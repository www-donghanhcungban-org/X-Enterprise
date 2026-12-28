"""Hand off a local X-Studio movie to the independent Bloodshot CLI."""

import json
import os
import shutil
import subprocess
import tempfile
import time
from pathlib import Path
from typing import Any

from launcher.voice import VoiceError


def run(folder: Path, command: list[str]) -> str:
    # Bloodshot and FFmpeg only need local files. Do not forward WSLENV or service credentials.
    allowed = {
        "PATH",
        "HOME",
        "USERPROFILE",
        "SYSTEMROOT",
        "WINDIR",
        "LOCALAPPDATA",
        "APPDATA",
        "TEMP",
        "TMP",
        "TMPDIR",
        "LANG",
        "LC_ALL",
        "LC_CTYPE",
        "WSL_INTEROP",
        "WSL_DISTRO_NAME",
    }
    result = subprocess.run(  # noqa: S603 - fixed commands, never a shell
        command,
        cwd=folder,
        env={key: value for key, value in os.environ.items() if key.upper() in allowed},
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


def export(folder: Path, cli: list[str]) -> None:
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
        header = image.read(24)
        if len(header) != 24 or not header.startswith(b"\x89PNG\r\n\x1a\n\x00\x00\x00\rIHDR"):
            raise VoiceError("Bloodshot không tạo được bảng hình PNG.")
        image.seek(-12, os.SEEK_END)
        if image.read() != b"\x00\x00\x00\x00IEND\xaeB\x60\x82":
            raise VoiceError("Bảng hình PNG chưa được ghi xong.")


def package(video: Path) -> dict[str, str]:
    if video.suffix.lower() != ".mp4" or not video.is_file():
        raise VoiceError("Chọn một video .mp4 có sẵn.")
    try:
        parent = video.absolute().parent
        cli = executable(parent)
        run(parent, [*cli, "version"])
        # Desktop owns the outer directory even when the process is forcibly stopped.
        stage = Path(os.environ.get("XE_FILM_TEMP") or parent)
        if stage != parent:
            stage.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix=".xe-film-", dir=stage) as work:
            folder = Path(tempfile.mkdtemp(prefix="bloodshot-", dir=work))
            shutil.copyfile(video, folder / "video.mp4")
            export(folder, cli)
            # WSL can hold the working directory briefly after the CLI has exited.
            for attempt in range(41):
                try:
                    final = folder.rename(parent / folder.name)
                    break
                except OSError as error:
                    if getattr(error, "winerror", None) != 32 or attempt == 40:
                        raise
                    time.sleep(0.05)
        return {"project": str(final / "film.json"), "sheet": str(final / "sheet.png")}
    except subprocess.TimeoutExpired:
        raise VoiceError("Bloodshot quá hạn 5 phút ở một bước xuất.") from None
    except OSError as error:
        raise VoiceError(f"Không thể xuất sang Bloodshot. {error}") from None
    except (ValueError, KeyError, TypeError, IndexError):
        raise VoiceError("Dữ liệu từ Bloodshot không đúng định dạng của bản 0.1.1.") from None
