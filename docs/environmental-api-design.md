# Environmental API Service — Thiết kế (Phase 1)

> **Trạng thái: thiết kế đã được chủ dự án duyệt (2026-11-07), quyết định ở §13.** Bước 2 đang code.
> Nguồn tham chiếu: `prototype/src/metrics.js` (dải phân loại), `prototype/src/store.js` (time-series),
> `prototype/src/server.js` (hình dạng REST), `prototype/src/fires.js` + `adapters/simulated.js`
> (`windDirectionFor`), `docs/alert-service-design.md` (bootstrapper, `region_readings`),
> `docs/notification-service-design.md` (Npgsql trực tiếp, `ON CONFLICT`, cô lập test).
> Event contract (`EnviroWatch.Contracts`) **không thay đổi**. Mọi chỗ cần dữ liệu mà contract không
> có đều được đưa thành câu hỏi mở (§12), không tự thêm trường.

## 1. Phạm vi

```
                                ┌──────────────────── Environmental.Api (:5002 → 8080) ─────────────────────┐
MeasurementRecorded ──(RMQ)────▶│ MeasurementRecordedConsumer ─▶ MeasurementValidator ─▶ IReadingStore.Insert │
  queue environmental-          │  (vỏ mỏng)                      (Domain, thuần)        (ON CONFLICT)       │
  measurement-recorded          │                                                            │               │
                                │                                                    environmental_db        │
                                │                                                     readings               │
Vue / curl ──▶ Gateway :5000 ──▶│ /api/v1/regions  /metrics  /regions/{r}/current  /regions/{r}/history  /map│
                                │   └─ RequestValidator ─▶ ReadingQueryService ─▶ IReadingStore (đọc)        │
                                │                       └─ MetricClassifier (category + nhãn + màu)          │
                                └────────────────────────────────────────────────────────────────────────────┘
```

Trách nhiệm:

1. Consume `MeasurementRecorded`, lưu **mọi** số đo vào bảng `readings`. Idempotent khi message bị giao
   lại, đúng khi message đến sai thứ tự (§2).
2. Trả giá trị hiện tại của từng vùng (§3), chuỗi thời gian có gộp theo bucket (§4.5), ảnh chụp cho bản đồ (§4.6).
3. Phân loại category ở **server** (nhãn, level, màu), để Vue không phải chép lại bảng dải (§5).
4. Validate mọi đầu vào HTTP, trả 400/404 đúng chỗ, **không lộ chi tiết nội bộ** (§4.7).

Ngoài phạm vi Phase 1: cài đặt chính sách giữ dữ liệu (§8, chỉ thiết kế), xác thực JWT (§7, chỉ chừa
chỗ), số alert đang hoạt động (§6.2, **chờ quyết định**), mọi thay đổi contract.

## 2. Consumer `MeasurementRecorded` (yêu cầu a)

### 2.1 Lược đồ `readings`

```sql
CREATE TABLE IF NOT EXISTS readings (
  region_id    uuid             NOT NULL,   -- Guid của RegionCatalog
  metric       text             NOT NULL,   -- một trong EnviroMetrics.All
  recorded_at  timestamptz      NOT NULL,   -- = MeasurementRecorded.Timestamp (cắt về micro giây)
  value        double precision NOT NULL,
  unit         text             NOT NULL,   -- đơn vị như message gửi ('' với aqi/uv)
  source       text             NOT NULL,   -- open-meteo | waqi | simulated | simulated-noise | simulated-fallback ...
  received_at  timestamptz      NOT NULL,   -- giờ server nhận (TimeProvider), để đo độ trễ / soi message tới trễ
  CONSTRAINT pk_readings PRIMARY KEY (region_id, metric, recorded_at)
);
```

- **Khóa duy nhất `(region_id, metric, recorded_at)`** đặt làm PRIMARY KEY, nên không cần cột `id`.
  Index của PK cũng chính là index cho truy vấn lịch sử và "mới nhất" (§9.2).
- **Tên cột `recorded_at` thay cho `timestamp`** như đề bài gợi ý. Lý do: `timestamp` là tên kiểu dữ
  liệu của Postgres (dùng làm tên cột được nhưng dễ nhầm khi đọc SQL), và `region_readings` của Alert
  đã dùng `recorded_at` cho cùng ý nghĩa. Thay thế: đặt `"timestamp"`, chỉ khác tên. (Câu hỏi 6.)
- Cắt `Timestamp` về micro giây trong C# trước khi ghi. Lý do giống Notification §3.1: `timestamptz` chỉ
  lưu tới micro giây, còn `DateTimeOffset` có tick 100 ns. Không cắt thì giá trị so sánh trong C#
  (in-memory store, test) sẽ lệch với giá trị đọc lại từ DB.

### 2.2 Ghi idempotent

```sql
INSERT INTO readings (region_id, metric, recorded_at, value, unit, source, received_at)
VALUES (@region, @metric, @at, @value, @unit, @source, @now)
ON CONFLICT (region_id, metric, recorded_at) DO NOTHING
RETURNING 1;            -- 0 dòng ⇒ bản sao, log Debug "duplicate"
```

- **Message giao lại** (MassTransit retry, redelivery, publish thủ công trùng payload) → cùng khóa →
  `DO NOTHING`. Không bao giờ có dòng thứ hai.
- **Đến sai thứ tự** → chỉ là một dòng có `recorded_at` cũ hơn được chèn vào giữa chuỗi. Không có
  trạng thái nào bị ghi đè, vì "giá trị hiện tại" được **tính** từ `readings` theo `recorded_at`, không
  theo thứ tự đến (§3).
- **Không cần partition theo `RegionId`** (khác Alert). Lý do: thao tác chỉ là một `INSERT` giao hoán,
  không đọc rồi ghi. Hai message cùng khóa chạy song song thì Postgres tự xếp hàng trên PK, một bên
  `DO NOTHING`. Endpoint dùng `ConcurrentMessageLimit = 8` và retry `Interval(3, 2s)` cho lỗi DB tạm thời
  (giống Alert). Hết retry thì vào `environmental-measurement-recorded_error`.

**Cùng khóa nhưng khác giá trị**, ví dụ publish thủ công `aqi=162` rồi `aqi=40` với cùng `Timestamp`:
đề xuất **giữ bản đầu tiên** (`DO NOTHING`), log `Warning` nếu giá trị khác.

| Phương án | Ưu | Nhược |
|---|---|---|
| **A. `DO NOTHING`, bản đầu thắng (đề xuất)** | Tất định với redelivery. Một câu SQL. Khớp Notification | Không sửa được số đo sai bằng cách publish lại; phải dùng timestamp mới |
| B. `DO UPDATE`, bản sau thắng | Sửa được bằng publish lại | Thứ tự giao lại quyết định kết quả, nên hai lần chạy có thể khác nhau |

Ghi chú: để log được "khác giá trị", phải đọc dòng cũ khi `RETURNING` rỗng. Đây là đường hiếm nên chỉ
tốn thêm một `SELECT` trong ca trùng.

### 2.3 Lọc dữ liệu rác: log rồi bỏ qua, KHÔNG throw

Kiểm tra nằm ở `Domain/MeasurementValidator` (thuần, test riêng). Consumer chỉ gọi validator rồi gọi
store. Lý do không throw: retry không sửa được nội dung message, và throw sẽ làm đầy `_error` queue
bằng message vô giá trị (cùng lý do với Alert).

| Điều kiện | Xử lý | Vì sao |
|---|---|---|
| `Metric` không có trong `EnviroMetrics.All` | log Warning, bỏ | Yêu cầu đề bài |
| `Value` là `NaN`/`±∞` | log Warning, bỏ | Yêu cầu đề bài. (Thực tế `System.Text.Json` đã chặn ở transport, xem Alert §7; vẫn phủ bằng unit test.) |
| `RegionId` không có trong `RegionCatalog` | log Warning, bỏ | Dòng này không truy cập được qua API (API tra theo catalog), chỉ chiếm chỗ |
| `Timestamp` = `default` hoặc **lớn hơn `now + 5 phút`** | log Warning, bỏ | Với §3 (lấy dòng mới nhất), một số đo đề ngày tương lai sẽ **chiếm vị trí "hiện tại" mãi mãi**. 5 phút là dung sai lệch đồng hồ giữa các container |
| `Source` rỗng, dài > 64 ký tự, hoặc có ký tự điều khiển | log Warning, bỏ | `Source` đi thẳng ra API. Chặn sớm thay vì phải làm sạch ở mọi chỗ đọc |
| `Unit` dài > 16 ký tự hoặc có ký tự điều khiển | log Warning, bỏ | Cùng lý do |
| `Unit` khác đơn vị chuẩn của metric (§5.1) | **vẫn lưu**, log Warning | Không mất dữ liệu; API luôn trả đơn vị chuẩn từ catalog |

**Không** kiểm tra lại khoảng hợp lệ (`MetricRanges`) ở đây. Đó là trách nhiệm của Ingestion (design
§5.6). Chép bảng sang đây sẽ tạo hai nguồn sự thật. Log bằng tham số có tên, chỉ ghi
`RegionId`/`Metric`/`Source`, không ghi cả payload.

### 2.4 Có ghi theo lô (batch) không? — **Đề xuất: KHÔNG ở Phase 1**

Tải thực tế: 364 message mỗi 15 phút, trung bình **≈ 0,4 message/giây**. Đỉnh là một loạt 364 message
trong vài giây khi Ingestion poll xong. Một `INSERT` đơn mất cỡ 1–2 ms trên Postgres cục bộ, nên cả
loạt xong trong dưới một giây (ước tính, sẽ đo ở Bước 3a).

| Phương án | Ưu | Nhược |
|---|---|---|
| **A. Mỗi message một INSERT (đề xuất)** | Đơn giản. Ack từng message. Một message hỏng không kéo theo cả lô. Test harness thẳng | Số round-trip DB = số message (không đáng kể ở tải này) |
| B. `IConsumer<Batch<MeasurementRecorded>>` + INSERT nhiều dòng (`unnest`) | Ít round-trip hơn khi tải lớn | Một message rác/lỗi làm hỏng cả lô, phải tự tách. Cấu hình `MessageLimit`/`TimeLimit` thêm độ trễ. Phức tạp hơn nhiều so với lợi ích ở 0,4 msg/s |
| C. Đệm trong RAM rồi flush định kỳ | Nhanh nhất | Mất dữ liệu khi container chết (đã ack nhưng chưa ghi). **Bỏ** |

Khi nào xem lại: nếu số vùng × metric × tần suất tăng hơn ~100 lần, hoặc Bước 3a đo được hàng đợi tồn đọng.
Chuyển A sang B chỉ đổi lớp `Messaging/` và thêm một hàm `InsertManyAsync` vào store, Domain không đổi.

## 3. Giá trị hiện tại (yêu cầu b)

Câu hỏi: lưu bảng `current_readings` riêng, hay truy vấn dòng mới nhất từ `readings`?

**Phương án A — bảng `current_readings` (upsert có điều kiện)**

```sql
INSERT INTO current_readings (region_id, metric, recorded_at, value, unit, source)
VALUES (...)
ON CONFLICT (region_id, metric) DO UPDATE SET ...
WHERE current_readings.recorded_at < EXCLUDED.recorded_at;   -- chặn thụt lùi
```

**Phương án B — truy vấn `readings` (đề xuất)**

```sql
-- current của một vùng: 13 lần dò index, mỗi lần đọc đúng 1 dòng
SELECT r.* FROM unnest(@metrics::text[]) AS m(metric)
CROSS JOIN LATERAL (
  SELECT metric, value, unit, source, recorded_at FROM readings
  WHERE region_id = @region AND metric = m.metric
  ORDER BY recorded_at DESC LIMIT 1) r;
```

| Tiêu chí | A. `current_readings` | B. truy vấn `readings` |
|---|---|---|
| Độ phức tạp ghi | 2 câu ghi mỗi message, phải cùng transaction, nếu không hai bảng có thể lệch nhau | 1 câu `INSERT` |
| Độ phức tạp đọc | `SELECT ... WHERE region_id = @r` | `LATERAL` + `LIMIT 1` (phức tạp hơn một chút) |
| Chi phí đọc `current` (1 vùng × 13 metric) | Quét ≤ 13 dòng | 13 lần dò index ngược trên PK, mỗi lần 1 dòng. Không phụ thuộc độ dài lịch sử |
| Chi phí đọc `/map` (28 vùng × 5 metric) | Quét 140 dòng | 140 lần dò index. Cả hai đều dưới mili giây đến vài ms (ước tính) |
| Đến sai thứ tự | Đúng **chỉ khi** có `WHERE ... < EXCLUDED.recorded_at`. Quên điều kiện là thụt lùi, và đây là lỗi dễ mắc | **Đúng theo cấu trúc**: `ORDER BY recorded_at DESC` không biết thứ tự đến |
| Trùng lặp | Hòa (`<` chặt) thì giữ dòng cũ, khớp `DO NOTHING` | Không có trạng thái thứ hai để lệch |
| Khi bật retention (§8) | Không ảnh hưởng | Nếu một metric ngừng gửi lâu hơn thời gian giữ raw thì `current` mất giá trị đó. Đây là hành vi đúng: số đo cũ một tuần không phải "hiện tại" |
| Nguồn sự thật | Hai nơi | Một nơi |

**Đề xuất B.** Lý do: một nguồn sự thật, đúng với dữ liệu sai thứ tự mà không cần điều kiện phải nhớ,
và chi phí đọc ở quy mô 28 × 13 là vài lần dò index. Lưu ý: dùng `DISTINCT ON (metric)` thay vì
`LATERAL` sẽ **quét toàn bộ lịch sử** của vùng, vì Postgres 16 chưa có skip scan. Vì vậy chọn `LATERAL`.
Ở Bước 2 sẽ kiểm bằng `EXPLAIN` trên DB test.
Khi nào chuyển sang A: khi có nhiều người đọc `/map` đồng thời và đo được truy vấn này là nút cổ chai.
Lúc đó A chỉ là một bảng phụ, API không đổi.

**Cờ `stale`:** mỗi metric trong `current` có `recordedAt` và `stale = recordedAt < now - StaleAfter`
(mặc định `Environmental:StaleAfter = 00:30:00`, tức 2× chu kỳ Ingestion, khớp `Alert:ReadingTtl`).
Vue biết "giá trị này cũ" mà không phải tự tính. (Câu hỏi 9.)

## 4. Điểm cuối REST (yêu cầu c)

Mọi điểm cuối dữ liệu nằm dưới **route group** `/api/v1`. `/health` giữ nguyên ở gốc, vì healthcheck
của compose và Gateway đang dùng. Mọi phản hồi là JSON camelCase. Lỗi dùng `application/problem+json`.

| Method + đường dẫn | Mô tả | Lỗi |
|---|---|---|
| `GET /api/v1/regions` | 28 vùng từ `RegionCatalog`, đúng thứ tự catalog | — |
| `GET /api/v1/metrics` | 13 metric: nhãn, đơn vị, số lẻ, nhóm, dải + nguồn chuẩn (§5) | — |
| `GET /api/v1/regions/{region}/current` | 13 metric mới nhất, kèm source, category, `stale` | 400 / 404 |
| `GET /api/v1/regions/{region}/history?metric=&hours=` | Chuỗi thời gian một metric, đã gộp bucket | 400 / 404 |
| `GET /api/v1/map` | 28 vùng: tọa độ, aqi, category, vài metric phụ, hướng gió (§6.1), số alert (§6.2) | — |
| `GET /health` | Có sẵn từ Phase 0 | — |

### 4.1 `{region}`: slug hoặc Guid

1. Nếu chuỗi **trông như Guid** (36 ký tự, gạch nối ở vị trí 8/13/18/23) → `Guid.TryParse`. Parse lỗi →
   **400** `invalid-region`. Parse được nhưng không có trong catalog → **404** `region-not-found`.
2. Ngược lại phải khớp `^[a-z][a-z0-9-]{0,31}$`, nếu không → **400**. Khớp nhưng `FindBySlug` không
   thấy → **404**. Tra slug phân biệt hoa/thường như `RegionCatalog`, nên `HANOI` → 400.

Vì sao nhận cả hai: Vue dùng slug trên URL (`?region=hanoi`), còn các service khác và log dùng Guid.
Thay thế: chỉ slug. Đơn giản hơn nhưng phải tự tra khi debug theo `RegionId`.

### 4.2 `GET /api/v1/regions`

```json
[{ "id": "b0000001-0000-4000-8000-000000000001", "slug": "hanoi", "name": "Hanoi",
   "country": "Vietnam", "lat": 21.0285, "lon": 105.8542 }]
```

### 4.3 `GET /api/v1/metrics`

```json
{ "groups": [{ "id": "air", "label": "Air quality" }, { "id": "weather", "label": "Weather & sun" }, { "id": "noise", "label": "Noise" }],
  "metrics": [{
    "metric": "pm25", "label": "PM2.5", "short": "PM2.5", "unit": "µg/m³", "group": "air", "decimals": 1,
    "standard": "us-epa-2024", "illustrative": false,
    "bands": [{ "upTo": 9.0, "label": "Good", "level": 0, "color": "#2e7d32" },
              ...,
              { "upTo": null, "label": "Hazardous", "level": 5, "color": "#4e342e" }] }] }
```

`upTo: null` là vô cực, vì JSON không biểu diễn được `Infinity`. Thứ tự `metrics` là **thứ tự hiển thị
của prototype** (`METRIC_ORDER`), khai báo tường minh vì `EnviroMetrics.All` là `HashSet`, không có thứ tự.

### 4.4 `GET /api/v1/regions/{region}/current`

```json
{ "region": { "id": "...", "slug": "hanoi", "name": "Hanoi", "country": "Vietnam" },
  "updatedAt": "2026-11-07T03:15:02.123456Z",
  "metrics": [
    { "metric": "aqi", "label": "Air Quality Index (US)", "unit": "", "value": 162, "display": "162",
      "recordedAt": "2026-11-07T03:15:02.123456Z", "source": "open-meteo", "stale": false,
      "category": { "label": "Unhealthy", "level": 3, "color": "#c62828" } },
    { "metric": "noise", "value": null, "display": null, "recordedAt": null, "source": null,
      "stale": null, "category": null }
  ] }
```

- **Luôn đủ 13 phần tử, đúng thứ tự §4.3.** Metric chưa có dữ liệu thì `value: null`. Lý do: lưới
  dashboard ổn định. Prototype thì bỏ metric thiếu. Thay thế: bỏ phần tử thiếu, như prototype.
- **Không có `alternatives`** như prototype. Trên bus, mỗi metric chỉ có một nguồn (Ingestion đã chọn
  theo ưu tiên), nên không có nguồn phụ để liệt kê.
- `updatedAt` là `recordedAt` lớn nhất, `null` nếu vùng chưa có dữ liệu. Vùng hợp lệ nhưng chưa có
  dữ liệu vẫn trả **200** chứ không phải 404, vì vùng tồn tại, chỉ là chưa có số đo.

### 4.5 `GET /api/v1/regions/{region}/history?metric=pm25&hours=24`

| Tham số | Quy tắc | Lỗi |
|---|---|---|
| `metric` | **Bắt buộc**, whitelist `EnviroMetrics.All` | thiếu/lạ → 400 `invalid-metric` |
| `hours` | Số nguyên **1..720** (30 ngày), mặc định 24 | không phải số nguyên, ≤ 0, > 720 → 400 `invalid-hours` |

Tham số được bind dạng **chuỗi** rồi tự parse. Lý do: nếu bind `int`, minimal API trả 400 với body
mặc định (không theo ProblemDetails của dự án). Tự parse cho định dạng lỗi thống nhất.

**Gộp bucket.** Server tự chọn độ rộng bucket nhỏ nhất trong thang **15 phút, 30 phút, 1 giờ, 3 giờ,
6 giờ** sao cho số bucket ≤ **200** (`MaxPoints`). Ví dụ: 24 giờ → 15 phút (≤ 97 điểm); 168 giờ →
1 giờ (≤ 169); 720 giờ → 6 giờ (≤ 121). Đếm cả bucket dở dang ở hai đầu cửa sổ.

```sql
SELECT date_bin(@width, recorded_at, TIMESTAMPTZ '2000-01-01 00:00:00+00') AS t,
       avg(value) AS avg, min(value) AS min, max(value) AS max, count(*) AS n
FROM readings
WHERE region_id = @region AND metric = @metric AND recorded_at >= @from AND recorded_at <= @to
GROUP BY 1 ORDER BY 1;
```

```json
{ "region": { "slug": "hanoi", ... }, "metric": "pm25", "unit": "µg/m³", "hours": 24,
  "bucket": "PT15M", "from": "...", "to": "...",
  "points": [{ "t": "2026-11-06T03:15:00Z", "avg": 41.2, "min": 40.1, "max": 42.0, "count": 15 }] }
```

- `t` là **đầu bucket**, căn theo nửa đêm UTC (`date_bin` với gốc 2000-01-01). Bản in-memory phải tính
  `floor((t - epoch) / width)` ra cùng kết quả. Các độ rộng trong thang đều chia hết 24 giờ, nên mọi
  gốc nửa đêm UTC cho cùng ranh giới. Có test đối chiếu.
- **Bucket rỗng bị bỏ**, không điền `null`. Lỗ hổng dữ liệu hiện thành khoảng trống trên trục thời gian.
  Thay thế: điền `null` để biểu đồ đứt nét rõ ràng (câu hỏi 8).
- **Khác prototype:** `store.js` lấy mẫu thưa (bỏ bớt điểm), còn ở đây là trung bình thật, kèm
  min/max/count. Lấy mẫu thưa sẽ làm mất đỉnh, mà đỉnh lại quan trọng với ô nhiễm.
- Ghi chú nghiệp vụ: `rainfall` của Open-Meteo là lượng mưa của giờ trước đó, nên trung bình các số đo
  trong bucket xấp xỉ "mm/giờ trung bình". Đây không phải tổng lượng mưa. Ghi rõ trong `/metrics`
  ở Bước 2 nếu chủ dự án đồng ý.
- **Thay thế đã cân nhắc:** cho client tự chọn `bucket=` hoặc `points=`. Linh hoạt hơn nhưng tăng mặt
  validate. Thang cố định đủ cho dashboard; có thể thêm sau mà không phá API.

### 4.6 `GET /api/v1/map`

```json
[{ "id": "...", "slug": "hanoi", "name": "Hanoi", "country": "Vietnam", "lat": 21.0285, "lon": 105.8542,
   "aqi": 162, "aqiRecordedAt": "...", "category": { "label": "Unhealthy", "level": 3, "color": "#c62828" },
   "pm25": 70.3, "temperature": 24.1, "humidity": 92, "wind": 7.2,
   "windDirection": { "degrees": 214, "simulated": true },
   "activeAlerts": null }]
```

Đủ 28 vùng, đúng thứ tự catalog. Vùng chưa có `aqi` → `aqi: null`, `category: { "label": "No data", "level": null, "color": "#9e9e9e" }`.
`windDirection` xem §6.1. `activeAlerts` **chờ quyết định ở §6.2** (giá trị trong ví dụ là đề xuất của tôi, chưa chốt).

### 4.7 Lỗi: đúng mã, không lộ nội bộ

```json
{ "type": "https://envirowatch.local/problems/invalid-metric", "title": "Invalid metric", "status": 400,
  "detail": "Allowed metrics: aqi, pm25, pm10, co, no2, so2, o3, temperature, humidity, uv, rainfall, wind, noise.",
  "traceId": "00-..." }
```

- `detail` **chỉ** chứa câu do mình viết sẵn (danh sách giá trị hợp lệ, giới hạn `hours`). **Không** lặp
  lại chuỗi người dùng gửi lên, để tránh phản chiếu nội dung bất kỳ ra ngoài.
- Lỗi không lường trước: `ExceptionMiddleware` của Common đã trả 500 chỉ có `type/title/status/traceId`,
  log đầy đủ ở server. Giữ nguyên. Test sẽ ép store ném `NpgsqlException` có chuỗi kết nối trong message,
  rồi khẳng định body **không** chứa `Npgsql`, `Host=`, `Password`, stack trace hay tên bảng.
- Route không tồn tại → 404 mặc định của ASP.NET Core (body rỗng). Method sai → 405.

## 5. Phân loại category (yêu cầu d)

### 5.1 Port sang C#

`Domain/MetricDefinitions.cs`: 13 định nghĩa `(Metric, Label, Short, Unit, Group, Decimals, Standard,
Bands)`, thứ tự = `METRIC_ORDER` của prototype. Tên metric dùng hằng `EnviroMetrics.*`, không viết lại
string literal. `Domain/MetricClassifier.Classify(metric, value)` chép **đúng** logic `classify()`:
duyệt dải, trả dải đầu tiên có `value <= upTo` (**cận trên bao gồm**). Giá trị nhỏ hơn mọi cận (ví dụ
nhiệt độ âm) rơi vào dải đầu. Metric lạ hoặc value không hữu hạn → `null` (API trả `category: null`).

Màu: lấy bảng `--l0..--l5` của `prototype/public/index.html`: `#2e7d32 #b78900 #e65100 #c62828 #6a1b9a
#4e342e`, cộng xám `#9e9e9e` cho "No data". Lý do: khớp giao diện prototype mà Vue sẽ kế thừa.
Thay thế: màu chính thức của US EPA cho AQI (`#00e400 #ffff00 #ff7e00 #ff0000 #8f3f97 #7e0023`).
Đúng chuẩn hơn nhưng chỉ áp được cho AQI/PM, các metric khác vẫn phải dùng bảng riêng (câu hỏi 13).

Prototype **không** làm tròn trước khi phân loại. US EPA thì cắt PM2.5 về 0,1 trước khi tra dải. Giữ
đúng prototype (không cắt) để hai bên ra cùng kết quả. Ghi nhận: một giá trị như `9.05 µg/m³` là
"Moderate" ở đây, nhưng EPA sẽ cắt thành 9.0 và xếp "Good".

### 5.2 Dải nào theo chuẩn, dải nào tự đặt

| Metric | Dải (cận trên bao gồm) | Nguồn | Trạng thái |
|---|---|---|---|
| `aqi` | 50 / 100 / 150 / 200 / 300 / ∞ | **US EPA AQI** (6 mức Good → Hazardous) | Theo chuẩn |
| `pm25` | 9.0 / 35.4 / 55.4 / 125.4 / 225.4 / ∞ µg/m³ | **US EPA, breakpoint 2024** | Theo chuẩn |
| `pm10` | 54 / 154 / 254 / 354 / 424 / ∞ µg/m³ | **US EPA** | Theo chuẩn |
| `no2` | 40 / 90 / 120 / 230 / 340 / ∞ µg/m³ | **European AQI (EEA), theo giờ** | Theo chuẩn — ⚠️ xem ghi chú |
| `so2` | 100 / 200 / 350 / 500 / 750 / ∞ µg/m³ | **European AQI (EEA), theo giờ** | Theo chuẩn — ⚠️ |
| `o3` | 50 / 100 / 130 / 240 / 380 / ∞ µg/m³ | **European AQI (EEA), theo giờ** | Theo chuẩn — ⚠️ |
| `uv` | 2.9 / 5.9 / 7.9 / 10.9 / ∞ | **WHO UV index** (0–2, 3–5, 6–7, 8–10, 11+; cận x.9 để nhận số lẻ) | Theo chuẩn |
| `co` | 4000 / 10000 / 15000 / 30000 / ∞ µg/m³ | Tự đặt. Hai mốc đầu **gần** giá trị hướng dẫn của WHO (4 mg/m³ trung bình 24 giờ, 10 mg/m³ trung bình 8 giờ), nhưng không có chỉ số theo giờ chính thức | **Minh họa — cần rà soát** |
| `temperature` | 15 / 28 / 33 / 38 / ∞ °C | Thang dễ chịu tự đặt (hai dải đầu cùng level 0) | **Minh họa — cần rà soát** |
| `humidity` | 30 / 60 / 80 / ∞ % | Thang dễ chịu tự đặt (dải "Dry" level 1 nằm **dưới** dải tốt nhất) | **Minh họa — cần rà soát** |
| `rainfall` | 0 / 2.5 / 7.6 / 50 / ∞ mm | Tự đặt. Mốc 2.5 / 7.6 gần thang cường độ mưa theo giờ thường dùng trong khí tượng | **Minh họa — cần rà soát** |
| `wind` | 19.9 / 38.9 / 61.9 / 88.9 / ∞ km/h | Tự đặt. Các mốc gần ranh giới thang Beaufort | **Minh họa — cần rà soát** |
| `noise` | 55 / 70 / 85 / 100 / ∞ dB | Tự đặt. 55 dB gần mức hướng dẫn tiếng ồn ban ngày của WHO, 85 dB gần ngưỡng phơi nhiễm nghề nghiệp 8 giờ | **Minh họa — cần rà soát** |

- Mỗi định nghĩa có trường `Standard` (`us-epa`, `us-epa-2024`, `eea-hourly`, `who-uv`, `illustrative`)
  và `/api/v1/metrics` trả `illustrative: true/false`, để báo cáo và giao diện **nói rõ** đâu là minh họa.
- ⚠️ **NO2/SO2/O3:** các con số trên khớp phiên bản European AQI mà tôi biết (bản dùng trước 2024).
  Tôi **không chắc** EEA đã điều chỉnh dải sau khi WHO cập nhật hướng dẫn 2021 hay chưa, và nếu có thì
  giá trị mới là bao nhiêu. Phải đối chiếu với trang chính thức của EEA trước khi nộp. Thêm nữa, EEA
  ghi dải dạng "0–40, 40–90", nên **giá trị đúng bằng ranh giới** (40) thuộc dải nào là quy ước của
  prototype (cận trên bao gồm), không chắc trùng với EEA.
- Phần ghi chú "gần với WHO / Beaufort" ở các dải minh họa là để người rà soát có chỗ bắt đầu. **Không**
  phải khẳng định đã đối chiếu.
- `pm25ToAqi` **không** port. Environmental chỉ hiển thị `aqi` do Ingestion gửi, không tự tính.

## 6. Câu hỏi mở về dữ liệu contract không mang

### 6.1 CÂU HỎI MỞ 1 — hướng gió và lớp điểm cháy (yêu cầu e)

Prototype có hai lớp này trên bản đồ: `windDirection` trong `/api/map` (`SimulatedAdapter.windDirectionFor`)
và `/api/fires` (`fires.js`, mô phỏng kiểu NASA FIRMS). `MeasurementRecorded` chỉ có 13 metric, không có cả hai.

| Phương án | Ưu | Nhược |
|---|---|---|
| **(i) Mô phỏng tất định ở Environmental, gắn nhãn rõ trong phản hồi (đề xuất cho Phase 1)** | Không đụng contract. Bản đồ có đủ lớp như prototype. Tất định nên test được và ổn định trong buổi demo | Dữ liệu giả nằm trong một API dữ liệu thật. Rủi ro bị hiểu nhầm, nên phải gắn nhãn (xem dưới). Phải port lại `hash`/`mulberry32` (Ingestion đã có bản C#, nhưng là code nội bộ của service khác) |
| (ii) Mở rộng contract ở Phase 2 | Dữ liệu thật: Open-Meteo có `wind_direction_10m`, NASA FIRMS có API (cần `MAP_KEY`) | **Không phải "thêm trường"**: hướng gió là một metric mới trong `EnviroMetrics` (đang đóng băng). Hướng gió là đại lượng vòng (359° và 1° rất gần nhau) nên **không** gộp trung bình số học được như §4.5. Điểm cháy không thuộc vùng nào, không phải `(region, metric, value)`, nên cần **event mới** (ví dụ `FireHotspotsDetected`) và adapter mới ở Ingestion. Toàn bộ là việc của chủ dự án và cả nhóm |

**Đề xuất (i) cho Phase 1, ghi (ii) là hướng Phase 2.** Cách gắn nhãn:

- `/map`: `"windDirection": { "degrees": 214, "simulated": true }`. Là object chứ không phải số trần,
  để Vue không thể dùng nhầm mà không thấy cờ `simulated`.
- `GET /api/v1/fires` (**endpoint mới**, ngoài danh sách đề bài):
  `{ "simulated": true, "source": "simulated-firms", "generatedFor": "2026-11-07", "hotspots": [...] }`.
- Công thức chép đúng prototype, kể cả `hash()` theo **slug** (prototype dùng `region.id` = slug) và
  dịch giờ UTC+7. Kèm test parity với vài giá trị tính sẵn bằng `node` từ prototype, giống cách
  Ingestion đã làm 25 ca parity.
- Nếu chủ dự án muốn API này chỉ trả dữ liệu thật: bỏ hai lớp này ở Phase 1 (`windDirection: null`,
  không có `/fires`). Code còn ít hơn. (Câu hỏi 2.)

### 6.2 CÂU HỎI MỞ 2 — số alert cho `/map` (yêu cầu f) — **CHỜ CHỦ DỰ ÁN QUYẾT**

Số alert đang hoạt động nằm ở `alert_db.active_alerts` của Alert Service. Nguyên tắc dự án: mỗi service
một database, không đọc bảng của nhau, không gọi HTTP trực tiếp giữa các service. Ngoài ra Alert là
**worker không HTTP** (quyết định kiến trúc số 2).

| Phương án | Ưu | Nhược |
|---|---|---|
| (i) Environmental consume thêm `AlertTriggered` + `CompositeAlertTriggered`, giữ bảng đếm riêng | Đúng mô hình event-driven + read model (giống `subscriptions` của Notification). Không phụ thuộc runtime | ⚠️ **Contract không có `AlertResolved`, nên số đếm chỉ tăng, không bao giờ giảm.** Alert chỉ publish khi **raise**, không publish khi refresh hay resolve, nên Environmental không thể suy ra alert nào còn sống. Dùng "đếm alert raise trong N giờ qua" cũng **sai**: một alert kéo dài cả ngày chỉ có một event lúc bắt đầu, sau N giờ sẽ biến mất khỏi bản đồ dù vẫn còn. Phase 1 mà làm phương án này thì bản đồ hiển thị con số sai |
| (ii) Alert mở endpoint đọc, Gateway tổng hợp, hoặc Vue gọi hai nơi | Số liệu đúng, lấy từ nguồn sự thật | Phá quyết định kiến trúc 2 (Alert thành web host). YARP chỉ là reverse proxy, không gộp phản hồi; muốn gộp phải tự viết thêm middleware ở Gateway. Nếu Vue gọi hai nơi thì logic ghép nằm ở client. Alert sập thì bản đồ mất lớp alert |
| (iii) Phase 1 không cung cấp số alert, hoãn sang Phase 2 | Không trả con số sai. Không phá kiến trúc. Không tốn công | Bản đồ Phase 1 thiếu lớp alert so với prototype |

**Đề xuất của tôi: (iii) ở Phase 1, trả `"activeAlerts": null`** (không trả `0`, vì `0` là khẳng định
sai rằng "không có alert"). Trường vẫn có trong schema để Vue viết sẵn nhánh "không có dữ liệu".
**Phase 2:** (i) **sau khi** thêm `AlertResolved` vào Contracts (đã để ngỏ ở Alert §9.1). Khi đó
Environmental giữ bảng `active_alerts_view(region_id, rule_id, since)` (raise thì thêm, resolve thì xóa)
và số đếm đúng. Phương án này tái dùng đúng cơ chế mà Notification cũng cần cho mail "hết cảnh báo".

**Tôi không tự chọn.** Bước 2 sẽ code theo phương án anh/chị chốt.

## 7. Xác thực (yêu cầu g)

**Phase 1: các endpoint đọc công khai, đặt sau Gateway.** Identity chưa có, nên chưa có khóa hay issuer
để kiểm JWT. Bật xác thực giả lúc này chỉ tạo code phải xóa sau.

Chừa chỗ để Phase 2 bật mà **không viết lại handler**:

1. **Ở service** (`Program.cs`): mọi endpoint dữ liệu được map vào **một** `RouteGroupBuilder`:
   ```csharp
   var v1 = app.MapGroup("/api/v1");          // Phase 2: .RequireAuthorization(EnvironmentalPolicies.Read)
   v1.MapEnvironmentalEndpoints();            // handler không biết gì về auth
   ```
   Phase 2 chỉ thêm: `AddAuthentication().AddJwtBearer(...)` (issuer/audience/khóa từ cấu hình
   `Jwt:*`, giống Gateway), `AddAuthorization(o => o.AddPolicy(EnvironmentalPolicies.Read, p =>
   p.RequireAuthenticatedUser()))`, `app.UseAuthentication(); app.UseAuthorization();` và
   `.RequireAuthorization(...)` trên group. Tên policy để ở `Hosting/EnvironmentalPolicies.cs` ngay từ
   Phase 1 (chỉ là hằng chuỗi). `/health` nằm **ngoài** group nên vẫn ẩn danh.
2. **Ở Gateway**: YARP hỗ trợ `"AuthorizationPolicy": "<tên>"` trên từng route trong `appsettings.json`.
   Gateway đã có package `JwtBearer`. Gateway là chỗ chặn sớm và chỗ đặt rate limit.

**Đề xuất Phase 2: bật cả hai lớp.** Gateway để chặn sớm. Service để không tin mạng nội bộ: cổng 5002
hiện được publish ra host ở dev, nên ai cũng gọi thẳng service được, bỏ qua Gateway.
Thay thế: chỉ kiểm ở Gateway (đơn giản hơn, nhưng production phải bảo đảm không publish cổng service).
Ghi chú: Identity còn có API key cho bên thứ ba. Đó là scheme thứ hai ở Gateway, không ảnh hưởng thiết kế trên.

## 8. Giữ dữ liệu (yêu cầu h) — **chỉ thiết kế, hoãn cài đặt**

Khối lượng: 364 số đo × 96 chu kỳ/ngày = **34.944 dòng/ngày**, ≈ 12,8 triệu dòng/năm. Ước tính thô
~150–200 byte/dòng gồm cả index PK, tức ≈ 5–7 MB/ngày, ≈ 2–2,5 GB/năm nếu không xóa. Phase 1 chạy
vài tuần thì dưới 1 triệu dòng, không cần xử lý ngay.

| Tầng | Bảng | Độ phân giải | Giữ | Dòng (ước tính) |
|---|---|---|---|---|
| Raw | `readings` | từng số đo | **7 ngày** | ~245 nghìn |
| Giờ | `readings_hourly(region_id, metric, hour, sum, count, min, max)` | 1 giờ | **90 ngày** | 28×13×24×90 ≈ 786 nghìn |
| Ngày | `readings_daily(..., day, sum, count, min, max)` | 1 ngày | **không xóa** (hoặc 2 năm) | 364/ngày ≈ 133 nghìn/năm |

- Lưu **`sum` + `count`**, không lưu `avg`. Lý do: trung bình của các trung bình theo giờ chỉ đúng khi có
  trọng số. Từ `sum/count` thì gộp tiếp (giờ → 6 giờ → ngày) luôn chính xác.
- `RetentionService` (BackgroundService, `Hosting/`) chạy mỗi giờ:
  1. **Tính lại** các giờ trong 48 giờ gần nhất từ raw (`INSERT ... ON CONFLICT DO UPDATE`). Idempotent,
     và hấp thụ được message tới trễ tối đa 48 giờ.
  2. Tương tự cho ngày từ bảng giờ.
  3. Xóa raw cũ hơn 7 ngày, xóa giờ cũ hơn 90 ngày, **theo lô** (`DELETE ... WHERE ctid IN (SELECT ... LIMIT 5000)`)
     để không khóa bảng lâu.
- Hệ quả cho API: `history` chọn bảng theo `hours`. Với ≤ 168 giờ đọc raw. Với > 168 giờ thì thang ở §4.5
  luôn cho bucket ≥ 1 giờ, nên đọc `readings_hourly` là đủ và **kết quả giống hệt** đọc raw. Có thể
  thêm `hours` tới 2160 (90 ngày) khi đó.
- Consumer sẽ bỏ (log) message có `Timestamp` cũ hơn thời hạn raw, vì dòng đó sẽ bị xóa ngay ở lần
  dọn kế tiếp.

Thay thế:

| Phương án | Ưu | Nhược |
|---|---|---|
| **A. Bảng gộp + job xóa (đề xuất)** | Postgres thuần, image hiện tại, test được | Tự viết job |
| B. Partition theo ngày (`PARTITION BY RANGE (recorded_at)`), `DROP` partition cũ | Xóa tức thì, không phình bảng | Phải tạo partition trước, tốn công vận hành; PK phải chứa cột partition (đã chứa) |
| C. TimescaleDB (hypertable, continuous aggregate, retention policy) | Làm sẵn mọi thứ trên | **Đổi image Postgres** (`timescale/timescaledb`) dùng chung cho 4 database. Cài phần mềm mới nên phải hỏi. Quá tay cho Phase 1 |
| D. Không xóa | Không tốn gì | 2 GB/năm. Chấp nhận được cho bài tập, không chấp nhận được về thiết kế |

## 9. Tạo bảng (yêu cầu i)

### 9.1 `EnvironmentalDbBootstrapper` — không dùng `EnsureCreatedAsync` cho bảng mới

- `environmental_db` **đã có bảng `SchemaMarkers`** từ Phase 0 (`Program.cs` hiện gọi `EnsureCreatedAsync`).
  `EnsureCreatedAsync()` chỉ tạo schema khi database **chưa có bảng nào**. Thấy đã có bảng thì nó
  **không làm gì**, nên `readings` sẽ không bao giờ được tạo và consumer chết với
  `relation "readings" does not exist`. Đây đúng là cái bẫy đã gặp thật với `alert_db`.
- Khuôn mẫu giống `AlertDbBootstrapper` / `NotificationDbBootstrapper`: giữ `EnsureCreatedAsync()` (cho
  DB trống, để bảng giữ chỗ Phase 0 vẫn có) rồi chạy **một khối SQL idempotent** (`CREATE TABLE IF NOT
  EXISTS`, `CREATE INDEX IF NOT EXISTS`). Chạy được trên DB trống, DB Phase 0, và DB đã có bảng Phase 1.
- EF Core migrations: project **đã có** `Microsoft.EntityFrameworkCore.Design`, nhưng vẫn cần tool
  `dotnet-ef`, chưa được phép cài. TODO Phase 2: chuyển sang migrations cùng lúc với Alert/Notification
  (Alert §9.2).
- Gọi bootstrapper **trước** khi bus bắt đầu nhận message. `app.Run()` mới start hosted service của
  MassTransit, nên chạy bootstrapper trước `app.Run()` là đủ (như `Program.cs` hiện tại).

### 9.2 Chỉ mục

| Chỉ mục | Phục vụ | Ghi chú |
|---|---|---|
| `pk_readings (region_id, metric, recorded_at)` | Chống trùng; `history` (quét khoảng); `current`/`map` (dò ngược `ORDER BY recorded_at DESC LIMIT 1`) | **Một index cho cả ba.** B-tree quét ngược được, nên không cần index `DESC` riêng |
| *(hoãn)* `BRIN (recorded_at)` | Job xóa dữ liệu cũ (§8) | Dữ liệu chèn gần theo thời gian nên BRIN rất nhỏ. Thêm khi cài retention |

Không thêm index nào khác ở Phase 1. Mỗi index thêm vào là thêm chi phí cho mọi `INSERT`, mà không có
truy vấn nào cần đến.

### 9.3 Truy cập dữ liệu: Npgsql trực tiếp (như Notification)

Mọi truy vấn của service này là SQL đặc thù Postgres: `ON CONFLICT ... RETURNING`, `date_bin`, `LATERAL`.
Viết qua EF Core vẫn phải dùng `FromSql`, nên **đề xuất Npgsql trực tiếp** qua `NpgsqlDataSource`.
`EnvironmentalDbContext` chỉ giữ lại để bootstrapper gọi `EnsureCreatedAsync` (bảng Phase 0).
Thay thế: EF Core như Alert. Quen thuộc hơn, nhưng lợi ích gần như bằng không ở đây (câu hỏi 7).

## 10. Cấu trúc code và kế hoạch test (yêu cầu j)

### 10.1 Cấu trúc (4 tầng, `Domain/` thuần)

```
EnviroWatch.Environmental.Api/
  Program.cs                         # DI, route group /api/v1, MassTransit endpoint, bootstrapper
  EnvironmentalOptions.cs            # StaleAfter, FutureTolerance, MaxHours, MaxPoints (+ validator)
  Domain/                            # thuần: không ASP.NET, không MassTransit, không Npgsql
    MetricDefinition.cs  MetricBand.cs  MetricDefinitions.cs  MetricClassifier.cs  Category.cs
    Measurement.cs  MeasurementValidator.cs  ValidationOutcome.cs
    RegionResolver.cs                # slug | Guid → Region / lỗi (§4.1)
    HistoryRequest.cs  HistoryRequestParser.cs  BucketPlanner.cs   # §4.5, thang bucket
    ReadingQueryService.cs           # current / history / map, nhận IReadingStore + TimeProvider
    IReadingStore.cs                 # InsertAsync → InsertResult; GetLatestAsync; GetBucketsAsync
    Simulation/WindDirection.cs  Simulation/FireHotspots.cs  Simulation/DeterministicRandom.cs  # nếu chọn §6.1 (i)
    InMemory/InMemoryReadingStore.cs # cùng ngữ nghĩa ON CONFLICT + date_bin
  Data/
    EnvironmentalDbContext.cs  EnvironmentalDbBootstrapper.cs  PostgresReadingStore.cs
  Messaging/
    MeasurementRecordedConsumer.cs   # vỏ mỏng: validator → store
  Hosting/
    EnvironmentalEndpoints.cs  ProblemResults.cs  ResponseModels.cs  EnvironmentalPolicies.cs
```

- `TimeProvider` được inject vào validator (kiểm timestamp tương lai), query service (`stale`, cửa sổ
  `history`) và consumer (`received_at`). Không gọi `DateTime.UtcNow`/`DateTimeOffset.UtcNow` ở đâu cả.
- Log dùng tham số có tên. Chú thích viết "vì sao", không viết "cái gì".

### 10.2 Package

- **Bước 1: không cần package nào.**
- **Bước 2: cần hỏi.** `WebApplicationFactory` nằm trong package **`Microsoft.AspNetCore.Mvc.Testing`
  10.0.0** (kéo theo `Microsoft.AspNetCore.TestHost`), cài vào **project test**. Tôi ước tính tổng dưới
  vài MB, nhưng **chưa kiểm chứng**. Trước khi cài, tôi sẽ báo dung lượng chính xác lấy từ nuget.org và
  chờ đồng ý (câu hỏi 12).
  Thay thế không cần package: tách `Program.cs` thành `EnvironmentalApp.Build(args)`, rồi test chạy
  Kestrel thật trên `127.0.0.1:0` (cổng ngẫu nhiên) và gọi bằng `HttpClient`. Chạy được, nhưng chậm hơn,
  dễ vướng firewall Windows, và khó thay service trong DI hơn.
- MassTransit test harness có sẵn trong package `MassTransit` 8.3.4. Npgsql có qua project reference.
  Không dùng Testcontainers (Postgres/RabbitMQ đã có trong compose), giống Alert/Notification.

### 10.3 Bước 2 — test (harness in-memory + Postgres cô lập, không mạng thật)

| # | Nhóm | Ca bắt buộc |
|---|---|---|
| 1 | Idempotent | Cùng `(region, metric, timestamp)` giao **3 lần** (harness, 3 `MessageId`) → **1 dòng**. Chạy với **cả** in-memory store **và** Postgres thật |
| 2 | Sai thứ tự | Gửi `t2 (aqi=40)` rồi `t1 < t2 (aqi=162)` → `current.aqi = 40`, `recordedAt = t2`; `history` có **cả hai** điểm |
| 3 | Rác ở consumer | Metric lạ; `NaN`/`∞` (gọi consumer trực tiếp vì transport chặn); `RegionId` lạ; timestamp tương lai > 5 phút; `Source` có CR/LF → 0 dòng, **không** throw, không vào `_error`, message hợp lệ sau đó vẫn được ghi |
| 4 | Validation HTTP | `metric=xyz` → 400; thiếu `metric` → 400; `hours=0`, `-1`, `721`, `abc`, `1.5` → 400; `hours=720` → 200; slug `atlantis` → 404; `HANOI` → 400; Guid sai định dạng (`b0000001-0000-4000-8000-00000000zz01`) → 400; Guid đúng định dạng nhưng không có trong catalog → 404; Guid Hà Nội → 200 giống slug |
| 5 | Biên phân loại | **Mọi** dải của **cả 13 metric** (sinh tự động từ `MetricDefinitions` và đối chiếu với bảng kỳ vọng viết tay chép từ `metrics.js`): đúng tại cận trên → dải đó; `cận + 1e-9` → dải kế tiếp; cận trên của dải trước + ε là cận dưới của dải này; giá trị dưới mọi cận (âm) → dải đầu; rất lớn → dải cuối |
| 6 | Không lộ nội bộ | Store giả ném `NpgsqlException("...Host=postgres;Password=secret...")` → 500, body chỉ có `type/title/status/traceId`, **không** chứa `Npgsql`, `Host=`, `Password`, `readings`, `at ` (stack). Body lỗi 400 **không** phản chiếu chuỗi đầu vào |
| 7 | Bucket | Cài 4 số đo trong một bucket 15 phút (10, 20, 30, 40) và 2 số đo ở bucket kế (5, 7) → đúng **2 điểm**, `avg` 25 và 6, `min/max/count` đúng; `hours` = 24/50/51/168/720 → đúng độ rộng và ≤ 200 điểm; in-memory và Postgres (`date_bin`) cho **cùng** kết quả |
| 8 | Current | Đủ 13 phần tử đúng thứ tự; metric thiếu → `null`; `stale` đúng ở biên `StaleAfter` (đồng hồ giả, xem ghi chú dưới bảng) |
| 9 | Bootstrapper | Trên DB test **đã có `SchemaMarkers`** (tái hiện Phase 0) → tạo được `readings`; chạy 2 lần không lỗi |
| 10 | Bảng đông cứng | `MetricDefinitions` phủ đúng `EnviroMetrics.All`; đơn vị khớp `MetricCatalog` của Alert và `MetricUnits` của Ingestion (test đối chiếu chéo ở `tests/EnviroWatch.IntegrationTests`, như `AlertRuleTableCrossCheckTests`) |
| 11 | Map / mô phỏng | 28 vùng đúng thứ tự; `windDirection.simulated = true`; parity với prototype (nếu chọn §6.1 (i)); `activeAlerts` theo phương án §6.2 được chốt |

- Đồng hồ giả: **không** cài `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`). Viết lại theo
  khuôn `ManualTimeProvider` đã có trong `Notification.Worker.Tests/Infrastructure/` (vài dòng, không cần package).
- **Cô lập Postgres:** `PostgresTestDatabase` tạo `environmental_test_<guid>` (kèm `"SchemaMarkers"`),
  `DROP ... WITH (FORCE)` khi xong. **Không bao giờ** chạm `environmental_db`. Cần `docker compose up -d postgres`.
- **Endpoint test:** `WebApplicationFactory` thay `IReadingStore` bằng in-memory, hoặc bằng
  `PostgresReadingStore` trỏ DB test. Tắt MassTransit RabbitMQ bằng `AddMassTransitTestHarness`, nên
  **không** kết nối broker thật.
- Báo cáo cuối Bước 2 gồm số test và **mutation thủ công** cho các ca 1, 2, 6: bỏ `ON CONFLICT`, đổi
  `DESC` thành `ASC`, cho middleware trả `ex.Message`, rồi xác nhận test tương ứng đỏ. Làm như
  Notification đã làm với claim.

### 10.4 Bước 3 — RabbitMQ thật, vẫn cô lập

Một lớp test `RabbitMqMeasurementFlowTests` (2–3 ca: ghi được, trùng lặp, rác không làm hỏng consumer)
trên vhost riêng `envirowatch-test-<guid>` qua `RabbitMqTestVirtualHost`, xóa vhost khi xong. Container
`environmental-api` ở vhost `/` không thấy gì.

## 11. Kế hoạch kiểm chứng end-to-end (Bước 3)

Không sửa `.env`, không chạy `docker compose config`. Mọi file override tạm để ở `.tmp/`, dọn đúng file
mình tạo.

**3a. Consumer với hạ tầng thật**
1. `docker compose up -d --build postgres rabbitmq environmental-api`. Xác nhận log bootstrapper và queue
   `environmental-measurement-recorded` có binding tới exchange `EnviroWatch.Contracts.Events:MeasurementRecorded`.
2. Hạ chu kỳ Ingestion bằng biến môi trường **của shell** (Compose ưu tiên biến shell hơn `.env`):
   `INGESTION_POLL_INTERVAL=00:01:00 docker compose up -d ingestion-worker`. Chế độ Ingestion lấy từ log
   khởi động của chính nó; không đọc `.env`.
3. Sau 3–5 chu kỳ, báo:
   - `SELECT count(*)`, `count(DISTINCT (region_id, metric, recorded_at))` (phải bằng nhau).
   - Số `recorded_at` khác nhau trên mỗi vùng (≈ số chu kỳ).
   - Phân bố `source`.
   - Kỳ vọng ở chế độ `Simulated`: **364 dòng mỗi chu kỳ**. Ở chế độ `Live` có thể ít hơn nếu nguồn lỗi.
   - Queue `environmental-measurement-recorded`: `messages = 0`. Queue `_error`: không có hoặc bằng 0
     (Management API).
   - Độ trễ `received_at - recorded_at` (p50/max).
4. Khôi phục: `docker compose up -d ingestion-worker` **không** kèm biến shell (quay về giá trị của `.env`/mặc định).

**3b. HTTP thật bằng curl (cổng 5002, và qua Gateway 5000 nếu route đã chốt)**
- `current`, `history?metric=aqi&hours=1` và `hours=24`, `map` cho `hanoi` và `delhi`. In kết quả đã rút gọn.
- Lỗi: `metric=xyz` → 400; `/regions/atlantis/current` → 404; `hours=10000` → 400. In status và body,
  kiểm body không có chi tiết nội bộ.

**3c. End-to-end: ingestion + alert + notification + environmental**
1. Kịch bản Hà Nội `aqi=162, humidity=92` qua `Ingestion:Scenario` (file `.tmp/compose.scenario.yml`,
   như Alert/Notification 3c), chu kỳ 1 phút.
2. **Đối chiếu với Alert:** với mỗi `(region, metric)`, giá trị mới nhất trong `environmental_db.readings`
   phải bằng `alert_db.region_readings` (`value`, `recorded_at`). Xuất hai bên ra `.tmp/`, so sánh, báo
   số cặp khớp/lệch (kỳ vọng 364/364). Hai database tách riêng, nên phải là hai truy vấn, không JOIN chéo.
   Vì chu kỳ chạy liên tục, đối chiếu ngay sau một chu kỳ, hoặc dừng ingestion trước khi chụp.
3. `current` Hà Nội trả `aqi=162` "Unhealthy"; `history` thấy bước nhảy lúc bật kịch bản; `map` phản ánh
   như đã chốt ở §6.2.
4. Gỡ kịch bản, rồi dọn **chỉ dữ liệu kịch bản**: `readings` Hà Nội có `source='scenario'` (hằng `Sources.Scenario` của
   Ingestion) trong khung giờ chạy; `alert_events`/`notifications`/mail như quy trình
   3c trước đó. Liệt kê số dòng **trước** khi xóa.
5. Khôi phục chu kỳ 15 phút, xóa file `.tmp/` mình tạo. Kiểm không còn `environmental_test_%` hay
   `envirowatch-test-%`.

## 12. Câu hỏi mở (đánh số, mỗi câu có đề xuất mặc định)

1. **[CẦN QUYẾT TRƯỚC BƯỚC 2] Số alert trên `/map`** (§6.2). Lựa chọn (i) đếm từ event (chỉ tăng, sai
   số), (ii) endpoint ở Alert + gộp, (iii) hoãn. **Đề xuất: (iii), trả `activeAlerts: null`; Phase 2 làm
   (i) sau khi có `AlertResolved`.** Tôi chờ anh/chị chọn.
2. **Hướng gió / điểm cháy** (§6.1). **Mặc định: (i) mô phỏng tất định, gắn `simulated: true`, thêm
   `GET /api/v1/fires`.** Thay thế: bỏ hẳn ở Phase 1.
3. **Giá trị hiện tại** (§3). **Mặc định: B, truy vấn `readings` bằng `LATERAL ... LIMIT 1`, không có bảng
   `current_readings`.**
4. **Ghi theo lô** (§2.4). **Mặc định: không**, mỗi message một `INSERT`.
5. **Trùng khóa khác giá trị** (§2.2). **Mặc định: bản đầu thắng (`DO NOTHING`) + log Warning.**
6. **Tên cột** (§2.1). **Mặc định: `recorded_at`** (khớp Alert), không phải `timestamp`.
7. **Truy cập dữ liệu** (§9.3). **Mặc định: Npgsql trực tiếp**, EF chỉ còn cho `SchemaMarkers`.
8. **`history`** (§4.5). **Mặc định:** `metric` bắt buộc; `hours` 1..720, mặc định 24; ≤ 200 điểm; thang
   15m/30m/1h/3h/6h; trả avg/min/max/count; **bỏ** bucket rỗng.
9. **Cờ `stale`** (§3). **Mặc định: có**, `StaleAfter = 00:30:00`.
10. **Đường dẫn qua Gateway.** Route hiện tại cắt `/api/environmental`, nên URL công khai thành
    `/api/environmental/api/v1/regions`. **Mặc định:** ở Bước 2, sửa transform của route
    `environmental` trong Gateway thành `PathPattern: "/api/v1/{**catch-all}"`, để URL công khai là
    `/api/environmental/regions`. Đây là thay đổi code Gateway, làm trong commit riêng. Thay thế: giữ
    nguyên Gateway, chấp nhận URL lặp "api".
11. **Vị trí bảng metric** (§5.1). **Mặc định:** `Domain/MetricDefinitions.cs` trong Environmental + test
    đối chiếu chéo đơn vị với Alert/Ingestion. Phase 2 gom lên BuildingBlocks (TODO đã có ở `MetricCatalog`
    của Alert). **Không** đưa vào Contracts.
12. **Package test** (§10.2). **Mặc định:** xin cài `Microsoft.AspNetCore.Mvc.Testing` 10.0.0 vào project
    test; tôi báo dung lượng chính xác trước khi cài. Thay thế: Kestrel cổng ngẫu nhiên, không cần package.
13. **Màu category** (§5.1). **Mặc định: bảng `--l0..--l5` của prototype** cho mọi metric. Thay thế: màu
    chính thức EPA cho AQI/PM.
14. **Dải EEA cho NO2/SO2/O3** (§5.2). **Mặc định: giữ đúng số của prototype ở Phase 1**, đánh dấu "cần
    đối chiếu bản EEA hiện hành trước khi nộp".
15. **Retention** (§8). **Mặc định: raw 7 ngày / giờ 90 ngày / ngày không xóa**, chỉ thiết kế, cài ở Phase 2.
16. **Timestamp tương lai** (§2.3). **Mặc định:** dung sai 5 phút, quá thì bỏ (log Warning).
17. **Test Postgres cô lập ngay ở Bước 2** (§10.3), cần `postgres` đang chạy. **Mặc định: có**, như Notification.
18. **`RegionId` lạ trong message** (§2.3). **Mặc định: bỏ, log Warning.**
19. **`current` luôn 13 phần tử** (§4.4). **Mặc định: có**, metric thiếu thì `value: null`.

## 13. Quyết định đã chốt (chủ dự án duyệt 2026-11-07, sau commit e2107f4)

| Câu | Quyết định |
|---|---|
| 1 | **(iii).** `/map` trả `"activeAlerts": null` ở Phase 1 (**không** trả `0`). Phase 2 làm (i) **sau khi cả nhóm quyết** thêm `AlertResolved` vào Contracts. Không đụng Alert. |
| 2 | **(i).** Hướng gió trong `/map` + `GET /api/v1/fires` mô phỏng tất định, **luôn** kèm `"simulated": true`. `hash`/`mulberry32` tự viết trong Environmental, **không** tham chiếu project của service khác. Test parity bằng giá trị tính sẵn từ prototype bằng `node`; lệnh đã dùng ghi trong chú thích test. |
| 3–9 | Theo mặc định §12: current = truy vấn `readings` (`LATERAL ... LIMIT 1`); không ghi theo lô; trùng khóa khác giá trị giữ bản đầu + log Warning; cột `recorded_at`; Npgsql trực tiếp; `history` (`metric` bắt buộc, `hours` 1..720 mặc định 24, ≤ 200 điểm, thang 15m/30m/1h/3h/6h, bỏ bucket rỗng); cờ `stale` với `StaleAfter = 00:30:00`. |
| 10 | **Sửa Gateway:** route `environmental` dùng `PathPattern: "/api/v1/{**catch-all}"` → URL công khai `/api/environmental/<...>`. Commit **riêng**, cuối Bước 2, chỉ sửa route đó, không đụng route `identity`. Gateway chưa có test; kiểm bằng curl qua cổng 5000 ở Bước 3b. |
| 11 | Theo mặc định: `Domain/MetricDefinitions.cs` trong Environmental + test đối chiếu chéo đơn vị. |
| 12 | Được cài **đúng** `Microsoft.AspNetCore.Mvc.Testing` 10.0.0, **chỉ** vào `EnviroWatch.Environmental.Api.Tests`. Báo dung lượng thực tế + cảnh báo lỗ hổng khi cài. Package khác vẫn phải hỏi. |
| 13–19 | Theo mặc định §12: màu `--l0..--l5` của prototype; giữ dải EEA của prototype; retention chỉ thiết kế (7 ngày / 90 ngày / không xóa); dung sai timestamp tương lai 5 phút; test Postgres cô lập ngay Bước 2; `RegionId` lạ thì bỏ + log; `current` luôn 13 phần tử. |

Yêu cầu bổ sung cho Bước 2:

- `/metrics`: `rainfall` có ghi chú *"xấp xỉ mm/giờ trung bình, không phải tổng lượng mưa"*.
- Chạy `EXPLAIN (ANALYZE, BUFFERS)` cho truy vấn `current` và `/map` trên DB test có ít nhất vài chục nghìn dòng. Thấy Seq Scan hoặc quét cả lịch sử vùng thì **dừng và báo**, không tự đổi thiết kế.
- Test thêm: timestamp đúng `now + 5 phút` (nhận) và `now + 5 phút + 1 giây` (bỏ); cùng khóa khác giá trị giữ bản đầu + log Warning; `hours` = `abc`, `0`, `721`, `1.5` đều 400; `current` luôn 13 phần tử, metric thiếu thì `value: null`; bucket in-memory khớp `date_bin` của Postgres.

### 13.1 TODO trước khi nộp

- [ ] **Đối chiếu bản European AQI (EEA) hiện hành** cho dải NO2 / SO2 / O3 (§5.2). Phase 1 giữ số của prototype.
- [ ] Rà soát các dải minh họa: CO, temperature, humidity, rainfall, wind, noise (§5.2).
- [ ] Phase 2: `AlertResolved` (cả nhóm quyết) → số alert trên `/map` theo §6.2 (i).
- [ ] Phase 2: cài retention §8; JWT §7; migrations EF (§9.1).

### 13.2 Kết quả Bước 2 (2026-11-07)

**Test:** `EnviroWatch.Environmental.Api.Tests` **224/224** (gồm smoke test cũ); `EnviroWatch.IntegrationTests` 9/9 (thêm 3
test `MetricTableCrossCheckTests`). 25 test cần `postgres` đang chạy (`PostgresReadingStoreTests`, `PostgresEndpointTests`,
`QueryPlanTests`), chạy trên `environmental_test_<guid>`, DROP khi xong. Sau khi chạy: không còn DB `environmental_test_%`,
`environmental_db` vẫn chỉ có `SchemaMarkers`. Bước 2 **không** chạm RabbitMQ (harness in-memory).

**EXPLAIN (ANALYZE, BUFFERS)** trên 54.600 dòng (150 chu kỳ × 28 vùng × 13 metric, đã `ANALYZE`). Plan đầy đủ in ra output
của `QueryPlanTests`; test đỏ nếu có `Seq Scan on readings` hoặc node index đọc hơn 1 dòng mỗi lần dò.

| Truy vấn | Node quét | Dòng đọc | Buffers | Thời gian chạy |
|---|---|---|---|---|
| current (Hà Nội × 13) | `Index Scan Backward using pk_readings`, `rows=1 loops=13` | 13 | shared hit=52 | 0,151 ms |
| map (28 × 5) | `Index Scan Backward using pk_readings`, `rows=1 loops=140` | 140 | shared hit=560 | 1,070 ms |

Không có Seq Scan, không quét lịch sử vùng: mỗi cặp (vùng, metric) đúng 4 buffer (độ sâu B-tree).

**Thử đột biến** (sửa tạm từng chỗ, chạy test, khôi phục): 11/11 bị bắt — `ON CONFLICT DO UPDATE`, `DESC→ASC`, in-memory
lấy theo thứ tự ghi, cận trên loại trừ, `now+5m` bị bỏ, lệch gốc `date_bin`, `detail` phản chiếu input, 500 lộ
`ex.Message`, `activeAlerts: 0`, sai hằng `mulberry32`, không log trùng khác giá trị.

**Khác bản nháp:**
- Bootstrapper chạy trong `SchemaBootstrapService` (hosted service đăng ký **trước** MassTransit) thay vì code trước
  `app.Run()`: bảng có trước khi bus nhận message, và test `WebApplicationFactory` gỡ được nó để không chạm DB.
- Ghi chú `rainfall` trả ra API bằng tiếng Anh (như mọi nhãn khác): *"Approximately the average mm per hour; not total rainfall."*
- `Source`/`Metric` của message bị bỏ được làm sạch (`LogText.Safe`: cắt 64 ký tự, thay ký tự điều khiển) trước khi log,
  để message rác không giả được dòng log.
- Hướng gió giữ khả năng trả `360` như prototype (làm tròn 359,5+), để parity tuyệt đối.
