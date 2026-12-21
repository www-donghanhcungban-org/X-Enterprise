"""Install pinned llama.cpp, Qwen3.5 4B and an optional vision projector."""

import argparse
import hashlib
import os
import shutil
import subprocess
import urllib.request
import zipfile
from pathlib import Path

target = Path(os.environ["LOCALAPPDATA"]) / "XMCP" / "offline-ai"
target.mkdir(parents=True, exist_ok=True)


def fetch(name: str, url: str, digest: str) -> Path:
    dest = target / name
    part = dest.with_suffix(".part")
    if not dest.exists():
        with urllib.request.urlopen(url, timeout=120) as response, part.open("wb") as out:  # noqa: S310 - fixed HTTPS sources and pinned hashes
            shutil.copyfileobj(response, out)
    source = dest if dest.exists() else part
    with source.open("rb") as stream:
        if hashlib.file_digest(stream, "sha256").hexdigest() != digest:
            raise ValueError(f"SHA-256 mismatch for {name}")
    if source == part:
        part.rename(dest)
    return dest


def install(runtime: Path, folder: Path) -> None:
    folder.mkdir(exist_ok=True)
    with zipfile.ZipFile(runtime) as archive:
        for item in archive.namelist():
            name = Path(item).name
            if name.endswith(".dll") or name in {"llama-cli.exe", "llama-completion.exe"}:
                dest = folder / name
                data = archive.read(item)
                if not dest.exists() or dest.read_bytes() != data:
                    dest.write_bytes(data)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--vulkan", action="store_true")
    parser.add_argument("--vision", action="store_true", help="Also install the matching F16 image projector")
    args = parser.parse_args()
    settings = target / "device.txt"
    use_gpu = args.vulkan or (settings.exists() and bool(settings.read_text().strip()))
    runtime = fetch(
        "cpu.zip",
        "https://github.com/ggml-org/llama.cpp/releases/download/b13527/llama-b13527-bin-win-cpu-x64.zip",
        "ef6b964f5b9015c2e241c624761d79fc75384545f86a362cb6eb8c800134eb74",
    )
    install(runtime, target)
    if use_gpu:
        install(
            fetch(
                "vulkan.zip",
                "https://github.com/ggml-org/llama.cpp/releases/download/b13527/llama-b13527-bin-win-vulkan-x64.zip",
                "4ed4ff4f11b158afdb8b562dc6e09c4e9701c4360ddae14b1e2b5fdd91fb4260",
            ),
            target / "vulkan",
        )
    fetch(
        "qwen3.5-4b.gguf",
        "https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/resolve/e87f176479d0855a907a41277aca2f8ee7a09523/Qwen3.5-4B-Q4_K_M.gguf",
        "00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4",
    )
    if args.vision:
        fetch(
            "qwen3.5-4b-mmproj-f16.gguf",
            "https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/resolve/e87f176479d0855a907a41277aca2f8ee7a09523/mmproj-F16.gguf",
            "cd88edcf8d031894960bb0c9c5b9b7e1fea6ebee02b9f7ce925a00d12891f864",
        )
    device = ""
    if use_gpu:
        devices = subprocess.check_output(  # noqa: S603 - verified binary and fixed flag
            [target / "vulkan/llama-cli.exe", "--list-devices"], stderr=subprocess.STDOUT, timeout=60
        ).decode(errors="replace")
        for line in devices.splitlines():
            name, _, info = line.strip().partition(":")
            if name.startswith("Vulkan") and name[6:].isdigit() and "NVIDIA" in info:
                device = name
                break
        if not device:
            raise SystemExit("Không tìm thấy GPU NVIDIA. Giữ nguyên cấu hình.")
    settings.write_text(device, encoding="ascii")
    print("Qwen3.5 4B ready", device or "CPU")
