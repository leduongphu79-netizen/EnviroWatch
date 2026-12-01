# Kịch bản demo EnviroWatch (10–15 phút)

> ⚠️ **Kịch bản này CHƯA được chạy thử.** Tên service, container, database, bảng, cột, queue và tham số lệnh đã đối chiếu
> với `docker-compose.yml`, các `*DbBootstrapper.cs`, `tools/publish-event.mjs` và mã frontend (01/12/2026). Phải
> **diễn tập đủ một lần trước buổi chấm** và sửa phần "Kết quả mong đợi" nếu thực tế khác.

Mọi lệnh chạy trong **PowerShell** tại thư mục gốc repo. Không dùng `docker compose down -v`, `docker compose config`
hay `docker system prune`. Không mở, không in nội dung `.env` lên màn hình chiếu.

| Phần | Nội dung | Thời lượng |
|---|---|---|
| 0 | Chuẩn bị (trước giờ chấm) | — |
| a | Khởi động, kiểm health | 1,5 phút |
| b | Giao diện: bản đồ, số liệu vùng, lịch sử | 2 phút |
| c | Đăng ký tài khoản, đăng ký nhận cảnh báo | 2 phút |
| d | Gây cảnh báo → chuông thông báo + mail | 2,5 phút |
| e | Xem database | 2 phút |
| f | RabbitMQ UI | 1,5 phút |
| g | Tắt `alert-worker`, xử lý backlog | 2,5 phút |
| h | Dọn dữ liệu demo | 1 phút |

---

## 0. Chuẩn bị (làm trước buổi chấm, không chiếu)

```powershell
Set-Location C:\xampp\htdocs\EnviroWatch

# Ổ C còn trên 5 GB?
[math]::Round((Get-PSDrive C).Free / 1GB, 1)

# .env có khóa JWT thật chưa? Chỉ in True / False, không in giá trị.
Select-String -Path .env -Pattern '^JWT_SIGNING_KEY=(?!REPLACE_)\S+' -Quiet

docker version --format '{{.Server.Version}}'
node --version            # cần >= 24.15 (để chạy tools/publish-event.mjs)

# Build sẵn image để lúc demo không phải chờ build
docker compose build
```

**Kết quả mong đợi:** số GB lớn hơn 5; `True`; Docker trả về phiên bản; `v24.x`; build xong, không có lỗi.

Nếu `JWT_SIGNING_KEY` báo `False`: sinh khóa bằng
`[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))`, tự dán vào `.env` (không chiếu).

Mở sẵn 3 tab trình duyệt: <http://localhost:5173>, <http://localhost:8025> (MailHog), <http://localhost:15672> (RabbitMQ,
`guest` / `guest` nếu `.env` không đổi).

> **Lưu ý về `-U postgres`:** mọi lệnh `psql` dưới đây giả định `POSTGRES_USER` là giá trị mặc định `postgres`. Nếu
> `.env` đặt khác thì thay tham số `-U`.

---

## a. Khởi động và kiểm health (khoảng 1,5 phút)

Phần (g) cần thấy backlog trong vòng 1–2 phút, nên chỉ **trong phiên demo** rút chu kỳ Ingestion xuống 1 phút bằng
biến của shell (không sửa `.env`). Chế độ mặc định `Simulated` không gọi mạng, nên chu kỳ ngắn không tốn quota API.

```powershell
$env:INGESTION_POLL_INTERVAL = '00:01:00'
docker compose up -d --build
docker compose ps --format 'table {{.Service}}\t{{.State}}\t{{.Status}}'
```

**Kết quả mong đợi:** 10 service ở trạng thái `running`: `postgres`, `rabbitmq`, `mailhog`, `identity-api`,
`environmental-api`, `ingestion-worker`, `alert-worker`, `notification-worker`, `gateway`, `frontend`. `postgres` và
`rabbitmq` có `(healthy)`.

```powershell
foreach ($p in 5000, 5001, 5002, 5003, 5173) {
  curl.exe -s -o NUL -w "$p -> %{http_code}`n" "http://localhost:$p/health"
}
```

**Kết quả mong đợi:** 5 dòng `5000 -> 200` … `5173 -> 200` (Gateway, Identity, Environmental, Notification, frontend
nginx). Nếu 5001 / 5002 / 5003 trả `503` thì service chưa nối xong RabbitMQ; chờ 10–20 s rồi chạy lại.

**Nói:** Ingestion và Alert không có HTTP nên không có `/health`; chúng chỉ nói chuyện qua RabbitMQ.

Chờ chu kỳ Ingestion đầu tiên (khoảng 30 s sau khi `ingestion-worker` khởi động):

```powershell
docker compose logs ingestion-worker --since 5m | Select-String 'Ingestion cycle done'
```

**Kết quả mong đợi:** ít nhất một dòng
`Ingestion cycle done: 28 regions, 364 MeasurementRecorded published, 0 adapter failures, ...`.

---

## b. Giao diện: bản đồ, số liệu vùng, lịch sử (khoảng 2 phút)

1. Mở <http://localhost:5173>. Bản đồ Leaflet hiện 28 vùng, có chú giải mức AQI ("AQI levels") và danh sách xếp hạng.
   **Nói:** nền bản đồ lấy từ OpenStreetMap; dữ liệu đi qua Gateway cổng 5000.
2. Bấm vào **Hanoi** → trang `/regions/hanoi`: 13 thẻ metric (AQI, PM2.5, PM10, CO, NO2, SO2, O3, nhiệt độ, độ ẩm, UV,
   lượng mưa, gió, tiếng ồn), mỗi thẻ có giá trị, mức phân loại và nguồn.
3. Ở phần biểu đồ, đổi metric và khoảng thời gian **24 hours / 7 days / 30 days**. Biểu đồ uPlot hiện trung bình, thấp
   nhất và cao nhất theo bucket.
   **Nói:** dữ liệu mới có từ lúc khởi động nên biểu đồ 7 / 30 ngày chỉ có vài điểm, trừ khi database còn dữ liệu cũ.
4. Cho thấy cùng dữ liệu đó đi qua Gateway:

```powershell
$cur = Invoke-RestMethod http://localhost:5000/api/environmental/regions/hanoi/current
$cur.metrics | Select-Object metric, display, unit, source, stale | Format-Table
```

**Kết quả mong đợi:** đúng 13 dòng. Ở chế độ `Simulated`, `source` là `simulated` và `stale` là `False`.

**Nói:** hướng gió, điểm cháy rừng (`/fires`) và tiếng ồn là dữ liệu **mô phỏng**; chế độ `Live` lấy từ Open-Meteo và WAQI.

---

## c. Đăng ký tài khoản và đăng ký nhận cảnh báo (khoảng 2 phút)

1. Vào <http://localhost:5173/register>:
   - Email: `demo-01@test.invalid` (luôn dùng tiền tố `demo-` và đuôi `@test.invalid`, phần h dọn theo mẫu này)
   - Display name: `Demo Grader`
   - Password: `Greenwich-Demo-Run-2026` (tối thiểu 15 ký tự, theo NIST SP 800-63B)
   - Bấm **Create account**. Phiên đăng nhập bắt đầu ngay.
2. Vào **Alert subscriptions** (`/subscriptions`), phần **Subscribe to a region**:
   - Region: **Da Nang, Vietnam**
   - Minimum severity: **Warning and critical**
   - Giữ **All rules**
   - Bấm **Save**. Mục mới hiện trong **Your subscriptions**.
3. Cho thấy subscription đã sang Notification qua RabbitMQ (event `UserSubscriptionsSnapshot`, Identity publish mỗi
   khoảng 5 s):

```powershell
docker exec envirowatch-postgres psql -U postgres -d notification_db -c "SELECT email, min_severity, rule_ids, enabled, origin FROM subscriptions WHERE email LIKE 'demo-%@test.invalid'"
```

**Kết quả mong đợi:** 1 dòng `demo-01@test.invalid | warning | (rỗng = mọi luật) | t | identity`. Nếu chưa có dòng
nào, chờ vài giây rồi chạy lại.

**Nói:** Identity không gọi Notification; nó publish snapshot. Notification giữ bản sao của riêng mình trong
`notification_db`.

---

## d. Gây cảnh báo → chuông thông báo và mail (khoảng 2,5 phút)

Dùng `alert` / `composite` của `tools/publish-event.mjs` (không dùng `measurement`, theo khuyến nghị trong `CLAUDE.md`).
Script publish thẳng event của Alert lên RabbitMQ qua Management API, nên cảnh báo đến Notification ngay mà không phải
chờ dữ liệu thật vượt ngưỡng.

```powershell
node tools/publish-event.mjs alert --region danang --rule aqi-unhealthy --value 162 --threshold 151
```

**Kết quả mong đợi:**

```
exchange=EnviroWatch.Contracts.Events:AlertTriggered vhost=/ repeat=1
message={"regionId":"b0000001-0000-4000-8000-000000000003","ruleId":"a1000001-0000-4000-8000-000000000001",...}
#1 messageId=<guid> routed=true
```

- MailHog (<http://localhost:8025>): có 1 mail mới gửi tới `demo-01@test.invalid`, bản text và HTML, giờ UTC.
- Giao diện: huy hiệu chuông tăng lên 1 trong vòng 60 s (frontend thăm dò `unread-count` mỗi 60 s; tải lại trang để
  thấy ngay). Mở **Notifications** (`/notifications`) để xem nội dung, bấm đánh dấu đã đọc.

Cảnh báo kết hợp (luật `respiratory-risk`: AQI ≥ 101 **và** độ ẩm ≥ 85 %):

```powershell
node tools/publish-event.mjs composite --region danang --rule respiratory-risk --cond aqi:162:101 --cond humidity:92:85
```

**Kết quả mong đợi:** `exchange=EnviroWatch.Contracts.Events:CompositeAlertTriggered ... routed=true`; thêm 1 mail và
1 thông báo.

**(Tùy chọn) Chống trùng và cooldown.** Gửi cùng một cảnh báo 3 lần với cùng timestamp:

```powershell
$ts = (Get-Date).ToUniversalTime().ToString('yyyy-MM-ddTHH:mm:ssZ')
node tools/publish-event.mjs alert --region danang --rule aqi-unhealthy --value 170 --threshold 151 --timestamp $ts --repeat 3
docker exec envirowatch-postgres psql -U postgres -d notification_db -c "SELECT status, count(*) FROM notification_deliveries WHERE recipient LIKE 'demo-%@test.invalid' GROUP BY status"
```

**Kết quả mong đợi:** 3 dòng `routed=true`, nhưng chỉ có **1** thông báo in-app mới (khóa trùng
`(rule_id, region_id, alert_since, user_id)`) và **0** mail mới. Bảng trạng thái có `sent | 2` và `suppressed | 1`: cùng
luật, cùng vùng, cùng người nhận trong vòng 60 phút thì không gửi mail lần nữa.

---

## e. Xem database (khoảng 2 phút)

```powershell
docker exec envirowatch-postgres psql -U postgres -c "SELECT datname FROM pg_database WHERE datname LIKE '%_db' ORDER BY 1"
```

**Kết quả mong đợi:** 4 dòng `alert_db`, `environmental_db`, `identity_db`, `notification_db`. **Nói:** một container
Postgres, bốn database; mỗi service chỉ nối vào database của mình.

```powershell
docker exec envirowatch-postgres psql -U postgres -d environmental_db -c "SELECT count(*) AS readings, count(DISTINCT (region_id, metric)) AS series, max(recorded_at) AS latest FROM readings"
```

**Kết quả mong đợi:** `series = 364` (28 vùng × 13 metric). `readings` ≥ 364 và tăng 364 sau mỗi chu kỳ; nếu chỉ có dữ
liệu của Ingestion thì là bội số của 364. `latest` trong khoảng 1 phút gần nhất.

```powershell
docker exec envirowatch-postgres psql -U postgres -d alert_db -c "SELECT count(*) AS active_alerts FROM active_alerts"
docker exec envirowatch-postgres psql -U postgres -d alert_db -c "SELECT type, count(*) FROM alert_events GROUP BY type"
```

**Kết quả mong đợi:** con số phụ thuộc dữ liệu mô phỏng, có thể là 0. **Nói:** cảnh báo ở phần d đi thẳng tới
Notification nên **không** nằm trong `alert_db`; `alert_db` chỉ ghi cảnh báo do Alert tự đánh giá từ số đo thật.

```powershell
docker exec envirowatch-postgres psql -U postgres -d identity_db -c "SELECT email, role, left(password_hash, 7) AS hash_prefix, length(password_hash) AS hash_len FROM users WHERE email LIKE 'demo-%@test.invalid'"
```

**Kết quả mong đợi:** `demo-01@test.invalid | user | $2a$12$ | 60`. **Nói:** mật khẩu không lưu dạng rõ. Hash là BCrypt
(bản Enhanced: tiền băm SHA-384), work factor 12; refresh token và API key cũng chỉ lưu SHA-256.

```powershell
docker exec envirowatch-postgres psql -U postgres -d notification_db -c "SELECT n.title, n.severity, n.read_at IS NOT NULL AS is_read FROM notifications n JOIN subscriptions s ON s.id = n.subscription_id WHERE s.email LIKE 'demo-%@test.invalid' ORDER BY n.created_at"
```

**Kết quả mong đợi:** 2 dòng (3 nếu đã làm phần tùy chọn ở d), khớp với hộp thư trên giao diện.

---

## f. RabbitMQ UI (khoảng 1,5 phút)

Mở <http://localhost:15672>.

- Tab **Exchanges**: 4 exchange theo kiểu message `EnviroWatch.Contracts.Events:MeasurementRecorded`, `…:AlertTriggered`,
  `…:CompositeAlertTriggered`, `…:UserSubscriptionsSnapshot`. Bấm `…:MeasurementRecorded` → mục **Bindings**: nối tới
  `alert-measurement-recorded` và `environmental-measurement-recorded` (một event, hai consumer).
- Tab **Queues**: `alert-measurement-recorded`, `environmental-measurement-recorded`, `notification-alerts`,
  `notification-user-subscriptions`. Mỗi queue có 1 consumer, cột Ready gần 0. Có thể có thêm queue tạm của MassTransit.

Bản dòng lệnh (dùng nếu UI chậm):

```powershell
docker exec envirowatch-rabbitmq rabbitmqctl list_queues name messages consumers
```

---

## g. Tắt một service, phần còn lại vẫn chạy, bật lại xử lý backlog (khoảng 2,5 phút)

```powershell
docker compose stop alert-worker
docker compose ps -a alert-worker --format '{{.Service}} {{.State}}'
```

**Kết quả mong đợi:** `alert-worker exited`. `docker compose stop` là dừng thủ công nên `restart: on-failure:20` không
bật lại.

Trong lúc Alert tắt (chờ 1–2 chu kỳ Ingestion):

- Giao diện vẫn chạy: tải lại `/regions/hanoi`, số liệu vẫn cập nhật vì Environmental vẫn nhận `MeasurementRecorded`.
- Gửi lại phần d vẫn ra mail: Notification không phụ thuộc Alert.
- Queue của Alert tích message:

```powershell
docker exec envirowatch-rabbitmq rabbitmqctl list_queues name messages consumers
```

**Kết quả mong đợi:** dòng `alert-measurement-recorded` có `consumers = 0`, `messages` khoảng 364 sau mỗi chu kỳ (364,
728, …); `environmental-measurement-recorded` vẫn gần 0, có 1 consumer. Trên UI, biểu đồ của queue này đi lên.

Bật lại:

```powershell
docker compose start alert-worker
docker exec envirowatch-rabbitmq rabbitmqctl list_queues name messages consumers
```

**Kết quả mong đợi:** sau vài giây (đã đo: 2918 message hết trong khoảng 13 s) `alert-measurement-recorded` về 0 và có
lại 1 consumer. **Nói:** queue là durable nên message không mất khi consumer tắt; Alert xử lý dồn khi bật lại và không
báo trùng nhờ `UNIQUE(region_id, rule_code)` trên `active_alerts`.

---

## h. Dọn dữ liệu demo (khoảng 1 phút)

Chỉ xóa tài khoản `demo-%@test.invalid` và dữ liệu gắn với nó, dùng `DELETE` có điều kiện (không `TRUNCATE`). Thứ tự
giống `frontend/e2e/README.md`: Notification trước, Identity sau.

```powershell
# 1. Lấy id người dùng demo từ identity_db
$ids = @(docker exec envirowatch-postgres psql -U postgres -d identity_db -At -c "SELECT id FROM users WHERE email LIKE 'demo-%@test.invalid'")
$ids
```

**Kết quả mong đợi:** 1 Guid cho mỗi tài khoản demo. Nếu không có dòng nào thì **dừng ở đây**, không chạy các lệnh sau.

```powershell
$arr = "ARRAY['" + ($ids -join "','") + "']::uuid[]"

# 2. Đếm trước khi xóa
docker exec envirowatch-postgres psql -U postgres -d notification_db -c "SELECT (SELECT count(*) FROM notifications WHERE user_id = ANY($arr)) AS notifications, (SELECT count(*) FROM subscriptions WHERE user_id = ANY($arr)) AS subscriptions, (SELECT count(*) FROM subscription_sync_state WHERE user_id = ANY($arr)) AS sync_state"

# 3. Xóa ở notification_db trong một giao dịch (notification_deliveries xóa theo FK ON DELETE CASCADE)
docker exec envirowatch-postgres psql -U postgres -d notification_db -v ON_ERROR_STOP=1 -c "BEGIN; DELETE FROM notifications WHERE user_id = ANY($arr); DELETE FROM subscriptions WHERE user_id = ANY($arr); DELETE FROM subscription_sync_state WHERE user_id = ANY($arr); COMMIT;"

# 4. Xóa ở identity_db (subscriptions, refresh_tokens, api_keys xóa theo FK ON DELETE CASCADE)
docker exec envirowatch-postgres psql -U postgres -d identity_db -c "DELETE FROM users WHERE email LIKE 'demo-%@test.invalid'"
```

**Kết quả mong đợi:** bước 3 in `BEGIN`, ba dòng `DELETE n` với n khớp số đếm ở bước 2, rồi `COMMIT`. Bước 4 in
`DELETE 1` (một tài khoản demo).

- `login_throttle` khóa theo SHA-256 của email nên không lọc được theo tên; dòng (nếu có) tự hết hạn.
- MailHog chỉ giữ mail trong bộ nhớ; muốn xóa thì dùng nút xóa trên UI MailHog.
- Dữ liệu `readings`, `alert_db` do Ingestion sinh ra là dữ liệu vận hành bình thường, không phải dữ liệu demo, nên
  không xóa.

Trả chu kỳ Ingestion về giá trị trong `.env`:

```powershell
Remove-Item Env:INGESTION_POLL_INTERVAL
docker compose up -d ingestion-worker
```

---

## Dừng hệ thống sau buổi demo

⚠️ **Dừng theo đúng thứ tự** (`CLAUDE.md`, *Lưu ý vận hành*). Dừng đồng loạt thì 4 service thoát mã 137; mã 139 trong WSL
sinh dump khoảng 150 MB ở `%LOCALAPPDATA%\Temp\wsl-crashes`.

```powershell
foreach ($s in 'frontend', 'gateway', 'ingestion-worker', 'alert-worker', 'environmental-api', 'identity-api', 'notification-worker', 'mailhog', 'rabbitmq', 'postgres') {
  docker compose stop $s
}
docker compose ps -a --format 'table {{.Service}}\t{{.Status}}'
```

**Kết quả mong đợi:** mọi service `Exited (0)`, riêng `mailhog` luôn `Exited (2)`. **Không** dùng `docker compose down -v`
(xóa volume dữ liệu Postgres).

## Phương án dự phòng

| Sự cố | Cách xử lý |
|---|---|
| Health 5001–5003 trả `503` kéo dài | `docker compose logs <service> --tail 30`; thường là RabbitMQ chưa sẵn sàng, service tự thử lại |
| Service thoát mã 1 với một dòng `FTL` | Dòng đó nêu tên khóa cấu hình sai (ví dụ `Jwt:SigningKey`); sửa `.env` ngoài màn hình chiếu |
| `routed=false` khi publish | Notification chưa tạo queue: kiểm `docker compose ps notification-worker` |
| Không có mail | Kiểm `NOTIFICATION_ALLOWED_EMAIL_DOMAINS` (mặc định `*` với MailHog); xem cột `status`, `detail` trong `notification_deliveries` |
| Đăng ký / đăng nhập bị `429` | Hạn mức `auth-strict` là 20 lần / phút / IP; chờ 60 s |
| Bản đồ trống ở lần triển khai đầu | Có thể mất chu kỳ đầu (giới hạn H2); chờ chu kỳ kế tiếp (1 phút với cấu hình demo) |
