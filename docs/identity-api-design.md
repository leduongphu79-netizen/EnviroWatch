# Identity API Service — Thiết kế (Phase 1)

> **Trạng thái: thiết kế đã được chủ dự án duyệt (2026-11-07), quyết định ở §18.** Chỗ nào §18 khác thân tài liệu thì §18 thắng.
> Khuôn mẫu: `docs/environmental-api-design.md` (Npgsql trực tiếp, bootstrapper, `/api/v1`, ProblemDetails, 4 tầng),
> `docs/notification-service-design.md` (lược đồ `subscriptions`, seed, che email, `LogLeakTests`).
> Contracts (`EnviroWatch.Contracts`) **không thay đổi**. Mọi chỗ cần event mới đều là câu hỏi mở (§9, §17).
> Không có giá trị bí mật nào trong tài liệu này. Mọi khóa / mật khẩu chỉ được nhắc bằng **tên biến**.

## 1. Phạm vi

```
                                  ┌──────────────────────── Identity.Api (:5001 → 8080) ────────────────────────┐
Vue / curl ──▶ Gateway :5000 ────▶│ /api/v1/auth/*  (ẩn danh)     register · login · refresh · logout            │
  /api/identity/<...>             │ /api/v1/me/*    (JWT)         hồ sơ · mật khẩu · subscriptions · api-keys    │
  (PathPattern → /api/v1/<...>)   │ /api/v1/admin/* (JWT, admin)  liệt kê · vô hiệu hóa · đổi vai trò             │
                                  │ /api/v1/alert-rules (ẩn danh) danh mục 11 luật để Vue hiển thị lựa chọn     │
                                  │      └─ Hosting (endpoint, ProblemDetails, JWT) ─▶ Domain (thuần) ─▶ Data   │
                                  │                                                         identity_db         │
                                  │ CLI: --grant-admin <email>  (docker compose run, không qua HTTP)            │
                                  └─────────────────────────────────────────────────────────────────────────────┘
Phase 2 (KHÔNG làm ở Phase 1): Identity ──(UserSubscriptionsSnapshot, cần thêm vào Contracts)──▶ Notification
```

Trách nhiệm Phase 1:

1. Tài khoản: đăng ký, đăng nhập, phát hành JWT (access + refresh), hồ sơ, đổi mật khẩu.
2. Vai trò `user` / `developer` / `admin`, admin tối thiểu (liệt kê, vô hiệu hóa / kích hoạt lại).
3. Subscription của chính người dùng (vùng, luật, mức tối thiểu, bật / tắt), đúng cấu trúc Notification cần (§8).
4. (Tầng 2, nếu được duyệt) API key cho developer: tạo, liệt kê, thu hồi. **Chưa** xác thực key ở đâu cả (§2.2).

Ngoài phạm vi Phase 1: publish event sang Notification (§9), xác minh email (§10), xác thực JWT / API key ở Gateway (§13),
mọi thay đổi Contracts. Các chức năng proposal giao cho "user" nhưng **không thuộc Identity**: xem lịch sử cảnh báo /
thông báo (dữ liệu nằm ở Notification), tải CSV số đo (dữ liệu nằm ở Environmental). Ghi vào Tầng 3 (§2.3).

### 1.1 Lệch so với proposal (chủ động, có lý do)

| Proposal | Phase 1 | Lý do |
|---|---|---|
| "Ngưỡng AQI cá nhân" (ví dụ AQI ≥ 151) | Chọn **mã luật** trong 11 luật cố định (`aqi-unhealthy` ≥ 151, `aqi-very-unhealthy` ≥ 201, ...) + mức tối thiểu. **Không** có con số AQI tùy ý | Alert đánh giá 11 luật **một lần cho mỗi vùng** và phát một event cho mỗi đợt; Notification lọc người nhận theo luật. Ngưỡng tùy ý nghĩa là đánh giá **mỗi người dùng**: Alert phải biết người dùng (phá ranh giới service), số đánh giá nhân theo số người, và chống báo trùng (`active_alerts`) phải theo từng người. Luồng mẫu của proposal vẫn chạy: người HCMC chọn "Unhealthy (AQI ≥ 151)" = luật `aqi-unhealthy` (+ `aqi-very-unhealthy`), AQI 162 kích hoạt `aqi-unhealthy` → nhận mail |
| Admin quản lý vùng và nguồn dữ liệu | Không có | `RegionCatalog` đông cứng trong Contracts (Guid đã nằm trong dữ liệu 4 service). Nguồn dữ liệu là cấu hình của Ingestion. Tầng 3 (§2.3) |
| Admin đặt ngưỡng mặc định | Không có | Ngưỡng nằm trong luật của Alert (bảng đông cứng `AlertRuleIds`, có test chống đổi). Tầng 3 |
| Developer xem thống kê sử dụng, endpoint có rate limit | Chỉ cấp phát / thu hồi key (Tầng 2) | Đếm và giới hạn phải ở chỗ request đi qua, tức Gateway (Phase 3) |
| JWT do Identity phát hành, Gateway xác thực | Identity phát hành và tự xác thực cho endpoint của chính nó. Gateway xác thực ở Phase 3 | Gateway chưa có JWT. Bật ở Gateway cần tách route công khai / bảo vệ (§13) |

## 2. Phạm vi endpoint (yêu cầu a)

Mọi endpoint dưới route group `/api/v1` (như Environmental). URL công khai qua Gateway là `/api/identity/<...>` sau khi đổi
route (§13). `/health` ở gốc, ẩn danh. Bảng dưới ghi đường dẫn **nội bộ** (cổng 5001).

### 2.1 Tầng 1: bắt buộc, cài ở Bước 2

| Method + path | Auth | Thân / kết quả | Ghi chú |
|---|---|---|---|
| `POST /auth/register` | ẩn danh | `{email, password, displayName}` → **201** hồ sơ (không kèm token) | Trường thừa (kể cả `role`) bị **bỏ qua** (§7.3). Trùng email → 409 (§5.4) |
| `POST /auth/login` | ẩn danh | `{email, password}` → **200** `{accessToken, tokenType:"Bearer", expiresIn, refreshToken, refreshExpiresAt, user}` | Một lỗi chung 401 cho sai email / sai mật khẩu (§5) |
| `POST /auth/refresh` | ẩn danh (cầm refresh token) | `{refreshToken}` → **200** cặp token mới | Xoay vòng, phát hiện dùng lại (§6.4) |
| `POST /auth/logout` | ẩn danh (cầm refresh token) | `{refreshToken}` → **204** luôn luôn | Thu hồi cả "họ" token. Token sai / đã thu hồi vẫn 204 (không lộ tính hợp lệ) |
| `GET /me` | JWT | → hồ sơ `{id, email, displayName, role, createdAt}` | Không bao giờ có hash, `token_version`, trạng thái throttle |
| `PATCH /me` | JWT | `{displayName}` → 200 hồ sơ | Đổi email: **không** ở Phase 1 (cần xác minh email, §10) |
| `POST /me/password` | JWT | `{currentPassword, newPassword}` → 204 | Tăng `token_version`, thu hồi mọi refresh token của người đó |
| `GET /me/subscriptions` | JWT | → danh sách | Chỉ của chính người gọi |
| `PUT /me/subscriptions/{region}` | JWT | `{minSeverity, rules, enabled}` → 201 (mới) / 200 (cập nhật) | `{region}` = slug hoặc Guid (như Environmental). Upsert, idempotent (§8) |
| `DELETE /me/subscriptions/{region}` | JWT | → 204; chưa có → 404 | |
| `GET /alert-rules` | ẩn danh | → 11 luật `{id, code, name, severity, kind, conditions[{metric, comparator, threshold}]}` | Để Vue vẽ lựa chọn "Unhealthy (AQI ≥ 151)". Không có thông tin người dùng |
| `GET /admin/users?page=&pageSize=&role=&status=` | JWT + admin | → trang `{items, page, pageSize, total}` | `pageSize` ≤ 100. Có email đầy đủ (admin cần để kiểm duyệt; đây là phản hồi, không phải log) |
| `POST /admin/users/{id}/disable` | JWT + admin | `{reason?}` → 200 | Không tự vô hiệu hóa chính mình; không vô hiệu hóa admin khác qua API (§7.4). Tăng `token_version`, thu hồi refresh token |
| `POST /admin/users/{id}/enable` | JWT + admin | → 200 | |

Không có endpoint vùng: Vue đã có `GET /api/environmental/regions`. Identity dùng thẳng `RegionCatalog` để validate.

**Logout / refresh: đề xuất CÓ ở Phase 1** (§6.4). Lý do: admin vô hiệu hóa tài khoản phải có hiệu lực trong thời gian
ngắn ở mọi nơi. Access token ngắn (15 phút) giới hạn cửa sổ đó ở Gateway / Environmental, và refresh token cho Vue khỏi
bắt người dùng đăng nhập lại mỗi 15 phút.
Thay thế: chỉ access token 60 phút, logout = client tự xóa. Đơn giản hơn nhiều, nhưng vô hiệu hóa chỉ có hiệu lực sau tối đa
60 phút ở Gateway / Environmental, và không có "đăng xuất khỏi mọi thiết bị".

**Lỗi đọc thân JSON:** minimal API mặc định trả 400 với body không theo ProblemDetails khi bind JSON hỏng. Endpoint sẽ tự đọc
`ReadFromJsonAsync<T>` trong `try/catch` và trả `invalid-body`. Giới hạn thân request 16 KB cho mọi endpoint của Identity.

### 2.2 Tầng 2: vai trò developer + API key (thiết kế đầy đủ; cài ở Bước 2 nếu được duyệt, câu hỏi 1)

| Method + path | Auth | Ghi chú |
|---|---|---|
| `PUT /admin/users/{id}/role` | JWT + admin | `{role: "user" \| "developer"}`. **Không** cấp `admin` qua API (chỉ CLI, §7.2) |
| `POST /me/api-keys` | JWT + developer\|admin | `{name}` → **201** `{id, name, prefix, key, scopes:["read"], createdAt}`. **`key` chỉ xuất hiện trong phản hồi này** |
| `GET /me/api-keys` | JWT + developer\|admin | → `{id, name, prefix, scopes, createdAt, lastUsedAt, revokedAt}`. Không bao giờ có `key` hay hash |
| `DELETE /me/api-keys/{id}` | JWT + developer\|admin | → 204. Key của người khác hoặc không tồn tại → **404** (§7.5). Thu hồi lại key đã thu hồi → 204 (idempotent) |

**Định dạng key:** `ewk_<keyId>_<secret>`.
- `keyId`: 12 ký tự base32 ngẫu nhiên (60 bit). Dùng để tra cứu (`UNIQUE`) và để người dùng nhận diện key (cột `prefix` =
  `ewk_<keyId>`). Không phải bí mật.
- `secret`: 32 byte ngẫu nhiên (`RandomNumberGenerator`), base64url (43 ký tự).
- Tiền tố `ewk_` cho phép công cụ quét bí mật (ví dụ secret scanning của GitHub với mẫu tùy chỉnh) nhận ra key bị lộ.
- **DB chỉ lưu `SHA-256(secret)`**, so sánh bằng `CryptographicOperations.FixedTimeEquals`. Không dùng BCrypt cho key: secret
  có 256 bit entropy nên không thể dò bằng từ điển, còn BCrypt làm mỗi request của Gateway tốn ~250 ms CPU.
- Quyền: chỉ `read` (các GET của Environmental). Tối đa 5 key còn hiệu lực mỗi người (`Identity:ApiKeys:MaxActivePerUser`).
- Key gửi qua header `X-Api-Key`, **không bao giờ** qua query string (query string đi vào log truy cập).

**CÂU HỎI MỞ BẮT BUỘC — key được xác thực ở đâu?** Nguyên tắc: các service không gọi HTTP lẫn nhau.

| Phương án | Cách làm | Thu hồi | Phụ thuộc runtime | Đánh giá |
|---|---|---|---|---|
| **(i) Gateway hỏi Identity + cache (đề xuất)** | Gateway gọi `POST /internal/api-keys/introspect` (endpoint **không** được route ra ngoài) với key; cache kết quả theo `SHA-256(key)` 60 s nếu hợp lệ, 10 s nếu không | Có hiệu lực sau ≤ 60 s (TTL cache) | Gateway → Identity, **chỉ** trên đường API key. Identity sập thì request bằng key bị từ chối (fail-closed) sau khi cache hết hạn. JWT không bị ảnh hưởng | Đơn giản nhất, giống token introspection (RFC 7662). Ngoại lệ có giới hạn cho nguyên tắc: Gateway là hạ tầng biên, không phải service nghiệp vụ |
| (ii) Key tự chứa, ký số | Key là một token ký (giống JWT dài hạn); Gateway kiểm chữ ký offline | **Khó**: phải phát danh sách thu hồi (event) hoặc cho key hết hạn ngắn và bắt developer xoay key | Không | Thu hồi "có hiệu lực ngay" gần như không làm được. Key dài, lộ claim |
| (iii) Nhân bản qua event | Identity publish `ApiKeyIssued` / `ApiKeyRevoked` (chỉ hash) qua RabbitMQ; Gateway giữ bảng hash trong bộ nhớ | Vài giây | Không có HTTP. Nhưng Gateway phải có MassTransit + cơ chế đồng bộ lại khi khởi động (Gateway không có DB); thêm event vào Contracts | Đúng nguyên tắc nhất, phức tạp nhất |
| (iv) Gateway đọc thẳng `identity_db` | | Ngay | Chung database | Phá "database per service". Loại |

**Đề xuất (i)**, cài ở **Phase 3** cùng JWT ở Gateway. Endpoint introspect sẽ được bảo vệ bằng mạng (không route qua Gateway,
production không publish cổng 5001) và một khóa nội bộ riêng (tên biến dự kiến `IDENTITY_INTROSPECTION_KEY`, Phase 3).
Nếu nhóm muốn giữ tuyệt đối nguyên tắc "không HTTP giữa service" thì chọn (iii). **Phase 1 chỉ cấp phát và thu hồi**:
key tạo ra chưa dùng được ở đâu, và tài liệu API ghi rõ điều đó.

### 2.3 Tầng 3: chỉ ghi lại, KHÔNG cài

| Chức năng | Gợi ý cách làm |
|---|---|
| Thống kê sử dụng API theo key | Gateway đếm theo `keyId` trong bộ nhớ, mỗi phút publish một event gộp (`ApiKeyUsageRecorded {keyId, bucketStart, count}`, cần Contracts). Identity cộng dồn vào `api_key_usage(key_id, bucket, count)`. Không ghi DB trên mỗi request |
| Rate limit cho developer | Gateway, `Microsoft.AspNetCore.RateLimiting` (có sẵn trong shared framework) phân vùng theo `keyId` |
| Thống kê nền tảng (admin) | Mỗi service tự có endpoint thống kê của mình (Identity: số user / subscription theo vùng; Notification: số mail). Vue gộp ở client. Không service nào gọi service khác |
| Quản lý vùng / nguồn dữ liệu | Chuyển `RegionCatalog` sang DB (seed từ catalog, **giữ nguyên Guid**) + event thay đổi vùng. Thay đổi Contracts, cả nhóm quyết |
| Ngưỡng mặc định | Luật của Alert thành cấu hình / DB + event. Hiện là bảng đông cứng có test |
| Kiểm duyệt mở rộng | Bảng `audit_events` (ai, làm gì, khi nào, lý do), khóa có thời hạn, ghi chú kiểm duyệt |
| Lịch sử cảnh báo / thông báo của user | Đọc bảng `notifications` (Notification). Cần `Notification.Api` hoặc HTTP trong Notification (câu hỏi 9 của Notification) |
| Tải CSV | Environmental thêm `GET .../history.csv` |
| Xóa tài khoản (quyền được xóa dữ liệu) | Xóa mềm → event `UserSnapshot{active:false, subscriptions:[]}` → Notification xóa bản sao |

## 3. Mô hình dữ liệu và bootstrapper (yêu cầu b)

### 3.1 Lược đồ

```sql
CREATE TABLE IF NOT EXISTS users (
  id              uuid        PRIMARY KEY,
  email           text        NOT NULL,                       -- đã chuẩn hóa (§3.2)
  display_name    text        NOT NULL,
  password_hash   text        NOT NULL,                       -- chuỗi BCrypt '$2a$12$...'
  role            text        NOT NULL DEFAULT 'user'  CHECK (role IN ('user','developer','admin')),
  status          text        NOT NULL DEFAULT 'active' CHECK (status IN ('active','disabled')),
  token_version   integer     NOT NULL DEFAULT 0,             -- tăng khi đổi mật khẩu / vai trò / vô hiệu hóa (§6.3)
  version         bigint      NOT NULL DEFAULT 1,             -- tăng khi user HOẶC subscription đổi (dành cho event §9)
  published_version bigint    NOT NULL DEFAULT 0,             -- Phase 2 (§9.2); Phase 1 không đọc
  created_at      timestamptz NOT NULL,
  updated_at      timestamptz NOT NULL,
  disabled_at     timestamptz NULL,
  disabled_by     uuid        NULL,
  disabled_reason text        NULL,
  CONSTRAINT ux_users_email UNIQUE (email),
  CONSTRAINT ck_users_email_normalized CHECK (email = lower(email) AND length(email) <= 254)
);

CREATE TABLE IF NOT EXISTS subscriptions (
  id            uuid        PRIMARY KEY,
  user_id       uuid        NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  region_id     uuid        NOT NULL,                         -- Guid của RegionCatalog (validate ở Domain)
  min_severity  text        NOT NULL DEFAULT 'warning' CHECK (min_severity IN ('warning','critical')),
  rule_ids      uuid[]      NULL,                             -- NULL = mọi luật (đúng ngữ nghĩa Notification)
  enabled       boolean     NOT NULL DEFAULT true,
  created_at    timestamptz NOT NULL,
  updated_at    timestamptz NOT NULL,
  CONSTRAINT ux_subscriptions_user_region UNIQUE (user_id, region_id),
  CONSTRAINT ck_subscriptions_rules CHECK (rule_ids IS NULL OR cardinality(rule_ids) BETWEEN 1 AND 11)
);

CREATE TABLE IF NOT EXISTS refresh_tokens (
  id                uuid        PRIMARY KEY,
  user_id           uuid        NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  family_id         uuid        NOT NULL,                     -- một lần đăng nhập = một họ
  token_hash        bytea       NOT NULL,                     -- SHA-256 của token; token gốc không lưu
  created_at        timestamptz NOT NULL,
  expires_at        timestamptz NOT NULL,                     -- trượt: 7 ngày
  family_expires_at timestamptz NOT NULL,                     -- tuyệt đối: 30 ngày từ lần đăng nhập
  revoked_at        timestamptz NULL,
  revoked_reason    text        NULL CHECK (revoked_reason IN ('rotated','logout','reuse-detected','password-changed','disabled','role-changed')),
  CONSTRAINT ux_refresh_tokens_hash UNIQUE (token_hash)
);
CREATE INDEX IF NOT EXISTS ix_refresh_tokens_user_active ON refresh_tokens (user_id) WHERE revoked_at IS NULL;
CREATE INDEX IF NOT EXISTS ix_refresh_tokens_family ON refresh_tokens (family_id);

CREATE TABLE IF NOT EXISTS login_throttle (
  email_key        bytea       PRIMARY KEY,                   -- SHA-256(email đã chuẩn hóa); có dòng kể cả khi email không tồn tại
  failures         integer     NOT NULL,
  last_failure_at  timestamptz NOT NULL,
  locked_until     timestamptz NULL
);

-- Tầng 2
CREATE TABLE IF NOT EXISTS api_keys (
  id           uuid        PRIMARY KEY,
  user_id      uuid        NOT NULL REFERENCES users(id) ON DELETE CASCADE,
  key_id       text        NOT NULL,                          -- phần công khai sau 'ewk_'
  secret_hash  bytea       NOT NULL,                          -- SHA-256(secret)
  name         text        NOT NULL,
  scopes       text[]      NOT NULL DEFAULT '{read}',
  created_at   timestamptz NOT NULL,
  last_used_at timestamptz NULL,                              -- Phase 3 (Gateway)
  revoked_at   timestamptz NULL,
  CONSTRAINT ux_api_keys_key_id UNIQUE (key_id)
);
CREATE INDEX IF NOT EXISTS ix_api_keys_user ON api_keys (user_id);
```

- **Vai trò là một cột, không phải bảng.** Chỉ có 3 vai trò cố định, mỗi người một vai trò, quan hệ bao hàm
  `admin ⊇ developer ⊇ user` (§7.1). Thay thế: bảng `user_roles` (nhiều vai trò mỗi người). Linh hoạt hơn nhưng không có
  chức năng nào cần.
- `region_id` không có khóa ngoại: danh mục vùng nằm trong code (`RegionCatalog`), như mọi service khác.
- `subscriptions` có **cùng** `UNIQUE (user_id, region_id)`, cùng `min_severity`, cùng `rule_ids uuid[]` (NULL = mọi luật) và
  `enabled` với bảng của Notification (§8.3). Email và tên hiển thị **không** lặp ở `subscriptions` (Notification phi chuẩn hóa
  khi nhận event).
- `version` / `published_version` có sẵn từ Phase 1 để Phase 2 không phải đổi lược đồ. Phase 1 chỉ tăng `version` trong cùng
  transaction với mọi thay đổi user / subscription.
- Id: `Guid.NewGuid()` (v4). Không dùng v7: v7 lộ thời điểm tạo tài khoản trong Id, và chưa có truy vấn nào cần sắp theo Id.

### 3.2 Chuẩn hóa email

`Trim()` → kiểm hợp lệ → `ToLowerInvariant()` → lưu **chỉ bản đã chuẩn hóa** (một cột, `UNIQUE`, `CHECK email = lower(email)`).

- Quy tắc hợp lệ là **tập con chặt hơn** quy tắc người nhận của Notification (`NotificationOptionsValidator.IsValidEmail`):
  chỉ ASCII, đúng một `@`, local part ≤ 64, tổng ≤ 254, không khoảng trắng / ký tự điều khiển / `<>,;"()\`, domain có ít nhất một
  dấu chấm, `MailAddress.TryCreate` cho lại đúng chuỗi. Lý do: mọi email Identity chấp nhận phải gửi được qua Notification ở
  Phase 2. Viết lại trong Identity (không tham chiếu project Notification), và có test đối chiếu chéo trong `IntegrationTests` (§14).
- Phân biệt hoa thường của local part (RFC 5321) bị bỏ qua có chủ đích: gần như không nhà cung cấp nào phân biệt, còn hai tài
  khoản `Alice@x` và `alice@x` là lỗ hổng mạo danh.
- Không bỏ dấu chấm / phần `+tag` (quy ước riêng của Gmail, không phải chuẩn).
- Thay thế: lưu thêm `email_display` giữ nguyên chữ hoa người dùng gõ. Không cần ở Phase 1.

### 3.3 Bootstrapper

`IdentityDbBootstrapper`: giữ `EnsureCreatedAsync()` (để DB trống vẫn có `SchemaMarkers` của Phase 0), rồi chạy **một khối SQL
idempotent** ở §3.1. `identity_db` **đã có `SchemaMarkers`**, nên `EnsureCreatedAsync()` một mình sẽ không tạo bảng nào (đúng bẫy
Alert từng gặp). Chạy trong `SchemaBootstrapService` (hosted service đăng ký **trước** MassTransit), như Environmental, để test
`WebApplicationFactory` gỡ được. EF migrations: TODO Phase 2 cùng các service khác (cần `dotnet-ef` local tool, phải hỏi).

Truy cập dữ liệu: **Npgsql trực tiếp** qua `NpgsqlDataSource`. Mọi chỗ quan trọng là SQL nguyên tử đặc thù Postgres (`ON CONFLICT`,
`UPDATE ... RETURNING` khi xoay refresh token, `FOR UPDATE` khi đếm giới hạn). `IdentityDbContext` chỉ còn cho `SchemaMarkers`.

## 4. Mật khẩu (yêu cầu c)

| Quy tắc | Đề xuất | Lý do | Thay thế |
|---|---|---|---|
| Thuật toán | BCrypt (`BCrypt.Net-Next` 4.0.3, đã khai báo) | Có sẵn, đủ tốt, không cần package mới | Argon2id (tốt hơn về bộ nhớ, cần package mới) |
| Work factor | **12**, cấu hình `Identity:Password:WorkFactor`, validator chỉ nhận 10..14 | ~250 ms / lần trên máy dev phổ thông (**chưa đo**: Bước 2 đo và báo con số thật). Mặc định của thư viện là 11 | 11 (nhanh gấp đôi, yếu gấp đôi) |
| Nâng work factor | Đăng nhập thành công mà hash cũ có cost thấp hơn cấu hình → băm lại và lưu | Tăng cost về sau không cần bắt mọi người đổi mật khẩu | Không nâng |
| Chuẩn hóa | Unicode **NFC** trước khi kiểm độ dài và băm | Cùng một mật khẩu tiếng Việt gõ trên hai bộ gõ (dựng sẵn / tổ hợp) cho ra hai chuỗi byte khác nhau | Không chuẩn hóa (người dùng có thể không đăng nhập được trên máy khác) |
| Độ dài tối thiểu | **15 ký tự** (đếm theo `Rune`) — *đã chốt, §18* | NIST SP 800-63B-4: mật khẩu là yếu tố xác thực duy nhất thì tối thiểu 15 (chủ dự án đã tra) | 12 / 8 |
| Độ dài tối đa | **128 ký tự** (đếm theo `Rune`), **không** giới hạn theo byte — *đã chốt, §18* | NIST: phải cho phép ít nhất 64 ký tự. Người dùng Việt gõ có dấu (2–3 byte mỗi ký tự) nên giới hạn 72 byte là quá chặt | Từ chối khi > 72 byte (bản nháp, bị bác) |
| Vượt giới hạn 72 byte của BCrypt | **Tiền băm SHA-384**: `BCrypt.EnhancedHashPassword` / `EnhancedVerify` (có sẵn trong 4.0.3, không package mới). Tài liệu XML của thư viện ghi digest được **base64** trước khi đưa vào BCrypt (64 ký tự, không có byte 0); test kiểm chứng hành vi thật (§18) | BCrypt thuần chỉ dùng 72 byte đầu: hai mật khẩu giống 72 byte đầu bị coi là một | |
| Ký tự cấm | Ký tự điều khiển (kể cả `\0`) | `\0` cắt chuỗi trong một số bản cài BCrypt; ký tự điều khiển không gõ được trên mọi thiết bị | |
| Luật thành phần | **Không** (không bắt chữ hoa / số / ký hiệu) | NIST khuyến nghị bỏ; luật thành phần sinh ra `Password1!` | |
| Danh sách cấm | Danh sách nhỏ nhúng trong code (≤ 200 mật khẩu phổ biến dài ≥ 12) + không được trùng email / phần trước `@` | Chặn những cái rõ ràng nhất. **Không** đầy đủ | Have I Been Pwned (k-anonymity, gọi API ngoài) ở Phase 2 |

- Mật khẩu và hash **không bao giờ** vào log, phản hồi, message lỗi hay ProblemDetails. DTO hồ sơ không có trường hash; test kiểm
  mọi phản hồi không chứa chuỗi `$2a$` / `$2b$` / `$2y$`.
- `IPasswordHasher` (Domain) có hai cài đặt: BCrypt thật và bản test (đếm số lần gọi, để kiểm chống dò thời gian một cách tất định, §5.2).

## 5. Đăng nhập an toàn (yêu cầu d)

### 5.1 Cùng một lỗi

Sai email, sai mật khẩu, email không hợp lệ về cú pháp lúc đăng nhập → **cùng** `401 invalid-credentials`, cùng `title`, cùng
`detail` ("Email or password is incorrect."). Không có header hay trường nào khác nhau. Log thì ghi lý do thật (đã che email, §11) để
vận hành.

**Tài khoản bị vô hiệu hóa:** chỉ trả `403 account-disabled` **sau khi** mật khẩu đúng. Người không có mật khẩu vẫn thấy 401 như mọi
trường hợp khác, nên không dò được trạng thái tài khoản. Thay thế: 401 chung cả khi bị khóa (người dùng hợp lệ không biết tại sao).

### 5.2 Thời gian phản hồi không lộ email có tồn tại

- Không tìm thấy user → vẫn chạy `BCrypt.Verify` **một lần** với một **hash giả** có cùng work factor. Hash giả sinh lúc khởi động
  từ 32 byte ngẫu nhiên (không phải mật khẩu viết trong code), giữ trong bộ nhớ.
- Tra throttle (§5.3) và tra user chạy cho **mọi** yêu cầu, tồn tại hay không.
- Test: hasher đếm số lần gọi → đúng 1 lần cho cả "không có user" và "sai mật khẩu" (tất định). **Không** viết test đo thời gian
  tuyệt đối (sẽ chập chờn trên CI). Bước 3b đo thô bằng curl (20 lần mỗi loại, báo trung vị) và báo đó là quan sát, không phải bảo đảm.
- Giới hạn đã biết: đăng ký trùng email trả 409 nhanh hơn đăng ký thành công. Không che, vì 409 đã nói thẳng điều đó (§5.4).

### 5.3 Chống brute-force

| Lớp | Đề xuất | Lý do |
|---|---|---|
| **Theo email (chính)** | Bảng `login_throttle` khóa theo `SHA-256(email đã chuẩn hóa)`, **kể cả email không tồn tại**. 5 lần sai liên tiếp → khóa 1 phút; mỗi lần sai tiếp theo khi hết khóa → gấp đôi, tối đa 15 phút. Đăng nhập đúng → xóa dòng. Lần sai cuối cũ hơn 1 giờ → đếm lại từ 0 | Chặn dò mật khẩu của một tài khoản. Áp cho cả email không tồn tại nên phản hồi 429 không lộ email có thật |
| Khi đang khóa | `429 too-many-attempts` + `Retry-After`, **không** kiểm mật khẩu (kể cả đúng) | Kiểm mật khẩu khi đang khóa thì khóa vô dụng. Không tốn CPU BCrypt |
| **Đồng thời** | `ConcurrencyLimiter` (built-in `Microsoft.AspNetCore.RateLimiting`, không cần package) cho các endpoint băm mật khẩu: tối đa 4 phép băm cùng lúc, hàng đợi 16, quá thì 429 | BCrypt cost 12 là một mục tiêu DoS CPU. Bảo vệ tiến trình, không phân biệt người |
| Theo IP | **Phase 3, ở Gateway** | Sau Gateway, `RemoteIpAddress` của Identity luôn là IP của Gateway. Tin `X-Forwarded-For` thì không an toàn vì cổng 5001 đang publish ra host (ai cũng giả header được) |

- Rủi ro đã chấp nhận: kẻ tấn công biết email nạn nhân có thể làm nạn nhân bị khóa tối đa 15 phút (DoS có giới hạn). Thay thế:
  khóa theo cặp (email, IP), đúng hơn nhưng chỉ làm được khi có IP thật (Phase 3).
- Bảng `login_throttle` chỉ ghi khi đăng nhập sai. Dòng cũ hơn 24 giờ được xóa bởi `MaintenanceService` mỗi giờ (cùng chỗ xóa
  refresh token hết hạn). Cập nhật bằng một câu `INSERT ... ON CONFLICT DO UPDATE` nguyên tử, nên các yêu cầu song song không đếm sót.
- Đăng ký cũng đi qua `ConcurrencyLimiter`. Không throttle theo email ở đăng ký (409 đã lộ thông tin, §5.4).

### 5.4 Đăng ký trùng email: 409 hay chống dò tài khoản?

| Phương án | Ưu | Nhược |
|---|---|---|
| **A. `409 email-taken` (đề xuất Phase 1)** | Người dùng hiểu ngay; Vue xử lý đơn giản | Dò được email nào đã đăng ký (mỗi lần dò tốn một yêu cầu đăng ký) |
| B. Luôn `202` "kiểm tra hộp thư" | Không dò được | **Cần xác minh email** (§10): không có mail thì người đăng ký thật không biết chuyện gì xảy ra |
| C. `201` giả cho email trùng | Không dò được | Người dùng tưởng đã đăng ký, rồi đăng nhập thất bại. Tệ nhất |

Đề xuất A cho Phase 1, chuyển sang B ở Phase 2 khi có xác minh email. Ghi vào giới hạn đã biết (§16). Phát hiện trùng bằng
`UNIQUE (email)` + bắt `23505` (không `SELECT` trước rồi `INSERT`, vì hai yêu cầu song song sẽ cùng qua bước kiểm tra).

## 6. JWT (yêu cầu e)

### 6.1 HS256 hay RS256

| | HS256 (đề xuất Phase 1) | RS256 |
|---|---|---|
| Khóa | Một khóa đối xứng, mọi nơi kiểm token đều giữ | Identity giữ khóa riêng; nơi khác chỉ cần khóa công khai (không bí mật) |
| Rủi ro | Ai kiểm được token thì cũng **ký** được token | Gateway / Environmental bị lộ cũng không ký được |
| Vận hành | Một biến `JWT_SIGNING_KEY` (đã có tên trong `.env.example`) | Phải sinh cặp khóa RSA, đưa PEM nhiều dòng vào biến môi trường (thường phải base64), phát khóa công khai cho từng service |

**Đề xuất HS256** cho Phase 1: cả ba nơi kiểm token (Identity, Gateway, Environmental) chạy trong cùng một compose, đọc cùng một
`.env`. Ai đọc được khóa ở một nơi cũng đọc được ở nơi khác, nên lợi ích bảo mật của RS256 ở đây gần như bằng không, còn chi phí vận
hành thì có thật. Mọi nơi kiểm token **chỉ chấp nhận HS256** (`ValidAlgorithms`), nên không bị tấn công nhầm thuật toán. Token có
header `kid` (8 ký tự hex đầu của SHA-256 khóa) để sau này xoay khóa hoặc chuyển RS256 mà không làm hỏng token đang lưu hành.
Chuyển RS256 khi có service do bên khác vận hành cần kiểm token.

### 6.2 Claims và thời hạn

| Claim | Giá trị | Ghi chú |
|---|---|---|
| `sub` | user id (Guid) | |
| `role` | `user` \| `developer` \| `admin` | `MapInboundClaims = false`, `RoleClaimType = "role"` |
| `tv` | `token_version` | Identity so với DB ở mỗi request (§6.3) |
| `jti` | Guid ngẫu nhiên | Để truy vết; Phase 1 không có danh sách thu hồi theo `jti` |
| `iss` / `aud` | `Jwt:Issuer` / `Jwt:Audience` (mặc định `envirowatch` / `envirowatch-clients`, khớp `.env.example`) | Không bí mật, để trong `appsettings.json` và compose |
| `iat` / `nbf` / `exp` | | Access token **15 phút**. `ClockSkew = 30 s` (mặc định 5 phút quá rộng) |

Không đưa email hay tên hiển thị vào token: token đi qua Gateway và có thể bị log ở nơi khác; client lấy hồ sơ từ `GET /me`.

Phát hành bằng `JsonWebTokenHandler` (`Microsoft.IdentityModel.JsonWebTokens` 8.0.1, đã có **bắc cầu** qua `JwtBearer` 10.0.0; không
thêm package). Thời điểm `iat/nbf/exp` lấy từ `TimeProvider`. **Chưa kiểm chứng:** khi *kiểm* token, IdentityModel 8.0.1 có dùng
`TimeProvider` của host hay `DateTime.UtcNow`. Nếu không dùng, Identity cài `LifetimeValidator` riêng dựa trên `TimeProvider`, để test
hết hạn chạy được bằng đồng hồ điều khiển (yêu cầu của Bước 2). Bước 2 sẽ báo cách nào được dùng.

### 6.3 Thu hồi trong Identity: `token_version`

Endpoint của Identity (`/me/*`, `/admin/*`) đọc dòng `users` ở mỗi request (đằng nào cũng phải đọc). Token bị từ chối 401 nếu user
không còn, `status = 'disabled'`, hoặc `tv` ≠ `token_version`. `token_version` tăng khi đổi mật khẩu, đổi vai trò, vô hiệu hóa. Quyết
định phân quyền admin trong Identity dùng **vai trò trong DB**, không chỉ vai trò trong token. Gateway / Environmental không có DB của
Identity nên chỉ tin token: cửa sổ tối đa 15 phút (giới hạn đã biết, §16).

### 6.4 Refresh token

- 32 byte ngẫu nhiên, base64url, tiền tố `ewr_`. DB lưu `SHA-256`. Hạn trượt 7 ngày, hạn tuyệt đối của họ 30 ngày.
- **Xoay vòng:** mỗi lần `POST /auth/refresh` thu hồi token cũ (`revoked_reason='rotated'`) và cấp token mới cùng `family_id`, trong một
  câu `UPDATE ... SET revoked_at = @now WHERE token_hash = @h AND revoked_at IS NULL AND expires_at > @now RETURNING ...` (nguyên tử: hai
  yêu cầu dùng cùng token thì chỉ một thắng).
- **Phát hiện dùng lại:** token đã `rotated` bị trình lại → thu hồi **cả họ** (`reuse-detected`) **và tăng `token_version`** của user → 401.
  Đó là dấu hiệu token bị đánh cắp; kẻ cắp có thể đang giữ access token cấp từ họ đó, nên mọi access token của user bị Identity từ chối
  ngay, không chờ hết hạn (bổ sung sau Bước 3b, chủ dự án duyệt). Đánh đổi: user bị đăng xuất khỏi mọi thiết bị.
- **Logout KHÔNG tăng `token_version`** — đánh đổi có chủ đích: chỉ thu hồi họ refresh token, access token đang giữ sống tối đa một vòng
  đời (15 phút). Lý do: logout trên một thiết bị không được đăng xuất các thiết bị khác.
  Hệ quả: hai tab Vue cùng refresh một lúc sẽ làm người dùng bị đăng xuất. Vue phải gộp refresh thành một yêu cầu (single-flight).
  Thay thế: cửa sổ ân hạn 10 giây cho token vừa xoay. Không đề xuất vì làm yếu phát hiện đánh cắp.
- User bị **vô hiệu hóa** hoặc **đổi mật khẩu** → thu hồi mọi họ refresh token của người đó. Refresh còn kiểm `status` và trả 401.
- **Đổi vai trò** (API `PUT /admin/users/{id}/role` hoặc CLI `--grant-admin` / `--revoke-admin`) **chỉ tăng `token_version`**: access token đang giữ chết
  ngay ở Identity, nhưng refresh token **vẫn hợp lệ** — `POST /auth/refresh` cấp access token mới mang vai trò mới đọc từ DB (`tv` mới). Người dùng
  không phải đăng nhập lại sau khi được cấp / hạ vai trò. (Sửa tài liệu 2026-11-08: bản trước ghi nhầm "đổi vai trò → thu hồi mọi họ"; code chưa bao
  giờ làm vậy — phát hiện ở Bước 3b của Gateway, `docs/gateway-design.md` §19 (a).)
- Phase 1 trả refresh token trong **thân JSON** (dễ test bằng curl; Vue tự chọn nơi giữ). Thay thế (câu hỏi 4): cookie `HttpOnly;
  Secure; SameSite=Strict; Path=/api/identity/auth`. Chống XSS đọc token, nhưng phải xử lý CSRF và Vite phải proxy cùng origin.

### 6.5 Khóa ký: đọc từ biến môi trường, kiểm lúc khởi động

- Khóa cấu hình `Jwt:SigningKey`, chỉ đến từ biến môi trường `Jwt__SigningKey` (compose: `Jwt__SigningKey: ${JWT_SIGNING_KEY:-}`). **Không**
  có trong `appsettings*.json`; test đọc `appsettings.json` thật và đỏ nếu thấy khóa này.
- Định dạng: **base64 của ít nhất 32 byte ngẫu nhiên** (256 bit, đúng độ dài khối của HMAC-SHA256). Bắt base64 thay vì chuỗi tùy ý để
  người đặt khóa không gõ một câu dễ đoán. Sinh khóa (chủ dự án tự chạy, tự đặt vào `.env`):
  `openssl rand -base64 48`, hoặc PowerShell `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))`.
- `IValidateOptions<JwtOptions>` + `ValidateOnStart`, service **từ chối khởi động** khi: rỗng / chỉ khoảng trắng; không phải base64; giải mã
  ra < 32 byte; trùng giá trị placeholder trong `.env.example` (so khớp chính xác, kể cả placeholder cũ
  `change-me-please-use-a-32-plus-char-key`: chuỗi đó có 39 ký tự nên kiểm độ dài kiểu "≥ 32 ký tự" sẽ **cho qua**); chứa `change-me` /
  `placeholder` / `example` (không phân biệt hoa thường); 32 byte giải mã có ít hơn 16 giá trị byte khác nhau (bắt `AAAA...`).
- Message lỗi khởi động nêu **tên** khóa (`Jwt:SigningKey` / biến `JWT_SIGNING_KEY`) và **lý do**, không bao giờ nêu giá trị hay độ dài thực.
- `.env.example` (Bước 2): đổi giá trị mẫu thành placeholder rõ ràng không dùng được, ví dụ
  `JWT_SIGNING_KEY=REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES`, kèm chú thích lệnh sinh khóa. Cảnh báo: nếu `.env` thật đang giữ giá trị mẫu
  cũ thì Identity sẽ không khởi động. Đó là hành vi mong muốn; Bước 3a sẽ báo nếu gặp.
- Test sinh khóa ngẫu nhiên lúc chạy (`RandomNumberGenerator`), không có khóa nào viết trong code test.

### 6.6 Gateway và Environmental bật JWT về sau mà không viết lại handler

- Tên khóa cấu hình chốt ngay từ bây giờ: `Jwt:Issuer`, `Jwt:Audience`, `Jwt:SigningKey`; định dạng khóa như §6.5.
- Phase 1: code tạo `TokenValidationParameters` + validator khóa nằm trong Identity (`Hosting/Security/JwtSetup.cs`).
  **Phase 2: chuyển lên `EnviroWatch.Common`** thành `AddEnviroWatchJwtBearer(configuration)`, để ba nơi dùng **cùng** tham số kiểm
  (câu hỏi 12). Chưa làm ngay vì sẽ kéo package `JwtBearer` vào Common, tức là vào mọi worker.
- Environmental: đúng như `docs/environmental-api-design.md` §7: `AddAuthentication().AddJwtBearer(...)`, policy
  `EnvironmentalPolicies.Read`, `.RequireAuthorization(...)` trên route group `/api/v1`. Handler không đổi.
- Gateway: xem §13.

## 7. Phân quyền (yêu cầu f)

### 7.1 Vai trò và policy

| Policy | Ai qua | Dùng cho |
|---|---|---|
| `identity:user` | mọi token hợp lệ, user `active`, `tv` khớp | `/me/*` |
| `identity:developer` | `developer` hoặc `admin` | `/me/api-keys/*` (Tầng 2) |
| `identity:admin` | `admin` **theo DB** | `/admin/*` |

Policy gắn ở route group (như Environmental), handler không tự kiểm vai trò.

### 7.2 Admin đầu tiên — không có mật khẩu mặc định

| Phương án | Đánh giá |
|---|---|
| **A. CLI cấp quyền cho tài khoản đã đăng ký (đề xuất)** | Người đó đăng ký bình thường qua API (tự đặt mật khẩu), rồi chủ dự án chạy `docker compose run --rm --no-deps identity-api --grant-admin <email>` (cần `postgres` đang chạy). Không có mật khẩu nào đi qua biến môi trường, code hay log. Idempotent; tăng `token_version`. Có `--revoke-admin <email>`. Ai chạy được `docker compose` thì vốn đã có quyền với DB, nên không mở thêm lỗ hổng |
| B. Biến môi trường `IDENTITY_BOOTSTRAP_ADMIN_EMAIL` + `..._PASSWORD`, tạo khi chưa có admin | Mật khẩu admin nằm trong `.env` và trong `docker inspect` mãi mãi |
| C. Người đăng ký đầu tiên thành admin | Chạy đua: ai gọi API trước khi chủ dự án kịp thì thành admin. Loại |
| D. `UPDATE users SET role='admin'` bằng psql | Chạy được, nhưng không tăng `token_version`, không có log, dễ gõ nhầm |

Cách chạy CLI giống `--smoke` của Ingestion: `Program.cs` kiểm `args` trước khi dựng web host, chạy lệnh, in kết quả với email đã che,
thoát với mã 0 / khác 0.

### 7.3 Chống leo quyền

- DTO đăng ký chỉ có `email`, `password`, `displayName`. System.Text.Json mặc định **bỏ qua** trường thừa, nên `"role":"admin"` trong
  thân bị bỏ qua và tài khoản là `user`. Có test. Thay thế: `UnmappedMemberHandling.Disallow` (400 khi có trường thừa). Chặt hơn, nhưng
  client cũ gửi trường lạ sẽ hỏng.
- `PATCH /me` chỉ đổi `displayName`. Không endpoint nào của `/me` nhận `role`, `status`, `email`.
- Đổi vai trò chỉ qua `PUT /admin/users/{id}/role` (Tầng 2) và chỉ nhận `user` / `developer`. `admin` chỉ qua CLI.
- Sửa claim `role` trong token → chữ ký sai → 401 (có test). Kể cả nếu chữ ký bị qua mặt, `/admin/*` vẫn kiểm vai trò trong DB.

### 7.4 Ràng buộc admin

- Không vô hiệu hóa / hạ vai trò chính mình (409 `cannot-modify-self`): tránh mất admin cuối cùng.
- Không vô hiệu hóa / đổi vai trò một admin khác qua API (409 `cannot-modify-admin`): tranh chấp giữa các admin giải quyết bằng CLI.

### 7.5 Chống IDOR: 404 hay 403

- **Subscription không có Id trong URL.** Đường dẫn là `/me/subscriptions/{region}`, user id **luôn** lấy từ token (`sub`), mọi câu SQL có
  `WHERE user_id = @caller`. Người dùng không có cách nào nêu dữ liệu của người khác trong URL; IDOR bị loại bỏ từ cấu trúc chứ không chỉ
  từ một câu kiểm tra. Vẫn có test hai tài khoản A / B (§14).
- **API key** có Id trong URL (`DELETE /me/api-keys/{id}`). Key của người khác → **404 `api-key-not-found`**, giống hệt key không tồn tại.
  Lý do chọn 404: 403 xác nhận "Id này tồn tại, chỉ là không phải của anh", tức là lộ thông tin cho người dò Id. Câu SQL là
  `... WHERE id = @id AND user_id = @caller`, nên hai trường hợp đi cùng một nhánh code, không thể lệch nhau.
- 403 chỉ dùng khi **vai trò** không đủ (user thường gọi `/admin/*`): đó là thông tin về chính người gọi, không phải về dữ liệu người khác.

## 8. Subscription (yêu cầu g)

### 8.1 Thân `PUT /me/subscriptions/{region}`

```json
{ "minSeverity": "warning", "rules": ["aqi-unhealthy", "aqi-very-unhealthy"], "enabled": true }
```

| Trường | Quy tắc | Lỗi |
|---|---|---|
| `{region}` | slug (chữ thường) hoặc Guid, tra `RegionCatalog` (cách giải quyết giống Environmental, viết lại trong Identity) | 400 `invalid-region` / 404 `region-not-found` |
| `minSeverity` | `warning` \| `critical`, phân biệt hoa thường; thiếu → `warning` | 400 `invalid-severity` |
| `rules` | thiếu hoặc `null` → **mọi luật**; ngược lại 1..11 mã luật, không trùng, có trong danh mục; `[]` → lỗi (mơ hồ, dùng `null` cho "mọi luật") | 400 `invalid-rules` |
| `enabled` | bool; thiếu → `true` | 400 `invalid-body` |
| Hợp lý | Có `rules` mà **không luật nào** có mức ≥ `minSeverity` (ví dụ chỉ `aqi-unhealthy` + `critical`) → subscription không bao giờ kích hoạt | 400 `ineffective-subscription` |
| Giới hạn | ≤ **10** subscription mỗi người (`Identity:Subscriptions:MaxPerUser`). Chỉ áp khi **tạo mới**, cập nhật không bị chặn | 409 `subscription-limit-reached` |

- API dùng **mã luật** (dễ đọc cho Vue và curl), DB lưu **Guid luật** (`rule_ids uuid[]`) vì event sang Notification và bảng của Notification
  dùng Guid. Phản hồi trả cả hai: `rules: [{id, code, name, severity}]` hoặc `null`.
- Giới hạn số lượng không chạy đua: transaction khóa dòng `users` của người gọi (`SELECT ... FOR UPDATE`) trước khi đếm rồi chèn. Hai `PUT`
  song song của cùng một người chạy tuần tự.
- Ví dụ luồng proposal: người HCMC chọn "Unhealthy (AQI ≥ 151)" trên Vue → `PUT /me/subscriptions/hcmc {"rules":["aqi-unhealthy","aqi-very-unhealthy"]}`
  (Alert phát **cả hai** luật khi AQI ≥ 201, không nén cấp độ). "Very unhealthy (AQI ≥ 201)" → `["aqi-very-unhealthy"]`. Bảng gợi ý này
  thuộc Vue; Identity chỉ cung cấp danh mục (`GET /alert-rules`).
- Đặt subscription cho người bị vô hiệu hóa: không xảy ra (token bị từ chối). Subscription của người bị vô hiệu hóa **giữ nguyên** trong DB;
  "có hiệu lực" = `enabled AND user.status='active'` (event Phase 2 mang trạng thái user, §9).

### 8.2 Danh mục luật: bản sao thứ ba

Identity cần mã, tên, mức độ và điều kiện của 11 luật. Contracts không có (Notification đã gặp đúng vấn đề này, câu hỏi 1 của Notification).
**Đề xuất:** `Domain/AlertRuleCatalog.cs` trong Identity (bảng đông cứng: Guid, mã, tên, mức độ, loại đơn / composite, điều kiện) + test Guid
đông cứng trong project test + **test đối chiếu chéo** trong `tests/EnviroWatch.IntegrationTests` với bảng của Alert (thêm `ProjectReference` tới
`Identity.Api`, như đã làm cho Environmental). Không có advice (Identity không gửi mail).
Thay thế (câu hỏi 11): đưa danh mục luật lên Contracts như `RegionCatalog`. Hết ba bản sao, nhưng là thay đổi Contracts (cả nhóm quyết) và Alert,
Notification phải refactor.

### 8.3 Khớp cấu trúc Notification

| Notification cần (`Domain/Subscription.cs`) | Identity có |
|---|---|
| `Id` | `subscriptions.id` |
| `UserId` | `subscriptions.user_id` |
| `Email` | `users.email` (đã chuẩn hóa, đã qua quy tắc chặt hơn `IsValidEmail` của Notification) |
| `DisplayName` | `users.display_name` (1..100 ký tự sau khi làm sạch, khớp `EmailRenderer.MaxNameLength` = 100; không ký tự điều khiển / định dạng) |
| `RegionId` | `subscriptions.region_id` |
| `MinSeverity` | `subscriptions.min_severity` (`warning` / `critical`, cùng CHECK) |
| `RuleIds` (null = mọi luật) | `subscriptions.rule_ids` (cùng ngữ nghĩa NULL) |
| `Enabled` | `subscriptions.enabled AND users.status = 'active'` |
| `UNIQUE (user_id, region_id)` | cùng ràng buộc |

## 9. CÂU HỎI MỞ — đồng bộ sang Notification (yêu cầu h). Phase 1: Identity KHÔNG publish event

### 9.1 Hình dạng event đề xuất (KHÔNG thêm vào Contracts ở Phase 1)

Một event **mang trạng thái đầy đủ của một người dùng**, không phải event "đã thêm / đã xóa" từng subscription:

```csharp
// ĐỀ XUẤT cho Phase 2 — chưa tồn tại trong EnviroWatch.Contracts.
public record UserSubscriptionsSnapshot(
    Guid UserId, string Email, string DisplayName, bool Active,
    long Version, DateTimeOffset UpdatedAt,
    IReadOnlyList<SubscriptionState> Subscriptions);   // rỗng = không còn subscription nào

public record SubscriptionState(
    Guid SubscriptionId, Guid RegionId, string MinSeverity,
    IReadOnlyList<Guid>? RuleIds, bool Enabled);
```

- **Theo người dùng**, vì `Email`, `DisplayName`, `Active` thuộc về user nhưng Notification chép vào **từng** dòng subscription. Đổi email một lần
  phải cập nhật mọi dòng của người đó; một snapshot làm được việc đó trong một message.
- **Chịu được giao lại và sai thứ tự:** `Version` = `users.version` (tăng trong cùng transaction với mọi thay đổi). Notification giữ version đã áp
  dụng cho mỗi user, chỉ áp snapshot có `Version` **lớn hơn**: `DELETE` mọi dòng `origin='identity'` của user rồi `INSERT` lại trong một transaction.
  Giao lại (cùng version) và đến muộn (version nhỏ hơn) đều thành không làm gì. Snapshot luôn là trạng thái mới nhất, nên mất một message ở giữa
  cũng không sao.
- `Active = false` + `Subscriptions = []` = người dùng bị vô hiệu hóa / xóa → Notification ngừng gửi.

### 9.2 Publish tin cậy và đồng bộ ban đầu

- **Outbox theo trạng thái (đề xuất):** không cần bảng outbox riêng. Một hosted service định kỳ chọn `users WHERE published_version < version`,
  dựng snapshot hiện tại, publish, rồi `UPDATE ... SET published_version = @v WHERE id = @id AND published_version < @v`. Nhiều thay đổi liên tiếp
  gộp thành một message. Thay thế: MassTransit transactional outbox (`MassTransit.EntityFrameworkCore`, **package mới**, phải hỏi).
- **Đồng bộ ban đầu cho user đã tồn tại:** cùng cơ chế. Mọi user có sẵn có `version ≥ 1 > published_version = 0`, nên lần đầu bật publisher sẽ
  gửi snapshot của tất cả. Khi Notification mất dữ liệu: CLI `--resync-subscriptions` đặt `published_version = 0` cho mọi user. Không có HTTP giữa service.
- Thứ tự chuyển đổi ở Notification: thêm consumer → để Identity đồng bộ xong → tắt seed (`NOTIFICATION_SEED_ENABLED=false`) → xóa `origin='seed'`.
  User id của seed (`c0000001-...`) không trùng user id ngẫu nhiên của Identity.

## 10. Xác minh email (yêu cầu i) — chưa có ở Phase 1

- **Rủi ro:** không xác minh thì ai cũng đăng ký được bằng địa chỉ của người khác và đăng ký 10 vùng. Khi Phase 2 nối Identity → Notification, nạn
  nhân sẽ nhận mail cảnh báo từ hệ thống mà họ không đăng ký: hệ thống bị lạm dụng làm công cụ spam, và uy tín máy chủ gửi mail bị hại.
- **Phase 1 không có rủi ro thực tế:** Identity không publish gì, Notification chỉ gửi cho 3 người seed `@envirowatch.local`, và SMTP là MailHog.
- **Giảm thiểu ở Phase 2 (trước khi nối event):** cột `email_verified_at`; token xác minh ngẫu nhiên (lưu băm, hết hạn 24 giờ); mail xác minh do
  Notification gửi qua event (`EmailVerificationRequested`, cần Contracts) hoặc Identity tự gửi qua SMTP; snapshot (§9.1) thêm `EmailVerified`
  và Notification **chỉ** gửi cho địa chỉ đã xác minh. Kèm theo: chuyển đăng ký trùng sang `202` (§5.4); giới hạn 10 subscription và cooldown 60
  phút của Notification đã giới hạn số mail.
- Ghi vào giới hạn đã biết (§16).

## 11. Rò rỉ dữ liệu (yêu cầu j)

- **Log:** chỉ email đã che theo đúng quy ước Notification (`alice@x.local` → `a***@x.local`, local part một ký tự → `*@domain`, không phải email →
  `***`). `EmailMask` viết lại trong Identity (không tham chiếu Notification). Log luôn kèm `UserId` để truy vết. Không bao giờ log mật khẩu, hash,
  access / refresh token, API key, khóa ký, thân request.
- Log tham số có tên, một dòng Information cho mỗi sự kiện xác thực: `Login succeeded for {UserId}`, `Login failed ({Reason}) for {EmailMasked}`,
  `User {UserId} disabled by {AdminId}`. `Reason` là mã nội bộ (`unknown-email`, `bad-password`, `throttled`, `disabled`), chỉ có trong log.
- **Thư viện:** `IdentityModelEventSource.ShowPII` giữ `false` (mặc định), để log lỗi kiểm token của `JwtBearer` không in token. Không bật
  `Include Error Detail` của Npgsql: lỗi `23505` sẽ không mang `Key (email)=(...)` vào message. `ExceptionMiddleware` của Common chỉ log
  `Request.Path` (không query string). Bước 2 có test dựng DI thật, log ở mức Trace, chạy đăng ký / đăng nhập sai / đăng nhập đúng / refresh /
  token giả / tạo API key, rồi assert không dòng log nào chứa mật khẩu, hash, token, key hay email đầy đủ (như `LogLeakTests` của Notification).
- **Phản hồi lỗi:** ProblemDetails như Environmental: `type = https://envirowatch.local/problems/<code>`, `title`, `detail` là câu viết sẵn (**không**
  phản chiếu input, không nêu đường dẫn nội bộ), `traceId`. 500 qua `ExceptionMiddleware` (chỉ `type/title/status/traceId`). 401 từ `JwtBearer`
  (`OnChallenge`) và 403 (`OnForbidden`) cũng được viết thành ProblemDetails, không để body rỗng mặc định.
- **Phản hồi thường:** không DTO nào có hash, `token_version`, `version`, trạng thái throttle, `secret_hash`. API key đầy đủ chỉ có trong phản hồi tạo key.

Danh sách mã lỗi:

| Mã | Status | Khi nào |
|---|---|---|
| `invalid-body` | 400 | JSON hỏng / sai kiểu / quá 16 KB |
| `invalid-email`, `invalid-password`, `invalid-display-name` | 400 | Đăng ký, đổi hồ sơ, đổi mật khẩu |
| `email-taken` | 409 | Đăng ký trùng (§5.4) |
| `invalid-credentials` | 401 | Mọi lỗi đăng nhập trừ hai dòng dưới |
| `account-disabled` | 403 | Mật khẩu đúng nhưng tài khoản bị vô hiệu hóa |
| `too-many-attempts` | 429 | Throttle / concurrency limiter |
| `invalid-refresh-token` | 401 | Refresh sai / hết hạn / đã thu hồi / bị dùng lại |
| `unauthorized` / `forbidden` | 401 / 403 | Thiếu / sai token; vai trò không đủ |
| `invalid-region`, `region-not-found`, `invalid-severity`, `invalid-rules`, `ineffective-subscription` | 400 / 404 | §8.1 |
| `subscription-limit-reached`, `api-key-limit-reached` | 409 | |
| `subscription-not-found`, `api-key-not-found`, `user-not-found` | 404 | |
| `cannot-modify-self`, `cannot-modify-admin` | 409 | §7.4 |

## 12. Package (yêu cầu k)

`dotnet list package --vulnerable --include-transitive` (chạy 2026-11-07):

| Project | Kết quả |
|---|---|
| `EnviroWatch.Identity.Api` | **System.Security.Cryptography.Pkcs 9.0.0** (bắc cầu): High GHSA-846f-f764-76mx, Moderate GHSA-2fmv-rv2c-59x7 |
| `EnviroWatch.Identity.Api.Tests` | Không có lỗ hổng trong đồ thị của chính nó (vẫn in cảnh báo NU1902/NU1903 của project được tham chiếu) |

`dotnet nuget why`: Pkcs 9.0.0 đến **chỉ** từ `Microsoft.EntityFrameworkCore.Design` 10.0.0 → `Microsoft.Build.Tasks.Core` 17.14.28 và
`Microsoft.CodeAnalysis.Workspaces.MSBuild` 4.14.0.

- `PrivateAssets="all"` **đã có** trong csproj của Identity. Nó chỉ ngăn package chảy sang project tham chiếu (vì vậy project test sạch), **không**
  gỡ package khỏi đồ thị của chính Identity, nên cảnh báo vẫn còn. TODO trong CLAUDE.md ("cần `PrivateAssets` hoặc nâng") vì vậy không đủ.
- `IncludeAssets` hiện có `runtime`, nên **có thể** DLL của Pkcs nằm trong output publish. **Chưa kiểm chứng.** Service không dùng CMS / S/MIME,
  nên ảnh hưởng thực tế thấp, nhưng cảnh báo build vẫn còn.
- **Đề xuất (KHÔNG tự làm, câu hỏi 14):** gỡ `Microsoft.EntityFrameworkCore.Design` khỏi Identity.Api trong commit `chore(deps)` riêng. Identity
  không dùng migrations (không có `dotnet-ef`), nên package này không có tác dụng gì; thêm lại khi Phase 2 chuyển sang migrations.
  Thay thế: thêm `PackageReference` trực tiếp tới bản Pkcs đã vá (phải tra đúng số bản vá trong advisory trước, **chưa tra**). Cách này giữ một
  package không dùng và phải theo dõi thêm một version.
- Package mới cho Bước 2:
  - **Không cần cho code chính:** BCrypt, JwtBearer (+ `JsonWebTokens` bắc cầu), Npgsql (bắc cầu qua EF provider), RateLimiting (shared framework) đều
    đã có.
  - **Cần hỏi:** `Microsoft.AspNetCore.Mvc.Testing` 10.0.0 vào `EnviroWatch.Identity.Api.Tests` (đã duyệt cho Environmental.Api.Tests, **chưa** duyệt
    cho Identity). Tôi sẽ báo dung lượng trước khi cài. Đồng hồ điều khiển: viết `ManualTimeProvider` riêng, không cài `FakeTimeProvider`.
  - Dùng trực tiếp API của `Microsoft.IdentityModel.JsonWebTokens` (gói bắc cầu) là một phụ thuộc ngầm: nâng `JwtBearer` có thể đổi version của nó.
    Chấp nhận; nếu muốn tường minh thì phải thêm `PackageReference` (hỏi).

## 13. Gateway (yêu cầu l)

- Route `identity` hiện cắt prefix `/api/identity` → service nhận `/auth/login`. **Đổi** sang `"Transforms": [{ "PathPattern": "/api/v1/{**catch-all}" }]`,
  giống `environmental`, trong **commit riêng** cuối Bước 2. Chỉ đổi route `identity`.
- URL công khai: `/api/identity/auth/register`, `/api/identity/auth/login`, `/api/identity/auth/refresh`, `/api/identity/auth/logout`, `/api/identity/me`,
  `/api/identity/me/password`, `/api/identity/me/subscriptions[/{region}]`, `/api/identity/me/api-keys[/{id}]`, `/api/identity/alert-rules`,
  `/api/identity/admin/users[...]`.
- Như Environmental: `/api/identity/health` sẽ trả 404 (ánh xạ sang `/api/v1/health`); `/health` gọi thẳng cổng 5001 vẫn chạy. Chấp nhận như Environmental.
- **Phase 3 (không làm bây giờ):** Gateway thêm `AddJwtBearer` (cùng tham số, §6.6) và tách route: `identity-public` (`/api/identity/auth/{**}`,
  `/api/identity/alert-rules`) không policy; `identity-protected` (phần còn lại) với `"AuthorizationPolicy": "authenticated"`; `environmental` với
  policy "token hoặc API key" (§2.2 (i)). Identity **vẫn tự kiểm token** (cổng 5001 đang publish ra host, không tin mạng nội bộ). YARP mặc định chuyển
  nguyên header `Authorization`.
- CORS cho Vue: đề xuất Vite proxy ở dev (cùng origin), CORS ở Gateway khi deploy. Ngoài phạm vi Identity.

## 14. Cấu trúc code, kế hoạch test (yêu cầu m)

### 14.1 Cấu trúc (4 tầng, `Domain/` thuần)

```
EnviroWatch.Identity.Api/
  Program.cs                      # CLI (--grant-admin) trước web host; DI; route group /api/v1 + policy; bootstrapper
  IdentityOptions.cs  JwtOptions.cs  (+ validator, ValidateOnStart)
  Domain/                         # không ASP.NET, không Npgsql, không MassTransit
    Accounts/   EmailAddress.cs (chuẩn hóa + quy tắc)  PasswordPolicy.cs  DisplayName.cs  Role.cs  UserAccount.cs
                AccountService.cs (register / login / refresh / logout / đổi mật khẩu, nhận TimeProvider)
                LoginThrottlePolicy.cs (thuần: failures → locked_until)
    Security/   IPasswordHasher.cs  ITokenIssuer.cs  ISecretGenerator.cs  RefreshTokenFormat.cs  ApiKeyFormat.cs  EmailMask.cs
    Subscriptions/ SubscriptionRequest.cs  SubscriptionValidator.cs  SubscriptionService.cs  RegionResolver.cs
    Rules/      AlertRuleCatalog.cs (bảng đông cứng, §8.2)
    ApiKeys/    ApiKeyService.cs  (Tầng 2)
    Admin/      AdminService.cs
    I*Store.cs  (IUserStore, IRefreshTokenStore, ILoginThrottleStore, ISubscriptionStore, IApiKeyStore)
    InMemory/   cùng ngữ nghĩa (UNIQUE, xoay vòng nguyên tử, giới hạn) để test nhanh
  Data/         IdentityDbContext.cs (SchemaMarkers)  IdentityDbBootstrapper.cs  Postgres*Store.cs  AdminCli.cs
  Messaging/    (trống ở Phase 1; Phase 2: publisher snapshot §9.2)
  Hosting/      AuthEndpoints.cs  MeEndpoints.cs  SubscriptionEndpoints.cs  ApiKeyEndpoints.cs  AdminEndpoints.cs  RuleEndpoints.cs
                ProblemResults.cs  ResponseModels.cs  IdentityPolicies.cs  SchemaBootstrapService.cs  MaintenanceService.cs
                Security/ BCryptPasswordHasher.cs  JwtTokenIssuer.cs  JwtSetup.cs (TokenValidationParameters, OnChallenge/OnForbidden)
```

- `TimeProvider` inject ở mọi chỗ cần giờ (phát token, hạn refresh, throttle, `created_at`). Không gọi `DateTime.UtcNow`.
- MassTransit: giữ đăng ký hiện có (bus không consumer, không publish) để Phase 2 không phải đổi compose. Test thay bằng harness in-memory.
- Chú thích viết "vì sao". Log tham số có tên.

### 14.2 Test Bước 2 (không mạng thật; Postgres cô lập; không RabbitMQ)

| # | Nhóm | Ca bắt buộc |
|---|---|---|
| 1 | Đăng ký | Email sai định dạng (bảng ca: thiếu `@`, hai `@`, khoảng trắng, `<`, ký tự điều khiển, non-ASCII, > 254, local > 64); mật khẩu 11 ký tự (400) / 12 (201); 72 byte (201) / 73 byte (400), kể cả chuỗi có dấu vượt 72 byte dù < 72 ký tự; `\0`; trong danh sách cấm; trùng email phần trước `@`; **trùng email khác hoa thường** (`Alice@X.local` sau `alice@x.local`) → 409; hai đăng ký song song cùng email → đúng một 201; `"role":"admin"` trong thân → tài khoản `user`; tên hiển thị rỗng / > 100 / có CR-LF |
| 2 | Đăng nhập | Sai email và sai mật khẩu → **thân phản hồi giống hệt từng byte** (trừ `traceId`); hasher được gọi đúng 1 lần ở cả hai nhánh; không phản hồi nào chứa `$2a$`/`$2b$`; hash lưu có cost **12**; NFC: đăng ký bằng chuỗi dựng sẵn, đăng nhập bằng chuỗi tổ hợp → 200; vô hiệu hóa + mật khẩu sai → 401, mật khẩu đúng → 403; nâng cost khi đăng nhập |
| 3 | Brute-force | 5 lần sai → lần 6 bị 429 **kể cả mật khẩu đúng**; email không tồn tại cũng bị 429 sau 5 lần (không lộ tồn tại); hết khóa (đồng hồ điều khiển) → được thử; backoff gấp đôi, trần 15 phút; đăng nhập đúng xóa bộ đếm; 1 giờ không sai → đếm lại; 20 yêu cầu song song → bộ đếm đúng (Postgres) |
| 4 | JWT | Hết hạn (đồng hồ điều khiển, biên `exp` ± `ClockSkew`) → 401; sai chữ ký (khóa ngẫu nhiên khác); sai `iss`; sai `aud`; `alg=none`; `alg=HS512` cùng khóa; sửa `role` thành `admin` giữ chữ ký cũ → 401; `tv` cũ sau đổi mật khẩu → 401; user bị vô hiệu hóa → 401; token thiếu `exp` → 401 |
| 5 | Khóa ký khởi động | Rỗng, khoảng trắng, không phải base64, 31 byte, placeholder hiện tại của `.env.example`, placeholder cũ `change-me-please-use-a-32-plus-char-key`, chuỗi chứa `placeholder`, 32 byte toàn `0x41` → host **không khởi động**, message nêu tên khóa và **không** chứa giá trị; khóa ngẫu nhiên 48 byte → khởi động; `appsettings.json` thật không có `Jwt:SigningKey` |
| 6 | Refresh / logout | Xoay vòng cấp token mới, token cũ hết dùng; trình lại token cũ → cả họ bị thu hồi, token mới nhất cũng hết dùng; hai refresh song song cùng token → một 200, một 401 (Postgres); hết hạn trượt / tuyệt đối; logout → 204 và refresh hết dùng; logout token rác → 204; DB chỉ có hash (không chứa token gốc ở cột nào) |
| 7 | IDOR | A tạo subscription `hanoi`; B `GET` → không thấy; B `PUT hanoi` → tạo subscription **của B**, của A không đổi; B `DELETE hanoi` → 404 và của A còn nguyên; tương tự API key: B `DELETE` key của A → 404, key của A vẫn hiệu lực; 404 cho key của người khác **giống hệt** 404 cho Id ngẫu nhiên |
| 8 | Subscription | Vùng lạ (slug, Guid không có), `HANOI` → 400; mức `Warning`/`info` → 400; mã luật lạ, trùng mã, `[]` → 400; `null` → mọi luật; không hiệu lực → 400; 10 vùng → được, vùng thứ 11 → 409, cập nhật 1 trong 10 → 200; 11 `PUT` song song vùng khác nhau → đúng 10 thành công (Postgres); `rule_ids` lưu đúng Guid của `AlertRuleCatalog` |
| 9 | Phân quyền / admin | `user` gọi `/admin/*` → 403; admin tự vô hiệu hóa → 409; admin vô hiệu hóa admin khác → 409; vô hiệu hóa → refresh của người đó hết dùng, access token cũ bị Identity từ chối; CLI `--grant-admin` idempotent, email không tồn tại → mã thoát ≠ 0, email đã che trong output |
| 10 | API key (nếu Tầng 2 được duyệt) | Khóa đầy đủ chỉ có trong phản hồi tạo; `GET` không có `key` ở bất kỳ trường nào; DB chỉ có SHA-256 (quét mọi cột của dòng, không có secret); thu hồi → `revoked_at` có ngay, introspect nội bộ (hàm Domain) trả không hợp lệ ngay; user không phải developer → 403; giới hạn 5 key; định dạng `ewk_<12>_<43>` |
| 11 | Rò rỉ log | DI thật, mức Trace, chạy cả luồng ở nhóm 1–10 → không dòng nào chứa mật khẩu, hash, access / refresh token, API key, khóa ký, email đầy đủ |
| 12 | Lỗi không lộ nội bộ | Store giả ném `NpgsqlException("...Host=postgres;Password=...")` → 500 chỉ `type/title/status/traceId`; 400 không phản chiếu input; 401 / 403 của JwtBearer là ProblemDetails |
| 13 | Bootstrapper | DB test **đã có `SchemaMarkers`** → tạo đủ bảng; chạy 2 lần không lỗi |
| 14 | Bảng đông cứng | 11 Guid luật đông cứng; `IntegrationTests`: so với bảng Alert (Guid, mã, mức, điều kiện); mọi email trong bộ ca mà Identity chấp nhận thì `NotificationOptionsValidator.IsValidEmail` cũng chấp nhận; `EmailMask` của Identity và Notification cho cùng kết quả trên bộ ca |

- **Cô lập:** `PostgresTestDatabase` tạo `identity_test_<guid>` (kèm `"SchemaMarkers"`), `DROP ... WITH (FORCE)` khi xong; không bao giờ chạm `identity_db`.
  Không cần vhost RabbitMQ vì Identity Phase 1 không dùng bus (harness in-memory). Cần `docker compose up -d postgres`.
- Endpoint test qua `WebApplicationFactory` (môi trường `Production`, khóa ký ngẫu nhiên đưa qua cấu hình in-memory của test, store thay được) **nếu
  package được duyệt**. Thay thế: Kestrel cổng ngẫu nhiên như Environmental §10.2.

### 14.3 Thử đột biến (sửa tạm, chạy test, phải ĐỎ, khôi phục) — tối thiểu 10, dự kiến 16

1. Bỏ `Verify` với hash giả khi không có user. 2. `detail` khác nhau cho sai email / sai mật khẩu. 3. `ValidateLifetime = false`. 4. Bỏ
`ValidAlgorithms` / `RequireSignedTokens = false`. 5. `ValidateIssuer = false`. 6. `ValidateAudience = false`. 7. Bỏ kiểm độ dài khóa. 8. Bỏ kiểm
placeholder. 9. Bỏ `AND user_id = @caller` trong store subscription (Postgres **và** in-memory). 10. Bind `role` từ thân đăng ký. 11. Không kiểm
`tv` / `status` ở mỗi request. 12. Bỏ phát hiện dùng lại refresh token. 13. Throttle chỉ đếm khi email tồn tại. 14. Log email không che. 15. Work
factor 4. 16. Policy `/admin/*` đổi thành `identity:user`. (+ Tầng 2: lưu secret thô; trả `key` trong `GET`; bỏ kiểm `revoked_at`; `DELETE` key không
lọc `user_id`.) Báo từng đột biến: test nào đỏ.

### 14.4 Kế hoạch kiểm chứng Bước 3

Không đọc / sửa `.env`, không `docker compose config`, không `down -v` / prune. File tạm chỉ ở `.tmp/`. **Đo ổ C: trước và sau mỗi lần build**
(hôm nay còn **7,8 GB**, sát ngưỡng dừng 5 GB; một lần build image .NET có thể dùng vài trăm MB tới hơn 1 GB, **chưa đo**).

- **3a.** Kiểm `JWT_SIGNING_KEY` set / not-set (chỉ in kết quả, không in giá trị). Chưa đặt → báo tên biến và lệnh sinh khóa, DỪNG. Đặt rồi →
  `docker compose up -d --build identity-api` trên `identity_db` đã có `SchemaMarkers`; liệt kê bảng; restart 2 lần, bảng và dữ liệu còn; nếu khóa
  là placeholder thì service phải từ chối khởi động với message nêu tên biến (log không có giá trị).
- **3b.** curl trực tiếp 5001 và qua Gateway 5000 (sau khi đổi route): register, login, me, PATCH me, subscriptions (PUT / GET / DELETE), các ca lỗi
  (400 / 401 / 403 / 404 / 409 / 429); IDOR bằng hai tài khoản; token hết hạn (đợi hoặc token ký bằng khóa test với `exp` đã qua), token giả (sửa
  `role`), `alg=none`. Đo thô thời gian sai email / sai mật khẩu. Log: chỉ in **số đếm** dòng chứa mật khẩu test / email đầy đủ / token (kỳ vọng 0).
- **3c.** Kịch bản đầy đủ với tên miền riêng `@identity-e2e.test` (`.test` là tên miền dành riêng, không bao giờ có thật): đăng ký, đăng nhập, đặt
  subscription HCMC `aqi-unhealthy`, kiểm trong `identity_db` (`rule_ids`, `email` chuẩn hóa, hash cost 12, `refresh_tokens` chỉ có hash). Dọn: in số
  dòng `users WHERE email LIKE '%@identity-e2e.test'` (và `subscriptions` / `refresh_tokens` / `login_throttle` liên quan) **trước** khi xóa, xóa đúng
  những dòng đó, không `TRUNCATE`.

## 15. Cấu hình

| Khóa | Mặc định | Biến môi trường (compose) | Bí mật |
|---|---|---|---|
| `Jwt:SigningKey` | **không có** | `Jwt__SigningKey: ${JWT_SIGNING_KEY:-}` | **Có** — chỉ trong `.env` của chủ dự án |
| `Jwt:Issuer` / `Jwt:Audience` | `envirowatch` / `envirowatch-clients` | `Jwt__Issuer: ${JWT_ISSUER:-envirowatch}` / `Jwt__Audience: ${JWT_AUDIENCE:-envirowatch-clients}` | Không |
| `Jwt:AccessTokenLifetime` | `00:15:00` | — | Không |
| `Identity:RefreshToken:SlidingLifetime` / `AbsoluteLifetime` | `7.00:00:00` / `30.00:00:00` | — | Không |
| `Identity:Password:WorkFactor` | `12` | — | Không |
| `Identity:LoginThrottle:MaxFailures` / `InitialLockout` / `MaxLockout` / `ResetAfter` | `5` / `00:01:00` / `00:15:00` / `01:00:00` | — | Không |
| `Identity:Subscriptions:MaxPerUser` | `10` | — | Không |
| `Identity:ApiKeys:MaxActivePerUser` | `5` | — | Không |

Không dùng `${JWT_SIGNING_KEY:?}`: thiếu biến sẽ làm **cả** `docker compose up` thất bại cho mọi service. Để rỗng rồi Identity tự từ chối khởi động.

## 16. Giới hạn đã biết (Phase 1)

- Chưa xác minh email (§10). Đăng ký trùng trả 409, dò được email đã đăng ký (§5.4).
- Gateway / Environmental chưa kiểm JWT; khi bật (Phase 2/3), token của người bị vô hiệu hóa còn dùng được ở đó tối đa 15 phút (§6.3).
- Chưa có rate limit theo IP (cần IP thật ở Gateway, §5.3). Kẻ biết email nạn nhân có thể làm nạn nhân bị khóa đăng nhập tối đa 15 phút.
- API key cấp ra chưa dùng được ở đâu (§2.2).
- Danh mục luật là bản sao thứ ba (§8.2), được giữ đúng bằng test đối chiếu chéo.
- Identity chưa publish event; subscription đặt ở Identity **chưa** làm Notification gửi mail (§9). Notification vẫn dùng 3 người seed.
- HTTP thuần ở dev (token đi không mã hóa giữa trình duyệt và Gateway). Production phải có TLS ở Gateway.
- **HS256 dùng khóa chung:** mọi nơi kiểm token (Identity, rồi Gateway và Environmental khi bật) đều giữ khóa có thể **phát hành** token. Lộ
  khóa ở bất kỳ nơi nào là lộ quyền ký. Hướng nâng cấp: RS256 (Identity giữ khóa riêng, nơi khác chỉ giữ khóa công khai), §6.1.
- Hash trong `users.password_hash` là BCrypt **trên digest SHA-384** (bản Enhanced). Chuỗi hash trông giống hệt BCrypt thuần (`$2a$12$...`)
  nhưng **chỉ** `EnhancedVerify` kiểm được. Mọi công cụ khác đọc bảng này phải biết điều đó.
- Refresh song song từ hai tab đăng xuất người dùng (§6.4).

## 17. Câu hỏi mở (đánh số, mỗi câu có đề xuất mặc định)

1. **Cài Tầng 2 ở Bước 2?** **Mặc định: có** — vai trò developer (admin cấp qua `PUT /admin/users/{id}/role`), tạo / liệt kê / thu hồi API key
   (§2.2), chưa xác thực key ở đâu.
2. **[BẮT BUỘC] API key được xác thực ở đâu (Phase 3)?** **Mặc định: (i)** Gateway gọi endpoint introspect nội bộ của Identity + cache 60 s / 10 s,
   fail-closed. Thay thế: (iii) nhân bản qua event nếu nhóm giữ tuyệt đối "không HTTP giữa service"; (ii) key tự chứa (không đề xuất: khó thu hồi).
3. **HS256 hay RS256?** **Mặc định: HS256**, khóa base64 ≥ 32 byte, chỉ chấp nhận HS256, có `kid`.
4. **Refresh token ở Phase 1?** **Mặc định: có** — access 15 phút; refresh 7 ngày trượt / 30 ngày tuyệt đối; xoay vòng + phát hiện dùng lại, không ân
   hạn; trả trong thân JSON. Thay thế: cookie `HttpOnly` (§6.4) hoặc chỉ access token 60 phút.
5. **Đăng ký trùng email?** **Mặc định: 409 `email-taken`**, chuyển sang `202` uniform khi có xác minh email (Phase 2).
6. **Chính sách mật khẩu?** **Mặc định:** 12 ký tự .. 72 byte UTF-8, từ chối khi quá 72 byte (không cắt, không băm trước), NFC, cấm ký tự điều khiển,
   không luật thành phần, danh sách cấm nhỏ; BCrypt cost 12, tự nâng cost khi đăng nhập.
7. **Chống brute-force?** **Mặc định:** throttle theo email trong Postgres (5 lần → 1 phút, gấp đôi tới 15 phút, 429 kể cả mật khẩu đúng, áp cả email
   không tồn tại) + `ConcurrencyLimiter` 4 phép băm. Theo IP: Phase 3 ở Gateway.
8. **Tài khoản bị vô hiệu hóa + mật khẩu đúng?** **Mặc định: 403 `account-disabled`**. Thay thế: 401 chung.
9. **Admin đầu tiên?** **Mặc định: CLI `--grant-admin <email>`** cho tài khoản đã đăng ký; không có mật khẩu trong env / code.
10. **Subscription?** **Mặc định:** địa chỉ hóa theo vùng dưới `/me` (không Id trong URL); tối đa 10 / người; `rules: null` = mọi luật, `[]` = lỗi; từ chối
    subscription không bao giờ kích hoạt; API dùng mã luật, DB lưu Guid.
11. **Danh mục luật?** **Mặc định:** bản sao `Domain/AlertRuleCatalog.cs` + test đối chiếu chéo trong `IntegrationTests` (thêm `ProjectReference` tới
    Identity.Api). Thay thế: đưa lên Contracts (cả nhóm quyết).
12. **Code kiểm JWT dùng chung?** **Mặc định:** Phase 1 nằm trong Identity; Phase 2 chuyển lên `EnviroWatch.Common` khi Gateway / Environmental bật JWT.
13. **Hướng event Phase 2** (§9): **Mặc định: đồng ý hướng** `UserSubscriptionsSnapshot` theo người dùng + `Version` + outbox theo trạng thái
    (`published_version`). Phase 1 không thêm gì vào Contracts, không publish; chỉ có sẵn hai cột `version` / `published_version`.
14. **Lỗ hổng Pkcs 9.0.0** (§12): **Mặc định:** gỡ `Microsoft.EntityFrameworkCore.Design` khỏi Identity.Api trong commit `chore(deps)` riêng (chờ anh/chị
    đồng ý). Thay thế: ghim Pkcs bản vá trực tiếp.
15. **`Microsoft.AspNetCore.Mvc.Testing` 10.0.0 cho `EnviroWatch.Identity.Api.Tests`?** **Mặc định: xin cài** (báo dung lượng trước). Thay thế: Kestrel cổng
    ngẫu nhiên.
16. **Đổi route Gateway `identity` sang `PathPattern: "/api/v1/{**catch-all}"`** trong commit riêng cuối Bước 2. **Mặc định: có.**
17. **Tên hiển thị bắt buộc khi đăng ký?** **Mặc định: có**, 1..100 ký tự sau khi làm sạch (Notification dùng trong lời chào của mail).
18. **Giữ đăng ký MassTransit trong Identity ở Phase 1** (bus không consumer, không publish)? **Mặc định: giữ**, để Phase 2 không đổi compose. Thay thế: gỡ
    tới Phase 2 (Identity khởi động được khi RabbitMQ sập).
19. **Test Postgres cô lập ngay ở Bước 2** (`identity_test_<guid>`)? **Mặc định: có**, như Environmental / Notification.
20. **`.env.example`**: đổi giá trị mẫu `JWT_SIGNING_KEY` thành `REPLACE_WITH_BASE64_OF_48_RANDOM_BYTES` + chú thích lệnh sinh khóa (Bước 2). **Mặc định: có.**
    Nếu `.env` thật đang giữ giá trị mẫu cũ, Identity sẽ từ chối khởi động cho tới khi anh/chị tự đặt khóa thật.

## 18. Quyết định đã chốt (chủ dự án duyệt 2026-11-07, sau commit 39eaa9b)

| Câu | Quyết định |
|---|---|
| 1 | **Cài Tầng 2, theo thứ tự:** làm hết Tầng 1 → test xanh → thử đột biến → commit; **sau đó** Tầng 2 trong các commit riêng. Báo cáo một lần cuối Bước 2. |
| 2 | **(i)** Gateway hỏi endpoint introspect của Identity + cache. **Cài ở Phase 3.** Phase 1 chỉ cấp phát / thu hồi key. |
| 3, 4, 5, 7, 8, 9, 10, 11, 12, 13 | Theo mặc định §17. |
| 6 | **Đổi:** theo NIST SP 800-63B-4. Tối thiểu **15** ký tự, tối đa **128** ký tự (đếm theo `Rune`). **Không** từ chối theo 72 byte. Băm bằng `EnhancedHashPassword` / `EnhancedVerify` (tiền băm SHA-384). Test bắt buộc: hai mật khẩu giống 80 ký tự đầu, khác phần sau → xác thực khác nhau; mật khẩu tiếng Việt có dấu 60 ký tự đăng ký và đăng nhập được; NFC. Bản 4.0.3 không như kỳ vọng → DỪNG và báo. |
| 14 | **Đổi:** gỡ `Microsoft.EntityFrameworkCore.Design` khỏi Identity.Api (commit `chore(deps)` riêng). Ngoại lệ **duy nhất** cho quy tắc không sửa service khác: Environmental.Api có cùng package và không dùng → gỡ trong commit `chore(deps)` riêng, chạy lại test Environmental. Cập nhật TODO Pkcs trong CLAUDE.md. |
| 15–20 | Theo mặc định §17. |

Bổ sung:

- §16: giới hạn đã biết về khóa chung HS256 (đã thêm).
- `--grant-admin` / `--revoke-admin` **không** đòi `Jwt:SigningKey`, chỉ cần kết nối DB. Có test.
- Đo thời gian BCrypt thật (work factor 12, bản Enhanced) và báo. Quá 500 ms thì đề xuất work factor khác và chờ quyết.
- Báo cách kiểm hạn token (TimeProvider của host hay `LifetimeValidator` riêng).
- Khóa JWT do chủ dự án tự đặt vào `.env` trước Bước 3a; chỉ kiểm set / not-set.

## 19. Kết quả Bước 2 (2026-11-07 → 2026-11-08)

**Test:** `EnviroWatch.Identity.Api.Tests` **289/289** (chạy 3 lần liên tiếp đều xanh); `EnviroWatch.IntegrationTests` **66/66** (57 ca mới
trong `IdentityCrossCheckTests`); `EnviroWatch.Environmental.Api.Tests` 225/225 sau khi gỡ EF Design. Các test Postgres chạy trên
`identity_test_<guid>` (có sẵn `SchemaMarkers`), DROP khi xong: sau mỗi lần chạy không còn database `identity_test_%`, `identity_db`
vẫn chỉ có `SchemaMarkers`. Bước 2 **không** chạm RabbitMQ (harness in-memory), không build Docker.

| File test | Nội dung chính |
|---|---|
| `PasswordHasherTests` | BCrypt.Net-Next 4.0.3 **thật**: cost 12; 80 ký tự đầu giống nhau → BCrypt thuần coi là một, bản Enhanced phân biệt; mật khẩu tiếng Việt 60 ký tự (> 72 byte); NFC; hash hỏng không ném; đo thời gian |
| `AccountRulesTests`, `PolicyRulesTests` | email, mật khẩu (15..128 rune, không giới hạn byte), tên, che email, throttle, khóa ký, refresh token, vùng, subscription, 11 Guid luật |
| `AccountServiceTests` | đúng **một** phép băm cho email lạ / sai mật khẩu / rác; throttle (cả email không tồn tại, 429 kể cả mật khẩu đúng); xoay vòng + dùng lại → thu hồi cả họ; hạn trượt / tuyệt đối; đổi mật khẩu |
| `AuthEndpointTests`, `JwtValidationTests` | HTTP thật: 201/409/400, `role` trong thân bị bỏ qua, thân phản hồi giống hệt từng byte; JWT hết hạn (đồng hồ điều khiển, biên skew), sai khóa, sai iss/aud, `alg=none`, HS384, thiếu `exp`/`sub`/`tv`, sửa `role`, `tv` cũ, user bị vô hiệu hóa |
| `SubscriptionEndpointTests`, `AdminEndpointTests`, `DeveloperRoleTests` | IDOR hai tài khoản; luồng proposal HCMC; giới hạn 10; admin; vai trò developer |
| `ApiKeyTests`, `PostgresApiKeyStoreTests` | hiển thị đúng một lần, DB chỉ có SHA-256, thu hồi có hiệu lực ngay, IDOR, 403 cho user thường, giới hạn 5, `VerifyAsync`, key không vào log |
| `LeakTests` | log mức Trace của cả host (ASP.NET Core + JwtBearer): không mật khẩu / hash / token / khóa / email đầy đủ; 500 trần; 400 không phản chiếu input |
| `ConfigurationTests` | khóa xấu bị từ chối (DI `IStartupValidator` + **tiến trình thật**); `appsettings*.json` không có `SigningKey`; placeholder của `.env.example` bị từ chối |
| `PostgresStoreTests`, `AdminCliTests` | SQL thật + đồng thời (10 đăng ký cùng email → 1; 10 lần xoay cùng token → 1; 20 lần sai → đếm đủ 20; 15 subscription → đúng 10); CLI chạy **tiến trình thật** không có khóa ký |

**Thời gian BCrypt** (work factor 12, bản Enhanced, máy dev 12 lõi, 7 lần): băm trung vị **231 ms** (230–242), kiểm trung vị **234 ms**
(230–249). Dưới ngưỡng 500 ms → giữ 12.

**Kiểm hạn token:** `LifetimeValidator` riêng dùng `TimeProvider` của host. Đã kiểm: DLL `Microsoft.IdentityModel.Tokens` /
`JsonWebTokens` 8.0.1 không tham chiếu `TimeProvider` (lấy giờ hệ thống). Delegate tự đòi có `exp`; skew 30 s (+15:29 còn, +15:30 hết).

**Thử đột biến** (script tạm trong `.tmp/`, đã xóa sau khi chạy: sửa → chạy test liên quan → khôi phục → kiểm SHA-256 mọi file nguồn):

| Phần | Kết quả | Ghi chú |
|---|---|---|
| Tầng 1 | **34/35 đỏ** | Sống: M10 (bỏ so khớp chính xác placeholder đã biết) — đúng dự đoán, quy tắc từ khóa chặn cùng các giá trị đó (lớp trùng chức năng, giữ lại như tài liệu sống) |
| Tầng 2a (vai trò) | 4/4 đỏ | |
| Tầng 2b (API key) | 14/14 đỏ | |

Ba đột biến phụ thuộc chạy đua (bỏ `FOR UPDATE` ở subscription / throttle / API key, bỏ `revoked_at IS NULL` khi xoay) đỏ 3/3 lần chạy.

**Khác bản nháp / phát hiện trong Bước 2:**
- **Lỗi thật do test bắt:** literal mảng `'{read}'` trong SQL của bootstrapper làm `ExecuteSqlRawAsync` ném `FormatException` (ngoặc nhọn bị
  coi là chỗ giữ tham số) → service sẽ chết lúc khởi động. Đổi sang `ARRAY['read']`. Bất kỳ ai sửa bootstrapper: **không dùng ngoặc nhọn
  trong khối SQL, kể cả trong chú thích**.
- Test "khóa xấu → không khởi động" không dùng `WebApplicationFactory`: khi host chết lúc start, nó có lúc ném `ObjectDisposedException`
  thay cho lỗi gốc (chạy đua, đã thấy thật). Thay bằng DI `IStartupValidator` + chạy tiến trình thật.
- Phản hồi tạo API key có `Cache-Control: no-store`. **Chưa** thêm cho phản hồi login / refresh (RFC 6749 §5.1 khuyến nghị) — đề xuất làm
  trong một commit nhỏ, chờ duyệt.
- Giới hạn đồng thời (`ConcurrencyLimiter`) chỉ kiểm qua metadata endpoint, không có test tải.
- Thời gian phản hồi bằng nhau chỉ chứng minh bằng đếm số phép băm (Bước 2) + đo thực nghiệm ở Bước 3b (§20).
- Khóa `key_id` (60 bit) trùng nhau giữa hai key: chưa xử lý thử lại (xác suất không đáng kể; Postgres sẽ trả 500 do UNIQUE).
- Ổ C: 7,8 GB đầu Bước 2 → **6,9 GB** sau Bước 2 (bin/obj + cache NuGet). Chưa build Docker; Bước 3a phải đo trước khi build.

## 20. Kết quả Bước 3 (container thật, 2026-11-08)

- **3a:** khóa xấu (rỗng / placeholder cũ / 16 byte) → container thoát, log nêu lý do, giá trị khóa 0 lần; bootstrapper trên `identity_db`
  có sẵn `SchemaMarkers` tạo đủ 5 bảng, restart 2 lần không lỗi; smoke 43/43 (trực tiếp 5001 và qua Gateway `/api/identity/...`); rò rỉ
  trong log 0; `--grant-admin` chạy với khóa rỗng. Phát hiện: lỗi khởi động thoát bằng tín hiệu (mã 139) và in hai stack trace → sửa ở
  `6023a7e` (một dòng `FTL`, mã 1; đã kiểm lại trong container).
- **3b:** hạn token thật (`Jwt:AccessTokenLifetime=00:01:00`): 200 lần cuối +89,1 s, 401 lúc +90,2 s; thu hồi bằng `token_version` ngay
  sau `--grant-admin`; IDOR 404 với thân giống ca không tồn tại (trực tiếp + Gateway); Tầng 2 (secret 0 lần trong DB, chỉ SHA-256); sống
  qua restart (refresh, throttle, token đã thu hồi); throttle 429 + `Retry-After: 60`; 40 đăng nhập song song → 20×200 + 20×429 (không
  503; 20 song song vừa đủ 4 chạy + 16 chờ nên không bị từ chối); rò rỉ log 0.
- **Thời gian phản hồi (thực nghiệm, KHÔNG phải chứng minh):** 40 mẫu mỗi nhóm, tuần tự, đo ở client qua localhost trên một máy, chỉ cổng
  5001 (chưa đo qua Gateway): email lạ trung vị 257 ms / p95 287 ms; sai mật khẩu trung vị 254 ms / p95 275 ms.
- **Giới hạn của phép đếm rò rỉ 3b:** log của container tạm dùng cho ca hạn token 1 phút đã bị xóa theo `--rm` nên không được đếm.
- **Sau 3b:** dùng lại refresh token tăng `token_version` (§6.4); logout giữ nguyên (access token sống tối đa 15 phút, đánh đổi có chủ đích).
- **Introspect API key:** không thêm endpoint hay CLI tạm; `VerifyAsync` chỉ kiểm bằng test đơn vị và test Postgres, chưa kiểm trong
  container — làm ở Phase 3 cùng Gateway (quyết định sau Bước 3b).
