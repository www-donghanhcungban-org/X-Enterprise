---
title: Gói web-app-ts — ứng dụng web nghiệp vụ, khai báo tài nguyên một lần
kind: index
updated: 2026-12-25
---

# Gói `web-app-ts`

> Next.js, React, Tailwind, Base UI, Better Auth, Kysely và PostgreSQL. Khai một tài nguyên ở một tệp thì có bảng, danh sách, tìm
> kiếm, form, kiểm dữ liệu, quyền theo vai trò, cô lập tổ chức và nhật ký. Lý do chọn nền:
> ADR-0192 của khung. Phiên bản nằm ở `starter/package.json`, hạn hỗ trợ ở `pack.json`.

Cần API cho bên thứ ba, worker nền hoặc hợp đồng OpenAPI thì dùng [`web-api-ts`](../web-api-ts/README.md).

## Bắt đầu

```bash
pnpm install --frozen-lockfile
pnpm dev
```

Mở <http://localhost:3000/>, tạo tài khoản rồi đặt tên tổ chức. Không cần Docker hay tệp `.env`: bản dev chạy PostgreSQL nhúng (PGlite) và
giữ dữ liệu ở `.data/`. Xoá thư mục đó là làm lại từ đầu. Mở lại `pnpm dev` thì phải đăng nhập lại, vì khoá ký phiên của bản dev sinh mới mỗi lần.

## Thêm một tài nguyên

1. Tạo `src/resources/orders.ts` theo mẫu `customers.ts`, rồi thêm vào danh sách ở `src/resources/index.ts`.
2. Chạy `pnpm db:new orders` để sinh migration, đọc lại rồi commit.
3. Mở lại `pnpm dev`: mục mới có ở thanh bên.

```ts
export const orders = defineResource({
  name: "orders",
  label: "Đơn hàng",
  singular: "đơn hàng",
  fields: {
    code: text("Mã đơn", { max: 30 }),
    ordered_on: date("Ngày đặt"),
    total: money("Tổng tiền"),
    status: choice("Trạng thái", { draft: "Nháp", paid: "Đã trả" }),
    remark: note("Ghi chú", { optional: true }),
  },
  search: ["code"],
  access: { read: ["owner", "staff", "viewer"], write: ["owner", "staff"], remove: ["owner"] },
});
```

Đổi một trường đã có: sửa khai báo, rồi tự viết migration `ALTER TABLE` mới, tên dạng `0003_doi_truong.sql`. `pnpm test` đỏ khi bảng và khai báo lệch nhau. Màn cần bố cục riêng thì tạo
trang của nó trong `src/app/(app)/`: đọc bằng `listRecords`, ghi bằng `saveAction` và `removeAction`, dùng component ở `src/components/ui/`. Tham số `openedIn` của hai hàm ghi lấy từ
`useShownOrg()` trong component phía trình duyệt; lấy từ trang thì `pnpm typecheck` đỏ, vì màn hình còn ghi tổ chức cũ mà dữ liệu đã vào tổ chức mới.

Migration sửa dữ liệu có sẵn phải tạm bỏ ép RLS với chủ bảng, trong cùng tệp. Thiếu bước này thì máy dev vẫn xanh nhưng máy chủ thuê báo
`app.org_id chưa đặt`, vì tài khoản quản trị ở đó không phải superuser:

```sql
ALTER TABLE customers NO FORCE ROW LEVEL SECURITY;
UPDATE customers SET status = 'paused' WHERE debt > 0;
ALTER TABLE customers FORCE ROW LEVEL SECURITY;
```

## Bảo đảm gì, kiểm ở đâu

| Phần | Tệp | Test |
|---|---|---|
| Cô lập tổ chức | `src/server/db.ts` `withOrg`, `migrations/` | RLS bật và ép ở mọi bảng nghiệp vụ; quên ngữ cảnh thì lỗi, không trả rỗng (`records.test.ts`, `schema.test.ts`) |
| Tài khoản cơ sở dữ liệu | `assertSafeAccount` | ứng dụng không khởi động khi `DATABASE_URL` là tài khoản đọc được mọi tổ chức (`schema.test.ts`) |
| Quyền | `src/server/records.ts`, `actions.ts` của trang | kiểm ở máy chủ trong từng hàm đọc, ghi, xoá; vai trò đọc lại ở mỗi yêu cầu; màn hình còn ghi tổ chức cũ thì không lưu được vào tổ chức mới (`records.test.ts`, `auth.test.ts`, `actions.test.ts`, `app_flow.py`) |
| Hai người cùng sửa | cột `version` | người lưu sau được báo, không đè (`records.test.ts`) |
| Nhật ký | bảng `audit_log` | chỉ thêm được; chỉ ghi tên trường thật sự đổi, không ghi giá trị (`records.test.ts`) |
| Đăng nhập | `src/server/auth.ts` | sai mật khẩu và email lạ trả giống nhau; giới hạn số lần theo địa chỉ mạng; nhật ký không ghi email; chặn yêu cầu từ trang khác; đăng xuất huỷ phiên (`auth.test.ts`) |
| Migration | `src/server/migrate.ts` | mỗi tệp một giao dịch, chạy lại không làm gì, tệp đã áp mà bị sửa thì dừng (`schema.test.ts`) |
| Giao diện | `src/components/ui/`, `src/app/globals.css` | luồng đầy đủ ở máy tính, chế độ tối và điện thoại, kèm axe (`tests_e2e/app_flow.py`) |

`pnpm test` dùng PostgreSQL nhúng. Đặt `TEST_DATABASE_URL` tới một PostgreSQL chỉ dành cho test, bằng tài khoản superuser, thì cùng bộ test chạy trên máy chủ
thật. CI của khung chạy cả hai, rồi bỏ lần lượt từng lớp bảo vệ trong `mutants.json` và đòi bộ test phải đỏ đúng chỗ.

Bài kiểm trình duyệt cần Python và Playwright: `python3 tests_e2e/app_flow.py --url http://localhost:3000` khi `pnpm dev` đang chạy.
Bài này dùng hết phần lớn giới hạn đăng nhập, nên chạy lại thì đợi một phút; quá ba lượt trong một giờ thì xoá `.data/` rồi mở lại.

## Đổi giao diện

Màu và phông khai ở đầu `src/app/globals.css`, có cả hai chế độ sáng và tối. Component gọi tên theo vai trò (`bg-surface`, `text-muted`), nên đổi thương
hiệu chỉ sửa tệp đó. `python3 .xtemplates/scripts/xt.py reuse-check --strict` đỏ khi mã mới tự viết nút, viết màu cứng hay chép lại một đoạn dài.

## Triển khai

Biến môi trường của ứng dụng:

| Biến | Nội dung |
|---|---|
| `DATABASE_URL` | tài khoản riêng của ứng dụng, tạo theo mục dưới |
| `BETTER_AUTH_URL` | địa chỉ công khai, ví dụ `https://quanly.congty.vn` |
| `BETTER_AUTH_SECRET` | ít nhất 32 ký tự ngẫu nhiên, ví dụ `openssl rand -hex 32` |

Thiếu biến nào hoặc dùng nhầm tài khoản quản trị thì tiến trình dừng ngay khi khởi động và ghi lý do ra log.

1. Áp migration bằng tài khoản quản trị: `MIGRATION_DATABASE_URL=… pnpm migrate`. Muốn lưu lại thì để ở `.env.migration`, đừng để ở `.env`: Next.js chép
   `.env` vào bản dựng nên khoá quản trị sẽ lên máy chủ.
2. Lần đầu, tạo tài khoản cho ứng dụng:

   ```sql
   CREATE ROLE web LOGIN PASSWORD '…';
   GRANT app_auth TO web;
   GRANT app_rw TO web WITH INHERIT FALSE, SET TRUE;
   ```

3. `pnpm build`, chép thư mục `.next/standalone/` lên máy chủ rồi chạy `node server.js` trong đó. Đặt
   `HOSTNAME=127.0.0.1` khi reverse proxy ở cùng máy; mặc định ứng dụng nghe mọi địa chỉ. Proxy ở máy khác thì tường lửa chỉ mở cổng cho proxy. Ai gọi
   thẳng được cổng ứng dụng thì tự khai địa chỉ mạng và đoán mật khẩu không giới hạn. `PORT` chọn cổng, mặc định 3000.
4. Đặt sau reverse proxy có HTTPS. Proxy phải làm hai việc:
   - **Ghi đè** `x-forwarded-for` bằng địa chỉ thật của khách; chuyển tiếp nguyên giá trị khách gửi thì giới hạn đăng nhập bị lách.
   - Giữ tên miền và cổng khách gọi (nginx: `proxy_set_header Host $http_host;`). Thiếu dòng này thì đăng nhập được nhưng mọi nút lưu, xoá đều lỗi, vì Next.js so tên
     miền với nguồn gốc của yêu cầu.
5. `GET /readyz` trả 200 khi nối được cơ sở dữ liệu.

`app_rw` và `app_auth` là vai trò của cả cụm PostgreSQL. Nhiều ứng dụng dùng chung cụm thì ở mỗi database chạy `REVOKE CONNECT ON DATABASE <tên> FROM PUBLIC` và
chỉ cấp `CONNECT` cho tài khoản của ứng dụng đó.

## Giới hạn đã biết

- Chưa gửi email nên chưa có xác minh email, quên mật khẩu và lời mời thành viên. Thêm người vào tổ chức: người
  đó tạo tài khoản trước, rồi quản trị chạy `INSERT INTO members (org_id, user_id, role) SELECT '<mã tổ chức>', id, 'staff' FROM "user" WHERE email = '…'`.
  Chỉ chạy khi chính người đó xác nhận vừa đăng ký được. Nếu họ bị báo email đã có tài khoản thì dừng: người khác đã đăng ký bằng email đó.
- Chưa có màn đổi tổ chức: người thuộc nhiều tổ chức làm việc ở tổ chức được thêm vào gần nhất.
- Màn đăng ký cho biết email đã có tài khoản hay chưa. Giấu được điều này thì phải gửi email.
- Giới hạn đăng nhập tính theo địa chỉ mạng, chưa khoá theo tài khoản (`BE-AUTH-003`). Một địa chỉ được 5 lượt đăng nhập, đếm lại
  sau 60 giây không ai đăng nhập; đăng ký được 10 lượt, đếm lại sau một giờ không ai đăng ký. Văn phòng dùng chung một địa chỉ thì tính chung. Cần nới thì sửa `customRules` ở `src/server/auth.ts`. Ngoài ra cookie phiên dùng tiền tố `__Secure-`, chưa phải `__Host-` (`BE-AUTH-004`). Vì vậy
  gói không khai hai ID này.
- CSP cho phép script nội tuyến vì Next.js chèn script vào trang; dùng nonce thì mọi trang phải dựng động.
- Danh sách phân trang bằng `OFFSET` và tìm bằng `ILIKE`. Bảng lớn hơn khoảng vài trăm nghìn dòng mỗi tổ chức cần chỉ mục `pg_trgm` và phân trang theo khoá.
- Migration chỉ đi tới. Lùi bằng một migration mới, hoặc khôi phục bản sao lưu.
- Trường mới kiểu tệp, quan hệ giữa hai tài nguyên hay phép tính cần tự viết; khai báo không cố làm mọi thứ.
