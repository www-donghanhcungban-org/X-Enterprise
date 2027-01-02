"""Chạy bài thử lệnh vẽ trên accoreconsole: python chay.py [bản-sao.dwg] [handle,handle…] | python chay.py --kho [kho.dwg]

Không có DWG: dựng dữ liệu mẫu trong bản vẽ trống (XMCPTHU). Có DWG: phá các block thật trong đó (XMCPTHUBLOCK).
--kho: kiểm kho block MEP (mặc định tệp trong repo) với danh-muc.json cạnh nó và cờ ẩn của thuộc tính (XMCPTHUKHO, chỉ đọc).
Bản vẽ không được lưu, nhưng vẫn chỉ đưa vào BẢN SAO.
"""

from __future__ import annotations

import os
import subprocess
import sys
import tempfile
from pathlib import Path

ACAD = Path(os.environ.get("XMCP_ACAD_DIR", r"C:\Program Files\Autodesk\AutoCAD 2026"))
ROOT = Path(__file__).resolve().parents[3]
DLL = ROOT / ".build" / "acad-console" / "XmcpAcadConsoleTest.dll"
KHO = ROOT / "src" / "xmcp" / "data" / "kho_block_mep" / "KHO-BLOCK-MEP.dwg"


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")  # type: ignore[union-attr]
    kho = len(sys.argv) > 1 and sys.argv[1] == "--kho"
    dwg = Path(sys.argv[1]).resolve() if len(sys.argv) > 1 and not kho else None
    with tempfile.TemporaryDirectory(prefix="xmcp-acad-") as tmp:
        out, script = Path(tmp) / "ket-qua.txt", Path(tmp) / "thu.scr"
        command = "XMCPTHUKHO" if kho else "XMCPTHUBLOCK" if dwg else "XMCPTHU"
        # Đường dẫn trong ngoặc kép; dòng cuối thoát không lưu.
        script.write_text(f'(command "_.NETLOAD" "{DLL.as_posix()}")\n{command}\n_.QUIT\n_Y\n', encoding="ascii")
        env = {
            **os.environ,
            "XMCP_THU_OUT": str(out),
            "XMCP_THU_HANDLES": sys.argv[2] if len(sys.argv) > 2 and not kho else "",
            "XMCP_THU_KHO": str(Path(sys.argv[2]).resolve() if kho and len(sys.argv) > 2 else KHO),
        }
        args = [str(ACAD / "accoreconsole.exe"), "/s", str(script), "/l", "en-US"]
        if dwg:
            args[1:1] = ["/i", str(dwg)]
        run = subprocess.run(args, env=env, stdin=subprocess.DEVNULL, capture_output=True, timeout=110, check=False)
        if not out.exists():
            print(run.stdout.decode("utf-16-le", "replace")[-3000:])
            return 1
        text = out.read_text(encoding="utf-8")
        print(text)
        return 0 if "KẾT QUẢ: ĐẠT" in text else 1


if __name__ == "__main__":
    raise SystemExit(main())
