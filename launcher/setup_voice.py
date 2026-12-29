"""Install the pinned local voice runtime: VieNeu-TTS v3 Turbo, Whisper to listen back, and FFmpeg."""

import argparse
import hashlib
import json
import os
import shutil
import subprocess
import urllib.request
import zipfile
from pathlib import Path

HOME = Path(os.environ.get("LOCALAPPDATA", Path.home())) / "XMCP" / "voice"
REQUIREMENTS = Path(__file__).resolve().parents[1] / "requirements"
LOCK = REQUIREMENTS / "voice.txt"
CUDA_INDEX = "cu132"
MODELS = REQUIREMENTS / "voice-models.json"
PYTHON = HOME / "venv/Scripts/python.exe"
# Ghi lại môi trường được cài từ tệp khoá nào, để biết khi nào cần cài lại.
INSTALLED = HOME / "venv/khoa.txt"
GB = 1024**3
# Đo trên máy phát triển: thư viện CUDA khoảng 6 GB, model 2,4 GB, FFmpeg 0,2 GB. Chừa thêm chỗ cho Windows.
NEED = 11 * GB
# Thư viện CUDA nặng khoảng 3 GB khi tải, mạng 10 Mbps mất chừng 45 phút.
INSTALL_TIMEOUT = 2 * 60 * 60

FFMPEG = (
    "https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip",
    "b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd",
)


def lock_id() -> str:
    # Git có thể đổi kiểu xuống dòng; read_text đưa về một kiểu.
    return hashlib.sha256(LOCK.read_text(encoding="utf-8").encode()).hexdigest()


def snapshot(repo: str, revision: str) -> Path:
    return HOME / "models/hub" / f"models--{repo.replace('/', '--')}" / "snapshots" / revision


def digest(path: Path) -> str:
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def matches(path: Path, size: int, expected: str) -> bool:
    """Compare with Hugging Face's own identities: SHA-256 for large files, the Git blob id for the rest."""
    if not path.is_file() or path.stat().st_size != size:
        return False
    kind, value = expected.split(":")
    if kind == "sha256":
        return digest(path) == value
    blob = b"blob %d\0" % size + path.read_bytes()
    return hashlib.sha1(blob, usedforsecurity=False).hexdigest() == value


def models() -> None:
    """Fill a private Hugging Face cache with the pinned revisions, so the worker runs offline."""
    for repo, pinned in json.loads(MODELS.read_text(encoding="utf-8")).items():
        folder = snapshot(repo, pinned["revision"])
        cache = folder.parents[1]
        for name, file in pinned["files"].items():
            target = folder / name
            if matches(target, file["size"], file["hash"]):
                continue
            target.parent.mkdir(parents=True, exist_ok=True)
            part = target.with_name(target.name + ".part")
            url = f"https://huggingface.co/{repo}/resolve/{pinned['revision']}/{name}"
            print(f"Tải {repo}/{name} ({file['size'] / 1024**2:.0f} MB)", flush=True)
            with urllib.request.urlopen(url, timeout=120) as response, part.open("wb") as out:  # noqa: S310 - fixed HTTPS source, pinned revision and hash
                shutil.copyfileobj(response, out)
            if not matches(part, file["size"], file["hash"]):
                part.unlink()
                raise SystemExit(f"{repo}/{name} không khớp mã băm đã ghim. Đã bỏ tệp tải về.")
            part.replace(target)
        (cache / "refs").mkdir(exist_ok=True)
        # Ghi sau cùng: thiếu tệp này thì thư viện coi như chưa có model.
        (cache / "refs/main").write_text(pinned["revision"], encoding="ascii")


def runtime() -> None:
    uv = shutil.which("uv")
    if not uv:
        raise SystemExit("Cần uv trên PATH: https://github.com/astral-sh/uv")
    if not PYTHON.is_file():
        free = shutil.disk_usage(HOME.parent).free
        if free < NEED:
            raise SystemExit(f"Cần trống {NEED / GB:.0f} GB, ổ đĩa còn {free / GB:.1f} GB. Chưa cài gì.")
        subprocess.run([uv, "venv", "--python", "3.13", HOME / "venv"], check=True, timeout=600)  # noqa: S603 - fixed arguments
    subprocess.run(  # noqa: S603 - every wheel is pinned by hash in the lock file
        [
            *(uv, "pip", "sync", "--python", PYTHON, "--require-hashes", "--only-binary", ":all:"),
            # Chỉ tra hai trang wheel CUDA, không tìm các gói khác trên toàn bộ kho PyTorch.
            "--find-links",
            f"https://download.pytorch.org/whl/{CUDA_INDEX}/torch/",
            "--find-links",
            f"https://download.pytorch.org/whl/{CUDA_INDEX}/torchaudio/",
            LOCK,
        ],
        check=True,
        timeout=INSTALL_TIMEOUT,
    )
    INSTALLED.write_text(lock_id(), encoding="ascii")


def ffmpeg_ready(folder: Path) -> bool:
    """Kiểm kích thước cả hai tệp so với lúc giải nén gói đã xác minh."""
    try:
        sizes = [(folder / name).stat().st_size for name in ("ffmpeg.exe", "ffprobe.exe")]
        marker = (folder / "goi.txt").read_text(encoding="ascii")
        return min(sizes) > 0 and marker.split() == [FFMPEG[1], *map(str, sizes)]
    except (OSError, UnicodeError):
        return False


def ffmpeg() -> None:
    """Static FFmpeg with libx264 and libass, which X-Studio's renderer needs."""
    folder = HOME / "ffmpeg"
    url, expected = FFMPEG
    # Ghi sau cùng: thiếu dấu này thì tệp .exe có thể là bản cụt của một lượt cài bị ngắt.
    done = folder / "goi.txt"
    if ffmpeg_ready(folder):
        return
    folder.mkdir(parents=True, exist_ok=True)
    archive = folder / "ffmpeg.zip"
    with urllib.request.urlopen(url, timeout=120) as response, archive.open("wb") as out:  # noqa: S310 - fixed HTTPS source and pinned hash
        shutil.copyfileobj(response, out)
    if digest(archive) != expected:
        archive.unlink()
        raise SystemExit("Mã SHA-256 của FFmpeg không khớp. Đã bỏ tệp tải về.")
    with zipfile.ZipFile(archive) as bundle:
        sizes = {Path(item.filename).name: item.file_size for item in bundle.infolist()}
        done.unlink(missing_ok=True)
        for item in sorted(bundle.namelist(), key=lambda item: Path(item).name == "ffmpeg.exe"):
            name = Path(item).name
            if name in {"ffmpeg.exe", "ffprobe.exe", "LICENSE"}:
                part = folder / f"{name}.part"
                part.write_bytes(bundle.read(item))
                part.replace(folder / name)
    archive.unlink()
    done.write_text(f"{expected} {sizes['ffmpeg.exe']} {sizes['ffprobe.exe']}", encoding="ascii")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--only", choices=["runtime", "models", "ffmpeg"])
    args = parser.parse_args()
    HOME.mkdir(parents=True, exist_ok=True)
    if args.only in (None, "runtime"):
        runtime()
    if args.only in (None, "models"):
        models()
    if args.only in (None, "ffmpeg"):
        ffmpeg()
