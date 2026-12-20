"""Compare structured tables using real Vulkan inference and disjoint fixtures."""

from launcher import delegate
from launcher.qwen_data import render
from launcher.qwen_head import HEAD
from launcher.qwen_native import Qwen
from launcher.train_qwen import OUTPUT

TABLES = [
    ("DN76 ở tầng 1 có bao nhiêu van?", "DN76", "Tầng", "Số van", ["2", "1", "10"], ["2", "0", "6"], "B"),
    ("DN76 ở tầng 8 có bao nhiêu van?", "DN76", "Tầng", "Số van", ["2", "1", "10"], ["2", "0", "6"], "X"),
    ("Màu layer CL-25 ở bản vẽ A?", "CL-25", "Bản vẽ", "Màu", ["A", "B", "C"], ["đỏ", "cam", "tím"], "A"),
    ("Nét layer CL-25 ở bản vẽ B?", "CL-25", "Bản vẽ", "Màu", ["A", "B", "C"], ["đỏ", "cam", "tím"], "X"),
    (
        "Revit AH-51 số lượng trong host?",
        "AH-51",
        "Vị trí",
        "Số lượng",
        ["link 1", "link 2", "host"],
        ["9", "14", "1"],
        "C",
    ),
    (
        "Revit AH-51 số lượng trong link 3?",
        "AH-51",
        "Vị trí",
        "Số lượng",
        ["link 1", "link 2", "host"],
        ["9", "14", "1"],
        "X",
    ),
    (
        "Đơn giá VL-33 tháng 5?",
        "VL-33",
        "Tháng",
        "Đơn giá",
        ["3", "4", "6", "5"],
        ["990", "850", "700", "640"],
        "D",
    ),
    (
        "Đơn giá VL-33 tháng 2?",
        "VL-33",
        "Tháng",
        "Đơn giá",
        ["3", "4", "6", "5"],
        ["990", "850", "700", "640"],
        "X",
    ),
    (
        "Đơn vị VT-91 trong dự toán?",
        "VT-91",
        "Bảng",
        "Đơn vị",
        ["dự toán", "tổng hợp", "nháp"],
        ["m", "bộ", "cái"],
        "A",
    ),
    (
        "Khu Tây dùng bao nhiêu quạt Q-30?",
        "Q-30",
        "Khu",
        "Số lượng",
        ["Bắc", "Nam", "Đông", "Tây"],
        ["0", "5", "1", "4"],
        "D",
    ),
    (
        "B-35 loại nào ngoài trời?",
        "B-35",
        "Vị trí",
        "Loại",
        ["trong nhà", "ngoài trời", "hầm"],
        ["IP20", "IP65", "IP44"],
        "B",
    ),
    ("Tủ DB-16 đặt tầng nào ở khối E?", "DB-16", "Khối", "Tầng", ["C", "E", "D"], ["4", "6", "3"], "B"),
]


def samples():
    for q, code, col, prop, keys, values, target in TABLES:
        rows = [f"Mã: {code} • {col}: {k} • {prop}: {v}" for k, v in zip(keys, values, strict=True)]
        yield render(q, rows), target


def main():
    model = Qwen(HEAD)
    try:
        for mode in ("base", "lora"):
            if mode == "lora":
                model.attach(OUTPUT)
            for i, (data, expected) in enumerate(samples()):
                _, scores = model.encode(delegate.prompt("select", data))
                print(mode, i, expected, "ABCDX"[scores.argmax()], flush=True)
    finally:
        model.close()


if __name__ == "__main__":
    main()
