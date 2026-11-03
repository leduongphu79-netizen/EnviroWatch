# Alert Service — Thiết kế (Giai đoạn 1)

> Bản nháp thiết kế, **chưa viết code C#**. Nguồn tham chiếu logic: `prototype/src/alerts.js`,
> `prototype/src/metrics.js`, `prototype/tests/prototype.test.js`.
> Event contract (`EnviroWatch.Contracts.Events`) **không thay đổi**.

## 1. Phạm vi

Alert Service (`src/Services/Alert/EnviroWatch.Alert.Worker`) là một worker không expose HTTP:

```
MeasurementRecorded  ──(RabbitMQ)──▶  Alert.Worker  ──(RabbitMQ)──▶  AlertTriggered
                                           │                          CompositeAlertTriggered
                                           ▼
                                      alert_db (Postgres)
                                      - latest readings mỗi region
                                      - alert đang active (chống báo trùng)
                                      - lịch sử raised / resolved
```

Trách nhiệm:

1. Nhận từng `MeasurementRecorded` (một metric, một region, một thời điểm).
2. Cập nhật "ảnh chụp" (snapshot) các metric mới nhất của region đó.
3. Đánh giá 11 luật (7 đơn + 4 composite) trên snapshot.
4. So với tập alert đang active: cái mới → **raise**, cái vừa hết → **resolve**, cái đang kéo dài → **không phát lại**.
5. Publish `AlertTriggered` (luật đơn) / `CompositeAlertTriggered` (luật composite) cho mỗi lần raise.

Ngoài phạm vi: gọi API ngoài (Ingestion), gửi email (Notification), HTTP API đọc alert (Phase 2).

## 2. Đối chiếu prototype ↔ contract C#

Contract đã chốt, nên có 4 điểm cần "khớp nối". Đây là các điểm quan trọng nhất của thiết kế:

| # | Prototype (JS) | Contract C# | Cách xử lý |
|---|---|---|---|
| 1 | `rule.id` là string (`aqi-unhealthy`) | `AlertTriggered.RuleId` là `Guid` | Mỗi luật có **cả hai**: `Code` (string, giữ nguyên từ prototype — dùng để log, làm khóa dedup, đọc DB) và `Id` (`Guid` hằng số viết cứng trong catalog — đưa lên message bus). Bảng ở §4 ghi rõ Guid của từng luật. Không sinh Guid random lúc runtime (sẽ mất tính ổn định giữa các lần restart). |
| 2 | `region.id` là slug (`hanoi`) | `RegionId` là `Guid` | Alert Service **không map gì cả** — nó chỉ đọc `RegionId` từ `MeasurementRecorded` rồi copy sang event đầu ra. Việc slug ↔ Guid thuộc Ingestion/Identity. |
| 3 | `evaluate(latest)` nhận snapshot đủ 13 metric | Consumer chỉ nhận **1 metric mỗi lần** | Service phải tự giữ snapshot mới nhất theo region (`IRegionReadingStore`). Đây là khác biệt kiến trúc lớn nhất so với prototype (prototype poll cả 13 metric một lượt nên luôn có snapshot đầy đủ). |
| 4 | `AlertTracker` phát event `type: resolved` | **Contract không có `AlertResolved`** | Resolve được **ghi nhận nội bộ**: xóa khỏi `active_alerts`, ghi một dòng `alert_events` với `type='resolved'`, log Serilog, và gọi `IAlertSink.AlertResolvedAsync(...)`. **Không publish message mới** — nếu muốn Notification gửi mail "đã hết cảnh báo" thì phải thêm record `AlertResolved` vào Contracts, đó là đổi contract → **cần bạn đồng ý trước**. Xem §9. |

Hai event đầu ra chia theo `rule.all.length > 1`, đúng như cờ `composite` của prototype:

| Số điều kiện | Event | Field map |
|---|---|---|
| 1 (luật đơn) | `AlertTriggered` | `Metric` = metric của điều kiện, `Value` = giá trị đo thực tế, `Threshold` = ngưỡng luật |
| ≥2 (composite) | `CompositeAlertTriggered` | `Conditions[i]` = `CompositeAlertCondition(Metric, Value=thực tế, Threshold=ngưỡng, Comparator=">=")`, `Advice` = advice của luật |

`Severity` giữ đúng chuỗi của prototype: `"warning"` / `"critical"` (không đổi thành "high"/"low").

## 3. Class / interface dự kiến

Toàn bộ nhóm **Domain** không tham chiếu MassTransit, RabbitMQ hay EF Core — chạy được bằng unit test thuần (Bước 2).

```mermaid
classDiagram
    direction LR

    class Comparator {
        <<enumeration>>
        Gte
        Gt
        Lte
        Lt
    }

    class AlertCondition {
        +string Metric
        +Comparator Op
        +double Threshold
        +bool IsMet(double actual)
    }

    class IAlertRule {
        <<interface>>
        +Guid Id
        +string Code
        +string Name
        +string Severity
        +string Advice
        +IReadOnlyList Conditions
        +bool IsComposite
    }

    class AlertRule {
        record : implements IAlertRule
    }

    class AlertRuleCatalog {
        <<static>>
        +IReadOnlyList Default
        +IAlertRule ByCode(string code)
    }

    class MetricSnapshot {
        +IReadOnlyDictionary Values
        +bool TryGet(string metric, out double v)
    }

    class EvaluatedCondition {
        +string Metric
        +Comparator Op
        +double Threshold
        +double Actual
    }

    class TriggeredAlert {
        +Guid RuleId
        +string RuleCode
        +string Name
        +string Severity
        +bool IsComposite
        +string Advice
        +IReadOnlyList Conditions
    }

    class IAlertEvaluator {
        <<interface>>
        +IReadOnlyList Evaluate(MetricSnapshot snapshot)
    }

    class AlertEvaluator {
        implements IAlertEvaluator
    }

    class ActiveAlert {
        +Guid RegionId
        +string RuleCode
        +Guid RuleId
        +string Severity
        +DateTimeOffset Since
        +DateTimeOffset LastSeen
        +IReadOnlyList Conditions
    }

    class IActiveAlertStore {
        <<interface>>
        +Task GetActiveAsync(Guid regionId)
        +Task AddAsync(ActiveAlert a)
        +Task RefreshAsync(ActiveAlert a)
        +Task RemoveAsync(Guid regionId, string ruleCode)
    }

    class InMemoryActiveAlertStore {
        implements IActiveAlertStore
    }
    class EfActiveAlertStore {
        implements IActiveAlertStore
    }

    class AlertStateChange {
        +IReadOnlyList Raised
        +IReadOnlyList Resolved
    }

    class AlertStateTracker {
        +Task UpdateAsync(Guid regionId, IReadOnlyList triggered, DateTimeOffset now)
    }

    class IRegionReadingStore {
        <<interface>>
        +Task ApplyAsync(Guid regionId, string metric, double value, DateTimeOffset recordedAt)
    }
    class InMemoryRegionReadingStore {
        implements IRegionReadingStore
    }
    class EfRegionReadingStore {
        implements IRegionReadingStore
    }

    class IAlertSink {
        <<interface>>
        +Task AlertRaisedAsync(RaisedAlert r, CancellationToken ct)
        +Task AlertResolvedAsync(ActiveAlert a, DateTimeOffset at, CancellationToken ct)
    }
    class RecordingAlertSink {
        test double
    }
    class MassTransitAlertSink {
        Buoc 3 : publish ra RabbitMQ
    }

    class AlertProcessingService {
        +Task HandleAsync(Guid regionId, string metric, double value, DateTimeOffset at, CancellationToken ct)
    }

    class MeasurementRecordedConsumer {
        IConsumer of MeasurementRecorded : Buoc 3
    }

    IAlertRule <|.. AlertRule
    AlertRule *-- AlertCondition
    AlertRuleCatalog --> IAlertRule
    IAlertEvaluator <|.. AlertEvaluator
    AlertEvaluator --> AlertRuleCatalog
    AlertEvaluator --> MetricSnapshot
    AlertEvaluator --> TriggeredAlert
    TriggeredAlert *-- EvaluatedCondition
    AlertStateTracker --> IActiveAlertStore
    AlertStateTracker --> AlertStateChange
    IActiveAlertStore <|.. InMemoryActiveAlertStore
    IActiveAlertStore <|.. EfActiveAlertStore
    IRegionReadingStore <|.. InMemoryRegionReadingStore
    IRegionReadingStore <|.. EfRegionReadingStore
    IAlertSink <|.. RecordingAlertSink
    IAlertSink <|.. MassTransitAlertSink
    AlertProcessingService --> IRegionReadingStore
    AlertProcessingService --> IAlertEvaluator
    AlertProcessingService --> AlertStateTracker
    AlertProcessingService --> IAlertSink
    MeasurementRecordedConsumer --> AlertProcessingService
```

Ánh xạ sang prototype:

| Prototype | C# |
|---|---|
| `RULES` | `AlertRuleCatalog.Default` |
| `OPS` | `Comparator` enum + `AlertCondition.IsMet` |
| `evaluate(latest, rules)` | `AlertEvaluator.Evaluate(MetricSnapshot)` |
| `AlertTracker.active` (Map) | `IActiveAlertStore` (in-memory ở Bước 2, EF/Postgres ở Bước 3) |
| `AlertTracker.update(...)` | `AlertStateTracker.UpdateAsync(...)` |
| `AlertTracker.events` | bảng `alert_events` (lịch sử raised/resolved) |
| `onRaised` callback | `IAlertSink.AlertRaisedAsync` |
| `AlertTracker.activeFor(regionId)` | `IActiveAlertStore.GetActiveAsync(regionId)` |

Vị trí file (giữ đúng cấu trúc project trong CLAUDE.md, **không thêm csproj mới**):

```
src/Services/Alert/EnviroWatch.Alert.Worker/
  Domain/            # thuần: không RabbitMQ, không EF        <- Bước 2
    Comparator.cs  AlertCondition.cs  IAlertRule.cs  AlertRule.cs
    AlertRuleCatalog.cs  MetricCatalog.cs
    MetricSnapshot.cs  EvaluatedCondition.cs  TriggeredAlert.cs
    IAlertEvaluator.cs  AlertEvaluator.cs
    ActiveAlert.cs  RaisedAlert.cs  AlertStateChange.cs
    IActiveAlertStore.cs  AlertStateTracker.cs
    IRegionReadingStore.cs  IAlertSink.cs
    AlertProcessingService.cs
    InMemory/InMemoryActiveAlertStore.cs  InMemory/InMemoryRegionReadingStore.cs
  Data/              # EF Core                                 <- Bước 3
    AlertDbContext.cs  ActiveAlertEntity.cs  AlertEventEntity.cs
    RegionReadingEntity.cs  EfActiveAlertStore.cs  EfRegionReadingStore.cs
    AlertDbBootstrapper.cs
  Messaging/         # MassTransit                              <- Bước 3
    MeasurementRecordedConsumer.cs  MassTransitAlertSink.cs
  Program.cs
```

## 4. Bảng luật (chép từ `prototype/src/alerts.js`, không sửa ngưỡng)

`Severity`: `warning` / `critical`. Tất cả điều kiện hiện tại dùng `>=`.
Cột **RuleId (Guid)** là hằng số viết cứng, cố định vĩnh viễn cho từng luật.

### 4.1 Luật đơn (7) → publish `AlertTriggered`

| # | Code | Tên | Điều kiện | Severity | RuleId (Guid) | Advice |
|---|---|---|---|---|---|---|
| 1 | `aqi-unhealthy` | Unhealthy air quality | `aqi >= 151` | warning | `a1000001-0000-4000-8000-000000000001` | Limit prolonged outdoor activity; sensitive groups should stay indoors. |
| 2 | `aqi-very-unhealthy` | Very unhealthy air quality | `aqi >= 201` | **critical** | `a1000001-0000-4000-8000-000000000002` | Avoid outdoor activity and wear a certified mask if you must go out. |
| 3 | `uv-very-high` | Very high UV index | `uv >= 8` | warning | `a1000001-0000-4000-8000-000000000003` | Use sunscreen, a hat and sunglasses; avoid midday sun. |
| 4 | `extreme-heat` | Extreme heat | `temperature >= 35` | warning | `a1000001-0000-4000-8000-000000000004` | Stay hydrated and avoid strenuous outdoor work. |
| 5 | `harmful-noise` | Harmful noise level | `noise >= 85` | warning | `a1000001-0000-4000-8000-000000000005` | Prolonged exposure can damage hearing; use ear protection. |
| 6 | `strong-wind` | Strong wind | `wind >= 62` | warning | `a1000001-0000-4000-8000-000000000006` | Secure loose objects and avoid exposed areas. |
| 7 | `heavy-rain` | Heavy rain | `rainfall >= 7.6` | warning | `a1000001-0000-4000-8000-000000000007` | Expect flooding on low-lying roads; allow extra travel time. |

### 4.2 Luật composite (4) → publish `CompositeAlertTriggered`

| # | Code | Tên | Điều kiện (phải thỏa **TẤT CẢ**) | Severity | RuleId (Guid) | Advice |
|---|---|---|---|---|---|---|
| 8 | `respiratory-risk` | Respiratory risk (polluted + humid air) | `aqi >= 101` **AND** `humidity >= 85` | warning | `a1000002-0000-4000-8000-000000000001` | Humid, polluted air is harder on the lungs; people with asthma or COPD should stay indoors. |
| 9 | `heat-stress` | Heat stress (hot + humid) | `temperature >= 33` **AND** `humidity >= 70` | warning | `a1000002-0000-4000-8000-000000000002` | Sweat evaporates poorly in humid heat; rest in shade and drink water often. |
| 10 | `sun-and-heat` | Outdoor exertion risk (strong sun + heat) | `uv >= 8` **AND** `temperature >= 33` | warning | `a1000002-0000-4000-8000-000000000003` | Postpone outdoor exercise until the evening. |
| 11 | `storm` | Storm conditions (wind + rain) | `wind >= 38` **AND** `rainfall >= 2.5` | **critical** | `a1000002-0000-4000-8000-000000000004` | Avoid travelling if possible; stay away from trees and signs. |

Quy tắc đánh giá (giống `evaluate` trong prototype, từng chữ):

- Điều kiện **met** ⟺ metric có mặt trong snapshot **và** là số hợp lệ **và** phép so sánh đúng.
- Luật trigger ⟺ **mọi** điều kiện đều met → **thiếu một metric thì luật không bao giờ trigger**.
- Thứ tự kết quả theo thứ tự khai báo trong catalog.
- Một đợt đo có thể trigger nhiều luật cùng lúc (ví dụ `aqi=162, humidity=92` → `aqi-unhealthy` + `respiratory-risk`).
- `aqi=250` trigger **cả** `aqi-unhealthy` **và** `aqi-very-unhealthy` (hai alert riêng biệt — prototype không nén cấp độ).

### 4.3 Bảng ánh xạ `Code` → `RuleId` (một nguồn duy nhất)

Toàn bộ Guid của luật nằm **đúng một chỗ**: `Domain/AlertRuleIds.cs`. `AlertRuleCatalog` không
viết Guid trực tiếp, nó gọi `AlertRuleIds.For("aqi-unhealthy")`. Bảng này là **đông cứng** — một
khi đã publish ra bus thì không được đổi, vì Notification/Environmental sẽ lưu `RuleId` làm khóa.

Hai test bảo vệ bảng (xem §7):

- `Rule_ids_are_unique` — không có hai luật nào trùng Guid.
- `Rule_ids_match_the_frozen_mapping_table` — so từng Guid với chuỗi literal viết trong test; ai
  sửa giá trị trong `AlertRuleIds` thì test đỏ ngay.

### 4.4 Metric mà Alert Service dùng (`MetricCatalog`)

Alert Service **chỉ** cần: tên metric (để validate luật) và đơn vị (để log / hiển thị).
Danh sách 13 tên metric lấy từ `EnviroMetrics.All` trong `EnviroWatch.Contracts` — không
khai báo lại string literal.

| Metric | Unit |
|---|---|
| `aqi` | *(không đơn vị)* |
| `pm25`, `pm10`, `co`, `no2`, `so2`, `o3` | µg/m³ |
| `temperature` | °C |
| `humidity` | % |
| `uv` | *(không đơn vị)* |
| `rainfall` | mm |
| `wind` | km/h |
| `noise` | dB |

**Không** port bands phân loại (`classify`) và `pm25ToAqi` từ `prototype/src/metrics.js` sang Alert
Service: luật cảnh báo so sánh thẳng với ngưỡng của chính nó, không dùng band nào. Hai thứ đó
thuộc Environmental/Ingestion Service (hiển thị màu, simulator) — để Phase sau, ở đúng service cần chúng.

> **TODO Phase 2:** chuyển `MetricCatalog` lên `src/BuildingBlocks/EnviroWatch.Contracts` (hoặc
> `EnviroWatch.Common`) để Environmental/Ingestion/Notification dùng chung **một** nguồn metric +
> đơn vị, tránh mỗi service giữ một bản.

## 5. Pseudocode — xử lý một `MeasurementRecorded`

```
# MeasurementRecordedConsumer.Consume(ctx)   [Bước 3, lớp vỏ mỏng]
msg = ctx.Message
if msg.Metric not in EnviroMetrics.All:
    log.Warning("metric lạ {Metric}, bỏ qua", msg.Metric);  return    # không throw -> không retry vô ích
if double.IsNaN(msg.Value) or double.IsInfinity(msg.Value):
    log.Warning("giá trị không hợp lệ, bỏ qua");            return
await processing.HandleAsync(msg.RegionId, msg.Metric, msg.Value, msg.Timestamp, ct)


# AlertProcessingService.HandleAsync(regionId, metric, value, at, ct)   [Bước 2, thuần]

#  --- (1) cập nhật snapshot của region, trả về toàn bộ metric còn "tươi" ---
snapshot = await readings.ApplyAsync(regionId, metric, value, at)
#    ApplyAsync: upsert (regionId, metric) = (value, at);
#    đọc lại mọi metric của region, LOẠI những cái có recordedAt < at - ReadingTtl  (mặc định 30 phút)

#  --- (2) đánh giá luật trên snapshot (đúng logic evaluate() của prototype) ---
triggered = evaluator.Evaluate(snapshot)
#    foreach rule in catalog:
#        results = rule.Conditions.map(c => (c, actual = snapshot.TryGet(c.Metric),
#                                               met = found && c.IsMet(actual)))
#        if results.All(met): triggered += TriggeredAlert(rule, results)

#  --- (3) so khớp trạng thái: raise / refresh / resolve ---
change = await tracker.UpdateAsync(regionId, triggered, now = at)
#    active = await store.GetActiveAsync(regionId)      # keyed theo RuleCode
#    seen   = {}
#    foreach t in triggered:
#        seen += t.RuleCode
#        if active has t.RuleCode:
#            existing.Conditions = t.Conditions         # chỉ refresh giá trị thực tế
#            existing.LastSeen   = now
#            await store.RefreshAsync(existing)         # KHÔNG phát event mới  <- chống báo trùng
#        else:
#            a = ActiveAlert(regionId, t, Since = now, LastSeen = now)
#            await store.AddAsync(a)                    # UNIQUE(region_id, rule_code) chặn race
#            change.Raised += RaisedAlert(a, t)
#    foreach a in active where a.RuleCode not in seen:
#        await store.RemoveAsync(regionId, a.RuleCode)
#        change.Resolved += a

#  --- (4) phát ra ngoài ---
foreach r in change.Raised:    await sink.AlertRaisedAsync(r, ct)
foreach a in change.Resolved:  await sink.AlertResolvedAsync(a, now, ct)
return change


# MassTransitAlertSink.AlertRaisedAsync(r, ct)   [Bước 3]
await history.AppendAsync(r, type = "raised")
if not r.IsComposite:
    c = r.Conditions[0]
    await bus.Publish(new AlertTriggered(
        RegionId:  r.RegionId,
        RuleId:    r.RuleId,
        Severity:  r.Severity,
        Metric:    c.Metric,
        Value:     c.Actual,
        Threshold: c.Threshold,
        Timestamp: r.Since), ct)
else:
    await bus.Publish(new CompositeAlertTriggered(
        RegionId:   r.RegionId,
        RuleId:     r.RuleId,
        Severity:   r.Severity,
        Conditions: r.Conditions.map(c => new CompositeAlertCondition(
                        c.Metric, c.Actual, c.Threshold, c.Op.ToSymbol())),  # ">=" ">" "<=" "<"
        Advice:     r.Advice,
        Timestamp:  r.Since), ct)

# MassTransitAlertSink.AlertResolvedAsync(a, now, ct)
await history.AppendAsync(a, type = "resolved", occurredAt = now)
log.Information("alert {Code} tại region {Region} đã hết sau {Duration}", ...)
# KHÔNG publish message — contract chưa có AlertResolved (xem §9)
```

## 6. Lưu trạng thái alert đang active (`alert_db`)

Prototype giữ `Map` trong RAM. Service thì cần bền vững (restart container không được phát lại
toàn bộ alert cũ) nên trạng thái nằm trong `alert_db`. 3 bảng:

```sql
-- Alert đang kéo dài. UNIQUE là cơ chế chống báo trùng ở mức database.
CREATE TABLE active_alerts (
  id            uuid        PRIMARY KEY,
  region_id     uuid        NOT NULL,
  rule_id       uuid        NOT NULL,
  rule_code     text        NOT NULL,
  rule_name     text        NOT NULL,
  severity      text        NOT NULL,          -- warning | critical
  is_composite  boolean     NOT NULL,
  advice        text        NOT NULL,
  conditions    jsonb       NOT NULL,          -- [{metric,op,threshold,actual}]
  since         timestamptz NOT NULL,          -- lần raise đầu tiên (= Timestamp của event)
  last_seen     timestamptz NOT NULL,          -- lần gần nhất điều kiện còn đúng
  CONSTRAINT ux_active_alerts_region_rule UNIQUE (region_id, rule_code)
);

-- Lịch sử: tương đương AlertTracker.events, nhưng không giới hạn 200 dòng.
CREATE TABLE alert_events (
  id            bigserial   PRIMARY KEY,
  region_id     uuid        NOT NULL,
  rule_id       uuid        NOT NULL,
  rule_code     text        NOT NULL,
  type          text        NOT NULL,          -- raised | resolved
  severity      text        NOT NULL,
  is_composite  boolean     NOT NULL,
  advice        text        NOT NULL,
  conditions    jsonb       NOT NULL,
  since         timestamptz NOT NULL,
  occurred_at   timestamptz NOT NULL
);
CREATE INDEX ix_alert_events_region_time ON alert_events (region_id, occurred_at DESC);

-- Snapshot metric mới nhất mỗi region: thứ prototype có sẵn mà consumer từng-message không có.
CREATE TABLE region_readings (
  region_id     uuid             NOT NULL,
  metric        text             NOT NULL,
  value         double precision NOT NULL,
  recorded_at   timestamptz      NOT NULL,
  PRIMARY KEY (region_id, metric)
);
```

Ba cơ chế quan trọng:

- **Chống báo trùng (dedup):** khóa là `(region_id, rule_code)`. Đã có dòng → chỉ `UPDATE conditions, last_seen`,
  không sinh `alert_events` và không publish. Ràng buộc `UNIQUE` còn chặn trường hợp hai message của cùng
  region được xử lý song song (`DbUpdateException` → coi như đã active → refresh).
- **Resolved:** điều kiện không còn đúng trong lần đánh giá lại → `DELETE` khỏi `active_alerts` +
  `INSERT alert_events(type='resolved')`. Vì `active_alerts` đã xóa nên **raise lại được** ngay khi
  điều kiện tái xuất hiện — đúng hành vi test cuối của prototype.
- **Readings TTL:** số đo cũ hơn `Alert:ReadingTtl` (**mặc định `00:30:00`**, cấu hình được qua
  `appsettings.json` / biến môi trường `Alert__ReadingTtl`) bị loại khỏi snapshot.

  > **Đây là điểm KHÁC so với prototype.** `prototype/src/alerts.js` không có khái niệm TTL, vì
  > `Ingestor` poll cả 13 metric trong một lượt nên `latest` luôn đầy đủ và cùng tuổi. Ở Alert
  > Service thì mỗi metric tới riêng một message, nên nếu không có TTL thì một giá trị `humidity`
  > từ hôm qua vẫn ghép được với `aqi` vừa tới để kích hoạt composite — sai về nghiệp vụ.
  >
  > **Vì sao 30 phút mà không phải 15:** chu kỳ polling của Ingestion dự kiến là 15 phút. Nếu TTL
  > bằng đúng chu kỳ thì reading hết hạn ngay trước khi reading mới tới, làm luật composite chập
  > chờn (raise → resolve → raise liên tục). TTL = 2× chu kỳ cho một biên an toàn.

Thứ tự message: hai `MeasurementRecorded` cùng region xử lý song song có thể gây flapping. Xử lý:
ràng buộc `UNIQUE` ở trên, cộng với cấu hình receive endpoint ở Bước 3 dùng `ConcurrentMessageLimit`
và partition theo `RegionId`, để mỗi region luôn được xử lý tuần tự.

## 7. Kế hoạch test — ánh xạ từ `prototype.test.js`

Project: `src/Services/Alert/EnviroWatch.Alert.Worker.Tests` (đã có trong solution; đề bài gọi là
`EnviroWatch.Alert.Tests` nhưng project thật tên `.Worker.Tests` — dùng cái có sẵn).

### Bước 2 — unit test thuần, **không Docker, không RabbitMQ**

| xUnit test (dự kiến) | Tương ứng prototype |
|---|---|
| `Single_and_composite_rules_trigger_together` — `aqi=162, humidity=92` → đúng `{aqi-unhealthy, respiratory-risk}`, cờ composite đúng | `single-metric and composite rules` |
| `Composite_needs_all_conditions` — `aqi=162, humidity=60` → không có `respiratory-risk` | `composite rule needs ALL conditions` |
| `Missing_metric_never_triggers` — `aqi=162` (thiếu humidity) → không có `respiratory-risk` | nt. |
| `Storm_triggers_on_wind_and_rain` — `wind=40, rainfall=3` → có `storm` | nt. |
| `Every_rule_references_a_known_metric` — đối chiếu `EnviroMetrics.All` | `every rule references a known metric` |
| `Tracker_deduplicates_continuing_alert` — update 3 lần cùng điều kiện → **đúng 1** raised | `tracker deduplicates a continuing alert and emits resolved` |
| `Tracker_emits_resolved_when_condition_clears` — `aqi=170` → `aqi=40`: active rỗng, event cuối là `resolved` | nt. |
| `Tracker_can_raise_again_after_resolved` → tổng cộng 2 raised | nt. |
| **(thêm)** `Each_rule_boundary_is_inclusive` — 11 luật, test ngay tại ngưỡng và dưới ngưỡng | — |
| **(thêm)** `Aqi_250_raises_both_aqi_rules` | — |
| **(thêm)** `Rule_ids_are_unique` + `Rule_ids_match_the_frozen_mapping_table` (bảo vệ bảng §4.3) | — |
| **(thêm)** `Single_rule_maps_to_AlertTriggered_shape`, `Composite_maps_to_CompositeAlertTriggered_shape` | — |
| **(thêm)** `Stale_reading_is_not_used_by_composite_rule` — reading quá `ReadingTtl` không được ghép vào luật composite (quyết định §9.3) | — |

Không port sang Alert Service:

- `classify uses inclusive upper bounds`, `pm25ToAqi follows EPA breakpoints` — Alert không dùng bands
  phân loại (xem §4.4); hai test này thuộc Environmental/Ingestion Service.
- `OpenMeteoAdapter`, `WaqiAdapter`, `SimulatedAdapter`, `Ingestor`, `Store` — thuộc
  Ingestion/Environmental Service, để Phase sau.

### Bước 3 — integration test với RabbitMQ thật (`RabbitMqAlertFlowTests`, 5 test)

Dùng container `envirowatch-rabbitmq` đã có trong `docker-compose.yml` (**không pull image mới**),
kết hợp `InMemoryActiveAlertStore` + `InMemoryRegionReadingStore` để không cần Postgres. Mỗi lần
chạy sinh tên queue riêng (`alert-measurement-test-xxxx`) với `AutoDelete = true`, nên không đụng
vào endpoint của service thật và tự dọn khi bus đóng.

| Test | Nội dung |
|---|---|
| `Publishes_single_and_composite_alerts_over_a_real_broker` | Publish `aqi=162` + `humidity=92` → nhận đúng 1 `AlertTriggered` (`Metric=aqi, Value=162, Threshold=151`) và 1 `CompositeAlertTriggered` (`respiratory-risk`, 2 condition, có `Advice`) |
| `Repeating_the_same_condition_raises_only_one_alert` | Gửi lại y nguyên cặp số đo **6 lần** → vẫn chỉ 1 message mỗi luật |
| `Values_returning_to_normal_resolve_without_publishing_anything` | `aqi=40, humidity=50` → alert resolve, không có message mới |
| `Alert_can_be_raised_again_after_it_resolved` | Sau resolve, điều kiện tái xuất hiện → có message thứ hai |
| `Unknown_metric_is_ignored_and_does_not_break_the_consumer` | Metric lạ bị bỏ qua, số đo hợp lệ sau đó vẫn chạy |

> **Lưu ý khi chạy test:** nếu container `envirowatch-alert-worker` (bản Phase 1) đang chạy thì nó
> cũng subscribe vào exchange `MeasurementRecorded`, nên mỗi message test publish sẽ được xử lý
> **hai lần** (một bởi container, một bởi consumer trong test) và các assert "chỉ MỘT alert" sẽ đỏ.
> Trước khi chạy integration test: `docker compose stop alert-worker`.

> **Phát hiện phụ:** không test được giá trị `NaN`/`Infinity` qua bus, vì `System.Text.Json` mà
> MassTransit dùng từ chối serialize chúng — bản thân transport đã là một lớp chặn. Hành vi consumer
> bỏ qua `NaN` vẫn được phủ bởi unit test `AlertProcessingServiceTests.Non_finite_value_is_ignored`.

### Bước 3 — test lớp EF Core trên Postgres thật (`PostgresAlertStoreTests`, 8 test)

Chạy trên container `envirowatch-postgres`, database `alert_db`. Mỗi test dùng `RegionId` random
nên không đụng dữ liệu của service, và xóa sạch dòng của mình trong `DisposeAsync`.

| Test | Nội dung |
|---|---|
| `Bootstrapper_creates_phase1_tables_and_is_idempotent` | Tạo được 3 bảng Phase 1 **dù** DB đã có `SchemaMarkers` của Phase 0; chạy 2 lần không lỗi |
| `Active_alert_round_trips_through_postgres` | Ghi/đọc alert composite, cột `jsonb` giữ nguyên điều kiện + giá trị thực tế |
| `Unique_constraint_blocks_a_duplicate_alert` | `UNIQUE(region_id, rule_code)` chặn raise trùng, `TryAddAsync` trả `false` thay vì ném lỗi |
| `Refresh_updates_values_then_remove_clears_the_row` | Refresh đổi `conditions`/`last_seen` nhưng giữ `since` |
| `Reading_store_upserts_and_applies_ttl` | TTL 30 phút loại reading quá hạn khỏi snapshot |
| `Reading_store_ignores_a_late_measurement` | Message tới trễ không ghi đè giá trị mới hơn |
| `History_store_records_raised_and_resolved` | `alert_events` có đúng 2 dòng `raised` + `resolved` |
| `Full_flow_on_postgres_raises_once_then_resolves` | Toàn luồng với store Postgres: 4 vòng lặp chỉ raise 1 lần, rồi resolve sạch |

## 8. Package đã dùng

**Không cài thêm package nào, cả Bước 2 lẫn Bước 3.**

- `EnviroWatch.Alert.Worker` đã có sẵn MassTransit 8.3.4 + MassTransit.RabbitMQ 8.3.4, EF Core 10,
  Npgsql, Serilog từ Phase 0.
- `EnviroWatch.Alert.Worker.Tests` đã có xUnit 2.9.3 + Microsoft.NET.Test.Sdk 17.14.1, và **nhìn
  thấy MassTransit / EF Core / Npgsql qua transitive project reference** tới Worker — nên integration
  test dùng được bus thật và `DbContext` thật mà không cần khai báo `PackageReference` nào.
- Không dùng Testcontainers: RabbitMQ và Postgres đã có trong `docker-compose.yml` của dự án.

## 9. Quyết định đã chốt

Sáu quyết định dưới đây đã được chủ dự án xác nhận trước khi code Bước 2.

| # | Vấn đề | Quyết định |
|---|---|---|
| 1 | **`AlertResolved` không có trong contract** | **Chốt:** resolve chỉ ghi `alert_db` + log Serilog, **không** publish message mới, **không** đổi `EnviroWatch.Contracts`. Xem §9.1 cho việc để ngỏ ở Phase 2. |
| 2 | **`RuleId` Guid viết cứng** | **Chốt:** viết cứng, nhưng gom vào **một chỗ duy nhất** `Domain/AlertRuleIds.cs` — bảng ánh xạ `Code` (string của prototype) → `Guid`. `AlertRuleCatalog` không chứa Guid literal. Hai test bảo vệ: `Rule_ids_are_unique` và `Rule_ids_match_the_frozen_mapping_table`. Xem §4.3. |
| 3 | **TTL cho readings** | **Chốt:** có TTL, mặc định **30 phút** (không phải 15), cấu hình qua `Alert:ReadingTtl`. Lý do 30 phút và ghi chú đây là điểm khác prototype: xem §6. Test bắt buộc: `Stale_reading_is_not_used_by_composite_rule`. |
| 4 | **Vị trí "thư viện thuần"** | **Chốt:** folder `Domain/` trong `EnviroWatch.Alert.Worker`. **Không** tạo csproj mới, **không** sửa `EnviroWatch.sln`. |
| 5 | **`MetricCatalog`** | **Chốt:** chỉ đưa vào Alert những gì luật thực sự dùng — tên metric (lấy từ `EnviroMetrics.All`) và đơn vị. **Không** sao chép bands phân loại / `pm25ToAqi`. TODO Phase 2: chuyển lên BuildingBlocks làm nguồn dùng chung. Xem §4.4. |
| 6 | **Bootstrap schema `alert_db`** | **Chốt:** `AlertDbBootstrapper` chạy `CREATE TABLE IF NOT EXISTS` (idempotent) lúc startup, vì `EnsureCreatedAsync()` không tạo bảng mới khi DB đã có `SchemaMarkers` từ Phase 0. **Không** cài `dotnet-ef`. Xem §9.2. |

### 9.1 Để ngỏ: event `AlertResolved` (Phase 2)

Hiện tại khi một alert hết điều kiện, Alert Service xóa dòng `active_alerts`, ghi
`alert_events(type='resolved')` và log — **không có message nào ra bus**. Hệ quả: Notification
Service không biết alert đã hết, nên không gửi được mail "tình trạng đã trở lại bình thường".

Nếu Phase 2 cần tính năng đó thì phải thêm một record mới vào `EnviroWatch.Contracts.Events`,
đại khái:

```csharp
public record AlertResolved(
    Guid RegionId, Guid RuleId, string Severity,
    DateTimeOffset Since, DateTimeOffset ResolvedAt);
```

Đây là **thay đổi contract**, ảnh hưởng mọi service → **do chủ dự án quyết định**, không tự thêm.
Phần code đã chuẩn bị sẵn chỗ cắm: chỉ cần bổ sung một lệnh `bus.Publish` trong
`MassTransitAlertSink.AlertResolvedAsync` (hàm này đã nhận đủ dữ liệu cần thiết).

### 9.2 Để ngỏ: chuyển sang EF Core migrations (Phase 2)

`AlertDbBootstrapper` với `CREATE TABLE IF NOT EXISTS` là giải pháp tạm cho Phase 1: idempotent,
không cần tooling, chạy được trên cả `alert_db` mới và `alert_db` đã có bảng `SchemaMarkers` của
Phase 0. Nhược điểm: không có version schema, không rollback, không diff được khi model đổi.

Phase 2 nên chuyển sang EF Core migrations thật. Việc đó cần:

- package `Microsoft.EntityFrameworkCore.Design` trong `EnviroWatch.Alert.Worker`;
- tool `dotnet-ef` cài dạng **local tool trong thư mục dự án** (`dotnet new tool-manifest` +
  `dotnet tool install dotnet-ef`, tạo ra `.config/dotnet-tools.json` nằm trong repo) —
  **không** cài global (`-g`);
- **phải hỏi chủ dự án trước khi cài**, kể cả local tool.

Khi đó `AlertDbBootstrapper` được thay bằng `db.Database.MigrateAsync()`, và các `CREATE TABLE IF
NOT EXISTS` ở §6 trở thành migration đầu tiên.
