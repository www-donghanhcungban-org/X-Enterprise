"""So bản đã cài với danh sách X-Enterprise-Files-<phiên bản>.json. Chỉ đọc, không sửa hay xoá gì.

Chạy trên máy thử cô lập, dùng ngay Python trong bản cài:
  <thư mục cài>\\python\\python.exe -B kiem-sau-cai.py <danh sách.json> --app <thư mục cài> --che-do sach

Chế độ:
  sach    cài với /SKIPSYSTEM=1 vào thư mục mới: thư mục cài chỉ có đúng tệp trong danh sách
  day-du  cài thường hoặc nâng cấp: so các thư mục thành phần, không đọc dữ liệu hub nằm cạnh
  da-go   sau khi gỡ: không còn tệp nào của gói

Để khỏi báo đạt vì gõ sai đường dẫn, da-go không nhận --app. Thêm --ghi-bien-ban <tệp> ở lượt sach hoặc
day-du đạt, rồi chạy da-go với --bien-ban <tệp> bằng một Python khác (Python của bản cài đã bị gỡ).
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

    def fail(error: OSError) -> None:
        if not isinstance(error, FileNotFoundError):
            raise error

    for top, dirs, files in os.walk(folder, onerror=fail):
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
    parser.add_argument("--app", type=Path)
    parser.add_argument(
        "--appdata", type=Path, help="Thư mục Roaming của tài khoản thử, mặc định lấy từ APPDATA"
    )
    parser.add_argument("--che-do", choices=("sach", "day-du", "da-go"), required=True)
    parser.add_argument("--ghi-bien-ban", type=Path, help="Ghi đường dẫn đã kiểm đạt, dùng cho lượt da-go")
    parser.add_argument(
        "--bien-ban", type=Path, help="Biên bản của lượt đạt trước khi gỡ, bắt buộc với da-go"
    )
    args = parser.parse_args()
    removed = args.che_do == "da-go"
    if removed and (args.bien_ban is None or args.app or args.appdata or args.ghi_bien_ban):
        parser.error("da-go chỉ nhận --bien-ban")
    if not removed and (args.app is None or args.bien_ban):
        parser.error("sach và day-du cần --app, không nhận --bien-ban")
    try:
        record = json.loads(args.danh_sach.read_text(encoding="utf-8"))
        if not isinstance(record["files"], dict) or not record["files"]:
            raise ValueError("danh sách tệp rỗng hoặc sai cấu trúc")
        release = {"version": record["version"], "revision": record["revision"]}
        if removed:
            proof = json.loads(args.bien_ban.read_text(encoding="utf-8"))
            if {key: proof[key] for key in release} != release:
                raise ValueError("biên bản thuộc bản dựng khác")
            app, appdata = Path(proof["app"]), Path(proof["appdata"])
        else:
            app, appdata = args.app, args.appdata or Path(os.environ.get("APPDATA", ""))
        if not app.is_absolute() or not appdata.is_absolute() or not appdata.is_dir():
            raise ValueError("cần đường dẫn đầy đủ và thư mục Roaming có thật")
        if not removed and not app.is_dir():
            raise ValueError("không thấy thư mục cài")
        app, appdata = app.resolve(), appdata.resolve()
        print("Thư mục cài:", app)
        print("Thư mục Roaming:", appdata)
        problems = compare(record, {"{app}": app, "{userappdata}": appdata}, args.che_do)
        if args.ghi_bien_ban and not problems:
            if args.ghi_bien_ban.resolve().is_relative_to(app):
                raise ValueError("biên bản phải nằm ngoài thư mục cài")
            proof = {**release, "app": str(app), "appdata": str(appdata)}
            args.ghi_bien_ban.write_text(json.dumps(proof, ensure_ascii=False) + "\n", encoding="utf-8")
    except (OSError, ValueError, KeyError, TypeError, AttributeError) as error:
        print("Không kiểm được:", error)
        return 2
    print(*problems, sep="\n", end="\n" if problems else "")
    total = len(record["files"])
    print(
        f"{release['version']} {release['revision']}: {total} tệp trong danh sách, {len(problems)} điểm lệch"
    )
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
