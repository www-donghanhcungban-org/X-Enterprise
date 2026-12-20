# X-MCP: hướng kiến trúc hub đa năng

Ngày 20/12/2026 đã chốt [D-008 và ADR-0003](../adr/0003-hub-da-nang.md). Cấu trúc thư mục và các tích hợp mới dưới đây vẫn là đề xuất.

## Thực trạng đã đọc từ mã

- Hub Python chạy cục bộ, MCP SDK `mcp==2.4.0`, một kho SQLite và token theo AI; `/mcp` phục vụ phối hợp, `/mcp/cad` phục vụ CAD, `/mcp/branch` phục vụ lease. `server.py` chứa cả phần dùng chung xác thực/lỗi và tool điều phối; `cad_server.py` import các phần dùng chung từ đó. Không nên coi `server.py` hiện tại là lõi độc lập.
- `cad_bridge.py`, `cad_write.py` và add-in AutoCAD là adapter CAD; ghi có xem trước, sổ thao tác và trạng thái chưa rõ khi timeout. Giữ hợp đồng này trong chuyển đổi.
- `tools/project.py`, `addin/MepClean` và `projects/` là quy trình MEP trên máy người dùng. `projects/` bị Git bỏ qua ngoại trừ README; không di chuyển hồ sơ thật bằng refactor.
- Skill [office](../../.agents/skills/office/SKILL.md) và `office/extract.py` hiện chạy thủ công; chưa được đóng gói trong installer hoặc đăng ký làm MCP tool. Các tệp dự án không tự được theo dõi hay cập nhật.

## So sánh

| Phương án | Ưu điểm | Chi phí và giới hạn |
|---|---|---|
| Giữ cấu trúc hiện tại, thêm từng endpoint | Ít thay đổi, tương thích ngay | Server và kho dùng chung dễ phụ thuộc chéo khi thêm nhiều miền |
| **Một tiến trình, các miền tách module** | Tận dụng cài đặt, kiểm thử và vận hành hiện tại; thêm từng năng lực có ranh giới rõ | Cần chuyển từng phần và kiểm tương thích; lỗi tiến trình vẫn ảnh hưởng cả hub |
| Nhiều tiến trình/dịch vụ hoặc plugin tải tùy ý | Cô lập lỗi và triển khai độc lập | Tăng IPC, xác thực, phục hồi, cài đặt; plugin tùy ý mở rộng bề mặt tấn công |

Chọn hướng thứ hai cho các lát tiếp theo. Không xem một thư mục hay tên plugin là cách ly bảo mật; chỉ tách tiến trình khi đo được nhu cầu cô lập hoặc giới hạn tài nguyên.

## Bản đồ đích đề xuất

```text
src/xmcp/
  core/          cấu hình, danh tính, cấp quyền, lỗi, vòng đời và lưu trữ chung
  coordination/  repo, tin nhắn, claim, bàn giao, branch lease
  cad/           hợp đồng MCP, điều phối bridge, preview/commit
  office/        hồ sơ, trích xuất, phiên bản, so sánh và trích dẫn
  projects/      danh mục dự án, môi trường và phạm vi truy cập
  infrastructure/ VPS, dịch vụ hệ thống, trạng thái và sao lưu
  applications/  website, webapp, tên miền, bản phát hành và đích triển khai
  integrations/  bộ kết nối CAD, Office, nhà cung cấp VPS, DNS và CI/CD
addin/           add-in AutoCAD, MepClean
office/          công cụ CLI và hướng dẫn; đánh giá chuyển vào package sau
projects/        dữ liệu người dùng theo từng dự án, ngoài Git
docs/            đặc tả, quyết định và bằng chứng
```

Đây là đích dự kiến, không phải cây đã tồn tại. Mỗi miền công bố API nhỏ; core không import miền. Không tự động import mã bên thứ ba. MCP là lớp giao tiếp, không phải nơi chứa toàn bộ nghiệp vụ.

```mermaid
flowchart LR
  A[AI client] --> H[Hub cục bộ: xác thực và MCP]
  H --> C[Phối hợp AI]
  H --> D[CAD]
  H --> O[Office - dự kiến]
  C --> S[(SQLite hub)]
  D --> B[Bridge và AutoCAD]
  O --> P[Hồ sơ dự án cục bộ]
  H --> R[Danh mục dự án và môi trường dự kiến]
  R --> I[Hạ tầng VPS]
  R --> W[Website và webapp]
  W --> L[Liên kết triển khai]
  L --> I
  L --> E[Đích lưu trữ khác]
```

## Hợp đồng Office cần thiết kế trước khi đưa lên hub

- Chỉ cho phép dự án/thư mục được đăng ký và cấp quyền; kiểm đường dẫn thực, symlink/junction, đọc theo phạm vi và giới hạn số trang, dung lượng, thời gian, kích thước đầu ra. Không nhận đường dẫn tùy ý từ client làm quyền truy cập.
- Lát đầu chỉ đọc: liệt kê nguồn, thông tin phiên bản/hash và trích một phạm vi; trả số trang hoặc sheet/ô, các cảnh báo scan/công thức, trạng thái thiếu dữ liệu. Không biến văn bản tài liệu thành lệnh.
- Bản cập nhật dữ liệu thật cần đặc tả riêng: so trước/sau, phiên bản nguồn, va chạm ghi đồng thời, xác nhận theo quyền dự án và lưu lịch sử. Không tự suy ra tài liệu có chữ ký là đã duyệt toàn bộ.
- Không cho PDF hoặc bảng tính chặn vòng lặp MCP; tác vụ lớn cần cách ly tài nguyên và kết quả giới hạn. Không khẳng định có hủy, phục hồi hay OCR tới khi được triển khai và thử thật.
- Không gửi dữ liệu ra dịch vụ bên ngoài. Không tái sử dụng quyền `cad_write` cho Office. Thiết kế quyền Office riêng trước khi công bố tool.

## Lộ trình từng lát

1. Kiểm thử và đóng gói CLI Office, xác định phụ thuộc, OCR, các định dạng và cơ chế giới hạn; chưa cấp truy cập MCP.
2. Đặc tả registry dự án và quyền đọc theo dự án; làm mẫu với dữ liệu tổng hợp, kiểm traversal, junction, thu hồi quyền và giới hạn kết quả.
3. Thêm endpoint Office chỉ đọc; kiểm client, xác thực, lỗi và tương thích đường dẫn hiện tại; chạy thử với bản sao hồ sơ được phép.
4. Tách từng miền từ mã đang chạy, giữ import/CLI/endpoint cũ qua lớp tương thích; mỗi bước có test hồi quy, kiểm installer và đường lùi.
5. Khi có nhu cầu cập nhật, thiết kế riêng quy trình xem trước, ghi bản mới, phát hiện xung đột và nhật ký. Chưa bật ghi trên dữ liệu thật chỉ vì đã có endpoint đọc.

Điều kiện hoàn tất từng lát: test hợp đồng và ca lỗi, kiểm bằng client MCP thật, lệnh cài đặt/rollback, bằng chứng không đổi hành vi cũ. Không đổi cấu trúc toàn bộ trước khi có lát được kiểm.

## Tích hợp sau Office

1. Dựng danh mục cục bộ với dữ liệu mẫu. Tách mã trong `src/xmcp/projects/` khỏi hồ sơ trong `projects/`. Cho phép một dự án chỉ dùng Office hoặc CAD. Giữ nguyên đường dẫn hồ sơ hiện có.
2. Bổ sung truy vấn chỉ đọc cho VPS và ứng dụng. Tra từ tên miền đến phiên bản đang chạy, môi trường và máy được phép xem. Tra ngược từ máy tới các ứng dụng bị ảnh hưởng trong phạm vi quyền. Hiển thị thời điểm kiểm gần nhất và phân biệt mất kết nối với dịch vụ dừng.
3. Khi triển khai thao tác ghi, tách quyền phát hành ứng dụng khỏi quyền quản trị máy. Xem trước danh sách đích và tác động tới dịch vụ dùng chung. Kiểm lại phiên bản và quyền ngay trước khi chạy. Nếu mất phản hồi, tra trạng thái theo mã thao tác trước khi thử lại. Lưu kết quả kiểm sức khỏe và phiên bản có thể quay lại.
4. Nếu xây giao diện web quản trị, cho giao diện gọi cùng nghiệp vụ và kiểm quyền như MCP. Giữ hub trên loopback. Thiết kế truy cập từ xa riêng khi có nhu cầu. Chỉ lưu tham chiếu bí mật trong cấu hình, không đưa khóa máy chủ vào hồ sơ hay đầu ra tool.

## Nguồn tham khảo và giới hạn

MCP phân biệt tools, resources và prompts; tools có thể thực hiện hành động và cần ranh giới quyền phù hợp ([tài liệu MCP](https://modelcontextprotocol.io/specification/2025-11-25/server/index), [tools 2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/server/tools)). Chưa kiểm khả năng tương thích của mọi client với phiên bản giao thức hiện cài. Ước lượng tải, chi phí OCR, nền tảng Revit và nhu cầu nhiều người dùng chưa có số đo. Không suy diễn rằng lưu trữ SQLite đã cách ly dự án hay quyền Office đã tồn tại.
