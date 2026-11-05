# EnviroWatch — Developer Guide (CLAUDE.md)

Môn: AMD201 — University of Greenwich. Nền tảng giám sát môi trường (air quality,
weather, UV, noise) theo kiến trúc microservices.

## Stack

- **.NET 10** (ASP.NET Core, EF Core 10). Yêu cầu gốc của đề bài là .NET 8; môi
  trường phát triển chỉ có .NET 10 SDK nên toàn bộ solution target `net10.0`.
  Mọi API/package dùng ở đây (ASP.NET Core, EF Core, MassTransit 8, YARP 2,
  Serilog, Npgsql) tương thích với cả 8.0 và 10.0 — chuyển về `net8.0` sau này
  chỉ cần cài .NET 8 SDK + đổi `TargetFramework` trong `Directory.Build.props`
  và các base image Docker về `mcr.microsoft.com/dotnet/aspnet:8.0`.
- **Messaging:** MassTransit 8 + RabbitMQ (image `rabbitmq:3.13-management-alpine`)
- **API Gateway:** YARP (Yarp.ReverseProxy 2.3)
- **Database:** 1 container PostgreSQL (image `postgres:16-alpine`) với 4 database
  độc lập (`identity_db`, `environmental_db`, `alert_db`, `notification_db`), tạo
  bằng init script `scripts/init-db/init-multiple-dbs.sh`.
- **Logging:** Serilog (console sink, enrich MachineName + Service name)
- **Email dev:** MailHog
- **Test:** xUnit + Testcontainers (PostgreSql, RabbitMq)
- **Deployment:** Docker Compose

## Môi trường (kiểm tra ngày 2026-11-04)

> **Thành viên khác phải cài đúng .NET SDK ghi ở đây.** `global.json` ghim
> `10.0.403`; nếu máy không có bản SDK này (hoặc mới hơn) thì `dotnet restore` /
> `dotnet build` **sẽ fail ngay** với lỗi *"The SDK 'x' specified could not be
> found"* / SDK resolver. Tải .NET 10 SDK tại
> <https://dotnet.microsoft.com/download/dotnet/10.0>. Không nâng/hạ SDK riêng
> trên máy mình rồi sửa `global.json` — bàn với cả nhóm trước.

### SDK & runtime trên máy dev hiện tại

| Hạng mục                     | Giá trị                                      |
|------------------------------|----------------------------------------------|
| `dotnet --version`           | **10.0.403**                                 |
| SDK đã cài                   | 10.0.203, 10.0.403                           |
| Runtime `Microsoft.NETCore.App`     | 10.0.7, 10.0.14                       |
| Runtime `Microsoft.AspNetCore.App`  | 10.0.7, 10.0.14                       |
| **Không có .NET 8 SDK/runtime** | nên chưa thể target `net8.0` (xem mục Stack) |

`global.json` ở gốc repo — **đã có**, không cần tạo thêm:

```json
{
  "sdk": {
    "rollForward": "latestMajor",
    "version": "10.0.403"
  }
}
```

Lưu ý: `rollForward: latestMajor` nghĩa là máy chỉ có SDK **mới hơn** (kể cả major
khác, ví dụ .NET 11) vẫn build được; ngược lại máy có SDK **cũ hơn** 10.0.403 thì
fail. Muốn ghim chặt theo đúng feature band thì đổi sang `latestFeature`.

### TargetFramework

**Tất cả 14 project đều `net10.0`.** Giá trị này đến từ `Directory.Build.props`
ở gốc repo (cùng với `Nullable=enable`, `ImplicitUsings=enable`,
`TreatWarningsAsErrors=false`). 5 project test khai báo lại `net10.0` trong
`<PropertyGroup>` của chính nó (trùng giá trị, dư nhưng vô hại — do template
`dotnet new xunit` sinh ra):

| Project | TargetFramework | Nguồn |
|---|---|---|
| `EnviroWatch.Common` | net10.0 | Directory.Build.props |
| `EnviroWatch.Contracts` | net10.0 | Directory.Build.props |
| `EnviroWatch.Gateway` | net10.0 | Directory.Build.props |
| `EnviroWatch.Identity.Api` | net10.0 | Directory.Build.props |
| `EnviroWatch.Identity.Api.Tests` | net10.0 | khai báo trong csproj |
| `EnviroWatch.Ingestion.Worker` | net10.0 | Directory.Build.props |
| `EnviroWatch.Ingestion.Worker.Tests` | net10.0 | khai báo trong csproj |
| `EnviroWatch.Environmental.Api` | net10.0 | Directory.Build.props |
| `EnviroWatch.Environmental.Api.Tests` | net10.0 | khai báo trong csproj |
| `EnviroWatch.Alert.Worker` | net10.0 | Directory.Build.props |
| `EnviroWatch.Alert.Worker.Tests` | net10.0 | khai báo trong csproj |
| `EnviroWatch.Notification.Worker` | net10.0 | Directory.Build.props |
| `EnviroWatch.Notification.Worker.Tests` | net10.0 | khai báo trong csproj |
| `EnviroWatch.IntegrationTests` | net10.0 | Directory.Build.props |

### Phiên bản package chính

Chưa dùng Central Package Management (`Directory.Packages.props`), nên version
được khai báo lặp ở từng csproj. **Khi nâng version phải sửa tất cả các chỗ** —
hiện các con số dưới đây đang đồng nhất, giữ nguyên như vậy.

| Package | Version | Project dùng |
|---|---|---|
| `MassTransit` | **8.3.4** | Identity.Api, Environmental.Api, Ingestion.Worker, Alert.Worker, Notification.Worker |
| `MassTransit.RabbitMQ` | **8.3.4** | 5 project như trên |
| `Microsoft.EntityFrameworkCore` | **10.0.0** | Identity.Api, Environmental.Api, Alert.Worker, Notification.Worker |
| `Microsoft.EntityFrameworkCore.Design` | **10.0.0** | Identity.Api, Environmental.Api (Alert.Worker **chưa có** — xem TODO migrations) |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | **10.0.0** | Identity.Api, Environmental.Api, Alert.Worker, Notification.Worker |
| `Serilog.AspNetCore` | **9.0.0** | Common |
| `Serilog.Extensions.Hosting` | **9.0.0** | Ingestion.Worker, Alert.Worker, Notification.Worker |
| `Serilog.Settings.Configuration` | **9.0.0** | Common + 3 worker |
| `Serilog.Sinks.Console` | **6.0.0** | Common + 3 worker |
| `Serilog.Enrichers.Environment` | **3.0.1** | Common |
| `Yarp.ReverseProxy` | **2.3.0** | Gateway |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | **10.0.0** | Gateway, Identity.Api |
| `Microsoft.Extensions.Hosting` | **10.0.0** | 3 worker |
| `Microsoft.Extensions.Http` | **10.0.0** | Ingestion.Worker |
| `BCrypt.Net-Next` | **4.0.3** | Identity.Api |
| `MailKit` | **4.18.2** | Notification.Worker (kéo MimeKit 4.18.2, System.Security.Cryptography.Pkcs 10.0.13; nâng từ 4.8.0 ngày 2026-11-05 vì GHSA-9j88 / GHSA-g7hc) |
| `xunit` | **2.9.3** | cả 6 project test |
| `xunit.runner.visualstudio` | **3.1.4** | cả 6 project test |
| `Microsoft.NET.Test.Sdk` | **17.14.1** | cả 6 project test |
| `coverlet.collector` | **6.0.4** | cả 6 project test |
| `Testcontainers.PostgreSql` | **4.0.0** | IntegrationTests |
| `Testcontainers.RabbitMq` | **4.0.0** | IntegrationTests |

### Docker base image

Mọi Dockerfile dùng **2 stage** với cùng một cặp tag — build bằng SDK, chạy bằng
ASP.NET runtime:

| Stage | Image |
|---|---|
| `build` | `mcr.microsoft.com/dotnet/sdk:10.0` |
| `runtime` | `mcr.microsoft.com/dotnet/aspnet:10.0` |

Áp dụng cho cả 6 Dockerfile: Gateway, Identity.Api, Environmental.Api,
Ingestion.Worker, Alert.Worker, Notification.Worker.

**Vì sao 3 worker cũng dùng `aspnet:10.0` chứ không phải `runtime:10.0`:**
`EnviroWatch.Common` có `<FrameworkReference Include="Microsoft.AspNetCore.App" />`,
mà cả 3 worker đều reference Common → container nền `runtime:10.0` thiếu shared
framework ASP.NET Core và app chết lúc startup. **Đừng đổi lại thành `runtime:10.0`**
khi nào worker còn phụ thuộc Common.

Image hạ tầng (xem `docker-compose.yml`): `postgres:16-alpine`,
`rabbitmq:3.13-management-alpine`, MailHog.

## Cấu trúc thư mục

```
EnviroWatch.sln
Directory.Build.props            # TargetFramework, Nullable, ImplicitUsings
global.json                      # SDK pin
docker-compose.yml
.env.example
scripts/init-db/init-multiple-dbs.sh   # tạo 4 database khi Postgres khởi động lần đầu
.github/workflows/ci.yml
docs/
tools/
  publish-event.mjs              # publish thủ công event (RabbitMQ Management API + envelope MassTransit)
src/
  BuildingBlocks/
    EnviroWatch.Contracts/       # 3 event records + EnviroMetrics + RegionCatalog
    EnviroWatch.Common/          # Serilog, health check, exception middleware
  Gateway/
    EnviroWatch.Gateway/         # YARP, port 5000
  Services/
    Identity/
      EnviroWatch.Identity.Api/           # port 5001
      EnviroWatch.Identity.Api.Tests/
    Ingestion/
      EnviroWatch.Ingestion.Worker/       # worker, không HTTP
      EnviroWatch.Ingestion.Worker.Tests/
    Environmental/
      EnviroWatch.Environmental.Api/      # port 5002
      EnviroWatch.Environmental.Api.Tests/
    Alert/
      EnviroWatch.Alert.Worker/           # worker
      EnviroWatch.Alert.Worker.Tests/
    Notification/
      EnviroWatch.Notification.Worker/    # worker
      EnviroWatch.Notification.Worker.Tests/
tests/
  EnviroWatch.IntegrationTests/  # contract shape + đối chiếu chéo bảng luật Alert↔Notification + bảng của tools/
```

## Port map (dev — host → container)

| Dịch vụ              | Host  | Container | Ghi chú                             |
|----------------------|-------|-----------|-------------------------------------|
| Gateway (YARP)       | 5000  | 8080      | cổng vào duy nhất ra ngoài          |
| Identity.Api         | 5001  | 8080      | JWT, API key, subscription          |
| Environmental.Api    | 5002  | 8080      | time-series readings                |
| Ingestion.Worker     | —     | —         | poll external sources, publish      |
| Alert.Worker         | —     | —         | consume → đánh giá → publish        |
| Notification.Worker  | —     | —         | consume alert → gửi email + lưu     |
| Postgres             | 5432  | 5432      | 4 database trong 1 container        |
| RabbitMQ AMQP        | 5672  | 5672      |                                     |
| RabbitMQ Mgmt UI     | 15672 | 15672     | user/pass mặc định `guest`/`guest`  |
| MailHog SMTP         | 1025  | 1025      |                                     |
| MailHog UI           | 8025  | 8025      |                                     |

Mọi host port có thể override qua `.env` (xem `.env.example`).

## Quyết định kiến trúc đã chốt

1. **1 Postgres container, 4 database** — rẻ hơn, dễ quản lý trong dev. Vẫn đảm
   bảo mỗi service có DB riêng về mặt schema isolation. Production có thể split
   sau mà không đổi code (chỉ đổi connection string).
2. **Workers không expose HTTP** — chúng chỉ cần kết nối RabbitMQ qua MassTransit.
   Health check được bỏ qua ở lớp HTTP; thay vào đó container sẽ crash + restart
   nếu bus không kết nối được.
3. **MassTransit transport là RabbitMQ** (không in-memory). Ngay cả trong dev,
   messaging phải đi qua broker thật để test đúng behavior.
4. **Database bootstrap** — Phase 0 dùng `EnsureCreatedAsync`: mỗi service chỉ tạo một
   bảng `SchemaMarker` giữ chỗ để chứng minh kết nối Postgres chạy.
   **Cảnh báo:** `EnsureCreatedAsync()` **không làm gì** nếu database đã có bảng, nên khi
   thêm bảng mới ở Phase 1+ nó sẽ **không** tạo — đã gặp đúng lỗi này với `alert_db` (đã có
   `SchemaMarkers` từ Phase 0). Alert Service vì vậy dùng `AlertDbBootstrapper` chạy
   `CREATE TABLE IF NOT EXISTS` (idempotent) lúc startup; các service khác nên làm tương tự
   khi thêm bảng. Về sau chuyển hẳn sang EF Core migrations (xem mục Alert Service bên dưới).
5. **Serilog console-only** — logs chảy ra stdout, Docker thu, dễ xem bằng
   `docker compose logs -f <service>`. Chưa cần sink file/Elasticsearch.
6. **Event contract chốt sẵn trong `EnviroWatch.Contracts`** — mọi service phụ
   thuộc project này. Thay đổi contract → đổi ở một nơi, mọi service rebuild.
7. **13 metric** nằm trong `EnviroMetrics` (static class). Service nào cần
   validate metric đều import từ đây — không duplicate string literal.

## Event contract

Namespace: `EnviroWatch.Contracts.Events`

```csharp
public record MeasurementRecorded(
    Guid RegionId, string Metric, double Value, string Unit,
    string Source, DateTimeOffset Timestamp);

public record AlertTriggered(
    Guid RegionId, Guid RuleId, string Severity,
    string Metric, double Value, double Threshold,
    DateTimeOffset Timestamp);

public record CompositeAlertTriggered(
    Guid RegionId, Guid RuleId, string Severity,
    IReadOnlyList<CompositeAlertCondition> Conditions,
    string Advice, DateTimeOffset Timestamp);
```

## RegionCatalog (danh mục region dùng chung)

`EnviroWatch.Contracts/Regions/` — namespace `EnviroWatch.Contracts.Regions`: record `Region`
(`Id`, `Slug`, `Name`, `Country`, `Latitude`, `Longitude`) + static class `RegionCatalog`
(`All`, `FindById`, `FindBySlug`, `GetById`). 28 thành phố port từ `prototype/src/regions.js`.
Dữ liệu bất biến (record init-only, `ReadOnlyCollection`, `FrozenDictionary`); Contracts vẫn
**không phụ thuộc package nào**. Đặt ở Contracts chứ không ở Common vì Common là hạ tầng
(Serilog, health check, ASP.NET Core) — không bắt mọi service kéo theo chỉ để lấy `RegionId`.

- ⚠️ **Thêm hoặc sửa region là thay đổi Contracts — phải báo cả nhóm trước khi sửa.**
  Guid đã nằm trong dữ liệu của Alert / Environmental / Notification / Identity.
- **Quy tắc Guid (đông cứng):** `b0000001-0000-4000-8000-0000000000NN`, NN là số thứ tự
  **thập phân** viết thẳng (region 28 → `...000000000028`, **không** đổi sang hex), theo
  thứ tự trong `prototype/src/regions.js`. **Không bao giờ đánh số lại, không bao giờ dùng
  lại số đã cấp** (kể cả khi bỏ region). Region mới luôn lấy số kế tiếp: **29, 30, ...**
- **Slug cũng đông cứng** — dashboard/map dùng slug trên URL (`?region=hcmc`). Tra slug
  phân biệt hoa/thường.
- Test bảo vệ: `RegionCatalogTests` (10 test: số lượng, Id/slug không trùng, bảng Guid đông
  cứng, danh sách slug đông cứng, sơ đồ đánh số thập phân tăng dần, Name/Country không rỗng,
  tọa độ hợp lệ, chỉ đọc). Hiện đặt trong `EnviroWatch.Ingestion.Worker.Tests`.
  **TODO:** chuyển sang project `EnviroWatch.Contracts.Tests` nếu nhóm đồng ý.
- **TODO (dài hạn):** proposal có chức năng admin quản lý region → nguồn dữ liệu gốc sẽ là
  DB (seed từ catalog này), **Guid giữ nguyên**.

## Quy ước đặt tên

- Namespace: `EnviroWatch.<BoundedContext>.<Layer>` — ví dụ `EnviroWatch.Identity.Api.Data`
- Project: cùng với namespace
- csproj: trùng tên project
- Dockerfile: luôn ở thư mục service, context build là **repo root**
- File: `PascalCase.cs`, một class/record một file
- Branch (sau này): `feature/<ticket>-<slug>`, `fix/<slug>`

## Chạy local

```bash
cp .env.example .env            # chỉnh lại nếu cần
docker compose up -d --build
curl http://localhost:5000/health
curl http://localhost:5001/health
curl http://localhost:5002/health
```

RabbitMQ UI: http://localhost:15672 (guest/guest)
MailHog UI: http://localhost:8025

## Build & test không qua Docker

```bash
dotnet restore
dotnet build
dotnet test
```

## Alert Service (Phase 1 — đã xong)

Thiết kế đầy đủ: `docs/alert-service-design.md`. Nguồn tham chiếu logic: `prototype/src/alerts.js`.

- **Project test đúng tên là `EnviroWatch.Alert.Worker.Tests`** (không phải
  `EnviroWatch.Alert.Tests`). 68 test: 55 unit thuần + 5 qua RabbitMQ thật + 8 trên Postgres thật.
- **Cấu trúc:** `Domain/` là logic thuần (không RabbitMQ, không EF Core) — 11 luật
  (7 đơn + 4 composite), `AlertEvaluator`, `AlertStateTracker`. `Data/` là EF Core,
  `Messaging/` là MassTransit. Guid của luật nằm **một chỗ duy nhất**: `Domain/AlertRuleIds.cs`
  (bảng đông cứng, có test chống đổi giá trị).
- **`Alert:ReadingTtl` — mặc định `00:30:00`**, cấu hình qua `appsettings.json` hoặc biến môi
  trường `Alert__ReadingTtl` (`ALERT_READING_TTL` trong `.env`). Số đo cũ hơn mốc này bị loại
  khỏi snapshot nên không ghép được vào luật composite. Chọn 30 phút = 2× chu kỳ polling dự
  kiến của Ingestion (15 phút); nếu TTL bằng đúng chu kỳ thì luật composite sẽ chập chờn.
- **`AlertDbBootstrapper`** tạo 3 bảng `active_alerts` / `alert_events` / `region_readings`
  bằng `CREATE TABLE IF NOT EXISTS` lúc startup. Chống báo trùng dựa vào
  `UNIQUE(region_id, rule_code)` của `active_alerts`, nên trạng thái sống qua restart container.
  **TODO Phase 2:** chuyển sang EF Core migrations — cần package
  `Microsoft.EntityFrameworkCore.Design` và tool `dotnet-ef` cài dạng **local tool trong thư mục
  dự án** (`dotnet new tool-manifest`), **không** cài global; phải hỏi chủ dự án trước khi cài.
- **Resolve chưa có event trên bus:** contract không có `AlertResolved`, nên khi alert hết điều
  kiện service chỉ ghi `alert_events(type='resolved')` + log. Muốn Notification gửi mail "đã hết
  cảnh báo" thì phải thêm record vào `EnviroWatch.Contracts` — xem §9.1 của design doc.
- **Chạy integration test:** cần `postgres` + `rabbitmq` đang chạy (`docker compose up -d postgres rabbitmq`).
  **Không cần dừng alert-worker** — test được cô lập hoàn toàn khỏi service đang chạy (QUY TẮC 4):
  - Postgres: `PostgresTestDatabase` tạo database riêng `alert_test_<guid>` mỗi lần chạy (kèm bảng
    `"SchemaMarkers"` để tái hiện tình huống Phase 0), `DROP ... WITH (FORCE)` khi xong. Không bao giờ
    dùng `alert_db`.
  - RabbitMQ: `RabbitMqTestVirtualHost` tạo vhost riêng `envirowatch-test-<guid>` qua Management API
    (cổng 15672) và xóa khi xong, nên exchange `MeasurementRecorded`/`AlertTriggered` của test không
    trùng với vhost `/` của alert-worker.
  - Đã kiểm chứng: 68/68 cả khi alert-worker đang chạy lẫn đang dừng; `alert_db` không đổi, không còn
    database/vhost/queue test nào sau khi chạy.
- **Đã chạy end-to-end với Ingestion thật** (Bước 3c, 2026-11-04): Hà Nội aqi=162 + humidity=92 →
  `AlertTriggered` aqi-unhealthy 1 lần + `CompositeAlertTriggered` respiratory-risk 1 lần; publish lại
  3 lần → không phát sinh event mới; hạ về bình thường → 2 dòng `resolved`, không có event nào ra bus.

## Ingestion Service (Phase 1 — đã xong)

Thiết kế + mọi quyết định đã chốt: `docs/ingestion-service-design.md` (§10). Nguồn tham chiếu:
`prototype/src/adapters/*`, `ingestor.js`, `metrics.js`, `store.js`.

- **Project test: `EnviroWatch.Ingestion.Worker.Tests`** — 106 test, **không gọi mạng thật, không
  chạm RabbitMQ** (HTTP qua `StubHttpMessageHandler`, bus qua MassTransit test harness in-memory).
  Gồm cả `RegionCatalogTests` (bảo vệ Contracts) và 25 ca parity simulator khớp tuyệt đối prototype JS.
- **Cấu trúc:** `Domain/` thuần (`RegionPoller`, `SourcePriority`, `MetricUnits`, `MetricRanges`,
  `Simulation/`), `Adapters/` (Open-Meteo, WAQI, Simulated), `Messaging/` (MassTransit sink),
  `Hosting/` (`IngestionWorker` BackgroundService, `IngestionCycle`, `SmokeRunner`).
- **Hành vi chính:** mỗi `Ingestion:PollInterval` (mặc định 15 phút) poll 28 region, mỗi metric
  mỗi region publish **một** `MeasurementRecorded` (tối đa 364/chu kỳ). `Timestamp` = thời điểm
  poll (giờ quan trắc của nguồn chỉ được log — hạn chế đã biết). Mỗi metric lấy nguồn ưu tiên cao
  nhất ĐÃ THÀNH CÔNG; `Source` luôn là nguồn thật. Lỗi một adapter / một region không chặn phần
  còn lại. Unit của `aqi`/`uv` là `""`.
- **Nguồn dữ liệu (chế độ Live):** Open-Meteo (12 metric) + WAQI + `simulated-noise`; metric thiếu
  thì fallback simulator (nhãn `simulated-fallback`).
  - **WAQI CHỈ cung cấp `aqi`** (trạm Bangkok từng báo 0 °C) và chỉ khi trạm cách region
    ≤ `Ingestion:Waqi:MaxStationDistanceKm` (50 km, có `city.geo`) và mới hơn
    `Ingestion:Waqi:MaxStationAge` (3 giờ). HCMC từng nhận trạm ở Thái Lan (~528 km) → nay bị loại.
    Hà Nội thường lấy `aqi` từ Open-Meteo vì trạm quá 3 giờ — hành vi thiết kế, không phải lỗi.
  - Mọi nguồn qua khoảng hợp lệ `MetricRanges` (bảng ở design doc §5.6) **trước** khi chọn nguồn.
- **Cấu hình (`.env` → compose → `Ingestion__*`):**

  | `.env` | Mặc định | Ánh xạ |
  |---|---|---|
  | `INGESTION_MODE` | `Simulated` | `Ingestion__Mode` (`Simulated` \| `Live`) |
  | `INGESTION_POLL_INTERVAL` | `00:15:00` | `Ingestion__PollInterval` — giữ ≈ ½ `ALERT_READING_TTL` |
  | **`WAQI_API_KEY`** | rỗng (bỏ qua WAQI) | `Ingestion__Waqi__Token` (tên nội bộ; **tên biến `.env` là `WAQI_API_KEY`**) |

  Live + `PollInterval` < 10 phút có thể vượt quota Open-Meteo free (10.000 request/ngày).
  `Ingestion:Scenario` (Region + Values) ghi đè giá trị cố định cho một region — chỉ để demo/test.
- ⚠️ **`.env` là bí mật: KHÔNG đọc, in hay copy nội dung.** Chỉ được kiểm tra có/không (set/not-set).
  Token WAQI đi trên query string; có 4 lớp chặn rò rỉ (HttpClient `waqi` dùng `RemoveAllLoggers()`,
  `System.Net.Http.HttpClient`=Warning, `Redact()` mọi message lỗi, log chỉ ghi `configured`) và
  `TokenLeakTests` (đỏ nếu gỡ `RemoveAllLoggers()`).
- **Smoke test API thật** (không RabbitMQ, không publish; compose tự đưa `WAQI_API_KEY` vào container):
  `docker compose run --rm --no-deps ingestion-worker --smoke <slug>`. Muốn kiểm tra token không rò
  thì đếm **bên trong container** và chỉ in con số.

## Notification Service (Phase 1 — đã xong)

Thiết kế + quyết định đã chốt: `docs/notification-service-design.md` (§13).

- **Project test: `EnviroWatch.Notification.Worker.Tests`** — 113 test (SMTP giả `RecordingEmailSender`, MassTransit
  test harness in-memory, 15 test trên Postgres thật). Cần `docker compose up -d postgres`; database riêng
  `notification_test_<guid>` (DROP khi xong), **không** chạm `notification_db`, RabbitMQ hay MailHog.
- **Cấu trúc:** `Domain/` thuần (`AlertNoticeFactory` whitelist, `AlertKey`, `RecipientSelector`, `NotificationPlanner`,
  `EmailRenderer`, `DeliveryDispatcher`, `AlertNotificationService`, `RetrySweepRunner`, `InMemory/`), `Data/` (Npgsql trực
  tiếp + `NotificationDbBootstrapper`, `SubscriptionSeeder`), `Email/` (MailKit), `Messaging/` (queue `notification-alerts`),
  `Hosting/` (`RetrySweeperService`).
- **Người nhận:** bảng `subscriptions` cục bộ (read model). Phase 1 seed 3 người demo **chỉ `@envirowatch.local`** từ
  `Notification:Seed` (Alice: Hà Nội warning; Bao: Hà Nội critical; Chi: HCMC). Phase 2: tắt seed, thêm consumer event của
  Identity — consumer cảnh báo không đổi.
- **Bảng luật đông cứng `Domain/AlertRuleDisplay.cs`** là bản sao của Alert (contract không có tên luật / advice luật đơn /
  comparator). ⚠️ **Đổi luật bên Alert thì phải đổi ở đây** — `AlertRuleTableCrossCheckTests` (IntegrationTests) đỏ nếu lệch.
- **Chống trùng:** khóa = `(RuleId, RegionId, Timestamp)` (Alert gán `Timestamp = Since` của đợt), cắt micro giây;
  `UNIQUE` + `ON CONFLICT DO NOTHING`. Mỗi delivery được **claim nguyên tử** (`UPDATE … RETURNING`, sweeper
  `FOR UPDATE SKIP LOCKED`) nên retry MassTransit và sweeper không bao giờ cùng gửi một mail.
- **Retry:** MassTransit 5 lần (5s/15s/30s/60s/120s) → `notification-alerts_error`; `RetrySweeper` (mặc định 5 phút) gửi lại
  `failed`; tổng tối đa `Notification:Delivery:MaxAttempts` = 10, quá `MaxAge` 6 giờ → `abandoned`. Lỗi SMTP 5xx người
  nhận → `rejected`, không thử lại. Một người lỗi không chặn người khác.
- **Rate limit:** cooldown 60 phút theo (người nhận, luật, vùng) → delivery `suppressed` + lý do trong `detail`; thông báo
  in-app vẫn tạo. **Không có mail "đã hết cảnh báo"** (contract không có `AlertResolved`).
- **Email:** tiếng Anh, text + HTML (HtmlEncode), giờ UTC; `MimeMessageFactory` chặn địa chỉ người nhận không an toàn
  (giữ cả sau khi nâng MailKit). Log chỉ có email đã che (`a***@domain`).
- **Cấu hình (`.env` → compose):** `NOTIFICATION_EMAIL_COOLDOWN` (01:00:00), `NOTIFICATION_RETRY_SWEEP_INTERVAL` (00:05:00),
  `NOTIFICATION_SEED_ENABLED` (true). Muốn đổi tạm khi test thì đặt biến môi trường của shell, không sửa `.env`.
- **Publish thủ công:** `node tools/publish-event.mjs <alert|composite|measurement> …` (xem đầu file; `--repeat`, `--dry-run`).
- **Đã chạy end-to-end** (Bước 3a–3c, 2026-11-05): mail đúng nội dung; publish trùng 4 lần → 1 mail; cùng luật trong 60 phút →
  `suppressed`; tắt MailHog → 6 lần thử → `_error` → bật lại → sweeper gửi đúng 1 lần (`sent/7`); MeasurementRecorded Hà Nội
  aqi=162 + humidity=92 → Alert raise 2 → Alice 2 mail, Bao/Chi 0; publish lại ×3 → không gì mới; hạ về bình thường →
  2 `resolved`, 0 mail, 0 event trên bus.
- **Lưu ý MailHog:** lưu mail trong bộ nhớ — dừng container là mất mail.
- **TODO (chore(deps) sau):** `System.Security.Cryptography.Pkcs` 9.0.0 (Environmental.Api, Identity.Api, qua
  `Microsoft.EntityFrameworkCore.Design`) và `SSH.NET` 2023.0.0 (IntegrationTests, qua Testcontainers 4.0.0) còn cảnh báo.

## Lưu ý khi build Docker

Repo có `.dockerignore` loại `**/bin/` và `**/obj/`. **Đừng xóa nó.** Các Dockerfile dùng
`COPY src/... src/...` rồi `dotnet publish --no-restore`; nếu `obj/` của host bị copy vào
container thì `project.assets.json` (đường dẫn Windows) ghi đè bản restore trong container và
build chết với `NETSDK1064: Package ... was not found`.

## Giai đoạn kế tiếp

- ~~Alert: luật đơn + composite, publish 2 event tương ứng.~~ **đã xong (Phase 1)**
- Identity: đăng ký / đăng nhập, JWT, API key, subscription, ngưỡng.
- ~~Ingestion: Open-Meteo + WAQI client + simulated fallback.~~ **đã xong (Phase 1)** — đang
  publish `MeasurementRecorded` và Alert Worker đã nhận/xử lý end-to-end.
- Environmental: lưu time-series + GET current/historical.
- ~~Notification: template email, MailKit → MailHog, lưu lịch sử. Consume `AlertTriggered` +
  `CompositeAlertTriggered`.~~ **đã xong (Phase 1)** — Phase 2: nguồn subscription từ Identity, API đọc `notifications`
  cho Vue, (nếu thêm `AlertResolved` vào Contracts) mail hết cảnh báo.
- Gateway: JWT validation + rate limit middleware.
- Frontend Vue 3 + Vite.
