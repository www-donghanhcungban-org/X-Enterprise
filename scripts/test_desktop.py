"""Dựng ứng dụng desktop và chạy các lớp test song song, mỗi lớp một tiến trình.

python scripts/test_desktop.py                 kiểm
python scripts/test_desktop.py --shots THƯ_MỤC  kiểm và ghi ảnh các màn hình
"""

import argparse
import json
import os
import re
import shutil
import subprocess
import sys
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TESTS = ROOT / "desktop/XEnterprise.Tests"


def main() -> None:
    parser = argparse.ArgumentParser(
        description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter
    )
    parser.add_argument("--shots", type=Path)
    args = parser.parse_args()
    dotnet = shutil.which("dotnet")
    if not dotnet:
        raise SystemExit("Cần .NET SDK 10 trên PATH")
    subprocess.run([sys.executable, ROOT / "scripts/sync_xtyping.py", "--check"], check=True)  # noqa: S603 - lệnh cố định, không qua shell
    # Đúng các gói đã ghim trong packages.lock.json, kèm mã băm.
    subprocess.run([dotnet, "restore", TESTS, "--locked-mode"], check=True)  # noqa: S603 - lệnh cố định, không qua shell
    subprocess.run([dotnet, "build", TESTS, "--no-restore", "--nologo", "-v", "q"], check=True)  # noqa: S603 - lệnh cố định, không qua shell

    env = {**os.environ, "NO_COLOR": "1"}
    if args.shots:
        env["XE_SHOTS"] = str(args.shots.resolve())
    library = TESTS / "bin/Debug/net10.0/XEnterprise.Tests.dll"
    # Hỏi chính bộ test đã dựng. Đọc tên lớp từ mã từng bỏ sót một lớp khai "public sealed class".
    listed = subprocess.run(  # noqa: S603 - lệnh cố định, không qua shell
        [dotnet, library, "-list", "classes/json"], check=True, capture_output=True, encoding="utf-8"
    )
    classes = json.loads(listed.stdout)
    if not classes:
        raise SystemExit("Không tìm thấy lớp test nào")

    def run(name: str) -> tuple[str, int, str]:
        done = subprocess.run(  # noqa: S603 - lệnh cố định, không qua shell
            [
                dotnet,
                library,
                "-class",
                name,
            ],
            capture_output=True,
            text=True,
            encoding="utf-8",
            env=env,
            timeout=300,
        )
        return name, done.returncode, done.stdout + done.stderr

    failed = False
    passed = ignored = 0
    with ThreadPoolExecutor(min(4, os.cpu_count() or 1)) as pool:
        for name, code, output in pool.map(run, classes):
            found = re.search(r"Total: (\d+).*?Skipped: (\d+)", output)
            total, skipped = (int(found[1]), int(found[2])) if found else (0, 0)
            title = name.rpartition(".")[2]
            # Lớp bị lọc sai tên chạy 0 bài và vẫn trả 0: coi là hỏng.
            if code != 0 or not total:
                failed = True
                print(f"ĐỎ  {title}: {total if found else '?'} bài")
                print(output)
                continue
            passed += total - skipped
            ignored += skipped
            if skipped == total:
                print(f"bỏ qua  {title}: cả {total} bài")
            else:
                print(f"đạt  {title}: {total - skipped} bài" + (f", bỏ qua {skipped}" if skipped else ""))
    print(f"Tổng: {passed} bài đạt, {ignored} bài bỏ qua" + (", có lớp ĐỎ" if failed else ""))
    raise SystemExit(1 if failed else 0)


if __name__ == "__main__":
    main()
