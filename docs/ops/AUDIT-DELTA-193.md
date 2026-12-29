# Rà thay đổi tới cf1a932 ngày 29/12/2026

Ba lượt rà độc lập bao phủ chín nhóm có thay đổi theo `python .xtemplates/scripts/xt.py audit plan --status docs/ops/AUDIT-STATUS.md`. Phạm vi từ 3213365, riêng phụ thuộc từ 9037226 và CI từ 1a59cb0. Không có phát hiện nghiêm trọng mới.

- MEP và nghiệm thu (ARCH, SEC, CODE, TEST, DOC, XFEAT). 35 bài `unittest discover -s tools -p "test_mep*.py"` đạt. Ba bản ghi khớp [nhật ký Windows](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52482717988). Phát hiện kiểm định dạng vẫn chấp nhận lượt và mã băm giả. [PR 193](https://github.com/www-donghanhcungban-org/X-Enterprise/pull/193) đã ghim các giá trị gốc trong tests/test_upgrade_evidence.py.
- Trình cập nhật và đóng gói (ARCH, SEC, CODE, DEP, DOC, TEST, XFEAT). `unittest tests.test_release_assets tests.test_baseline` đạt 20 bài. Cài thử từ ea0ef59 khớp 1.805 tệp và 4 tệp add-in. Pillow chỉ thuộc nhóm dev, ngoại lệ trong security-exceptions.json giữ nguyên.
- Quy trình và hướng dẫn (CI, SEC, DOC, HAR). 43 bài kiểm phát hành và tài liệu đạt. `doctor --json` qua Git Bash đạt. [CI nghiệm thu](https://github.com/www-donghanhcungban-org/X-Enterprise/actions/runs/52498497491) đạt. Workflow 0.6.0 yêu cầu hai tệp. Trước công bố phải đổi sang ba tệp, kiểm mã băm và nguồn đã ký.

Chưa thử tích hợp AutoCAD trên máy khách. Bản cài chưa ký số. Khi cắt bản cần dựng lại từ commit đã ký.
