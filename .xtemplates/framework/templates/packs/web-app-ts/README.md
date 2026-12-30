---
title: Gói web-app-ts — ứng dụng web nghiệp vụ, khai báo tài nguyên một lần
kind: index
updated: 2026-12-26
---

# Gói `web-app-ts`

**Giới hạn phiên đăng nhập.** Khi người dùng tạo tổ chức và thành chủ, phiên cũ vẫn còn hiệu lực.
Dự án cần tạo lại ID phiên khi đổi đặc quyền và kiểm mọi đường cấp quyền trước khi xác nhận BE-AUTH-004.
`SMTP_URL` chỉ nhận tham số truy vấn `name` (tên máy gửi) để tránh ghi đè cấu hình TLS.

> Next.js, React, Tailwind, Base UI, Better Auth, Kysely và PostgreSQL. Khai một tài nguyên ở một tệp thì có bảng, danh sách, tìm
> kiếm, form, kiểm dữ liệu, quyền theo vai trò, cô lập tổ chức và nhật ký. Lý do chọn nền:
> ADR-0192 của khung. Phiên bản nằm ở `starter/package.json`, hạn hỗ trợ ở `pack.json`.

Cần API cho bên thứ ba, worker nền hoặc hợp đồng OpenAPI thì dùng [`web-api-ts`](../web-api-ts/README.md).

## Bắt đầu

```bash
pnpm install --frozen-lockfile
pnpm dev
```

Mở <http://localhost:3000/>, bấm *Tạo tài khoản* và nhập email. Bản dev không gửi thư thật: mở liên kết in ở cửa sổ đang chạy `pnpm dev` (thư cũng nằm ở
`.data/mail/`), đặt mật khẩu rồi đặt tên tổ chức. Không cần Docker hay tệp `.env`: bản dev chạy PostgreSQL nhúng (PGlite) và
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

Đổi một trường đã có: sửa khai báo, rồi tự viết migration `ALTER TABLE` mới, tên dạng `0004_doi_truong.sql`. `pnpm test` đỏ khi bảng và khai báo lệch nhau. Màn cần bố cục riêng thì tạo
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
| Hộp thư trước | `src/server/inbox.ts`, `src/server/mail.ts`, `actions.ts` của `(auth)` | chỉ người mở được thư mới đặt được mật khẩu; email đã có và chưa có tài khoản nhận cùng câu trả lời, trước khi máy chủ biết có tài khoản hay không; mỗi hộp thư 3 thư và mỗi địa chỉ mạng 20 thư trong một giờ; liên kết dùng một lần, hạn một giờ; đặt mật khẩu xong thì phiên cũ và liên kết cũ hết hiệu lực, kể cả khi có người đang đăng nhập hay đổi mật khẩu bằng mật khẩu cũ đúng lúc đó; khoá đăng nhập được mở và số thư của hộp thư đó đếm lại từ đầu; thư ra khỏi máy phải mã hoá (`inbox.test.ts`, `mail.test.ts`) |
| Đăng nhập | `src/server/auth.ts` | sai mật khẩu và email lạ trả giống nhau; email chưa xác minh không vào được; giới hạn số lần theo địa chỉ mạng; nhật ký không ghi email; chặn yêu cầu từ trang khác; đăng xuất huỷ phiên; ở production mọi cookie có `__Host-` và Secure (`auth.test.ts`) |
| Khoá theo tài khoản | `src/server/sign-in-lock.ts`, migration `0003` | 10 lần thử trong 15 phút thì khoá 15 phút, dù từ nhiều địa chỉ mạng hay gửi cùng lúc; email không có tài khoản nhận đúng câu trả lời đó; khoá không bị kéo dài; máy từng đăng nhập đúng được đếm riêng nên người lạ không khoá được nó; đổi mật khẩu ăn chung bộ đếm này; bảng đếm không giữ email (`auth.test.ts`) |
| Migration | `src/server/migrate.ts` | mỗi tệp một giao dịch, chạy lại không làm gì, tệp đã áp mà bị sửa thì dừng (`schema.test.ts`) |
| Sao lưu, khôi phục | `src/server/backup.ts` | tệp chỉ chủ đọc được; chỉ khôi phục vào CSDL trống; kiểm lại RLS và quyền; không in mật khẩu (`backup.test.ts`, CI khôi phục sang cụm mới rồi đọc lại dữ liệu) |
| Giao diện | `src/components/ui/`, `src/app/looks/` | luồng đầy đủ ở máy tính, chế độ tối và điện thoại, kèm axe (`tests_e2e/app_flow.py`) |

CI của khung còn chạy bản production sau đúng `ops/prod/Caddyfile` của dự án (xem Triển khai), với chứng chỉ của CA thử, và đòi đỏ khi cấu hình bị sửa sai. Việc đó không
chứng minh DNS, tường lửa hay chứng chỉ công khai của tên miền thật.

`pnpm test` dùng PostgreSQL nhúng. Đặt `TEST_DATABASE_URL` tới một PostgreSQL chỉ dành cho test, bằng tài khoản superuser, thì cùng bộ test chạy trên máy chủ
thật. CI của khung chạy cả hai, rồi bỏ lần lượt từng lớp bảo vệ trong `mutants.json` và đòi bộ test phải đỏ đúng chỗ.

Bài kiểm trình duyệt cần Python và Playwright: `python3 tests_e2e/app_flow.py --url http://localhost:3000` khi `pnpm dev` đang chạy.
Bài này đọc liên kết từ `.data/mail/`. Ứng dụng đang gửi thư thật thì chỉ chỗ có thư bằng `--mail <thư mục>`.

## Đổi giao diện

Có ba bộ khởi đầu ở `src/app/looks/`, mỗi bộ có sáng và tối theo máy của người dùng. Đổi bộ bằng cách sửa một dòng `@import` ở
`src/app/globals.css`:

| Bộ | Dùng khi |
|---|---|
| `van-hanh.css` (mặc định) | nhiều dòng trên một màn, công cụ dùng cả ngày |
| `am.css` | nút và hàng cao, góc tròn, nơi vừa làm vừa tiếp khách |
| `thoang.css` | tiêu đề lớn có chân, nhiều khoảng trống, danh sách ít mà cần đọc kỹ |

Đây là điểm xuất phát, không phải diện mạo riêng của sản phẩm: sửa giá trị trong tệp đang dùng cho hợp thương hiệu
(phông chữ ở `--body-font` và `--title-font`). Component chỉ gọi tên theo vai
trò (`bg-surface`, `rounded-control`, `text-title`, `py-row`), nên không phải sửa component. Đổi màu thì chạy lại
`python3 .xtemplates/scripts/xt.py contrast src/app/looks/<bộ>.css --pairs src/app/contrast-pairs.txt`.
`python3 .xtemplates/scripts/xt.py reuse-check --strict` đỏ khi mã mới tự viết nút, viết màu cứng hay chép lại một đoạn dài.

Trạng thái hiện thành nhãn có chữ kèm màu khi khai sắc thái (`neutral`, `success`, `warning`, `danger`); không khai thì vẫn là chữ thường:

```ts
status: choice("Trạng thái", { draft: "Nháp", paid: "Đã trả" }, { tones: { paid: "success" } }),
```

## Triển khai

Biến môi trường của ứng dụng:

| Biến | Nội dung |
|---|---|
| `DATABASE_URL` | tài khoản riêng của ứng dụng, tạo theo mục dưới |
| `BETTER_AUTH_URL` | địa chỉ công khai, phải là HTTPS (trừ `localhost` và `127.0.0.1`), ví dụ `https://quanly.congty.vn` |
| `BETTER_AUTH_SECRET` | ít nhất 32 ký tự ngẫu nhiên, ví dụ `openssl rand -hex 32`; mọi tiến trình dùng chung một giá trị. Đổi giá trị thì mọi người đăng nhập lại, bộ đếm và mã của máy quen bắt đầu lại |
| `SMTP_URL` | máy chủ gửi thư, ví dụ `smtps://ten:matkhau@smtp.congty.vn` (cổng 465) hoặc `smtp://…:587`; máy chủ ở máy khác phải có TLS. Ký tự đặc biệt trong mật khẩu phải mã hoá phần trăm: `/` thành `%2F`, `#` thành `%23`, `?` thành `%3F`, `%` thành `%25` |
| `MAIL_FROM` | người gửi, ví dụ `Quản lý <khong-tra-loi@congty.vn>`; tên miền này cần bản ghi SPF, DKIM và DMARC, thiếu thì thư dễ vào mục thư rác |

Thử trước khi mở cho khách: `SMTP_URL=… MAIL_FROM=… pnpm mail:test ban@congty.vn`. Không gửi được thư thì không ai đăng ký hay đặt lại mật khẩu được, nên hãy
cảnh báo khi log có `mail_failed` hoặc `link_failed`; `code` đi kèm nêu lý do, ví dụ `EAUTH` là sai tài khoản của máy chủ thư.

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
   thẳng được cổng ứng dụng thì tự khai địa chỉ mạng và né được giới hạn theo địa chỉ; chỉ còn khoá theo tài khoản. `PORT` chọn cổng, mặc định 3000.
4. Đặt sau reverse proxy có HTTPS. Dự án mới có sẵn `ops/prod/Caddyfile`: trỏ tên miền về máy chủ, mở cổng 80 và 443, rồi chạy
   [Caddy](https://caddyserver.com/docs/install) bằng `APP_DOMAIN=quanly.congty.vn caddy run --config ops/prod/Caddyfile`. Người dùng thường trên Linux phải được cấp quyền nghe
   cổng 80, 443 trước (`sudo setcap cap_net_bind_service=+ep "$(command -v caddy)"`); chạy lâu dài thì dùng
   [dịch vụ systemd](https://caddyserver.com/docs/running) của Caddy: chép tệp vào `/etc/caddy/Caddyfile`, chạy `sudo systemctl edit caddy` rồi thêm
   `[Service]` và `Environment=APP_DOMAIN=quanly.congty.vn`. Có CDN đứng trước thì làm theo ghi chú đầu tệp. Dùng proxy khác thì nó phải làm hai việc:
   - **Ghi đè** `x-forwarded-for` bằng địa chỉ thật của khách; chuyển tiếp nguyên giá trị khách gửi thì giới hạn theo địa chỉ bị lách.
   - Giữ tên miền và cổng khách gọi (nginx: `proxy_set_header Host $http_host;`). Thiếu dòng này thì đăng nhập được nhưng mọi nút lưu, xoá đều lỗi, vì Next.js so tên
     miền với nguồn gốc của yêu cầu.
5. `GET /readyz` trả 200 khi nối được cơ sở dữ liệu.

`app_rw` và `app_auth` là vai trò của cả cụm PostgreSQL. Nhiều ứng dụng dùng chung cụm thì ở mỗi database chạy `REVOKE CONNECT ON DATABASE <tên> FROM PUBLIC` và
chỉ cấp `CONNECT` cho tài khoản của ứng dụng đó.

## Sao lưu và khôi phục

Cần `pg_dump`, `pg_restore` và máy chủ từ PostgreSQL 17, bản công cụ không cũ hơn bản máy chủ. Đặt `MIGRATION_DATABASE_URL` của tài khoản superuser
trong `.env.migration` (quyền `chmod 600`), đừng gõ mật khẩu vào dòng lệnh.

```bash
pnpm db:backup app-2027-01-31.dump
pnpm db:restore app-2027-01-31.dump
```

- `db:backup` tạo tệp mới mà chỉ chủ đọc được, không đè tệp có sẵn. Tệp chứa dữ liệu khách và băm mật khẩu: chép ra máy khác, mã hoá khi cất.
  Gói không tự đặt lịch chạy hay xoá bản cũ.
- `db:restore` chỉ nhận CSDL vừa tạo, còn trống. Trỏ `MIGRATION_DATABASE_URL` sang đó, không phải CSDL đang chạy:
  `CREATE DATABASE app_moi;`. Lệnh tự dựng `app_rw`, `app_auth`, khôi phục trong một giao dịch, rồi kiểm và in số dòng từng bảng.
  Lệnh báo sai thì đừng dùng CSDL đó.
- Phần được kiểm: bảng nghiệp vụ bật và ép RLS, còn chính sách, `app_rw` đọc được; `audit_log` không sửa, xoá được; bảng đăng nhập chỉ
  `app_auth` dùng được; hai vai trò không `TRUNCATE` và không vượt được RLS. Nội dung chính sách, trigger và quyền khác chép nguyên từ CSDL
  nguồn, lệnh không xét chúng đúng hay sai. Mọi bảng, view, hàm trong CSDL mới thuộc về tài khoản chạy lệnh.
- Vai trò nào bạn cấp quyền thẳng trên bảng (ví dụ tài khoản báo cáo) thì tạo trong cụm mới trước khi chạy `db:restore`, nếu không lệnh lỗi.
- Tài khoản đăng nhập của ứng dụng và `REVOKE CONNECT` thuộc về cụm, không nằm trong bản sao lưu: làm lại theo mục Triển khai rồi mới trỏ `DATABASE_URL` sang.
- Mã ứng dụng mới hơn bản sao lưu thì chạy `pnpm migrate` sau khi khôi phục.
- Nên thử khôi phục định kỳ: bản sao lưu chưa khôi phục lần nào thì chưa dùng được.

## Dự án cài gói trước khi có luồng hộp thư

Khung không tự sửa mã của dự án đã cài. Bản cũ có `src/components/auth-form.tsx` hỏi mật khẩu ngay lúc đăng ký. Muốn chuyển sang luồng mới:

1. Có khoá đăng nhập theo tài khoản trước (`src/server/sign-in-lock.ts` và migration `sign_in_attempts`); chưa có thì chép cùng đợt, đánh số migration theo dự án.
2. Chép `src/server/{inbox,mail,auth,sign-in-lock}.ts`, `src/app/(auth)/`, `src/app/api/auth/`, `src/components/{auth-form,link-form,password-form}.tsx`, `scripts/send-test-mail.ts`,
   `tests_e2e/app_flow.py` và các tệp ở `test/`, giữ lại phần dự án đã tự sửa. Cài `better-auth` và `nodemailer` đúng bản ở `starter/package.json`, thêm lệnh `mail:test`. Không cần migration nào khác.
3. Đặt `SMTP_URL`, `MAIL_FROM` ở production và chạy `pnpm mail:test` **trước** khi triển khai: thiếu hai biến này thì bản mới không khởi động.
4. Tài khoản cũ chưa xác minh nên không đăng nhập được cho tới khi bấm *Quên mật khẩu* và đặt lại. Hãy báo trước cho người dùng. Đây là cách an toàn, vì trước đây ai cũng đăng ký
   được bằng email của người khác. Chỉ bỏ qua bước này cho người bạn biết chắc: `UPDATE "user" SET "emailVerified" = true WHERE email IN ('…')`.
5. Phiên đang mở của tài khoản cũ vẫn chạy tiếp. Muốn mọi người chứng minh hộp thư ngay thì chạy `DELETE FROM "session"` lúc triển khai.

## Giới hạn đã biết

- Chưa có lời mời thành viên. Thêm người vào tổ chức: người đó tạo tài khoản trước, rồi quản trị chạy
  `INSERT INTO members (org_id, user_id, role) SELECT '<mã tổ chức>', id, 'staff' FROM "user" WHERE email = '…' AND "emailVerified"`. Báo `INSERT 0 0` nghĩa là người đó chưa đặt mật khẩu.
- Chưa có màn đổi tổ chức: người thuộc nhiều tổ chức làm việc ở tổ chức được thêm vào gần nhất.
- Mỗi email nhập vào form tạo một dòng `"user"` chưa có mật khẩu, kể cả khi không ai mở thư. Dòng đó không đăng nhập được. Gói không tự dọn.
- Giới hạn thư theo hộp thư coi `ten+1@…` và `ten+2@…` là hai hộp thư; khi đó chỉ còn giới hạn theo địa chỉ mạng.
- Tắt máy chủ đột ngột (`kill -9`) ngay sau khi trả lời thì thư của lượt đó mất; người dùng xin lại.
- Người lạ gửi đều mười lần sai mỗi 15 phút vẫn giữ được một tài khoản bị khoá trên máy mới; máy từng đăng nhập đúng không bị ảnh hưởng. Trình duyệt nhớ
  một tài khoản: hai người dùng chung trình duyệt thì chỉ người đăng nhập sau cùng được tính là máy quen. Muốn mở khoá
  sớm: chủ tài khoản đặt lại mật khẩu, hoặc quản trị chạy `TRUNCATE sign_in_attempts` để xoá mọi bộ đếm, kể cả bộ đếm thư.
- Đổi mật khẩu thì các máy khác thôi là máy quen tới lần đăng nhập đúng kế tiếp; máy vừa đổi vẫn là máy quen. Phiên đang mở ở máy khác **không** tự hết:
  gói chưa có màn đổi mật khẩu, khi viết thì gửi `revokeOtherSessions: true` tới `/api/auth/change-password` để đăng xuất chúng.
  Trình duyệt không còn mã máy quen thì cũng không đổi được mật khẩu trong lúc tài khoản bị khoá: đợi khoá hết hạn hoặc đổi từ máy quen.
- Khoá theo tài khoản cho tối đa 960 lần đoán mỗi ngày, tính chung đăng nhập và đổi mật khẩu, và thêm chừng đó cho mỗi mã máy quen bị lộ. `BE-AUTH-003` và NIST
  SP 800-63B-4 còn đòi trần 100 lần sai liên tiếp; gói không làm, vì trần đó cho người lạ khoá hẳn tài khoản của người khác (ADR-0186 của khung). Vì vậy gói không khai ID này.
- Giới hạn theo địa chỉ mạng chạy song song với khoá trên. Một địa chỉ được 5 lượt đăng nhập, đếm lại
  sau 60 giây không ai đăng nhập. Văn phòng dùng chung một địa chỉ thì tính chung, cả 20 thư mỗi giờ. Cần nới thì sửa `customRules` ở `src/server/auth.ts` và `PER_ADDRESS` ở
  `src/server/inbox.ts`.
- CSP cho phép script nội tuyến vì Next.js chèn script vào trang; dùng nonce thì mọi trang phải dựng động.
- Danh sách phân trang bằng `OFFSET` và tìm bằng `ILIKE`. Bảng lớn hơn khoảng vài trăm nghìn dòng mỗi tổ chức cần chỉ mục `pg_trgm` và phân trang theo khoá.
- Migration chỉ đi tới. Lùi bằng một migration mới, hoặc khôi phục bản sao lưu.
- PostgreSQL thuê không cho tài khoản superuser thì dùng công cụ sao lưu của nhà cung cấp.
- Trường mới kiểu tệp, quan hệ giữa hai tài nguyên hay phép tính cần tự viết; khai báo không cố làm mọi thứ.
