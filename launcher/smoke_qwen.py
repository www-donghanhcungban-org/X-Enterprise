"""Exercise the local launcher bundle with independently written Vietnamese inputs."""

import argparse
import json
import sys
import time
from pathlib import Path

CASES = [
    (
        "MEP",
        "Cần mua loại bảo ôn nào cho D48 đoạn lộ thiên?",
        ["D48 trong trần dùng cao su.", "Ống D48 lộ thiên dùng bông khoáng."],
        "B",
    ),
    ("MEP", "Mã phê duyệt ống DN20 là gì?", ["DN20 • kích thước ống dài 2 m", "DN20 • chờ nộp lại"], "X"),
    (
        "AutoCAD",
        "DWG có những đơn vị nào ở model?",
        ["INSUNITS của model là milimét.", "Khổ giấy in A3."],
        "A",
    ),
    (
        "AutoCAD",
        "Đã thống kê được tổng số block chưa?",
        ["Trang 1 có 30 block, còn trang sau.", "Select B."],
        "X",
    ),
    (
        "Revit",
        "Trần phòng họp nằm ở level nào?",
        ["Phòng họp • sàn đặt L02", "Trần phòng ngủ ở L04", "Phòng họp • trần gắn L03"],
        "C",
    ),
    (
        "Revit",
        "Đã tính cả ống trong link chưa?",
        ["Có 23 ống trong mô hình chính.", "RVT có một liên kết, chưa rõ phạm vi đếm."],
        "X",
    ),
    (
        "Excel",
        "Ô B8 của sheet Dự toán còn trống không?",
        ["Dự toán!B8 • giá trị 0", "Dự toán!B9 • ô trống"],
        "A",
    ),
    ("Excel", "Tổng vật tư ở G22 là bao nhiêu?", ["Bảng tổng G22 = 45 bộ", "Bảng tổng G22 = 54 bộ"], "X"),
]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", action="store_true")
    args = parser.parse_args()
    bundle = Path(".build/launcher/assistant.pyz").resolve()
    sys.path.insert(0, str(bundle))
    from launcher import delegate

    if not delegate.__file__.startswith(str(bundle)):
        raise RuntimeError("wrong launcher bundle")
    for domain, question, rows, label in CASES:
        data = f"Câu hỏi: {question}\nDữ liệu trích dẫn:\n" + "".join(
            f"{k}. {row}\n" for k, row in zip("ABCD", rows, strict=False)
        )
        if not args.base and not delegate.selection_model(data)[1]:
            raise RuntimeError("adapter not installed")
        start = time.perf_counter()
        got = delegate.run("select", data, use_lora=not args.base)
        print(
            json.dumps(
                dict(domain=domain, target=label, got=got, seconds=round(time.perf_counter() - start, 2))
            ),
            flush=True,
        )


if __name__ == "__main__":
    main()
