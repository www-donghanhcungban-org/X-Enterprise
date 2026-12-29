"""Tạo báo cáo đối soát từ cặp nguồn giả M1 trên máy."""

import argparse
import json
import os
import tempfile
from datetime import UTC, datetime
from pathlib import Path
from uuid import uuid4

from mep_compare import preview
from mep_sample import sample


def export_sample(target, *, cancelled=None):
    target = Path(target)
    with sample() as (cad, order):
        result = preview(cad, order)
        rows = result.rows
        report = {
            "run_id": str(uuid4()),
            "created_utc": datetime.now(UTC).isoformat(),
            "confirmed_by": None,
            "sample": "M1",
            "counts": {
                key: sum(row["status"] == key for row in rows)
                for key in ("matched", "cad_only", "order_only", "review")
            },
            "rows": rows,
        }
        # Công bố bằng liên kết cứng cùng thư mục để tạo mới nguyên tử.
        # Nếu hệ tệp không hỗ trợ thì báo lỗi, không chuyển sang ghi đè.
        with tempfile.TemporaryDirectory(dir=target.parent, prefix=".mep-") as temp:
            staged = Path(temp) / "report.json"
            with staged.open("x", encoding="utf-8") as stream:
                json.dump(report, stream, ensure_ascii=False, indent=2, allow_nan=False)
                stream.flush()
                os.fsync(stream.fileno())
            result.confirm()
            if cancelled and cancelled():
                raise InterruptedError("Đã hủy xuất báo cáo")
            os.link(staged, target)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path, help="Đường dẫn JSON mới trong thư mục đã có")
    args = parser.parse_args()
    try:
        export_sample(args.output)
    except FileExistsError:
        parser.exit(1, "Tệp đã tồn tại. Chọn tên mới.\n")
    except (OSError, ValueError) as error:
        parser.exit(1, f"Không thể xuất báo cáo. {error}\n")
    print(args.output)


if __name__ == "__main__":
    main()
