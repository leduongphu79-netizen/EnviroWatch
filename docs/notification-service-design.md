# Notification Service — Thiết kế (Phase 1)

> **Thiết kế đã được chủ dự án duyệt (§13). Bước 2 (logic thuần + test, 113 test) đã code.**
> Những chỗ Bước 2 đổi so với bản nháp được đánh dấu *(Bước 2)* và tổng hợp ở §13.2.
> Nguồn tham chiếu: `prototype/src/alerts.js` (nội dung luật), `prototype/src/app.js`
> (`onRaised` → "would be sent by Notification Service"), `docs/alert-service-design.md`.
> Event contract (`EnviroWatch.Contracts.Events`) **không thay đổi**. Tên vùng lấy từ
> `EnviroWatch.Contracts.Regions.RegionCatalog`. **Không cần package mới** (§10).

## 1. Phạm vi

```
                                  ┌──────────────────── Notification.Worker ────────────────────┐
AlertTriggered ──────────┐        │                                                             │
                         ├─(RMQ)─▶│ AlertNoticeFactory ─▶ RecipientSelector ─▶ NotificationPlanner│
CompositeAlertTriggered ─┘        │ (validate, chuẩn    (vùng / severity /   (idempotency,       │
                                  │  hóa, whitelist)     luật)                cooldown)           │
                                  │        │                                     │              │
                                  │        ▼                                     ▼              │
                                  │  ISubscriptionSource              INotificationStore         │
                                  │        │                                     │              │
                                  │        └───────── notification_db ───────────┘              │
                                  │                                     │                       │
                                  │                     EmailRenderer ─▶ IEmailSender ─(SMTP)──▶│ MailHog
                                  │  RetrySweeper (BackgroundService) ──┘                       │
                                  └─────────────────────────────────────────────────────────────┘
```

Trách nhiệm:

1. Consume `AlertTriggered` và `CompositeAlertTriggered` (Alert.Worker publish mỗi lần **raise**).
2. Chuẩn hóa thành một `AlertNotice` duy nhất. Dữ liệu sự kiện được kiểm tra theo whitelist (§5.3).
3. Chọn người nhận từ **bảng `subscriptions` cục bộ** (§2), lọc theo vùng, severity và luật.
4. Ghi **một thông báo in-app cho mỗi (người nhận, đợt cảnh báo)** (bảng `notifications`, có trạng thái đã đọc).
5. Gửi **một email cho mỗi người nhận** qua SMTP và ghi trạng thái gửi (bảng `notification_deliveries`).
6. Chống gửi trùng khi message bị giao lại (§3), retry khi SMTP lỗi (§6), giới hạn tần suất (§7).

Ngoài phạm vi Phase 1:
- Mail "đã hết cảnh báo": **không có**, vì contract không có `AlertResolved` (§8).
- HTTP API để Vue đọc `notifications`: Notification là worker không HTTP (quyết định kiến trúc số 2).
  Ai sẽ phục vụ API này là việc của Phase 2 (§12, câu 9).
- Quản lý đăng ký (đăng ký, hủy, ngưỡng cá nhân): thuộc Identity, sẽ làm sau.
- SMS / push / digest email.

## 2. Người nhận khi Identity chưa có (yêu cầu a)

### 2.1 Đề xuất: bảng `subscriptions` cục bộ (read model) + seed từ cấu hình

Notification giữ **bản sao cục bộ** của dữ liệu đăng ký trong `notification_db`. Consumer chỉ đọc
qua interface `ISubscriptionSource`, không biết dữ liệu do ai ghi vào.

| Giai đoạn | Ai **ghi** vào `subscriptions` | Consumer đọc qua |
|---|---|---|
| Phase 1 | `SubscriptionSeeder`: lúc startup, upsert danh sách `Notification:Seed:Subscriptions` từ cấu hình (`origin='seed'`) | `ISubscriptionSource` → `PostgresSubscriptionSource` |
| Phase 2 | `SubscriptionChangedConsumer`: nhận event từ Identity (`origin='identity'`), tắt seed | **không đổi** |

Khi đổi nguồn, chỉ thay **bên ghi**: tắt seeder, thêm một consumer mới. Consumer alert, selector,
planner và store **không phải viết lại**. Cột `origin` cho phép xóa sạch dữ liệu demo
(`DELETE ... WHERE origin='seed'`) khi Identity chạy thật.

Vì sao chọn read model cục bộ:
- **Tự chủ khi Identity sập:** cảnh báo môi trường vẫn được gửi. Với một hệ thống cảnh báo, đây là yêu cầu quan trọng nhất.
- **Không gọi đồng bộ giữa service** trên đường nóng. Mỗi alert chỉ là một query Postgres cục bộ.
- Đúng mô hình "database per service" mà kiến trúc đã chốt.

Lựa chọn thay thế:

| Phương án | Ưu | Nhược | Kết luận |
|---|---|---|---|
| **A. Read model cục bộ + seed (đề xuất)** | Tự chủ, đơn giản, test dễ | Dữ liệu trễ một chút so với Identity (eventual consistency); Phase 2 cần event đồng bộ (thêm vào Contracts) | Chọn |
| B. Gọi HTTP sang Identity mỗi alert | Luôn mới nhất | Identity chưa có; tạo phụ thuộc runtime; Identity sập thì mất cảnh báo; cần retry/circuit breaker | Bỏ |
| C. Danh sách người nhận chỉ trong `appsettings.json`, không có bảng | Nhanh nhất | Phase 2 phải viết lại; không có khóa ngoại cho `notifications`; Vue không có `user_id` để lọc | Bỏ |
| D. Identity publish alert đã "làm giàu" người nhận | Notification không cần biết đăng ký | Đẩy logic thông báo sang Identity; Alert → Identity → Notification thành chuỗi | Bỏ |

### 2.2 Lược đồ `subscriptions`

```sql
CREATE TABLE IF NOT EXISTS subscriptions (
  id            uuid        PRIMARY KEY,
  user_id       uuid        NOT NULL,
  email         text        NOT NULL,
  display_name  text        NOT NULL DEFAULT '',
  region_id     uuid        NOT NULL,                 -- Guid của RegionCatalog
  min_severity  text        NOT NULL DEFAULT 'warning'
                CHECK (min_severity IN ('warning','critical')),
  rule_ids      uuid[]      NULL,                     -- NULL = mọi luật; ngược lại chỉ các RuleId này
  enabled       boolean     NOT NULL DEFAULT true,
  origin        text        NOT NULL DEFAULT 'seed'   -- 'seed' | 'identity'
                CHECK (origin IN ('seed','identity')),
  created_at    timestamptz NOT NULL DEFAULT now(),
  updated_at    timestamptz NOT NULL DEFAULT now(),
  CONSTRAINT ux_subscriptions_user_region UNIQUE (user_id, region_id)
);
CREATE INDEX IF NOT EXISTS ix_subscriptions_region ON subscriptions (region_id) WHERE enabled;
```

- `UNIQUE(user_id, region_id)`: một người chỉ có một đăng ký cho mỗi vùng, nên mỗi đợt cảnh báo
  sinh tối đa một thông báo cho mỗi người.
- `min_severity`: thứ tự `warning < critical`. Đặt `critical` nghĩa là chỉ nhận cảnh báo nghiêm trọng.
- `rule_ids`: lọc theo luật. `NULL` (mặc định) nghĩa là nhận mọi luật.
- Không có bảng `users`. Notification không sở hữu người dùng, `user_id` chỉ để liên kết với Identity sau này.

### 2.3 Seed demo (cấu hình)

```json
"Notification": {
  "Seed": {
    "Enabled": true,
    "Subscriptions": [
      { "UserId": "c0000001-0000-4000-8000-000000000001", "Email": "alice@envirowatch.local", "Name": "Alice", "Region": "hanoi", "MinSeverity": "warning" },
      { "UserId": "c0000001-0000-4000-8000-000000000002", "Email": "bao@envirowatch.local",   "Name": "Bao",   "Region": "hanoi", "MinSeverity": "critical" },
      { "UserId": "c0000001-0000-4000-8000-000000000003", "Email": "chi@envirowatch.local",   "Name": "Chi",   "Region": "hcmc",  "MinSeverity": "warning" }
    ]
  }
}
```

- Dùng `Region` là **slug** cho dễ đọc. Seeder tra `RegionCatalog.FindBySlug`. Slug lạ, email sai
  cú pháp hoặc severity lạ thì **fail fast lúc startup** (`ValidateOnStart`), giống validator Scenario của Ingestion.
- Upsert theo `(user_id, region_id)`. `id` của subscription sinh tất định từ hai giá trị đó
  (UUID v5), nên restart không tạo bản ghi mới.
- **Seed chỉ thêm hoặc cập nhật, không xóa.** Bỏ một dòng khỏi cấu hình **không** xóa đăng ký trong DB (tránh mất dữ liệu ngoài ý muốn). Muốn tắt thì đặt `Enabled: false` trên dòng đó.
- *(Bước 2)* Địa chỉ demo **chỉ** dạng `@envirowatch.local` (điều kiện của chủ dự án). `.local` không phải domain công khai, nên không thành địa chỉ thật nếu lỡ trỏ SMTP ra ngoài. Test `Demo_subscribers_only_use_fake_envirowatch_local_addresses` đọc `appsettings.json` thật và đỏ nếu có địa chỉ khác.
- Bộ seed được chọn để Bước 3c có đủ ca: Alice (Hà Nội, warning) nhận cả hai mail; Bao (Hà Nội,
  critical) **không nhận** vì hai luật của kịch bản đều là `warning`; Chi (HCMC) **không nhận** vì khác vùng.

## 3. Idempotency (yêu cầu b)

### 3.1 Khóa: đợt cảnh báo (`AlertKey`), không phải `MessageId`

```
AlertKey = (RuleId, RegionId, Since)      với Since = event.Timestamp (UTC, cắt về micro giây)
```

- Alert.Worker gán `Timestamp = alert.Since`, tức thời điểm **bắt đầu đợt cảnh báo** (xem
  `AlertEventFactory`). Vì vậy khóa này giữ nguyên cho mọi bản sao của cùng một đợt:
  MassTransit giao lại, consumer retry, hay **publish lại thủ công cùng payload** (Bước 3b).
  Một đợt mới (resolve rồi raise lại) có `Since` mới, nên được gửi lại. Đây đúng là hành vi mong muốn.
- `MessageId` **không đủ**: publish lại thủ công, hoặc một bản sao do publisher retry, mang `MessageId` mới. `MessageId` vẫn được lưu để truy vết.
- Cắt `Since` về micro giây trong C#: `timestamptz` của Postgres chỉ lưu tới micro giây, còn
  `DateTimeOffset` có tick 100 ns. Nếu không cắt, giá trị so sánh trong C# sẽ lệch với giá trị đọc từ DB.

### 3.2 Cơ chế: ràng buộc UNIQUE + trạng thái từng lần gửi

Mỗi (người nhận, đợt cảnh báo) có **một dòng `notifications`** và **một dòng `notification_deliveries`**
cho kênh email (§4). Tạo bằng `INSERT ... ON CONFLICT DO NOTHING` trên khóa duy nhất. Sau đó chỉ
những delivery có trạng thái `pending` hoặc `failed` mới được gửi. Delivery đã `sent` thì bỏ qua.

```
Consume(evt):
  notice  = AlertNoticeFactory.From(evt)                 # §5.3 — không hợp lệ ⇒ log Warning + return (không retry)
  subs    = await subscriptions.GetEnabledForRegionAsync(notice.RegionId)
  targets = RecipientSelector.Select(notice, subs)       # vùng, severity, luật — thuần
  if targets rỗng: log Information; return
  await store.EnsurePlannedAsync(notice, targets, now)   # INSERT ON CONFLICT DO NOTHING; cooldown §7 quyết định
                                                         #   delivery mới là 'pending' hay 'suppressed'
  todo = await store.GetSendableAsync(notice.Key)        # status IN ('pending','failed')
  failures = 0
  foreach d in todo:                                     # §6.2 — một người lỗi không chặn người khác
      try   await sender.SendAsync(EmailRenderer.Render(notice, d.Recipient, d.Id)); store.MarkSent(d)
      catch PermanentSmtpError e:  store.MarkRejected(d, Redact(e))           # không retry
      catch transient e:           store.MarkFailed(d, Redact(e)); failures++
  log 1 dòng tổng kết
  if failures > 0: throw NotificationDeliveryException  # ⇒ MassTransit retry (§6.1); lần sau chỉ gửi lại người lỗi
```

Vì sao làm như vậy:
- Khóa nằm ở **từng người nhận**, không chỉ ở mức sự kiện. Khi retry, người đã nhận không bị gửi
  lại, chỉ người lỗi được thử lại. Yêu cầu (b) và (e) được giải bằng cùng một cơ chế.
- Trạng thái sống trong Postgres, nên restart container không làm mất khóa (giống `active_alerts` của Alert).

Lựa chọn thay thế:
- **Inbox theo `MessageId`** (bảng `inbox(message_id)`): không chặn được publish lại thủ công (3b), và không cho retry từng người. Bỏ.
- **Outbox/Inbox có sẵn của MassTransit** (`AddEntityFrameworkOutbox`): chỉ khử trùng theo `MessageId` và cần migrations EF. Để Phase 2.
- **Dedup chỉ trong bộ nhớ** (`MemoryCache`): mất khi restart. Bỏ.

### 3.3 Đồng thời và giới hạn đã biết

- Endpoint dùng `UsePartitioner` theo `RegionId` (*(Bước 2)* một partitioner dùng chung cho cả hai loại event, nên truy vấn cooldown của một vùng cũng không bị race), giống Alert. Hai bản sao của cùng một
  đợt cảnh báo không bao giờ được xử lý song song **trong một instance**. Phase 1 chỉ chạy một instance.
- **Exactly-once qua SMTP là không thể.** Nếu SMTP đã nhận mail nhưng container chết trước khi kịp
  `MarkSent`, lần giao lại sẽ gửi lần hai. Cửa sổ này chỉ vài mili giây. Chấp nhận và ghi rõ là hạn chế.
- *(Bước 2, điều kiện bổ sung 1)* **Claim nguyên tử đã làm ngay ở Phase 1**, vì sweeper (§6.3) và retry
  MassTransit là hai đường cùng gửi được một delivery. Mỗi claim là **một** câu
  `UPDATE notification_deliveries SET status='sending', attempts=attempts+1, claimed_at=@now ... WHERE ... AND
  (status IN ('pending','failed') OR (status='sending' AND claimed_at < @now - ClaimLease)) RETURNING ...`.
  Ở READ COMMITTED, câu UPDATE thứ hai trên cùng dòng chờ câu thứ nhất commit rồi đánh giá lại `WHERE` trên
  phiên bản mới (đã `sending`) nên không khớp. Sweeper chọn dòng bằng CTE `FOR UPDATE SKIP LOCKED`. Mọi
  `Mark*` có `AND status='sending'`. `attempts < MaxAttempts` nằm ngay trong `WHERE` của claim, áp chung cho
  hai đường. `sending` quá `ClaimLease` (worker chết giữa chừng) được claim lại.
  Test: `ClaimContentionTests` (20 claim đồng thời × 10 vòng ⇒ đúng 1 bên mỗi vòng; consumer + sweeper chạy
  song song với SMTP chậm 300 ms ⇒ đúng 1 mail). Đã thử đột biến (bỏ điều kiện trạng thái khỏi claim): cả
  3 test liên quan đều đỏ.

## 4. Kênh gửi và lược đồ bảng (yêu cầu c)

### 4.1 `notifications`: thông báo in-app (Vue dashboard đọc sau này)

```sql
CREATE TABLE IF NOT EXISTS notifications (
  id               uuid        PRIMARY KEY,
  user_id          uuid        NOT NULL,
  subscription_id  uuid        NOT NULL REFERENCES subscriptions(id),
  region_id        uuid        NOT NULL,
  rule_id          uuid        NOT NULL,
  alert_since      timestamptz NOT NULL,              -- AlertKey.Since
  kind             text        NOT NULL CHECK (kind IN ('single','composite')),
  severity         text        NOT NULL CHECK (severity IN ('warning','critical')),
  title            text        NOT NULL,              -- = subject email (đã làm sạch)
  body             text        NOT NULL,              -- bản plain text (đã làm sạch)
  payload          jsonb       NOT NULL,              -- AlertNotice có cấu trúc (conditions, advice...) để Vue tự render
  source_message_id uuid       NULL,                  -- MessageId MassTransit của lần nhận đầu, để truy vết
  created_at       timestamptz NOT NULL,
  read_at          timestamptz NULL,                  -- NULL = chưa đọc
  CONSTRAINT ux_notifications_alert_user UNIQUE (rule_id, region_id, alert_since, user_id)
);
CREATE INDEX IF NOT EXISTS ix_notifications_user_unread
  ON notifications (user_id, created_at DESC) WHERE read_at IS NULL;
```

- **Thông báo in-app luôn được tạo**, kể cả khi email bị cooldown (§7) hoặc gửi lỗi. Người dùng vẫn thấy cảnh báo trên dashboard.
- `title` và `body` lưu bản **đã render** (plain text), để lịch sử không đổi khi template thay đổi.
  `payload` lưu dữ liệu có cấu trúc để Vue render theo ý mình. Vue phải escape khi hiển thị (Vue mặc định đã escape với `{{ }}`).

### 4.2 `notification_deliveries`: bản ghi gửi theo kênh

```sql
CREATE TABLE IF NOT EXISTS notification_deliveries (
  id               uuid        PRIMARY KEY,           -- dùng làm Message-Id email: <id@envirowatch.local>
  notification_id  uuid        NOT NULL REFERENCES notifications(id) ON DELETE CASCADE,
  channel          text        NOT NULL DEFAULT 'email' CHECK (channel IN ('email')),
  recipient        text        NOT NULL,              -- email lúc gửi (snapshot). KHÔNG bao giờ log nguyên văn
  recipient_name   text        NOT NULL DEFAULT '',   -- (Bước 2) bản chụp email để sweeper gửi lại đúng nội dung
  subject          text        NOT NULL,              -- (Bước 2)
  body_text        text        NOT NULL,              -- (Bước 2)
  body_html        text        NOT NULL,              -- (Bước 2)
  alert_tag        text        NOT NULL,              -- (Bước 2) giá trị header X-EnviroWatch-Alert
  status           text        NOT NULL
                   CHECK (status IN ('pending','sending','sent','failed','rejected','suppressed','abandoned')),
  attempts         integer     NOT NULL DEFAULT 0,    -- tăng lúc CLAIM (cả consumer lẫn sweeper)
  detail           text        NULL,                  -- (Bước 2, thay last_error) lỗi đã Redact HOẶC lý do suppressed/abandoned
  created_at       timestamptz NOT NULL,
  last_attempt_at  timestamptz NULL,
  claimed_at       timestamptz NULL,                  -- (Bước 2) lease của trạng thái 'sending'
  sent_at          timestamptz NULL,
  CONSTRAINT ux_deliveries_notification_channel UNIQUE (notification_id, channel)
);
CREATE INDEX IF NOT EXISTS ix_deliveries_open
  ON notification_deliveries (created_at) WHERE status IN ('pending','failed','sending');
CREATE INDEX IF NOT EXISTS ix_deliveries_sent
  ON notification_deliveries (sent_at) WHERE status = 'sent';
```

| status | Nghĩa | Còn gửi nữa không |
|---|---|---|
| `pending` | Vừa lập kế hoạch, chưa thử lần nào | Có |
| `sending` | *(Bước 2)* Đã được claim nguyên tử, đang gửi. Quá `ClaimLease` thì được claim lại | Chỉ bên đã claim |
| `sent` | SMTP đã nhận (`250 OK`) | Không |
| `failed` | Lỗi tạm thời (kết nối, timeout, 4xx) | Có: MassTransit retry, sau đó `RetrySweeper` (§6.3) |
| `rejected` | Lỗi vĩnh viễn (5xx với người nhận, ví dụ `550 mailbox unavailable`) | Không |
| `suppressed` | Bị cooldown (§7). In-app vẫn có. `detail` ghi rõ `cooldown: email for rule '<code>' in <slug> already sent at <UTC> (cooldown <dur>)` | Không |
| `abandoned` | Hết `MaxAttempts` (đặt ngay ở lần lỗi cuối) hoặc quá `MaxAge` (sweeper); `detail` = lý do + lỗi cuối | Không |

- Tách deliveries ra bảng riêng (thay vì thêm cột `email_status` vào `notifications`) để Phase 2
  thêm kênh khác chỉ bằng một giá trị `channel` mới, không phải sửa bảng.
- Email lấy từ SMTP thông qua `IEmailSender` (§5.4). Host, cổng và `From` lấy từ cấu hình `Smtp:*` (đã có trong compose: `mailhog:1025`).

### 4.3 Vì sao bootstrap bằng `CREATE TABLE IF NOT EXISTS` (giống Alert)

- `notification_db` đã có bảng `SchemaMarkers` từ Phase 0. `EnsureCreatedAsync()` thấy database
  có bảng thì **không làm gì**, nên các bảng mới sẽ không bao giờ được tạo. Alert đã gặp đúng lỗi này.
- EF Core migrations cần tool `dotnet-ef`, mà tool này chưa được phép cài.
- `NotificationDbBootstrapper` giữ `EnsureCreatedAsync()` (cho DB mới) và thêm một khối SQL
  idempotent. Chạy được trên DB trống, DB Phase 0, và DB đã có bảng Phase 1. Có test chạy hai lần liên tiếp.
- TODO Phase 2: chuyển sang migrations cùng lúc với Alert (`docs/alert-service-design.md` §9.2).

## 5. Nội dung email (yêu cầu d)

### 5.1 Dữ liệu mà contract **không** có, và cách lấy

| Cần cho email | `AlertTriggered` | `CompositeAlertTriggered` | Lấy ở đâu |
|---|---|---|---|
| Tên vùng, quốc gia | chỉ `RegionId` | chỉ `RegionId` | `RegionCatalog.FindById` (Contracts) ✅ |
| Giá trị, ngưỡng | ✅ `Value`, `Threshold` | ✅ từng `Conditions[i]` | event |
| Comparator | ❌ | ✅ `Comparator` | luật đơn: **bảng cục bộ** (cả 7 luật đơn đều `>=`) |
| **Tên luật** (`Unhealthy air quality`) | ❌ | ❌ | **⚠️ câu hỏi mở 1 (§12)** |
| Advice | ❌ | ✅ `Advice` | luật đơn: **⚠️ câu hỏi mở 1** |
| Đơn vị, tên hiển thị metric | ❌ | ❌ | bảng cục bộ `MetricDisplay` (13 metric) |

**Theo QUY TẮC 6, contract không bị sửa.** Đề xuất mặc định (chờ duyệt, câu hỏi 1):
`Domain/AlertRuleDisplay.cs` trong Notification là bảng **đông cứng** `RuleId → (code, name,
comparator, advice)`, chép từ `AlertRuleCatalog`/`AlertRuleIds` của Alert. Bảng này được bảo vệ bởi:
- một test đông cứng trong `Notification.Worker.Tests` (11 Guid, giá trị cố định);
- một test **đối chiếu chéo** trong `tests/EnviroWatch.IntegrationTests`, reference cả hai worker
  và assert hai bảng khớp từng trường. Đặt ở đó để `Notification.Worker.Tests` không phụ thuộc `Alert.Worker`.

`RuleId` lạ (ví dụ Alert thêm luật thứ 12 mà Notification chưa cập nhật): **vẫn gửi**, vì không được
nuốt cảnh báo an toàn. Dùng tên chung `Environmental alert`, comparator `>=`, bỏ dòng advice với luật đơn, và log Warning.

### 5.2 Mẫu (tiếng Anh)

Subject:

```
[EnviroWatch] WARNING: Unhealthy air quality in Hanoi
[EnviroWatch] WARNING: Respiratory risk (polluted + humid air) in Hanoi
```

Body plain text, luật đơn:

```
Hello Alice,

Unhealthy air quality has been detected in Hanoi, Vietnam.

  Severity:  Warning
  Since:     2026-11-05 08:15 UTC
  Reading:   AQI 162 (threshold >= 151)

What to do: Limit prolonged outdoor activity; sensitive groups should stay indoors.

You are receiving this because you subscribed to EnviroWatch alerts for Hanoi.
Reference: 7f3c…  (notification id)
```

Body plain text, composite (liệt kê mọi điều kiện thành phần):

```
  Severity:  Warning
  Since:     2026-11-05 08:15 UTC
  Conditions (all met at the same time):
    - AQI 162 (threshold >= 101)
    - Humidity 92 % (threshold >= 85 %)

What to do: Humid, polluted air is harder on the lungs; people with asthma or COPD should stay indoors.
```

- Email là `multipart/alternative`: bản **text** ở trên cộng bản **HTML** cùng nội dung (bảng
  điều kiện). Mọi giá trị chèn vào HTML đi qua `WebUtility.HtmlEncode`. Không ảnh, không link ngoài, không JavaScript.
- Số được format bằng `InvariantCulture` và số chữ số thập phân theo metric (`aqi` 0, `temperature` 1, …, cùng bảng `decimals` của Ingestion §4.1).
- Thời điểm hiển thị bằng **UTC** (`yyyy-MM-dd HH:mm 'UTC'`), vì `RegionCatalog` không có múi giờ (câu hỏi 5).
- Header thêm: `Message-Id: <{delivery_id}@envirowatch.local>` (retry giữ nguyên Message-Id) và
  `X-EnviroWatch-Alert: {rule_code}; region={slug}` (giá trị từ bảng tin cậy) để kiểm chứng ở Bước 3.

### 5.3 Không nhúng dữ liệu nhạy cảm, chống chèn HTML và header

Nguyên tắc: **whitelist trước, escape sau** (phòng thủ hai lớp).

| Trường từ event | Xử lý | Không hợp lệ thì |
|---|---|---|
| `RegionId` | Phải có trong `RegionCatalog`. Tên vùng lấy từ catalog, **không** từ event | Log Warning, bỏ message (không retry) |
| `RuleId` | Tra `AlertRuleDisplay`; tên luật lấy từ bảng | Tên chung (§5.1), vẫn gửi |
| `Severity` | Phải ∈ {`warning`, `critical`} (so khớp chính xác) | Bỏ message: không lọc được theo `min_severity` |
| `Metric` | Phải ∈ `EnviroMetrics.All` | Bỏ message |
| `Comparator` | Phải ∈ {`>=`, `>`, `<=`, `<`} | Bỏ message |
| `Value`, `Threshold` | `double.IsFinite`; format invariant | Bỏ message |
| `Conditions` | 1..8 phần tử | Bỏ message |
| `Advice` (chuỗi tự do duy nhất) | Bỏ mọi ký tự điều khiển (Unicode `Cc`/`Cf`, gồm CR, LF, TAB, U+2028/2029), gộp khoảng trắng, cắt 500 ký tự; `HtmlEncode` trong bản HTML; **không bao giờ** đưa vào header | Rỗng thì bỏ dòng "What to do" |
| `Timestamp` | Đổi sang UTC; không được ở tương lai quá 5 phút | Bỏ message |

- Subject chỉ ghép từ **giá trị tin cậy**: severity đã whitelist, tên luật từ bảng, tên vùng từ
  catalog. Không có chuỗi tự do nào của event vào header. Thêm vào đó, MimeKit tự encode header
  (RFC 2047), và `EmailRenderer` vẫn chạy bộ làm sạch trên subject như lớp thứ ba.
- Người nhận chỉ nằm ở `To` của **chính mình**. Mỗi người một email riêng: không CC/BCC, không lộ người nhận khác.
- **Không nhúng:** `user_id`, email của người khác, connection string, `MessageId`, nguồn dữ liệu nội bộ. `RegionId`/`RuleId` cũng không xuất hiện trong thân mail; chỉ có id thông báo làm mã tham chiếu.
- "Dữ liệu rác thì bỏ, không retry" khớp với cách Alert xử lý metric lạ: retry không sửa được nội dung message.

### 5.4 Interface gửi

```csharp
public interface IEmailSender
{
    Task SendAsync(OutgoingEmail email, CancellationToken ct);   // ném SmtpTransientException | SmtpPermanentException
}
public sealed record OutgoingEmail(Guid DeliveryId, string To, string ToName, string Subject, string TextBody, string HtmlBody);
```

- *(Bước 2)* **Chặn địa chỉ người nhận trước khi dựng `MailboxAddress`**: `MimeMessageFactory` chỉ nhận
  addr-spec đơn giản (không ký tự điều khiển, không `"`, `<>`, `,;`, dấu cách, `()\`), sai thì
  `PermanentEmailException` ⇒ `rejected`. Lý do: **GHSA-g7hc-96xr-gvvx** — MimeKit ≤ 4.15.0 chấp nhận CR/LF trong
  quoted local-part và `SmtpClient` ghi nguyên vào `RCPT TO` ⇒ chèn lệnh SMTP. Repo đang dùng MimeKit/MailKit
  **4.8.0** (bị ảnh hưởng). Validator seed chặn cùng quy tắc lúc startup; lớp chặn ở factory bảo vệ cả dữ liệu
  Phase 2 từ Identity. Test: `Factory_rejects_unsafe_recipient_addresses_as_permanent`. Nâng package: §13.3.
- `SmtpEmailSender` (MailKit): connect → send → disconnect cho mỗi mail. Mở kết nối lại mỗi lần
  là đơn giản và đủ, vì lưu lượng thấp (tối đa vài chục mail mỗi đợt cảnh báo). Timeout `Smtp:Timeout`.
- Phân loại lỗi: `SmtpCommandException` với mã 5xx cho **người nhận** (`RecipientNotAccepted`) là
  lỗi vĩnh viễn. Mọi lỗi khác (socket, timeout, 4xx, `SmtpProtocolException`, 5xx của server như
  `MailboxBusy`) là lỗi tạm thời.
- Bước 2 dùng `RecordingEmailSender` giả (ghi lại mail, có thể lập trình để lỗi theo từng địa chỉ).

## 6. Lỗi và thử lại (yêu cầu e)

### 6.1 Retry của MassTransit (ngắn hạn)

```csharp
cfg.ReceiveEndpoint("notification-alerts", e =>
{
    e.ConcurrentMessageLimit = 4;
    e.UseMessageRetry(r =>
    {
        r.Intervals(TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30),
                    TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(120));   // 5 lần, tổng ~3 phút 50 giây
        r.Handle<NotificationDeliveryException>();   // SMTP lỗi tạm thời
        r.Handle<NpgsqlException>();                  // Postgres chập chờn
        r.Handle<TimeoutException>();
    });
    e.ConfigureConsumer<AlertTriggeredConsumer>(ctx, c => c.Message<AlertTriggered>(m => m.UsePartitioner(4, p => AlertKey.Of(p.Message).PartitionKey)));
    e.ConfigureConsumer<CompositeAlertTriggeredConsumer>(ctx, /* tương tự */);
});
```

- **Một queue cho cả hai event** (`notification-alerts`, tên tường minh giống `alert-measurement-recorded`
  của Alert). Hết retry thì MassTransit chuyển message sang **`notification-alerts_error`** và
  publish `Fault<T>`. Các delivery tương ứng giữ trạng thái `failed` trong DB.
- Backoff tăng dần, đủ dài để qua một lần MailHog/SMTP restart ngắn, nhưng không giữ slot consumer quá 4 phút.
- **Không dùng `UseDelayedRedelivery`**: cần plugin `rabbitmq_delayed_message_exchange`, mà image
  `rabbitmq:3.13-management-alpine` không có. Cài plugin là thay đổi hạ tầng. Thay vào đó dùng sweeper (§6.3).
- Mỗi lần retry, consumer chạy lại từ đầu và **đọc lại trạng thái từ DB**: người đã `sent` bị bỏ qua.

### 6.2 Một người nhận lỗi không chặn người khác

Vòng gửi bắt lỗi theo **từng delivery** (pseudocode §3.2). Người A lỗi thì B và C vẫn được gửi
và đánh dấu `sent` **trước khi** consumer ném exception để kích hoạt retry. Lần retry chỉ còn A
trong `GetSendableAsync`. Test bắt buộc: `One_failing_recipient_does_not_block_others`.

### 6.3 Phục hồi dài hạn: `RetrySweeper` (BackgroundService)

Khi SMTP sập lâu hơn ~4 phút, message đã vào `_error` và các delivery nằm ở `failed`. Sweeper giúp
hệ thống **tự phục hồi khi SMTP sống lại**, không cần thao tác tay trên error queue:

```
mỗi Notification:RetrySweep:Interval (mặc định 00:05:00):
  rows = deliveries WHERE status='failed'
                     AND last_attempt_at < now() - Interval
  foreach d in rows:
      if d.attempts >= Delivery:MaxAttempts (10) or d.created_at < now() - Delivery:MaxAge (06:00:00): MarkAbandoned(d)
      else: claim nguyên tử (SKIP LOCKED) → gửi BẢN CHỤP subject/body đã lưu ở delivery (Bước 2) → MarkSent / MarkFailed / MarkRejected
```

- Nguồn sự thật là **DB, không phải error queue**. Message trong `_error` vẫn được giữ để theo dõi.
  Nếu đem chuyển nó về queue chính thì cũng an toàn (consumer idempotent, delivery đã `sent` thì bỏ qua).
- `MaxAge` 6 giờ: cảnh báo cũ hơn 6 giờ không còn giá trị hành động, thà bỏ còn hơn gửi muộn gây hiểu nhầm.
- Ca sweeper **không** cứu được: message vào `_error` **trước khi** kịp ghi `notifications`
  (ví dụ Postgres sập suốt cả chuỗi retry). Khi đó phải chuyển message trong `_error` về queue chính
  bằng tay (RabbitMQ UI hoặc Management API). Thao tác này an toàn vì consumer idempotent. Ghi trong runbook ở CLAUDE.md.

Lựa chọn thay thế:
- Chỉ dùng error queue và chuyển tay: không đạt yêu cầu "bật lại thì hệ thống phục hồi". Bỏ.
- Retry MassTransit thật dài (ví dụ 30 phút): giữ slot consumer, chặn các cảnh báo khác trong cùng partition. Bỏ.
- Delayed redelivery bằng plugin RabbitMQ: cần đổi image hoặc bật plugin. Để Phase 2.

## 7. Giới hạn tần suất (yêu cầu f)

Alert đã chống báo trùng theo đợt. Lượng mail tối đa cho một người trên một vùng vì vậy bị chặn bởi
số luật (11), chứ không bởi số measurement. Rủi ro còn lại là **chập chờn**: một luật raise → resolve
→ raise liên tục quanh ngưỡng (ví dụ AQI dao động 149–153 mỗi 15 phút).

**Đề xuất đơn giản nhất đủ dùng: cooldown theo (người nhận, vùng, luật).**

- Khi lập kế hoạch một delivery email mới: nếu đã có email `sent` cho **cùng subscription và cùng
  `rule_id`** trong `Notification:EmailCooldown` (mặc định **60 phút**), delivery mới nhận trạng thái
  `suppressed` thay vì `pending`. **Thông báo in-app vẫn được tạo.**
- Luật khác hoặc vùng khác không bị ảnh hưởng. Ví dụ `aqi-very-unhealthy` (critical) vẫn gửi ngay cả khi `aqi-unhealthy` vừa gửi, vì leo thang mức độ không được bị chặn.
- `00:00:00` thì tắt cooldown.
- Truy vấn dùng index sẵn có. Đặt trong `NotificationPlanner` (thuần, nhận "lần gửi gần nhất" làm input), nên test được không cần DB.

Để Phase 2: giới hạn tổng N mail/giờ cho mỗi người, digest gộp nhiều cảnh báo vào một mail, giờ yên lặng ban đêm.

## 8. Resolved (yêu cầu g)

**Đã quyết: không có `AlertResolved`, nên Notification KHÔNG gửi mail "đã hết cảnh báo".**

- Alert chỉ ghi `alert_events(type='resolved')` và log, không có gì ra bus (`docs/alert-service-design.md` §9.1).
- Thông báo in-app trong `notifications` **không** tự đánh dấu "đã hết". Dashboard muốn biết trạng thái hiện tại thì phải hỏi Alert hoặc Environmental (Phase 2).
- Hệ quả cho cooldown: Notification không biết lúc nào đợt cảnh báo kết thúc. Cooldown chỉ dựa vào thời điểm gửi.
- Phase 2: nếu thêm `AlertResolved` vào Contracts thì thêm một consumer, cập nhật `notifications.resolved_at` và (tùy chọn) gửi mail. Không đụng code hiện tại.

## 9. Cấu hình và log (yêu cầu h)

### 9.1 Khóa cấu hình

| Khóa | Mặc định | Biến môi trường (compose) | Ghi chú |
|---|---|---|---|
| `ConnectionStrings:Default` | `notification_db` local | `ConnectionStrings__Default` (đã có) | |
| `RabbitMq:Host/Username/Password` | localhost/guest/guest | `RabbitMq__*` (đã có) | |
| `Smtp:Host` | `localhost` | `Smtp__Host: mailhog` (đã có) | |
| `Smtp:Port` | `1025` | `Smtp__Port: 1025` (đã có) | |
| `Smtp:From` | `no-reply@envirowatch.local` | — | |
| `Smtp:FromName` | `EnviroWatch Alerts` | — | mới |
| `Smtp:UseStartTls` | `false` | — | MailHog không có TLS. SMTP thật thì bật |
| `Smtp:Username` / `Smtp:Password` | rỗng | — | rỗng thì không AUTH. **Không bao giờ log** |
| `Smtp:Timeout` | `00:00:10` | — | mới |
| `Notification:EmailCooldown` | `01:00:00` | `Notification__EmailCooldown: ${NOTIFICATION_EMAIL_COOLDOWN:-01:00:00}` | mới, §7 |
| `Notification:RetrySweep:Interval` | `00:05:00` | `Notification__RetrySweep__Interval: ${NOTIFICATION_RETRY_SWEEP_INTERVAL:-00:05:00}` | mới, §6.3 |
| `Notification:Delivery:MaxAttempts` | `10` | — | *(Bước 2, đổi tên)* áp CHUNG cho consumer và sweeper |
| `Notification:Delivery:MaxAge` | `06:00:00` | — | *(Bước 2, đổi tên)* |
| `Notification:Delivery:ClaimLease` | `00:02:00` | — | *(Bước 2, mới)* > `Smtp:Timeout` |
| `Notification:RetrySweep:Enabled` / `BatchSize` | `true` / `50` | — | *(Bước 2, mới)* |
| `Notification:Seed:Enabled` | `true` | `Notification__Seed__Enabled: ${NOTIFICATION_SEED_ENABLED:-true}` | mới, §2.3 |
| `Notification:Seed:Subscriptions` | 3 dòng demo | — (mảng, chỉ trong `appsettings.json`) | |

- Giữ section `Smtp` ở cấp gốc (không chuyển vào `Notification:Smtp`), vì compose đã dùng `Smtp__Host` và `Smtp__Port`.
- `.env.example` thêm 3 biến `NOTIFICATION_*` (không có bí mật). `.env` thật **không ai đọc hay sửa** thay chủ dự án.
- Validator `ValidateOnStart`: `Port` 1..65535, `From` là địa chỉ hợp lệ, `Timeout > 0`, `EmailCooldown ≥ 0`, `Interval ≥ 30s`, seed hợp lệ (§2.3).

### 9.2 Log, che email

- `EmailMask.Mask("alice@envirowatch.local")` → `a***@envirowatch.local`: giữ ký tự đầu của local
  part và domain. Local part chỉ có một ký tự thì thành `*@domain`. Chuỗi không phải email thì thành `***`.
- Log luôn kèm `subscription_id` (Guid) để truy vết mà không cần địa chỉ.
- `Redact(string)`: thay **mọi chuỗi trông như email** bằng bản đã che (regex) trong message lỗi
  SMTP trước khi log hoặc ghi `detail`. Ví dụ server trả `550 <alice@x.test>: Recipient rejected`.
- Không bật protocol logger của MailKit (nó in lệnh `RCPT TO:<…>` và có thể cả AUTH).
- Mỗi sự kiện ghi đúng **1 dòng Information**, ví dụ:
  `AlertTriggered aqi-unhealthy (warning) Hanoi since 08:15Z: 1 recipient(s) — 1 sent, 0 failed, 0 suppressed, 0 skipped(already sent)`.
  Chi tiết từng người nhận (đã che email) ở mức Debug.
- Có test `EmailMaskTests` và một test dựng DI thật với log level Trace, assert không dòng log nào chứa địa chỉ đầy đủ (giống `TokenLeakTests` của Ingestion).

## 10. Cấu trúc code, package và kế hoạch test (yêu cầu i)

### 10.1 Cấu trúc (giống Alert: `Domain/` thuần)

```
EnviroWatch.Notification.Worker/
  Program.cs                       # DI, MassTransit endpoint, bootstrapper, seeder
  NotificationOptions.cs  SmtpOptions.cs  (+ validator)
  Domain/                          # thuần: không MassTransit, không EF, không MailKit
    AlertKey.cs  AlertNotice.cs  AlertNoticeFactory.cs   # validate + chuẩn hóa 2 event
    AlertRuleDisplay.cs            # RuleId → name/advice/comparator (câu hỏi 1)
    MetricDisplay.cs               # 13 metric: tên hiển thị, đơn vị, số chữ số thập phân
    Subscription.cs  ISubscriptionSource.cs  RecipientSelector.cs
    NotificationPlanner.cs         # idempotency + cooldown → danh sách delivery cần tạo
    DeliveryStatus.cs  INotificationStore.cs
    EmailRenderer.cs  TextSanitizer.cs  EmailMask.cs  OutgoingEmail.cs  IEmailSender.cs
    AlertNotificationService.cs    # luồng §3.2, nhận interface
    InMemory/                      # store/source trong bộ nhớ cho test Bước 2
  Data/
    NotificationDbContext.cs  NotificationDbBootstrapper.cs  *Entity.cs
    PostgresSubscriptionSource.cs  EfNotificationStore.cs  SubscriptionSeeder.cs
  Messaging/
    AlertTriggeredConsumer.cs  CompositeAlertTriggeredConsumer.cs   # vỏ mỏng
  Email/
    SmtpEmailSender.cs             # MailKit
  Hosting/
    RetrySweeper.cs
```

### 10.2 Package

**Không cần package mới.** Worker đã có MassTransit (gồm test harness), EF Core, Npgsql, MailKit
4.8.0 (gồm MimeKit). Project test thấy các package đó qua project reference, giống `Alert.Worker.Tests`.
Riêng test đối chiếu chéo ở `tests/EnviroWatch.IntegrationTests` chỉ thêm **ProjectReference** tới
hai worker, không thêm package (câu hỏi 1).

### 10.3 Bước 2: logic thuần + harness, **không RabbitMQ/MailHog thật**

Sender giả `RecordingEmailSender`; bus là `AddMassTransitTestHarness` (in-memory); store/source trong bộ nhớ.

| # | Test | Yêu cầu |
|---|---|---|
| 1 | `AlertTriggered` Hà Nội aqi=162 → đúng 1 mail cho Alice: subject `[EnviroWatch] WARNING: Unhealthy air quality in Hanoi`, thân có `Hanoi, Vietnam`, `AQI 162`, `>= 151`, advice, thời điểm UTC | bắt buộc |
| 2 | `CompositeAlertTriggered` respiratory-risk → mail liệt kê **cả 2** điều kiện (AQI 162 ≥ 101, Humidity 92 % ≥ 85 %) và advice | bắt buộc |
| 3 | Cùng một event giao **3 lần** (harness, 3 `MessageId` khác nhau) → **1 mail**, 1 notification, 1 delivery `sent` | bắt buộc |
| 4 | Người đăng ký vùng khác (Chi, HCMC) → 0 mail; `min_severity=critical` (Bao) không nhận warning nhưng nhận critical; `rule_ids` lọc đúng; `enabled=false` không nhận | bắt buộc |
| 5 | 3 người nhận, sender lỗi với người thứ 2 → người 1 và 3 `sent`, người 2 `failed`, consumer ném để retry; lần chạy lại chỉ gửi người 2 | bắt buộc |
| 6 | `Advice` chứa `<script>alert(1)</script>` và `\r\nBcc: evil@x.test` → bản HTML đã encode, không có header `Bcc` hay header lạ nào trong MIME đã serialize, subject không có CR/LF | bắt buộc |
| 7 | `Metric`/`Severity`/`Comparator` chứa CRLF hoặc HTML → message bị bỏ, 0 mail, log Warning, **không** retry | bắt buộc |
| 8 | Lỗi vĩnh viễn (5xx người nhận) → `rejected`, không ném, không retry | |
| 9 | Cooldown: cùng luật, đợt mới sau 10 phút → in-app có, email `suppressed`; luật khác → gửi; cooldown `0` → gửi | |
| 10 | `RuleId` lạ → vẫn gửi với tên chung; `RegionId` lạ → bỏ | |
| 11 | `AlertKey` cắt micro giây: hai `Timestamp` lệch < 1 µs cho cùng khóa | |
| 12 | `EmailMask`/`Redact` + test log Trace không lộ email | |
| 13 | `AlertRuleDisplay` đông cứng (11 Guid); `MetricDisplay` phủ đủ `EnviroMetrics.All` | |
| 14 | Seed validator: slug lạ, email sai, severity lạ → fail fast | |
| 15 | Sweeper: `failed` được gửi lại; quá `MaxAttempts`/`MaxAge` → `abandoned` | |

**Test trên Postgres thật, cô lập (QUY TẮC 4)**, đề xuất làm luôn ở Bước 2 (câu hỏi 3), cần
`docker compose up -d postgres`:
- `PostgresTestDatabase` riêng: `notification_test_<guid>` (có sẵn bảng `"SchemaMarkers"` để tái hiện Phase 0), `DROP DATABASE … WITH (FORCE)` khi xong. **Không bao giờ** chạm `notification_db`.
- Ca: bootstrapper chạy 2 lần không lỗi; `ON CONFLICT` thật chặn trùng (3 lần → 1 dòng); trạng thái delivery qua restart (DbContext mới); seeder upsert idempotent; truy vấn cooldown.

### 10.4 Bước 3: test với hạ tầng thật, vẫn cô lập

- **RabbitMQ:** `RabbitMqTestVirtualHost` riêng `envirowatch-test-<guid>` (như Alert). Container notification-worker ở vhost `/` không thấy gì.
- **SMTP/MailHog:** test `SmtpEmailSender` thật gửi tới địa chỉ có **domain riêng mỗi lần chạy**
  `…@nt-<guid>.test`. Lấy mail bằng MailHog API `GET /api/v2/search?kind=to&query=nt-<guid>.test`
  và **xóa đúng từng mail đó** bằng `DELETE /api/v1/messages/{ID}`. Không bao giờ gọi `DELETE /api/v1/messages` (xóa sạch hộp thư).
- Kiểm tra cuối: không còn database `notification_test_%`, vhost `envirowatch-test-%`, hay mail `@nt-*.test` nào.

## 11. Kế hoạch kiểm chứng end-to-end (Bước 3)

Mọi file compose tạm đặt trong `.tmp/` của dự án và xóa sau khi xong. Không sửa `docker-compose.yml` cho mục đích demo.

**3a. Một `AlertTriggered` thủ công cho Hà Nội**
1. `docker compose up -d --build postgres rabbitmq mailhog notification-worker`. Chờ log "bus started" và kiểm tra queue `notification-alerts` có binding tới exchange `EnviroWatch.Contracts.Events:AlertTriggered`.
2. Publish qua RabbitMQ Management API (`POST /api/exchanges/%2F/EnviroWatch.Contracts.Events:AlertTriggered/publish`) một envelope MassTransit JSON: `messageType: ["urn:message:EnviroWatch.Contracts.Events:AlertTriggered"]`, `RegionId` Hà Nội, `RuleId` aqi-unhealthy, aqi 162/151, `Timestamp` cố định.
   (Giả định đây là cách đã dùng ở Alert 3c, vì repo không ghi lại lệnh cụ thể. Nếu khác, tôi sẽ làm theo cách anh/chị chỉ.)
3. Báo cáo: số mail trong MailHog qua API (`GET /api/v2/search?kind=containing&query=X-EnviroWatch-Alert`), in **tiêu đề** và **người nhận đã che**; `SELECT` đếm và nội dung `notifications` / `notification_deliveries` (status, attempts) của khóa đó.

**3b. Dedup và lỗi**
1. Publish lại **đúng payload** đó 3 lần → MailHog vẫn 1 mail; `notifications` vẫn 1 dòng; log ghi `skipped(already sent)`.
2. `docker compose stop mailhog` → publish một đợt **mới** (`Timestamp` khác). Báo: số lần retry trong log (5), delivery `failed` với `attempts`, số message trong `notification-alerts_error` (Management API).
3. `docker compose start mailhog`. Để kiểm chứng nhanh, tạm đặt `RetrySweep:Interval=00:00:30` bằng `.tmp/compose.notification-3b.yml`. Báo: delivery chuyển `sent`, MailHog có đúng 1 mail cho đợt đó, `attempts` cuối cùng.
4. Message còn lại trong `_error`: báo số lượng, **hỏi trước khi purge** (câu hỏi 8).

**3c. End-to-end thật: ingestion + alert + notification**
1. Kịch bản Hà Nội `aqi=162, humidity=92` qua `Ingestion:Scenario` (file `.tmp/compose.scenario.yml`, như Ingestion 3c), `PollInterval` tạm 1 phút để rút ngắn thời gian.
2. Kỳ vọng: Alert raise **đúng 1** `AlertTriggered` aqi-unhealthy và **đúng 1** `CompositeAlertTriggered` respiratory-risk. Notification: **Alice nhận đúng 2 mail**, Bao 0 (critical-only), Chi 0 (HCMC), **không mail nào cho vùng khác**.
3. Để vài chu kỳ chạy tiếp (publish lặp) → không mail mới. Gỡ scenario → Alert ghi 2 dòng `resolved` → **không mail mới**.
4. Dọn **chỉ dòng của kịch bản**:
   - `notification_db`: `notifications`/`deliveries` có `region_id`=Hà Nội và `alert_since` trong khung giờ chạy kịch bản.
   - `alert_db`: `alert_events` của 2 luật đó trong khung giờ.
   - MailHog: xóa theo ID các mail của 3a–3c.
   Liệt kê số dòng trước khi xóa.
5. Khôi phục ingestion chu kỳ 15 phút (bỏ file override, `up -d` lại `ingestion-worker`), xóa `.tmp/` mình tạo.

Lưu ý: chạy `Simulated` thì các vùng khác có thể tự raise cảnh báo thật (ví dụ UV cao buổi trưa).
Mail đó gửi cho người đăng ký đúng vùng thì là hành vi đúng. Kiểm chứng "không mail cho vùng khác"
được hiểu là: không mail nào **về Hà Nội** tới người không đăng ký Hà Nội, và Chi chỉ nhận mail về HCMC.

## 12. Câu hỏi mở (mỗi câu có đề xuất mặc định)

1. **Tên luật / advice luật đơn / comparator không có trong contract** (QUY TẮC 6, nên tôi dừng để hỏi).
   **Mặc định:** bảng đông cứng `AlertRuleDisplay` trong Notification (chép từ Alert) + test đối chiếu
   chéo trong `tests/EnviroWatch.IntegrationTests` (thêm ProjectReference tới hai worker). Không đổi Contracts.
   Thay thế: (B) chuyển metadata luật (Guid + code + name + advice) lên `EnviroWatch.Contracts` thành
   `AlertRuleCatalog` dùng chung như `RegionCatalog`. Đây là thêm mới, không sửa event, nhưng vẫn là
   thay đổi Contracts phải báo nhóm, và Alert phải refactor theo. (C) Thêm `RuleName`/`Advice` vào
   `AlertTriggered`: sửa contract đông cứng, **không đề xuất**.
2. **Seed người nhận**: 3 người demo ở §2.3 (`@envirowatch.local`), `Seed:Enabled=true` cả trong compose (Production) cho Phase 1. **Mặc định: đồng ý.**
3. **Test Postgres cô lập (`notification_test_<guid>`) làm luôn ở Bước 2** (chỉ cần `postgres` chạy, chưa chạm RabbitMQ/MailHog). **Mặc định: có.** Nếu muốn Bước 2 hoàn toàn không Docker thì dời sang đầu Bước 3.
4. **Cooldown email 60 phút theo (người nhận, luật)**. **Mặc định: 60 phút**, in-app vẫn tạo. Có thể đặt `0` để tắt.
5. **Giờ trong mail chỉ UTC** (`RegionCatalog` không có múi giờ). **Mặc định: UTC.** Muốn giờ địa phương thì phải thêm trường timezone vào `Region` (thay đổi Contracts) hoặc dùng bảng cục bộ.
6. **Retry**: MassTransit 5 lần (5s/15s/30s/60s/120s), sau đó sweeper mỗi 5 phút, tối đa 10 lần, bỏ cuộc sau 6 giờ. **Mặc định: như trên.**
7. **Email multipart (text + HTML encode)**. **Mặc định: multipart.** Thay thế: chỉ text, an toàn tuyệt đối nhưng xấu hơn.
8. **Bước 3b**: message còn lại trong `notification-alerts_error` sau ca tắt MailHog. **Mặc định: báo số lượng rồi hỏi trước khi purge** (chỉ queue `_error` của Notification).
9. **API đọc `notifications` cho Vue (Phase 2)**: worker không HTTP. **Mặc định: để Phase 2 quyết**, ghi nhận 2 hướng: thêm HTTP vào Notification (đổi quyết định kiến trúc 2), hoặc tách `Notification.Api` đọc cùng DB.
10. **Một queue `notification-alerts` cho cả hai event** (một error queue). **Mặc định: một queue.** Thay thế: hai queue riêng cho từng loại event.

## 13. Quyết định đã chốt và kết quả Bước 2

### 13.1 Quyết định (chủ dự án duyệt sau commit 3b5fc5c)

| Câu | Quyết định |
|---|---|
| 1 | Bảng đông cứng `Domain/AlertRuleDisplay.cs` chép từ Alert (Guid, code, tên, severity, advice, metric/comparator/ngưỡng từng điều kiện). Test đối chiếu chéo `tests/EnviroWatch.IntegrationTests/AlertRuleTableCrossCheckTests` **đỏ khi luật Alert đổi mà Notification không đổi** (đã thử: đổi ngưỡng 151→150 và đổi advice một luật ⇒ đỏ). Không đổi Contracts. |
| 2 | (mặc định) Seed 3 người demo, `Seed:Enabled=true` cả trong compose. Địa chỉ **chỉ** `@envirowatch.local` (điều kiện 3). |
| 3 | Có: test Postgres cô lập `notification_test_<guid>` ngay ở Bước 2. |
| 4 | (mặc định) Cooldown email 60 phút theo (người nhận, luật, vùng); delivery bị chặn ghi `suppressed` + lý do (điều kiện 4); in-app vẫn tạo. |
| 5 | (mặc định) Giờ trong mail chỉ UTC. |
| 6 | (mặc định) MassTransit retry 5 lần (5s/15s/30s/60s/120s) → `_error`; sweeper mỗi 5 phút; tối đa 10 lần **tổng** (cả hai đường); bỏ cuộc sau 6 giờ. |
| 7 | (mặc định) Email multipart text + HTML (mọi giá trị qua `HtmlEncode`). |
| 8 | (mặc định) Bước 3b: báo số message trong `notification-alerts_error`, hỏi trước khi purge. |
| 9 | (mặc định) API đọc `notifications` cho Vue: để Phase 2 quyết. |
| 10 | (mặc định) Một queue `notification-alerts` cho cả hai event. |

### 13.2 Thay đổi so với bản nháp (do điều kiện bổ sung của chủ dự án)

1. **Claim nguyên tử ngay ở Phase 1** (trạng thái mới `sending`, cột `claimed_at`, `ClaimLease`) — §3.3.
2. **Delivery lưu bản chụp email** (`subject`, `body_text`, `body_html`, `recipient_name`, `alert_tag`) để sweeper gửi lại đúng nội dung mà không phải render lại.
3. Cột `last_error` đổi thành `detail` (lỗi đã che email **hoặc** lý do `suppressed` / `abandoned`).
4. Khóa cấu hình `RetrySweep:MaxAttempts/MaxAge` đổi thành `Delivery:MaxAttempts/MaxAge` (áp chung hai đường) + `Delivery:ClaimLease`.
5. Lớp chặn địa chỉ người nhận trong `MimeMessageFactory` (GHSA-g7hc-96xr-gvvx) — §5.4.
6. Store Postgres viết bằng Npgsql trực tiếp (không qua EF) để kiểm soát chính xác SQL claim; `NotificationDbContext` chỉ còn dùng cho `EnsureCreatedAsync` (bảng Phase 0).

### 13.3 Để ngỏ: lỗ hổng package (cần chủ dự án quyết — QUY TẮC 2)

`dotnet build` báo NU1902/NU1903 cho package **đã có từ Phase 0**:

| Package (đang dùng) | Advisory | Bản vá | Ảnh hưởng Notification |
|---|---|---|---|
| MimeKit 4.8.0 | GHSA-g7hc-96xr-gvvx — CR/LF trong quoted local-part ⇒ chèn lệnh SMTP | 4.15.1 | **Có** (đường gửi). Đã giảm thiểu bằng lớp chặn địa chỉ (§5.4) |
| MailKit 4.8.0 | GHSA-9j88-vvj5-vhgr — không xóa buffer sau STARTTLS ⇒ MitM hạ cấp SASL | 4.16.0 | Chỉ khi `Smtp:UseStartTls=true` (MailHog: `false`) |
| System.Security.Cryptography.Pkcs 8.0.0 (bắc cầu qua MimeKit) | GHSA-846f-f764-76mx, GHSA-2fmv-rv2c-59x7 — DoS khi verify/decode CMS | 8.0.2 | Không (service không verify S/MIME) |

**Đã xử lý (chủ dự án duyệt): MailKit 4.8.0 → 4.18.2** (kéo MimeKit 4.18.2, System.Security.Cryptography.Pkcs 10.0.13,
BouncyCastle.Cryptography 2.7.0). 4.18.2 là bản thấp nhất hết CẢ BA nhóm cảnh báo chỉ bằng một dòng: MimeKit 4.16.0–4.18.1
trên net10.0 vẫn kéo Pkcs 10.0.0 (nằm trong khoảng bị ảnh hưởng 10.0.0–10.0.12). Lớp chặn địa chỉ ở §5.4 **được giữ**
(phòng thủ nhiều lớp). `dotnet list package --vulnerable`: Notification.Worker, Notification.Worker.Tests sạch.

### 13.4 Kết quả test Bước 2

`EnviroWatch.Notification.Worker.Tests`: **113 test pass** (cần `docker compose up -d postgres` cho 15 test Postgres;
không chạm RabbitMQ, MailHog, `notification_db`). `EnviroWatch.IntegrationTests`: 4 pass (2 mới).

| File test | Số test | Nội dung chính |
|---|---|---|
| `AlertRuleDisplayTests` | 3 | 11 Guid đông cứng, không trùng, 7 đơn + 4 composite |
| `MetricDisplayTests` | 10 | đủ 13 metric, format InvariantCulture |
| `AlertKeyTests` | 7 | cắt micro giây, UTC, **Timestamp qua serializer MassTransit giữ nguyên** (điều kiện 2) |
| `AlertNoticeFactoryTests` | 15 | whitelist; CR/LF/HTML trong metric/severity/comparator ⇒ bỏ; advice được làm sạch |
| `TextSanitizerAndMaskTests` | 12 | ký tự điều khiển/định dạng, surrogate, che email, Redact |
| `RecipientSelectorTests` | 5 | vùng khác không nhận, critical-only, lọc luật, tắt |
| `EmailRendererTests` | 6 | nội dung mail đơn + composite, không lộ id nội bộ, HTML encode |
| `MimeSafetyTests` | 9 | **MimeKit thật**: serialize → parse lại; CR/LF trong subject / header / display name **không** tạo header mới ngay cả khi bỏ qua sanitizer (điều kiện 5); pipeline đầy đủ; chặn địa chỉ nguy hiểm (×5) |
| `SmtpErrorClassifierTests` | 6 | chỉ 5xx người nhận/nội dung là vĩnh viễn |
| `AlertNotificationServiceTests` | 10 | 1 mail đúng; composite; **3 lần ⇒ 1 mail**; **một người lỗi không chặn người khác**; rejected không retry; cooldown `suppressed`; hết lượt ⇒ `abandoned` |
| `RetrySweepRunnerTests` | 4 | sweeper gửi lại khi SMTP sống lại, bản chụp, MaxAttempts/MaxAge, lease |
| `ConsumerHarnessTests` | 5 | MassTransit test harness với đúng cấu hình endpoint production: 2 event, 3 lần ⇒ 1 mail, retry chỉ người lỗi, event rác không retry/không Fault |
| `OptionsTests` | 4 | appsettings hợp lệ, **chỉ `@envirowatch.local`**, validator |
| `LogLeakTests` | 1 | log Trace + `detail` không chứa địa chỉ đầy đủ |
| `PostgresNotificationStoreTests` | 13 | bootstrapper ×3 trên DB Phase 0; `ON CONFLICT`; timestamptz micro giây; restart; seeder không đè dữ liệu Identity; rejected/MaxAttempts/lease/Mark* trên SQL thật |
| `ClaimContentionTests` | 2 | **tranh chấp consumer ↔ sweeper** (điều kiện 1) |
| `SmokeTests` | 1 | (Phase 0) |

