"""T-119. Hai tiến trình cùng xuất vào một bộ tệp giả trên Windows."""

import hashlib
import json
import multiprocessing
import tempfile
from pathlib import Path
from unittest.mock import patch

from launcher import voice


def export(root, label, barrier, results):
    film, subtitle = root / label, root / (label + ".txt")
    film.write_bytes(label.encode())
    subtitle.write_bytes((label + "-sub").encode())
    install = voice._install

    def synchronized(*args):
        barrier.wait(timeout=30)
        return install(*args)

    with patch.object(voice, "_install", synchronized):
        try:
            voice.deliver(film, root / "a.mp4", {"turn": label}, {root / "a.srt": subtitle})
        except voice.VoiceError as exc:
            results.put((label, str(exc)))
        else:
            results.put((label, None))


def check():
    ctx = multiprocessing.get_context("spawn")
    with tempfile.TemporaryDirectory(prefix="xe-phim-thử-") as name:
        root = Path(name)
        marker = root / ".xmcp-a.mp4"
        marker.write_bytes(b"private")
        barrier, results = ctx.Barrier(2), ctx.Queue()
        workers = [ctx.Process(target=export, args=(root, label, barrier, results)) for label in ("A", "B")]
        for worker in workers:
            worker.start()
        for worker in workers:
            worker.join(45)
            if worker.exitcode != 0:
                raise RuntimeError(f"Worker exit {worker.exitcode}")
        attempts = dict(results.get(timeout=5) for _ in workers)
        (winner,) = [label for label, error in attempts.items() if error is None]
        record = json.loads((root / "a.mp4.json").read_bytes())
        expected = {"a.mp4": winner.encode(), "a.srt": (winner + "-sub").encode()}
        if record["turn"] != winner or marker.read_bytes() != b"private":
            raise RuntimeError("Sai hồ sơ hoặc mất tệp có sẵn")
        for path, data in expected.items():
            if (root / path).read_bytes() != data or record["files"][path] != hashlib.sha256(
                data
            ).hexdigest():
                raise RuntimeError(f"Sai nội dung hoặc mã băm {path}")
        if list(root.glob(".xe-export-*")):
            raise RuntimeError("Còn tệp tạm hoặc bản cứu cần kiểm")
        print(winner, record["files"])


if __name__ == "__main__":
    for _ in range(10):
        check()
