"""So bản đã cài với danh sách X-Enterprise-Files-<phiên bản>.json. Chỉ đọc, không sửa hay xoá gì.

Chạy trên máy thử cô lập, dùng ngay Python trong bản cài:
  <thư mục cài>\\python\\python.exe -B kiem-sau-cai.py <danh sách.json> --app <thư mục cài> --che-do sach

Chế độ:
  sach    cài với /SKIPSYSTEM=1 vào thư mục mới: thư mục cài chỉ có đúng tệp trong danh sách
  day-du  cài thường hoặc nâng cấp: so các thư mục thành phần, không đọc dữ liệu hub nằm cạnh
  da-go   sau khi gỡ: không còn tệp nào của gói
Mã thoát 0 là khớp, 1 là lệch, 2 là không đọc được đầu vào.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import os
import sys
from pathlib import Path

# Thư mục chỉ do bộ cài ghi. Tệp lạ trong đó là lỗi. Ngoài đó là dữ liệu người dùng hoặc add-in khác.
OWNED = (
    "{app}/python/",
    "{app}/desktop/",
    "{app}/launcher/",
    "{app}/revit-ownership/",
    "{userappdata}/Autodesk/ApplicationPlugins/XmcpBridge.bundle/",
    "{userappdata}/Autodesk/Revit/Addins/2024/XMEP/",
)


def walk(name: str, folder: Path) -> list[str]:
    found = []
    for top, dirs, files in os.walk(folder):
        links = [item for item in dirs if Path(top, item).is_symlink() or Path(top, item).is_junction()]
        for item in (*files, *links):
            found.append(name + Path(top, item).relative_to(folder).as_posix())
    return sorted(found)


def is_cache(name: str, files: dict[str, dict[str, str]]) -> bool:
    """Tệp .pyc do Python tự tạo từ một mô-đun có trong danh sách."""
    folder, _, item = name.rpartition("/__pycache__/")
    return bool(folder) and item.endswith(".pyc") and f"{folder}/{item.split('.')[0]}.py" in files


def compare(record: dict[str, object], roots: dict[str, Path], mode: str) -> list[str]:
    files: dict[str, dict[str, str]] = record["files"]  # type: ignore[assignment]

    def locate(name: str) -> Path:
        top, rest = name.split("/", 1)
        return roots[top] / rest

    if mode == "da-go":
        return [f"còn sót: {name}" for name in files if locate(name).exists()]
    required = {"always"} if mode == "sach" else {"always", "system"}
    problems = []
    for name, item in files.items():
        if mode == "sach" and item["when"] != "always":
            continue
        path = locate(name)
        if not path.is_file():
            if item["when"] in required:
                problems.append(f"thiếu: {name}")
        elif hashlib.sha256(path.read_bytes()).hexdigest() != item["sha256"]:
            problems.append(f"khác: {name}")
    allowed = {name for name, item in files.items() if mode != "sach" or item["when"] == "always"}
    for folder in ("{app}/",) if mode == "sach" else OWNED:
        for name in walk(folder, locate(folder)):
            if name not in allowed and not (mode == "day-du" and is_cache(name, files)):
                problems.append(f"thừa: {name}")
    return problems


def main() -> int:
    sys.stdout.reconfigure(encoding="utf-8")  # type: ignore[union-attr]
    parser = argparse.ArgumentParser()
    parser.add_argument("danh_sach", type=Path)
    parser.add_argument("--app", type=Path, required=True)
    parser.add_argument("--appdata", type=Path, help="Thư mục Roaming của tài khoản thử, mặc định lấy từ APPDATA")
    parser.add_argument("--che-do", choices=("sach", "day-du", "da-go"), required=True)
    args = parser.parse_args()
    appdata = args.appdata or Path(os.environ.get("APPDATA", ""))
    if args.che_do != "sach" and not appdata.is_absolute():
        parser.error("Thiếu --appdata")
    if args.che_do != "da-go" and not args.app.is_dir():
        parser.error("Không thấy thư mục cài")
    try:
        record = json.loads(args.danh_sach.read_text(encoding="utf-8"))
        problems = compare(record, {"{app}": args.app, "{userappdata}": appdata}, args.che_do)
    except (OSError, ValueError, KeyError) as error:
        print("Không kiểm được:", error)
        return 2
    print(*problems, sep="\n", end="\n" if problems else "")
    print(f"{record['version']} {record['revision']}: {len(record['files'])} tệp trong danh sách, {len(problems)} điểm lệch")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
