# Ingestion Service — Thiết kế (Phase 1)

> **Thiết kế đã được xác nhận (§10). Bước 2 (logic thuần + test) đã code.** Nguồn tham chiếu: `prototype/src/adapters/*`,
> `prototype/src/ingestor.js`, `prototype/src/metrics.js`, `prototype/src/store.js` (thứ tự ưu
> tiên nguồn), `prototype/src/scenarios.js`, `prototype/tests/prototype.test.js`.
> Event contract (`EnviroWatch.Contracts.Events`) **không thay đổi**. Danh mục region lấy từ
> `EnviroWatch.Contracts.Regions.RegionCatalog` (Bước 0, đã xong). **Không cần package mới.**

## 1. Phạm vi

```
                    ┌──────────────── Ingestion.Worker ──────────────────┐
api.open-meteo.com ─┤ OpenMeteoAdapter ─┐                                │
air-quality-api…   ─┤                   ├─▶ RegionPoller ─▶ Measurement  ├──(RabbitMQ)──▶ MeasurementRecorded
api.waqi.info      ─┤ WaqiAdapter ──────┤   (cô lập lỗi,     Sink        │                 ├─▶ Alert.Worker
                    │ SimulatedNoise ───┘    chọn 1 nguồn/               │                 └─▶ Environmental.Api (sau)
                    │ Simulator (fallback)   metric, fallback,           │
                    │                        scenario)                   │
                    └── IngestionWorker (BackgroundService, PollInterval) ┘
```

Trách nhiệm:

1. Cứ mỗi `Ingestion:PollInterval` (mặc định 15 phút), poll **28 region** của `RegionCatalog`.
2. Với từng region: gọi mọi adapter, **cô lập lỗi từng adapter**, chuẩn hóa đơn vị.
3. Chọn **đúng một giá trị cho mỗi metric** theo thứ tự ưu tiên nguồn (§5.3).
4. Metric nào còn thiếu thì lấy từ simulator (fallback). Nếu có `Ingestion:Scenario` thì ghi đè giá trị.
5. Publish **một `MeasurementRecorded` cho mỗi metric của mỗi region**, tức tối đa 13 × 28 = 364 event mỗi chu kỳ.

Ngoài phạm vi:
- Lưu time-series (Environmental).
- Đánh giá luật (Alert).
- Hướng gió và lớp "fires" của map trong prototype: không phải metric, contract không có chỗ chứa.
- `backfill` 24h của prototype (§9.4).

## 2. Đối chiếu prototype ↔ C#

| # | Prototype (JS) | C# | Cách xử lý |
|---|---|---|---|
| 1 | `region.id` là slug | `RegionId` là `Guid` | Adapter nhận `Region` (có cả `Id`, `Slug`, tọa độ). Simulator dùng `Slug` làm seed, nên giữ đúng tính tất định như prototype. Event dùng `Id`. |
| 2 | Measurement `{metric, value, source}` không có đơn vị | `MeasurementRecorded.Unit` bắt buộc | Bảng `MetricUnits` (nội bộ Ingestion, **không** đặt vào Contracts). Mỗi metric có **một đơn vị chuẩn**. Adapter phải đổi về đơn vị chuẩn trước khi trả về (§4). |
| 3 | Store giữ **mọi** nguồn cho một metric, chọn hiển thị theo `PREFERENCE` | Mỗi metric/region/chu kỳ chỉ có **một** event | Ingestion chọn trước theo đúng `PREFERENCE` của `store.js` (§5.3). Nếu publish cả hai nguồn, snapshot của Alert sẽ nhảy qua lại giữa hai giá trị (ví dụ WAQI 160 rồi Open-Meteo 140), và alert `aqi-unhealthy` sẽ raise/resolve liên tục mỗi chu kỳ. Giá trị được publish là nguồn ưu tiên cao nhất **đã thành công** trong chu kỳ: WAQI lỗi hoặc trạm quá cũ thì `aqi` lấy từ Open-Meteo. `Source` luôn ghi đúng nguồn thật. **Việc hiển thị "nguồn khác" (alternatives) của prototype bị bỏ trong bản thật** (§9.2). |
| 4 | Thời điểm = `now` của lần poll | `Timestamp` | **`Timestamp` = thời điểm poll** (UTC, chung cho mọi metric của một region trong một chu kỳ), không dùng `current.time` của nguồn. Lý do: air-quality của Open-Meteo cập nhật **mỗi giờ**, còn weather cập nhật mỗi 15 phút. Nếu dùng giờ của nguồn, `aqi` có thể cũ tới ~59 phút, vượt `Alert:ReadingTtl` = 30 phút, khi đó luật composite `respiratory-risk` (aqi + humidity) không bao giờ ghép được. **Hạn chế đã biết:** thời điểm đo thật của nguồn KHÔNG được truyền đi (contract không có field). Để truy vết, giờ quan trắc được log: Open-Meteo `current.time` ở mức Debug, WAQI `time.iso` cùng tên trạm ở mức Information. |
| 5 | `Ingestor` gọi `store.add` rồi `evaluate` | Publish lên bus | Ingestion **không** đánh giá luật. Đó là việc của Alert.Worker. |
| 6 | `MODE=simulated\|live` (env) | `Ingestion:Mode` = `Simulated` \| `Live` | Giữ nguyên ngữ nghĩa (§5.4). |
| 7 | Scenario preset (`pollution-humid`, …) có jitter ±2 % | `Ingestion:Scenario` **tối thiểu** | Chỉ là một region cùng các giá trị cố định, **không jitter**, để kiểm chứng tất định ở Bước 3c (§5.5). Các preset có tên để Phase 2. |

## 3. Interface và class dự kiến

```mermaid
classDiagram
    class IDataSourceAdapter {
        <<interface>>
        +string Name
        +FetchAsync(Region region, DateTimeOffset now, CancellationToken ct) Task~IReadOnlyList~RawMeasurement~~
    }
    class RawMeasurement {
        <<record>>
        +string Metric
        +double Value
        +string Source
    }
    class OpenMeteoAdapter
    class WaqiAdapter
    class SimulatedAdapter {
        +SimulatedAdapter(string name, IReadOnlySet~string~ only)
    }
    class EnvironmentSimulator {
        <<static, thuần>>
        +Generate(Region, DateTimeOffset now, string source) IReadOnlyList~RawMeasurement~
    }
    class RegionPoller {
        <<thuần>>
        +PollAsync(Region, DateTimeOffset now, CancellationToken) Task~PollResult~
    }
    class PollResult {
        +IReadOnlyList~RawMeasurement~ Selected
        +IReadOnlyList~AdapterStatus~ Statuses
    }
    class IMeasurementSink {
        <<interface>>
        +PublishAsync(Region, IReadOnlyList~RawMeasurement~, DateTimeOffset at, CancellationToken) Task
    }
    class MassTransitMeasurementSink
    class IngestionCycle {
        +RunOnceAsync(CancellationToken) Task~CycleSummary~
    }
    class IngestionWorker {
        <<BackgroundService>>
    }

    IDataSourceAdapter <|.. OpenMeteoAdapter
    IDataSourceAdapter <|.. WaqiAdapter
    IDataSourceAdapter <|.. SimulatedAdapter
    SimulatedAdapter --> EnvironmentSimulator
    RegionPoller --> IDataSourceAdapter : adapters (thứ tự)
    RegionPoller --> EnvironmentSimulator : fallback (tùy chọn)
    RegionPoller --> PollResult
    IMeasurementSink <|.. MassTransitMeasurementSink
    IngestionCycle --> RegionPoller
    IngestionCycle --> IMeasurementSink
    IngestionWorker --> IngestionCycle
```

Cấu trúc thư mục (giống tinh thần Alert: `Domain/` thuần, không HTTP, không MassTransit):

```
EnviroWatch.Ingestion.Worker/
  Program.cs                      # DI, MassTransit, typed HttpClient, chế độ --smoke
  IngestionOptions.cs             # + IngestionOptionsValidator (ValidateOnStart)
  Domain/
    IDataSourceAdapter.cs  RawMeasurement.cs  AdapterStatus.cs  PollResult.cs
    MetricUnits.cs                # đơn vị chuẩn + số chữ số thập phân của 13 metric
    SourcePriority.cs             # bảng PREFERENCE của store.js
    RegionPoller.cs               # = Ingestor.pollRegion: cô lập lỗi, chọn nguồn, fallback, scenario
    ScenarioOverride.cs
    Simulation/
      AqiCalculator.cs            # pm25ToAqi (EPA 2024)
      DeterministicRandom.cs      # FNV-1a 32-bit + mulberry32, port bit-exact
      JsMath.cs                   # Math.round kiểu JS (half-up), round(value, decimals)
      EnvironmentSimulator.cs     # SimulatedAdapter.fetch + derivePollutants
  Adapters/
    OpenMeteoAdapter.cs  WaqiAdapter.cs  SimulatedAdapter.cs
  Messaging/
    IMeasurementSink.cs  MassTransitMeasurementSink.cs
  Hosting/
    IngestionCycle.cs  IngestionWorker.cs  SmokeRunner.cs
```

## 4. Adapter và chuẩn hóa đơn vị

### 4.1 Đơn vị chuẩn (`MetricUnits`, theo `metrics.js`)

| Metric | Unit chuẩn | Decimals | | Metric | Unit chuẩn | Decimals |
|---|---|---|---|---|---|---|
| aqi | `""` | 0 | | temperature | `°C` | 1 |
| pm25 | `µg/m³` | 1 | | humidity | `%` | 0 |
| pm10 | `µg/m³` | 1 | | uv | `""` | 1 |
| co | `µg/m³` | 0 | | rainfall | `mm` | 1 |
| no2 | `µg/m³` | 1 | | wind | `km/h` | 1 |
| so2 | `µg/m³` | 1 | | noise | `dB` | 0 |
| o3 | `µg/m³` | 1 | | | | |

- `aqi` và `uv` là chỉ số không thứ nguyên. Unit để `""`, giống prototype. **Cần bạn xác nhận** (§10).
- Ký tự micro dùng `µ` (U+00B5), giống prototype. Open-Meteo trả `μ` (U+03BC, chữ Hy Lạp), nên phải chuẩn hóa về `µ`.
- Có test bảo đảm `MetricUnits` phủ đủ 13 metric của `EnviroMetrics.All`.

### 4.2 `OpenMeteoAdapter` (Name `open-meteo`, không cần key)

- Gọi **song song** 2 endpoint với `latitude`, `longitude`, `timezone=auto`:
  - weather: `/v1/forecast?current=temperature_2m,relative_humidity_2m,precipitation,wind_speed_10m&wind_speed_unit=kmh`
  - air: `air-quality-api…/v1/air-quality?current=us_aqi,pm2_5,pm10,carbon_monoxide,nitrogen_dioxide,sulphur_dioxide,ozone,uv_index`
- Map field → metric giống hệt `WEATHER_MAP` / `AIR_MAP`: 4 + 8 = **12 metric**. Noise không có nguồn thật.
- Chỉ nhận số hữu hạn. `null`, NaN và field thiếu đều bị bỏ qua.
- **Một endpoint lỗi vẫn trả phần còn lại. Cả hai lỗi thì ném** `DataSourceException`, message chứa cả `weather: …` lẫn `air: …` (giống prototype).
- **Kiểm tra `current_units`** (bổ sung so với prototype, đã xác nhận):
  - Nếu response có `current_units` mà đơn vị của một field khác đơn vị mong đợi (sau khi chuẩn hóa `μ`→`µ`), metric đó bị **bỏ** và ghi log Warning. **Không tự quy đổi**; fallback sẽ lấp chỗ trống.
  - Nhờ vậy nếu Open-Meteo đổi mặc định (ví dụ wind sang m/s), service không âm thầm publish sai số.
  - Không có `current_units` thì chấp nhận.
  - Đơn vị mong đợi: `°C`, `%`, `mm`, `km/h`, `USAQI`, `µg/m³` (×6), `""` (uv). Bước 3a sẽ in ra đơn vị thật để xác nhận bảng này.

### 4.3 `WaqiAdapter` (Name `waqi`, cần token)

- `GET {BaseUrl}/feed/geo:{lat};{lon}/?token=…`. **Token đi trên query string**, nên có 4 lớp bảo vệ để token không bao giờ xuất hiện trong log, output test, doc hay commit:
  1. HttpClient tên `waqi` đăng ký với **`RemoveAllLoggers()`**: IHttpClientFactory không gắn logger nào cho client này, nên URL không được log bất kể log level.
  2. `appsettings.json` đặt `System.Net.Http.HttpClient` = `Warning` (cả `Serilog:MinimumLevel:Override` lẫn `Logging:LogLevel`), áp cho mọi HttpClient.
  3. Message lỗi chỉ ghi host và mã HTTP, không bao giờ ghi URL. Mọi exception ra khỏi `WaqiAdapter` đi qua `Redact()` (che cả dạng thô lẫn dạng URL-encode thành `***`).
  4. Log khởi động chỉ ghi `waqiToken=configured|not configured`.
  - Test `TokenLeakTests` dựng DI thật với log level **Trace**, chạy 3 ca (ok / status error / HTTP 500) và assert token giả không xuất hiện trong bất kỳ dòng log hay status nào. Đã thử gỡ `RemoveAllLoggers()` thì test đỏ cả 3 ca, chứng tỏ test bắt được rò rỉ.
  - Ở Bước 3, kiểm tra thêm với token thật: chạy trong container rồi đếm số lần token xuất hiện trong log **ngay bên trong container**, chỉ in ra con số. Token không bao giờ bị in hay đọc ra ngoài.
- Chỉ đăng ký adapter khi `Ingestion:Waqi:Token` khác rỗng. Constructor ném lỗi nếu token rỗng (giống prototype).
- `status != "ok"` thì ném lỗi kèm `data` (ví dụ `Invalid key`).
- **WAQI CHỈ cung cấp `aqi`** (chấp nhận cả chuỗi số; `"-"` thì bỏ qua). Đây là quyết định P1 sau smoke 3a, **khác prototype**:
  - Nhiệt độ / độ ẩm / gió của trạm (`iaqi.t` / `iaqi.h` / `iaqi.w`) **không được dùng**, dù có trong response.
  - **Lý do: trạm WAQI Bangkok báo 0 °C trong khi Open-Meteo báo 27,7 °C.** Ba metric này xếp sau Open-Meteo, nên chỉ được chọn đúng lúc Open-Meteo lỗi, mà đó cũng là lúc không có gì để kiểm chứng cảm biến trạm. 0 °C lại nằm trong khoảng hợp lệ (§5.6), nên range check không chặn được.
  - Bỏ hẳn thì khi Open-Meteo lỗi, nguồn dự phòng lấp với nhãn `simulated-fallback` rõ ràng, thay vì một số đo thật nhưng hỏng mang nhãn `waqi`.
  - Code đổi gió m/s → km/h (×3,6) và test của nó đã xóa cùng, không để code chết.
- **`MaxStationDistanceKm`** (thêm sau smoke 3a): `feed/geo:` trả trạm gần nhất **còn số liệu**, có thể ở nước khác. Smoke 3a cho HCMC nhận trạm ở **Ubon Ratchathani, Thái Lan**, cách khoảng 530 km.
  - Tính khoảng cách haversine giữa `data.city.geo` (`[lat, lon]`) và tọa độ region.
  - Trạm xa hơn `Ingestion:Waqi:MaxStationDistanceKm` (mặc định **50 km**, cấu hình được), hoặc **thiếu/hỏng `city.geo`**, bị coi là lỗi nguồn. Khi đó `aqi` rơi về Open-Meteo.
  - Message lỗi (được log ở mức Warning) ghi tên trạm và khoảng cách, không có token.
  - Khi nhận trạm, log Information ghi kèm khoảng cách.
- Không lấy `iaqi.pm25` / `iaqi.no2` / …: đó là **sub-index**, không phải nồng độ µg/m³ (giống ghi chú trong prototype).
- **`MaxStationAge`** (đã xác nhận): nếu `data.time.iso` cũ hơn `Ingestion:Waqi:MaxStationAge` (mặc định `03:00:00`, cấu hình được), coi như adapter lỗi cho region đó, và `aqi` rơi về Open-Meteo. Lý do: trạm WAQI chết có thể trả dữ liệu cũ nhiều ngày, mà ở §2.4 ta gắn timestamp là thời điểm poll, nên dữ liệu cũ sẽ bị dán nhãn mới.
- **Log tên trạm** (`city.name`, `idx`, khoảng cách, `time.iso`) ở mức Information mỗi lần gọi thành công, để truy vết.
- **Hà Nội: `aqi` thường lấy từ mô hình Open-Meteo, không từ trạm WAQI. Đây là hành vi thiết kế, không phải lỗi.** Smoke 3a cho thấy trạm "Hanoi, Vietnam (Hà Nội)" có số liệu cũ khoảng 3 giờ 54 phút, vượt `MaxStationAge` = 3 giờ, nên bị loại. Thứ tự ưu tiên sau đó lấy `aqi` của Open-Meteo (`source=open-meteo`). Muốn dùng trạm Hà Nội nhiều hơn thì tăng `Ingestion:Waqi:MaxStationAge`, đánh đổi bằng việc chấp nhận số liệu cũ hơn nhưng bị gắn thời điểm poll (§2.4).

### 4.4 `SimulatedAdapter` và `EnvironmentSimulator` (port đầy đủ `simulated.js`)

- Hàm thuần `Generate(region, now, source)` sinh đủ **13 metric** theo thứ tự `METRIC_ORDER` (= thứ tự `EnviroMetrics`).
- **Tất định**: seed = `FNV-1a("{slug}:{floor(unixMs/60000)}")` → `mulberry32`. Cùng region và cùng phút thì luôn cho cùng kết quả.
- Port **bit-exact** các phép `Math.imul` và `>>>` bằng `uint`/`unchecked`. `Math.round` của JS là half-up, khác `Math.Round` mặc định của .NET (banker's), nên phải dùng `JsMath.Round`.
- Giữ nguyên các thành phần:
  - `BASE_PM25` theo slug, mặc định 20.
  - Đỉnh giờ cao điểm 8h/18h.
  - `derivePollutants`: PM10/CO/NO2/SO2 suy từ PM2.5.
  - `aqi = pm25ToAqi(pm25)`.
  - Nhiệt độ, độ ẩm, UV, O3, gió, ồn dạng hình sin theo giờ.
  - `rainfall = 0`.
  - Làm tròn `decimals + 1`.
- **Giữ quirk của prototype**: giờ địa phương luôn là **UTC+7** cho mọi region, kể cả Tokyo hay Delhi. Mục đích là giữ parity với prototype (TODO §9.3).
- Hai biến thể:
  - `SimulatedAdapter("simulated")`: đủ 13 metric.
  - `SimulatedAdapter("simulated-noise", only: {noise})`: chỉ ồn, dùng ở chế độ Live.
- **Test parity**: chạy prototype bằng Node (đã có v24, không cài gì) để sinh bộ giá trị vàng cho 5 region × 5 thời điểm, rồi so với C#. Script sinh đặt trong `.tmp/` và đã xóa; dữ liệu vàng nhúng vào `SimulatorTests`. **Kết quả: khớp tuyệt đối cả 25 ca**, nên không cần hạ xuống so khớp có sai số. Simulator chỉ là công cụ dev: nếu sau này sửa simulator làm lệch parity thì được phép đổi test sang "tất định + sai số nhỏ".

## 5. Lõi thuần: `RegionPoller` (= `Ingestor.pollRegion`)

```
PollAsync(region, now, ct):
  collected = []; statuses = []
  for adapter in adapters (theo thứ tự cấu hình):            # §5.1 cô lập lỗi
      try:
          ms = await adapter.FetchAsync(region, now, ct)      # timeout riêng từng adapter
          known = ms.Where(m => EnviroMetrics.All.Contains(m.Metric))
          collected += known.Where(m => MetricRanges.IsValid(m))       # §5.6 — TRƯỚC khi chọn nguồn
          rejected  += known.Where(m => !MetricRanges.IsValid(m))      # → log Warning (metric, nguồn, giá trị)
          statuses += ok(adapter.Name, elapsed, count hợp lệ)
      catch OperationCanceledException when ct.IsCancellationRequested: throw   # host đang dừng
      catch ex: statuses += failed(adapter.Name, elapsed, ex.Message)          # KHÔNG ném tiếp

  selected = SourcePriority.PickOnePerMetric(collected)       # §5.3

  if fallback enabled:                                        # §5.2
      missing = EnviroMetrics (thứ tự) − selected.metrics
      if missing:
          fb = EnvironmentSimulator.Generate(region, now, source: "simulated-fallback")
          selected += fb.Where(missing)
          statuses += fallback(filled: missing)

  if scenario.Region == region.Slug:                          # §5.5
      selected = selected thay/bổ sung bằng scenario.Values (source "scenario")
      statuses += scenario(...)

  return PollResult(selected theo thứ tự EnviroMetrics, statuses, rejected)
```

### 5.1 Cô lập lỗi

| Mức | Lỗi | Hành vi |
|---|---|---|
| Adapter × region | HTTP 4xx/5xx, timeout (`Ingestion:HttpTimeout`, mặc định 8 s như prototype), JSON hỏng, WAQI `status=error` | Bắt lỗi, ghi `AdapterStatus(ok=false, error)`, log Warning, rồi **các adapter khác vẫn chạy** |
| Region | Lỗi bất ngờ trong poller, hoặc publish thất bại (RabbitMQ mất kết nối) | `IngestionCycle` bắt lỗi theo từng region, log Error, **các region khác vẫn chạy**. Dữ liệu region đó mất cho chu kỳ này; chu kỳ sau thử lại |
| Chu kỳ | Bất kỳ lỗi nào lọt ra ngoài | `IngestionWorker` log Error rồi chờ tick sau. **Worker không chết** |
| Host dừng | `stoppingToken` bị hủy | `OperationCanceledException` được ném tiếp, worker thoát sạch |

**Không thêm retry/Polly**: chu kỳ poll sau chính là lần thử lại, và cũng tránh phải thêm package `Microsoft.Extensions.Http.Resilience`.

### 5.2 Fallback simulator

- Chỉ dùng ở `Live` và khi `Ingestion:FallbackEnabled = true` (mặc định `true`, giống prototype).
- Chỉ **lấp metric còn thiếu**, không bao giờ đè giá trị thật. Source là `simulated-fallback`, nên downstream phân biệt được.
- ⚠️ Rủi ro (prototype cũng có): khi Open-Meteo sập, giá trị **giả** đi vào Alert và có thể sinh alert/email giả. Source ghi rõ `simulated-fallback`. Muốn chặn hẳn thì đặt `FallbackEnabled=false`.

### 5.3 Chọn một nguồn cho mỗi metric (`SourcePriority`, chép từ `store.js`)

| Metric | Thứ tự ưu tiên (trái thắng) |
|---|---|
| `aqi` | scenario › **waqi** › open-meteo › simulated › simulated-noise › simulated-fallback |
| còn lại | scenario › **open-meteo** › simulated › simulated-noise › waqi › simulated-fallback |

Nếu một nguồn trả trùng metric, lấy giá trị đầu tiên.

### 5.4 Thứ tự adapter theo chế độ

| `Ingestion:Mode` | Adapters | Fallback |
|---|---|---|
| `Simulated` | `simulated` | không |
| `Live` | `open-meteo`, `waqi` (nếu có token), `simulated-noise` | `simulated-fallback` nếu `FallbackEnabled` |

### 5.5 `Ingestion:Scenario` (tối thiểu, cho Bước 3c)

```json
"Scenario": { "Region": "hanoi", "Values": { "aqi": 162, "humidity": 92 } }
```

- Áp **sau** khi chọn nguồn và fallback: thay giá trị cùng metric (source `scenario`). Như vậy vẫn giữ đúng một event cho mỗi metric. Giá trị cố định, không jitter.
- Áp ở **mọi** mode. Mỗi chu kỳ log Warning `SCENARIO OVERRIDE ACTIVE` để không ai quên tắt.
- Validate lúc khởi động (fail fast):
  - `Region` phải là slug có trong `RegionCatalog`.
  - Key của `Values` phải thuộc `EnviroMetrics.All`.
  - Giá trị phải hữu hạn và nằm trong khoảng hợp lệ của §5.6.
- Kỳ vọng ở Bước 3c, theo `prototype/src/alerts.js`:
  - `aqi=162` (≥151) → `AlertTriggered` `aqi-unhealthy`.
  - `aqi≥101` và `humidity≥85` → `CompositeAlertTriggered` `respiratory-risk`.

### 5.6 Khoảng hợp lệ từng metric (`MetricRanges`, thêm sau smoke 3a)

- Áp cho **mọi nguồn**, **trước** khi chọn nguồn ưu tiên.
- Giá trị ngoài khoảng (hoặc không hữu hạn) bị bỏ **như thể nguồn không có metric đó**, nên nguồn kế tiếp hoặc fallback sẽ thay thế. Mỗi giá trị bị bỏ được log Warning `Out-of-range value dropped for {region}: metric, source, value (valid min..max)`.
- Hai đầu khoảng đều tính là hợp lệ. Giá trị scenario cũng được kiểm tra theo bảng này lúc khởi động.

| Metric | Khoảng | Ghi chú kiểm tra lại |
|---|---|---|
| temperature | −60 .. 60 °C | Kỷ lục thế giới −89 / +56,7 °C; 28 region châu Á nằm gọn trong khoảng |
| humidity | 0 .. 100 % | Định nghĩa |
| aqi | 0 .. **999** | **Khác đề xuất 0..500:** thang WAQI chặn ở 999, và Delhi/Lahore có lúc vượt 500. Chặn ở 500 sẽ loại đúng những ngày nguy hiểm nhất. Open-Meteo US AQI ≤ 500 |
| pm25 | 0 .. 2.000 µg/m³ | Cháy rừng / khói cực đoan ~1.000–1.500 |
| pm10 | 0 .. 10.000 µg/m³ | Bão bụi (Bắc Kinh, Lahore) có thể lên vài nghìn |
| co | 0 .. 100.000 µg/m³ | ≈ 87 ppm; nền đô thị ~200–2.000 |
| no2 | 0 .. 2.000 µg/m³ | Cực đoan theo giờ ~400–1.000 |
| so2 | 0 .. 5.000 µg/m³ | Núi lửa / công nghiệp vài nghìn |
| o3 | 0 .. 1.000 µg/m³ | Smog cực đoan ~400–800 |
| uv | 0 .. 20 | Cực đại thực tế vùng nhiệt đới thấp ~14–16 |
| rainfall | 0 .. 500 mm | Mỗi bước đo; kỷ lục 1 giờ ~305 mm |
| wind | 0 .. 400 km/h | Kỷ lục gió giật ~408 km/h |
| noise | 0 .. 140 dB | Ngưỡng đau ~130–140 dB |

Test đảm bảo simulator (28 region × 48 thời điểm trong ngày) không bao giờ bị loại oan.

**Giá trị sai nhưng nằm trong khoảng — range check không chặn được.** Ca thật từ smoke 3a: trạm WAQI Bangkok báo **0 °C** (Open-Meteo: 27,7 °C). 0 °C nằm trong −60..60.

- **Đã xử lý bằng P1 (chủ dự án duyệt): WAQI chỉ cung cấp `aqi`** (§4.3).
- Phương án loại khi lệch nhiều so với Open-Meteo bị bác, vì đúng lúc cần chặn thì Open-Meteo đã lỗi, không còn gì để so.

| Tình huống | Kết quả | Nhờ đâu | Test |
|---|---|---|---|
| Open-Meteo sống | Nhiệt độ từ Open-Meteo, 0 °C của trạm không được publish | P1 (và ưu tiên nguồn) | `Bangkok_waqi_zero_celsius_is_not_published_while_open_meteo_is_up` |
| Open-Meteo lỗi | Nhiệt độ / độ ẩm / gió từ nguồn dự phòng (`simulated-fallback`); `aqi` vẫn từ WAQI | **P1** | `Bangkok_waqi_zero_celsius_is_never_published_temperature_comes_from_fallback_when_open_meteo_is_down` |
| Open-Meteo lỗi, WAQI báo `aqi` **ngoài khoảng** (ví dụ 1.200) | Bị bỏ, fallback lấp với `source=simulated-fallback` | Range check | `When_open_meteo_fails_an_out_of_range_waqi_aqi_is_replaced_by_the_fallback_not_published` |

**Giới hạn còn lại:** một `aqi` sai nhưng nằm trong 0..999 của một trạm WAQI gần, mới cập nhật, vẫn được ưu tiên hơn Open-Meteo. Chưa có cơ chế đối chiếu chéo cho `aqi`.

## 6. `BackgroundService` và cấu hình

`IngestionWorker`:
- Chạy **một chu kỳ ngay khi khởi động**, sau đó dùng `PeriodicTimer(PollInterval, TimeProvider)`. Timer không chồng chu kỳ: nếu một chu kỳ chạy quá interval thì tick kế tiếp chạy ngay sau đó.
- `IngestionCycle.RunOnceAsync` dùng `Parallel.ForEachAsync` qua 28 region với `MaxConcurrency` (mặc định 4).
- Mỗi chu kỳ ghi đúng 1 dòng log Information, ví dụ: `Ingestion cycle done: 28 regions, 364 published, 2 adapter failures, 13 fallback-filled, 3.1s`. Chi tiết từng region ở mức Debug.

```json
"Ingestion": {
  "Mode": "Simulated",
  "PollInterval": "00:15:00",
  "MaxConcurrency": 4,
  "HttpTimeout": "00:00:08",
  "FallbackEnabled": true,
  "OpenMeteo": {
    "WeatherUrl": "https://api.open-meteo.com/v1/forecast",
    "AirQualityUrl": "https://air-quality-api.open-meteo.com/v1/air-quality"
  },
  "Waqi": { "BaseUrl": "https://api.waqi.info", "Token": "", "MaxStationAge": "03:00:00", "MaxStationDistanceKm": 50 },
  "Scenario": { "Region": "", "Values": {} }
}
```

- Section `DataSources` cũ trong `appsettings.json` (không có code nào đọc) **bị thay** bằng section `Ingestion` ở trên.
- `docker-compose.yml` cho `ingestion-worker` thêm:
  - `Ingestion__Mode: ${INGESTION_MODE:-Simulated}`
  - `Ingestion__PollInterval: ${INGESTION_POLL_INTERVAL:-00:15:00}`
  - `Ingestion__Waqi__Token: ${WAQI_API_KEY:-}` (biến `.env` là `WAQI_API_KEY`; `Ingestion:Waqi:Token` chỉ là tên cấu hình nội bộ)
- `.env.example`:
  - Token WAQI: **`WAQI_API_KEY`** (khớp tên biến trong `.env` thật của chủ dự án). Không ai sửa `.env` thay chủ dự án.
  - Bỏ `OPEN_METEO_BASE_URL`, vì không dùng.
  - Thêm `INGESTION_MODE` và `INGESTION_POLL_INTERVAL`.
- Validator (`ValidateOnStart`):
  - `PollInterval` phải ≥ 1 phút.
  - `MaxConcurrency` nằm trong 1..28.
  - `HttpTimeout` > 0.
  - Scenario hợp lệ (§5.5).

**Ràng buộc chéo service:**
- **Quota Open-Meteo free = 10.000 request/ngày.** Mỗi chu kỳ tốn 28 × 2 = 56 request.
  - Với 15 phút: 5.376 request/ngày → an toàn.
  - Với 5 phút: 16.128 request/ngày → **vượt quota**.
  - Vì vậy ở `Live`, nếu `PollInterval < 10 phút` thì log Warning lúc khởi động.
- **`Alert:ReadingTtl` (30 phút) phải bằng khoảng 2× `PollInterval`.** Nếu tăng `PollInterval` thì phải tăng `ALERT_READING_TTL` theo, nếu không luật composite sẽ chập chờn. Điều này đã ghi trong CLAUDE.md, phần Alert.

## 7. Publish `MeasurementRecorded`

`MassTransitMeasurementSink` dùng `IPublishEndpoint`, map từ `RawMeasurement`:

| Field | Giá trị |
|---|---|
| `RegionId` | `region.Id` (Guid từ `RegionCatalog`) |
| `Metric` | hằng số `EnviroMetrics.*` |
| `Value` | giá trị đã chuẩn hóa đơn vị |
| `Unit` | `MetricUnits.Of(metric)` |
| `Source` | `open-meteo` \| `waqi` \| `simulated` \| `simulated-noise` \| `simulated-fallback` \| `scenario` |
| `Timestamp` | thời điểm poll, **UTC**, chung cho cả region (§2.4) |

- Publish lên exchange mặc định của MassTransit cho `MeasurementRecorded`. Đây là exchange mà Alert.Worker đã bind, nên **không cần cấu hình gì thêm phía Alert**.
- Thứ tự publish trong một region theo `EnviroMetrics`. Ingestion không có consumer nên không tạo queue nào.

## 8. Kế hoạch test (Bước 2) — **không gọi mạng thật, không RabbitMQ**

- **HTTP:** `StubHttpMessageHandler` tự viết, định tuyến theo host/path, trả JSON hoặc mã lỗi, và ghi lại các URL đã gọi.
- **Bus:** **MassTransit test harness** (`AddMassTransitTestHarness`, có sẵn trong package `MassTransit`). Chạy in-memory, nên không dùng chung queue với container (QUY TẮC 4).

| # | Test | Nguồn prototype |
|---|---|---|
| 1 | Open-Meteo map đủ **12 metric**, đúng giá trị | `OpenMeteoAdapter maps weather + air-quality fields` |
| 2 | Air 500 → chỉ còn metric weather; cả hai lỗi → ném, message chứa `weather` và `air` | `survives one endpoint failing, throws if both fail` |
| 3 | Open-Meteo: `current_units` sai → loại metric; `μg/m³` được chuẩn hóa thành `µg/m³` | mới |
| 4 | WAQI parse **chỉ aqi** (bỏ qua iaqi.t/h/w — P1); `status:error` → ném kèm `Invalid key`; token rỗng → ném; `aqi:"-"` → bỏ qua | `WaqiAdapter parses station data…` (đã đổi: prototype lấy cả t/h/w) |
| 5 | WAQI: trạm cũ hơn `MaxStationAge` → ném; token không xuất hiện trong message lỗi | mới |
| 6 | `pm25ToAqi` theo các breakpoint EPA (0→0, 9→50, 35.4→100, 55.5→151, 98→181) | `pm25ToAqi follows EPA breakpoints` |
| 7 | Simulator tất định, đủ 13 metric đúng thứ tự, \|aqi − pm25ToAqi(pm25)\| ≤ 1 | `simulator is deterministic…` |
| 8 | Simulator **parity** với giá trị vàng sinh từ prototype JS | mới |
| 9 | Poller: adapter hỏng → status lỗi `network down`, fallback lấp đủ 13 metric, tất cả có source `simulated-fallback` | `ingestor isolates a failing adapter…` |
| 10 | Poller: một adapter hỏng, adapter khác vẫn cho dữ liệu; fallback chỉ lấp phần thiếu | mới |
| 11 | Ưu tiên nguồn: WAQI thắng `aqi`, Open-Meteo thắng `temperature` | `store prefers WAQI for AQI…` |
| 12 | Scenario ghi đè aqi/humidity với source `scenario`, region khác không bị ảnh hưởng; validator từ chối slug hoặc metric lạ | mới |
| 13 | `MetricUnits` phủ đủ `EnviroMetrics.All` | mới |
| 14 | Harness: một cycle → **28 × 13 = 364** `MeasurementRecorded`, mỗi (region, metric) đúng một event, có Unit/Source/Timestamp đúng | mới |
| 15 | Cycle: một region ném lỗi, 27 region còn lại vẫn publish | mới |

**Kết quả thực tế (Bước 2 + bổ sung sau smoke 3a):** `EnviroWatch.Ingestion.Worker.Tests` có **106 test pass** (sau P1: bỏ test làm tròn gió WAQI):

| File test | Số test |
|---|---|
| `RegionCatalogTests` | 10 |
| `OpenMeteoAdapterTests` | 6 |
| `WaqiAdapterTests` | 13 (chỉ aqi; gồm khoảng cách trạm: HCMC↔Ubon Ratchathani bị loại, trạm 10 km được nhận, thiếu geo bị loại ×3) |
| `SimulatorTests` | 34 (gồm 25 ca parity với prototype JS và 5 ca làm tròn kiểu JS) |
| `RegionPollerTests` | 6 |
| `ScenarioAndOptionsTests` | 5 |
| `MetricRangeTests` | 25 (khoảng hợp lệ; ca Bangkok 0 °C với WaqiAdapter thật, Open-Meteo sống và lỗi) |
| `IngestionCycleHarnessTests` | 3 |
| `TokenLeakTests` | 3 |
| `SmokeTests` | 1 |

Không test nào gọi mạng thật hay chạm RabbitMQ.

## 9. Ghi chú, để ngỏ

1. **Bước 3a, smoke test API thật:** thêm chế độ CLI `dotnet run --project … -- --smoke hanoi`.
   - Chạy adapter Live **một lần** cho 1 region, **không kết nối RabbitMQ**.
   - In ra metric đã parse, nguồn, đơn vị thô từ `current_units`, và metric thiếu so với 12 (Open-Meteo) / 4 (WAQI).
   - Không đặt trong `dotnet test`, để test mặc định không bao giờ gọi mạng.
   - WAQI chỉ chạy khi có `WAQI_API_KEY`.
2. **Mất "alternatives":** dashboard prototype hiển thị "nguồn khác" cho cùng metric. Muốn giữ tính năng này thì phải publish mọi nguồn, đồng thời Alert phải chọn nguồn. Đó là thay đổi lớn hơn, để Phase 2.
3. **Simulator luôn dùng UTC+7** (quirk của prototype, giữ để parity). Về sau có thể tính giờ địa phương từ kinh độ.
4. **Không port `backfill` 24h:** nếu publish 24h lịch sử thì Alert sẽ đánh giá lại dữ liệu cũ. Nếu dashboard cần lịch sử giả thì Environmental tự seed.
5. **Bước 3c:** override scenario bằng file compose tạm `.tmp/compose.scenario.yml` (`docker compose -f docker-compose.yml -f .tmp/compose.scenario.yml up -d --build --no-deps ingestion-worker`), rồi xóa sau khi xong. Như vậy không sửa `docker-compose.yml` cho mục đích demo.
6. **Dockerfile của Ingestion** đang có thay đổi **chưa commit** (`runtime:10.0` → `aspnet:10.0`, không phải do tôi). Bước 3b cần thay đổi này vì `Common` có FrameworkReference ASP.NET Core.

## 10. Quyết định đã chốt (chủ dự án xác nhận)

1. `Timestamp` = thời điểm poll. **Hạn chế đã biết:** giờ đo thật của nguồn không được truyền đi; chỉ được log để truy vết (§2.4).
2. Mỗi metric chỉ publish **một** nguồn: nguồn ưu tiên cao nhất **đã thành công** trong chu kỳ. `Source` luôn là nguồn thật. Bỏ "alternatives" của prototype (§5.3).
3. Unit của `aqi` / `uv` là chuỗi rỗng `""`, **không phải null**.
4. `Ingestion:Mode` mặc định là `Simulated`. Bật Live bằng `INGESTION_MODE=Live` (đã ghi trong `.env.example`).
5. Kiểm tra `current_units` (đơn vị lệch → bỏ metric, log Warning, để fallback lấp, không tự quy đổi). `Ingestion:Waqi:MaxStationAge` mặc định 3 giờ, cấu hình được. Log tên trạm WAQI.
6. Tên biến `.env` của token WAQI là **`WAQI_API_KEY`** (giữ theo `.env` thật; compose ánh xạ sang `Ingestion__Waqi__Token`). `.env.example` dùng cùng tên. **Tuyệt đối không đọc, in hay copy nội dung `.env`**; chỉ được kiểm tra có/không.
7. Smoke test là CLI `--smoke <slug>`: chỉ in kết quả, không publish, không kết nối RabbitMQ.
8. Token WAQI không bao giờ xuất hiện trong log, output test, doc hay commit (§4.3, 4 lớp bảo vệ + `TokenLeakTests`).
9. (Sau smoke 3a) Trạm WAQI phải cách region ≤ `Ingestion:Waqi:MaxStationDistanceKm` (mặc định 50 km) và có `city.geo`. Mọi nguồn qua khoảng hợp lệ `MetricRanges` trước khi chọn nguồn (§5.6).
10. (P1) **WAQI chỉ cung cấp `aqi`**; nhiệt độ / độ ẩm / gió của trạm bị bỏ (lý do: Bangkok báo 0 °C, §4.3).
