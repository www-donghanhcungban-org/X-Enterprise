"""Replay synthetic requests against the launcher with real GPU, simulated MCP."""

import tempfile
import time
from pathlib import Path
from unittest.mock import patch

from launcher import knowledge as k
from src.xmcp.memory import Memory


def main():
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp).resolve()
        folder = root / "Demo"
        folder.mkdir()
        mem = Memory(root / "memory")
        mem.register("projects/Demo", folder)
        mem.grant("projects/Demo", "qwen-local", "read")
        (folder / "DU-AN.md").write_text("DN65 dài 2 m\nDN65 dài 3 m", encoding="utf8")
        with (
            patch.object(k, "data_dir", return_value=root),
            patch.object(
                k.reader, "lookup", return_value={"files": ["B2/demo.dwg"], "notes": [], "more": False}
            ),
            patch.object(k, "run", wraps=k.run) as model,
        ):
            for question, marker in [
                ("File DWG B2 ở đâu?", "B2/demo.dwg"),
                ("DN65 dài bao nhiêu?", k.UNKNOWN),
            ]:
                start = time.perf_counter()
                result = k.assist(root, "Demo", question)
                print(
                    question,
                    round(time.perf_counter() - start, 3),
                    model.call_count,
                    marker in result,
                    flush=True,
                )
                if model.call_count or marker not in result:
                    raise RuntimeError("Expected an exact answer without model inference")
                model.reset_mock()


if __name__ == "__main__":
    main()
