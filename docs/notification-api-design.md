# Notification API (thông báo in-app, chỉ-đọc) — Thiết kế

> **Trạng thái: thiết kế ĐÃ DUYỆT (§12); Bước 2 đã duyệt (§13); Bước 3a, 3b đã duyệt (§14, §15); Bước 3c xong (§16), chờ duyệt.** Chỗ nào §12–§16 khác thân tài liệu thì §12–§16 thắng.
> Khuôn mẫu: `docs/gateway-design.md` (§1 bảng route, §2 JWT, §3 `token_version`, §4 rate limit, §6 header), `docs/identity-api-design.md` (§6 JWT),
> `docs/environmental-api-design.md` (khuôn 4 tầng, ProblemDetails), `docs/notification-service-design.md` (§4.1 bảng `notifications`).
> Quy tắc làm việc: `docs/prompts/identity-api-phase1.md` (13 quy tắc) + an toàn Docker (không `down -v`, không prune, không recreate `postgres`, không
> `docker compose config`), `.env` chỉ kiểm set / not-set, đo ổ C: trước / sau mỗi lần build (dừng nếu < 5 GB), scratch chỉ trong `.tmp/`, không push,
> mọi test chạy tiến trình thật / host thật phải có database và vhost RabbitMQ RIÊNG.
> **Không sửa:** Contracts, Identity, Alert, Ingestion, Environmental, `tools/`. **Được sửa:** Notification, Gateway (+ test), IntegrationTests,
> `docker-compose.yml` / `.env.example` (chỉ biến môi trường và cổng), tài liệu. Không có giá trị bí mật nào trong tài liệu này; khóa chỉ được nhắc bằng **tên biến**.

## 0. Hiện trạng (Bước 0, đọc ngày 2026-11-08, chưa sửa gì)

| Hạng mục | Hiện có |
|---|---|
| Kiểu host | **Generic Host**: `Host.CreateApplicationBuilder`, SDK `Microsoft.NET.Sdk.Worker`, **không** có HTTP. `Program.cs` ~115 dòng: Serilog (overload `HostApplicationBuilder` của Common), `NpgsqlDataSource`, options + validator, MassTransit (3 consumer, 2 endpoint), `RetrySweeperService`; sau `Build()`: kiểm `IStartupValidator` (lỗi → một dòng `FTL`, mã 1), `NotificationDbBootstrapper`, seed / retire, rồi `host.RunAsync()` |
| Có sẵn cho HTTP | `EnviroWatch.Common` có `FrameworkReference Microsoft.AspNetCore.App` (đó là lý do Dockerfile dùng `aspnet:10.0`), `UseEnviroWatchSerilog(WebApplicationBuilder)`, `ExceptionMiddleware`, `MapEnviroWatchHealth()`. **Chưa có** package JwtBearer |
| Bảng `notifications` | Xem bên dưới. Tạo bởi `NotificationDbBootstrapper` (`CREATE TABLE IF NOT EXISTS`) |
| Ai ghi | `PostgresNotificationStore.InsertPlannedAsync`: cho mỗi (người nhận, **đợt cảnh báo**) đúng **một** dòng `notifications` + một dòng `notification_deliveries` (email), `INSERT ... ON CONFLICT ON CONSTRAINT ux_notifications_alert_user DO NOTHING`, trong một giao dịch |
| Ai đọc | **Không ai.** `read_at` và `ix_notifications_user_unread` có từ Phase 1 Bước 2 (commit `67d9088`) nhưng chưa code nào ghi / đọc `read_at` |
| Dữ liệu thật | `notification_db.notifications`: **0 dòng**, 112 kB (chỉ bộ khung bảng + 4 index) |
| Gateway | 21 route allowlist (6 Environmental ẩn danh + 15 Identity), 2 cluster; `ProxyTransforms` **xóa `Authorization`** cho mọi cluster khác `identity-cluster`; `RouteTableValidator` đòi route cần đăng nhập trỏ `identity-cluster` |
| Tests hiện có | Notification 217, Gateway 283, IntegrationTests 154 |
| Compose | `notification-worker`: không `ports`, không `ASPNETCORE_*`, không `Jwt__*`; `DOTNET_ENVIRONMENT: Production` |
| Dockerfile | `aspnet:10.0`, `ENTRYPOINT dotnet EnviroWatch.Notification.Worker.dll` — **không cần đổi** |
| Ổ C: | còn 6,5 GB (ngưỡng dừng 5 GB) |

### 0.1 Schema `notifications` (thật, đọc từ `information_schema` của `notification_db`)

| Cột | Kiểu | Null | Ghi chú |
|---|---|---|---|
| `id` | uuid | NO | PK; `Guid.NewGuid()` (sinh trong `AlertNotificationService`) |
| `user_id` | uuid | NO | = `Subscription.UserId` = **Id người dùng của Identity** = claim `sub` của JWT. Không có FK (Notification không sở hữu người dùng) |
| `subscription_id` | uuid | NO | `REFERENCES subscriptions(id)` (không `ON DELETE`; subscription **không bao giờ bị xóa**, chỉ "về hưu" — subscription-sync §4) |
| `region_id` | uuid | NO | Guid của `RegionCatalog` |
| `rule_id` | uuid | NO | Guid luật (bảng `AlertRuleDisplay`) |
| `alert_since` | timestamptz | NO | `AlertKey.Since` = bắt đầu đợt cảnh báo |
| `kind` | text | NO | `single` \| `composite` |
| `severity` | text | NO | `warning` \| `critical` |
| `title` | text | NO | = subject email đã làm sạch, ví dụ `[EnviroWatch] WARNING: Unhealthy air quality in Hanoi` |
| `body` | text | NO | bản plain text không lời chào / chân thư (`EmailRenderer.InAppBody`) |
| `payload` | jsonb | NO | `NoticePayload.ToJson`: `kind, ruleId, ruleCode, ruleName, severity, since, region{id,slug,name,country}, conditions[{metric,name,unit,value,threshold,comparator}], advice` |
| `source_message_id` | uuid | YES | truy vết MassTransit — **nội bộ** |
| `created_at` | timestamptz | NO | `TimeProvider.GetUtcNow()` của consumer lúc xử lý (= **thời điểm đến**, không phải thời điểm cảnh báo; khi xả backlog `created_at` ≫ `alert_since`) |
| `read_at` | timestamptz | YES | NULL = chưa đọc. **Đã tồn tại** |

Index / ràng buộc hiện có: `notifications_pkey (id)`; `ux_notifications_alert_user UNIQUE (rule_id, region_id, alert_since, user_id)`;
`ix_notifications_user_unread (user_id, created_at DESC) WHERE read_at IS NULL`; `ix_notifications_subscription_rule (subscription_id, rule_id, region_id)` (cho cooldown).
**Không có** index nào dẫn đầu bằng `user_id` cho "toàn bộ thông báo của tôi" (chỉ có phần chưa đọc).

**Mỗi bản ghi = "người dùng U có một cảnh báo (luật R, vùng V, đợt bắt đầu S)".** Cảnh báo composite cũng là một dòng (`kind='composite'`, nhiều `conditions`).
Dòng **luôn được tạo** kể cả khi email `suppressed` / `failed` / `rejected` (cooldown chỉ chặn mail — `NotificationPlanner`). Dòng chỉ được tạo cho người **đang đăng ký đúng vùng, đúng mức,
đúng luật tại thời điểm xử lý**; không bù ngược lịch sử.

**Nội dung hiển thị được:** tên luật, mức độ, vùng (tên, quốc gia), danh sách điều kiện (tên metric, đơn vị, giá trị, ngưỡng, so sánh), lời khuyên, thời điểm bắt đầu, thời điểm đến, trạng thái đọc,
tiêu đề + thân đã render. **Không được lộ:** `user_id`, `subscription_id`, `source_message_id`, email / tên người nhận (nằm ở `notification_deliveries`, bảng này **không bao giờ** được join cho API).

## 1. Endpoint (câu hỏi 1–6, 20)

Đường nội bộ dưới `/api/v1`; công khai qua Gateway dưới `/api/notifications`. Mọi endpoint **cần JWT hợp lệ (bất kỳ vai trò nào)**; `user id` luôn là claim `sub`.

| # | Công khai (Gateway) | Nội bộ | Mô tả |
|---|---|---|---|
| N1 | `GET /api/notifications?limit=&cursor=&unread=` | `GET /api/v1/notifications` | Danh sách của tôi, mới nhất trước |
| N2 | `GET /api/notifications/unread-count` | `GET /api/v1/notifications/unread-count` | Số chưa đọc (cho huy hiệu) |
| N3 | `POST /api/notifications/{id}/read` | `POST /api/v1/notifications/{id}/read` | Đánh dấu một thông báo đã đọc, **idempotent** |
| N4 | `POST /api/notifications/read-all` | `POST /api/v1/notifications/read-all` | Đánh dấu đã đọc mọi thông báo **đến một mốc**, thân `{"upTo":"<id>"}` |

Ngoài tầm Phase này: `GET /{id}` (danh sách đã đủ dữ liệu), xóa thông báo (retention lo), lọc theo vùng / mức, kênh push (SSE / WebSocket), cài đặt kênh.

### 1.1 Phân trang: con trỏ (keyset), không dùng `page`/`offset`

- Thứ tự cố định: `created_at DESC, id DESC` (tie-break bằng `id` vì hai dòng có thể trùng `created_at` đến micro giây).
- `limit`: số nguyên **1..50, mặc định 20**; ngoài khoảng / không phải số → 400 `invalid-limit` (không lặng lẽ cắt: lỗi tích hợp phải thấy).
- `cursor`: chuỗi **mờ** do server trả (`nextCursor`), client chỉ gửi lại nguyên văn. Nội dung: `base64url("v1." + created_at_micros + "." + id_N)`, tối đa 100 ký tự, parse chặt;
  sai → 400 `invalid-cursor`. **Không ký**: con trỏ chỉ mang một VỊ TRÍ, `user_id` luôn từ token và nằm trong `WHERE`, nên con trỏ giả không bao giờ lộ dòng của người khác.
- Truy vấn: `WHERE user_id=@u [AND read_at IS NULL] [AND (created_at,id) < (@c,@i)] ORDER BY created_at DESC, id DESC LIMIT @limit+1`; dòng thứ `limit+1` chỉ để biết còn trang sau
  (`nextCursor: null` khi hết). Cursor không cần `COUNT(*)`.
- `unread`: `true` | `false` (mặc định `false` = tất cả). Giá trị khác / lặp tham số → 400 `invalid-unread`.
- **Vì sao keyset:** thông báo mới đến liên tục. Với `offset`, một thông báo mới chen vào đầu làm mọi trang sau lệch một dòng (trùng ở đầu trang kế); keyset ổn định theo vị trí. Offset sâu còn đắt (đọc rồi bỏ).
- **Thay thế (page + pageSize):** dễ làm, có "trang 3 / 10", nhưng trùng / sót khi dữ liệu thay đổi và đòi `COUNT(*)`. Một chuông thông báo không cần nhảy tới trang N. Câu 2.

### 1.2 `unread-count`

`{"unread": 12, "capped": false}`. Đếm tối đa **1000** (`SELECT count(*) FROM (SELECT 1 ... LIMIT 1001)`); vượt thì `{"unread":1000,"capped":true}` (Vue hiện "1000+"). Lý do: chi phí đếm bị chặn
dù một người không bao giờ đọc. Câu 6.

### 1.3 Đánh dấu đã đọc

- **N3:** `UPDATE notifications SET read_at=@now WHERE id=@id AND user_id=@u AND read_at IS NULL`, rồi trả dòng (một câu CTE). **Idempotent:** gọi lần hai không đổi `read_at` (giữ thời điểm đọc ĐẦU TIÊN).
  Trả **200 + thông báo** (client cập nhật không cần tải lại; `readAt` luôn đúng). `id` không có / của người khác / không phải Guid → cùng **404** (§4.4). Thay thế: 204 không thân. Câu 5.
- **N4:** `{"upTo": "<id>"}` bắt buộc; `id` là thông báo **của chính người gọi** mà client đã thấy (thường là phần tử đầu của danh sách vừa tải). Server tra khóa `(created_at,id)` của nó rồi
  `UPDATE ... WHERE user_id=@u AND read_at IS NULL AND (created_at,id) <= (@c,@i)`. Trả `{"marked": n}` (200). Thông báo đến **sau** lần tải cuối có khóa lớn hơn nên **không bị đánh dấu nhầm**.
  Id không có / của người khác → 404 như N3. Thiếu `upTo` hoặc thân sai → 400 `invalid-request`. **Không có chế độ "tất cả không giới hạn"**: đó chính là lỗi đua mà tham số này sinh ra để tránh.
  Thay thế: `upTo` là mốc thời gian RFC 3339 (đơn giản cho client chỉ có huy hiệu, nhưng tie-break và độ chính xác micro giây dễ lệch; phải làm tròn). Câu 4.
- Cả hai đều là `POST` có tác dụng phụ, **chỉ ảnh hưởng chính người gọi**; cùng một tài khoản đọc ở hai tab là bình thường.

### 1.4 Mã trạng thái

`200` thành công · `400` tham số / thân sai (ProblemDetails, `detail` viết sẵn, không phản chiếu input) · `401` không / sai JWT · `404` id không thuộc người gọi · `413` thân > 4 KB (Kestrel) ·
`429` chỉ do Gateway · `500` qua `ExceptionMiddleware` (chỉ `type/title/status/traceId`). **Không có `403`**: chưa có quyền nào theo vai trò (mọi vai trò đọc thông báo của chính mình). Không `405` qua Gateway (method sai → 404 allowlist).

## 2. Hình dạng phản hồi (whitelist — câu hỏi 7, 8)

DTO viết tay (không serialize thẳng dòng DB / jsonb). camelCase, thời gian ISO 8601 UTC (`...Z`), `readAt: null` khi chưa đọc (trường luôn có mặt).

```json
{
  "items": [
    {
      "id": "0b8e…",                       // notifications.id — cũng là tham chiếu in trong email
      "kind": "single",                    // single | composite
      "severity": "warning",               // warning | critical
      "title": "[EnviroWatch] WARNING: Unhealthy air quality in Hanoi",
      "body": "Unhealthy air quality has been detected in Hanoi, Vietnam.\n  Severity: …",
      "region": { "slug": "hanoi", "name": "Hanoi", "country": "Vietnam" },
      "rule":   { "id": "a1000001-…-0001", "code": "aqi-unhealthy", "name": "Unhealthy air quality" },
      "conditions": [ { "metric": "aqi", "name": "AQI", "unit": "", "value": 162, "threshold": 151, "comparator": ">=" } ],
      "advice": "Limit prolonged outdoor activity; …",
      "since": "2026-11-08T08:15:00Z",     // alert_since — bắt đầu đợt
      "createdAt": "2026-11-08T08:15:03Z", // lúc thông báo đến
      "readAt": null
    }
  ],
  "nextCursor": "djEu…"                     // null khi hết
}
```

| Trường | Nguồn | Ghi chú |
|---|---|---|
| `id, kind, severity, title, body, since, createdAt, readAt` | cột | `kind` / `severity` chỉ ra các giá trị CHECK của DB |
| `region.{slug,name,country}` | `RegionCatalog.FindById(region_id)` | Không lấy tên từ `payload` (giữ nguyên tắc "tên vùng từ catalog"). Id Guid vùng **không** trả (slug là khóa công khai). `region_id` lạ → `{slug:"unknown",name:"Unknown region",country:""}` + log Warning (không thể xảy ra với dữ liệu hợp lệ: Guid đông cứng, không dùng lại) |
| `rule.{id,code,name}` | `AlertRuleDisplay.Find(rule_id)` | Id luật là dữ liệu công khai (`GET alert-rules` của Identity). Luật lạ → code `unknown-rule`, tên `Environmental alert` (như email) |
| `conditions[]`, `advice` | `payload` | **Chiếu lại qua DTO có kiểu** (không chuyển nguyên jsonb): tối đa 8 điều kiện, `metric` ∈ `EnviroMetrics.All`, số hữu hạn, chuỗi qua `TextSanitizer`. `payload` hỏng / thiếu → `conditions: []`, `advice: ""` + log Warning (không có nội dung), dòng vẫn trả |

**Không bao giờ có trong phản hồi:** `user_id`, `subscription_id`, `region_id` thô, `source_message_id`, `payload` thô, email / tên người nhận, trạng thái / chi tiết delivery email (`sent`, `suppressed`...), tên bảng, lỗi SQL.
Có test "phản hồi chỉ chứa đúng tập khóa này" (so khóa JSON, không chỉ giá trị) và test chuỗi đánh dấu email / user id của dữ liệu thử không xuất hiện ở bất kỳ phản hồi nào.
`title` + `body` là bản ĐÃ RENDER lúc tạo (lịch sử không đổi khi template đổi — notification-service-design §4.1); Vue có thể render tự do từ các trường có cấu trúc. Vue phải escape (mặc định `{{ }}` đã làm).

## 3. Lược đồ dữ liệu (câu hỏi 18, 19)

### 3.1 Cột

`read_at` **đã có** → **không** thêm `ALTER TABLE ... ADD COLUMN IF NOT EXISTS` (mã chết; mọi DB tạo từ Phase 1 Bước 2 trở đi có cột này, đã kiểm trên `notification_db`). Thay vào đó có test
"bootstrapper trên DB Phase 0 (chỉ `SchemaMarkers`) và trên DB đã có bảng Phase 1 đều cho cột `read_at` kiểu `timestamptz NULL`". Nếu chủ dự án vẫn muốn `ADD COLUMN IF NOT EXISTS` làm đai an toàn thì thêm được (một dòng, không dấu ngoặc nhọn).

### 3.2 Index (thêm vào cùng khối SQL của `NotificationDbBootstrapper`, `CREATE INDEX IF NOT EXISTS`; không có dấu ngoặc nhọn nào trong SQL — bài học `{read}`)

```sql
CREATE INDEX IF NOT EXISTS ix_notifications_user_created
  ON notifications (user_id, created_at DESC, id DESC);
CREATE INDEX IF NOT EXISTS ix_notifications_user_unread_keyset
  ON notifications (user_id, created_at DESC, id DESC) WHERE read_at IS NULL;
DROP INDEX IF EXISTS ix_notifications_user_unread;   -- bị thay thế (cùng cột chính, thiếu tie-break id)
```

- Hai cột sau `user_id` cùng hướng `DESC` để so sánh dòng `(created_at,id) < (@c,@i)` đi thẳng được vào index (so sánh dòng của Postgres dùng một chiều duy nhất).
- Index chưa đọc dạng partial: nhỏ, và `unread-count` / `unread=true` / `read-all` chỉ quét phần chưa đọc; khi người dùng đọc dần thì dòng rời khỏi index.
- `DROP INDEX IF EXISTS ix_notifications_user_unread`: bảng hiện 0 dòng nên miễn phí; giữ cả hai chỉ tốn ghi. Câu 18 (mặc định: bỏ).
- **EXPLAIN dự kiến (kiểm ở Bước 2 trên DB test 200 000 dòng, kết quả báo lại, không hứa trước):**

  | Truy vấn | Plan mong đợi |
  |---|---|
  | trang đầu `ORDER BY created_at DESC, id DESC LIMIT 21` | `Index Scan using ix_notifications_user_created`, **không** `Sort`, `rows=21` |
  | trang kế (`(created_at,id) < (…)`) | cùng index, điều kiện nằm trong `Index Cond`, `rows≈21` kể cả ở độ sâu 100 000 |
  | `unread=true` | `Index Scan using ix_notifications_user_unread_keyset` |
  | `unread-count` | `Index Only Scan` / `Index Scan` trên index chưa đọc, dừng ở 1001 |
  | N3 | `Index Scan using notifications_pkey`, `rows=1` |
  | N4 | khóa `upTo` bằng PK; UPDATE quét index chưa đọc theo khoảng |

  Nếu planner chọn Seq Scan / Sort ở quy mô thật → báo cáo và chỉnh index; không chỉnh số liệu cho đẹp.
- Ghi: thêm 1 index nữa trên đường `INSERT` của consumer (nay 5 index sau khi bỏ 1 cũ + thêm 2); tải ghi ≤ vài trăm dòng mỗi đợt cảnh báo nên bỏ qua được.

### 3.3 Kích thước và retention (chỉ thiết kế, Phase sau — câu 19)

- Một dòng ≈ title ~90 B + body ~300–450 B + payload jsonb ~600–900 B + index ≈ **1,3–1,8 KB** (ước tính, **chưa đo**: bảng đang rỗng; Bước 2 đo trên dữ liệu thật tạo ra).
- **Không bị cooldown chặn:** cooldown chỉ chặn mail; thông báo in-app mỗi đợt cảnh báo đều tạo. Luật dao động quanh ngưỡng tạo tối đa ~96 đợt / ngày / (luật, vùng, người) (chu kỳ ingest 15 phút).
  Ước lượng thô: 1 000 người × 3 vùng × ~3 đợt/ngày ≈ 9 000 dòng/ngày ≈ 13–16 MB/ngày ≈ **~5 GB/năm** nếu không dọn.
- Đề xuất retention (chưa code): dịch vụ nền trong Notification, mỗi ngày xóa theo lô nhỏ (`DELETE ... WHERE id IN (SELECT id ... LIMIT 1000)`): **đã đọc > 90 ngày**, **bất kỳ > 180 ngày**. `notification_deliveries` tự xóa theo (`ON DELETE CASCADE`) — đồng thời
  giảm thời gian lưu email người nhận (đang là giới hạn đã biết). Cooldown chỉ nhìn 60 phút nên an toàn. Số liệu 90 / 180 là đề xuất để chủ dự án chỉnh.

## 4. Kiểm JWT trong Notification (câu hỏi 12, 14, 15, 16)

### 4.1 Tham số — **giống hệt** Identity `JwtSetup.CreateValidationParameters` và Gateway `GatewayJwt` (trừ bước DB)

`ValidAlgorithms=[HS256]`, `ValidTypes=["JWT"]`, `RequireSignedTokens`, `ValidateIssuerSigningKey`, `ValidIssuer`/`ValidAudience` từ `Jwt:Issuer`/`Jwt:Audience`, `RequireExpirationTime`, `ValidateLifetime` bằng
`LifetimeValidator` dùng `TimeProvider` của host (IdentityModel 8.0.1 không dùng `TimeProvider`; tự đòi có `exp`), `ClockSkew` = `Jwt:ClockSkew` (30 s, chặn 0..2 phút), `MapInboundClaims=false`, `NameClaimType="sub"`,
`RoleClaimType="role"`, `IncludeErrorDetails=false`; `OnChallenge` ghi ProblemDetails + `WWW-Authenticate: Bearer` (không `error_description`). Sau chữ ký: đòi `sub` là Guid và `role` ∈ {user, developer, admin}
(như Gateway) — sai hình dạng → 401. `role` **không** dùng để phân quyền ở đây (mọi vai trò đọc thông báo của mình); chỉ kiểm hợp lệ. **Không** đòi / kiểm `tv`.

### 4.2 Khóa ký lúc khởi động

| Tình huống | Hành vi | Lý do |
|---|---|---|
| `Jwt:SigningKey` **rỗng / chỉ khoảng trắng** | Service **chạy**; **API tắt**: không `AddAuthentication`, không map `/api/v1/*` (404), consumer + sweeper + `/health` hoạt động bình thường; **một** dòng `Warning` "Notification API disabled: Jwt:SigningKey (JWT_SIGNING_KEY) is not set; alert consumers keep running" | Đường gửi email (an toàn người dùng) **không được phụ thuộc** vào một khóa chỉ cần cho API đọc. Cùng tinh thần `INTERNAL_API_KEY` rỗng của Identity (endpoint không map) |
| Có giá trị nhưng placeholder / không base64 / < 32 byte / < 16 giá trị byte khác nhau | **Từ chối khởi động**: đúng một dòng `FTL` nêu TÊN khóa + lý do (không giá trị, không độ dài thật), mã thoát 1 | Quy tắc chung của Identity / Gateway; một khóa yếu còn tệ hơn không có khóa |
| `Jwt:Issuer` / `Jwt:Audience` rỗng **khi khóa có giá trị** | Từ chối khởi động (như trên) | |
| `ClockSkew` ngoài 0..2 phút | Từ chối khởi động (khi API bật) | |

Cùng `IValidateOptions<JwtOptions>` + `IStartupValidator` trước khi chạy như Gateway / Identity. Đánh đổi (nêu ở §11): **khóa yếu làm chết cả đường email**; chấp nhận vì Identity và Gateway cũng không chạy với khóa ấy, nên hệ thống đã hỏng ở chỗ khác.
Thay thế (không chọn): khóa yếu cũng chỉ tắt API + `Error` log, consumer vẫn chạy — an toàn hơn cho email nhưng che lỗi cấu hình (một dịch vụ "chạy" mà API 404).

### 4.3 Giữ ba bản sao đồng bộ

| Phương án | Ưu | Nhược |
|---|---|---|
| **A. Sao chép sang Notification + mở rộng test đối chiếu (đề xuất, câu 14)** | Không đụng Common / Identity / Gateway; cùng khuôn Gateway↔Identity đã chạy tốt; đúng ràng buộc "Identity: KHÔNG sửa" | Ba bản mã. Test đối chiếu là thứ duy nhất giữ chúng khớp |
| B. Chuyển `JwtSigningKeyRules` + tham số kiểm lên `EnviroWatch.Common` | Một bản | **Bị ràng buộc chặn:** phải sửa Identity (và Gateway); kéo `JwtBearer` + IdentityModel vào Common = vào cả Alert / Ingestion worker |
| C. Notification tham chiếu project Identity.Api / Gateway | Một bản | Kéo Npgsql, BCrypt, YARP... Loại (như gateway-design §2.3) |

**Test đối chiếu (A):** `NotificationIdentityCrossCheckTests` trong `tests/EnviroWatch.IntegrationTests` (ProjectReference tới Notification **đã có**): cùng bộ ca khóa (rỗng, khoảng trắng, từng từ placeholder, hai placeholder chính xác,
không base64, 31 / 32 byte, 15 / 16 giá trị khác nhau, khóa ngẫu nhiên 16 / 32 / 48 / 64 byte) → **cùng chấp nhận / cùng từ chối và cùng lý do**; `ValidAlgorithms`, `ValidTypes`, `ClockSkew` mặc định, `RequireSignedTokens`, tên claim,
tập vai trò, tên khóa cấu hình bằng nhau; một token do **Identity thật** phát hành (khóa sinh lúc chạy) được Notification chấp nhận; token `alg=none`/HS512/hết hạn/sai issuer bị cả hai loại như nhau. Bộ ca khóa của
`GatewayIdentityCrossCheckTests` được tách ra một helper dùng chung (`JwtKeyCorpus`) để **cả ba** dùng cùng dữ liệu (sửa một file hiện có trong IntegrationTests — nằm trong phạm vi cho phép). Gateway ≡ Notification suy ra qua Identity.

### 4.4 Phản hồi lỗi xác thực / thống nhất

| Tình huống | Mã | Ghi chú |
|---|---|---|
| Thiếu / sai / hết hạn / sai chữ ký / sai issuer, audience / `alg` lạ / sai hình dạng claim | **401** `unauthorized` + `WWW-Authenticate: Bearer` | Cùng một thân cho mọi lý do (lý do chỉ ở log nội bộ, không bao giờ token) |
| Nhiều header `Authorization`, scheme khác `Bearer`, token rỗng | 401 | |
| `id` không tồn tại **hoặc** thuộc người khác **hoặc** không phải Guid | **404** `notification-not-found`, **thân y hệt** | Một câu `WHERE id=@id AND user_id=@u` cho cả hai ca nên không có nhánh dò. Chọn 404 thay 403 vì 403 xác nhận "id này có thật" |
| Không có quyền theo vai trò | (không xảy ra) | |

Chưa kiểm chứng: **thời gian** phản hồi 404 của id lạ vs id người khác — cùng một câu SQL nên kỳ vọng như nhau, đo ở Bước 3 (số đo cục bộ, không phải chứng minh; như mục "thời gian phản hồi email" của Identity). Id sinh bằng `Guid.NewGuid()` (không đoán được).

### 4.5 Giới hạn `token_version` (như gateway-design §3) và mức chấp nhận đề xuất

Notification **không có** `token_version` / `active` của Identity (không có DB đó; Identity và Contracts đóng băng nên không thêm endpoint hay event). Hệ quả: token đã bị thu hồi (đổi mật khẩu, đổi vai trò, vô hiệu hóa,
phát hiện dùng lại refresh token) vẫn **đọc và đánh dấu đã đọc thông báo CỦA CHÍNH NGƯỜI ĐÓ** tới khi hết hạn: **tối đa 15 phút 30 giây** (900 s + 30 s skew). Vẫn qua được Gateway lẫn Notification.

| Khả năng của kẻ giữ token bị thu hồi | Mức độ |
|---|---|
| Đọc thông báo của chính tài khoản đó (nội dung: cảnh báo môi trường công khai + **vùng nào tài khoản theo dõi**) | Thấp. Dữ liệu môi trường vốn công khai; chỉ lộ thêm "tài khoản này theo dõi vùng nào" |
| Đánh dấu đã đọc (che huy hiệu của người thật) | Rất thấp; không xóa, không sửa nội dung, người thật vẫn thấy trong danh sách |
| Đọc thông báo của người khác, ghi vào dữ liệu khác | **Không** (cấu trúc, §5.5) |
| Mọi thứ cần Identity (đổi mật khẩu, subscription, API key) | **Không** — Identity vẫn kiểm `tv` ở mọi `/me/*` |

| Phương án | Đánh đổi |
|---|---|
| **A. Chấp nhận + ghi tài liệu + test chứng minh phạm vi (đề xuất, câu 16)** | Không thêm phụ thuộc; cửa sổ ≤ 15′30″ chỉ ảnh hưởng thông báo của chính chủ token |
| B. Notification gọi Identity introspect token | Cần endpoint mới ở Identity (**cấm sửa**) + phụ thuộc runtime Notification → Identity |
| C. Event `UserSessionRevoked` | Cần sửa Contracts + Identity (**cấm**) |
| D. Dùng cờ `Active` đã có trong `UserSubscriptionsSnapshot`: lưu `active` theo user ở `subscription_sync_state`, API từ chối user đã `Active=false` | Làm được trong phạm vi hiện tại, thu hẹp cửa sổ cho ca **vô hiệu hóa** xuống ~5 s; **không** phủ đổi mật khẩu / đổi vai trò / reuse refresh; thêm một lần đọc PK mỗi request và một cột. Để Phase sau nếu cần |

## 5. Chuyển Notification sang host có HTTP (câu hỏi 11, 12, 13)

### 5.1 Thay đổi host

- `Microsoft.NET.Sdk.Worker` → **`Microsoft.NET.Sdk.Web`** (như Identity / Environmental / Gateway; **không** thêm package nào vì ASP.NET shared framework đã vào qua Common). `Host.CreateApplicationBuilder` → `WebApplication.CreateBuilder`;
  `host.RunAsync()` → `app.Run()`. Giữ nguyên: MassTransit (3 consumer, 2 endpoint), `RetrySweeperService`, validator options, khối bootstrap / seed / retire **trước** `Run` (nên schema có trước khi bus nhận message),
  thứ tự đăng ký. **Tên project / assembly giữ `EnviroWatch.Notification.Worker`** (đổi tên kéo theo sln, Dockerfile, IntegrationTests, CLAUDE.md; "Worker" nay chỉ là tên lịch sử) — câu 13.
- Làm thành **commit riêng, hành vi-bảo toàn** (chưa có endpoint, chưa JWT): 217 test hiện có phải xanh nguyên vẹn và container phải bind lại đúng queue trước khi thêm API.
- Serilog: overload `WebApplicationBuilder` của Common gán `Log.Logger` tĩnh (khác overload `HostApplicationBuilder`). Test nào đếm log phải chạy trong **collection không song song** (đã biết ở Gateway). Kiểm lại `LogLeakTests` / `CapturingLoggerProvider` sau đổi.
- **Chưa kiểm chứng:** `WebApplicationFactory` dừng entry point ngay sau `Build()` (Gateway ghi nhận như vậy), nghĩa là khối bootstrap / seed sau `Build()` KHÔNG chạy trong test host — test API gọi bootstrapper tường minh trên `notification_test_<guid>`, và cần một test tiến trình thật để chứng minh khối đó vẫn chạy trong production.

### 5.2 Pipeline (thứ tự là một phần của thiết kế bảo mật)

`ExceptionHandler (Common)` → `ResponseHeaders (nosniff; no-store cho /api)` → `Routing` → `Authentication` → `Authorization` → endpoints. `/health` và `/` ẩn danh (ngoài group). **Cả group `/api/v1` gọi `.RequireAuthorization()` ngay trên group**,
nên endpoint thêm sau mặc định cần đăng nhập (có test "mọi endpoint dưới `/api/v1` không token → 401" duyệt qua `EndpointDataSource`, không liệt kê tay).

### 5.3 Cổng, health, giới hạn

- Container nghe `http://+:8080` (`ASPNETCORE_URLS`). **Cổng host: đề xuất publish `5003`** (`NOTIFICATION_API_PORT`, như 5001 / 5002) — câu 11. Đánh đổi: thêm một đường đi vòng Gateway ở dev (bỏ qua rate limit / CORS / allowlist; **không** bỏ qua JWT vì Notification tự kiểm;
  cùng giới hạn đã ghi cho 5001 / 5002). Lợi: kiểm riêng JWT của Notification ở Bước 3 bằng curl thẳng, đúng khuôn các service trước, không cần kéo image công cụ. Thay thế: không publish (bề mặt nhỏ hơn) — Bước 3 khi đó chỉ kiểm qua Gateway
  và bằng `docker exec`; production **phải** bỏ publish cổng service dù chọn gì.
- `/health`: liveness (Common), **không** phản ánh bus / DB (nhất quán Identity, đã ghi trong giới hạn đã biết). Compose không có `healthcheck` cho service .NET (image `aspnet` không có curl) — như các service khác.
- Kestrel: `AddServerHeader=false`; `MaxRequestBodySize = 4 KB` (thân lớn nhất là `{"upTo":"<guid>"}`); `MaxRequestLineSize` mặc định (cursor ≤ 100 ký tự); `RequestHeadersTimeout` mặc định.
- Truy vấn API đặt `CommandTimeout = 5 s` (consumer dùng chung `NpgsqlDataSource`; API không được giữ kết nối lâu).
- Header phản hồi của service: `X-Content-Type-Options: nosniff`, `Cache-Control: no-store` + `Pragma: no-cache` cho mọi phản hồi dưới `/api` (dữ liệu cá nhân); phần còn lại (`Referrer-Policy`, `X-Frame-Options`, CSP) do Gateway đặt như hiện nay.
- Không CORS ở service (trình duyệt đi qua Gateway).
- Rate limit: **ở Gateway**, policy `account` (120 / phút / `sub`) — câu 10 hỏi có cần policy riêng cho huy hiệu thăm dò. Một tab thăm dò 30 s ≈ 2 yêu cầu / phút; ngân sách `account` chung với `/me/*` đủ cho vài tab. Service không có limiter (truy vấn rẻ, trang ≤ 50, đã có index).
- Log: **không** ghi query string, cursor, token, thân, `Authorization`; `Microsoft` ≥ Warning (đã có trong `appsettings.json`) nên không có dòng truy cập mặc định của ASP.NET; service **không** thêm access log (Gateway đã có một dòng mỗi request: route, mã, danh tính). Chỉ ghi: Warning khi
  bỏ qua payload hỏng / region lạ (không nội dung), Information khi API tắt vì thiếu khóa. Có `LeakTests` (§8).

### 5.4 Cấu trúc code dự kiến (4 tầng, khuôn Environmental / Identity)

```
Domain/Inbox/     InboxCursor, InboxItem (+mapper whitelist), InboxPage, IInboxStore, InboxService, InMemory/InMemoryInboxStore   # thuần
Data/             PostgresInboxStore (Npgsql trực tiếp), NotificationDbBootstrapper (+2 index)
Hosting/          InboxEndpoints, ProblemResults, ResponseModels, CurrentUser, NoStoreHeaders
Hosting/Security/ JwtSetup (tham số kiểm), JwtSigningKey, JwtClaims
JwtOptions.cs     JwtOptions + JwtOptionsValidator + JwtSigningKeyRules   # bản sao có test đối chiếu
```

`IInboxStore` **tách khỏi** `INotificationStore` (đường gửi mail) để không động tới 217 test hiện có và để chặn lẫn lộn trách nhiệm. Mọi phương thức của `IInboxStore` nhận `Guid userId` ở tham số đầu và là thứ duy nhất đưa vào `WHERE user_id = @user`.

### 5.5 IDOR bằng cấu trúc

1. `userId` chỉ đến từ claim `sub` của principal đã xác thực (`CurrentUser`); **không** có route / query / thân nào có `userId` (DTO thân không có trường đó; trường lạ bị bỏ qua và có test gửi `userId` của người khác ở route, query và thân).
2. Mọi câu SQL có `user_id = @user` (không có "bỏ điều kiện khi admin").
3. `id` / `upTo` của người khác cho cùng 404 như id không tồn tại.
4. Test cấu trúc: duyệt `IInboxStore` bằng reflection → mọi phương thức có `Guid userId` đứng đầu; duyệt `EndpointDataSource` → mọi endpoint `/api/v1` có `IAuthorizeData`.
5. Thử đột biến bỏ `user_id=@user` ở từng câu SQL → test IDOR phải đỏ (§8).

## 6. Gateway (câu hỏi 1, 10, 17)

### 6.1 Route mới (đúng khuôn route Identity: `Methods` cố định, `PathPattern` vào `/api/v1/`, `AuthorizationPolicy`, `RateLimiterPolicy` tường minh)

| Route YARP | Method | `Match.Path` | `PathPattern` | Xác thực | Hạn mức |
|---|---|---|---|---|---|
| `notif-list` | GET | `/api/notifications` | `/api/v1/notifications` (giữ query) | `gateway-user` | `account` |
| `notif-unread-count` | GET | `/api/notifications/unread-count` | `/api/v1/notifications/unread-count` | `gateway-user` | `account` |
| `notif-read` | POST | `/api/notifications/{id}/read` | `/api/v1/notifications/{id}/read` | `gateway-user` | `account` |
| `notif-read-all` | POST | `/api/notifications/read-all` | `/api/v1/notifications/read-all` | `gateway-user` | `account` |

**Tổng 21 → 25 route.** `read-all` (literal) và `{id}/read` (hai đoạn) không giao nhau. Không route nào nhận `X-Api-Key` (không có metadata `Gateway.ApiKey` → 401 `credential-not-accepted`, không gọi introspect) và không route nào bỏ qua `Authorization`.
Đường / method khác dưới `/api/notifications/**` (kể cả `/health`, `/internal/...`, `DELETE`) → cùng 404 allowlist.
Cluster mới `notification-cluster` → `http://notification-worker:8080/`, `ActivityTimeout` 10 s (dev: `appsettings.Development.json` thêm `localhost:5003`). CORS **không đổi** (đã có `POST`, `Authorization`, `Content-Type`).
`depends_on` của gateway thêm `notification-worker: service_started`.

### 6.2 `Authorization` chuyển tiếp cho cluster này — thay đổi có chủ đích ở `ProxyTransforms`

Hiện: `if (clusterId != IdentityCluster) headers.Authorization = null`. Đổi thành: **chỉ xóa khi cluster không tự kiểm JWT**; chuyển tiếp cho `identity-cluster` và `notification-cluster` (Notification tự kiểm lại, không tin Gateway — cổng 5003 publish ở dev).
Các header `X-User-*`, `X-Internal-*`... vẫn bị xóa nên Notification không có header danh tính nào để tin dù muốn.

### 6.3 Bất biến `RouteTableValidator` — **yếu đi, phải nói thẳng**

Bất biến cũ (design §3): "route cần đăng nhập ⇒ `identity-cluster`, nơi DUY NHẤT kiểm `token_version`". Notification **không** kiểm `token_version` (§4.5), nên bất biến cũ không còn đúng với lý do ban đầu của nó. Đề xuất thiết kế lại:

> **Route cần đăng nhập ⇒ cluster thuộc tập `SelfAuthenticatingClusters` = {`identity-cluster`, `notification-cluster`}** — cluster mà service **tự kiểm JWT** (cùng tham số, có test đối chiếu) và không tin header danh tính. Gateway không bao giờ là lớp kiểm duy nhất.

Điều bất biến này **còn** đảm bảo: đích có tự kiểm chữ ký, issuer, audience, hạn → route cần đăng nhập không bao giờ trỏ vào Environmental (công khai, xóa `Authorization`) hay service chỉ tin Gateway.
Điều nó **không** còn đảm bảo: thu hồi tức thì (`tv`); với `notif-*` cửa sổ là ≤ 15′30″ (§4.5). Bảng trong gateway-design §3 thêm 4 dòng N1–N4 "Không ai kiểm `tv`".
`SelfAuthenticatingClusters` là **hằng trong mã** (`RouteFacts`), không phải metadata cấu hình: thêm cluster vào tập đòi sửa mã + test (nếu để cấu hình thì ai sửa `appsettings.json` cũng làm yếu bất biến). Thay thế: cờ trong `Clusters:*:Metadata` — linh hoạt hơn nhưng đúng loại "thêm do quên" mà allowlist sinh ra để chặn.

### 6.4 Thay đổi test Gateway

`RouteTableTests`: `Assert.Equal(21, ...)` → 25; `Every_route_that_needs_a_login_targets_identity` → "mọi route cần đăng nhập trỏ tới cluster trong `SelfAuthenticatingClusters`" **và** khẳng định chính xác tập route nào thuộc cluster nào (identity ↔ `id-*`, notification ↔ `notif-*`); ca `BrokenRoutes`
(`gateway-user` trên `env-regions`) vẫn phải làm khởi động từ chối với thông điệp mới; thêm ca "route `gateway-user` trỏ tới cluster lạ" từ chối. `AuthorizationMatrixTests`: 4 route × {ẩn danh → 401, token sai / hết hạn → 401, user / developer / admin → chuyển tiếp, API key → 401 không introspect, method sai → 404}.
`HeaderTests`: `Authorization` **tới** notification, **không** tới environmental; `X-User-*` vẫn bị xóa. `RateLimitTests`: `account` áp cho `notif-*`. `StubDestination` / `GatewayFactory`: thêm đích giả cho cluster mới. `ConfigurationTests`: cluster thiếu `ActivityTimeout` → từ chối.

## 7. Compose / `.env.example` (chỉ biến môi trường và cổng)

`notification-worker` thêm (không đụng cấu hình hiện có):

```yaml
ASPNETCORE_ENVIRONMENT: Production
ASPNETCORE_URLS: http://+:8080
Jwt__SigningKey: ${JWT_SIGNING_KEY:-}     # cùng biến Identity / Gateway; rỗng → API tắt, email vẫn chạy (§4.2)
Jwt__Issuer: ${JWT_ISSUER:-envirowatch}
Jwt__Audience: ${JWT_AUDIENCE:-envirowatch-clients}
ports:
  - "${NOTIFICATION_API_PORT:-5003}:8080"   # nếu duyệt publish (câu 11)
```

`gateway`: `depends_on` + `notification-worker`. `.env.example`: thêm `NOTIFICATION_API_PORT=5003` ở nhóm cổng host; chú thích nhóm JWT sửa thành "Identity, Gateway, Notification". **Không** có bí mật mới; `.env` thật không đụng (người dùng chưa đặt `NOTIFICATION_API_PORT` thì `:-5003` lo).
`appsettings.json` của Notification thêm `Jwt:Issuer`, `Jwt:Audience`, `Jwt:ClockSkew` (không bao giờ `SigningKey` — có test đọc file thật và đỏ nếu thấy khóa này, như Identity / Gateway). Không cấu hình mới khác. Không `docker compose config`, không recreate `postgres`.

## 8. Kế hoạch test (Bước 2) và kiểm container (Bước 3)

### 8.1 Package (xin duyệt — quy tắc 2; câu 12)

| Package | Version | Project | Dung lượng | Ghi chú |
|---|---|---|---|---|
| `Microsoft.AspNetCore.Authentication.JwtBearer` | **10.0.0** (đúng bản Gateway / Identity) | `Notification.Worker` | gói 254 KB (+ IdentityModel 8.0.1 ~4 MB giải nén) | **Đã có trong cache NuGet** (`~/.nuget/packages`): restore không cần tải. Thêm ~vài MB DLL vào image |
| `Microsoft.AspNetCore.Mvc.Testing` | **10.0.0** (đúng bản Environmental / Identity / Gateway tests) | `Notification.Worker.Tests` | gói 327 KB (+ `TestHost` 298 KB) | **Đã có trong cache** |

Không package nào khác. Không `dotnet-ef`, không công cụ cài vào hệ thống. Sau khi duyệt chạy `dotnet list package --vulnerable` cho cả hai project.

### 8.2 Bước 2 — test (ước lượng, chưa chạy; số thật báo lại)

| Nhóm | Nội dung chính | Ước lượng |
|---|---|---|
| Quy tắc khóa + options | rỗng → API tắt; placeholder / ngắn / không base64 / ít byte khác nhau / thiếu Issuer → từ chối; `appsettings.json` thật không có `SigningKey`; ClockSkew biên | ~30 |
| JWT (WAF, `TimeProvider` điều khiển) | hết hạn đúng biên skew, sai chữ ký, `alg=none`, HS384/512, RS256, sai issuer / audience, `typ` lạ, thiếu / sai `sub` / `role`, nhiều `Authorization`, scheme `Basic`, token rỗng, token Gateway-style có `tv` thừa; 401 cùng một thân, không `error_description` | ~35 |
| Endpoint (WAF + `InMemoryInboxStore`) | danh sách (thứ tự, `limit` biên 0/1/50/51, `cursor` hỏng, `unread`), `nextCursor`, đếm (trần 1000), N3 idempotent (`readAt` giữ lần đầu), N4 (`upTo` đúng / lạ / của người khác / thiếu; thông báo đến sau không bị đánh dấu), 404 thân giống nhau, whitelist khóa JSON, không rò id nội bộ / email, header `no-store` + `nosniff`, thân > 4 KB → 413, **mọi endpoint `/api/v1` không token → 401** (duyệt `EndpointDataSource`) | ~55 |
| IDOR | A không đọc / đánh dấu / đếm / `upTo` được dữ liệu của B; gửi `userId` giả ở route, query, thân bị bỏ qua; reflection `IInboxStore` | ~12 |
| Store trên Postgres thật (`notification_test_<guid>`, có `SchemaMarkers`) | bootstrapper ×3 (DB Phase 0, DB Phase 1, lặp); cột `read_at`; bỏ index cũ; keyset trên dữ liệu có `created_at` trùng, thêm dòng giữa các trang không trùng / sót; N3 / N4 nguyên tử khi đua; **EXPLAIN** trên 200 000 dòng (không Sort / Seq Scan); tương đương InMemory ↔ Postgres | ~25 |
| Tiến trình thật `EnviroWatch.Notification.Worker.dll` (DB + vhost RIÊNG hoặc đích không tồn tại) | khóa xấu → mã 1, đúng một `FTL`, giá trị 0 lần; khóa rỗng → chạy, API 404, một Warning, consumer bind queue; khối bootstrap / seed vẫn chạy trong production | ~8 |
| Rò rỉ log (`LeakTests`, collection không song song, có **đối chứng**) | Trace mọi category: 0 dòng chứa token, khóa ký, email đầy đủ, cursor, chuỗi đánh dấu trong query / thân | ~4 |
| Hành vi-bảo toàn sau đổi host | 217 test cũ xanh nguyên vẹn | 217 |
| IntegrationTests | `NotificationIdentityCrossCheckTests` + helper `JwtKeyCorpus` dùng chung với Gateway↔Identity (~60 ca theo corpus) | ~60 |
| Gateway | xem §6.4 | ~40 |

Test chạy host / tiến trình thật dùng **database và vhost riêng** hoặc đích không tồn tại (như `EnvironmentalApiFactory.UnreachableDatabase`): không bao giờ rơi về `appsettings.json` (sự cố N17).

### 8.3 Thử đột biến (sửa tạm → test phải ĐỎ → khôi phục → kiểm SHA-256 mọi file nguồn đã chạm)

Dự kiến **≥ 30** (mã xác thực / phân quyền, quy tắc 13). Tầng Notification: bỏ `user_id=@user` khỏi từng câu SQL (list, count, N3, N4 — 4 đột biến); lấy `userId` từ query thay vì claim; bỏ `AND read_at IS NULL` ở N3 (idempotency);
đổi `<=` thành `<` / `>=` ở N4; bỏ cận `upTo`; đổi `<` thành `<=` ở cursor và bỏ tie-break `id`; bỏ trần `limit`; `ValidAlgorithms` cho mọi thuật toán; `ValidateIssuer` / `ValidateAudience` / `RequireSignedTokens` = false; `LifetimeValidator` luôn đúng; skew 5 phút;
bỏ kiểm `sub` Guid / `role`; `OnChallenge` lộ lý do; bỏ `.RequireAuthorization()` trên group; khóa rỗng mà vẫn map endpoint; bỏ kiểm placeholder / byte tối thiểu; 404 của id người khác thành 403; response thêm `user_id`; bỏ `no-store`; bỏ index mới (EXPLAIN đỏ).
Tầng Gateway: policy `anonymous` trên `notif-*`; không chuyển `Authorization` cho notification; chuyển `Authorization` cho environmental; thêm `environmental-cluster` vào tập tự kiểm; method rộng hơn; sai `RateLimiterPolicy`; metadata API key trên `notif-*`.
Báo số đột biến, số đỏ, và đột biến sống (kèm lý do nếu tương đương).

### 8.4 Bước 3 — kiểm container (dừng sau MỖI giai đoạn; đo ổ C: trước / sau mỗi `build`, dừng nếu < 5 GB)

Dữ liệu thử chỉ `@test.invalid`, dọn bằng `DELETE` có điều kiện (in số dòng trước khi xóa, không `TRUNCATE`); mail thử trong MailHog xóa **theo ID**, không bao giờ xóa hàng loạt; bốn database về đúng baseline.

- **3a — khởi động.** Build + `up -d` chỉ `notification-worker` và `gateway` (không recreate `postgres`). Bootstrapper trên `notification_db` đã có bảng Phase 1: thêm 2 index, bỏ index cũ, restart ×2 ổn; queue `notification-alerts` và
  `notification-user-subscriptions` vẫn bind; `/health` 200 ở 5003 và Gateway; `.env`: chỉ kiểm `JWT_SIGNING_KEY` set / not-set. Khóa xấu / placeholder / rỗng bằng container tạm (`docker compose run --rm --no-deps -e ...`)
  trên **DB `notification_test_<guid>` và vhost `envirowatch-test-<guid>` riêng**: mã 1 + một `FTL`; rỗng → API 404 + consumer bind. Đếm rò rỉ log **trước** khi tạo lại container (bài học Gateway 3b).
- **3b — API thật, trực tiếp 5003 và qua Gateway 5000.** Đăng ký hai tài khoản A, B; đăng nhập; PUT subscription; tạo thông báo bằng `node tools/publish-event.mjs alert|composite` (**KHÔNG** `measurement`, bài học backlog);
  liệt kê, đếm, N3 (gọi 2 lần, `readAt` giữ nguyên), N4, IDOR hai chiều (404 thân giống id ngẫu nhiên), phân trang `limit=2` đi hết (không trùng / sót) trong lúc publish thêm, lỗi 400 / 401 / 413, route lạ, `X-Api-Key` → 401, token hết hạn bằng Identity tạm `Jwt__AccessTokenLifetime=00:01:00` (401 ở Gateway **và** ở 5003 ~ +90 s), token đã thu hồi (đổi mật khẩu) đọc được thông báo CỦA MÌNH tới hết hạn nhưng `/me` 401 (chứng minh §4.5). 
- **3c — kịch bản đầy đủ và số đo.** Đăng ký → đăng nhập → đăng ký Hà Nội → publish `alert` + `composite` → thông báo xuất hiện (cả khi mail `suppressed` do cooldown) → đọc → đếm → đọc tất cả; publish lại ×3 không thêm dòng; số đo độ trễ (≥ 100 mẫu mỗi endpoint, qua Gateway, trung vị / p95, ghi độ phân giải đo);
  `EXPLAIN` thật trên `notification_db` + trên DB test 200 000 dòng; đối chiếu `notifications.read_at` trong DB với phản hồi API; đếm rò rỉ log (khóa JWT, `INTERNAL_API_KEY`, token, email, cursor) **bên trong container**, chỉ in con số, có đối chứng; so baseline bốn database; ổ C: trước / sau.

## 9. Phạm vi từng tầng, thứ tự commit

| Tầng | Nội dung | Ghi chú |
|---|---|---|
| 1 — Notification | host Web, JWT, `IInboxStore` (+InMemory, +Postgres), 2 index, 4 endpoint, ProblemDetails, test | Không động `INotificationStore`, consumer, sweeper |
| 2 — Gateway | 4 route, cluster, `SelfAuthenticatingClusters`, `ProxyTransforms`, test | Không đụng Identity / Environmental route |
| 3 — Ghép | compose, `.env.example`, `NotificationIdentityCrossCheckTests` + `JwtKeyCorpus`, tài liệu, kiểm container | `CLAUDE.md` cập nhật ở commit **cuối, riêng** (đổi quyết định kiến trúc số 2 cho Notification, port map, số test, mục mới) |

Thứ tự commit (nhỏ, tách theo bước):

1. `docs(notification-api): thiet ke Buoc 1` ← **commit này, rồi DỪNG chờ duyệt**
2. `chore(notification): doi SDK sang Web + JwtBearer 10.0.0 (+ Mvc.Testing cho test)` — sau khi duyệt package
3. `refactor(notification): chuyen host sang WebApplication, giu nguyen hanh vi (217 test xanh)`
4. `feat(notification): kiem JWT (khoa rong tat API, khoa yeu tu choi khoi dong) + test`
5. `feat(notification): IInboxStore + bootstrapper index + test Postgres/EXPLAIN`
6. `feat(notification): 4 endpoint doc thong bao + ProblemDetails + test IDOR`
7. `test(integration): doi chieu JWT Notification <-> Identity, tach JwtKeyCorpus dung chung`
8. `feat(gateway): 4 route notifications, notification-cluster, SelfAuthenticatingClusters + test`
9. `chore(compose): bien moi truong + cong cho Notification API`
10. `docs(notification-api): ket qua Buoc 2` → DỪNG → Bước 3a / 3b / 3c (mỗi giai đoạn DỪNG, ghi kết quả) → `docs: CLAUDE.md` (commit riêng).

## 10. Câu hỏi mở (đánh số, mỗi câu có đề xuất mặc định)

1. **Tiền tố công khai.** `/api/notifications/...` (mặc định) hay `/api/identity`-kiểu `/api/notification`? **Mặc định: `/api/notifications`** (danh từ số nhiều, khớp `/api/environmental` về tên dịch vụ ngắn gọn).
2. **Phân trang.** Con trỏ keyset (mặc định) hay `page` + `pageSize`? **Mặc định: keyset**, `limit` mặc định 20 tối đa 50, ngoài khoảng → 400.
3. **Bộ lọc.** Chỉ `unread`; không lọc vùng / mức; không `GET /{id}`? **Mặc định: chỉ `unread`.**
4. **N4 `read-all`.** Bắt buộc `upTo` = id thông báo của người gọi (mặc định) hay mốc thời gian RFC 3339, hay cho gọi không giới hạn? **Mặc định: `upTo` = id, không có chế độ không giới hạn.**
5. **Trả về của N3.** 200 + thông báo (mặc định) hay 204? **Mặc định: 200 + thông báo.**
6. **Đếm chưa đọc.** Trần 1000 + cờ `capped` (mặc định) hay đếm chính xác không giới hạn? **Mặc định: trần 1000.**
7. **Nội dung trả về.** Có trả cả `title` và `body` đã render lẫn các trường có cấu trúc (mặc định) hay chỉ cấu trúc? **Mặc định: trả cả hai** (client không cần Vue vẫn đọc được; ~400 B / dòng).
8. **Danh tính vùng / luật trong phản hồi.** `region{slug,name,country}` không Guid, `rule{id,code,name}` (mặc định)? **Mặc định: như §2.**
9. **Lịch sử vùng đã hủy đăng ký.** Người dùng hủy đăng ký một vùng vẫn thấy thông báo cũ của vùng đó (mặc định) hay ẩn? **Mặc định: vẫn thấy** (là lịch sử của chính họ; ẩn cần join `subscriptions` và đoán ý định).
10. **Rate limit.** Dùng policy `account` chung (mặc định) hay thêm policy riêng cho thăm dò huy hiệu? **Mặc định: `account`; xem lại nếu đo thấy tab thăm dò ăn ngân sách.**
11. **Cổng host.** Publish `5003` qua `NOTIFICATION_API_PORT` (mặc định) hay không publish? **Mặc định: publish 5003** (kiểm JWT riêng của Notification bằng curl thẳng; ghi thêm vào "đi vòng ở dev").
12. **Package và SDK.** Duyệt `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.0 (Notification) và `Microsoft.AspNetCore.Mvc.Testing` 10.0.0 (test), đổi SDK sang `Microsoft.NET.Sdk.Web`? **Mặc định: duyệt** (cả hai đã có trong cache NuGet, cùng version các project khác). *Chờ đồng ý trước khi thêm (quy tắc 2).*
13. **Tên project.** Giữ `EnviroWatch.Notification.Worker` (mặc định) hay đổi thành `...Notification.Api` / `Service`? **Mặc định: giữ** (đổi tên = diff lớn, rủi ro, không đổi hành vi).
14. **Đồng bộ ba bản JWT.** Sao chép + test đối chiếu chung (mặc định) hay chuyển lên Common (bị chặn bởi ràng buộc không sửa Identity)? **Mặc định: sao chép + `JwtKeyCorpus` dùng chung.**
15. **Khóa JWT rỗng / yếu.** Rỗng → API tắt, email vẫn chạy; yếu / placeholder → từ chối khởi động (mặc định) hay yếu cũng chỉ tắt API? **Mặc định: như yêu cầu của anh/chị (rỗng tắt API, yếu từ chối).**
16. **Mức chấp nhận `token_version`.** Chấp nhận cửa sổ ≤ 15′30″ cho thông báo của chính chủ token (mặc định) hay làm phương án D (cờ `Active` từ snapshot) ngay? **Mặc định: chấp nhận, ghi tài liệu + test; D để Phase sau.**
17. **Bất biến Gateway.** `SelfAuthenticatingClusters` là hằng trong mã {identity, notification} (mặc định) hay metadata cấu hình? **Mặc định: hằng trong mã.**
18. **Index.** Thêm 2 index keyset và `DROP INDEX IF EXISTS ix_notifications_user_unread` (mặc định) hay giữ index cũ? **Mặc định: thêm 2, bỏ cũ.** Và `ADD COLUMN IF NOT EXISTS read_at` làm đai an toàn? **Mặc định: không** (cột đã có; có test thay thế).
19. **Retention.** Chỉ thiết kế (mặc định: đã đọc > 90 ngày, tất cả > 180 ngày, xóa theo lô, `notification_deliveries` xóa theo qua cascade), code ở Phase sau? **Mặc định: chỉ thiết kế, không code ở bước này.**
20. **Thứ tự `created_at`.** Sắp theo thời điểm ĐẾN (`created_at`, mặc định) hay theo `alert_since`? **Mặc định: `created_at`** (huy hiệu / "mới nhất" theo lúc nhận; `since` vẫn trả để hiển thị).

## 11. Giới hạn đã biết và điều chưa kiểm chứng

**Giới hạn (sẽ còn sau khi làm xong):**
- **`token_version`:** token đã thu hồi đọc / đánh dấu đã đọc thông báo của chính chủ ≤ 15′30″ (§4.5). Bất biến Gateway "route đăng nhập ⇒ Identity" nay chỉ còn "route đăng nhập ⇒ service tự kiểm JWT" (§6.3).
- **Khóa JWT yếu làm chết cả đường email** (§4.2): hệ quả của lựa chọn "từ chối khởi động"; nhẹ hơn vì Identity / Gateway cũng sẽ không chạy.
- **Đi vòng Gateway ở dev:** cổng 5003 (nếu publish) bỏ qua rate limit / CORS / allowlist; JWT vẫn bị kiểm. Production: chỉ publish Gateway.
- **HS256 khóa chung:** Notification giữ khóa có thể **phát hành** token (thêm một nơi lộ khóa ký, cùng giới hạn Gateway / Identity). Hướng nâng cấp RS256.
- **Nhất quán sau:** thông báo chỉ xuất hiện sau khi consumer xử lý (có thể trễ khi backlog); chỉ cho người đang đăng ký tại lúc xử lý, không bù lịch sử; đổi subscription có hiệu lực sau ~5 s (subscription-sync).
- **`created_at` là thời điểm đến**, không phải thời điểm cảnh báo; đồng hồ nhảy lùi có thể làm một dòng mới xếp dưới con trỏ hiện tại (không hiện ở trang đã tải). Rất hiếm; chấp nhận.
- **Không retention ở bước này:** bảng tăng ~13–16 MB / ngày ở quy mô giả định (§3.3, chưa đo); `notification_deliveries.recipient` giữ email như cũ.
- **Con trỏ không ký:** chỉ mang vị trí (an toàn nhờ `user_id` trong `WHERE`), nhưng client giả được vị trí tùy ý của chính mình.
- **Không đẩy (push):** Vue phải thăm dò `unread-count`.
- **Vue chưa tồn tại:** hình dạng phản hồi chưa được kiểm bằng client thật; có thể chỉnh trước khi Vue dùng.
- **`/health` không phản ánh bus / DB** (như Identity).
- Test log phải chạy collection không song song vì `Log.Logger` tĩnh (như Gateway).

**Chưa kiểm chứng (sẽ kiểm ở Bước 2 / 3 và báo lại, kể cả khi kết quả trái dự đoán):**
- Kế hoạch EXPLAIN (§3.2) trên dữ liệu thật: bảng đang 0 dòng nên **chưa có** số đo; kích thước dòng 1,3–1,8 KB và 13–16 MB / ngày là ước lượng thô.
- `WebApplicationFactory` có chạy khối bootstrap sau `Build()` hay không (§5.1) — dự đoán: không.
- Chuyển Generic Host → `WebApplication` không làm đổi thứ tự khởi động / tắt của MassTransit, sweeper, bootstrap (cần 217 test + kiểm container).
- Thời gian 404 id lạ vs id người khác không phân biệt được ở mức đo cục bộ (§4.4).
- Dung lượng ổ C: sau hai lần build image (notification-worker, gateway): còn 6,5 GB, ngưỡng dừng 5 GB; chưa biết mức tiêu thụ.
- `ForwarderRequestConfig` / YARP: `POST` có thân JSON nhỏ qua cluster mới đi đúng (đã đúng với Identity, nhưng chưa thử với cluster này).
- Hành vi trình duyệt (CORS cho `POST` + `Authorization` tới `/api/notifications/*`) — config không đổi nên kỳ vọng như Identity, chưa thử với Vue.

## 12. Quyết định đã chốt (chủ dự án duyệt 2026-11-08)

Cả 20 câu theo mặc định §10, kèm làm rõ:

| Câu | Làm rõ |
|---|---|
| 4 | `upTo` không thuộc người gọi hoặc không tồn tại → 404, thân giống hệt nhau |
| 10 | Dùng policy `account`; đo ở Bước 3c xem tab thăm dò có ăn ngân sách không |
| 11 | Publish 5003 qua `NOTIFICATION_API_PORT`, theo đúng quy ước bind của các cổng khác |
| 12 | Được thêm `Microsoft.AspNetCore.Authentication.JwtBearer` 10.0.0 (Notification), `Microsoft.AspNetCore.Mvc.Testing` 10.0.0 (chỉ project test), đổi SDK sang Web |
| 16 | Chấp nhận giới hạn `token_version`; ghi tài liệu + có test chứng minh |
| 19 | Retention chỉ thiết kế, không viết code |

## 13. Kết quả Bước 2 (2026-11-08)

Commit theo thứ tự §9: `09d4347` (SDK + package), `137ac8c` (host), `6cdbcb4` (JWT), `aa05eb2` (store + index), `eea579a` (endpoint), `04cd0da` (đối chiếu JWT), `0fac5ed` (Gateway), `7493dbd` (compose), và commit tài liệu này. Chưa chạy container dịch vụ nào (Bước 3).

### 13.1 Số test (toàn solution chạy một lượt, tất cả xanh)

| Project | Baseline | Sau Bước 2 | Thêm |
|---|---|---|---|
| `EnviroWatch.Notification.Worker.Tests` | 217 | **474** | +257 |
| `EnviroWatch.Gateway.Tests` | 283 | **321** | +38 |
| `EnviroWatch.IntegrationTests` | 154 | **190** | +36 |
| `EnviroWatch.Identity.Api.Tests` | 389 | 389 | 0 |
| `EnviroWatch.Environmental.Api.Tests` | 226 | 226 | 0 |
| `EnviroWatch.Alert.Worker.Tests` | 68 | 68 | 0 |
| `EnviroWatch.Ingestion.Worker.Tests` | 106 | 106 | 0 |
| **Tổng** | 1443 | **1774** | +331 |

Commit 3 (đổi host): 217 test cũ xanh nguyên vẹn, không sửa test nào. `dotnet list package --vulnerable --include-transitive`: Notification.Worker và Notification.Worker.Tests sạch. Sau khi chạy: không còn database `%_test_%`, vhost chỉ còn `/`, `notification_db` không đổi (0 thông báo, 3 dòng subscription, 4 index như cũ — bootstrapper mới chưa chạy trên DB này).

`EnviroWatch.Notification.Worker.Tests` nay cần cả `rabbitmq` (2 test tiến trình thật, vhost riêng), ngoài `postgres`.

### 13.2 Thử đột biến

**64 đột biến, 63 bị bắt, 1 sống (tương đương).** Sửa tạm, build + test, khôi phục; SHA-256 mọi file nguồn đã chạm khớp sau khi chạy.

| Nhóm | Số | Nội dung |
|---|---|---|
| IDOR, danh tính | 6 | bỏ `user_id = @user` ở từng câu SQL (list, count, mark read, anchor, UPDATE), lấy user từ query |
| Đánh dấu đã đọc, phân trang | 12 | bỏ `COALESCE`, `<=` → `<` / `>=`, bỏ cận `upTo`, cursor `<=`, bỏ tie-break, trần `limit`, `limit=0`, bỏ lọc chưa đọc, `nextCursor` sai dòng, trần đếm, dạng chuẩn cursor |
| Tham số JWT | 13 | thêm HS512, issuer, audience, `RequireSignedTokens`, hạn luôn đúng, skew 5 phút, không đòi `exp` (2 biến thể), `sub` rỗng, `role`, hình dạng claim, lộ lý do, `typ` |
| Bảo vệ endpoint, khóa | 8 | bỏ `RequireAuthorization`, khóa rỗng vẫn map, khóa rỗng vẫn cấu hình JwtBearer, placeholder, 16 byte, số byte khác nhau, validator bỏ qua khóa yếu, issuer rỗng |
| Phản hồi | 10 | 404 → 403, 400 thay 404, lộ user id, `no-store`, `nosniff`, cả hai lớp giới hạn thân, không làm sạch advice, whitelist comparator / metric, trần 8 điều kiện |
| Schema (EXPLAIN) | 3 | bỏ từng index keyset, không bỏ index cũ |
| Gateway | 12 | không chuyển / chuyển `Authorization` sai, thêm / bớt cluster trong tập, validator bỏ luật tự kiểm / luật `anonymous`, `anonymous` / API key / method / policy / `PathPattern` / cluster sai trong cấu hình |

**Đột biến sống J07** (`if (expires is null && false)`): **tương đương.** Khi `exp` thiếu, dòng tiếp theo gọi `expires.Value` và ném ngoại lệ, IdentityModel coi là token không hợp lệ: kết quả vẫn là từ chối, chỉ khác đường đi. Đối chứng J07b (`exp` thiếu → chấp nhận) bị bắt. Giữ `if (expires is null) return false` vì nó nói rõ ý và không dựa vào ngoại lệ.

### 13.3 EXPLAIN thực tế (200 000 dòng, `EXPLAIN (ANALYZE, BUFFERS)` trên đúng các câu SQL của `PostgresInboxStore`)

Database riêng: một người dùng nặng 100 000 dòng + 1000 người × 100 dòng, 30 % chưa đọc, nội dung do đường gửi mail render thật, sau `VACUUM ANALYZE`. Khớp dự đoán §3.2.

| Truy vấn | Kế hoạch thực tế | Dòng | Thực thi |
|---|---|---|---|
| list, trang đầu (người nặng) | `Index Scan using ix_notifications_user_created`, `Limit`, không Sort | 21 | 0,14 ms |
| list, sâu 90 000 dòng | Cùng index; `ROW(created_at,id) < ROW(...)` nằm trong `Index Cond` | 21 | 0,20 ms |
| list `unread=true` | `Index Scan using ix_notifications_user_unread_keyset` | 21 | 0,12 ms |
| list `unread=true`, sâu 25 000 dòng | Cùng index, con trỏ trong `Index Cond` | 21 | 0,19 ms |
| unread-count, người nặng (30 000 chưa đọc) | `Index Only Scan` trên index chưa đọc, `Limit` dừng ở 1001, `Heap Fetches: 3` | 1001 | 0,27 ms |
| unread-count, người thường | `Index Only Scan`, `Heap Fetches: 0` | 30 | 0,08 ms |
| mark read | `Index Scan using notifications_pkey`, `Filter: user_id` | 1 | 0,52 ms |
| read-all (1000 dòng) | Neo qua `notifications_pkey`; `Nested Loop` + `Index Scan` index chưa đọc, `ROW(...) <= ROW(...)` trong `Index Cond` | 1000 | 28,1 ms |

Thời gian là một lần đo cục bộ, cache đã ấm một phần: dùng để thấy hình dạng kế hoạch, không phải cam kết độ trễ.

**Kích thước thật** (thay ước lượng §3.3): bảng + TOAST 195 MB, index 52 MB, tổng 248 MB cho 200 000 dòng: trung bình dòng 1 006 B, **1,3 KB / dòng kể cả index** (nằm ở đầu dưới của khoảng 1,3–1,8 KB). Ở quy mô giả định 9 000 dòng / ngày: ≈ 12 MB / ngày ≈ 4,3 GB / năm.

### 13.4 "Chưa kiểm chứng" ở §11

| Mục | Kết quả |
|---|---|
| Kế hoạch EXPLAIN, kích thước dòng | **Đã rõ** (§13.3) |
| `WebApplicationFactory` có chạy khối bootstrap sau `Build()` | **Đã rõ: CÓ** (dự đoán trong design là sai). Test `Bootstrap_block_after_Build_runs_...` ghi lại. Vì vậy factory bắt buộc trỏ database test, thay cả `NpgsqlDataSource` và `DbContext`: chuỗi kết nối đọc trước `Build()` nên `UseSetting` không ghi đè được. Thứ tự bootstrap ở production không đổi |
| Đổi host có đổi thứ tự khởi động / tắt | **Rõ ở mức đăng ký và tiến trình thật:** sweeper đăng ký trước bus, Kestrel cuối cùng (test); tiến trình thật chạy bootstrap, bind đủ 2 queue trên vhost riêng. **Chưa kiểm trong container** (3a) |
| Thời gian 404 id lạ vs id người khác | **Chưa đo** (3b). Cùng một câu SQL, thân giống từng byte (có test) |
| Dung lượng ổ C: sau hai lần build image | **Chưa biết.** Hiện còn **5,7 GB** (đầu bước 6,5 GB; phần lớn do volume Docker lớn lên khi tạo 200 000 dòng và WAL). Chỉ còn 0,7 GB trên ngưỡng dừng 5 GB, Bước 3a có thể chạm ngưỡng |
| `POST` có thân JSON qua cluster mới | Có test với đích giả; **chưa thử với service thật** (3b) |
| CORS trình duyệt | **Chưa thử** với Vue; cấu hình không đổi |

### 13.5 Điểm lệch so với thiết kế

1. **`AddAuthentication` luôn được đăng ký** (§4.2 viết "không `AddAuthentication`"). Chuỗi khóa phải đọc sau `Build()` mới thấy cấu hình cuối cùng. `WebApplication` tự chèn `UseAuthentication` khi có scheme, nên khi khóa rỗng phần cấu hình JwtBearer bỏ qua khóa. Test đã bắt đúng lỗi này (`/health` ném `IDX10703` khi khóa rỗng) trước khi sửa. Hành vi quan sát được đúng như thiết kế: API 404, `/health` 200, consumer chạy.
2. **N3 dùng `read_at = COALESCE(read_at, @now)`**, không dùng `AND read_at IS NULL` + CTE (§1.3). CTE đọc theo ảnh chụp đầu câu lệnh, nên hai lần gọi song song có thể trả `readAt: null`; `COALESCE` đọc bản mới nhất sau khi chờ khóa dòng (test 20 lần song song).
3. **`name` và `unit` của điều kiện lấy từ `MetricDisplay`**, không từ `payload` (§2): cùng nguyên tắc "tên từ bảng tin cậy". Từ `payload` chỉ lấy `metric`, `value`, `threshold`, `comparator`, `advice`.
4. **Thêm khóa cấu hình `RabbitMq:VirtualHost`** (mặc định `/`, không đặt ở compose): cần để test tiến trình thật chạy trên vhost riêng.
5. **`sub` là Guid rỗng bị từ chối** ở Notification; chặt hơn Gateway (chỉ đòi parse được). Identity không bao giờ phát `sub` rỗng nên không có khác biệt thực tế.
6. **Advice dài có thể 501 ký tự** (500 + dấu `…` của `TextSanitizer` có sẵn).
7. `docs/gateway-design.md` (§1, §3, §6.1) cập nhật ngay ở commit Gateway.

**Ghi nhận thêm:** gọi thẳng cổng 5003 (không qua Gateway), đường lạ dưới `/api/v1` và method sai nhận 404 / 405 rỗng của framework, không phải ProblemDetails; qua Gateway các ca này là 404 allowlist. Sau khi từ chối thân quá lớn, Kestrel đóng kết nối, nên client phải mở kết nối mới cho request sau.

**Hạ tầng dùng trong Bước 2:** `postgres` đang chạy sẵn; khởi động lại container `rabbitmq` đã dừng để chạy test vhost riêng, và dừng lại sau khi xong. Không build image, không chạy container dịch vụ, không đụng `.env`.

## 14. Kết quả Bước 3a (container thật, 2026-11-08)

Chỉ build + `up -d --no-deps` `notification-worker` và `gateway`. `postgres` **không** bị recreate (`Up 25 hours` trước và sau). `rabbitmq` khởi động bằng `docker start` (container đã có). Identity, Environmental, Alert, Ingestion, MailHog vẫn dừng.

### 14.1 Baseline trước khi làm

| Hạng mục | Giá trị |
|---|---|
| Container | Chạy: `postgres`. Dừng: `gateway`, `notification-worker`, `identity-api`, `environmental-api`, `ingestion-worker`, `alert-worker`, `rabbitmq`, `mailhog` |
| `identity_db` | 6 bảng, đều 0 dòng |
| `environmental_db` | `readings` 3276 dòng; `SchemaMarkers` 0 |
| `alert_db` | `active_alerts` 3, `alert_events` 3, `region_readings` 364; `SchemaMarkers` 0 |
| `notification_db` | `subscriptions` 3 (seed, đã tắt); `notifications`, `notification_deliveries`, `subscription_sync_state`, `SchemaMarkers` 0 |
| Queue trên `/` | `notification-alerts` 0, `notification-user-subscriptions` 0, `alert-measurement-recorded` 0, `environmental-measurement-recorded` 0, `notification-alerts_error` **1** (message cũ, không đụng) |
| Index `notifications` | `ix_notifications_subscription_rule`, `ix_notifications_user_unread`, `notifications_pkey`, `ux_notifications_alert_user` |
| `docker system df` trước build | Images 1,944 GB; Containers 110,6 kB; Volumes 292,2 MB; Build Cache 6,012 GB (có thể thu hồi 5,337 GB) |

Số test (chạy lại toàn solution, tất cả xanh): Notification **474**, Gateway **321**, IntegrationTests **190**, Identity **389**, Environmental **226**, Alert **68**, Ingestion **106**.

`dotnet list package --vulnerable --include-transitive`: 15 project; 14 sạch; `EnviroWatch.IntegrationTests` còn `SSH.NET` 2023.0.0 mức High (GHSA-q939-rpr3-3284, qua Testcontainers, TODO đã biết trong `CLAUDE.md`, chỉ ở project test).

### 14.2 Khởi động, bootstrapper, queue

| Kiểm | Kết quả |
|---|---|
| Bootstrapper trên `notification_db` có bảng Phase 1 | `ix_notifications_user_created`, `ix_notifications_user_unread_keyset` **có**; `ix_notifications_user_unread` **đã bỏ** |
| Sau `up`, restart 1, restart 2 | Mỗi lần: `running`, `RestartCount=0`, `FTL=0`, `ERR=0`, index giữ nguyên, 1 consumer mỗi queue, `Bus started` tăng 1 → 2 → 3 |
| Queue trên vhost `/` (`RabbitMq:VirtualHost` không đặt) | `notification-alerts` ← `AlertTriggered`, `CompositeAlertTriggered`; `notification-user-subscriptions` ← `UserSubscriptionsSnapshot`; consumer đúng 2 queue này |
| `/health` | 200 ở 5003, 200 ở Gateway 5000 |
| `JWT_SIGNING_KEY` | **set** ở cả hai container (kiểm từ biến môi trường trong container, không đọc `.env`); `INTERNAL_API_KEY` **set** ở Gateway |
| API không token | 401 ở 5003 và qua Gateway; `/api/notifications/health` qua Gateway → 404 allowlist (đúng quyết định không mở health service) |

Log có 2 loại Warning mới, vô hại: `Storing keys in a directory '/root/.aspnet/DataProtection-Keys'` + `No XML encryptor configured` (ASP.NET Data Protection được đăng ký cùng xác thực; service không dùng cookie hay dữ liệu bảo vệ), và `Overriding HTTP_PORTS` (do `ASPNETCORE_URLS`, như các service khác).

### 14.3 Khóa xấu / rỗng (container tạm, DB `notification_test_<guid>` + vhost `envirowatch-test-<guid>` riêng)

| Ca | Mã thoát | Dòng FTL | Giá trị khóa trong log | Stack trace |
|---|---|---|---|---|
| Placeholder `.env.example` | 1 | 1 | 0 | 0 |
| Placeholder cũ | 1 | 1 | 0 | 0 |
| 16 byte | 1 | 1 | 0 | 0 |
| Không phải base64 | 1 | 1 | 0 | 0 |
| Ít giá trị byte khác nhau | 1 | 1 | 0 | 0 |

FTL nêu đúng tên khóa + lý do. Năm ca từ chối trước khi chạm DB và broker (DB test 0 bảng, vhost test 0 queue sau cả năm ca).

**Khóa rỗng:** `/health` 200; `GET notifications`, `GET unread-count`, `POST read-all` → **404**; `/health` kèm Bearer rác → 200; `notification-alerts` và `notification-user-subscriptions` có **1 consumer trên vhost test**; đúng **1** Warning "Notification API disabled", `FTL=0`, `ERR=0`; bảng `notifications` được tạo trên DB test. Consumer trên `/` không đổi.

### 14.4 Rò rỉ log (đếm BÊN TRONG container, chỉ in số)

| Nơi chạy | Luồng | Khóa JWT | `INTERNAL_API_KEY` | Token | Cursor | Email | Khác |
|---|---|---|---|---|---|---|---|
| Container tạm, mức log thật, khóa sinh tại chỗ | Token đúng 200, giả 401, hết hạn 401; 9 luồng gồm cursor / email trong query và thân | 0 | — | 0 (đúng, giả, hết hạn) | 0 | 0 | |
| `notification-worker` thật (token giả, trực tiếp 5003) | 50 dòng log | 0 | 0 (grep trong Gateway) | 0 | 0 | 0 | |
| `gateway` thật | 20 dòng log, kèm `X-Api-Key` giả | 0 | 0 | 0 | 0 | 0 | API key giả 0 |

**Đối chứng dương:**
- Container tạm với `Serilog__MinimumLevel__Override__Microsoft=Information` (ngược cấu hình thật): **cursor 4 dòng, email 2 dòng** — phép đếm nhìn thấy dòng rò, và mức log trong `appsettings.json` đúng là thứ đang bảo vệ. Token vẫn 0 ở mức này (framework không log header).
- Trong từng container thật, chuỗi chứa đúng giá trị biến khóa đếm ra **1** (`Jwt__SigningKey` ở Notification và Gateway, `Gateway__Introspection__InternalKey`): biến có giá trị và `grep` hoạt động; giá trị không rời container.
- Regex email đếm **1** trên `alice@test.invalid`, **0** trên bản đã che `a***@test.invalid`.

**Giới hạn:** với khóa THẬT chỉ dùng được token giả (không đọc khóa ra ngoài, Identity chưa bật), nên luồng token hợp lệ trên khóa thật để Bước 3b. Luồng token hợp lệ ở bước này chạy trên container tạm dùng khóa sinh tại chỗ.

### 14.5 Dọn và baseline

DB test đã `DROP ... WITH (FORCE)`, vhost test đã xóa (còn lại đúng vhost `/`), 0 database `%_test_%`, 0 container tạm. **Bốn database giống baseline:** 17 bảng, số dòng + md5 nội dung từng bảng khớp hoàn toàn (khác biệt có chủ đích duy nhất là index ở §14.2). Queue không đổi; `notification-alerts_error` vẫn 1 message.

Ổ C: **6,7 GB** đầu bước → 6,5 GB trước build (sau khi chạy lại toàn bộ test) → 6,5 GB sau cả hai build → **6,5 GB** cuối bước. `docker system df` sau cùng: Images 1,945 GB; Volumes 309,1 MB; Build Cache 6,282 GB. Không prune, không xóa gì của Docker.

**Trạng thái để lại cho Bước 3b:** `postgres`, `rabbitmq`, `notification-worker`, `gateway` đang chạy; các container khác dừng như baseline.

Chưa kiểm ở bước này (thuộc 3b / 3c): token hợp lệ trên khóa thật, luồng đầy đủ qua Gateway tới service, `POST` qua cluster thật, IDOR, thời gian 404, độ trễ, tab thăm dò.

## 15. Kết quả Bước 3b (API thật, khóa JWT thật, 2026-11-08)

Chạy với: `postgres`, `rabbitmq`, `notification-worker`, `gateway`, thêm `identity-api` và `mailhog` (bằng `docker start`, không recreate). `environmental-api`, `alert-worker`, `ingestion-worker` vẫn dừng; không dùng `measurement` nên không có event nào ứ. Không build image. Khóa JWT lấy từ `.env` qua compose, chỉ kiểm set / not-set. Dữ liệu thử: 3 tài khoản `@test.invalid`, vùng Hà Nội.

### 15.1 Baseline

17 bảng (số dòng + md5 từng bảng) như §14.1; `identity_db` 0 dòng mọi bảng; `notifications`, `notification_deliveries`, `subscription_sync_state` 0, `subscriptions` 3 (seed đã tắt). Queue: tất cả 0, `notification-alerts_error` 1. MailHog 0 mail (lưu trong bộ nhớ, vừa `start`). Ổ C: 6,43 GB. Container trước bước: `postgres`, `rabbitmq`, `notification-worker`, `gateway` chạy.

### 15.2 Kết quả theo bước

| # | Kiểm | Kết quả |
|---|---|---|
| 1 | Đăng ký A, B, C; đăng nhập; PUT subscription Hà Nội cho A, B | Đạt. Vào `notification_db` sau **2,1 s** từ PUT đầu; 2 dòng `enabled`, `origin='identity'` |
| 2 | Liệt kê qua Gateway | 2 thông báo, mới nhất trước; 5003 trả **cùng nội dung** |
| 2 | Đếm chưa đọc | 2, rồi 1 sau N3 |
| 2 | N3 gọi 2 lần cách 1,2 s | Cả hai 200, `readAt` giữ lần đầu |
| 2 | N4 với `upTo` | `{"marked":2}` (mốc + dòng cũ hơn); dòng mới hơn vẫn chưa đọc; `read_at` đã có không đổi; B không ảnh hưởng |
| 2 | Đối chiếu DB | `readAt` của API = `read_at` của DB đến micro giây, mọi dòng |
| 3 | IDOR A→B, B→A, qua Gateway và 5003 | Id của người khác, id ngẫu nhiên, `upTo` của người khác, `upTo` ngẫu nhiên, id sai định dạng: đều 404, **thân giống từng byte** (trừ `traceId`); hai danh sách không giao nhau; md5 cả bảng không đổi |
| 4 | Phân trang `limit=2` qua Gateway | 9/9 dòng trên 5 trang, không trùng, không sót, đúng thứ tự; 4 thông báo đến xen giữa không làm lệch trang |
| 5 | `limit` 0 / 51 / chữ; cursor rác | 400 đúng mã, Gateway và 5003 |
| 5 | Thiếu / rác / giả token | 401, `WWW-Authenticate` đúng `Bearer`, không `error_description` |
| 5 | Thân quá lớn | 5 KB → 413 (do service, cả hai đường); 40 KB → 413 (do Gateway) |
| 5 | Route lạ | Gateway 404 allowlist; 5003 404 rỗng của framework |
| 5 | `X-Api-Key` thay token | Gateway 401 `credential-not-accepted`; 5003 401 |
| 5 | Lộ nội bộ | Không stack trace, tên exception, `Npgsql`, đường dẫn trong mọi thân lỗi |
| 6 | Header, thân | 14 phản hồi (200 / 400 / 401 / 404, cả hai đường): đều `no-store` + `nosniff`; không có user id, `subscription`, email, `source_message` |
| 7 | Gọi thẳng 5003 | Token hợp lệ 200; token giả 401 |
| 8 | Token hết hạn | Token 60 s: **401 lần đầu lúc +90,1 s ở cả Gateway và 5003** (60 s + skew 30 s) |
| 9 | Token đã thu hồi | Xem §15.3 |
| 10 | Rate limit mặc định | Xem §15.4 |

### 15.3 Token đã thu hồi (đo trên token 15 phút thật)

Đăng nhập A, đổi mật khẩu lúc `iat` + 1,4 s (204). Ngay sau đó, token cũ: `GET /api/identity/me` qua Gateway **401**, `5001 /api/v1/me` **401**. Cùng token đọc được 13 thông báo CỦA A qua Gateway và 5003 (200); id ngẫu nhiên vẫn 404.

Đo 2 giây một lần: **200 cuối lúc +929,5 s, 401 đầu lúc +931,6 s, cả hai đường**, tức token thu hồi đọc được khoảng **15 phút 30 giây** (900 s + 30 s skew). Trùng giới hạn đã chấp nhận ở §4.5, độ phân giải đo khoảng 2 s.

### 15.4 Rate limit (Gateway trả về giá trị mặc định: `Account=120`, `Flood=1500`, `AuthStrict=20`)

135 request `unread-count` trong 1,4 s: **đúng 120 lần 200, rồi 15 lần 429**. 429 có `Retry-After: 60`, ProblemDetails `too-many-requests`, `no-store`. `/api/identity/me` của cùng người dùng cũng 429 ngay sau đó: chung ngân sách `account`, như câu 10. +30 s vẫn 429; **+61 s trở lại 200**. Gọi thẳng 5003 130 lần đều 200, không có limiter (giới hạn đi vòng ở dev, §11).

### 15.5 Rò rỉ log (đếm BÊN TRONG container, chỉ in số)

Bộ đếm gồm khóa JWT, `INTERNAL_API_KEY`, toàn bộ access token / refresh token / mật khẩu / cursor đã dùng (41 chuỗi), email đầy đủ, regex email.

| Container | Lúc đếm | Dòng log | Khóa JWT | Khóa nội bộ | Token / mật khẩu / cursor | Email |
|---|---|---|---|---|---|---|
| `gateway` (từ 3a) | Trước khi tạo lại để nới hạn mức | 20 | 0 | 0 | 0 | 0 |
| `gateway` (nới hạn mức) | Trước khi tạo lại về mặc định | 262 | 0 | 0 | 0 | 0 |
| `gateway` (mặc định) | Cuối bước, sau 429 | 608 | 0 | 0 | 0 | 0 |
| `notification-worker` | Cuối bước | 66 | 0 | 0 (grep trong Gateway) | 0 | 0 |
| `identity-api` | Trước khi dừng, và cuối bước | 536 / 551 | 0 | 0 | 0 | 0 |
| `identity` tạm (token 1 phút) | Trước khi xóa | 12 | 0 | 0 | 0 | 0 |

**Đối chứng dương trên mọi container (đều như mong đợi):** chuỗi chứa đúng giá trị biến khóa đếm ra 1; chuỗi chứa một token đếm ra 1; regex email 1 với `alice@test.invalid`, 0 với `a***@test.invalid`. Trên log thật: `aqi-unhealthy` 10 dòng ở worker, `user:<sub của A>` 458 dòng ở Gateway, `Now listening` 5 dòng ở Identity. Lỗi: `ERR` + `FTL` ở `notification-worker` = 0.

### 15.6 Dọn và baseline

In số dòng trước khi xóa, không `TRUNCATE`:

| Database | Sẽ xóa (đã xóa đúng) |
|---|---|
| `identity_db` | `users` 3, `subscriptions` 2, `refresh_tokens` 16, `api_keys` 0, `login_throttle` 0 (qua `ON DELETE CASCADE`, điều kiện `email LIKE '%@test.invalid'`) |
| `notification_db` | `notifications` 26, `notification_deliveries` 26 (cascade), `subscriptions` 2, `subscription_sync_state` 3 (theo `user_id` của 3 tài khoản) |
| MailHog | 8 mail, xóa **theo ID**, còn 0 |

**Bốn database giống baseline:** 17 bảng, số dòng + md5 khớp hoàn toàn. Queue giống baseline, `notification-alerts_error` vẫn **1**. Không còn database `%_test_%`, vhost chỉ có `/`, container tạm đã xóa. Ổ C: 6,43 GB trước và sau, không prune.

Cấu hình tạm đã về mặc định: Gateway `Account=120`, `Flood=1500`; Identity không có `Jwt__AccessTokenLifetime`. **Để lại cho 3c:** `postgres`, `rabbitmq`, `notification-worker`, `gateway`, `identity-api`, `mailhog` đang chạy.

### 15.7 Trái dự đoán, và chỗ làm khác yêu cầu

1. `PUT /me/subscriptions/{region}` trả **201** khi tạo mới. Script Bước 3b kiểm 200 nên in FAIL; hành vi service đúng, không phải lỗi.
2. **Mail:** với A, 4 mail `sent` (4 luật khác nhau) và 9 `suppressed` (cooldown 60 phút cùng luật, cùng vùng) ở bước 4; thông báo in-app vẫn tạo đủ, đúng ràng buộc §1.
3. **Token 1 phút không đổi được bằng biến shell thuần:** `docker-compose.yml` không ánh xạ biến này cho `identity-api`. Đã dùng `docker compose run -d --no-deps --use-aliases -e Jwt__AccessTokenLifetime=00:01:00`, cùng cách đã làm ở Gateway 3b; không sửa `.env` hay compose.
4. **`NOTIFICATION_ALLOWED_EMAIL_DOMAINS` không cần đổi:** container đang có `*`, nên `notification-worker` không phải tạo lại.
5. **Bước 9 và 10 chạy chồng lên nhau** để không chờ thêm 15 phút; khác `sub` (A / C) nên không ảnh hưởng phân vùng, và không request nào lỗi do việc này.
6. Luồng token thật qua Gateway có độ phân giải đo khoảng 2 s; **thời gian 404 (id lạ vs id người khác) chưa đo**, để 3c cùng phép đo độ trễ.

## 16. Kết quả Bước 3c (kịch bản đầy đủ và số đo, 2026-11-08)

### 16.1 Trạng thái và baseline

Đầu bước: chạy `postgres`, `rabbitmq`, `notification-worker`, `gateway`, `identity-api`, `mailhog`; dừng `environmental-api`, `ingestion-worker`, `alert-worker`. Baseline: 17 bảng như §15.1 (`identity_db` 0 dòng; `notifications`, `notification_deliveries`, `subscription_sync_state` 0; `subscriptions` 3), queue tất cả 0 và `notification-alerts_error` 1, MailHog 0 mail, ổ C 6,43 GB.

### 16.2 Kịch bản người dùng thật qua Gateway (hạn mức mặc định)

| Bước | Kết quả |
|---|---|
| Đăng ký → đăng nhập → đăng ký Hà Nội | Vào `notification_db` sau 3,87 s |
| `alert` + `composite` | 2 thông báo, 2 mail (`sent`) |
| Đợt mới cùng luật trong cooldown | Delivery `suppressed`, **không thêm mail**, thông báo in-app **vẫn hiện** (3 dòng) |
| Đọc một → đếm → đọc tất cả | Chưa đọc 3 → 2 → 0; `read-all` trả `{"marked":2}` |
| Publish lại ×3 cùng nội dung, cả hai loại | Không thêm dòng, không thêm mail, `read_at` không đổi (md5); queue về 0, `_error` vẫn 1 |

### 16.3 Độ trễ qua Gateway

Đồng hồ: `perf_counter` (QueryPerformanceCounter), độ phân giải 100 ns. Client và container cùng một máy Windows qua cổng Docker Desktop, kết nối keep-alive, 30 yêu cầu làm nóng không tính; dữ liệu 60 dòng cho người đo. Một lượt, một máy: để thấy bậc độ lớn, không phải cam kết.

| Endpoint | n | Trung vị (ms) | p95 (ms) | max (ms) |
|---|---|---|---|---|
| List trang đầu | 150 | 3,05 | 4,36 | 59,37 |
| List có cursor | 150 | 2,83 | 3,73 | 4,75 |
| `unread-count` | 150 | 2,01 | 2,78 | 7,26 |
| N3 đọc lần đầu | 150 | 3,97 | 4,72 | 5,46 |
| N3 đã đọc (idempotent) | 150 | 3,82 | 4,64 | 5,13 |
| **N4 đánh dấu 60 dòng, header + body một lần ghi TCP** | 120 | **7,06** | 9,16 | 10,49 |
| N4 đánh dấu 60 dòng, header + body hai lần ghi TCP | 120 | 51,43 | 56,68 | 59,43 |

`max` 59,37 ms của list trang đầu là một lần duy nhất; không điều tra thêm.

**Trái dự đoán, N4:** lần đo đầu cho 51,66 ms (trung vị, n = 150). Giả thuyết "dòng chết do phép đặt lại `read_at` giữa các mẫu" là **sai**: sau `VACUUM` trước mỗi mẫu vẫn 48,63 ms, và khi mỗi mẫu chỉ đánh dấu ít dòng, không đặt lại, vẫn 48,00 ms. Tách theo cách ghi thì rõ: `http.client` của Python gửi header và body thành hai lần ghi; socket tự viết gửi một lần ghi còn 7 ms. Gọi thẳng 5003 cho cùng kiểu chênh lệch (6,15 ms / 52,00 ms), nên độ trễ khoảng 45 ms **không nằm ở Gateway**. N3 không có body nên không bị. Nguyên nhân cụ thể nằm ở đường TCP cục bộ qua Docker Desktop hay ACK trễ **chưa xác định**. Cách trình duyệt thật ghi POST có body, và môi trường có TLS, **chưa kiểm**.

### 16.4 Thời gian 404: id lạ và id của người khác (250 mẫu mỗi nhóm, xen kẽ, đảo thứ tự mỗi vòng)

| Đường | Nhóm | Trung vị (ms) | p95 (ms) | max (ms) |
|---|---|---|---|---|
| Gateway | id lạ | 1,59 | 2,05 | 2,88 |
| Gateway | id người khác | 1,60 | 2,17 | 3,66 |
| Trực tiếp 5003 | id lạ | 0,97 | 1,23 | 2,01 |
| Trực tiếp 5003 | id người khác | 0,98 | 1,13 | 1,69 |

Chênh lệch trung vị (người khác − lạ): **+0,015 ms** qua Gateway (bootstrap 95 %: −0,011 đến +0,046), **+0,008 ms** trực tiếp (−0,001 đến +0,015). Chênh p95: +0,118 ms và −0,102 ms (trái dấu).

**Kết luận được phép:** trong phép đo này, khoảng tin cậy của chênh lệch trung vị chứa 0 và độ lớn dưới 0,05 ms; **không** phát hiện chênh lệch. Điều đó **không** chứng minh là không phân biệt được: đây là một máy, localhost, bảng 183 dòng. Trên bảng nhỏ này, cả hai trường hợp đi cùng một đường (`ix_notifications_user_created`, `user_id` trong `Index Cond`, 5 buffer). Trên bảng 200 000 dòng, planner chọn `notifications_pkey` + `Filter: user_id` (§16.6), tức id của người khác sẽ đọc thêm dòng heap, còn id lạ thì không: **chưa đo thời gian ở quy mô đó**. Id là Guid ngẫu nhiên nên việc dò chỉ có ý nghĩa khi đã biết id.

### 16.5 Ngân sách rate limit cho thăm dò huy hiệu (câu 10)

Tính từ số đo: một tab thăm dò `unread-count` mỗi 30 s dùng **2 yêu cầu / phút = 1,7 % của 120**; thời gian phục vụ mỗi lần khoảng 2 ms, không đáng kể. Toàn bộ kịch bản §16.2 chỉ tốn 7 yêu cầu `account`.

Ngân sách `account` dùng chung với `/api/identity/me*` của cùng người dùng và tính theo `sub`, không theo IP. Giả định thao tác thường 10 yêu cầu / phút (đặt rộng): **(120 − 10) / 2 = 55 tab** thì chạm trần. Kiểm chứng ở hạn mức mặc định: 120 yêu cầu dàn đều trong 49,6 s (tương đương 58 tab × 2 + 4 thao tác): đều 200; yêu cầu thứ 121 trong cùng cửa sổ: 429.

**Kết luận:** chưa cần policy riêng (giữ mặc định câu 10). **Khuyến nghị cho Vue:**
- Thăm dò **60 s** (không dưới 30 s); tải lại khi tab được focus thay vì thăm dò dày.
- Tab ẩn (`document.hidden`) thì **dừng** thăm dò; một tab đại diện qua `BroadcastChannel` nếu cần.
- 429: đọc `Retry-After` (hiện 60 s) và **không gọi lại trước đó**; không thử lại dồn dập.
- 401: làm mới token một lần (single-flight, đã có trong thiết kế Identity), không thăm dò với token hết hạn.

### 16.6 EXPLAIN

**`notification_db`, dữ liệu của bước này (183 dòng).** Dự kiến bảng nhỏ có thể cho Seq Scan; thực tế **không có Seq Scan** ở truy vấn nào (`EXPLAIN (ANALYZE, BUFFERS)`, không ép planner).

| Truy vấn | Kế hoạch | Thực thi (ms) |
|---|---|---|
| List trang đầu | `Index Scan ix_notifications_user_created` | 0,126 |
| List có cursor | Cùng index, `ROW(...) <` trong `Index Cond` | 0,161 |
| List chưa đọc | `Index Scan ix_notifications_user_unread_keyset` | 0,121 |
| `unread-count` | `Index Only Scan` index chưa đọc, `Heap Fetches: 0` | 0,091 |
| N3 | `Index Scan notifications_pkey` + `Filter: user_id` | 0,398 |
| N4 (40 dòng) | Neo qua PK; `Bitmap Heap Scan` trên index chưa đọc (khác `Index Scan` ở 200 000 dòng) | 1,239 |

**Khác với 200 000 dòng và hợp lý:** N4 ở đây dùng `Bitmap Heap Scan` vì chọn nhiều dòng của bảng rất nhỏ. Với id không thuộc người gọi, planner lại đi `ix_notifications_user_created` thay vì PK (§16.4), do thống kê bảng nhỏ.

**Bảng 200 000 dòng, lặp lại trên database riêng, so với Bước 2 (§13.3):** kế hoạch **giống hệt**, không Seq Scan, không Sort.

| Truy vấn | Bước 2 (ms) | Bước 3c (ms) |
|---|---|---|
| List trang đầu | 0,14 | 0,126 |
| List sâu 90 000 dòng | 0,20 | 0,341 |
| List chưa đọc | 0,12 | 0,162 |
| List chưa đọc sâu 25 000 | 0,19 | 0,198 |
| `unread-count` người nặng (dừng ở 1001) | 0,27 | 0,258 |
| `unread-count` người thường | 0,08 | 0,064 |
| N3 | 0,52 | 0,607 |
| N4 (1000 dòng) | 28,1 | 28,6 |

Thay đổi nhỏ là dao động của một lần đo. Kích thước không đổi: 248 MB, 1,3 KB / dòng.

### 16.7 Đối chiếu `read_at`

Đi hết danh sách qua API của cả 3 người dùng có dữ liệu: **183 / 183 dòng** (toàn bộ bảng), id và `readAt` khớp đến micro giây với `notifications.read_at` trong DB; dòng đã đọc và chưa đọc đều đúng.

### 16.8 Rò rỉ log (đếm BÊN TRONG container, chỉ in số; 34 chuỗi token / mật khẩu / cursor)

| Container | Lúc đếm | Dòng log | Khóa JWT | Khóa nội bộ | Token / mật khẩu / cursor | Email |
|---|---|---|---|---|---|---|
| `gateway` (từ 3b, mặc định) | Trước khi tạo lại | 617 | 0 | 0 | 0 | 0 |
| `gateway` (nới hạn mức) | Trước khi tạo lại | 1945 | 0 | 0 | 0 | 0 |
| `gateway` (mặc định) | Cuối bước | 131 | 0 | 0 | 0 | 0 |
| `notification-worker` | Cuối bước | 139 | 0 | 0 (grep trong Gateway) | 0 | 0 |
| `identity-api` | Cuối bước | 575 | 0 | 0 | 0 | 0 |

**Đối chứng dương trên cả ba:** chuỗi chứa đúng giá trị khóa đếm ra 1; chuỗi chứa một token đếm ra 1; regex email 1 với địa chỉ thật, 0 với `a***@`. Trên log thật: `aqi-unhealthy` 75 dòng ở worker, `user:<sub>` 121 dòng ở Gateway, `Now listening` 5 dòng ở Identity. `ERR` + `FTL`: worker 0, Gateway 0. Identity có 5 dòng `S-FAULT` lúc 11:10, **trước khi bước này chạy** (giới hạn đã biết: publish bị trả lại khi chưa có queue).

### 16.9 Dọn và trạng thái cuối

In số dòng trước khi xóa, không `TRUNCATE`:

| Nơi | Đã xóa |
|---|---|
| `identity_db` | `users` 4 (kéo theo `subscriptions` 3, `refresh_tokens` 13), `api_keys` 0, `login_throttle` 0 |
| `notification_db` | `notifications` 183, `notification_deliveries` 183 (cascade), `subscriptions` 3, `subscription_sync_state` 4 |
| MailHog | 4 mail, **theo ID**, còn 0 |

**Bốn database giống baseline** (17 bảng, số dòng + md5), queue giống baseline, `notification-alerts_error` vẫn 1, 0 database `%_test_%`, vhost chỉ có `/`. Cấu hình tạm về mặc định (`Account=120`, `Flood=1500`, Identity không có `Jwt__AccessTokenLifetime`). Ổ C: 6,43 GB trước và sau; `docker system df`: Volumes 437,7 MB (đầu 3a: 292,2 MB). Không prune.

**Đã dừng để trở về trạng thái ban đầu:** `gateway`, `notification-worker`, `identity-api`, `mailhog`, `rabbitmq`. **Hiện chỉ còn `postgres` chạy.**

### 16.10 Điểm trái dự đoán khác

1. **Mã thoát 137 khi dừng đồng loạt:** dừng cùng lúc 5 container, `notification-worker` và `identity-api` thoát **137** (bị giết sau 10 s), vì RabbitMQ dừng cùng lúc làm bus không dừng gọn được. Kiểm riêng với broker còn sống: **0,5 s, mã 0** ở cả hai, và Identity không đổi code, nên không phải do đổi host. Khi vận hành: dừng service trước broker.
2. **Bảng nhỏ vẫn dùng index** (§16.6), khác dự kiến có thể Seq Scan.
3. **N4** (§16.3): 51 ms ban đầu là hiệu ứng đường TCP cục bộ, không phải chi phí SQL.

### 16.11 Giới hạn còn lại

- **`token_version`:** token đã thu hồi đọc / đánh dấu đã đọc thông báo của chính chủ tối đa 15 phút 30 giây (đo: +931,6 s, §15.3). Hướng thu hẹp phần vô hiệu hóa: phương án D ở §4.5.
- **Thời gian 404 ở bảng lớn chưa đo** (§16.4); kết quả hiện tại chỉ áp cho localhost, bảng nhỏ.
- **Độ trễ POST có body** phụ thuộc đường TCP (§16.3); chưa rõ nguyên nhân, chưa kiểm với trình duyệt hay TLS.
- **Đi vòng Gateway ở dev:** 5003 không có rate limit, CORS, allowlist; JWT vẫn kiểm. Production chỉ publish cổng Gateway.
- **HS256 khóa chung:** Notification giữ khóa có thể phát hành token. Hướng nâng cấp RS256.
- **Retention chưa có code** (§3.3): khoảng 12 MB / ngày ở quy mô giả định; `notification_deliveries.recipient` vẫn giữ email.
- **Con trỏ không ký** (chỉ mang vị trí, không lộ dữ liệu người khác).
- **Không có push:** Vue phải thăm dò (§16.5).
- **`created_at` là thời điểm đến:** đồng hồ nhảy lùi có thể xếp sai vị trí một dòng; chấp nhận.
- **`/health` không phản ánh DB / bus** (như Identity).
- **Vue chưa tồn tại:** hình dạng phản hồi, CORS `POST` chưa được kiểm bằng client thật.
- **Đo trên một máy dev, một lượt:** số độ trễ để so bậc độ lớn, không phải cam kết.
- **`CLAUDE.md` chưa cập nhật** ở bước này (đổi quyết định kiến trúc số 2 cho Notification, port map, số test, mục mới) — chờ chỉ đạo.
