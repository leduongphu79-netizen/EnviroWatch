# API Gateway (YARP, cổng 5000) — Thiết kế

> **Trạng thái: BẢN NHÁP Bước 1, CHỜ chủ dự án duyệt.** Chưa sửa code nào. Quyết định sẽ ghi ở cuối tài liệu sau khi duyệt.
> Khuôn mẫu: `docs/identity-api-design.md` (§6 JWT, §2.2 API key, §16 giới hạn, §19–§20 kết quả), `docs/environmental-api-design.md`
> (§4 endpoint, §4.7 lỗi, §7 xác thực). Quy tắc làm việc: `docs/prompts/identity-api-phase1.md` (13 quy tắc) + đo ổ C: trước / sau mỗi lần
> build (dừng nếu < 5 GB), scratch chỉ trong `.tmp/`, không push, không đọc `.env`.
> **Contracts không đổi.** Alert / Ingestion / Notification / Environmental **không sửa**. Identity chỉ thêm endpoint introspect nội bộ (Tầng 2).
> Không có giá trị bí mật nào trong tài liệu này; khóa chỉ được nhắc bằng **tên biến**.

## 0. Hiện trạng (Bước 0, đọc ngày 2026-11-08)

| Hạng mục | Hiện có |
|---|---|
| Code | `Program.cs` 20 dòng: Serilog (Common), `ExceptionMiddleware` (Common), `/health`, `GET /` (`{service:"gateway",status:"alive"}`), `MapReverseProxy()` |
| Route YARP | `identity`: `/api/identity/{**catch-all}` → `PathPattern /api/v1/{**catch-all}` → `identity-cluster` (`http://identity-api:8080/`). `environmental`: `/api/environmental/{**catch-all}` → `/api/v1/{**catch-all}` → `environmental-cluster`. **Mọi method, mọi đường con** đều được chuyển tiếp |
| Ngoài proxy | **Không có gì:** không JWT (package `JwtBearer` 10.0.0 có trong csproj nhưng chưa dùng), không rate limit, không CORS, không xóa header, không timeout riêng (mặc định YARP), không giới hạn body riêng (mặc định Kestrel 30 MB), lỗi đích sập → mã YARP với thân rỗng |
| Cấu hình | `appsettings.json` (route + cluster), `appsettings.Development.json` (đích `localhost:5001/5002`). `AllowedHosts: "*"` |
| Compose | `gateway`: chỉ `ASPNETCORE_ENVIRONMENT` + `ASPNETCORE_URLS`, cổng `${GATEWAY_PORT:-5000}:8080`, `depends_on` identity + environmental. **Không** nhận biến `Jwt__*` |
| Test | **Không có project test nào cho Gateway.** Mới chỉ kiểm bằng curl ở Bước 3b của Environmental / Identity (cùng kết quả qua 5000 và 5001/5002; URL cũ `/api/environmental/api/v1/...` → 404) |
| `.http` | Còn mẫu `weatherforecast` của template (rác, xóa ở Bước 2) |
| Đi vòng | Cổng 5001 và 5002 publish ra host ở dev → ai cũng gọi thẳng service, bỏ qua Gateway. **Ghi nhận như giới hạn dev, không đổi compose ở bước này** (§13) |

Hệ quả quan trọng của catch-all hiện tại: **mọi endpoint mới của Identity tự động lộ ra ngoài** qua `/api/identity/...`, kể cả endpoint
introspect nội bộ nếu nó nằm dưới `/api/v1`. Đó là lý do chính để chuyển sang allowlist (§1).

Identity đã có sẵn những thứ Gateway cần dùng lại (đọc để hiểu, **không** tham chiếu từ Gateway): `JwtOptions` + `JwtSigningKeyRules`
(quy tắc khóa), `JwtSetup.CreateValidationParameters` (HS256 cố định, `LifetimeValidator` dùng `TimeProvider`, skew 30 s), claim `sub` / `role`
/ `tv` / `jti`, `ApiKeyFormat` (`ewk_<12 base32>_<43 base64url>`), `ApiKeyService.VerifyAsync` (đúng định dạng → tra `key_id` → chưa thu hồi →
`FixedTimeEquals` SHA-256 → chủ key `active` và còn `developer`/`admin`).

## 1. Bảng route (allowlist)

**Đề xuất:** thay hai catch-all bằng **một route YARP cho mỗi endpoint công khai**, có `Methods` cố định. Đường không khớp route nào → **404**
ProblemDetails `not-found` do Gateway viết (`MapFallback`), **thân giống hệt nhau** cho mọi đường lạ (kể cả `/api/identity/internal/...`), không
chuyển tiếp. Method sai trên đường có thật cũng → 404 (YARP không khớp route), không 405: không xác nhận đường tồn tại.
**Lý do:** catch-all biến mọi endpoint mới của service (kể cả nội bộ) thành công khai mà không ai quyết. Allowlist bắt người thêm endpoint phải
khai báo cả quyền lẫn hạn mức. **Thay thế:** giữ catch-all + danh sách chặn (`/internal/**`). Ít cấu hình hơn, nhưng mặc định là "mở".

Cột "Xác thực": **ẩn danh** = không cần, nhưng nếu gửi kèm thông tin xác thực thì nó phải hợp lệ (§2.4); **đăng nhập** = JWT hợp lệ;
**developer** = JWT có `role` ∈ {developer, admin}; **admin** = JWT có `role` = admin. Cột "API key": có chấp nhận `X-Api-Key` không (Tầng 2).

| # | Method + đường công khai | Đích (đường nội bộ) | Xác thực | API key | Hạn mức (§4) |
|---|---|---|---|---|---|
| E1 | `GET /api/environmental/regions` | environmental `/api/v1/regions` | ẩn danh | có | `data` |
| E2 | `GET /api/environmental/metrics` | `/api/v1/metrics` | ẩn danh | có | `data` |
| E3 | `GET /api/environmental/regions/{region}/current` | `/api/v1/regions/{region}/current` | ẩn danh | có | `data` |
| E4 | `GET /api/environmental/regions/{region}/history` | `/api/v1/regions/{region}/history` (giữ query) | ẩn danh | có | `data` |
| E5 | `GET /api/environmental/map` | `/api/v1/map` | ẩn danh | có | `data` |
| E6 | `GET /api/environmental/fires` | `/api/v1/fires` | ẩn danh | có | `data` |
| I1 | `POST /api/identity/auth/register` | identity `/api/v1/auth/register` | ẩn danh | **không** | `auth-strict` |
| I2 | `POST /api/identity/auth/login` | `/api/v1/auth/login` | ẩn danh | không | `auth-strict` |
| I3 | `POST /api/identity/auth/refresh` | `/api/v1/auth/refresh` | ẩn danh | không | `auth-token` |
| I4 | `POST /api/identity/auth/logout` | `/api/v1/auth/logout` | ẩn danh | không | `auth-token` |
| I5 | `GET /api/identity/alert-rules` | `/api/v1/alert-rules` | ẩn danh | không | `data` |
| I6 | `GET, PATCH /api/identity/me` | `/api/v1/me` | đăng nhập | không | `account` |
| I7 | `POST /api/identity/me/password` | `/api/v1/me/password` | đăng nhập | không | `auth-strict` (băm BCrypt) |
| I8 | `GET /api/identity/me/subscriptions` | `/api/v1/me/subscriptions` | đăng nhập | không | `account` |
| I9 | `PUT, DELETE /api/identity/me/subscriptions/{region}` | `/api/v1/me/subscriptions/{region}` | đăng nhập | không | `account` |
| I10 | `GET, POST /api/identity/me/api-keys` | `/api/v1/me/api-keys` | developer | không | `account` |
| I11 | `DELETE /api/identity/me/api-keys/{id}` | `/api/v1/me/api-keys/{id}` | developer | không | `account` |
| I12 | `GET /api/identity/admin/users` | `/api/v1/admin/users` (giữ query) | admin | không | `account` |
| I13 | `POST /api/identity/admin/users/{id}/disable` · `/enable` | `/api/v1/admin/users/{id}/disable` · `/enable` | admin | không | `account` |
| I14 | `PUT /api/identity/admin/users/{id}/role` | `/api/v1/admin/users/{id}/role` | admin | không | `account` |
| N1 | `GET /api/notifications` | notification `/api/v1/notifications` (giữ query) | đăng nhập | không | `account` |
| N2 | `GET /api/notifications/unread-count` | `/api/v1/notifications/unread-count` | đăng nhập | không | `account` |
| N3 | `POST /api/notifications/{id}/read` | `/api/v1/notifications/{id}/read` | đăng nhập | không | `account` |
| N4 | `POST /api/notifications/read-all` | `/api/v1/notifications/read-all` | đăng nhập | không | `account` |
| G1 | `GET /health` | Gateway tự trả (§10) | ẩn danh | — | chỉ `flood` |
| G2 | `GET /` | Gateway tự trả `{service, status}` (giữ như hiện tại) | ẩn danh | — | chỉ `flood` |
| — | `OPTIONS` (preflight) mọi đường trên | CORS middleware trả, **không** chuyển tiếp (§5) | — | — | chỉ `flood` |
| — | **mọi thứ khác** (kể cả `/api/identity/internal/**`, `/internal/**`, `/api/identity/health`, `/api/environmental/health`) | **không chuyển tiếp** | — | — | 404 `not-found` |

Chi tiết:

- **Environmental công khai, kể cả `history`:** đúng proposal ("dashboard công khai xem được dữ liệu môi trường"). Đăng nhập / API key chỉ đổi
  **phân vùng hạn mức** (cao hơn), không mở thêm dữ liệu.
- **Gateway kiểm vai trò ở I10–I14 bằng claim `role` trong token** (chặn sớm). Identity vẫn kiểm lại bằng **DB** + `token_version` ở mọi
  `/me/*`, `/admin/*` (§3). Gateway không bao giờ là lớp kiểm duy nhất cho route cần đăng nhập (bất biến có test, §3).
- **API key chỉ dùng cho E1–E6** (quyền `read`, design Identity §2.2). Gửi `X-Api-Key` tới route Identity → **401 `credential-not-accepted`**,
  **không** gọi introspect (route đã biết trước khi xác thực, nên luật này cũng chống khuếch đại, §8).
- **Biến route** (`{region}`, `{id}`): YARP ráp lại bằng `PathPattern`, giá trị được mã hóa lại; không có catch-all nên không thể chèn thêm đoạn
  đường. Test các biến thể vượt thư mục: `/api/identity/me/..%2Finternal`, `%2e%2e`, `//`, chữ hoa `/API/IDENTITY/...`, dấu `/` cuối, `;`.
- **Query string:** chỉ E4 (`metric`, `hours`) và I12 (`page`, `pageSize`, `role`, `status`) cần; YARP mặc định giữ query. Đề xuất giữ nguyên ở
  mọi route (service tự validate, đã có test). Thay thế: xóa query ở route không cần. Không đáng thêm cấu hình.
- **Kiểm lúc khởi động:** mọi route YARP phải có `AuthorizationPolicy` và `RateLimiterPolicy` khai báo **tường minh** (kể cả `anonymous`), và mọi
  route có `Methods`; thiếu → Gateway từ chối khởi động (một dòng `FTL`, mã 1, như Identity). Như vậy không ai thêm được route "mở" do quên.
- Đổi `GET /` thành 404? Không cần: đã khai báo, không chuyển tiếp, không lộ gì ngoài tên "gateway".

## 2. Xác thực JWT

### 2.1 Tham số kiểm (giống Identity `JwtSetup.CreateValidationParameters`, trừ bước DB)

| Tham số | Giá trị | Lý do |
|---|---|---|
| `ValidAlgorithms` | **chỉ** `HS256` | `alg=none`, `HS384/HS512` cùng khóa, `RS256` (nhầm thuật toán) đều bị loại |
| `RequireSignedTokens`, `ValidateIssuerSigningKey` | `true` | |
| `ValidIssuer` / `ValidAudience` | `Jwt:Issuer` / `Jwt:Audience` (cùng nguồn compose như Identity: `JWT_ISSUER` / `JWT_AUDIENCE`) | Token của hệ khác dùng chung khóa (nếu có) bị loại |
| `ValidTypes` | `["JWT"]` | Như Identity |
| `RequireExpirationTime`, `ValidateLifetime` | `true`, kiểm bằng `LifetimeValidator` dùng **`TimeProvider`** của host (IdentityModel 8.0.1 không dùng `TimeProvider`, đã kiểm ở Identity §19), tự đòi có `exp` | Test hết hạn chạy được với đồng hồ điều khiển |
| `ClockSkew` | `Jwt:ClockSkew` = **30 s**, chặn 0..2 phút như Identity | |
| `MapInboundClaims` | `false`; `NameClaimType = "sub"`, `RoleClaimType = "role"` | |
| Claim bắt buộc | `sub` là Guid; `role` ∈ {`user`, `developer`, `admin`} | Thiếu / lạ → 401 (token "hợp lệ chữ ký" nhưng sai hình dạng là dấu hiệu lỗi phát hành hoặc khóa bị lạm dụng). `tv` **không** đòi: Gateway không dùng (§3) |
| `IncludeErrorDetails` | `false`; `WWW-Authenticate: Bearer` không kèm `error_description` | Không nói lý do thật cho kẻ dò |
| `IdentityModelEventSource.ShowPII` | `false` (mặc định, có test) | Log lỗi kiểm token không in token |
| Header | Chỉ `Authorization: Bearer <token>`; nhiều header `Authorization`, scheme khác (`Basic`), token rỗng → 401 | |

401 / 403 do `JwtBearer` sinh ra (`OnChallenge`, `OnForbidden`) được viết thành ProblemDetails (`unauthorized` / `forbidden`), như Identity.

### 2.2 Kiểm khóa lúc khởi động

`Jwt:SigningKey` (biến `Jwt__SigningKey`, compose `${JWT_SIGNING_KEY:-}` — **cùng biến Identity dùng**). Áp **đúng** quy tắc của Identity:
rỗng / khoảng trắng; chứa `change-me` / `changeme` / `placeholder` / `example` / `replace`; trùng chính xác hai placeholder đã biết; không phải
base64; < 32 byte; < 16 giá trị byte khác nhau → **từ chối khởi động**: đúng một dòng `FTL` nêu **tên** khóa + lý do (không giá trị, không độ dài
thật), mã thoát 1 (kiểm `IStartupValidator` trước `app.Run`, như `6023a7e` của Identity). `Jwt:Issuer`, `Jwt:Audience` rỗng cũng từ chối.

### 2.3 Giữ hai nơi đồng bộ

| Phương án | Ưu | Nhược |
|---|---|---|
| **A. Sao chép quy tắc sang Gateway + test đối chiếu trong `IntegrationTests` (đề xuất)** | Không đụng Common / Identity; cùng khuôn với bảng luật Alert↔Notification↔Identity | Hai bản code. Test đối chiếu là thứ duy nhất giữ chúng khớp |
| B. Chuyển `JwtSigningKeyRules` + tham số kiểm lên `EnviroWatch.Common` | Một bản | Sửa Common = kéo `JwtBearer` vào mọi worker (Identity §6.6 đã nêu); sửa Identity ngoài phạm vi cho phép |
| C. Gateway tham chiếu project Identity.Api | Một bản | Gateway kéo cả Npgsql, MassTransit, BCrypt của Identity. Loại |

**Test đối chiếu (A):** `GatewayIdentityCrossCheckTests` (thêm `ProjectReference` tới Gateway trong `IntegrationTests`): bộ ca chung (rỗng,
khoảng trắng, từng từ placeholder, hai placeholder chính xác, không base64, 31 / 32 byte, 32 byte toàn một giá trị, 15 / 16 giá trị khác nhau, khóa
ngẫu nhiên 32 / 48 / 64 byte sinh lúc chạy) → hai bên cùng chấp nhận / cùng từ chối **và** cùng lý do; tham số kiểm token (`ValidAlgorithms`,
`ValidTypes`, `ClockSkew` mặc định, `RequireSignedTokens`, issuer/audience đọc cùng tên khóa) bằng nhau; claim `sub` / `role` cùng tên; tập vai trò
Gateway = tập vai trò Identity (`Roles`). Thêm một ca "token Identity phát hành được Gateway chấp nhận" (issuer thật của Identity + khóa sinh lúc chạy).

### 2.4 Thông tin xác thực gửi kèm trên route ẩn danh

**Đề xuất:** có `Authorization` hoặc `X-Api-Key` mà **không hợp lệ** → **401** ở **mọi** route, kể cả route ẩn danh (không lặng lẽ hạ xuống
ẩn danh). **Lý do:** developer có key bị thu hồi thấy lỗi ngay thay vì âm thầm bị hạn mức thấp; Vue có token hết hạn biết phải refresh. Ngoại lệ:
`/auth/refresh`, `/auth/logout`, `/auth/login`, `/auth/register` **bỏ qua** `Authorization` (Vue có thể gửi kèm token hết hạn khi refresh — đúng ca
cần refresh). **Thay thế:** bỏ qua credential sai trên route ẩn danh (dễ tính hơn cho client, nhưng che lỗi). Câu hỏi 4.

## 3. GIỚI HẠN ĐÃ BIẾT — `token_version` và thu hồi tức thì

Gateway **không** biết `token_version`: token bị thu hồi (đổi mật khẩu, đổi vai trò, vô hiệu hóa, phát hiện dùng lại refresh token) vẫn **qua
Gateway** tới khi hết hạn (≤ 15 phút + 30 s skew). Với bảng route ở §1, tác động thực tế là:

| Route | Ai kiểm `tv` | Token đã thu hồi dùng được gì |
|---|---|---|
| I6–I14 (`/me/*`, `/admin/*`) | **Identity** (mỗi request, theo DB) | Không gì: qua Gateway nhưng Identity trả 401. Admin bị hạ vai trò vẫn qua bộ lọc vai trò của Gateway nhưng Identity chặn |
| E1–E6 (dữ liệu môi trường) | Không ai | Chỉ **hạn mức tầng `user`** thay vì tầng ẩn danh (dữ liệu vốn công khai) |

| Phương án | Cách làm | Đánh đổi |
|---|---|---|
| **A. Chấp nhận + ghi tài liệu + bất biến có test (đề xuất)** | Không đổi gì; thêm test: **mọi route cần đăng nhập / developer / admin phải trỏ tới `identity-cluster`** (nơi kiểm `tv`). Ai thêm route cần đăng nhập trỏ tới service khác thì test đỏ và buộc chọn B / C | Không thêm phụ thuộc runtime. Cửa sổ 15 phút chỉ còn ý nghĩa "hạn mức user" |
| B. Cache introspect JWT ngắn cho route nhạy cảm | Identity thêm `/internal/tokens/introspect` (`sub`, `tv` → còn hiệu lực?), Gateway cache 30–60 s theo `jti` | Thêm endpoint Identity ngoài phạm vi cho phép; thêm phụ thuộc Gateway → Identity trên đường JWT. Hiện **không có** route nhạy cảm nào Identity không tự kiểm |
| C. Chỉ route admin hỏi Identity | Như B, chỉ I12–I14 | Vô ích lúc này: Identity đã kiểm vai trò admin **theo DB** ở mọi `/admin/*` |
| D. Access token ngắn hơn (5 phút) | Đổi `Jwt:AccessTokenLifetime` | Refresh dày gấp 3; sửa cấu hình Identity (ngoài phạm vi) |

**Đề xuất A.** Lý do: với allowlist hiện tại, Identity luôn là lớp kiểm cuối cho mọi thứ cần đăng nhập; B/C chỉ trả giá phụ thuộc mà không mua
thêm an toàn. Ghi vào §13 và CLAUDE.md.

> **Thay đổi 2026-11-08 (`docs/notification-api-design.md` §4.5, §6.3).** Bất biến nay là: route cần đăng nhập ⇒ cluster thuộc `RouteFacts.SelfAuthenticatingClusters`
> = {`identity-cluster`, `notification-cluster`}: service **tự kiểm JWT** (cùng tham số, có test đối chiếu), Gateway không bao giờ là lớp kiểm duy nhất. Bất biến này **yếu hơn** bản cũ: nó **không còn** đảm bảo thu hồi
> tức thì, vì Notification không có `token_version`. Với N1–N4 không ai kiểm `tv`: token đã thu hồi đọc / đánh dấu đã đọc thông báo **của chính chủ** tối đa 15 phút 30 giây (đã chấp nhận). Mọi `/me/*`, `/admin/*` vẫn do Identity kiểm `tv`.
> `RouteTableValidator` từ chối khởi động nếu route `notification-cluster` để `anonymous` hoặc nhận API key. Tập cluster là hằng trong mã, không phải cấu hình.

## 4. Giới hạn tần suất

### 4.1 Lớp và thứ tự (thứ tự middleware là một phần của thiết kế bảo mật)

```
request ─▶ RequestId ─▶ xóa header nội bộ ─▶ CORS ─▶ [L1 flood: theo IP, MỌI request] ─▶ Routing (biết route)
        ─▶ kiểm hình dạng credential (§8.4: cả hai → 400; X-Api-Key trên route Identity → 401)
        ─▶ Authentication (JWT rẻ; API key: định dạng → cache → [L2 introspect: theo IP] → Identity)
        ─▶ Authorization (policy route)
        ─▶ [L3 theo route: auth-strict / auth-token theo IP; data / account theo danh tính] ─▶ YARP
```

| Lớp | Phân vùng | Mặc định đề xuất (cấu hình `Gateway:RateLimiting:*`) | Mục đích |
|---|---|---|---|
| **L1 `flood`** | IP | 600 / phút (cửa sổ trượt 6 đoạn) | Trần thô chặn trước **mọi** việc tốn kém (introspect, proxy). Đủ rộng cho dashboard nhiều tab |
| **L2 `introspect`** | IP | 20 lần **gọi Identity** / phút (chỉ đếm lần cache trượt) | Chống khuếch đại key rác (§8.5) |
| L3 `auth-strict` | IP | 10 / phút (register, login, đổi mật khẩu) | Bổ sung throttle theo email của Identity (Identity không thấy IP thật). Chống dò mật khẩu rải trên nhiều email và đăng ký hàng loạt |
| L3 `auth-token` | IP | 30 / phút (refresh, logout) | |
| L3 `data` | ẩn danh: IP · JWT: `sub` · API key: `keyId` | ẩn danh 120 / phút · user 300 / phút · developer 1200 / phút | Proposal: developer hạn mức cao hơn |
| L3 `account` | `sub` | 120 / phút | `/me/*`, `/admin/*` |

- Dùng `System.Threading.RateLimiting` / `Microsoft.AspNetCore.RateLimiting` (**có sẵn trong shared framework, không thêm package**). L3 gắn qua
  `RateLimiterPolicy` của từng route YARP; L1, L2 là middleware riêng dùng `PartitionedRateLimiter` (chạy **trước** xác thực, điều mà
  `UseRateLimiter` sau xác thực không làm được).
- **Bị chặn → 429** + `Retry-After` (giây, làm tròn lên, = độ dài CẢ cửa sổ `Gateway:RateLimiting:Window` cho mọi lớp — quyết định sau Bước 3b, vì một đoạn của cửa sổ trượt quá thấp khi burst dồn trong một đoạn) + ProblemDetails `too-many-requests`. Thân giống
  nhau ở mọi lớp (không nói lớp nào chặn, để kẻ tấn công khó dò ngưỡng); log ghi lớp.
- Cửa sổ trượt thay cửa sổ cố định: cửa sổ cố định cho phép gấp đôi hạn mức quanh mốc đổi cửa sổ.
- Dashboard ẩn danh 120 / phút / IP: một lần mở trang ≈ 6 request (regions, metrics, map, fires, current, history); nhiều người sau cùng NAT (ký túc
  xá, phòng lab) chia chung một IP. Câu hỏi 7.

### 4.2 Chống phình bộ nhớ

- **Phân vùng theo danh tính chỉ tạo SAU khi danh tính đã được kiểm:** `sub` sau khi chữ ký JWT đúng (kẻ tấn công không tự tạo được), `keyId` sau
  khi introspect trả hợp lệ. Key rác / token rác **không** tạo phân vùng mới; chúng rơi vào phân vùng IP.
- **IP thật không giả được qua TCP** (cần bắt tay 3 bước), nên số phân vùng IP ≈ số địa chỉ kẻ tấn công thật sự có. **IPv6 gộp theo /64** (một máy
  thường được cấp cả /64 và đổi địa chỉ trong đó tùy ý); IPv4 theo /32; IPv4-mapped-IPv6 chuẩn hóa về IPv4.
- Limiter của framework tự dọn phân vùng rảnh (`IdleDuration`) theo chu kỳ. Thêm trần cứng `Gateway:RateLimiting:MaxPartitions` (mặc định 100 000)
  cho L1 / L2: vượt trần → mọi IP mới dùng chung một phân vùng "tràn" có hạn mức nhỏ (thay vì cấp phát thêm). Ước lượng: ~200 byte / phân vùng →
  100 000 phân vùng ≈ 20 MB. **Chưa đo**; Bước 2 đo bằng test tạo 100 000 IP giả qua `HttpContext` (không qua mạng).
- Cache introspect có trần số mục (§8.3).

### 4.3 Lấy IP client

- **Mặc định: chỉ dùng `Connection.RemoteIpAddress`**, không đọc `X-Forwarded-For`, `X-Real-IP`, `Forwarded` của client.
- Chỉ khi `Gateway:ForwardedHeaders:KnownProxies` (danh sách IP) hoặc `KnownNetworks` (CIDR) **khác rỗng** mới bật `UseForwardedHeaders`, với
  `ForwardLimit = 1`, và **xóa danh sách mặc định** của framework (mặc định framework tin loopback `127.0.0.1` / `::1` — nếu không xóa, một tiến trình
  trên cùng máy giả được IP). Header chỉ được dùng khi kết nối **đến từ** proxy đã khai báo.
- Test: client gửi `X-Forwarded-For: 1.2.3.4` (và `Forwarded`, `X-Real-IP`, nhiều giá trị, giá trị rác) **không** né được hạn mức và **không** đổi
  IP trong log; với `KnownProxies` cấu hình thì kết nối từ proxy đó lấy đúng IP trong header, kết nối từ nơi khác vẫn bị bỏ qua header.
- Header `X-Forwarded-*` gửi **sang service**: YARP tự đặt từ IP mà Gateway đã xác định, ghi đè giá trị client (cần kiểm chế độ mặc định `Set` của
  YARP 2.3 — **chưa kiểm chứng**, Bước 2 có test trên request đi ra).
- **Giới hạn dev:** request từ host qua cổng publish của Docker Desktop đến Gateway với IP của bridge / vpnkit, nên **mọi** curl từ máy dev chung một
  phân vùng IP. Bước 3 sẽ ghi IP quan sát được.

## 5. CORS

- Origin cho phép từ `Gateway:Cors:AllowedOrigins` (mảng). Dev: `http://localhost:5173` (Vite). `appsettings.json` (Production) để **rỗng** = không
  cho origin nào; compose / `appsettings.Development.json` đặt giá trị dev. Kiểm lúc khởi động: từ chối `*`, origin không phải URL tuyệt đối
  `http(s)://host[:port]`, có đường dẫn / dấu `/` cuối.
- **Không** `AllowCredentials`: token đi trong `Authorization` và thân JSON (Identity §6.4), không có cookie, nên không cần. (Nếu sau này chuyển refresh
  token sang cookie thì bật credentials với danh sách origin tường minh, không bao giờ `*`.)
- Phương thức: `GET, POST, PUT, PATCH, DELETE`. Header cho phép: `Authorization`, `Content-Type`, `X-Request-Id`. **Không** cho `X-Api-Key` từ trình
  duyệt: API key là bí mật phía server của developer; cho phép CORS là khuyến khích nhúng key vào JavaScript công khai. Câu hỏi 9.
- `ExposedHeaders`: `Retry-After`, `X-Request-Id`. `PreflightMaxAge`: 10 phút. `Vary: Origin`: Gateway **tự thêm tường minh cho mọi phản hồi**
  (kể cả preflight, 401 / 404 / 429 do Gateway sinh, khi origin không khớp và khi không có Origin), giữ `Vary` sẵn có của service, không nhân
  đôi. Lý do: framework CORS **không** thêm `Vary: Origin` khi chỉ có một origin cho phép (đã kiểm ở Bước 2); thiếu nó, một cache dùng chung có
  thể trả phản hồi của origin này cho origin khác.
- CORS chạy **trước** rate limit / xác thực, để 401 / 429 vẫn mang `Access-Control-Allow-Origin` (Vue đọc được `Retry-After`). Preflight không bị
  xác thực, không chuyển tiếp, chỉ tính vào L1.
- Origin lạ: preflight trả 204 **không** có `Access-Control-Allow-*` (trình duyệt chặn); request thường vẫn được xử lý nhưng không có header CORS.
  Đây là hành vi chuẩn: CORS bảo vệ người dùng trình duyệt, không phải access control (curl không bị CORS).
- Thay thế ở dev: Vite proxy cùng origin (Identity §13) — không cần CORS lúc dev, nhưng vẫn cần khi deploy. Đề xuất làm CORS ngay vì Bước 3 kiểm
  được bằng curl.

## 6. Header và log

### 6.1 Request đi vào → đi sang service

| Header | Xử lý | Lý do |
|---|---|---|
| `X-User-*`, `X-Internal-*`, `X-Gateway-*`, `X-Auth-*` (tiền tố, không phân biệt hoa thường) | **Xóa** | Không service nào được phép tin danh tính từ header do client gửi; xóa ngay cả khi hôm nay chưa service nào đọc, để mai thêm không thành lỗ hổng |
| `X-Forwarded-*`, `Forwarded`, `X-Real-IP`, `X-Original-*`, `X-Client-IP` | **Xóa** (trừ khi đến từ `KnownProxies`, §4.3); YARP đặt lại `X-Forwarded-For/Proto/Host` | Chống giả IP / host xuôi dòng |
| `X-Api-Key` | **Xóa** sau khi xác thực | Service không cần; giảm chỗ bí mật có thể vào log |
| `Authorization` | Giữ sang **identity** và **notification** (`SelfAuthenticatingClusters`); **xóa** sang **environmental** | Hai service này tự kiểm token (bắt buộc, cổng 5001 / 5003 lộ ra host). Environmental công khai, không kiểm JWT (Environmental §7 đã chừa chỗ — khi bật thì xem lại). Câu hỏi 10 |
| `Cookie` | Xóa | Hệ thống không dùng cookie |
| `X-Request-Id` | Đặt (§6.2) | |

### 6.2 `X-Request-Id`

Nhận giá trị client nếu khớp `^[A-Za-z0-9._-]{1,64}$`, ngược lại sinh mới (Guid 32 hex). Chuyển sang service, trả trong phản hồi, đẩy vào
`LogContext` (`RequestId`). Ràng buộc ký tự chặn chèn log (CR/LF). W3C `traceparent` được `HttpClient` của YARP lan truyền tự động. **Thay thế:**
luôn sinh mới, giữ giá trị client ở `X-Client-Request-Id` (chống client làm nhiễu truy vết). Câu hỏi 11.

### 6.3 Phản hồi

- Xóa `Server` (Kestrel Gateway `AddServerHeader = false` + transform xóa `Server` của service), `X-Powered-By`, mọi `X-Internal-*` từ service.
- Thêm: `X-Content-Type-Options: nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY`,
  `Content-Security-Policy: default-src 'none'; frame-ancestors 'none'` (API chỉ trả JSON, không có trang nào cần chạy script). HSTS: **chỉ khi có
  TLS** (không ở dev HTTP).
- Giữ nguyên `Cache-Control: no-store` / `Pragma` mà Identity đặt cho phản hồi có token / API key. Lỗi do Gateway sinh (401/403/404/429/502–504) có
  `Cache-Control: no-store`.

### 6.4 Log

- **Không bao giờ log:** `Authorization`, `X-Api-Key`, `Cookie`, `Set-Cookie`, thân request / response, **query string**, URL đích đầy đủ.
- Một dòng truy cập mỗi request (middleware riêng, không dùng mẫu mặc định của Serilog request logging để chắc chắn về trường):
  `{Method} {RouteId} → {StatusCode} in {ElapsedMs} ms, {Principal}, client {ClientNet}, request {RequestId}`.
  - `RouteId` = tên route YARP (`env-history`, `id-login`...) hoặc `unmatched` — **không** ghi đường dẫn thô (đường lạ có thể chứa rác / bí mật dán
    nhầm).
  - `Principal` = `anonymous` | `user:<sub Guid>` | `apikey:ewk_<keyId>` (phần công khai, như Identity log) | `invalid-credential`.
  - `ClientNet` = IP đã che: IPv4 `/24` (`203.0.113.x`), IPv6 `/48`. Đủ để thấy nguồn tấn công, không lưu IP đầy đủ của người dùng (dữ liệu cá nhân).
  - Bị chặn thêm `{Reason}` nội bộ (`flood`, `introspect-limit`, `auth-strict`, `bad-signature`, `expired`, `api-key-invalid`...) — chỉ trong log.
- Thư viện: `Yarp.ReverseProxy` ≥ Warning (mức Information log URL đích **kèm query**), `Microsoft.AspNetCore.Hosting.Diagnostics` ≥ Warning (log
  đường dẫn + query), `System.Net.Http.HttpClient.*` ≥ Warning; `HttpClient` introspect dùng `RemoveAllLoggers()` (như `waqi` của Ingestion).
  `ExceptionMiddleware` (Common) chỉ log `Request.Path` — giữ.
- Test rò rỉ (như `LeakTests` của Identity): host thật, log mức **Trace** mọi category, chạy JWT hợp lệ / hết hạn / sai chữ ký, API key hợp lệ / sai /
  thu hồi, đăng nhập (mật khẩu trong thân), query có chuỗi đánh dấu, đích sập → **0** dòng chứa token, khóa ký, API key / secret, mật khẩu, chuỗi đánh
  dấu trong query, IP đầy đủ. **Có đối chứng:** cùng test với một logger cố ý log header `Authorization` phải bắt được (chứng minh phép đếm hoạt động).

## 7. Độ bền

| Hạng mục | Đề xuất | Lý do |
|---|---|---|
| Timeout cluster | `HttpRequest.ActivityTimeout` = **10 s** cho cả hai cluster (cấu hình, `Gateway`/YARP config) | Mặc định YARP 100 s. Identity tệ nhất ≈ 4 chạy + 16 chờ × ~250 ms ≈ 1,3 s; Environmental history < 0,1 s (EXPLAIN Environmental §13) |
| Retry | **Không** | Login / register / đổi mật khẩu không idempotent |
| Body | Kestrel `MaxRequestBodySize` = **32 KB** toàn Gateway (Identity tự giới hạn 16 KB; Environmental chỉ GET) | Mặc định 30 MB. Quá → 413 ProblemDetails `payload-too-large` |
| Header / dòng request | Giữ mặc định Kestrel (32 KB header, 8 KB dòng request, `RequestHeadersTimeout` 30 s, tốc độ tối thiểu 240 B/s) | Chống slowloris cơ bản; đủ cho Phase này |
| Đích từ chối kết nối / lỗi | **502** `upstream-unavailable` | |
| Đích chậm quá timeout | **504** `upstream-timeout` | |
| Không còn đích / Identity introspect lỗi | **503** `service-unavailable` + `Retry-After: 5` | |
| Thân lỗi | ProblemDetails `type/title/status/detail/traceId`, `detail` viết sẵn. **Không** stack trace, tên host (`identity-api`), cổng, địa chỉ IP nội bộ, tên exception | Đọc `IForwarderErrorFeature` sau YARP; chỉ viết khi phản hồi chưa bắt đầu |
| Lỗi 4xx/5xx **của service** | Chuyển nguyên (service đã viết ProblemDetails sạch, có test riêng) | Gateway không đoán nghĩa lỗi nghiệp vụ |
| Health check chủ động của YARP | Không | Một đích mỗi cluster; không có gì để chuyển đổi |

## 8. TẦNG 2 — API key

### 8.1 Hình dạng

Header `X-Api-Key: ewk_<keyId>_<secret>` (Identity `ApiKeyFormat`). **Kiểm định dạng ngay ở Gateway** (độ dài cố định 60, tiền tố `ewk_`, bảng chữ
base32 / base64url — sao chép `ApiKeyFormat.TryParse`, có ca trong test đối chiếu §2.3). Sai định dạng → 401 `invalid-api-key`, **không** gọi Identity.

### 8.2 Endpoint nội bộ ở Identity

- `POST /internal/api-keys/introspect` — đặt ở **gốc**, **ngoài** `/api/v1`. Lý do: kể cả khi ai đó vô tình thêm lại catch-all `/api/identity/{**}` →
  `/api/v1/{**}`, đường đó vẫn không tới được endpoint này (phòng thủ hai lớp cùng allowlist).
- Header `X-Internal-Key`: so với `Identity:Internal:ApiKey` (biến `INTERNAL_API_KEY` → `Identity__Internal__ApiKey`) bằng
  `CryptographicOperations.FixedTimeEquals` trên **SHA-256 của hai bên** (độ dài bằng nhau, không lộ độ dài). Thiếu / sai → **401**
  ProblemDetails; không đọc thân, không tra DB.
- Thân `{ "key": "ewk_..." }` (thân, không header, không query: không vào log truy cập). ≤ 1 KB.
- Phản hồi (theo tinh thần RFC 7662): hợp lệ → `200 { "active": true, "apiKeyId", "keyId", "userId", "scopes": ["read"] }`; không hợp lệ (mọi lý do:
  sai định dạng, không có, thu hồi, sai secret, chủ key bị vô hiệu hóa / hạ vai trò) → `200 { "active": false }`, **không** nói lý do. Gọi đúng
  `ApiKeyService.VerifyAsync` đã có test. `Cache-Control: no-store`.
- Log Identity: `Introspect {Result} for {KeyPrefix}` (phần công khai) — không key, không secret.
- `INTERNAL_API_KEY` **chưa đặt** → endpoint **không được map** (404), Identity vẫn khởi động (Tầng 1 không phụ thuộc). Đặt nhưng xấu (quy tắc như khóa
  JWT: rỗng-sau-trim / placeholder / không base64 / < 32 byte / ít giá trị byte) → Identity **từ chối khởi động** (nhất quán với khóa JWT). Câu hỏi 14.
- Gateway: cùng quy tắc với `Gateway:Introspection:InternalKey` (cùng biến `INTERNAL_API_KEY`); chưa đặt → mọi request có `X-Api-Key` → 503
  `service-unavailable` (fail-closed, §9) + một dòng Warning lúc khởi động; **trùng khóa JWT** → từ chối khởi động (một bí mật không được dùng cho hai
  việc).
- Test chứng minh không vào được từ ngoài: qua Gateway `/api/identity/internal/api-keys/introspect`, `/internal/api-keys/introspect`,
  `/api/identity/../internal/...` (và biến thể mã hóa) → **404** giống hệt đường lạ, đích giả **không nhận** request nào. Trên Identity: thiếu /
  sai / đúng-độ-dài-sai-giá-trị khóa → 401, store không bị gọi.

### 8.3 Cache ở Gateway

- Khóa cache = **SHA-256(key đầy đủ)** (hex). Key thô không nằm trong cache, không nằm trong log.
- Hợp lệ: **60 s**. Không hợp lệ: **10 s**. TTL tính từ lúc nhận phản hồi, **không** gia hạn khi được dùng (hết hạn tuyệt đối).
- **Độ trễ thu hồi = TTL cache dương = tối đa 60 s** (+ thời gian một lần introspect). Ghi rõ trong CLAUDE.md và tài liệu API cho developer.
- Cache tự viết nhỏ (`ConcurrentDictionary` + hạn theo **`TimeProvider`** + trần `Gateway:Introspection:CacheMaxEntries` = 10 000 + dọn định kỳ), thay
  vì `IMemoryCache` (đồng hồ của nó không thay được bằng `TimeProvider` gọn gàng) — để test TTL tất định. Đầy trần: mục âm bị loại trước, rồi mục cũ
  nhất; không bao giờ vượt trần.
- **Single-flight:** nhiều request cùng một key lúc cache trượt chỉ tạo **một** lần gọi Identity (lưu `Task` trong cache).

### 8.4 Hai loại credential cùng lúc

`Authorization: Bearer` **và** `X-Api-Key` trong cùng request → **400** `ambiguous-credentials`, không kiểm cái nào, không gọi Identity. Nhiều header
`X-Api-Key` → 400. Lý do: không có quy tắc ưu tiên nào an toàn hơn từ chối; client gửi cả hai là lỗi tích hợp.

### 8.5 Chống khuếch đại

Một luồng key **rác đúng định dạng, mỗi cái khác nhau** (không trúng cache) sẽ biến thành luồng gọi Identity. Các lớp chặn, theo thứ tự:
1. **L1 `flood`** theo IP (§4.1) — trước mọi thứ.
2. Route không nhận API key (Identity) → 401 không introspect (§1).
3. Sai định dạng → 401 không introspect (§8.1).
4. Cache (âm 10 s) — chặn lặp lại cùng một key.
5. **L2 `introspect`** theo IP: tối đa 20 lần **cache trượt** / phút / IP; quá → 429, không gọi Identity.
6. Giới hạn đồng thời toàn cục cho introspect: tối đa 8 lời gọi đang chạy, 32 chờ; quá → 503 (bảo vệ Identity khi nhiều IP cùng lúc).

Test: 1 000 key rác khác nhau từ một IP → Identity giả nhận **≤ 20**; 1 000 key rác sai định dạng → nhận **0**; 100 request song song cùng một key mới →
nhận **1**; key hợp lệ sau đó dùng phân vùng `keyId` (không tiêu hạn mức IP của L2).

## 9. Identity (introspect) không phản hồi

**Đề xuất fail-closed:** timeout introspect **2 s**; lỗi kết nối / timeout / 5xx / thân không đọc được → request bằng API key bị **503**
`service-unavailable` + `Retry-After: 5` (không phải 401: key có thể vẫn hợp lệ, client nên thử lại chứ không nên xóa key). Kết quả **đã cache** vẫn
dùng tới hết TTL, **không** kéo dài TTL khi Identity sập ("stale-if-error" bị loại: kéo dài cửa sổ dùng key đã thu hồi đúng lúc hệ thống đang có sự cố).
Lỗi **không** được cache (lần sau thử lại). JWT và request ẩn danh **không** bị ảnh hưởng.
**Lý do:** fail-open nghĩa là kẻ tấn công chỉ cần làm Identity chậm để mọi key rác thành hợp lệ. Cái giá của fail-closed thấp: dữ liệu vốn công khai,
nên trong lúc Identity sập developer vẫn gọi được ẩn danh (bỏ header `X-Api-Key`) với hạn mức thấp.
**Thay thế:** fail-open về **tầng ẩn danh** (bỏ qua key, coi như không có key) — không mở thêm dữ liệu vì dữ liệu công khai, nhưng mâu thuẫn §2.4
("credential gửi kèm phải hợp lệ") và che sự cố. Không đề xuất.

## 10. Health

- `GET /health` của Gateway: **liveness** (tiến trình sống), không kiểm service phía sau (để một service sập không làm orchestrator restart Gateway).
  Ẩn danh, chỉ qua L1.
- **Không** mở route health của service qua Gateway (`/api/identity/health`, `/api/environmental/health` → 404 như hiện tại). Lý do: health là thông tin
  vận hành nội bộ (tên entry, thời gian), người ngoài không cần; orchestrator gọi thẳng service trong mạng nội bộ. Giữ đúng TODO Phase 3 của Environmental
  (đã chấp nhận). Thay thế: route `GET /api/<svc>/health` → `/health` với thân rút gọn `{status}`. Câu hỏi 16.

## 11. Kế hoạch test, kiểm container, phạm vi tầng

### 11.1 Phạm vi

- **Tầng 1** = §1–§7, §10: allowlist, JWT, kiểm khóa, rate limit L1 + L3, IP, CORS, header, log, độ bền, health. Commit riêng.
- **Tầng 2** = §8–§9 + endpoint `/internal/api-keys/introspect` ở Identity: commit riêng **sau** khi Tầng 1 xanh + đột biến. **Trước khi bắt đầu Tầng 2:**
  kiểm `INTERNAL_API_KEY` trong `.env` là set / not-set (chỉ in kết quả); not-set → DỪNG, nhắc chủ dự án tự tạo (32 byte ngẫu nhiên, base64).

### 11.2 Cấu trúc code dự kiến

```
src/Gateway/EnviroWatch.Gateway/
  Program.cs                    # kiểm cấu hình trước Run (FTL + mã 1); thứ tự middleware §4.1
  GatewayOptions.cs JwtOptions.cs (+ validator)   # Jwt:*, Gateway:Cors/RateLimiting/ForwardedHeaders/Introspection
  Security/   JwtSigningKeyRules.cs (bản sao)  JwtSetup.cs  GatewayPolicies.cs  CredentialGuard.cs (§2.4, §8.4)
              ApiKeyFormat.cs (bản sao TryParse)  ApiKeyAuthenticationHandler.cs  IntrospectionClient.cs  IntrospectionCache.cs   (Tầng 2)
  RateLimiting/ ClientNetwork.cs (IP → phân vùng, /64)  FloodGuardMiddleware.cs  RateLimitSetup.cs
  Hosting/    RequestIdMiddleware.cs  HeaderSanitizer (transform YARP)  SecurityHeaders.cs  AccessLogMiddleware.cs
              ProxyErrorWriter.cs  GatewayProblems.cs  RouteTableValidator.cs (§1: mọi route có policy + methods)
src/Gateway/EnviroWatch.Gateway.Tests/   # PROJECT MỚI (thêm vào sln)
src/Services/Identity/.../Hosting/InternalEndpoints.cs  (+ options + validator)   # Tầng 2, chỉ phần này ở Identity
tests/EnviroWatch.IntegrationTests/GatewayIdentityCrossCheckTests.cs (+ ProjectReference Gateway)
```

**Package cần hỏi (quy tắc 2):** project test mới cần `xunit` 2.9.3, `xunit.runner.visualstudio` 3.1.4, `Microsoft.NET.Test.Sdk` 17.14.1,
`coverlet.collector` 6.0.4, `Microsoft.AspNetCore.Mvc.Testing` 10.0.0 — **cùng phiên bản đã có** trong các project test khác, nên dự kiến **không tải
mới** (đã có trong cache NuGet); vẫn báo dung lượng và chờ đồng ý trước khi thêm. Code chính: **không thêm package** (YARP, JwtBearer có sẵn;
RateLimiting, CORS, ForwardedHeaders trong shared framework).

### 11.3 Test Bước 2 (không mạng thật, không RabbitMQ, không Postgres cho Gateway)

- Host: `WebApplicationFactory<Program>` môi trường `Production`, khóa ký **sinh lúc chạy**; **đích giả** bằng `IForwarderHttpClientFactory` thay thế,
  trả `HttpMessageInvoker` ghi lại request đi ra (method, đường, query, header) và trả phản hồi / ném lỗi / chậm theo kịch bản — không mở cổng nào.
  Introspect giả: `HttpMessageHandler` đếm số lần gọi. `TimeProvider` điều khiển được cho JWT và cache.
- **Hạn chế đã biết:** limiter của `System.Threading.RateLimiting` **không** nhận `TimeProvider` → test "đặt lại sau cửa sổ" dùng cửa sổ thật rất ngắn
  (1 s) và chờ thật; có thể chậm vài giây. Không viết limiter riêng (thêm mã bảo mật tự viết để test dễ hơn là đánh đổi tệ).

| # | Nhóm | Ca |
|---|---|---|
| 1 | Allowlist | Mỗi dòng §1 tới đúng đích, đúng đường nội bộ, đúng method; method khác → 404; đường lạ, `/internal/**`, health service, biến thể `..` / `%2e` / `%2F` / `//` / chữ hoa / dấu `/` cuối → 404 thân giống hệt nhau, đích giả không nhận gì; route thiếu policy / rate policy / methods → không khởi động |
| 2 | JWT | Hợp lệ; hết hạn (đồng hồ điều khiển: `exp+29 s` qua, `exp+30 s` 401); `nbf` tương lai; sai chữ ký (khóa ngẫu nhiên khác, khóa khác độ dài); sai `iss` / `aud`; `alg=none`; `HS384` / `HS512` cùng khóa; `RS256` header; thiếu `exp` / `sub` / `role`; `role` lạ; `sub` không phải Guid; `typ` khác; sửa `role` giữ chữ ký cũ; hai header `Authorization`; `Basic`; token rỗng |
| 3 | Khóa khởi động | Mọi ca của bộ đối chiếu §2.3 → không khởi động, log nêu tên + lý do, **không** chứa giá trị (tiến trình thật `EnviroWatch.Gateway.dll`, mã thoát 1, như Identity); khóa tốt → khởi động; `appsettings*.json` không có `SigningKey` |
| 4 | Vai trò | Ẩn danh / user / developer / admin × từng nhóm route (ma trận đầy đủ); 401 khi thiếu, 403 khi vai trò không đủ, ProblemDetails; credential sai trên route ẩn danh → 401; refresh với token hết hạn trong `Authorization` → vẫn chuyển tiếp; bất biến §3 (route cần đăng nhập ⇒ `identity-cluster`) |
| 5 | Rate limit | Từng lớp L1 / L3 đúng ngưỡng; 429 + `Retry-After` số nguyên dương + ProblemDetails; đặt lại sau cửa sổ; hai IP / hai user / hai key không lẫn nhau; user có token không tiêu hạn mức IP ẩn danh; `X-Forwarded-For` / `Forwarded` / `X-Real-IP` giả không né được; với `KnownProxies` thì đúng IP, kết nối ngoài proxy vẫn bỏ header; IPv6 cùng /64 chung phân vùng; 100 000 IP → không vượt trần phân vùng |
| 6 | CORS | Preflight origin dev → đủ header, không `*`, không `Allow-Credentials`; origin lạ → không header CORS; 429 / 401 mang ACAO; `Retry-After`, `X-Request-Id` trong `Expose-Headers`; `X-Api-Key` không nằm trong `Allow-Headers`; cấu hình `*` → không khởi động |
| 7 | Header | Request ra không còn `X-User-*` / `X-Internal-*` / `X-Forwarded-*` client / `Cookie` / `X-Api-Key`; `Authorization` tới identity còn, tới environmental mất; `X-Request-Id` hợp lệ giữ, rác / CRLF / 65 ký tự → sinh mới; phản hồi không có `Server`, có `nosniff` ... |
| 8 | Độ bền | Đích ném `HttpRequestException("...identity-api:8080...")` → 502 thân không chứa host / cổng / exception; đích chậm > timeout → 504; body 33 KB → 413; lỗi 500 của service chuyển nguyên |
| 9 | Rò rỉ log | §6.4, có đối chứng |
| 10 | Health | `/health` 200 khi cả hai đích sập |
| 11 (Tầng 2) | API key | Hợp lệ → qua, phân vùng `keyId`; thu hồi (introspect giả đổi kết quả) → còn qua tới hết 60 s, giây 61 bị 401; âm 10 s; sai định dạng → 0 lời gọi; flood 1 000 key → ≤ 20 lời gọi; single-flight; cả hai credential → 400; key trên route Identity → 401 không introspect; Identity giả sập / chậm / 500 / thân rác → 503 fail-closed, lỗi không cache; khóa nội bộ trong request đi ra đúng, không vào log; trần cache |
| 12 (Tầng 2, Identity) | Endpoint nội bộ | Thiếu / sai / sai-độ-dài khóa → 401 và store không bị gọi; key hợp lệ / thu hồi / chủ bị vô hiệu hóa / hạ vai trò → `active` đúng, không lý do; `INTERNAL_API_KEY` chưa đặt → 404, Identity vẫn chạy; đặt xấu → không khởi động; endpoint không nằm dưới `/api/v1`; **toàn bộ 294 test Identity cũ vẫn xanh** |
| 13 | Đối chiếu (`IntegrationTests`) | §2.3 + `ApiKeyFormat.TryParse` Gateway ↔ Identity trên cùng bộ ca |

### 11.4 Thử đột biến (sửa tạm → test phải ĐỎ → khôi phục → kiểm SHA-256 mọi file nguồn)

Tầng 1 (dự kiến ≥ 20): bỏ `ValidateAudience`; bỏ `ValidateIssuer`; bỏ kiểm hạn (`LifetimeValidator` luôn `true`); skew 5 phút; mở `ValidAlgorithms`;
`RequireSignedTokens=false`; bỏ đòi claim `role`; bỏ kiểm độ dài khóa; bỏ kiểm placeholder; bỏ kiểm số giá trị byte; đổi một route thành catch-all;
bỏ `Methods` của một route; policy admin → authenticated; bỏ phân vùng (mọi IP chung một khóa → test "không lẫn" đỏ); phân vùng theo `X-Forwarded-For`;
không xóa danh sách proxy mặc định; bỏ xóa `X-User-*` / `X-Internal-*`; không xóa `Authorization` sang environmental; CORS `AllowAnyOrigin`; bỏ
`Retry-After`; log có query string; bỏ kiểm route-thiếu-policy lúc khởi động; ProxyErrorWriter ghi `exception.Message`.
Tầng 2 (dự kiến ≥ 10): bỏ L2 trước introspect; bỏ kiểm định dạng trước introspect; khóa cache = key thô; TTL âm = TTL dương; không có trần cache; bỏ
single-flight; fail-open khi Identity lỗi; cache cả lỗi; bỏ 400 khi có hai credential; endpoint nội bộ so sánh bằng `==`; endpoint nội bộ bỏ kiểm
khóa; map endpoint dưới `/api/v1`.
Báo từng đột biến: test nào đỏ; đột biến sống phải giải thích (tương đương hay thiếu test).

### 11.5 Kiểm container (Bước 3a / 3b, sau khi duyệt Bước 2)

Không đọc `.env`, không `docker compose config`, không `down -v` / prune / xóa image. **Đo ổ C: trước và sau mỗi lần build; < 5 GB thì dừng**
(hiện **7,4 GB** lúc Bước 0, sát ngưỡng: build hai image Gateway + Identity có thể tốn ~1 GB, **chưa đo**). File tạm chỉ ở `.tmp/`.
Compose cần thêm vào service `gateway` các biến `Jwt__SigningKey: ${JWT_SIGNING_KEY:-}`, `Jwt__Issuer`, `Jwt__Audience`, `Gateway__Cors__AllowedOrigins__0`,
(Tầng 2) `Gateway__Introspection__InternalKey: ${INTERNAL_API_KEY:-}` và vào `identity-api` `Identity__Internal__ApiKey: ${INTERNAL_API_KEY:-}`;
`.env.example` thêm **tên** `INTERNAL_API_KEY` với placeholder rõ ràng + lệnh sinh khóa. **Không** đổi cổng (câu hỏi 18).

- **3a — khởi động:** khóa rỗng / placeholder / 16 byte (qua `docker compose run --rm -e Jwt__SigningKey=... gateway` với giá trị **sinh tạm trong
  `.tmp/`**, không phải khóa thật) → mã thoát 1, đúng một dòng `FTL`, giá trị khóa xuất hiện **0** lần trong log; khóa thật (set / not-set) → chạy;
  route identity + environmental + 404 allowlist; restart 2 lần.
- **3b — luồng đầy đủ qua 5000:** đăng ký → đăng nhập → `me` → subscription → (admin cấp developer bằng `--grant-admin` / API) → tạo API key → gọi E1–E6
  bằng key → thu hồi → ≤ 60 s sau bị 401; token hết hạn (`-e Jwt__AccessTokenLifetime=00:01:00` cho identity) bị Gateway chặn ở +90 s; 429 thật cho
  `auth-strict` (11 lần login / phút) và `data`; CORS bằng `curl -H "Origin: http://localhost:5173"` (preflight + thường) và origin lạ; header giả mạo
  (`X-User-Id`, `X-Internal-Key`, `X-Forwarded-For`) không tới service (đọc log service / echo qua chính header phản hồi không có) và không né hạn mức;
  `/api/identity/internal/...`, `/internal/...` → 404 từ ngoài; introspect gọi thẳng 5001 không có khóa → 401; dừng `identity-api` → request bằng key mới
  → 503, key đã nằm trong cache vẫn 200 tới hết TTL, request JWT tới route environmental vẫn 200 (Gateway kiểm JWT offline); **đếm rò rỉ** trong log Gateway + Identity (token, API key,
  mật khẩu thử, khóa nội bộ, query đánh dấu) — chỉ in **số đếm**, **có đối chứng** (chuỗi đánh dấu cố ý đưa vào một trường được log phải đếm ra ≥ 1).
- **Dọn:** dữ liệu thử chỉ `@test.invalid`; in số dòng trước khi `DELETE` có điều kiện (users, subscriptions, refresh_tokens, login_throttle, api_keys);
  không `TRUNCATE`; `alert_db` / `environmental_db` / `notification_db` không đổi.
- Cuối cùng: CLAUDE.md trong commit riêng.

## 12. Câu hỏi mở (đánh số, mỗi câu có đề xuất mặc định)

1. **Allowlist từng endpoint thay hai catch-all** (§1), đường lạ / method sai → 404 thân giống nhau, route thiếu policy → không khởi động? **Mặc định: có.**
2. **Environmental (E1–E6, kể cả history) công khai ẩn danh**, đăng nhập / API key chỉ nâng hạn mức? **Mặc định: có** (đúng proposal).
3. **Đồng bộ quy tắc khóa JWT:** sao chép sang Gateway + `GatewayIdentityCrossCheckTests` (§2.3 A)? **Mặc định: có.** Thay thế: lên Common (B).
4. **Credential sai trên route ẩn danh → 401** (trừ `/auth/*` bỏ qua `Authorization`)? **Mặc định: có** (§2.4).
5. **`token_version`:** chấp nhận + ghi tài liệu + bất biến "route cần đăng nhập ⇒ identity-cluster" có test (§3 A)? **Mặc định: có.**
6. **Thứ tự và lớp rate limit** L1 flood (IP, trước mọi thứ) / L2 introspect (IP) / L3 theo route (§4.1)? **Mặc định: có.**
7. **Con số mặc định:** flood 600/phút/IP; auth-strict 10/phút/IP; auth-token 30/phút/IP; data ẩn danh 120 · user 300 · developer 1200 /phút; account
   120/phút/user; introspect 20 lần trượt/phút/IP. **Mặc định: như trên**, tất cả trong cấu hình.
8. **IP:** chỉ `RemoteIpAddress`; `X-Forwarded-For` chỉ khi có `KnownProxies` (xóa danh sách loopback mặc định), IPv6 gộp /64, trần 100 000 phân vùng?
   **Mặc định: có.**
9. **CORS:** origin từ cấu hình (dev `http://localhost:5173`, Production rỗng), không credentials, **không** cho `X-Api-Key` từ trình duyệt? **Mặc định: có.**
10. **`Authorization` sang Environmental:** xóa (Environmental công khai, không kiểm JWT)? **Mặc định: xóa.** Thay thế: giữ để chuẩn bị Environmental §7.
11. **`X-Request-Id`:** nhận giá trị client nếu hợp lệ (`[A-Za-z0-9._-]{1,64}`), ngược lại sinh mới? **Mặc định: có.** Thay thế: luôn sinh mới.
12. **Log IP đã che** (/24, /48) thay vì IP đầy đủ? **Mặc định: che.** Thay thế: IP đầy đủ (dễ chặn hơn, nhưng là dữ liệu cá nhân).
13. **Timeout 10 s, body 32 KB, không retry, 502 / 503 / 504 ProblemDetails, lỗi của service chuyển nguyên?** **Mặc định: có.**
14. **Endpoint introspect** `POST /internal/api-keys/introspect` ở gốc Identity (ngoài `/api/v1`), header `X-Internal-Key`, thân `{key}`, trả `{active,...}`
    không lý do; `INTERNAL_API_KEY` chưa đặt → không map, Identity vẫn chạy; đặt xấu → không khởi động? **Mặc định: có.**
15. **Cache introspect** 60 s dương / 10 s âm, khóa SHA-256, trần 10 000 mục, single-flight, tự viết với `TimeProvider`; độ trễ thu hồi ≤ 60 s;
    fail-closed 503 khi Identity lỗi, timeout introspect 2 s, không stale-if-error? **Mặc định: có.**
16. **Không mở route health của service qua Gateway**; `/health` Gateway chỉ liveness? **Mặc định: có.**
17. **Project test mới `src/Gateway/EnviroWatch.Gateway.Tests`** với 5 package cùng phiên bản đã dùng (§11.2), dự kiến không tải mới — cho phép thêm (sẽ
    báo dung lượng trước)? **Mặc định: xin thêm.** Thay thế: đặt test Gateway trong `IntegrationTests` (không cần project mới nhưng trộn hai loại test).
18. **Compose:** thêm biến `Jwt__*`, CORS, `INTERNAL_API_KEY` cho `gateway` và `Identity__Internal__ApiKey` cho `identity-api`; **không** đổi cổng
    5001/5002 (giới hạn dev); `.env.example` thêm tên `INTERNAL_API_KEY` + placeholder? **Mặc định: có** (cần để Gateway kiểm được JWT).
19. **Gateway kiểm cả khóa nội bộ khác khóa JWT** (trùng → từ chối khởi động)? **Mặc định: có.**
20. **Xóa `EnviroWatch.Gateway.http` mẫu `weatherforecast`**, thay bằng các request mẫu không chứa bí mật? **Mặc định: có.**

## 13. Giới hạn đã biết và điều chưa kiểm chứng

**Giới hạn (sẽ còn sau khi làm xong):**
- **Đi vòng Gateway ở dev:** cổng 5001 / 5002 publish ra host → bỏ qua được allowlist, rate limit, CORS, kiểm API key. Identity vẫn tự kiểm JWT; endpoint
  introspect vẫn cần khóa nội bộ; Environmental vốn công khai. Production phải bỏ publish cổng service (chỉ Gateway ra ngoài).
- **`token_version`:** token đã thu hồi qua Gateway tới ≤ 15 phút 30 giây; hiện chỉ đổi được hạn mức tầng user ở route Environmental (§3).
- **API key thu hồi còn dùng được ≤ 60 s** (TTL cache) ở Gateway; chủ key bị vô hiệu hóa / hạ vai trò cũng vậy.
- **HS256 khóa chung:** Gateway giữ khóa **phát hành** được token (như Identity §16). Lộ Gateway = lộ quyền ký. Hướng nâng cấp RS256.
- **Rate limit trong bộ nhớ, một instance:** restart Gateway xóa bộ đếm; nhiều instance Gateway thì mỗi cái đếm riêng (cần Redis — ngoài phạm vi).
- **Mọi request từ host ở dev chung một IP** (bridge Docker) → hạn mức IP ở dev là hạn mức chung của máy dev; NAT thật (ký túc xá) cũng chia chung.
- **HTTP thuần ở dev:** token / API key đi không mã hóa giữa client và Gateway. Production cần TLS ở Gateway (+ HSTS).
- Gateway → Identity (introspect) là **ngoại lệ có chủ đích** cho nguyên tắc "service không gọi HTTP lẫn nhau" (Identity §2.2 (i), đã duyệt).
- Kẻ tấn công nhiều IP thật (botnet) vẫn vượt được L1 / L3 theo IP; L2 + giới hạn đồng thời introspect chỉ bảo vệ Identity, không bảo vệ băng thông.
- Thống kê sử dụng API key (`last_used_at`) **không** cập nhật (Identity §2.3 Tầng 3).
- **Thân chunked quá lớn** (không Content-Length) có thể để lại MỘT dòng `ERR ... Unexpected end of request content` vô hại ở service đích: YARP đã bắt đầu
  chuyển tiếp khi Kestrel cắt ở giới hạn; client vẫn nhận 413 của Gateway (Bước 3a §18 (e)). L1 (flood theo IP) giới hạn mức ồn. **Quyết định sau 3a:**
  KHÔNG đệm trước thân request — không thêm đường code mới cho lợi ích chỉ là bớt một dòng log.

**Chưa kiểm chứng (sẽ kiểm ở Bước 2 / 3, báo lại):**
- Chế độ mặc định `X-Forwarded-*` của YARP 2.3 có ghi đè (`Set`) giá trị client hay nối thêm.
- Tên / hành vi API `ForwardedHeadersOptions` trên .NET 10 (`KnownNetworks` có bị thay bằng `KnownIPNetworks` không) và danh sách proxy mặc định.
- YARP `ActivityTimeout` có tác dụng với `IForwarderHttpClientFactory` giả trong test (nếu không, test 504 phải dùng Kestrel cổng ngẫu nhiên).
- Kestrel chuẩn hóa `..` / `%2e%2e` trong đường dẫn trước routing đúng như kỳ vọng (§1).
- Bộ nhớ thật mỗi phân vùng rate limit (ước 200 byte) và chu kỳ dọn phân vùng rảnh của framework.
- Yêu cầu `ExposedHeaders` / 429 có ACAO khi limiter trả lỗi trước endpoint (thứ tự middleware).
- IP mà Gateway thấy cho request từ host trên Docker Desktop Windows.
- Dung lượng ổ C: tiêu tốn khi build image Gateway + Identity.

## 14. Quyết định đã chốt (chủ dự án duyệt 2026-11-08, sau commit 2c054b0)

Chỗ nào mục này khác thân tài liệu thì mục này thắng.

| Câu | Quyết định |
|---|---|
| 1, 2, 3, 4, 5, 6, 8, 9, 10, 11, 12, 13, 15, 16, 17, 19, 20 | Theo mặc định §12. |
| 7 | **Đổi con số** (vẫn trong cấu hình `Gateway:RateLimiting:*`): flood **1500**/phút/IP; auth-strict **20**/phút/IP; auth-token 30/phút/IP; data: ẩn danh **240**, user **600**, developer 1200 /phút; account 120/phút/user; introspect 20 lần trượt/phút/IP. Lý do: demo ở phòng lab chung một IP, và flood phải **cao hơn** hạn mức data cao nhất (có kiểm lúc khởi động). |
| 14, 18 | **Đổi:** `.env.example` đặt `INTERNAL_API_KEY=` **rỗng** kèm lệnh sinh khóa trong chú thích, **không** placeholder (placeholder làm Identity không khởi động với người chưa sinh khóa). Rỗng = Tầng 2 tắt: endpoint introspect **không được map**, Gateway trả **503** cho request có `X-Api-Key`. Đặt nhưng yếu / trùng khóa JWT → vẫn **từ chối khởi động**. Compose thêm biến, **không** đổi cổng. |

Bổ sung:

- Khi số phân vùng rate limit chạm trần và chế độ "tràn" bật: ghi **đúng một** dòng Warning, tối đa **một lần / phút**. Có test.
- CSP `default-src 'none'; frame-ancestors 'none'` **chỉ** áp cho route proxy API (không cho `/health`, `/`). Trang Swagger ở Phase 3 sẽ cần ngoại lệ (§13).
- `AllowedHosts` cấu hình được: dev giữ `"*"`, production liệt kê host (§13 nếu chưa làm).
- Bước 3 (sau này): kiểm luồng chức năng với hạn mức **nâng cao** qua biến môi trường của shell (không sửa `.env`), rồi kiểm 429 với giá trị
  **mặc định**; báo rõ hai chế độ. Ghi IP quan sát được từ host.

## 15. Kết quả Bước 2 — Tầng 1 (2026-11-08)

**Test:** `EnviroWatch.Gateway.Tests` (project mới) **210/210**; `EnviroWatch.IntegrationTests` **95/95** (29 ca mới trong
`GatewayIdentityCrossCheckTests`). Không mạng thật, không RabbitMQ, không Postgres, không Docker: đích giả qua `IForwarderHttpClientFactory`
thay thế, IP client đặt bằng `IStartupFilter` chỉ có trong test, đồng hồ điều khiển cho JWT và bảng phân vùng.

| File test | Nội dung chính |
|---|---|
| `RouteTableTests` | 24 cặp method + đường công khai → đúng đường nội bộ / query / cluster; 29 ca bị từ chối (đường lạ, `internal`, health service, method sai, `..` / `%2e%2e` / `%2F`, `TRACE`, `OPTIONS` không phải preflight) → 404 thân giống hệt, đích nhận 0; bảng route THẬT qua validator; 12 cách phá allowlist → từ chối khởi động; bất biến §3 |
| `JwtValidationTests` | hợp lệ; hết hạn đúng biên skew (+15:29 qua, +15:30 401); `nbf`; thiếu `exp`; khóa khác (32/48/64 byte); iss/aud sai; `alg=none`; HS384; HS512 (khóa 64 byte riêng); header RS256; `typ` khác; thiếu `sub`/`role`; vai trò lạ / sai hoa thường; `sub` không phải Guid; sửa `role` giữ chữ ký; `Basic` / rỗng / hai header; thân 401 giống nhau mọi lý do |
| `ConfigurationTests` | 9 khóa xấu (DI `IStartupValidator`, giá trị không có trong message); 17 cấu hình sai (origin `*` / có `/` / có đường dẫn, flood ≤ hạn mức khác, CIDR sai...); `appsettings*.json` không có khóa; Production không có origin; con số mặc định câu 7; **tiến trình thật** khóa xấu → mã 1, đúng một dòng, không stack trace |
| `AuthorizationMatrixTests` | 12 route × 4 vai trò (401 / 403 / 200, đích nhận đúng số request); token sai trên route ẩn danh → 401; `/auth/*` bỏ qua token hết hạn |
| `RateLimitTests` | 429 + `Retry-After` 1..60 + ProblemDetails, không chuyển tiếp; flood cho cả health / đường lạ; auth-strict / auth-token theo IP; data ẩn danh theo IP, user theo `sub` (không lẫn); account theo user; `X-Forwarded-For` / `Forwarded` / `X-Real-IP` / `X-Client-IP` giả không né được; IPv6 /64; IPv4-mapped; đặt lại sau cửa sổ (chờ thật 1,6 s); `KnownProxies`; loopback không được tin; phân vùng tràn; **một Warning / phút** khi đầy; dọn phân vùng rảnh; 150 000 mạng → đúng 100 000 phân vùng |
| `CorsTests` | preflight origin dev (không credentials, Max-Age 600, đích nhận 0); 4 origin lạ không có header; `X-Api-Key` không được phép; `Expose-Headers`; 401 / 429 mang ACAO; preflight bị đếm vào flood và 429 của flood có ACAO; Production không origin nào |
| `HeaderTests` | 15 header giả mạo không tới service (cả identity lẫn environmental); `X-Forwarded-For` ra = IP thật; `Authorization` tới identity, không tới environmental; `X-Request-Id` (7 ca); request id = `traceId`; phản hồi mất `Server` / `X-Powered-By` / `X-Internal-*`, có `nosniff` / `Referrer-Policy` / `X-Frame-Options`; CSP chỉ ở route proxy; lỗi Gateway `no-store`; hình dạng credential (cả hai → 400, hai `X-Api-Key` → 400, key trên route Identity → 401, Tầng 2 tắt → 503) |
| `ResilienceTests` | đích từ chối kết nối → 502 sạch; đích chậm → 504 sau `ActivityTimeout`; body 32 KB qua / 32 KB + 1 → 413 không chuyển tiếp; lỗi của service chuyển nguyên; health sống khi đích sập |
| `LeakTests` | pipeline Serilog THẬT: 0 lần khóa ký / JWT (`eyJ`, `Bearer `) / API key / mật khẩu / cookie / query / IP đầy đủ; đối chứng dương (log truy cập có mặt) và **đối chứng âm**: bật lại log Information của YARP + Microsoft thì query string LỌT (phép đếm bắt được) |

**Đã kiểm được trong số "chưa kiểm chứng" ở §13:**
- `X-Forwarded-*` của client: Gateway **xóa ngay ở cửa** (sau ForwardedHeaders nếu bật), nên chế độ mặc định Set / Append của YARP không còn quan trọng;
  test khẳng định service nhận đúng IP thật. YARP **có** thêm `X-Forwarded-Host` = Host gốc (giá trị giả của client không tới service).
- .NET 10: `ForwardedHeadersOptions.KnownIPNetworks` (kiểu `System.Net.IPNetwork`) là API dùng được; loopback mặc định bị xóa — có test.
- `ActivityTimeout` của YARP **có** tác dụng với đích giả (504 sau ~1 s).
- Thứ tự middleware: 401 và 429 (cả L1 lẫn L3) đều mang `Access-Control-Allow-Origin`.
- Bộ nhớ bảng phân vùng: 100 000 mục < 50 MB (đo thô bằng `GC.GetTotalMemory`, không phải bảo đảm). Chưa đo bộ nhớ của limiter framework.
- **Chưa kiểm được trong test (để Bước 3):** Kestrel chuẩn hóa `..` / `%2e` (TestServer và `HttpClient` tự chuẩn hóa trước khi gửi; allowlist không
  phụ thuộc vào điều này — biến route `.` / `..` còn bị chặn riêng); giới hạn body **chunked** (TestServer không áp `MaxRequestBodySize` của Kestrel);
  IP quan sát được từ host trên Docker Desktop.

**Phát hiện / khác thiết kế:**
- `Vary: Origin`: framework CORS **không** tự thêm khi chỉ có một origin (bản đầu của §5 viết sai). **Đã sửa sau khi duyệt Bước 2:** Gateway thêm
  tường minh cho mọi phản hồi (§5); 11 ca test, đột biến bỏ header → 11/11 đỏ.
- `UseSerilog` (Common) mặc định gán logger tĩnh `Log.Logger`: nhiều host test chạy song song làm log của host này chảy vào sink của host khác (đã
  thấy thật). Production một host / tiến trình nên không bị. `LeakTests` chạy trong collection không song song. Không sửa Common.
- Lỗi do Gateway sinh có mã `invalid-credential-headers` (400, hai `X-Api-Key`) — thêm so với danh sách §7.
- `AllowedHosts`: cấu hình được qua `GATEWAY_ALLOWED_HOSTS` → `AllowedHosts` (compose), mặc định `*`.
- CSP chỉ áp cho route proxy API; **trang Swagger (Phase 3) sẽ cần ngoại lệ** (CSP `default-src 'none'` chặn script / style).

**Thử đột biến Tầng 1** (script tạm `.tmp/mutate_tier1.py`: sửa → chạy toàn bộ `EnviroWatch.Gateway.Tests` → khôi phục → kiểm SHA-256 mọi file
nguồn Gateway / test / IntegrationTests sau MỖI đột biến): **46/48 đỏ**.

| # | Đột biến | Kết quả |
|---|---|---|
| M1–M8 | bỏ `ValidateAudience` / `ValidateIssuer`; hạn luôn đúng; cho thiếu `exp`; skew 5 phút; mở HS384/HS512; `RequireSignedTokens=false`; bỏ đòi `role` | đỏ (M7 ban đầu SỐNG → thêm `Token_with_its_signature_stripped_is_rejected`: header HS256 + chữ ký bị cắt, chỉ `RequireSignedTokens` chặn → đỏ) |
| M9–M11 | bỏ kiểm độ dài khóa / từ khóa placeholder / số giá trị byte | đỏ |
| M12–M17 | validator cho catch-all / bỏ `Methods` / bỏ bất biến §3; route thật thành catch-all; route admin → `gateway-user`; policy developer bỏ role | đỏ |
| M18–M24 | bỏ phân vùng IP (L3, L1) / user; tin `X-Forwarded-For` mọi nguồn; giữ proxy loopback mặc định; không xóa `X-User-`/`X-Internal-`; không xóa `X-Forwarded-*` client | đỏ |
| M25–M31 | `Authorization` sang environmental; CORS `AllowAnyOrigin`; CORS cho `X-Api-Key`; bỏ `Retry-After`; log đường + query; log IP đầy đủ; YARP log Information | đỏ |
| M32–M42, M44, M46–M48 | lỗi upstream trả exception; bỏ 400 hai credential; token sai trên route ẩn danh → ẩn danh; Tầng 2 tắt → cho qua; bỏ chặn biến route `.`/`..`; bỏ giới hạn body; CSP mọi phản hồi; bỏ trần phân vùng; IPv6 /128; nhận mọi `X-Request-Id`; bỏ kiểm flood > hạn mức khác; cảnh báo tràn mỗi lần; không xóa `Server` ở cả hai lớp; flood guard sau CORS; catch-all chuyển tiếp thay 404 | đỏ (M36 ban đầu SỐNG: `HttpClient` tự rút gọn `..` nên chưa ca nào đưa được biến route `..` tới Gateway → thêm `Raw_dot_segment_route_values_are_404_and_never_forwarded` gửi đường thô qua `TestServer.SendAsync` → đỏ) |
| **M43** | bỏ `origin.Contains('*')` | **sống — tương đương:** `"*"` và `http://*.example.org` vẫn bị `Uri.TryCreate` (host không hợp lệ) loại. Giữ như lớp phòng thủ dư |
| **M45** | chỉ bỏ xóa `Server` ở `SecurityHeadersMiddleware` | **sống — lớp dư có chủ đích:** transform YARP vẫn xóa; M46 (bỏ cả hai lớp) đỏ |

Ổ C: 7,4 GB trước khi thêm project test → 7,8 GB sau Tầng 1 (dao động do hệ thống; bin/obj của Gateway.Tests không đáng kể). Chưa build Docker.

## 16. Kết quả Bước 2 — Tầng 2 (2026-11-08)

Trước khi làm: `INTERNAL_API_KEY` trong `.env` là **set** (chỉ kiểm có / không, không đọc giá trị). Không test nào dùng giá trị đó: mọi khóa
nội bộ trong test sinh ngẫu nhiên lúc chạy.

**Identity (chỉ phần được phép):** `InternalApiOptions.cs` (options + validator), `Hosting/InternalEndpoints.cs` (endpoint), `Program.cs` (đăng ký
options và map endpoint khi khóa được đặt), test `InternalIntrospectionTests.cs`. Không đổi gì khác.
- `POST /internal/api-keys/introspect` ở **gốc** (ngoài `/api/v1`), header `X-Internal-Key` so bằng `FixedTimeEquals` trên SHA-256, thân `{key}` ≤ 1 KB,
  trả `{active:true, apiKeyId, keyId, userId, scopes}` hoặc đúng `{"active":false}`; `Cache-Control: no-store`. Khóa sai → 401 và **không chạm store**.
- `INTERNAL_API_KEY` rỗng → endpoint **không được map** (404), Identity chạy bình thường. Đặt mà yếu / trùng khóa JWT → không khởi động (mã 1, một dòng).

**Gateway:** `ApiKeys/` (`ApiKeyFormat` bản sao, `IntrospectionCache`, `IntrospectionClient`, `ApiKeyAuthenticator` + `ApiKeyAuthenticationHandler`),
scheme mặc định chọn theo header (`X-Api-Key` → ApiKey, ngược lại Bearer; policy cần đăng nhập ghi rõ Bearer), cấu hình
`Gateway:Introspection:*` (khóa, địa chỉ, timeout 2 s, TTL 60 s / 10 s, trần 10 000, đồng thời 8 + chờ 32). Compose / `.env.example`:
`INTERNAL_API_KEY=` **rỗng** + lệnh sinh khóa trong chú thích (quyết định câu 14/18), ánh xạ cho cả `gateway` và `identity-api`.

**Test:** `EnviroWatch.Gateway.Tests` **262/262** (+52: `ApiKeyTests` 32, cấu hình Tầng 2 19, rò rỉ Tầng 2 1); `EnviroWatch.Identity.Api.Tests` **322/322**
(294 cũ xanh + 28 mới, Postgres cô lập `identity_test_<guid>`, sau khi chạy còn 0 database test); `EnviroWatch.IntegrationTests` **133/133** (+38:
`ApiKeyFormat` Gateway ↔ Identity trên 37 ca gồm 20 key do Identity sinh thật; đường + header introspect khớp).

Ca chính đã có test: hợp lệ → qua, service không nhận `X-Api-Key` / `Authorization`; hạn mức developer theo `keyId` tách IP; thu hồi có hiệu lực đúng
lúc TTL dương hết (giây 59 còn, giây 60 hỏi lại → 401); cache âm 10 s; 11 key sai định dạng (và header rỗng) → 401, **0** lời gọi; **1 000 key rác
khác nhau từ một IP → Identity nhận đúng 20**, 980 × 429; 100 request song song cùng key mới → **1** lời gọi; Identity ném lỗi / chậm / 500 / 401 /
thân rác / `keyId` lệch → 503 + `Retry-After: 5`, không cache lỗi; key đã cache sống qua sự cố chỉ tới hết TTL (không stale-if-error); JWT và ẩn danh
không phụ thuộc Identity; giới hạn đồng thời → 503; key trên route Identity / đường lạ / health → 0 lời gọi; khóa cache là SHA-256 hex; cache không
vượt trần; log không có khóa nội bộ, secret, địa chỉ nội bộ.

**Thử đột biến Tầng 2** (`.tmp/mutate_tier2.py`, cùng cách làm Tầng 1; đột biến Identity chạy `InternalIntrospectionTests` +
`GatewayIdentityCrossCheckTests`): **24/25 đỏ**.

| # | Đột biến | Kết quả |
|---|---|---|
| G1, G12 | bỏ L2 trước introspect; L2 phân vùng theo key thay vì IP | đỏ (flood 1 000 key) |
| G2, G13 | bỏ kiểm định dạng trước introspect; introspect cả route không nhận key | đỏ (0 lời gọi bị vi phạm) |
| G3–G7, G9 | khóa cache = key thô; TTL âm = dương; không hết hạn; không trần; bỏ single-flight; cache cả lỗi | đỏ |
| G8, G10, G11 | fail-open khi Identity lỗi; lỗi → 401 thay 503; không kiểm `keyId` khớp | đỏ |
| G14 | chấp nhận thân khi mã ≠ 200 | ban đầu SỐNG (thân của 500/401 trong stub rỗng nên vẫn lỗi đọc JSON) → thêm ca `NonOkWithActiveBody` (503 kèm `active:true`) → đỏ |
| G15–G17 | bỏ kiểm khóa nội bộ yếu / trùng JWT (Gateway); log khóa nội bộ | đỏ |
| I1, I3–I8 | Identity bỏ kiểm khóa; map dưới `/api/v1`; map khi chưa cấu hình; cho trùng khóa JWT; bỏ kiểm khóa yếu; `inactive` kèm lý do; tra store trước khi kiểm khóa | đỏ |
| **I2** | Identity so khóa nội bộ bằng `==` thay `FixedTimeEquals` | **sống — tương đương về chức năng:** chỉ khác rò rỉ thời gian, không đo được bằng test tất định. Giữ bằng review + chú thích trong code |

## 17. Sau duyệt Bước 2 (2026-11-08)

- **Đột biến còn sống — chủ dự án chấp nhận là TƯƠNG ĐƯƠNG về chức năng:**
  - **M43** (Gateway, bỏ `origin.Contains('*')`): origin `*` / `http://*.example.org` vẫn bị `Uri.TryCreate` (host không hợp lệ) loại trước.
  - **M45** (Gateway, chỉ bỏ xóa `Server` ở `SecurityHeadersMiddleware`): transform YARP vẫn xóa; bỏ cả hai lớp (M46) thì đỏ.
  - **I2** (Identity, endpoint introspect so khóa nội bộ bằng `==` thay `FixedTimeEquals`): cùng kết quả đúng / sai; chỉ khác rò rỉ thời gian,
    không đo được bằng test tất định. Code hiện băm SHA-256 cả hai phía rồi so `FixedTimeEquals` (độ dài cố định 32 byte) — giữ bằng review.
- **`Vary: Origin`** tường minh (§5), commit riêng.
- **Kiểm phạm vi:** `git diff --stat 2b6e486..HEAD` (commit ngay trước công việc Gateway) trên `src/BuildingBlocks`, Alert, Ingestion, Notification,
  Environmental: **rỗng**. (Từ `c53a4b4` thì có diff, nhưng đó là 6 commit Environmental Phase 1 / `chore(deps)` đã duyệt trước Gateway.) Identity từ
  `af8e791`: đúng 4 file — `InternalApiOptions.cs`, `Hosting/InternalEndpoints.cs`, `Program.cs` (+10 dòng đăng ký / map), `InternalIntrospectionTests.cs`.
- **TODO cho CLAUDE.md (bước cập nhật cuối):** `UseSerilog` trong Common gán logger tĩnh `Log.Logger`, nên test kiểm log phải chạy riêng (collection
  không song song), nếu không log của host test này chảy vào sink của host khác.

## 18. Kết quả Bước 3a (container thật, 2026-11-08)

Ổ C: 7,6 GB trước build → 7,6 GB sau (build cache Docker 5,597 → 5,658 GB). Image: `envirowatch-gateway` 345 MB, `envirowatch-identity-api` 362 MB.
Không `down -v` / prune / `docker compose config`; postgres giữ nguyên (cùng container ID, cùng `StartedAt`). `.env`: chỉ kiểm set / not-set.
Hạn mức: **mặc định** (3a không chạm ngưỡng nào; chế độ nâng cao qua biến shell + 429 mặc định để 3b).

- **(b) Khởi động xấu** (giá trị TẠM, không phải khóa thật; cả khóa JWT lẫn khóa nội bộ bị ghi đè bằng `-e` ở mọi ca): Gateway và Identity, mỗi bên
  6 ca (JWT rỗng / placeholder / 16 byte; Issuer rỗng; khóa nội bộ yếu; khóa nội bộ = khóa JWT) + Gateway CORS `*` → **13/13**: mã thoát 1, đúng
  1 dòng FTL nêu tên khóa, 0 stack trace, giá trị 0 lần trong log. Đối chứng khóa tạm tốt: cả hai chạy, 0 FTL. `INTERNAL_API_KEY` rỗng: Gateway chạy,
  `X-Api-Key` → 503 `service-unavailable`, đúng 1 Warning "disabled"; Identity chạy, endpoint nội bộ → 404.
- **(c)** postgres (giữ), rabbitmq (`--no-recreate`), identity, environmental, gateway: `/health` 200 cả ba; Gateway log "API key authentication enabled"
  (khóa nội bộ thật hợp lệ, khác khóa JWT). Queue `environmental-measurement-recorded` = 0 trước khi bật environmental-api.
- **(d) Allowlist qua 5000:** 21/21 route (24 cặp method) tới đúng đích, đúng mã, log Gateway ghi đúng tên route. 12 đường bị từ chối (health service,
  `internal`, method sai...) → 404 **cùng hash thân**. Biến thể thô (`curl --path-as-is`) — **Kestrel chuẩn hóa trước routing**: `..` thô và `%2e%2e`
  đều được giải mã + rút gọn (`regions/../map` → `env-map` 200; `regions/%2e%2e/current` → `/api/environmental/current` → 404); `%2F` giữ nguyên
  (không tách đoạn) → 404; `//` và `;x=1` → 404; chữ hoa, `/` cuối, `%72egions` → khớp cùng route (đúng endpoint đã khai báo). Không biến thể nào
  tới được `internal`.
- **(e) Body 33 KB:** có Content-Length → 413 tại `BodySizeMiddleware` (trước routing, không chuyển tiếp). **Chunked** → 413 `payload-too-large` từ
  giới hạn Kestrel, NHƯNG YARP đã bắt đầu chuyển tiếp: Identity nhận thân dở dang và ghi một dòng `ERR Unhandled exception ... Unexpected end of request
  content` (vô hại, client vẫn nhận 413 của Gateway). **Đề xuất (chưa làm, chờ quyết):** đệm thân request tới giới hạn trước khi chuyển tiếp cho các
  route có thân, để thân quá lớn không bao giờ chạm service.
- **(f) CORS:** preflight dev origin 204, ACAO đúng origin, không credentials, Max-Age 600, Allow-Headers = `Authorization, Content-Type, X-Request-Id`
  (không `X-Api-Key` kể cả khi xin); Expose-Headers = `Retry-After, X-Request-Id`; 401 có ACAO; origin lạ không ACAO; `Vary: Origin` ở cả 7 ca.
- **(g) Header:** không `Server` / `X-Powered-By` ở mọi phản hồi; có `nosniff`, `Referrer-Policy`, `X-Frame-Options`, `X-Request-Id`; CSP ở route proxy
  (kể cả 401/400 của Gateway trên route đó), không ở 404 đường lạ / `/health`; lỗi Gateway `no-store`.
- **(h) IP quan sát từ host (Docker Desktop, Windows):** mọi request = `172.18.0.x` (gateway của bridge `172.18.0.0/16`, tức `172.18.0.1`) → mọi client
  từ host chung MỘT phân vùng IP.
- **(i) Rò rỉ log** (gateway + identity): access / refresh token, API key và secret, mật khẩu thử đúng / sai, chuỗi đánh dấu trong query, cookie, 3 email
  đầy đủ, `eyJ`, `Bearer `, IP đầy đủ → **0** ở cả hai. Khóa JWT và `INTERNAL_API_KEY` thật đếm TRONG container từ biến môi trường của nó → **0** ở cả
  hai. Đối chứng: request id cố ý gửi → 1 dòng trong log Gateway; email đã che → 4 dòng trong log Identity; `ASPNETCORE_URLS` đếm trong container → 1.
  (Một API key thử được tạo, gọi một lần qua Tầng 2 — 200 — rồi thu hồi; luồng đầy đủ để 3b.)
- **(j) Dọn:** trước xóa `identity_db`: 3 user `@test.invalid`, 6 refresh token, 2 API key, 0 subscription, 2 dòng throttle (1 của user thử + 1 của
  `nobody@test.invalid` từ ca đối chứng chunked). `DELETE` có điều kiện trong một transaction (bảng con `ON DELETE CASCADE`) → 0. Đếm 4 database trước /
  sau **giống hệt**. Dừng gateway / identity / environmental / rabbitmq (rabbitmq vốn đang dừng); postgres giữ nguyên. Queue `notification-alerts_error`
  vẫn có 1 message cũ có từ trước (không đụng). `.tmp/` đã xóa.

## 19. Kết quả Bước 3b (container thật, 2026-11-08)

Ổ C: 7,5 GB trước → 7,6 GB sau (không build; image từ 3a đã gồm `fcb5ed8`). `git diff --stat c53a4b4..HEAD` trên BuildingBlocks, Alert, Ingestion,
Notification: **rỗng**. Postgres giữ nguyên (cùng container ID). Mọi biến môi trường đặt chỉ trong lệnh; `.env` không sửa, không đọc.
**Hai chế độ hạn mức:** (a) (b) (c) (e) (f) chạy với hạn mức NÂNG CAO (`GATEWAY_RATE_*` đặt trong lệnh `up` của gateway: flood 1 000 000, còn lại
100 000); (d) (g) (h) với hạn mức MẶC ĐỊNH (gateway tạo lại không có biến shell; trong container: Flood 1500, AuthStrict 20, DataAnonymous 240).

- **(a) Luồng chức năng:** đăng ký 2 tài khoản → `--grant-admin` (CLI) → đăng nhập → `me` 200 → subscription PUT 201 / GET 200 → user tạo API key 403 →
  admin đặt `developer` qua API 200 → access token cũ trên `/me` 401 (Identity, `token_version`) → **refresh 200 và token mới mang `role=developer`** →
  tạo key 201 → E1–E6 bằng key: 6 × 200; log Identity: **1** lần introspect cho key đó; log Gateway: 6 dòng `apikey:ewk_<keyId>` (phân vùng theo keyId).
  *Lệch tài liệu (không sửa, ngoài phạm vi):* design Identity §6.4 ghi "đổi vai trò → thu hồi mọi họ refresh token", nhưng code (`AdminService.SetRoleAsync`)
  chỉ tăng `token_version`; chỉ vô hiệu hóa mới thu hồi refresh token. Hành vi thực tế: refresh sau đổi vai trò cấp token mang vai trò mới.
- **(b) API key:** key mới dùng lần đầu rồi thu hồi ngay: 200 lần cuối **+59,4 s**, 401 lần đầu **+60,5 s**. 4 key sai định dạng → 401
  `invalid-api-key`, **0** introspect. Key không tồn tại: 401, gọi lại trong 10 s → vẫn **1** introspect. Bearer + key → 400 `ambiguous-credentials`.
  Key tới `/me`, `/alert-rules` → 401 `credential-not-accepted`, 0 introspect. **100 request song song cùng key mới → 100 × 200, đúng 1 introspect.**
- **(c) Hạn token qua Gateway** (Identity chạy `docker compose run --use-aliases -e Jwt__AccessTokenLifetime=00:01:00`): E-route 200 lần cuối **+88,7 s**,
  401 (câu chữ của Gateway) lần đầu **+89,2 s** tính từ lúc client nhận phản hồi login (≈ 60 s + skew 30 s). Token thu hồi vì đổi vai trò khi còn hạn:
  E-route **200** (đúng §3), `/me` **401 từ Identity**.
- **(d) 429 mặc định:** auth-strict 20 × 200 rồi lần **21 → 429**; data ẩn danh 240 × 200 rồi lần **241 → 429**; cả hai `Retry-After: 10`, ProblemDetails
  `too-many-requests`, ACAO cho origin dev. Đặt lại: 200 trở lại lúc **+61,0 s** sau khi burst bắt đầu. **Phát hiện:** `Retry-After` = một đoạn của cửa sổ
  trượt (10 s) — **thấp hơn thực tế** khi burst dồn trong một đoạn (permit chỉ trở lại sau ~60 s); client làm đúng theo header sẽ còn nhận 429 vài lần.
  `SlidingWindowRateLimiter` không cho biết thời điểm chính xác. Chờ quyết (giữ / dùng cả cửa sổ làm giá trị bảo thủ).
- **(e) Fail-closed** (dừng identity-api): key MỚI → **503 + `Retry-After: 5`**; key ĐÃ cache → 200 tới **+59,9 s**, 503 lúc +62,9 s (không kéo dài TTL;
  khoảng cách gồm 1 s nghỉ + timeout introspect); JWT tới E-route 200, ẩn danh 200; JWT tới `/me` → **502 `upstream-unavailable`**, thân không có tên
  host / cổng / IP / exception. Bật lại Identity: key mới 200.
- **(f) Gọi thẳng 5001:** không khóa nội bộ → 401; khóa sai (ngẫu nhiên) → 401. Qua 5000 (`/api/identity/internal/...`, `/internal/...`) → 404.
- **(g) Bộ nhớ Gateway** (một IP, nên chỉ có vài phân vùng): trước tải VmRSS 100,4 MiB / `docker stats` 33,5 MiB; sau 2000 request trong 2,1 s
  (385 × 200, 146 × 401, 146 × 404, 1323 × 429 gồm cả flood) VmRSS 142,8 MiB (đỉnh) / 73,7 MiB; sau ~34 s nghỉ 144,1 MiB / 74,9 MiB. Phần tăng chủ yếu là
  khởi động JIT / pool, **không** đo được bộ nhớ theo số phân vùng (cần nhiều IP thật — chưa kiểm chứng). Thân 429 của auth-strict, data và flood **giống
  hệt nhau** (hash `9953b20a7d00`).
- **(h) Rò rỉ log** (gateway + identity, gồm log đã lưu của container token 1 phút): access / refresh token, 3 API key đầy đủ + secret, mật khẩu thử,
  2 email đầy đủ, query đánh dấu, `eyJ`, `Bearer ` → **0**. Khóa JWT + `INTERNAL_API_KEY` thật đếm TRONG container → **0** (cả log đã lưu). Đối chứng:
  request id → 1; email đã che → 6; `ASPNETCORE_URLS` trong container → 1 / 4 / 1. **Lỗ hổng của phép đếm:** gateway của giai đoạn A–E bị tạo lại
  (`--force-recreate` để về hạn mức mặc định) nên log của nó mất trước khi đếm; đã bù bằng một lượt API key trên gateway hiện tại (tạo key, 3 E-route,
  Bearer + key, key tới `/me`, key lạ, thu hồi) → 0 rò rỉ, đối chứng prefix key 3 (gateway) / 2 (identity).
- **(i) Dọn:** trước xóa: 2 user `@test.invalid` (= toàn bộ user), 1 subscription, 30 refresh token, 6 API key, 0 throttle. `DELETE` có điều kiện trong một
  transaction (bảng con cascade) → 0. 4 database trước / sau **giống hệt**. Dừng gateway / identity / environmental / rabbitmq; postgres giữ nguyên;
  queue như trước (chỉ `notification-alerts_error` = 1 message cũ). `.tmp/` đã xóa.
