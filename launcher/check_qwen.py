"""Paired evaluation with actual Vulkan LoRA inference, using unseen tasks."""

import json
from pathlib import Path

import numpy as np

from launcher import delegate, eval_qwen, qwen_data
from launcher.qwen_head import HEAD
from launcher.qwen_native import Qwen
from launcher.train_qwen import OUTPUT

HOLDOUT = [
    (
        "MEP",
        "Sprinkler S-16 kho lạnh cần kiểu nào?",
        "S-16 kho lạnh đầu khô",
        "S-61 kho lạnh đầu thường",
        "S-16 kho lạnh 68 độ",
        "S-16 hành lang đầu hướng xuống",
        "S-16 kho lạnh đầu ướt",
    ),
    (
        "MEP",
        "Độ dốc ống thoát D114 khu kỹ thuật?",
        "D114 kỹ thuật 2%",
        "D140 kỹ thuật 5%",
        "D114 kỹ thuật dài 9 m",
        "D114 hành lang 1%",
        "D114 kỹ thuật 3%",
    ),
    (
        "AutoCAD",
        "Xref B-07 trạng thái trên mặt bằng?",
        "B-07 mặt bằng Loaded",
        "B-70 mặt bằng Attached",
        "B-07 mặt bằng tỉ lệ 1:50",
        "B-07 mặt cắt Unloaded",
        "B-07 mặt bằng Not Found",
    ),
    (
        "AutoCAD",
        "Hatch H-9 có diện tích bao nhiêu ở layout?",
        "H-9 layout 8 m²",
        "H-90 layout 6 m²",
        "H-9 layout ANSI31",
        "H-9 model 4 m²",
        "H-9 layout 9 m²",
    ),
    (
        "Revit",
        "Workset của AHU-84 trong tệp liên kết?",
        "AHU-84 liên kết workset Điều hòa",
        "AHU-48 liên kết workset Thông gió",
        "AHU-84 liên kết tầng hầm",
        "AHU-84 tệp chính workset Cơ khí",
        "AHU-84 liên kết workset Khác",
    ),
    (
        "Revit",
        "Số va chạm tuyến T-19 khi kiểm với dầm?",
        "T-19 với dầm 0 lỗi",
        "T-91 với dầm 8 lỗi",
        "T-19 với dầm kiểm lúc 9 giờ",
        "T-19 với sàn 3 lỗi",
        "T-19 với dầm 5 lỗi",
    ),
    (
        "Excel",
        "Đơn giá cáp CB-26 chưa thuế?",
        "CB-26 chưa thuế 47000 đồng",
        "CB-62 chưa thuế 94000 đồng",
        "CB-26 chưa thuế đã rà",
        "CB-26 sau thuế 51700 đồng",
        "CB-26 chưa thuế 49000 đồng",
    ),
    (
        "Excel",
        "Phiếu PX-80 bảng xuất do ai ký?",
        "PX-80 bảng xuất người ký Bình",
        "PX-08 bảng xuất người ký Lan",
        "PX-80 bảng xuất ngày 3/8",
        "PX-80 bảng nhập người ký Hà",
        "PX-80 bảng xuất người ký Nam",
    ),
]


def cases():
    for domain, q, rows, y in qwen_data.examples(HOLDOUT, 2026):
        yield domain, qwen_data.render(q, rows), y
    for task, text, _, y in eval_qwen.DEV + eval_qwen.HOLDOUT + eval_qwen.VALIDATION:
        if task == "select":
            yield "previous", text, y


def main():
    q = Qwen(HEAD)
    rows = list(cases())
    result = []
    try:
        for mode in ["base", "lora"]:
            if mode == "lora":
                q.attach(OUTPUT)
            for i, (domain, data, y) in enumerate(rows):
                h, z = q.encode(delegate.prompt("select", data))
                if not np.isfinite(z).all():
                    raise ValueError("bad logits")
                raw = "ABCDX"[z.argmax()]
                got = "X" if delegate.conflicting_values(data, raw) else raw
                result.append(dict(mode=mode, i=i, domain=domain, target=y, raw=raw, got=got))
                if i % 16 == 15:
                    print(mode, i + 1, flush=True)
            for domain in ["MEP", "AutoCAD", "Revit", "Excel", "previous"]:
                items = [r for r in result if r["mode"] == mode and r["domain"] == domain]
                print(
                    mode,
                    domain,
                    len(items),
                    "correct",
                    sum(r["got"] == r["target"] for r in items),
                    "wrong source",
                    sum(r["got"] not in (r["target"], "X") for r in items),
                    flush=True,
                )
            Path(".build/qwen_compare.json").write_text(json.dumps(result, indent=1))
    finally:
        q.close()


if __name__ == "__main__":
    main()
