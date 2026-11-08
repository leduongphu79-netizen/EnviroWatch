# Đồng bộ subscription Identity → Notification — Thiết kế (Phase 2)

> **Trạng thái: thiết kế đã duyệt (quyết định ở §12), Bước 2 đã code (kết quả ở §13). Chưa kiểm trong container (Bước 3).** Chỗ nào §12–§13 khác thân tài liệu thì §12–§13 thắng.
> Cả nhóm đã đồng ý thêm hai record ở §1 vào Contracts (câu hỏi 1).
> Alert, Ingestion, Environmental, Gateway: **không sửa**. Không có package mới. Không có giá trị bí mật nào trong tài liệu này.
> Tài liệu này **thay thế** `docs/identity-api-design.md` §9 và bổ sung `docs/notification-service-design.md` §2. Chỗ nào khác nhau thì tài liệu này thắng (§0.4 nêu từng chỗ).

## 0. Hiện trạng (Bước 0, đọc mã + `SELECT` chỉ đọc)

### 0.1 Notification đọc subscription thế nào

`AlertNotificationService` → `ISubscriptionSource.GetEnabledForRegionAsync` → `PostgresSubscriptionSource` (`WHERE region_id = @region AND enabled`) →
`RecipientSelector.Select` (vùng, `MinSeverity`, `RuleIds`, `Enabled`) → `NotificationPlanner.Plan` (cooldown theo `subscription.Id` + luật + vùng).
Consumer không biết dòng do ai ghi, nên đổi bên ghi không đụng luồng cảnh báo. Đúng như Notification §2.1 đã dự định.

### 0.2 Schema hai bảng

| Cột | Identity `subscriptions` | Notification `subscriptions` |
|---|---|---|
| `id` | `uuid` PK (`Guid.NewGuid()`) | `uuid` PK, **bị `notifications.subscription_id` tham chiếu** |
| `user_id` | `uuid` FK `users` `ON DELETE CASCADE` | `uuid` (không FK) |
| `email`, `display_name` | không có (nằm ở `users`) | `text NOT NULL` (bản sao) |
| `region_id` | `uuid` | `uuid` |
| `min_severity` | `warning`/`critical` (CHECK) | như vậy |
| `rule_ids` | `uuid[]` NULL = mọi luật; CHECK 1..11 phần tử | `uuid[]` NULL = mọi luật; **không có CHECK** |
| `enabled` | `boolean` | `boolean` |
| `origin` | không có | `seed` / `identity` (CHECK) |
| Khóa | `UNIQUE(user_id, region_id)` | `UNIQUE(user_id, region_id)` |

Identity `users` đã có sẵn `version bigint DEFAULT 1` và `published_version bigint DEFAULT 0`.

### 0.3 Identity ghi gì khi có thay đổi

| Biến cố | Mã | `users.version` | Liên quan snapshot |
|---|---|---|---|
| Đăng ký | `AccountService` (`Version: 1`) | = 1 | Có |
| `PUT /me/subscriptions/{region}` | `PostgresSubscriptionStore.UpsertAsync`, cùng transaction + `FOR UPDATE` dòng user | +1, kể cả khi giá trị không đổi | Có |
| `DELETE /me/subscriptions/{region}` | `DeleteAsync`, một câu CTE | +1 nếu xóa được | Có |
| Vô hiệu hóa / bật lại | `PostgresUserStore.SetStatusAsync`, một câu | +1 nếu thật sự đổi | Có |
| Đổi tên hiển thị (`PATCH /me`) | `UpdateDisplayNameAsync`, một câu | +1 | Có (lời chào trong mail) |
| Đổi email | **Không có endpoint** (`PATCH /me` chỉ nhận `displayName`) | — | Khi nào có thì phải +1 |
| Xóa tài khoản | **Không có endpoint** (FK `CASCADE` chỉ dùng khi dọn test) | — | §2.3 |
| Đổi vai trò | `SetRoleAsync`: chỉ `token_version` | không | Không |
| Đổi mật khẩu, phát hiện dùng lại refresh token | chỉ `token_version` | không | Không |

**Kết luận: mọi đường ghi liên quan đã tăng `version` trong cùng giao dịch với thay đổi, cả bản in-memory cũng vậy. Identity không phải sửa đường ghi nào.**

**Số liệu thật** (`SELECT` đếm, 2026-11-08): `identity_db`: 0 user, 0 subscription. `notification_db.subscriptions`: 3 dòng `seed` đang `enabled`, 0 dòng `identity`; `notifications` và `notification_deliveries`: 0 dòng. FK `notifications_subscription_id_fkey` là `NO ACTION`.
`NOTIFICATION_SEED_ENABLED`: **not-set** trong `.env` (chỉ kiểm có/không), nên đổi mặc định trong compose sẽ có hiệu lực ngay.

### 0.4 Chỗ thiết kế cũ không còn đúng

| # | Tài liệu cũ nói | Thực tế | Xử lý |
|---|---|---|---|
| a | Identity §9.1: áp snapshot = `DELETE` mọi dòng `origin='identity'` rồi `INSERT` lại | **Sẽ lỗi FK** ngay khi user có thông báo: `notifications.subscription_id` là `NO ACTION`. Nếu đổi sang `SET NULL` thì `id` mới làm **mất cooldown** (cooldown tính theo `subscription.Id`), người dùng xóa rồi tạo lại là né được 60 phút | §3.3: upsert giữ `id`, không bao giờ `DELETE` |
| b | Notification §2.1: `DELETE ... WHERE origin='seed'` để dọn seed | Lỗi FK khi seed đã có thông báo | §4.2 |
| c | Notification §2.1: tắt seed là đủ | `Seed:Enabled=false` chỉ dừng ghi. **3 dòng cũ vẫn `enabled`, Alice/Bao/Chi vẫn nhận mail** | §4.2 |
| d | Identity §9.2: resync = đặt `published_version = 0` | Message mang **cùng** `Version` nên Notification bỏ qua nếu bảng trạng thái còn nguyên (ví dụ chỉ mất dòng `subscriptions`) | §5: CLI **tăng** `version` |
| e | Identity §9.1: `RuleIds` có thể rỗng? (không nói) | `RecipientSelector` coi `Count == 0` là **mọi luật**. Lọc mã lạ mà để lại `[]` sẽ **nới rộng** subscription thành nhận tất cả | §3.4: không bao giờ lưu `{}` |
| f | Notification §2.3: `id` seed là UUID v5 tất định | Mã dùng `Guid.NewGuid()`. Vô hại (`ON CONFLICT` giữ `id` cũ) | Ghi nhận, không sửa |

## 1. Hình dạng event

**Đề xuất:** một event mang **toàn bộ trạng thái hiệu lực của một người dùng**.

```csharp
// PHÁC THẢO — CHƯA tồn tại trong EnviroWatch.Contracts. Chỉ thêm ở Bước 2, sau khi cả nhóm đồng ý.
namespace EnviroWatch.Contracts.Events;

/// Trạng thái đồng bộ MỚI NHẤT của một người dùng. Luôn thay thế toàn bộ bản trước.
public record UserSubscriptionsSnapshot(
    Guid UserId,
    long Version,                                     // tăng đơn điệu theo người dùng; CHỈ dùng để quyết định thứ tự
    bool Active,                                      // false ⇒ Subscriptions rỗng
    string? Email,                                    // null khi Subscriptions rỗng (không cần thì không gửi)
    string? DisplayName,                              // null cùng lúc với Email
    IReadOnlyList<UserSubscriptionEntry> Subscriptions, // chỉ các mục ĐANG HIỆU LỰC; rỗng = không nhận gì
    DateTimeOffset Timestamp);                        // lúc dựng snapshot; chỉ để truy vết, KHÔNG dùng so thứ tự

public record UserSubscriptionEntry(
    Guid RegionId,
    string MinSeverity,                               // "warning" | "critical"
    IReadOnlyList<Guid>? RuleIds);                    // null = mọi luật; ngược lại 1..11 phần tử, không bao giờ rỗng
```

| Lựa chọn | Quyết định | Lý do | Thay thế |
|---|---|---|---|
| Tên | `UserSubscriptionsSnapshot`, không hậu tố phiên bản | Tên đã dùng trong các tài liệu trước. Hậu tố chỉ cần khi có thay đổi phá vỡ (§1.2) | `UserAlertPreferencesSnapshot`: không rõ hơn đáng kể |
| Snapshot hay delta | **Snapshot theo người dùng** | §1.1 | §1.1 |
| Luật | `RuleIds` là **Guid**, không phải mã chuỗi | Hai DB đều lưu `uuid[]`, `AlertTriggered.RuleId` cũng là Guid, nên không phải đổi qua đổi lại | Mã chuỗi: dễ đọc khi debug, nhưng hai bên phải tra bảng và có thêm một loại lỗi |
| `DisplayName` | **Thêm** (yêu cầu gốc không liệt kê) | Mail có lời chào `Hello {name},`. `EmailRenderer` có nhánh rỗng nên thiếu vẫn chạy, nhưng tên đã có sẵn và đã làm sạch ở Identity | Bỏ: mail luôn là `Hello,` |
| `Email` null khi không còn mục nào | **Có** | Tối thiểu hóa: người đăng ký mới chưa chọn vùng, người bị vô hiệu hóa, người xóa hết vùng thì email không đi qua bus | Luôn gửi: consumer đơn giản hơn một nhánh, nhưng email đi qua bus vô ích |
| Chỉ mục hiệu lực | `enabled AND users.status='active'`; **bỏ** `Enabled`, `SubscriptionId` so với Identity §9.1 | Notification chỉ cần biết "gửi hay không". `id` cục bộ của Notification là độc lập (§3.3) | Giữ hai trường: contract to hơn mà không ai dùng |
| `Active` | Giữ, dù suy ra được | Yêu cầu nêu rõ; phân biệt "bị khóa" với "chưa chọn vùng" trong log. `Active=false` kèm danh sách khác rỗng ⇒ consumer coi như rỗng (§3.4) | Bỏ |
| Số file | Hai file, mỗi record một file | Quy ước CLAUDE.md | Một file như `CompositeAlertTriggered.cs` |

### 1.1 Vì sao snapshot thay vì sự kiện từng phần

| | Snapshot theo user (đề xuất) | Delta (`SubscriptionAdded/Updated/Removed`, `UserDisabled`, ...) | Mỗi subscription một event |
|---|---|---|---|
| Giao lại / sai thứ tự | So `Version` là đủ | Phải áp đúng thứ tự, cần version từng khóa, thêm tombstone cho mục đã xóa | Vẫn cần tombstone |
| Mất message | Bản kế tiếp tự sửa | **Lệch vĩnh viễn** nếu không có cơ chế phát lại | Lệch tới lần sửa tiếp theo của đúng mục đó |
| Đổi email / khóa tài khoản | Một message | Phải có event riêng, áp lên nhiều dòng | Nhân theo số mục |
| Republish | Cùng một đường | Cần thêm một kiểu event "toàn bộ" | Cần thêm |
| Kích thước | ≤ 28 mục (số vùng), thực tế ≤ 10 | Nhỏ hơn | Nhỏ nhất |
| Khi thay đổi dồn dập | Gộp thành một message | Mỗi thay đổi một message | Mỗi thay đổi một message |

Nhược điểm chấp nhận được: mỗi lần đổi một vùng cũng gửi lại cả danh sách (≤ 10 mục).

### 1.2 Quy tắc tương thích về sau

1. Record đã công bố **không đổi nghĩa, không đổi tên, không đổi kiểu trường**. Các nghĩa sau là đông cứng: `RuleIds = null` là mọi luật; `Subscriptions` luôn thay thế toàn bộ; `Version` lớn hơn thì mới hơn; `Active=false` là không gửi gì.
2. Chỉ được **thêm trường** mà khi vắng mặt thì consumer hành xử **an toàn**. Ví dụ `EmailVerified` về sau: vắng = `false` = chưa xác minh = không gửi.
3. Consumer bỏ qua trường lạ. *Chưa kiểm chứng với serializer MassTransit 8.3.4: thêm vào test Contracts (§8.1).*
4. Thay đổi phá vỡ: tạo record **mới** có hậu tố (`UserSubscriptionsSnapshotV2`), phát song song cả hai cho tới khi mọi consumer đã chuyển. MassTransit đặt exchange theo tên kiểu nên hai bản không đụng nhau.
5. Mọi thay đổi vào file này là thay đổi Contracts: báo cả nhóm trước.

## 2. Phát hành từ Identity

**Đề xuất: outbox theo trạng thái, dùng lại `users.version` / `published_version`, không có bảng outbox.**

### 2.1 Cơ chế

```
SubscriptionSnapshotPublisher (BackgroundService), mỗi PollInterval:
  batch = MỘT câu SQL (một ảnh MVCC):
    (SELECT ... FROM users WHERE published_version < version ORDER BY id LIMIT @n) u
    LEFT JOIN subscriptions s ON s.user_id = u.id AND s.enabled AND u.status = 'active'
  với mỗi user trong batch, tuần tự:
    snapshot = SnapshotFactory.From(user, rows)     # thuần
    await bus.Publish(snapshot, mandatory, timeout) # chờ publisher confirm
    UPDATE users SET published_version = @v WHERE id = @id AND published_version < @v
  publish lỗi ⇒ DỪNG batch, không đánh dấu, lùi thời gian chờ (1 s → gấp đôi → tối đa 60 s)
```

| Điểm | Quyết định | Lý do |
|---|---|---|
| Cùng giao dịch | Đã có sẵn (§0.3): `version` tăng cùng giao dịch với thay đổi | Không thể có thay đổi đã commit mà bị bỏ sót |
| **Đọc nhất quán** | User và subscription trong **một câu lệnh** | Nếu đọc subscription trước, `version` sau bằng hai câu: có thể gửi dữ liệu cũ mang `Version` mới, và bản đúng cùng `Version` sẽ bị Notification bỏ qua. **Lỗi này không tự sửa được** |
| Không giữ khóa khi publish | Không `FOR UPDATE` | Giữ khóa dòng `users` lúc gọi broker sẽ làm API của người đó phải chờ |
| Thứ tự đánh dấu | Publish có confirm **rồi** mới đánh dấu | Đảo lại thì mất message khi publish lỗi |
| Đảm bảo giao | At-least-once | Chết giữa publish và đánh dấu ⇒ gửi lại, Notification bỏ qua nhờ `Version` |
| Thứ tự theo user | Một vòng lặp tuần tự, chỉ gửi trạng thái mới nhất. Requeue có đảo thứ tự thì `Version` chặn | Không phụ thuộc thứ tự của broker |
| `AND published_version < @v` | Giữ | Hai instance chạy chồng cũng không kéo lùi; hệ quả chỉ là gửi trùng |
| Index | `CREATE INDEX IF NOT EXISTS ix_users_unpublished ON users (id) WHERE published_version < version` | Vòng lặp mỗi 5 giây không quét cả bảng. **Không có ngoặc nhọn trong SQL bootstrapper** (bài học `{read}`) |
| RabbitMQ sập | API không đụng bus nên không bị ảnh hưởng. Publisher lùi dần, log Warning tối đa một dòng/phút kèm số user đang chờ; `PublishTimeout` 10 s chặn treo | Yêu cầu "không chặn API" |
| Bus | `IBus` (singleton), không `IPublishEndpoint` (scoped) | Publisher là singleton |
| Bật/tắt | `Identity:SubscriptionSync:Enabled` | Test `WebApplicationFactory` và lúc gỡ lỗi |

Một snapshot lỗi dựng (dữ liệu DB hỏng) được log và bỏ qua, batch đi tiếp. **Không** đánh dấu đã phát.

### 2.2 Message không có queue nhận (ca dễ bỏ sót)

RabbitMQ **vứt bỏ âm thầm** message publish vào exchange chưa có binding, và publisher confirm vẫn thành công. `docker compose up` khởi động Identity và Notification gần như cùng lúc, nên Identity có thể đánh dấu "đã phát" cho message không ai nhận.

**Đề xuất:** publish với cờ **`Mandatory = true`** (`RabbitMqSendContext`). Không route được ⇒ broker trả lại ⇒ publish ném lỗi ⇒ không đánh dấu ⇒ tự thử lại khi Notification đã tạo queue. Queue là durable nên sau lần đầu, Notification tắt vẫn nhận được.

**Chưa kiểm chứng** với MassTransit 8.3.4: tên API và kiểu exception. Bước 2 có test trên RabbitMQ thật, vhost riêng. Nếu không hoạt động: **DỪNG và báo**. Phương án dự phòng: ghi quy trình "khởi động Notification trước, rồi chạy CLI §5", kèm giới hạn đã biết. `PublisherConfirmation` được đặt **tường minh**, không dựa vào mặc định.

### 2.3 Biến cố kích hoạt

| Biến cố | Kích hoạt | Nội dung snapshot |
|---|---|---|
| Thêm / sửa / xóa subscription | Có (đã tăng `version`) | Danh sách mới |
| `enabled=false` trên một subscription | Có | Mục đó biến mất khỏi danh sách |
| Vô hiệu hóa | Có | `Active=false`, rỗng, email null |
| Bật lại | Có | `Active=true`, danh sách cũ phục hồi (subscription ở Identity được giữ nguyên) |
| Đổi tên hiển thị | Có | Tên mới |
| Đổi email | Chưa có chức năng. Khi thêm: bắt buộc tăng `version` trong cùng câu lệnh | Email mới |
| Xóa tài khoản | Chưa có chức năng. Khi thêm: **xóa mềm trước** để phát `Active=false`, rồi mới xóa cứng | Rỗng. Xóa cứng thẳng thì publisher không còn dòng nào để đọc |
| Đổi vai trò, đổi mật khẩu | **Không** | Không có trong snapshot; thêm vào chỉ tạo message thừa |
| Đăng ký mới | Có | Rỗng, email null: chỉ có UUID. Giữ để không phải thêm nhánh "bỏ qua lần đầu" |

### 2.4 Phương án thay thế

| Phương án | Vì sao không chọn |
|---|---|
| Bảng outbox từng sự kiện | Thêm bảng và dọn dẹp; với snapshot, chỉ bản mới nhất có giá trị nên các dòng cũ là thừa |
| MassTransit transactional outbox | Package mới (`MassTransit.EntityFrameworkCore`) + EF migrations (cần `dotnet-ef`, chưa được cài); Identity đang dùng Npgsql trực tiếp |
| Publish ngay sau commit trong handler | Dual-write: sập giữa chừng là mất; RabbitMQ sập làm chậm API |
| Postgres `LISTEN/NOTIFY` thay polling | Giảm độ trễ dưới 5 s, nhưng vẫn phải có polling để bù khi mất kết nối. Không đáng ở quy mô này |

## 3. Tiêu thụ ở Notification

### 3.1 Endpoint

Queue riêng **`notification-user-subscriptions`** (error: `..._error`), `ConcurrentMessageLimit = 4`, partition theo `UserId`.

- Lý do queue riêng: republish hàng loạt không được làm chậm cảnh báo (`notification-alerts`, giữ slot tới ~4 phút khi SMTP lỗi); retry khác nhau; `_error` tách bạch vì chứa email.
- Thay thế: dùng chung queue, ít cấu hình hơn nhưng có hai nhược điểm trên.

### 3.2 Bảng mới

```sql
CREATE TABLE IF NOT EXISTS subscription_sync_state (
  user_id    uuid        PRIMARY KEY,
  version    bigint      NOT NULL,
  updated_at timestamptz NOT NULL
);
```

Không dùng cột trên `subscriptions`: khi danh sách rỗng thì không còn dòng nào giữ version, bản cũ đến muộn sẽ **hồi sinh** đăng ký đã xóa.

### 3.3 Áp snapshot: một giao dịch, không bao giờ `DELETE`

```sql
-- (1) Cổng Version: nguyên tử, đồng thời khóa theo user. 0 dòng ⇒ trùng/cũ ⇒ dừng, log Debug.
INSERT INTO subscription_sync_state (user_id, version, updated_at) VALUES (@u, @v, @now)
ON CONFLICT (user_id) DO UPDATE SET version = EXCLUDED.version, updated_at = EXCLUDED.updated_at
  WHERE subscription_sync_state.version < EXCLUDED.version
RETURNING version;

-- (2) Với mỗi mục hợp lệ: id mới chỉ dùng khi chưa có dòng; có rồi thì GIỮ id (cooldown, FK).
INSERT INTO subscriptions (id, user_id, email, display_name, region_id, min_severity, rule_ids, enabled, origin, created_at, updated_at)
VALUES (@id, @u, @email, @name, @region, @severity, @rules, true, 'identity', @now, @now)
ON CONFLICT ON CONSTRAINT ux_subscriptions_user_region DO UPDATE
  SET email = EXCLUDED.email, display_name = EXCLUDED.display_name, min_severity = EXCLUDED.min_severity,
      rule_ids = EXCLUDED.rule_ids, enabled = true, updated_at = EXCLUDED.updated_at
  WHERE subscriptions.origin = 'identity';

-- (3) "Về hưu" mọi dòng không còn trong snapshot: tắt và xóa dữ liệu cá nhân, GIỮ dòng.
UPDATE subscriptions SET enabled = false, email = '', display_name = '', updated_at = @now
 WHERE user_id = @u AND origin = 'identity' AND region_id <> ALL(@regions) AND (enabled OR email <> '');

-- (4) Hủy mail còn nợ của các vùng đó (sweeper có thể gửi lại tới 6 giờ sau).
UPDATE notification_deliveries d SET status = 'abandoned', detail = 'subscription-sync: recipient no longer subscribed'
  FROM notifications n
 WHERE n.id = d.notification_id AND n.user_id = @u AND n.region_id <> ALL(@regions) AND d.status IN ('pending','failed');
```

| Quyết định | Lý do | Thay thế |
|---|---|---|
| Không `DELETE`, chỉ về hưu | Giữ FK và `id`, nên cooldown sống qua "xóa rồi tạo lại" (chặn đường né 60 phút). Tối đa 28 dòng/user, không phình. Dòng về hưu chỉ còn UUID | Xóa cứng dòng không có lịch sử: thêm một câu và một race với consumer cảnh báo (lỗi `23503` lúc chèn `notifications`), đổi lại gần như không tiết kiệm gì |
| `WHERE origin='identity'` ở cả (2), (3) | Đối xứng với seeder (`WHERE origin='seed'`): hai bên không bao giờ đè dữ liệu của nhau | — |
| So `Version` **nghiêm ngặt** (`<`) | Bằng nhau là giao lại ⇒ không làm gì | `<=`: áp lại mỗi lần, vô ích và xóa nhầm hiệu ứng khi có bản vá tay |
| (4) nằm trong cùng giao dịch | Người đã hủy hoặc bị khóa không được nhận mail muộn từ sweeper. `sending` không đụng tới (đang gửi, không thu hồi được) | Bỏ (4): tối đa 6 giờ mail muộn, chỉ khi SMTP đang lỗi |
| Tuần tự theo user | Khóa ở (1) đã đủ đúng; partition chỉ để giảm chờ khóa | Bỏ partition |

### 3.4 Consumer mỏng: dữ liệu hỏng

`SubscriptionSnapshotConsumer` gọi `SnapshotValidator` (thuần) rồi `ISubscriptionSyncStore.ApplyAsync`. **Rác thì log Warning (đã làm sạch, email đã che) và bỏ, không throw**, vì retry không sửa được nội dung.

| Trường hợp | Xử lý | Lý do |
|---|---|---|
| `UserId` rỗng, `Version < 1`, `Subscriptions` null, số mục > `RegionCatalog.All.Count` | **Bỏ cả snapshot** | Không biết áp cho ai / không đáng tin. Giới hạn 28 là tự nhiên, không phải số đặt tay |
| Có mục mà `Email` sai (`NotificationOptionsValidator.IsValidEmail`) | **Bỏ cả snapshot**, không đổi trạng thái | Không có địa chỉ gửi được. Chỉ xảy ra khi có publisher lạ/lỗi |
| `Active=false` mà danh sách khác rỗng | **Coi như rỗng**, Warning | Lệch về phía không gửi |
| `RegionId` lạ | **Bỏ mục đó**, giữ phần còn lại | Một vùng hỏng không được làm người dùng mất cảnh báo các vùng khác |
| `MinSeverity` lạ | **Bỏ mục đó** | Không suy ra được; không đoán, và DB có CHECK |
| Trùng `RegionId` trong snapshot | Giữ mục đầu, bỏ mục sau | Tránh lỗi `UNIQUE` |
| `RuleIds = []` | **Bỏ mục đó** | Bẫy §0.4 (e): rỗng trong `RecipientSelector` là **mọi luật** |
| `RuleIds` có Guid lạ | **Chỉ bỏ Guid lạ**, giữ các luật còn lại. Sau lọc mà rỗng ⇒ **bỏ cả mục** | Vẫn nhận được các luật hợp lệ. Bỏ cả mục thì mất cảnh báo; để `[]` thì nhận cả 11 luật |
| `DisplayName` | `TextSanitizer.Clean(…, MaxNameLength)` | Như seeder |

Mục bị bỏ thì vùng đó về hưu ở bước (3) và `Version` vẫn được ghi. Muốn áp lại sau khi triển khai bản vá: chạy CLI §5.

Thay thế cho Guid lạ: **giữ nguyên trong `rule_ids`**. Vô hại vì không khớp gì cho tới khi Alert thật sự phát luật đó, và tương thích về sau tốt hơn (triển khai lệch nhau không mất gì). Không đề xuất vì lưu dữ liệu chưa kiểm vào DB; câu hỏi 8.

### 3.5 Người dùng bị vô hiệu hóa

`Active=false` ⇒ `@regions` rỗng ⇒ (3) tắt mọi dòng và xóa email, (4) hủy mọi mail còn nợ. Bật lại ⇒ snapshot mang đủ danh sách và email ⇒ (2) bật lại đúng các dòng cũ, cùng `id`.

Dữ liệu còn lại: `notifications` (in-app, chỉ `user_id`) và `notification_deliveries.recipient` (nhật ký gửi, có email). §11.

### 3.6 Retry và hàng đợi lỗi

`UseMessageRetry`: 1 s / 5 s / 15 s / 30 s / 60 s, chỉ cho `NpgsqlException`, `TimeoutException`. Hết lượt ⇒ `notification-user-subscriptions_error`. **Phục hồi:** chạy CLI §5 (không cần chuyển tay message); chuyển message về queue chính cũng an toàn vì đã có `Version`. Không dùng delayed redelivery (image không có plugin, như Notification §6.1).

## 4. Bỏ seed

### 4.1 Mặc định

`docker-compose.yml`: `Notification__Seed__Enabled: ${NOTIFICATION_SEED_ENABLED:-false}`; `.env.example`: `false`, sửa chú thích. Đề xuất đổi luôn `appsettings.json` thành `false` để chạy ngoài compose cũng cùng hành vi (câu hỏi 12). Vẫn giữ `SubscriptionSeeder` và danh sách demo để bật lại khi cần trình diễn.

`.env` hiện **not-set** biến này (§0.3). Máy thành viên khác có thể đang đặt `true` (bản `.env.example` cũ): phải báo nhóm.

### 4.2 Dữ liệu seed đã có

**Đề xuất:** lúc khởi động, nếu `Seed:Enabled=false` thì chạy câu idempotent:
`UPDATE subscriptions SET enabled = false, updated_at = @now WHERE origin = 'seed' AND enabled`, log số dòng.

- Vì sao: tắt cờ thôi thì Alice/Bao/Chi **vẫn nhận mail** (§0.4 c).
- Vì sao không xóa: có thể đã có `notifications` trỏ tới (FK). Hiện là 0 dòng, nhưng logic không được dựa vào điều đó. Địa chỉ `@envirowatch.local` là giả nên giữ lại không có vấn đề riêng tư.
- Bật lại `true`: seeder upsert `enabled=true` như cũ (điều kiện `IS DISTINCT FROM` đã có).
- Thay thế: (i) lọc `AND origin='identity'` trong `PostgresSubscriptionSource`: không có cách nào dùng lại seed nếu không sửa mã; (ii) `DELETE` tay kèm xóa lịch sử: mất dữ liệu.

### 4.3 Kiểm lại bảng luật

`AlertRuleTableCrossCheckTests` so Notification ↔ Alert từng trường; `IdentityCrossCheckTests.Identity_rule_table_matches_alert_field_by_field` so Identity ↔ Alert. Hai bảng cùng bằng Alert nên **bằng nhau qua bắc cầu**. Đọc mã: 11 Guid `a1000001-…001..007` và `a1000002-…001..004` ở cả ba bảng. *Chưa chạy test ở bước này.*

Bước 2 thêm vào `IntegrationTests`: (a) tập mức độ của Identity (`Severity`) = tập của Notification (`AlertSeverity`); (b) mọi snapshot `SnapshotFactory` dựng từ dữ liệu hợp lệ đều qua `SnapshotValidator` mà không mất mục nào.

## 5. Khởi tạo và phục hồi

**Đề xuất:** CLI `docker compose run --rm --no-deps identity-api --republish-subscriptions [--dry-run]`, cùng khuôn với `--grant-admin`: chạy trước web host, chỉ cần chuỗi kết nối, không cần khóa JWT, không chạm RabbitMQ.

```sql
UPDATE users SET version = version + 1;   -- một câu; publisher đang chạy lo phần gửi
```

| Khía cạnh | Quyết định | Lý do |
|---|---|---|
| Tăng `version` thay vì đặt `published_version = 0` | Có | §0.4 (d): chạy được cả khi `subscription_sync_state` còn nguyên |
| Idempotent | Chạy nhiều lần chỉ làm số version nhảy; trạng thái cuối giống nhau | Consumer luôn thay thế toàn bộ |
| Giới hạn tốc độ | Do publisher: `BatchSize` 100 / `PollInterval` 5 s ⇒ tối đa **20 user/giây**; không gửi dồn | CLI không tự publish nên không có đường vòng qua giới hạn |
| Lần đầu | **Không cần CLI**: user có sẵn đều có `version ≥ 1 > published_version = 0`. `Mandatory` lo ca chưa có queue | Hiện `identity_db` có 0 user |
| Output | Số user bị ảnh hưởng; không có email | |
| Mã thoát | 0 / 1 (lỗi DB) / 2 (usage), như `AdminCli` | |
| Kiểm chứng | `SELECT count(*) FROM users WHERE published_version < version` về 0; số dòng `subscription_sync_state` = số user; ca xóa dòng thử rồi republish | §8.3 |

Thay thế: endpoint admin HTTP (phải thêm route, **Gateway không được sửa**); Notification tự xin đồng bộ qua event (thêm event thứ hai, thêm vòng).

Giới hạn: khôi phục `identity_db` từ bản sao lưu làm `version` thụt lùi ⇒ Notification bỏ qua cho tới khi vượt mốc cũ. Cách xử lý: xóa `subscription_sync_state` của Notification rồi chạy CLI. Ghi vào runbook.

## 6. Quyền riêng tư và an toàn

| Vấn đề | Quyết định |
|---|---|
| Tối thiểu hóa | Snapshot chỉ có đúng những gì Notification dùng; email null khi không cần (§1). Không có vai trò, trạng thái khóa chi tiết, lý do vô hiệu hóa, `password_hash`, `token_version` |
| Log | Chỉ `UserId`, `Version`, số mục, lý do. Email dùng `EmailMask`, và chỉ khi thật sự cần. **Không log cả object snapshot** (không `{@Snapshot}`) |
| Log thư viện | Giữ `MassTransit` ≥ Information; không bật log thân message. `LogLeakTests` hai phía ở mức Trace |
| Dòng về hưu | `email=''`, `display_name=''` (§3.3) |
| RabbitMQ `_error` | Thân message (có email) nằm trong `..._error` cho tới khi được xóa. **Luôn hỏi trước khi purge**, như Notification |
| `Fault<T>` | MassTransit phát `Fault<UserSubscriptionsSnapshot>` có kèm message gốc. Không ai bind nên bị bỏ. Không thêm consumer nào cho nó |
| Vhost | Dev: giữ `/` như mọi service. Test: `envirowatch-test-<guid>` riêng, xóa khi xong |
| Giả mạo trên bus | Ai publish được vào broker thì **thêm được người nhận** (nguy cơ mới, trước đây bus chỉ có dữ liệu đo và cảnh báo). Production: mỗi service một user RabbitMQ với quyền tối thiểu, không dùng `guest`. Ngoài phạm vi bước này; ghi §11 |
| Cổng Management 15672 | Đang publish ở dev; ai vào được là đọc được thân message trong queue. Production không publish |

Thay thế cho email qua bus: chỉ gửi `UserId`, Notification hỏi Identity lúc gửi mail. Bác bỏ vì phá tự chủ (Identity sập thì mất cảnh báo) và trái nguyên tắc không HTTP giữa service.

## 7. Rủi ro lạm dụng email

**Rủi ro:** Identity chưa xác minh email. Ai cũng đăng ký được địa chỉ của người khác, chọn 10 vùng, và Notification gửi cảnh báo tới nạn nhân. Từ khi nối event, rủi ro này **chuyển từ lý thuyết thành thật** (Identity §10).

**Mức thiệt hại tối đa với cấu hình hiện tại:** mỗi địa chỉ chỉ có một tài khoản (`UNIQUE`), ≤ 10 vùng, cooldown 60 phút theo (subscription, luật) ⇒ trần lý thuyết 10 × 11 = **110 mail/giờ/nạn nhân**, thực tế thấp hơn nhiều vì chỉ luật đang kích hoạt mới gửi. Tạo tài khoản: 20/phút/IP qua Gateway; ở dev đi thẳng cổng 5001 thì không giới hạn. **Với MailHog, không có mail nào rời khỏi máy.**

| | (a) Chấp nhận, ghi giới hạn | (b) Xác minh email | (c) Allowlist domain ở cửa gửi (đề xuất) |
|---|---|---|---|
| Cách làm | Không làm gì thêm | Snapshot thêm `EmailVerified`; Notification chỉ gửi cho người đã xác minh; luồng xác minh qua mail | `Notification:Recipients:AllowedDomains`. Kiểm ở `MimeMessageFactory` (đã là chốt chặn địa chỉ, cả consumer lẫn sweeper đều đi qua): domain ngoài danh sách ⇒ `PermanentEmailException` ⇒ `rejected` + lý do. `*` **chỉ** được chấp nhận khi `Smtp:Host` là `mailhog` hoặc `localhost`; `*` với SMTP thật ⇒ từ chối khởi động |
| Identity | 0 | Cột `email_verified_at` (`ALTER TABLE ADD COLUMN IF NOT EXISTS`), bảng token (lưu băm, hạn 24 giờ), 2 endpoint, throttle gửi lại, **ai gửi mail?** MailKit vào Identity (package mới, phải hỏi) hoặc event mới `EmailVerificationRequested` (**token bí mật đi qua bus, đổi Contracts lần nữa**) | 0 |
| Notification | 0 | Lọc theo cờ; template mail xác minh nếu Notification gửi | Option + validator, một chốt kiểm, test |
| Gateway | 0 | **+2 route (21 → 23) + test: vướng ràng buộc "Gateway không sửa" của bước này** | 0 |
| Contracts | 0 | +1 trường (có thể +1 event) | 0 |
| Vue | 0 | Trang xác minh, banner "chưa xác minh" | 0 |
| Khối lượng ước lượng | Không | Lớn nhất: một bước riêng cỡ một service nhỏ | Nhỏ: dưới 100 dòng mã, không chạm service khác |
| Hiệu quả | Không chặn | Chặn đúng gốc | Chặn việc mail tới bên thứ ba, không phân biệt được người thật trong cùng domain |
| Khi đổi sang SMTP thật | **Nguy hiểm, không có gì nhắc** | An toàn | Service từ chối khởi động tới khi có danh sách domain |

**Đề xuất: (c) + ghi giới hạn của (a) vào tài liệu; (b) làm trước khi có SMTP thật hoặc triển khai công khai.**
Lý do: với phạm vi môn học và MailHog, (b) tốn công lớn cho rủi ro chưa xảy ra và vướng ràng buộc Gateway. Còn (a) đơn thuần có một cái bẫy: ai đó đổi `Smtp:Host` là hệ thống thành công cụ spam mà không có gì cảnh báo. (c) biến điều đó thành lỗi khởi động. Về sau làm (b) vẫn cộng thêm được, nhờ quy tắc §1.2 mục 2.

Compose mặc định `NOTIFICATION_ALLOWED_EMAIL_DOMAINS` = `*` (SMTP là MailHog cố định trong compose). `appsettings.json` mặc định rỗng = **không gửi cho ai** (fail-closed). Thông báo in-app vẫn được tạo cho người bị chặn gửi mail.

## 8. Kế hoạch test và kiểm container

### 8.1 Bước 2: test (không package mới)

| Project | Mức | Ca chính |
|---|---|---|
| `IntegrationTests` | Contracts | Hình dạng record (tên + kiểu trường, đông cứng); round-trip qua **serializer MassTransit thật**: `RuleIds` null vẫn null, không thành `[]` (nếu thành `[]` thì mục "mọi luật" bị bỏ ở §3.4); trường lạ bị bỏ qua; trường vắng nhận mặc định |
| `IntegrationTests` | Đối chiếu | §4.3 |
| `Identity.Api.Tests` | Thuần | `SnapshotFactory`: chỉ mục `enabled`; `disabled` ⇒ rỗng + email null; không còn mục ⇒ email null; thứ tự xác định; `SnapshotPublisherLoop` (store + bus giả): publish lỗi ⇒ không đánh dấu, dừng batch, lùi thời gian; đánh dấu đúng version đã đọc; thay đổi trong lúc publish ⇒ lần sau gửi tiếp; `BatchSize` được tôn trọng |
| | Postgres (`identity_test_<guid>`) | Mỗi biến cố §2.3 tăng/không tăng `version`; `ReadPending` một ảnh nhất quán khi có ghi đồng thời; đánh dấu không kéo lùi; index partial được dùng (`EXPLAIN`); CLI tiến trình thật không có khóa ký; `--dry-run` không đổi gì |
| | Harness MassTransit | Publish đúng kiểu và đúng trường; lỗi bus không ảnh hưởng API |
| | RabbitMQ thật (vhost riêng) | `Mandatory`: chưa có binding ⇒ lỗi, không đánh dấu; có binding ⇒ thành công. Cần `docker compose up -d rabbitmq` |
| | Log | Mức Trace: không email đầy đủ, không thân snapshot |
| `Notification.Worker.Tests` | Thuần | `SnapshotValidator`: cả bảng §3.4, đặc biệt lọc rỗng ⇒ bỏ mục, không ra `[]` |
| | Postgres (`notification_test_<guid>`) | Bản mới áp; trùng và cũ không làm gì; bản cũ không hồi sinh sau danh sách rỗng; 20 snapshot đồng thời ⇒ thắng bản lớn nhất; `id` giữ nguyên qua xóa-rồi-tạo-lại, **cooldown còn hiệu lực**; dòng có thông báo vẫn về hưu được (FK); không đè dòng seed; seed không đè dòng identity; hủy `pending`/`failed`, không đụng `sending`/`sent`; retire seed idempotent, bật lại được |
| | Harness MassTransit | Cấu hình endpoint production; rác không retry, không Fault; `NpgsqlException` có retry; `Mandatory` không làm hỏng consumer |
| | Allowlist | Domain lạ ⇒ `rejected`; sweeper cũng bị chặn; `*` + SMTP thật ⇒ từ chối khởi động; rỗng ⇒ không gửi |
| | Log | Mức Trace (`LogLeakTests`): không địa chỉ đầy đủ |

**Thử đột biến** (sửa tạm, phải đỏ, khôi phục, kiểm SHA-256):
Identity: bỏ `AND published_version < @v`; đánh dấu **trước** publish; đánh dấu dù publish lỗi; bỏ `Mandatory`; đọc user và subscription bằng hai câu; bỏ tăng `version` ở từng đường trong 4 đường ghi; thêm tăng `version` ở đổi vai trò; gửi cả mục `enabled=false`; gửi mục khi user `disabled`; gửi email khi danh sách rỗng; log email không che; CLI đổi sang `published_version = 0`.
Notification: bỏ so `Version`; `<` thành `<=`; ghi version ngoài giao dịch; bỏ lọc mã luật lạ; để lại `[]` sau lọc; bỏ lọc vùng lạ; bỏ lọc mức lạ; bỏ `WHERE origin='identity'` ở (2) và (3); `DELETE` thay về hưu; bỏ xóa email khi về hưu; bỏ (4); consumer throw khi rác; `Active=false` vẫn áp danh sách; không retire seed; bỏ allowlist; validator nhận `*` với SMTP thật; log email không che.

### 8.2 Bước 3: chuẩn bị

Đo ổ C: trước/sau **mỗi** build, dừng dưới 5 GB. **Hôm nay 7,5 GB**; Bước 2 của Identity từng ngốn ~0,9 GB. Chỉ build `identity-api` và `notification-worker`. `JWT_SIGNING_KEY` chỉ kiểm set/not-set. Không `down -v`, không prune, không `docker compose config`. Dữ liệu thử chỉ `@test.invalid`, mật khẩu sinh lúc chạy, không in. Script chỉ trong `.tmp/`. Ghi số dòng bốn database trước khi bắt đầu.

### 8.3 Bước 3: kịch bản

**3a. Khởi động, seed, thứ tự.**
1. Khởi động **Identity trước** (queue mới chưa tồn tại), tạo user thử ⇒ `published_version` **chưa tăng** (kiểm `Mandatory` thật).
2. Khởi động Notification ⇒ snapshot được nhận mà không cần thao tác.
3. Seed: 3 dòng thành `enabled=false`; restart 2 lần không đổi gì.

**3b. Luồng đầy đủ qua Gateway 5000.**
Người dùng: **A** (Hà Nội, warning, mọi luật), **B** (Hà Nội, critical), **C** (HCMC), **D** (không chọn vùng). Đăng ký → đăng nhập → `PUT /api/identity/me/subscriptions/{region}`.
1. Trong ≤ 10 s: đúng các dòng `origin='identity'`; D không có dòng nào và message của D không có email.
2. `tools/publish-event.mjs measurement` Hà Nội `aqi=162`, `humidity=92` (có thể thay bằng `Ingestion:Scenario`) → Alert raise 2 → **A đúng 2 mail, B 0, C 0, D 0** (đọc MailHog, chỉ in người nhận đã che).
3. Phát lại ×3 → không có gì mới.
4. A xóa rồi tạo lại Hà Nội, đợt cảnh báo mới trong 60 phút → **vẫn `suppressed`** (cooldown sống).
5. Về hưu: A xóa Hà Nội, đợt mới → 0 mail. Vô hiệu hóa B đang đăng ký `critical` → 0 mail, email đã bị xóa khỏi dòng; bật lại → nhận lại, cùng `id`.
6. Đổi tên → mail mới có tên mới.

**3c. Lỗi và phục hồi.**
1. Dừng RabbitMQ: API vẫn 200; số user chờ > 0; bật lại → về 0.
2. Dừng Notification: đổi subscription → queue giữ; bật lại → áp đúng bản mới nhất.
3. Publish tay (Management API, script trong `.tmp/`; `tools/` không sửa): bản cũ, bản trùng, rác (`Version=0`, vùng lạ, mức lạ, luật lạ, `RuleIds=[]`) → đúng theo §3.4, queue `_error` rỗng.
4. CLI: `--dry-run`; rồi chạy thật → số chờ về 0, tốc độ đúng giới hạn; xóa `subscription_sync_state` của user thử rồi chạy lại → phục hồi.
5. Đếm rò rỉ log **trước khi** tạo lại container (email đầy đủ, mật khẩu thử, khóa JWT đếm trong container; chỉ in số).

**Dọn:** in số dòng trước khi xóa; `DELETE` có điều kiện (`@test.invalid` ở `identity_db`; `user_id` tương ứng ở `notification_db`, gồm `subscription_sync_state`, `notifications`, deliveries; dòng kịch bản ở `alert_db`, `source LIKE 'manual-%'` ở `environmental_db`); MailHog xóa theo ID. Không `TRUNCATE`. Giữ ingestion tắt trong lúc chạy để số dòng so được. **Bốn database so số dòng trước/sau phải giống hệt**, ngoại trừ 3 dòng seed đã có chủ đích chuyển `enabled=false`.

## 9. Phạm vi và thứ tự commit

| Tầng | Contracts | Identity | Notification |
|---|---|---|---|
| Domain | 2 record (+ `ContractShapeTests`) | `SnapshotFactory`, `ISnapshotOutbox`, `ISnapshotPublisher`, `SnapshotPublisherLoop`, bản in-memory | `SnapshotValidator`, `ISubscriptionSyncStore`, bản in-memory, chốt allowlist |
| Data | — | `PostgresSnapshotOutbox`, index, `SubscriptionSyncCli` | `PostgresSubscriptionSyncStore`, bảng `subscription_sync_state`, câu retire seed |
| Messaging | — | `MassTransitSnapshotPublisher` (`Mandatory`, confirm) | `SubscriptionSnapshotConsumer`, `SubscriptionSyncEndpoint` |
| Hosting | — | `SubscriptionSnapshotPublisherService`, options + validator, CLI trong `Program.cs` | Đăng ký trong `Program.cs`, options + validator |

Không sửa: Alert, Ingestion, Environmental, Gateway, `tools/`.

**Thứ tự commit (Bước 2, sau khi nhóm đồng ý Contracts):**
1. `feat(contracts)`: 2 record + test hình dạng / serializer. (Dừng nếu serializer không như giả định.)
2. `feat(identity)`: outbox + `SnapshotFactory` + store + test.
3. `feat(identity)`: publisher nền + `Mandatory` + test (cả vhost thật).
4. `feat(identity)`: CLI `--republish-subscriptions`.
5. `feat(notification)`: bảng state, validator, store + test.
6. `feat(notification)`: consumer + endpoint.
7. `feat(notification)`: retire seed.
8. `feat(notification)`: allowlist (nếu câu 15 chọn (c)).
9. `chore(compose)`: `docker-compose.yml`, `.env.example` (chỉ biến môi trường).
10. `test(integration)`: đối chiếu chéo.
11. `docs`: kết quả Bước 2. CLAUDE.md commit riêng ở cuối Bước 3.

Biến môi trường mới: `IDENTITY_SUBSCRIPTION_SYNC_ENABLED` (`true`), `IDENTITY_SUBSCRIPTION_SYNC_INTERVAL` (`00:00:05`), `NOTIFICATION_ALLOWED_EMAIL_DOMAINS` (`*`); đổi mặc định `NOTIFICATION_SEED_ENABLED` (`false`). Không có bí mật mới.

## 10. Câu hỏi mở

1. **[BẮT BUỘC, cả nhóm] Thêm `UserSubscriptionsSnapshot` + `UserSubscriptionEntry` vào Contracts?** **Mặc định: có**, đúng như §1. Bước 2 không bắt đầu nếu chưa có xác nhận.
2. **`RuleIds` là Guid hay mã chuỗi?** **Mặc định: Guid** (§1).
3. **`Email` / `DisplayName` null khi không còn mục nào?** **Mặc định: có.** Thay thế: luôn gửi.
4. **Snapshot chỉ mang mục đang hiệu lực, bỏ `Enabled` và `SubscriptionId`?** **Mặc định: có.**
5. **Outbox theo trạng thái (không có bảng outbox)?** **Mặc định: có.**
6. **`PollInterval` 5 s, `BatchSize` 100 (tối đa 20 user/giây)?** **Mặc định: có.**
7. **`Mandatory = true`?** **Mặc định: có**, kiểm trên RabbitMQ thật; không chạy được thì DỪNG và báo. Thay thế: quy trình khởi động + CLI.
8. **Guid luật lạ?** **Mặc định: chỉ bỏ Guid lạ; rỗng sau lọc thì bỏ cả mục.** Thay thế: giữ nguyên trong `rule_ids` (§3.4).
9. **Read model không bao giờ `DELETE`, chỉ về hưu và xóa email?** **Mặc định: có.**
10. **Hủy mail `pending`/`failed` khi người nhận không còn đăng ký?** **Mặc định: có**, cùng giao dịch.
11. **Queue riêng `notification-user-subscriptions`?** **Mặc định: có.**
12. **`Seed:Enabled=false` cả trong `appsettings.json` (không chỉ compose)?** **Mặc định: có.**
13. **Tự động tắt các dòng seed lúc khởi động khi seed tắt?** **Mặc định: có**, không xóa.
14. **Tên và cách chạy CLI: `--republish-subscriptions [--dry-run]`, tăng `version` toàn bộ?** **Mặc định: có.**
15. **Rủi ro lạm dụng email: (a), (b) hay (c)?** **Mặc định: (c) + ghi giới hạn (a); (b) trước khi có SMTP thật.** Chọn (b) ở bước này thì phải **gỡ ràng buộc "Gateway không sửa"** và duyệt thêm package hoặc event.
16. **Mặc định `*` trong compose khi SMTP là MailHog; `appsettings.json` rỗng = không gửi?** **Mặc định: có.** Thay thế: compose chỉ cho `test.invalid,envirowatch.local` (demo phải dùng đúng domain đó).
17. **Bước 2 có test trên RabbitMQ thật (vhost riêng, cần `docker compose up -d rabbitmq`)?** **Mặc định: có**, vì `Mandatory` không test được bằng harness.
18. **Bước 3 giữ ingestion tắt và phát số đo tay bằng `tools/publish-event.mjs`?** **Mặc định: có.** Thay thế: `Ingestion:Scenario` như các bước trước.
19. **Message còn trong `notification-user-subscriptions_error` sau Bước 3?** **Mặc định: báo số lượng, hỏi trước khi purge.**
20. **Sửa chú thích dẫn chiếu ở Identity §9 và Notification §2 (chỉ thêm một dòng trỏ sang tài liệu này)?** **Mặc định: có**, trong commit `docs` cuối Bước 2.

## 11. Giới hạn đã biết và điều chưa kiểm chứng

**Giới hạn (chấp nhận, ghi vào CLAUDE.md sau Bước 3):**

- **Nhất quán sau:** đổi subscription có hiệu lực sau tối đa ~5 s + độ trễ queue. Trong khoảng đó, hoặc khi Identity/RabbitMQ sập, cảnh báo vẫn gửi theo bản cũ. Vô hiệu hóa tài khoản không có hiệu lực tức thì ở Notification.
- **Chưa xác minh email** (§7). Allowlist không phân biệt được người thật trong cùng domain.
- **`notification_deliveries.recipient` vẫn giữ email** làm nhật ký gửi, kể cả sau khi người dùng hủy hoặc bị khóa; chưa có chính sách retention.
- **Email trong `..._error`** tới khi được xóa (§6).
- **Giả mạo trên bus** (§6): dev dùng `guest`, mọi service chung vhost.
- **Khôi phục `identity_db` từ sao lưu** làm `version` thụt lùi (§5), cần thao tác tay.
- **Log `ERR` của MassTransit khi publish bị trả lại:** mỗi lần thử lại, MassTransit tự ghi một dòng `S-FAULT` mức ERR kèm stack trace; tối đa khoảng một dòng mỗi lần thử (khoảng lùi tối đa 60 s), không có dữ liệu nhạy cảm (đếm ở 3a). Cam kết "tối đa một Warning mỗi phút" chỉ áp cho log của service. Chủ dự án đã chấp nhận.
- **Một publisher:** nhiều instance chỉ gửi trùng (an toàn), không phân chia việc.
- **Snapshot hỏng do dữ liệu DB của Identity** bị bỏ qua và kẹt ở trạng thái chờ; nếu số dòng đó ≥ `BatchSize` thì có thể chặn các user sau trong thứ tự `id`. Rất khó xảy ra vì DB có CHECK.
- **Mục bị bỏ (vùng/mức/luật lạ) cần chạy CLI** sau khi triển khai bản vá.
- **Đồng bộ một chiều:** Vue chưa đọc được thông báo in-app; không có mail "đã hết cảnh báo" (không có `AlertResolved`).

**Chưa kiểm chứng tại thời điểm viết (Bước 1 chỉ đọc, không build, không chạy test):**

- API `Mandatory` và kiểu exception khi message bị trả lại trong MassTransit 8.3.4 (§2.2). **Là điều kiện then chốt.**
- Hành vi `IBus.Publish` khi broker sập có tôn trọng `CancellationToken` đúng mức không (§2.1).
- Serializer MassTransit với `IReadOnlyList<Guid>?` null, trường lạ, trường vắng (§1.2, §8.1).
- Mặc định `PublisherConfirmation` (sẽ đặt tường minh nên không còn phụ thuộc).
- `IdentityCrossCheckTests` và `AlertRuleTableCrossCheckTests` chỉ được đọc, chưa chạy ở bước này.
- `.env` của các thành viên khác có thể đang đặt `NOTIFICATION_SEED_ENABLED=true`.
- Dung lượng build thật cho Bước 2 và 3; ổ C: chỉ còn **7,5 GB**, sát ngưỡng dừng 5 GB.
- Các ước lượng khối lượng ở §7 là ước lượng, không phải số đo.

## 12. Quyết định đã chốt (chủ dự án duyệt 2026-11-08)

| Câu | Quyết định |
|---|---|
| 1 | Cả nhóm đồng ý thêm `UserSubscriptionsSnapshot` + `UserSubscriptionEntry`. |
| 2–14, 16–20 | Theo mặc định §10. |
| 15 | **(c)** allowlist domain ở cửa gửi: `*` chỉ khi SMTP là mailhog / localhost, `*` với SMTP thật thì từ chối khởi động, `appsettings.json` mặc định rỗng = không gửi. Giới hạn của (a) được ghi nhận. **Xác minh email (b) là TODO BẮT BUỘC trước khi có SMTP thật hoặc triển khai công khai.** |

Bổ sung khi duyệt: test rollback từng bước (2)–(4) kể cả bản ghi Version; `RuleIds = null` đi trọn đường; `region_id <> ALL(@regions)` với mảng rỗng và một phần tử; Bước 3b đo độ trễ đổi subscription → dòng xuất hiện ở Notification; CLAUDE.md (cuối Bước 3) thêm TODO xác minh email và liên kết hủy đăng ký trong mail.

## 13. Kết quả Bước 2 (2026-11-08)

**Test** (cần `postgres` + `rabbitmq` đang chạy):

| Project | Trước | Sau | Mới |
|---|---|---|---|
| `EnviroWatch.Identity.Api.Tests` | 322 | **388** | 66 |
| `EnviroWatch.Notification.Worker.Tests` | 113 | **217** | 104 |
| `EnviroWatch.Gateway.Tests` | 283 | **283** | 0 |
| `EnviroWatch.IntegrationTests` | 133 | **154** | 21 |

Alert, Ingestion, Environmental: không sửa, test của chúng **không chạy lại** ở bước này (Contracts chỉ thêm record). Sau khi chạy không còn database `%_test_%` hay vhost `envirowatch-test-*`.

**Các điểm "chưa kiểm chứng" ở §11:**

| Điểm | Kết quả |
|---|---|
| `Mandatory` trong MassTransit 8.3.4 | **Hoạt động** trên RabbitMQ thật. API: `context.TryGetPayload<RabbitMqSendContext>(out var r)` rồi `r.Mandatory = true`. Không có binding → `MassTransit.MessageReturnedException`, không đánh dấu đã phát; có binding rồi thì lượt sau gửi được. Đối chứng không có cờ: broker vứt bỏ, không lỗi |
| `IBus.Publish` khi broker không tới được | Tôn trọng `CancellationToken` (bus trỏ cổng không có gì lắng nghe, timeout 2 s, không treo) |
| Serializer với `RuleIds` null, `[]`, trường lạ, trường vắng | Đúng giả định: null vẫn null, `[]` vẫn `[]`, trường lạ bị bỏ qua, trường vắng nhận null. Qua transport thật `RuleIds = null` cũng giữ nguyên |
| `PublisherConfirmation` | Đặt tường minh trong `Program.cs` |
| Hai test đối chiếu bảng luật | Đã chạy, xanh |
| `.env` của thành viên khác; dung lượng Bước 3 | Vẫn chưa biết |

**Thử đột biến:** 41 đột biến, **40 đỏ, 1 sống**. Sửa tạm, chạy test liên quan, khôi phục, kiểm SHA-256 từng file; script trong `.tmp/` đã xóa.

- I16 (bỏ `PublishTimeout`) ban đầu đỏ theo cách treo (phép thử cắt ở 420 s). Test `Hanging_broker_...` đã thêm `WaitAsync(10 s)` để đỏ nhanh.
- **N22 sống** (`LastIndexOf('@')` → `IndexOf('@')` trong `RecipientDomainPolicy`). Tương đương ở đường chạy thật: hai hàm chỉ khác nhau khi địa chỉ có từ hai `@`, mà `MimeMessageFactory` đã từ chối địa chỉ đó bằng `IsValidEmail` trước khi hỏi allowlist. Chủ dự án chấp nhận là tương đương. Test cũ `Domain_is_taken_after_the_last_at_sign` đã đổi tên thành `Address_is_refused_when_an_allowed_domain_appears_only_before_a_foreign_one`, đúng điều nó chứng minh.

**Sự cố cô lập trong lúc thử đột biến:** test `Real_process_refuses_to_start_with_wildcard_on_a_real_smtp` ban đầu không đặt chuỗi kết nối riêng. Đột biến N17 tắt validator nên worker khởi động thật bằng `appsettings.json`, chạy 60 giây trên `notification_db` và vhost `/`. Hậu quả: 3 dòng seed thành `enabled=false` (17:50:16 giờ máy), bảng `subscription_sync_state` rỗng được tạo, queue durable `notification-user-subscriptions` + exchange + binding được tạo. Không có mail, không có dữ liệu `notifications`; `identity_db` không đổi. Test đã sửa để trỏ vào DB và broker không tồn tại; chạy lại N17 đỏ sau 9 giây và không chạm dịch vụ thật. Phần trạng thái đã đổi chờ chủ dự án quyết trước Bước 3.

**Khác bản nháp:**

- §2.1 nói snapshot lỗi dựng thì bỏ qua và đi tiếp: **không cài**, vì không có đường nào làm `SnapshotFactory` ném lỗi. Hệ quả: giới hạn "snapshot hỏng chặn hàng đợi" ở §11 không còn áp dụng theo hướng đó.
- Thêm vào Notification: kiểm cấu hình trước khi khởi động, sai thì một dòng `FTL` nêu tên khóa rồi thoát mã 1 (cùng cách Identity), để ca `*` với SMTP thật không in stack trace.
- `SeedOptions.Enabled` mặc định `false` trong code, không chỉ trong `appsettings.json`.
- CLI không chạy bootstrapper: chưa có bảng thì cũng chưa có user nào để xếp hàng; lỗi DB trả mã 1.

**Chưa kiểm chứng (để Bước 3):** đoạn nối trong hai `Program.cs` (đăng ký publisher nền, nhánh `else` tắt seed lúc khởi động, endpoint thật của consumer trên RabbitMQ); độ trễ thực tế; luồng đầy đủ qua Gateway tới MailHog. Allowlist kiểm bằng `MimeMessageFactory` và `SmtpEmailSender` thật, nhưng chưa qua SMTP thật.
