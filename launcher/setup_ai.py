"""Download verified Windows CPU runtime and model once for offline use."""

import hashlib
import os
import shutil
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


if __name__ == "__main__":
    runtime = fetch(
        "cpu.zip",
        "https://github.com/ggml-org/llama.cpp/releases/download/b13527/llama-b13527-bin-win-cpu-x64.zip",
        "ef6b964f5b9015c2e241c624761d79fc75384545f86a362cb6eb8c800134eb74",
    )
    with zipfile.ZipFile(runtime) as archive:
        for item in archive.namelist():
            name = Path(item).name
            if name.endswith(".dll") or name == "llama-cli.exe":
                (target / name).write_bytes(archive.read(item))
    fetch(
        "model.gguf",
        "https://huggingface.co/Qwen/Qwen2.5-0.5B-Instruct-GGUF/resolve/9217f5db79a29953eb74d5343926648285ec7e67/qwen2.5-0.5b-instruct-q4_k_m.gguf",
        "74a4da8c9fdbcd15bd1f6d01d621410d31c6fc00986f5eb687824e7b93d7a9db",
    )
    print("Offline AI ready")
