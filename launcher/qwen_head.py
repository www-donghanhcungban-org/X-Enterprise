"""Materialize the tied output layer for llama.cpp LoRA, leaving the base intact."""

import shutil
import struct
from pathlib import Path

from launcher.delegate import HEAD_SHA, ROOT
from launcher.qwen_native import check

HEAD = Path(".build/qwen4b-head.gguf").resolve()


def main():
    if HEAD.exists():
        check(HEAD, HEAD_SHA)
        return
    source = ROOT / "qwen3.5-4b.gguf"
    check(source, "00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4")
    with source.open("rb") as f:
        buf = f.read(12000000)
        pos = buf.index(struct.pack("<Q", 18) + b"output_norm.weight")
        count = struct.unpack_from("<Q", buf, 8)[0]
        offsets = {}
        for _ in range(count):
            length = struct.unpack_from("<Q", buf, pos)[0]
            pos += 8
            name = buf[pos : pos + length]
            pos += length
            dims = struct.unpack_from("<I", buf, pos)[0]
            end = pos + 8 + 8 * dims
            if name == b"token_embd.weight":
                descriptor = buf[pos:end]
            offsets[name] = struct.unpack_from("<Q", buf, end)[0]
            pos = end + 8
        data = pos + (-pos) % 32
        offset = offsets[b"token_embd.weight"]
        length = min(x for x in offsets.values() if x > offset) - offset
        tail = source.stat().st_size - data
        padding = (-tail) % 32
        header = buf[:8] + struct.pack("<Q", count + 1) + buf[16:pos]
        header += struct.pack("<Q", 13) + b"output.weight" + descriptor + struct.pack("<Q", tail + padding)
        with HEAD.open("xb") as out:
            out.write(header + bytes((-len(header)) % 32))
            f.seek(data)
            shutil.copyfileobj(f, out, 4 << 20)
            out.write(bytes(padding))
            f.seek(data + offset)
            while length:
                block = f.read(min(length, 4 << 20))
                if not block:
                    raise EOFError
                out.write(block)
                length -= len(block)
    check(HEAD, HEAD_SHA)


if __name__ == "__main__":
    main()
