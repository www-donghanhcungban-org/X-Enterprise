# GO/NO-GO — X-Enterprise v0.7.0

subject: content 68f9f1f754461f577a0ea34646b6e83729cf47587cfc81f5aea71c330e729451

## 1. Kết quả nghiệm thu

Commit ứng viên: `6157d4fe6c807d2ffffa7046faf1e03695f7d987`.

- `release-check`: không hàng BLOCKER nào FAIL, chỉ chờ chữ ký.
- 2 Gate và 68 lệnh Blueprint đạt (`loop verify --all`).
- CI trên commit ứng viên đạt: ci, codeql, dependency-audit, readme-smoke, secret-scan.
- Sổ audit đạt `audit check --strict`.

## 2. Phạm vi

Hub, ứng dụng desktop Windows, add-in AutoCAD 2026 và kho block. X-MEP không nằm trong bộ cài này.

| Tệp | SHA-256 |
|---|---|
| X-Enterprise-Setup-0.7.0.exe | `1c0f802833048b31a468be326ff039b36aee3ab6475c8bcaa1462d0c6c425d62` |
| XMCP-Setup-0.7.0.exe | `1c0f802833048b31a468be326ff039b36aee3ab6475c8bcaa1462d0c6c425d62` |
| X-Enterprise-Bridge-0.7.0.zip | `363ee5950dd31528f05ea729227fc0218f401ef34335ab5b266867e68a93a466` |

## 3. Điều chưa được chứng minh

- Chưa cài sạch, nâng cấp, gỡ hay quay lui bằng đúng ba tệp trên. Lượt thử T-112 ngày 29/12/2026 dùng gói cũ hơn, T-148 chưa xong.
- Chưa thử trên cửa sổ AutoCAD và Revit thật cho phần sửa của đợt này.
- Bộ cài chưa ký số.

## 4. Rủi ro còn lại

- Chấp nhận đến 31/01/2027 (D-080): phần bridge chặn lệnh tệp chạm kho (T-144) và lệnh chuyển phạm vi bộ nhớ cũ (T-145).
- X-Launch: trong Windows Terminal cửa sổ không tự đóng sau Enter hoặc Ctrl+C; lệnh có `break` ngoài vòng lặp làm cửa sổ đóng ngay (AUD-CODE-042, 043).
- Tệp `.rfa` trong repo công khai còn đường dẫn tài khoản máy (AUD-SEC-020). Lịch sử git còn bản cũ có tên dự án thật.
- Pillow có một cảnh báo mức trung bình, chỉ dùng khi kiểm thử (AUD-DEP-006).

Quay lui: gỡ 0.7.0 rồi cài lại v0.6.0. Xem [RUNBOOK](RUNBOOK.md) trước khi quay lui vì 0.7.0 đổi nơi chứa hồ sơ.

## 5. Ký

| Vai trò | Tên | Quyết định | Ngày |
|---|---|---|---|
| Chủ dự án | Đồng Hành Cùng Bạn | GO | 2027-01-02 |
