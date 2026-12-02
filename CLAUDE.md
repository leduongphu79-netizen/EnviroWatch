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
- **Frontend:** Vue 3 + vue-router 4 + Vite, TypeScript 6 strict, Leaflet, uPlot; test Vitest + Playwright (mục Frontend)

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

**Tất cả 15 project đều `net10.0`.** Giá trị này đến từ `Directory.Build.props`
ở gốc repo (cùng với `Nullable=enable`, `ImplicitUsings=enable`,
`TreatWarningsAsErrors=false`). 5 project test khai báo lại `net10.0` trong
`<PropertyGroup>` của chính nó (trùng giá trị, dư nhưng vô hại — do template
`dotnet new xunit` sinh ra):

| Project | TargetFramework | Nguồn |
|---|---|---|
| `EnviroWatch.Common` | net10.0 | Directory.Build.props |
| `EnviroWatch.Contracts` | net10.0 | Directory.Build.props |
| `EnviroWatch.Gateway` | net10.0 | Directory.Build.props |
| `EnviroWatch.Gateway.Tests` | net10.0 | Directory.Build.props (không khai báo lại) |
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
| `Microsoft.EntityFrameworkCore.Design` | — | **Không project nào dùng** (gỡ khỏi Identity.Api và Environmental.Api ngày 2026-11-07 vì kéo `System.Security.Cryptography.Pkcs` 9.0.0 có lỗ hổng). Thêm lại khi chuyển sang EF migrations — xem TODO migrations |
| `Npgsql.EntityFrameworkCore.PostgreSQL` | **10.0.0** | Identity.Api, Environmental.Api, Alert.Worker, Notification.Worker |
| `Serilog.AspNetCore` | **9.0.0** | Common |
| `Serilog.Extensions.Hosting` | **9.0.0** | Ingestion.Worker, Alert.Worker, Notification.Worker |
| `Serilog.Settings.Configuration` | **9.0.0** | Common + 3 worker |
| `Serilog.Sinks.Console` | **6.0.0** | Common + 3 worker |
| `Serilog.Enrichers.Environment` | **3.0.1** | Common |
| `Yarp.ReverseProxy` | **2.3.0** | Gateway |
| `Microsoft.AspNetCore.Authentication.JwtBearer` | **10.0.0** | Gateway, Identity.Api, Notification.Worker |
| `Microsoft.Extensions.Hosting` | **10.0.0** | 3 worker |
| `Microsoft.Extensions.Http` | **10.0.0** | Ingestion.Worker |
| `BCrypt.Net-Next` | **4.0.3** | Identity.Api |
| `MailKit` | **4.18.2** | Notification.Worker (kéo MimeKit 4.18.2, System.Security.Cryptography.Pkcs 10.0.13; nâng từ 4.8.0 ngày 2026-11-05 vì GHSA-9j88 / GHSA-g7hc) |
| `xunit` | **2.9.3** | cả 7 project test |
| `xunit.runner.visualstudio` | **3.1.4** | cả 7 project test |
| `Microsoft.NET.Test.Sdk` | **17.14.1** | cả 7 project test |
| `coverlet.collector` | **6.0.4** | cả 7 project test |
| `Testcontainers.PostgreSql` | **4.0.0** | IntegrationTests |
| `Testcontainers.RabbitMq` | **4.0.0** | IntegrationTests |
| `Microsoft.AspNetCore.Mvc.Testing` | **10.0.0** | Environmental.Api.Tests, Identity.Api.Tests, Gateway.Tests, Notification.Worker.Tests (kéo `Microsoft.AspNetCore.TestHost` 10.0.0; `WebApplicationFactory`) |

### Docker base image

Mọi Dockerfile .NET dùng **2 stage** với cùng một cặp tag — build bằng SDK, chạy bằng
ASP.NET runtime:

| Stage | Image |
|---|---|
| `build` | `mcr.microsoft.com/dotnet/sdk:10.0` |
| `runtime` | `mcr.microsoft.com/dotnet/aspnet:10.0` |

Áp dụng cho 6 Dockerfile .NET: Gateway, Identity.Api, Environmental.Api,
Ingestion.Worker, Alert.Worker, Notification.Worker.

**Vì sao 3 worker cũng dùng `aspnet:10.0` chứ không phải `runtime:10.0`:**
`EnviroWatch.Common` có `<FrameworkReference Include="Microsoft.AspNetCore.App" />`,
mà cả 3 worker đều reference Common → container nền `runtime:10.0` thiếu shared
framework ASP.NET Core và app chết lúc startup. **Đừng đổi lại thành `runtime:10.0`**
khi nào worker còn phụ thuộc Common. Riêng Notification.Worker còn chạy Kestrel (mục Notification API).

Riêng `frontend/Dockerfile`: `node:24.16.0-alpine3.24` → `nginxinc/nginx-unprivileged:1.30.6-alpine3.24` (mục Frontend).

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
frontend/                        # Vue 3 + Vite, KHÔNG nằm trong dotnet test (mục Frontend)
tools/
  publish-event.mjs              # publish thủ công event (RabbitMQ Management API + envelope MassTransit)
src/
  BuildingBlocks/
    EnviroWatch.Contracts/       # 4 event (kèm record phụ) + EnviroMetrics + RegionCatalog
    EnviroWatch.Common/          # Serilog, health check, exception middleware, DatabaseBootstrap (lỗi bootstrap DB → một dòng FTL)
  Gateway/
    EnviroWatch.Gateway/         # YARP, port 5000 — allowlist 25 route, JWT, rate limit, CORS, API key (introspect)
    EnviroWatch.Gateway.Tests/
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
      EnviroWatch.Alert.Worker/           # worker, không HTTP
      EnviroWatch.Alert.Worker.Tests/
    Notification/
      EnviroWatch.Notification.Worker/    # consumer + API đọc thông báo in-app (host Web), port 5003
      EnviroWatch.Notification.Worker.Tests/
tests/
  EnviroWatch.IntegrationTests/  # contract shape + đối chiếu chéo bảng luật Alert↔Notification + bảng của tools/
                                 # + bảng metric Environmental↔Alert/Ingestion (đơn vị, số lẻ, thứ tự)
                                 # + Identity↔Alert (bảng luật) / ↔Notification (quy tắc email, che email)
                                 # + Gateway↔Identity (quy tắc khóa ký, tham số JWT, ApiKeyFormat, đường introspect)
                                 # + Notification↔Identity (quy tắc khóa ký, tham số JWT; bộ ca chung JwtKeyCorpus)
                                 # + hình dạng / serializer event đồng bộ subscription, Identity↔Notification (cần Postgres)
```

## Port map (dev — host → container)

| Dịch vụ              | Host  | Container | Ghi chú                             |
|----------------------|-------|-----------|-------------------------------------|
| Frontend (nginx)     | 5173  | 8080      | `FRONTEND_PORT`. Chỉ gọi API qua Gateway, không proxy |
| Gateway (YARP)       | 5000  | 8080      | cổng vào duy nhất ra ngoài; allowlist 25 route → `/api/v1/*` của service (xem mục Gateway) |
| Identity.Api         | 5001  | 8080      | JWT, API key, subscription          |
| Environmental.Api    | 5002  | 8080      | time-series readings, REST `/api/v1/*` |
| Ingestion.Worker     | —     | —         | poll external sources, publish      |
| Alert.Worker         | —     | —         | consume → đánh giá → publish        |
| Notification API (Notification.Worker) | 5003 | 8080 | `NOTIFICATION_API_PORT`. Consume alert → gửi email + lưu; consume snapshot subscription; API đọc thông báo. Dev: đi vòng Gateway (bỏ rate limit / CORS / allowlist, JWT vẫn bị kiểm); production chỉ publish Gateway |
| Postgres             | 5432  | 5432      | 4 database trong 1 container        |
| RabbitMQ AMQP        | 5672  | 5672      |                                     |
| RabbitMQ Mgmt UI     | 15672 | 15672     | user/pass mặc định `guest`/`guest`  |
| MailHog SMTP         | 1025  | 1025      |                                     |
| MailHog UI           | 8025  | 8025      |                                     |

Mọi host port có thể override qua `.env` (xem `.env.example`).

CORS của Gateway chỉ cho đúng một origin `http://localhost:5173`: đổi `FRONTEND_PORT` thì phải đổi `GATEWAY_CORS_ORIGIN` theo.

## Quyết định kiến trúc đã chốt

1. **1 Postgres container, 4 database** — rẻ hơn, dễ quản lý trong dev. Vẫn đảm
   bảo mỗi service có DB riêng về mặt schema isolation. Production có thể split
   sau mà không đổi code (chỉ đổi connection string).
2. **Ingestion và Alert không expose HTTP** — chúng chỉ cần kết nối RabbitMQ qua MassTransit.
   Health check được bỏ qua ở lớp HTTP. Mất broker thì MassTransit tự nối lại, container không thoát; lỗi lúc khởi động
   (ví dụ Postgres chưa sẵn sàng) làm process thoát mã 1 với đúng một dòng FTL (không stack trace, không dump) và `restart: on-failure:20` bật lại (6 service ứng dụng; không áp cho
   `postgres`, `rabbitmq`, `mailhog`, `frontend`). **Ngoại lệ: Notification.Worker** nay là host Web (SDK
   `Microsoft.NET.Sdk.Web`) vì có API đọc thông báo in-app và là chủ duy nhất của `notification_db`;
   tên project giữ nguyên `EnviroWatch.Notification.Worker`, image vẫn `aspnet:10.0` (mục Notification API).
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

// Identity → Notification (cả nhóm đã đồng ý 2026-11-08). Luôn thay thế toàn bộ bản trước.
public record UserSubscriptionsSnapshot(
    Guid UserId, long Version, bool Active, string? Email, string? DisplayName,
    IReadOnlyList<UserSubscriptionEntry> Subscriptions, DateTimeOffset Timestamp);

public record UserSubscriptionEntry(
    Guid RegionId, string MinSeverity, IReadOnlyList<Guid>? RuleIds);   // null = mọi luật; không bao giờ rỗng
```

⚠️ **Quy tắc tương thích** (`docs/subscription-sync-design.md` §1.2): record đã công bố không đổi nghĩa / tên / kiểu; chỉ được thêm trường mà khi
vắng mặt consumer hành xử an toàn (ví dụ `EmailVerified` vắng = chưa xác minh = không gửi); thay đổi phá vỡ thì tạo record mới có hậu tố (`...V2`) và
phát song song. Sửa Contracts phải báo cả nhóm trước.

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
curl http://localhost:5003/health
curl http://localhost:5173/health
```

RabbitMQ UI: http://localhost:15672 (guest/guest)
MailHog UI: http://localhost:8025

## Build & test không qua Docker

```bash
dotnet restore
dotnet build
dotnet test -m:1   # từng project một, như CI; song song dễ timeout trên Docker Desktop
```

Số test (đếm lại 2026-12-01 bằng đúng lệnh của CI, `--configuration Release`): .NET **1821**, frontend **829** (27 file), **tổng 2650**.

| Project | Số test | Cần chạy sẵn |
|---|---|---|
| `EnviroWatch.Identity.Api.Tests` | 393 | `postgres`, `rabbitmq` |
| `EnviroWatch.Notification.Worker.Tests` | 478 | `postgres`, `rabbitmq` |
| `EnviroWatch.Gateway.Tests` | 321 | không |
| `EnviroWatch.IntegrationTests` | 190 | `postgres` |
| `EnviroWatch.Environmental.Api.Tests` | 245 | `postgres` |
| `EnviroWatch.Alert.Worker.Tests` | 72 | `postgres`, `rabbitmq` |
| `EnviroWatch.Ingestion.Worker.Tests` | 122 | không |
| `frontend` (Vitest, không thuộc `dotnet test`) | 829 | không |

Mọi test dùng database / vhost riêng và tự dọn, không chạm dữ liệu của service đang chạy.

### CI (`.github/workflows/ci.yml`, commit `0f80da6`)

- **Trigger:** push và pull request vào `main`, cộng `workflow_dispatch` (chạy tay). `permissions: contents: read`, `concurrency` hủy lượt cũ cùng ref.
- **Job .NET** (timeout 40 phút):
  - service `postgres:16-alpine` và `rabbitmq:3.13-management-alpine`, có health check, map 5432 / 5672 / 15672;
  - SDK lấy từ `global.json`; Node 24 cho `JsToFixedParityTests`;
  - restore → build Release → `dotnet test` Release **`-m:1`** (các project chạy lần lượt) với logger trx, upload `.trx` khi fail.
- **Job frontend** (timeout 15 phút): `npm ci --ignore-scripts`, typecheck, `npm test`, build. **Không** chạy Playwright.
- **Thông tin đăng nhập trong CI:** `postgres` / `postgres` và `guest` / `guest` là giá trị test **viết cứng** trong fixture
  (`PostgresTestDatabase`, `RabbitMqTestVirtualHost`, `SubscriptionSyncCrossCheckTests`), không đọc `.env`. Test tự sinh khóa JWT, không cần secret.
  ⚠️ **Production phải đổi mật khẩu Postgres và tài khoản RabbitMQ, không dùng `guest`.**
- **Mô phỏng cục bộ (2026-12-01), đợt 1 — chưa có `-m:1`**, postgres / rabbitmq của compose, stack ứng dụng vẫn chạy:
  - .NET restore 1,9 s (cache ấm), build 19,1 s (tăng dần); test cả solution 3 lượt: 134,7 s / 77,6 s / 112,2 s.
  - **Chỉ lượt 2 xanh trọn 1821.** Lượt 1 và 3 đỏ 3 và 5 test, mọi lỗi đều là **timeout hạ tầng** (Npgsql mở kết nối / đọc stream; Management API RabbitMQ quá 15 s), không có assertion sai, mỗi lượt một test khác.
    Chạy riêng từng test đỏ 3 lần đều xanh (< 1 s). Nghi do Docker Desktop nghẽn khi 4 project song song cùng stack đang chạy (suy luận).
    Vì vậy CI chạy `-m:1` (quyết định 2026-12-01, không đợi GitHub đỏ), không skip test, không đổi timeout trong test.
  - Frontend: `npm ci` 22,5 s, typecheck 4,6 s, test 10,5 s (829/829), build 5,7 s.
  - Test đỏ vì timeout **để lại database `*_test_<guid>` và vhost `envirowatch-test-<guid>`** (không kịp dọn). Sau lượt đỏ phải dọn tay bằng tên đúng mẫu đó.
- **Đợt 2 — có `-m:1`** (đúng lệnh mới, Release), chỉ postgres + rabbitmq chạy (các service ứng dụng đã `docker compose stop`, chạy xong `docker compose start`):
  - Lượt 1: **1821/1821, 90,1 s**. Lượt 2: **1821/1821 test xanh nhưng mã thoát 1, 117,5 s**: `[Test Collection Cleanup Failure (inbox-api)] Npgsql.NpgsqlException` khi
    `InboxApiFixture` dọn database (`DROP DATABASE ... WITH (FORCE)`), để lại 1 database `notification_test_<guid>`. Lượt 3: **1821/1821, 72,1 s**.
  - Thời gian từng project (chạy lần lượt): Alert 5 s, Environmental 7 s, Identity 15–20 s, Ingestion 4 s, Notification 19–60 s, IntegrationTests 4–5 s, Gateway 3 s.
  - Còn lại rủi ro: lỗi dọn fixture vẫn làm job đỏ dù mọi test xanh (1/3 lượt cục bộ). Nếu GitHub gặp lại: chạy lại job; không sửa test khi chưa được duyệt.
- **Dọn database test best-effort (2026-12-02):** 4 bản sao `PostgresTestDatabase` + `SubscriptionSyncCrossCheckTests` xóa pool của chính database test (`ClearPool`), `DROP ... WITH (FORCE)` thử 3 lần (chờ 1 s / 2 s), vẫn lỗi thì ghi `WARNING test cleanup: ...` (tên database + SQLSTATE) ra stderr, **chỉ thấy trong file `.trx`**, không ném; database sót dọn tay theo mẫu `*_test_<guid>`. Chạy lại đúng lệnh CI 3 lần: 1821/1821, mã 0, 0 cảnh báo, 135,1 / 110,7 / 91,2 s.
  - Mỗi lượt test ghi dữ liệu vào `docker_data.vhdx` của Docker Desktop (không tự co): ổ C giảm khoảng 1,4 GB qua 3 lượt. Đo ổ C trước khi chạy nhiều lượt.
- **Lượt CI #1 trên GitHub (`e333eba`): 1817/1821.** 4 test `MimeSafetyTests` đỏ (`IndexOf("\r\n\r\n")` = -1) vì `FormatOptions.Default` của MimeKit xuống dòng theo hệ điều hành (Linux = LF); lỗi của test, SMTP luôn CRLF.
  Đã ghim `NewLineFormat.Dos` trong `RoundTrip()` (commit `test(notification): pin CRLF in MimeSafetyTests round-trip so it passes on Linux CI`). Cục bộ: 9/9 `MimeSafetyTests`, 478/478 project.
- **Chỉ kiểm được sau khi push:** cú pháp và schema theo GitHub Actions (đã kiểm YAML bằng parser tập con, không có `actionlint`), culture Invariant và múi giờ UTC của runner,
  xuống dòng LF (không có `.gitattributes`), thời gian build nguội, độ ổn định trên runner 4 vCPU.

## Alert Service (Phase 1 — đã xong)

Thiết kế đầy đủ: `docs/alert-service-design.md`. Nguồn tham chiếu logic: `prototype/src/alerts.js`.

- **Project test đúng tên là `EnviroWatch.Alert.Worker.Tests`** (không phải
  `EnviroWatch.Alert.Tests`). 72 test: 55 unit thuần + 5 qua RabbitMQ thật + 8 trên Postgres thật + 4 lỗi bootstrap DB.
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

- **Project test: `EnviroWatch.Ingestion.Worker.Tests`** — 122 test, **không gọi mạng thật, không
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
  | `INGESTION_INITIAL_DELAY` | `00:00:30` (mã mặc định 0) | `Ingestion__InitialDelay` — chờ trước chu kỳ đầu, 0..01:00:00, không ảnh hưởng `--smoke` |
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

- **Project test: `EnviroWatch.Notification.Worker.Tests`** — 478 test (217 đường email + 257 API đọc + 4 lỗi bootstrap DB, xem mục Notification API; SMTP giả `RecordingEmailSender`, MassTransit
  test harness in-memory, test trên Postgres thật, tiến trình thật cho các ca khởi động). Cần `docker compose up -d postgres rabbitmq` (tiến trình thật dùng vhost riêng `envirowatch-test-<guid>`); database
  riêng `notification_test_<guid>` (DROP khi xong), **không** chạm `notification_db`, vhost `/` hay MailHog.
- **Cấu trúc:** `Domain/` thuần (`AlertNoticeFactory` whitelist, `AlertKey`, `RecipientSelector`, `NotificationPlanner`,
  `EmailRenderer`, `DeliveryDispatcher`, `AlertNotificationService`, `RetrySweepRunner`, `InMemory/`), `Data/` (Npgsql trực
  tiếp + `NotificationDbBootstrapper`, `SubscriptionSeeder`), `Email/` (MailKit), `Messaging/` (queue `notification-alerts`),
  `Hosting/` (`RetrySweeperService`).
- **Người nhận:** bảng `subscriptions` cục bộ (read model), do `SubscriptionSnapshotConsumer` ghi từ event của Identity (`origin='identity'`,
  xem mục Đồng bộ subscription). Consumer cảnh báo chỉ đọc qua `ISubscriptionSource`. **Seed mặc định tắt** (`Notification:Seed:Enabled=false`):
  lúc khởi động `RetireAsync` đặt `enabled=false` cho mọi dòng `origin='seed'` (không xóa). 3 người demo **chỉ `@envirowatch.local`** vẫn nằm trong
  `Notification:Seed`; bật lại bằng `NOTIFICATION_SEED_ENABLED=true` khi cần trình diễn không có Identity.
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
  (giữ cả sau khi nâng MailKit) và domain ngoài allowlist (`Notification:Recipients:AllowedDomains`, xem mục Đồng bộ subscription). Log chỉ có email
  đã che (`a***@domain`).
- **Cấu hình (`.env` → compose):** `NOTIFICATION_EMAIL_COOLDOWN` (01:00:00), `NOTIFICATION_RETRY_SWEEP_INTERVAL` (00:05:00),
  `NOTIFICATION_SEED_ENABLED` (false), `NOTIFICATION_ALLOWED_EMAIL_DOMAINS`. Muốn đổi tạm khi test thì đặt biến môi trường của shell, không sửa `.env`.
  Cấu hình sai → một dòng `FTL` nêu tên khóa + lý do, thoát mã 1.
- **Publish thủ công:** `node tools/publish-event.mjs <alert|composite|measurement> …` (xem đầu file; `--repeat`, `--dry-run`). Khi environmental-api tắt,
  dùng `alert|composite`, không dùng `measurement` (xem bài học ở mục Đồng bộ subscription).
- **Đã chạy end-to-end** (Bước 3a–3c, 2026-11-05): mail đúng nội dung; publish trùng 4 lần → 1 mail; cùng luật trong 60 phút →
  `suppressed`; tắt MailHog → 6 lần thử → `_error` → bật lại → sweeper gửi đúng 1 lần (`sent/7`); MeasurementRecorded Hà Nội
  aqi=162 + humidity=92 → Alert raise 2 → Alice 2 mail, Bao/Chi 0; publish lại ×3 → không gì mới; hạ về bình thường →
  2 `resolved`, 0 mail, 0 event trên bus.
- **Lưu ý MailHog:** lưu mail trong bộ nhớ — dừng container là mất mail.
- ~~TODO: `System.Security.Cryptography.Pkcs` 9.0.0 (Environmental.Api, Identity.Api)~~ **đã xử lý 2026-11-07**: gỡ
  `Microsoft.EntityFrameworkCore.Design` (không dùng) khỏi cả hai, `dotnet list package --vulnerable` sạch. `PrivateAssets="all"`
  **không** đủ: nó chỉ chặn package chảy sang project tham chiếu, cảnh báo vẫn nằm trong chính project.
- **TODO (chore(deps) sau):** `SSH.NET` 2023.0.0 (IntegrationTests, qua Testcontainers 4.0.0) còn cảnh báo.

## Environmental API (Phase 1 — đã xong)

Thiết kế + quyết định đã chốt + kết quả: `docs/environmental-api-design.md` (§13). Nguồn tham chiếu: `prototype/src/metrics.js`,
`store.js`, `server.js`, `fires.js`, `adapters/simulated.js`.

- **Project test: `EnviroWatch.Environmental.Api.Tests`** — 245 test (unit thuần, MassTransit harness in-memory, so `toFixed` trực tiếp với Node, cần `node` trên PATH,
  `WebApplicationFactory` ở môi trường `Production`, 25 test trên Postgres thật kèm `EXPLAIN`). Cần `docker compose up -d postgres`;
  database riêng `environmental_test_<guid>` (có sẵn `"SchemaMarkers"` như Phase 0), DROP khi xong; **không** chạm `environmental_db`
  hay RabbitMQ. `IntegrationTests` có thêm `MetricTableCrossCheckTests` (3 test).
- **Cấu trúc:** `Domain/` thuần (`MetricDefinitions` + `MetricClassifier`, `MeasurementValidator` + `MeasurementRecorder`,
  `RegionResolver`, `HistoryRequestParser`, `BucketPlanner`, `ReadingQueryService`, `Simulation/`, `InMemory/`), `Data/` (Npgsql trực
  tiếp: `PostgresReadingStore`, `EnvironmentalDbBootstrapper`), `Messaging/` (queue `environmental-measurement-recorded`), `Hosting/`
  (endpoint, ProblemDetails, DTO, `SchemaBootstrapService`, tên policy dành cho Phase 2).
- **Bảng `readings`:** PK `(region_id, metric, recorded_at)` + `INSERT ... ON CONFLICT DO NOTHING` → giao lại không tạo dòng thứ hai,
  trùng khóa khác giá trị **giữ bản đầu** + log Warning. Timestamp cắt về micro giây, UTC. PK là index duy nhất (đủ cho chống trùng,
  history, current). Bootstrapper `CREATE TABLE IF NOT EXISTS` do `Program` gọi **trước** khi host start (qua `SchemaBootstrapService`, hosted service vẫn đăng ký để test gỡ được và không chạy lại khi đã xong).
- **Current** = truy vấn `readings` bằng `LATERAL ... ORDER BY recorded_at DESC LIMIT 1` (không có bảng `current_readings`), nên message
  đến sai thứ tự không làm current thụt lùi. `EXPLAIN` trên 54.600 dòng: `Index Scan Backward using pk_readings`, `rows=1` mỗi lần dò,
  current 0,15 ms, map 1,07 ms. **Không** dùng `DISTINCT ON` (Postgres 16 không có skip scan → quét cả lịch sử vùng).
- **Consumer là vỏ mỏng:** metric lạ, value không hữu hạn, `RegionId` lạ, timestamp mặc định hoặc **> now + 5 phút**, `Source`/`Unit` có
  ký tự điều khiển hoặc quá dài → log Warning (đã làm sạch) rồi bỏ, **không throw**. Không ghi theo lô, không partition (INSERT giao hoán).
- **Endpoint** (dưới `/api/v1`; `/health` ở gốc). Qua Gateway: `http://localhost:5000/api/environmental/<...>`.

  | Endpoint | Ghi chú |
  |---|---|
  | `GET regions` | 28 vùng từ `RegionCatalog` |
  | `GET metrics` | 13 metric: nhãn, đơn vị, số lẻ, dải (`upTo: null` = ∞), màu `--l0..--l5` của prototype, `standard`, `illustrative`; `rainfall` có ghi chú "average mm per hour, not total" |
  | `GET regions/{slug\|guid}/current` | Luôn 13 phần tử; metric thiếu → `value: null`; `source`, `category`, `stale` |
  | `GET regions/{slug\|guid}/history?metric=&hours=` | `metric` bắt buộc; `hours` 1..720 (mặc định 24); bucket 15m/30m/1h/3h/6h tự chọn, ≤ 200 điểm; avg/min/max/count; bỏ bucket rỗng |
  | `GET map` | 28 vùng; `activeAlerts: null` (không phải 0); `windDirection: {degrees, simulated: true}` |
  | `GET fires` | Điểm cháy **mô phỏng**, `simulated: true`, `source: simulated-firms`, đổi theo ngày UTC |

  Lỗi: 400 (`invalid-region`/`invalid-metric`/`invalid-hours`) và 404 (`region-not-found`) dạng `application/problem+json`; `detail` là
  câu viết sẵn, không phản chiếu input, không nêu đường dẫn; 500 qua `ExceptionMiddleware` (chỉ `type/title/status/traceId`).
- **Cấu hình `Environmental:*`** (biến môi trường `Environmental__*`, chưa đưa vào compose/`.env`): `StaleAfter` = `00:30:00`
  (2× chu kỳ Ingestion, khớp `Alert:ReadingTtl`), `FutureTolerance` = `00:05:00`.
- **`display`:** `JsNumberFormat.ToFixed` khớp tuyệt đối `toFixed` của JavaScript, tính trên giá trị nhị phân chính xác bằng số nguyên lớn (điểm giữa đúng làm tròn ra xa 0, `0.35` → `"0.3"`). **Không** dùng `Math.Round(…, AwayFromZero)` hay `ToString("F1")`. `JsToFixedParityTests` so trực tiếp với Node trên khoảng 650 000 giá trị.
- **Dải phân loại:** AQI / PM2.5 / PM10 theo US EPA; NO2 / SO2 / O3 theo European AQI theo giờ (bản prototype); UV theo WHO; CO,
  temperature, humidity, rainfall, wind, noise là **minh họa tự đặt**. Hướng gió và `fires` là **dữ liệu mô phỏng** (port tất định từ
  prototype, `hash`/`mulberry32` tự viết, test parity với giá trị tính bằng node).
- **Auth:** công khai phía sau Gateway (đúng proposal: dashboard công khai; JWT / API key ở Gateway chỉ nâng hạn mức). Gateway **xóa**
  `Authorization` và `X-Api-Key` trước khi chuyển tới Environmental. Nếu sau này bật JWT ở Environmental (`.RequireAuthorization(
  EnvironmentalPolicies.Read)` trên group `/api/v1`) thì phải xem lại việc đó (gateway-design câu 10) — handler không đổi.
- **Đã chạy end-to-end** (Bước 3a–3c, 2026-11-07, chế độ Simulated):
  - 3a: 7 chu kỳ 1 phút → 2548 = 364×7 dòng, 364 cặp, 0 trùng, queue tồn 0, không có `_error`; restart service 2 lần không mất dữ liệu;
    publish trùng ×3 → 1 dòng; số đo lùi 2 giờ → current không đổi, history thêm điểm; +10 phút → bỏ + Warning; metric lạ → bỏ.
  - 3b: curl cổng 5002 và qua Gateway 5000 cho kết quả giống nhau; mọi ca lỗi đúng mã, body không lộ nội bộ; route identity vẫn 200;
    URL cũ `/api/environmental/api/v1/...` → 404.
  - 3c: Alert xả backlog 2918 message trong ~13 s; Hà Nội aqi=162 + humidity=92 → raise 2, Alice 2 mail, Bao/Chi 0; phát lại ×3 → không gì
    mới; về bình thường → 2 `resolved`, 0 mail, 0 event; current/map qua Gateway cập nhật đúng; đối chiếu `environmental_db.readings` ↔
    `alert_db.region_readings`: **364/364 khớp** (cả trước và sau khi ingestion ghi đè dữ liệu kịch bản). Dữ liệu kịch bản đã dọn
    (`source LIKE 'manual-%'` + dòng G2 của alert/notification).
- **TODO:**
  - Health qua Gateway: **quyết định không mở** route health của service (gateway-design câu 16); `/api/environmental/health` → 404 của
    allowlist; `/health` gọi thẳng cổng 5002 vẫn chạy.
  - Đối chiếu dải NO2/SO2/O3 với bản European AQI (EEA) hiện hành **trước khi nộp**; rà soát các dải minh họa.
  - Retention (Phase 2): raw 7 ngày / bảng giờ 90 ngày / bảng ngày không xóa (lưu `sum`+`count`) — chỉ mới thiết kế (design §8).
  - `AlertResolved` (cả nhóm quyết) → Environmental giữ read model alert đang hoạt động → `activeAlerts` có số đúng (design §6.2 (i)).
  - Hướng gió và `fires` đang là dữ liệu mô phỏng; dữ liệu thật cần metric/event mới trong Contracts (design §6.1 (ii)).
  - Gom bảng metric (đơn vị, số lẻ, thứ tự) của Alert/Ingestion/Environmental lên BuildingBlocks.

## Identity Service (Phase 1 — đã xong)

Thiết kế + quyết định đã chốt + kết quả: `docs/identity-api-design.md` (§18 quyết định, §19 kết quả Bước 2, §20 kết quả Bước 3).

- **Project test: `EnviroWatch.Identity.Api.Tests`** — 393 test (322 Phase 1 + 67 đồng bộ subscription + 4 lỗi bootstrap DB; unit thuần, `WebApplicationFactory` ở môi trường `Production`, BCrypt
  thật, test trong collection Postgres, tiến trình thật `EnviroWatch.Identity.Api.dll` cho CLI và khóa ký xấu, 6 test trên RabbitMQ thật). Cần
  `docker compose up -d postgres rabbitmq`; database riêng `identity_test_<guid>` (có sẵn `"SchemaMarkers"`), DROP khi xong; vhost riêng
  `envirowatch-test-<guid>`; **không** chạm `identity_db` hay vhost `/`. `IntegrationTests` có thêm `IdentityCrossCheckTests` (57 ca: bảng luật ↔ Alert, quy tắc email ↔
  `NotificationOptionsValidator.IsValidEmail`, `EmailMask` ↔ Notification). Thử đột biến: Tầng 1 34/35 đỏ (sống: M10 — danh sách
  placeholder chính xác, lớp phòng thủ dư, đã chấp nhận là đột biến tương đương, có chú thích trong `JwtOptions.cs`), Tầng 2 18/18 đỏ.
- **Cấu trúc:** `Domain/` thuần (`Accounts/` email / mật khẩu / tên / throttle / `AccountService`; `Security/` hasher, token issuer,
  refresh token, `EmailMask`; `Subscriptions/`; `Rules/AlertRuleCatalog` — bản sao thứ ba của 11 luật; `ApiKeys/`; `Admin/`; `InMemory/`;
  `Stores.cs`; `SubscriptionSync/` outbox + `SnapshotFactory` + `SnapshotPublishRunner`), `Data/` (Npgsql trực tiếp, `IdentityDbBootstrapper`, `AdminCli`,
  `SubscriptionSyncCli`), `Messaging/` (`MassTransitSnapshotPublisher`), `Hosting/` (endpoint, ProblemDetails, DTO, `Security/` BCrypt + JWT,
  `SchemaBootstrapService`, `MaintenanceService`, `SubscriptionSnapshotPublisherService`, `NoStore`).
- **Bảng** (`IdentityDbBootstrapper`, `CREATE TABLE IF NOT EXISTS` vì `identity_db` đã có `SchemaMarkers`): `users` (email chuẩn hóa chữ
  thường + `UNIQUE` + `CHECK`), `subscriptions` (`UNIQUE(user_id, region_id)`, `rule_ids uuid[]` NULL = mọi luật — khớp Notification),
  `refresh_tokens` (chỉ SHA-256), `login_throttle` (khóa = SHA-256 email, kể cả email không tồn tại), `api_keys` (chỉ SHA-256 secret).
  ⚠️ **Bài học `{read}`:** `ExecuteSqlRawAsync` coi dấu ngoặc nhọn là chỗ giữ tham số — literal mảng `'{read}'` (kể cả trong chú thích SQL)
  làm bootstrapper ném `FormatException` và service chết lúc khởi động. Dùng `ARRAY['read']`. Test Postgres đã bắt được lỗi này.
- **Endpoint** (dưới `/api/v1`; qua Gateway: `/api/identity/<...>`, mỗi endpoint một route allowlist — xem mục Gateway):
  `auth/register|login|refresh|logout` (ẩn danh), `me` (GET/PATCH), `me/password`, `me/subscriptions[/{region}]`, `me/api-keys[/{id}]`
  (developer/admin), `alert-rules` (ẩn danh), `admin/users`, `admin/users/{id}/disable|enable|role` (admin, vai trò lấy từ DB).
  Lỗi ProblemDetails, `detail` viết sẵn. Phản hồi có token / API key: `Cache-Control: no-store` + `Pragma: no-cache`.
- **Endpoint NỘI BỘ (Tầng 2 Gateway):** `POST /internal/api-keys/introspect` ở **gốc** (ngoài `/api/v1`, không có route ở Gateway), header
  `X-Internal-Key` so `FixedTimeEquals` trên SHA-256, thân `{key}` ≤ 1 KB → `{active:true, apiKeyId, keyId, userId, scopes}` hoặc đúng
  `{"active":false}`; khóa sai → 401, không chạm store. `INTERNAL_API_KEY` rỗng → endpoint **không được map** (404); yếu / trùng khóa JWT →
  từ chối khởi động. File: `InternalApiOptions.cs`, `Hosting/InternalEndpoints.cs`.
- **JWT:** HS256 (chỉ chấp nhận HS256, có `kid`), access token 15 phút, `ClockSkew` 30 s, claims `sub/role/tv/jti/iss/aud/iat/nbf/exp`
  (không email). Kiểm hạn bằng `LifetimeValidator` dùng `TimeProvider` của host (IdentityModel 8.0.1 không dùng `TimeProvider`).
  Mỗi request của Identity nạp user từ DB: `active` + `tv == token_version`. `token_version` tăng khi đổi mật khẩu, đổi vai trò, vô hiệu
  hóa, **và khi phát hiện dùng lại refresh token** (thu hồi cả họ + access token chết ngay). Refresh token: xoay vòng, hạn trượt 7 ngày /
  tuyệt đối 30 ngày. **Đổi vai trò KHÔNG thu hồi refresh token:** refresh cấp access token mới mang vai trò mới đọc từ DB (đã kiểm ở Gateway
  3b; design §6.4 đã sửa). Chỉ vô hiệu hóa và đổi mật khẩu thu hồi mọi họ; logout / dùng lại thu hồi một họ.
- **Cấu hình — chỉ TÊN, giá trị thật chỉ trong `.env` của chủ dự án:**

  | `.env` | Ánh xạ | Ghi chú |
  |---|---|---|
  | **`JWT_SIGNING_KEY`** (bí mật) | `Jwt__SigningKey` | Base64 của ≥ 32 byte ngẫu nhiên. Sinh: `openssl rand -base64 48` hoặc PowerShell `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))` |
  | `JWT_ISSUER` / `JWT_AUDIENCE` | `Jwt__Issuer` / `Jwt__Audience` | |
  | — | `Jwt:AccessTokenLifetime`, `Jwt:ClockSkew` | `appsettings.json` |
  | — | `Identity:Password:WorkFactor`, `Identity:RefreshToken:*`, `Identity:LoginThrottle:*`, `Identity:Subscriptions:MaxPerUser`, `Identity:ApiKeys:MaxActivePerUser`, `Identity:Maintenance:Interval` | `appsettings.json` |

  Khóa rỗng / placeholder / không phải base64 / < 32 byte / quá ít giá trị byte khác nhau → service **từ chối khởi động**: đúng một dòng
  log `FTL` nêu tên khóa + lý do (không bao giờ giá trị), thoát mã 1. Compose dùng `${JWT_SIGNING_KEY:-}` (không `:?`, để thiếu khóa
  không làm hỏng cả compose).
- **Admin đầu tiên (CLI, không cần khóa JWT, chỉ cần DB):** người đó tự đăng ký qua API, rồi
  `docker compose run --rm --no-deps identity-api --grant-admin <email>` (gỡ: `--revoke-admin <email>`). Thoát 0 / 2 (usage) / 3 (không có
  tài khoản) / 1 (lỗi DB); output chỉ có email đã che. Admin **không** cấp `admin` qua API, không tự sửa mình, không sửa admin khác.
- **Mật khẩu:** NIST SP 800-63B-4 — 15..128 ký tự (đếm theo `Rune`, **không** giới hạn byte), NFC, cấm ký tự điều khiển, chặn danh sách
  nhỏ mật khẩu phổ biến / lặp / trùng email. **BCrypt Enhanced** (`EnhancedHashPassword` / `EnhancedVerify`, tiền băm SHA-384) work factor
  12 ≈ 231–239 ms mỗi lần băm trên máy dev (đo 2 lần). Hash trông như BCrypt thuần nhưng **chỉ** `EnhancedVerify` kiểm được.
- **Đăng nhập:** sai email / sai mật khẩu / rác → cùng 401, đúng một phép băm (hash giả khi không có user). Throttle theo email (kể cả
  email không tồn tại): 5 lần sai → khóa 1 phút, gấp đôi tới 15 phút, 429 + `Retry-After`, mật khẩu đúng trong lúc khóa vẫn 429.
  Giới hạn đồng thời cho endpoint băm: 4 chạy + 16 chờ, quá thì 429 (không phải 503). Theo IP: ở Gateway (`auth-strict` 20/phút/IP).
- **Đã gỡ `Microsoft.EntityFrameworkCore.Design`** (Identity.Api, Environmental.Api) — xem mục Notification / TODO Pkcs.
- **Đã chạy end-to-end** (Bước 3, 2026-11-07/08):
  - 3a: khóa xấu (rỗng / placeholder cũ / 16 byte) → thoát mã 1 (trước sửa là 139), giá trị khóa 0 lần trong log; bootstrapper trên
    `identity_db` có `SchemaMarkers` tạo đủ 5 bảng, restart 2 lần ổn; smoke 43/43 trực tiếp 5001 và qua Gateway; rò rỉ log 0;
    `--grant-admin` chạy với khóa rỗng.
  - 3b: hạn token thật (`Jwt__AccessTokenLifetime=00:01:00` qua `-e`): 401 lúc +90,2 s (60 s + skew); `token_version` thu hồi ngay; IDOR →
    404 thân giống ca không tồn tại (trực tiếp + Gateway); API key: secret 0 lần trong DB và log, chỉ SHA-256; sống qua restart (refresh,
    throttle, token đã thu hồi); 40 đăng nhập song song → 20×200 + 20×429; rò rỉ log 0 (JWT key, mật khẩu, token, API key, email, hash).
  - Sau 3b: dùng lại refresh token → access token đang giữ 401 ngay (kiểm trong container).
  - Dữ liệu thử chỉ `@test.invalid`, dọn bằng `DELETE` có điều kiện; `alert_db` / `environmental_db` / `notification_db` không đổi.
- **TODO:**
  - ~~Phase 2: event đồng bộ subscription sang Notification~~ **đã xong** (mục Đồng bộ subscription; thay thế design §9).
  - **BẮT BUỘC trước SMTP thật hoặc triển khai công khai:** xác minh email (design §10). Chuyển code kiểm JWT lên `EnviroWatch.Common`.
  - ~~Phase 3: Gateway kiểm JWT + rate limit theo IP + endpoint introspect API key~~ **đã xong** (mục Gateway).

## Gateway (Phase 1 — đã xong)

Thiết kế + quyết định đã chốt + kết quả: `docs/gateway-design.md` (§14 quyết định, §15–§16 Bước 2, §17 sau duyệt, §18 Bước 3a, §19 Bước 3b).

- **Project test: `EnviroWatch.Gateway.Tests`** — 321 test: `WebApplicationFactory` ở môi trường `Production`, đích giả qua
  `IForwarderHttpClientFactory` thay thế (không mở cổng), Identity giả cho introspect, `TimeProvider` điều khiển (JWT, cache, bảng phân vùng),
  tiến trình thật `EnviroWatch.Gateway.dll` cho khởi động xấu. Không mạng thật, không RabbitMQ, không Postgres. `IntegrationTests` có thêm
  `GatewayIdentityCrossCheckTests` (quy tắc khóa ký, tham số JWT, claim / vai trò, `ApiKeyFormat`, đường + header introspect). Thử đột biến:
  Tầng 1 46/48 đỏ, Tầng 2 24/25 đỏ; 3 đột biến sống được chấp nhận là tương đương (M43, M45, I2 — gateway-design §17).
  ⚠️ **Test kiểm log (`LeakTests`) chạy trong collection KHÔNG song song:** `UseSerilog` (Common) gán logger tĩnh `Log.Logger`, nên nhiều host
  test chạy song song làm log của host này chảy vào sink của host khác (đã thấy thật). Production một host / tiến trình nên không bị.
- **Cấu trúc:** `Security/` (`JwtOptions` + `JwtSigningKeyRules` — bản sao Identity, `GatewayJwt`, policy), `RateLimiting/` (`ClientNetwork`,
  `ClientPartitionRegistry`, `FloodGuard`, `RateLimitSetup`), `Hosting/` (`RequestId`, `AccessLog`, `HeaderSanitizer`, `SecurityHeaders`,
  `BodySize`, `CredentialGuard`, `ProxySetup`, `RouteTableValidator`, `GatewayProblems`), `ApiKeys/` (`ApiKeyFormat` bản sao, `IntrospectionCache`,
  `IntrospectionClient`, `ApiKeyAuthentication`), `GatewayOptions.cs`, `GatewaySetup.cs`. Thứ tự middleware trong `Program.cs` là một phần của
  thiết kế bảo mật (design §4.1).
- **Allowlist 25 route YARP** (`appsettings.json`, mỗi route `Methods` cố định, `PathPattern` vào `/api/v1/...`):

  | Route công khai | Xác thực | Hạn mức |
  |---|---|---|
  | E1–E6 `GET /api/environmental/regions`, `/metrics`, `/regions/{r}/current`, `/regions/{r}/history`, `/map`, `/fires` | ẩn danh (JWT / API key chỉ nâng hạn mức) | `data` |
  | `POST /api/identity/auth/register`, `/auth/login` | ẩn danh, bỏ qua `Authorization` | `auth-strict` |
  | `POST /api/identity/auth/refresh`, `/auth/logout` | ẩn danh, bỏ qua `Authorization` | `auth-token` |
  | `GET /api/identity/alert-rules` | ẩn danh | `data` |
  | `/api/identity/me` (GET, PATCH), `me/subscriptions` (GET), `me/subscriptions/{region}` (PUT, DELETE) | đăng nhập | `account` |
  | `POST /api/identity/me/password` | đăng nhập | `auth-strict` |
  | `/api/identity/me/api-keys` (GET, POST), `me/api-keys/{id}` (DELETE) | developer / admin | `account` |
  | `GET /api/identity/admin/users`, `POST admin/users/{id}/disable` / `enable`, `PUT admin/users/{id}/role` | admin | `account` |
  | `GET /api/notifications`, `/unread-count`; `POST /api/notifications/{id}/read`, `/read-all` (4 route `notif-*`) | đăng nhập | `account` |

  Đường / method không khai báo (kể cả health service, `/internal/...`) → cùng một 404 ProblemDetails, không chuyển tiếp. Biến route `.` / `..`
  → 404. Khởi động **từ chối** (một dòng FTL, mã 1) nếu route dùng catch-all, thiếu `Methods` / `AuthorizationPolicy` / `RateLimiterPolicy`,
  `PathPattern` ngoài `/api/v1/`, có đoạn `internal`, hoặc route cần đăng nhập không trỏ tới cluster tự kiểm JWT (hằng `RouteFacts.SelfAuthenticatingClusters` = {`identity-cluster`, `notification-cluster`}; Gateway không bao giờ là lớp
  kiểm duy nhất, nhưng bất biến này **không** còn bảo đảm thu hồi tức thì: Notification không có `token_version`), hoặc route `notification-cluster` để `anonymous` / nhận API key. Gateway lọc vai trò bằng claim `role`; Identity kiểm lại bằng DB.
- **JWT:** tham số giống Identity (chỉ HS256, iss / aud, `LifetimeValidator` theo `TimeProvider`, skew 30 s), đòi `sub` Guid + `role` ∈
  user / developer / admin. Credential sai trên route ẩn danh → 401 (không hạ xuống ẩn danh), trừ `/auth/*`. Bearer + `X-Api-Key` → 400.
- **Cấu hình — chỉ TÊN, giá trị bí mật chỉ trong `.env` của chủ dự án:**

  | `.env` / biến shell | Ánh xạ | Ghi chú |
  |---|---|---|
  | **`JWT_SIGNING_KEY`** (bí mật), `JWT_ISSUER`, `JWT_AUDIENCE` | `Jwt__SigningKey` / `Jwt__Issuer` / `Jwt__Audience` | CÙNG biến với Identity; kiểm khóa như Identity |
  | **`INTERNAL_API_KEY`** (bí mật) | `Gateway__Introspection__InternalKey` + `Identity__Internal__ApiKey` | Rỗng = Tầng 2 tắt (key → 503). Base64 ≥ 32 byte, KHÁC khóa JWT. Sinh: `openssl rand -base64 32` hoặc PowerShell `[Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(32))` |
  | `GATEWAY_RATE_FLOOD`, `GATEWAY_RATE_AUTH_STRICT`, `GATEWAY_RATE_AUTH_TOKEN`, `GATEWAY_RATE_DATA_ANONYMOUS`, `GATEWAY_RATE_DATA_USER`, `GATEWAY_RATE_DATA_DEVELOPER`, `GATEWAY_RATE_ACCOUNT`, `GATEWAY_RATE_INTROSPECT` | `Gateway__RateLimiting__*` | Đổi tạm khi test: đặt biến shell **trong chính lệnh** `docker compose up`, không sửa `.env` |
  | `GATEWAY_CORS_ORIGIN` | `Gateway__Cors__AllowedOrigins__0` | Mặc định compose `http://localhost:5173`; `appsettings.json` (Production) rỗng; không bao giờ `*` |
  | `GATEWAY_ALLOWED_HOSTS` | `AllowedHosts` | Dev `*`, production liệt kê host |
  | — | `Gateway:RateLimiting:Window` / `SegmentsPerWindow` / `MaxPartitions` / `OverflowPermitLimit`, `Gateway:Introspection:*`, `Gateway:MaxRequestBodyBytes`, `Gateway:ForwardedHeaders:KnownProxies` / `KnownNetworks` | `appsettings.json` |

  Khóa JWT / khóa nội bộ xấu, Issuer rỗng, origin `*`, flood ≤ hạn mức khác... → từ chối khởi động, một dòng FTL nêu tên khóa + lý do, mã 1.
- **Hạn mức mặc định** (/phút, cửa sổ trượt 6 đoạn): **flood 1500/IP** (L1: mọi request kể cả preflight, trước routing / xác thực / introspect;
  phải lớn hơn mọi hạn mức khác), auth-strict 20/IP, auth-token 30/IP, data ẩn danh 240/IP · user 600/`sub` · developer 1200/`keyId`, account
  120/user, introspect 20 lần cache trượt/IP. 429 + **`Retry-After` = cả cửa sổ (60 s)** + ProblemDetails giống nhau ở mọi lớp. IP: chỉ
  `RemoteIpAddress`; `X-Forwarded-For` chỉ từ `KnownProxies` / `KnownNetworks` (đã xóa loopback mặc định); IPv6 gộp /64; trần 100 000 phân vùng
  → phân vùng tràn + đúng một Warning / phút.
- **API key (Tầng 2):** `X-Api-Key` chỉ trên E1–E6; sai định dạng → 401, không gọi Identity. Gateway gọi endpoint nội bộ của Identity (mục
  Identity); cache theo SHA-256(key) **60 s hợp lệ / 10 s không hợp lệ**, hết hạn tuyệt đối, **single-flight**, trần 10 000 mục ⇒ **độ trễ thu hồi
  tối đa 60 s**. Chống khuếch đại: L1 → route không nhận key → định dạng → cache → **L2 theo IP chỉ khi cache trượt** → đồng thời 8 + chờ 32.
  Identity lỗi / chậm (timeout 2 s) / mã lạ → **503 + `Retry-After: 5` (fail-closed)**, không cache lỗi, không stale-if-error; JWT và ẩn danh không
  phụ thuộc Identity. Service không nhận `X-Api-Key`; `Authorization` chỉ chuyển tới hai cluster tự kiểm JWT (Identity, Notification), Environmental vẫn bị gỡ.
- **CORS:** origin từ cấu hình, không credentials, methods GET / POST / PUT / PATCH / DELETE, headers `Authorization`, `Content-Type`, `X-Request-Id`
  (**không** `X-Api-Key`), expose `Retry-After`, `X-Request-Id`, max-age 10 phút; 401 / 429 vẫn mang ACAO; **`Vary: Origin` tường minh cho mọi
  phản hồi** (framework không tự thêm khi chỉ có một origin).
- **Header:** xóa `X-User-*`, `X-Internal-*`, `X-Gateway-*`, `X-Auth-*`, `X-Forwarded-*`, `X-Original-*`, `Forwarded`, `X-Real-IP`, `X-Client-IP`, `Cookie`
  của client; YARP đặt lại `X-Forwarded-For` từ IP thật. `X-Request-Id` nhận nếu khớp `[A-Za-z0-9._-]{1,64}` (đúng một header), ngược lại sinh mới;
  = `traceId`. Phản hồi bỏ `Server` / `X-Powered-By` / `X-Internal-*`; thêm `nosniff`, `Referrer-Policy: no-referrer`, `X-Frame-Options: DENY`; CSP
  `default-src 'none'; frame-ancestors 'none'` **chỉ** route proxy; lỗi Gateway `no-store`. Body ≤ 32 KB (413). Timeout cluster 10 s; đích lỗi →
  502 / 503 / 504 ProblemDetails không lộ host / cổng / exception.
- **Log:** một dòng truy cập mỗi request: method, **tên route YARP** (không đường thô, **không query**), mã, thời gian, danh tính (`user:<Guid>` /
  `apikey:ewk_<keyId>`), **IP đã che** (IPv4 /24, IPv6 /48), request id, lý do nội bộ khi bị chặn. `Yarp` / `Microsoft` / `System.Net.Http` ≥ Warning
  (ở Information YARP log URL kèm query — có test đối chứng). HttpClient introspect `RemoveAllLoggers()`; khóa nội bộ chỉ log "configured".
- **Đã chạy end-to-end** (2026-11-08):
  - 3a: 13/13 khởi động xấu (Gateway + Identity) → mã 1, đúng một FTL, giá trị 0 lần; `INTERNAL_API_KEY` rỗng → Gateway 503 cho key, Identity 404
    endpoint; 21/21 route (số route lúc đó, nay 25) qua cổng 5000; 12 đường bị từ chối cùng một hash 404; Kestrel giải mã + rút gọn `..` / `%2e%2e` **trước** routing, `%2F`
    giữ nguyên → 404; body 33 KB → 413 (cả chunked); CORS / header đúng; rò rỉ log 0 (có đối chứng).
  - 3b (hạn mức NÂNG CAO qua biến shell cho luồng chức năng; MẶC ĐỊNH cho 429): E1–E6 bằng key → 1 introspect; key thu hồi → 200 tới +59,4 s,
    **401 lúc +60,5 s**; key lạ gọi lại trong 10 s không introspect; **100 request song song cùng key mới = 1 introspect**; token 1 phút → **401 ở
    Gateway lúc +89,2 s**; token đã thu hồi (đổi vai trò) → E-route 200 (đúng giới hạn §3), `/me` 401 từ Identity; auth-strict lần 21 / data ẩn danh
    lần 241 → 429; dừng Identity → key mới 503 + `Retry-After: 5`, key đã cache 200 tới hết TTL (+59,9 s), JWT / ẩn danh 200, `/me` 502 sạch;
    introspect gọi thẳng 5001 không khóa / khóa sai → 401; rò rỉ log 0 (khóa JWT + `INTERNAL_API_KEY` đếm TRONG container).
  - Sau 3b: `Retry-After` = 60 trong container (auth-strict, data), đặt lại sau +61,2 s; VmRSS 101,8 MiB sau khởi động → 129–145 MiB qua 6 đợt
    2000 request có 429 — **đi ngang** (`docker stats` 34 → 61–76 MiB).
  - Dữ liệu thử chỉ `@test.invalid`, dọn bằng `DELETE` có điều kiện; `alert_db` / `environmental_db` / `notification_db` (và `identity_db` sau dọn)
    trước / sau giống hệt.
- **Quy trình kiểm container (bài học):** **đếm rò rỉ log TRƯỚC khi tạo lại / dừng container** (3b mất log của gateway giai đoạn đầu vì
  `--force-recreate`, phải chạy bù). Đếm khóa thật TRONG container từ biến môi trường của nó, chỉ in con số. Thay tạm một service (ví dụ Identity
  token 1 phút) bằng `docker compose run -d --no-deps --use-aliases -e ...` để service khác vẫn gọi được tên DNS; lưu `docker logs` của container
  tạm trước khi xóa.
- **TODO:** RS256 (bỏ khóa chung); rate limit dùng chung nhiều instance (Redis); TLS + HSTS ở production; ngoại lệ CSP cho trang Swagger (Phase 3);
  `last_used_at` / thống kê sử dụng API key (Identity Tầng 3); đo bộ nhớ limiter theo số phân vùng thật (nhiều IP); nếu Environmental bật JWT thì
  xem lại việc Gateway xóa `Authorization`.

## Đồng bộ subscription Identity → Notification (Phase 2 — đã xong)

Thiết kế + quyết định + kết quả: `docs/subscription-sync-design.md` (§12 quyết định, §13 kết quả Bước 2). Thay thế `docs/identity-api-design.md` §9.

- **Snapshot theo người dùng:** mỗi người một event `UserSubscriptionsSnapshot` mang toàn bộ trạng thái đang hiệu lực, luôn thay thế bản trước. `Email` và
  `DisplayName` là null khi danh sách rỗng (không cần thì không đưa lên bus). `RuleIds = null` = mọi luật.
- **Outbox theo trạng thái (Identity):** không có bảng outbox. `users.version` tăng trong cùng giao dịch với mọi thay đổi liên quan; việc cần gửi là
  `published_version < version` (index `ix_users_unpublished`). `SubscriptionSnapshotPublisherService` đọc user + subscription trong **một câu lệnh** (một
  ảnh MVCC), publish rồi mới đánh dấu. API không bao giờ chạm bus. Lỗi broker: dừng lượt, lùi 1 s → gấp đôi → tối đa 60 s, không đánh dấu.
- **`Mandatory = true` + publisher confirm:** RabbitMQ vứt bỏ âm thầm message không có binding mà vẫn xác nhận thành công. Có cờ này thì message không
  route được ném `MassTransit.MessageReturnedException`, không đánh dấu, lượt sau thử lại, nên thứ tự khởi động Identity / Notification không quan trọng.
- **Cổng Version (Notification):** bảng `subscription_sync_state(user_id, version)`; `INSERT ... ON CONFLICT ... WHERE version < EXCLUDED.version` là bước đầu của
  một giao dịch (lỗi ở bước sau hoàn tác cả Version). Trùng hoặc cũ hơn thì không làm gì. Queue riêng **`notification-user-subscriptions`** (retry 1/5/15/30/60 s
  chỉ cho lỗi DB, partition theo `UserId`).
- **Read model không bao giờ `DELETE`:** dòng không còn trong snapshot được "về hưu" (`enabled=false`, email và tên rỗng), **giữ `id`**. `notifications.subscription_id`
  là FK `NO ACTION` và cooldown tính theo `subscription.Id`, nên xóa rồi tạo lại sẽ lỗi FK hoặc né được cooldown. Cùng giao dịch hủy delivery `pending` / `failed`
  của vùng không còn đăng ký (`abandoned`).
- **Dữ liệu hỏng (consumer mỏng, log Warning đã làm sạch, không throw, §3.4):** bỏ cả snapshot khi `UserId` rỗng, `Version < 1`, quá số vùng, email sai mà có mục;
  bỏ riêng mục khi vùng / mức lạ, trùng vùng, `RuleIds=[]`; Guid luật lạ chỉ bỏ Guid đó, rỗng sau lọc thì bỏ cả mục (`RecipientSelector` coi danh sách rỗng là MỌI
  luật); `Active=false` kèm danh sách thì coi như rỗng.
- **Allowlist domain ở cửa gửi (`MimeMessageFactory`, cả consumer lẫn sweeper):** rỗng = không gửi cho ai; `*` chỉ hợp lệ khi `Smtp:Host` là `mailhog` / `localhost`, SMTP
  thật mà `*` thì từ chối khởi động. Ngoài danh sách → delivery `rejected`, thông báo in-app vẫn có.
- **Cấu hình — chỉ tên, không có bí mật mới:**

  | `.env` | Ánh xạ | Ghi chú |
  |---|---|---|
  | `IDENTITY_SUBSCRIPTION_SYNC_ENABLED` | `Identity__SubscriptionSync__Enabled` | mặc định bật |
  | `IDENTITY_SUBSCRIPTION_SYNC_INTERVAL` | `Identity__SubscriptionSync__PollInterval` | mặc định 5 giây |
  | — | `Identity:SubscriptionSync:BatchSize`, `PublishTimeout`, `MaxBackoff` | `appsettings.json`; 100 / 5 s = tối đa 20 user/giây |
  | `NOTIFICATION_ALLOWED_EMAIL_DOMAINS` | `Notification__Recipients__AllowedDomains` | compose mặc định `*` (SMTP là MailHog); `appsettings.json` rỗng |
  | `NOTIFICATION_SEED_ENABLED` | `Notification__Seed__Enabled` | mặc định `false` |

- **CLI (chỉ cần DB, không cần khóa JWT, không chạm RabbitMQ):** `docker compose run --rm --no-deps identity-api --republish-subscriptions [--dry-run]`. **Tăng `version`** của
  mọi user (đặt `published_version = 0` không đủ: Notification sẽ bỏ qua vì cùng Version); publisher của service đang chạy gửi theo giới hạn tốc độ. Thoát 0 / 1 (lỗi DB) / 2 (usage),
  output không có email. Lần đầu triển khai không cần CLI.
- **Phục hồi:** Notification mất hoặc lệch dữ liệu → chạy CLI. Message trong `..._error` → chạy CLI thay vì chuyển tay (message chứa email, **hỏi trước khi purge**). Khôi phục `identity_db` từ
  bản sao lưu làm `version` thụt lùi nên Notification bỏ qua → `DELETE FROM subscription_sync_state` ở `notification_db` (chỉ bảng này) rồi chạy CLI.
- **Thử đột biến:** 41 đột biến, 40 đỏ; N22 sống, là tương đương (`IsValidEmail` chặn địa chỉ nhiều `@` trước allowlist).
- **Đã chạy end-to-end** (2026-11-08):
  - 3a: Identity chạy trước khi có queue → `published_version` không tăng, Warning có số user chờ; bật Notification → queue tạo sau 3,5 s, đồng bộ xong sau 8,1 s (chủ yếu chờ khoảng lùi).
    Seed `3 → 0` qua 2 lần restart. `*` + SMTP thật → mã 1, đúng một FTL. Rò rỉ log 0, có đối chứng.
  - 3b (qua Gateway tới MailHog, vùng thử Đà Nẵng): `aqi=162` + `humidity=92` → người đăng ký warning 2 mail, người chỉ critical / khác vùng / không chọn vùng 0; phát lại ×3 không gì mới; xóa rồi tạo
    lại giữ nguyên id, đợt mới trong 60 phút → 2 `suppressed`, 0 mail; về hưu → 0 mail, email và tên rỗng; vô hiệu hóa → 0 mail, bật lại → nhận lại cùng id; đổi tên → mail kế tiếp có tên mới.

    | Độ trễ (ms, đo ở client, độ phân giải ≈ 300 ms) | Mẫu | Nhỏ nhất | Trung vị | Lớn nhất |
    |---|---|---|---|---|
    | PUT → dòng xuất hiện | 8 | 369 | 2419 | 5174 |
    | Xóa → về hưu | 8 | 581 | 2010 | 4642 |
    | Vô hiệu hóa → tắt hết | 5 | 541 | 3133 | 4935 |
    | Bật lại → bật hết | 5 | 544 | 2107 | 4718 |

  - 3c: RabbitMQ sập khoảng 2,5 phút → API vẫn 200, 2 dòng Warning; bật lại → số chờ về 0 sau **54,9 s** (chủ yếu chờ khoảng lùi), Notification có bản mới nhất. Notification tắt → queue giữ 4 message, bật lại
    áp đúng bản cuối. Publish tay 11 message (bản cũ, trùng, rác theo §3.4): đúng từng ca, 0 retry, 0 Fault, không có `_error`. CLI với `BatchSize=5`: 14 user gửi theo đợt **5 / 5 / 4**, 12,3 s; xóa
    `subscription_sync_state` của một user rồi chạy CLI → phục hồi, cùng id. Rò rỉ log 0, có đối chứng.
  - Dữ liệu thử chỉ `@test.invalid`, dọn bằng `DELETE` có điều kiện; bốn database về đúng baseline (ngoại lệ: 3 dòng seed `enabled=false`).
- **TODO:**
  - **BẮT BUỘC trước SMTP thật hoặc triển khai công khai:** xác minh email (snapshot thêm `EmailVerified`, cần thêm route ở Gateway; thiết kế §7 phương án b).
  - Liên kết hủy đăng ký trong mail (trang `/subscriptions` của frontend đã có).
  - ~~CI không khai báo `postgres` / `rabbitmq`~~ **đã xử lý 2026-12-01** (`0f80da6`): service container + job frontend (mục CI). Còn: xác nhận xanh trên GitHub sau khi push.
  - Phase 3: health check riêng báo Degraded khi backlog tồn tại quá một ngưỡng thời gian.
- **Bài học vận hành:**
  - Khi environmental-api tắt, số đo tay vào queue durable `environmental-measurement-recorded` và tạo backlog (3b để lại 21 message). Dùng `tools/publish-event.mjs alert|composite`
    thay vì `measurement`; hoặc peek (`ack_requeue_true`) xác nhận rồi mới purge đúng queue đó.
  - Test chạy tiến trình thật hoặc host thật **phải** đặt DB và broker riêng hoặc trỏ vào đích không tồn tại, không bao giờ rơi về `appsettings.json`. Sự cố N17: đột biến tắt validator làm worker khởi
    động thật trong test, chạy 60 s trên `notification_db` và vhost `/`, đổi 3 dòng seed và tạo queue. Nay `IdentityProcess`, `IdentityApiFactory`, `EnvironmentalApiFactory` và test tiến trình của Notification đều
    trỏ đích không tồn tại hoặc database + vhost riêng, có test chứng minh.

## Notification API (Phase 2 — đã xong)

Thiết kế + quyết định + kết quả: `docs/notification-api-design.md` (§12 quyết định, §13 Bước 2, §14–§16 Bước 3). Nằm trong `EnviroWatch.Notification.Worker` (chủ duy nhất của `notification_db`);
MassTransit, sweeper và bootstrap giữ nguyên thứ tự, Kestrel start sau cùng.

- **Test:** phần API của `EnviroWatch.Notification.Worker.Tests` (257 test): unit thuần, `WebApplicationFactory` ở `Production`, Postgres thật (kèm `EXPLAIN` 200 000 dòng), tiến trình thật trên database
  `notification_test_<guid>` + vhost `envirowatch-test-<guid>`. Thử đột biến: 64, 63 đỏ, 1 sống là tương đương (J07, design §13.2). `WebApplicationFactory` **có** chạy khối bootstrap sau `Build()`, nên factory
  bắt buộc trỏ database test (thay cả `NpgsqlDataSource` và `DbContext`).
- **Cấu trúc:** `Domain/Inbox/` thuần (`InboxCursor`, `IInboxStore`, `InboxMapper` whitelist, `InboxService`), `Domain/InMemory/InMemoryInboxStore`, `Data/PostgresInboxStore`, `Hosting/` (`InboxEndpoints`, `ProblemResults`,
  `ResponseModels`, `ApiResponseHeadersMiddleware`), `Hosting/Security/JwtSetup`, `JwtOptions.cs`. `IInboxStore` tách khỏi `INotificationStore`; mọi phương thức nhận `userId` ở tham số đầu, `userId` chỉ từ claim `sub`.
- **Endpoint** (mọi vai trò đã đăng nhập; nội bộ `/api/v1/notifications...`, qua Gateway `/api/notifications...`, policy `account`):

  | Endpoint | Ghi chú |
  |---|---|
  | `GET /api/notifications` | Keyset cursor, `limit` mặc định 20, tối đa 50; `unread=true\|false`; sắp theo `created_at` (thời điểm đến), mới nhất trước |
  | `GET /api/notifications/unread-count` | Trần đếm 1000 + cờ `capped` |
  | `POST /api/notifications/{id}/read` | Idempotent, giữ `readAt` lần đầu; trả thông báo |
  | `POST /api/notifications/read-all` | Thân `{"upTo":"<id>"}` **bắt buộc**: thông báo đến sau mốc không bị đánh dấu; trả `{marked}` |

- **Phản hồi:** DTO whitelist, không có Guid vùng, email, user id, subscription id (vùng theo slug / tên từ `RegionCatalog`, luật từ `AlertRuleDisplay`). Id lạ, id của người khác, id sai định dạng, `upTo` của người khác: cùng 404, **thân giống hệt**.
  `Cache-Control: no-store` + `X-Content-Type-Options: nosniff` trên mọi phản hồi `/api`. Thân tối đa 4 KB.
- **Bảng:** 2 index keyset `ix_notifications_user_created`, `ix_notifications_user_unread_keyset` (bootstrapper tạo; index cũ `ix_notifications_user_unread` đã bỏ). Thông báo in-app vẫn tạo khi mail `suppressed`.
- **Cấu hình và khóa:**

  | `.env` / khóa | Ánh xạ | Ghi chú |
  |---|---|---|
  | `JWT_SIGNING_KEY` (bí mật), `JWT_ISSUER`, `JWT_AUDIENCE` | `Jwt__*` | CÙNG biến với Identity / Gateway. **Rỗng:** API tắt (404), consumer vẫn chạy, đúng một Warning. **Yếu / placeholder:** thoát mã 1 + đúng một dòng FTL, cả đường email chết (chấp nhận: Identity / Gateway cùng khóa cũng không chạy) |
  | `NOTIFICATION_API_PORT` | cổng host | Mặc định 5003 |
  | — | `RabbitMq:VirtualHost` | Mặc định `/`, compose không đặt; dùng cho test tiến trình thật |

- **JWT:** sao chép tham số và quy tắc khóa của Identity / Gateway (HS256, iss, aud, skew 30 s, `sub` Guid, `role` hợp lệ; không có `token_version`). `NotificationIdentityCrossCheckTests` + bộ ca chung `JwtKeyCorpus` (IntegrationTests) đỏ nếu lệch. Không tin header danh tính.
- **Frontend làm đúng khuyến nghị:** thăm dò `unread-count` mỗi 60 s, dừng khi `document.hidden`, chỉ một tab đại diện, tôn trọng `Retry-After`. Một tab thăm dò 30 s chỉ tốn 1,7 % ngân sách 120 / phút; khoảng 55 tab mới chạm trần (giả định 10 thao tác / phút).
- **Đã chạy end-to-end** (Bước 3a–3c, 2026-11-08): khóa JWT thật; qua Gateway và cổng 5003; IDOR hai chiều 404 giống từng byte; token 60 s → 401 lúc +90,1 s; 120 yêu cầu → 429, `Retry-After` 60; `read_at` khớp DB 183/183; EXPLAIN không Seq Scan; rò rỉ log 0 có đối chứng; bốn database về baseline.

## Frontend (Phase 2 — đã xong)

Thiết kế + quyết định + kết quả: `docs/frontend-design.md` (§10 đã chốt, §12–§17 kết quả từng bước). Hợp đồng API: `docs/frontend-handoff.md`.

- **Phiên bản:** `vue` 3.5.44, `vue-router` 4.6.4, `leaflet` 1.9.4, `uplot` 1.6.32; dev: `vite` 8.3.5, `@vitejs/plugin-vue` 6.0.10, `typescript` 6.0.3 (strict), `vue-tsc` 3.3.13, `vitest` 5.0.5,
  `@vue/test-utils` 2.5.1, `jsdom` 30.1.3, `@playwright/test` 1.64.1, `@types/leaflet` 1.9.22. **Đúng 13 package, ghim chính xác** (không `^`), chính sách **bản ≥ 14 ngày tuổi**. **Không** Pinia, ESLint, axios.
  Node ≥ 24.15. Cài bằng `npm ci --ignore-scripts`. E2E dùng Edge / Chrome có sẵn (`channel`), **không** `playwright install`.
- **Cấu trúc `frontend/`:** `src/api/` (`client.ts` là nơi duy nhất gọi `fetch`), `src/auth/` và `src/notifications/` (TS thuần), `src/ratelimit/`, `src/data/`, `src/map/`, `src/chart/`, `src/app/`, `src/router/`, `src/composables/`, `src/components/`,
  `src/views/`; `tests/` (`unit/`, `component/`, `fakes/`, `fixtures/`, `helpers/`); `e2e/` (xem `e2e/README.md`); `nginx/`, `Dockerfile`.
- **Cấu hình — chỉ giá trị công khai:**

  | Biến | Nơi đặt | Ghi chú |
  |---|---|---|
  | `VITE_API_BASE_URL` | `frontend/.env` khi `npm run dev`; build arg khi Docker | Origin của Gateway; nằm trong bundle |
  | `FRONTEND_API_ORIGIN` | `.env` gốc → compose | Giá trị của build arg `VITE_API_BASE_URL`, mặc định `http://localhost:5000`. Đổi thì phải build lại |
  | `FRONTEND_PORT` | `.env` gốc → compose | Mặc định 5173; đổi thì đổi `GATEWAY_CORS_ORIGIN` |

  ⚠️ `envDir` là `frontend/`: **không bao giờ** trỏ về `.env` gốc (mọi `VITE_*` đi thẳng vào bundle).
- **Chạy:** dev `cd frontend && npm run dev` (`strictPort`: cổng 5173 bận thì báo lỗi, không nhảy cổng khác). Docker `docker compose up -d frontend` (thêm `--build` khi đổi mã); service không có `depends_on`, Gateway phải được bật riêng.
- **Test:** `npm test` (**829** test, 27 file, đếm 2026-12-01), `npm run typecheck` (vue-tsc), `npm run build`. JS ban đầu trên đường truyền 47,65 KB gzip (130,37 KB chưa nén); image 90,8 MB.
- **E2E (Playwright, 39 test / 29 file, gồm `s01`–`s07` chỉ chạy với `E2E_PG_CONTAINER=envirowatch-st-postgres`, không nằm trong `dotnet test`):** `cd frontend && npx playwright test e2e/<spec>`, `E2E_CHANNEL=chrome` để đổi trình duyệt. Cần stack chạy (frontend, gateway, identity-api, environmental-api, notification-worker, postgres, rabbitmq, mailhog); dữ liệu
  chỉ `@test.invalid`, dọn theo `e2e/README.md`; đặt `TMP` / `TEMP` / `npm_config_cache` vào `.tmp/`. Lượt chức năng nâng hạn mức bằng biến shell `GATEWAY_RATE_*`; B3, B10 chạy ở hạn mức mặc định; B7 cần Identity tạm `Jwt__AccessTokenLifetime=00:01:30` và `E2E_SHORT_TOKEN=1`.
- **Xác thực:** phiên trong `localStorage` (`ew.session`; rủi ro XSS đã chấp nhận, Q9). Làm mới **đúng một lần giữa các tab** bằng Web Locks `ew-refresh`, dự phòng hợp đồng thuê `ew.refresh.lease` (đã đo: 3 tab = 1 POST ở cả trình duyệt lẫn log Gateway).
  Làm mới chủ động khi token còn ≤ 60 s. **Chỉ `401 invalid-refresh-token` mới kết thúc phiên.** Request bị 401 được thử lại **đúng một lần**. Đăng xuất / đổi tài khoản lan sang tab khác qua sự kiện `storage`; đổi người thì tab cũ tải lại, không lộ dữ liệu người trước.
  ⚠️ Không giảm thời hạn access token xuống ≤ 60 s mà không đổi cửa sổ làm mới: khi đó mọi request đều làm mới (đã thấy ở token 60 s).
- **Thăm dò thông báo:** `unread-count` mỗi 60 s, **một tab đại diện** (khóa `ew-poll-unread`, chỉ tab đang hiện, dự phòng `ew.poll.leader`), tab khác nhận qua `BroadcastChannel('ew-unread')`; 429 thì chặn cả scope. Danh sách hộp thư **không tự thu**: số tăng thì hiện nút
  **"N new notifications — Refresh"** trong vùng `aria-live`. Mỗi lần hộp thư tải, danh sách và `unread-count` được lấy **song song** làm mốc (cập nhật huy hiệu và phát sang tab khác); `localStorage` không phải nguồn số mốc.
- **CSP (`frontend/nginx/security-headers.conf`) và bài học:**
  - `img-src 'self' data: https://tile.openstreetmap.org`: Leaflet 1.9.4 gán GIF `data:` khi hủy / gỡ tile. `data:` trong `img-src` không chạy được script và không có đường ra mạng (`connect-src` vẫn chặn), nên điều kiện Q9 (CSP vẫn chặn XSS đọc token) còn nguyên. **Không** thêm `https:`, `*` hay nguồn khác; **không** nới `script-src`, `style-src`, `connect-src`.
  - Trong nginx, `add_header` ở `location` **ghi đè** header cấp `server`: mọi `location` phải `include security-headers.conf`; luôn kiểm cả đường 404.
  - `Referrer-Policy` **không được** là `no-referrer` (tile OSM cần Referer); đang dùng `strict-origin-when-cross-origin`.
  - gzip bật ở nginx cho JS, CSS, JSON, SVG. `connect-src` của CSP và `VITE_API_BASE_URL` dùng **chung một build arg**, không đặt riêng.
- **Thông báo lỗi (bài học d3, `docs/frontend-design.md` §17.12):** lỗi chỉ được xóa khi **lần tải cùng nguồn thành công** (`useFeedback.report(error, source)` + `resolve(source)`), không xóa trước khi có kết quả (tránh nhấp nháy). Lỗi của thao tác khác và thông báo 429 không bị lần tải nào xóa.
- **Thử đột biến:** frontend 301 đột biến, 299 đỏ, 2 sống là tương đương (M22b, M18); cùng các đợt .NET đã ghi ở các mục trên (273, 267 đỏ, 6 tương đương) tổng **574 đột biến, 566 đỏ, 8 sống đều tương đương**.
- **Đã chạy end-to-end** (Bước 3a–3c, 2026-11-09, Edge và Chrome, stack thật): 25/25 route khớp fixture, 0 lệch khóa; B1–B15 đạt; CSP 0 vi phạm trên 9 màn hình; đăng ký → cảnh báo thật → huy hiệu hai tab (54–60 s, một tab thăm dò) → mail; hộp thư so từng dòng với DB 29/29; IDOR 404 giống id không tồn tại; rò rỉ log 0 có đối chứng; dọn về đúng baseline. Trình duyệt headless; kịch bản ẩn danh và hiệu năng (`c06`) chỉ chạy trên Edge.

## Ghi nguồn dữ liệu trên frontend (2026-12-01, commit `ac97e03`)

Nghĩa vụ giấy phép. `frontend/src/components/DataAttribution.vue`: `<footer aria-label="Data sources">` chung mọi trang, gắn ngay sau `<main>` trong `App.vue`, đúng 3 dòng:

1. Open-Meteo (link `https://open-meteo.com/`), giấy phép CC BY 4.0 (link `https://creativecommons.org/licenses/by/4.0/`); World Air Quality Index Project (link `https://aqicn.org`) và các cơ quan môi trường gốc của trạm đo.
2. Giá trị đã được EnviroWatch xử lý: làm tròn để hiển thị, gộp trong biểu đồ lịch sử, phân loại mức.
3. Hướng gió, điểm cháy, độ ồn **luôn** là mô phỏng; ở chế độ Simulated hoặc khi nguồn lỗi thì giá trị khác cũng mô phỏng; nhãn `source` trên từng số đo cho biết nguồn.

- Link mở tab mới, `rel="noopener noreferrer"`. OpenStreetMap đã ghi nguồn trong control attribution của Leaflet (`mapController.ts`), không lặp lại.
- ⚠️ **Không viết chữ viết tắt "WAQI" trong giao diện:** lần quét bí mật trên bundle (`docs/frontend-design.md` §15.5) dùng đúng chuỗi đó; test `attribution.test.ts` đỏ nếu có.
- Tương phản: chữ `--muted` #5f6b7a trên `--bg` #f4f7fa = 5,05:1; link `--brand` #1f3864 = 10,80:1.
- Test: `tests/component/attribution.test.ts` (6) + 1 trong `appShell.test.ts`. Bundle JS ban đầu +1,04 KB (+0,47 KB gzip). Không đổi CSP, không thêm package.
- README mục *Data sources and attribution* ghi thêm các EPA gốc của trạm WAQI.

## Kiểm toàn hệ thống (Phase 3 — đã xong, 2026-11-09)

Kế hoạch + tiêu chí đặt trước + kết quả từng lượt: `docs/system-test-plan.md` (§5). Chạy cả 10 container cùng lúc trên project riêng `envirowatch-st` (volume riêng, stack chính dừng), luồng thật từ Ingestion tới giao diện, **không** dùng `publish-event`. `diff` baseline của stack chính rỗng sau mỗi lượt.

| Kịch bản | Kết quả |
|---|---|
| Khởi động nguội | `/health` 24 s; chu kỳ đầu 364/364; 0 container thoát |
| Postgres / RabbitMQ / backend chưa sẵn sàng | Tự phục hồi không cần thao tác tay |
| Luồng thật Hà Nội (Edge, Chrome) | Tổng L1–L4 0,49–1,87 s; 2 mail, 2 thông báo; không trùng sau ≥ 5 chu kỳ; tắt kịch bản 2 `resolved`, 0 mail |
| 28 vùng × 13 metric | 364/364 khớp API, hai database, giao diện; `display` 0 ô lệch so với `toFixed` |
| RabbitMQ dừng 60 s; dừng `notification-worker`; dừng `gateway` | Không mất, không trùng; không đăng xuất; 0 lần `POST /auth/refresh` thừa |
| Dừng sạch; Live một chu kỳ | Mọi service mã 0; 364 số đo, 0 `simulated-fallback` |

**Các sửa đã làm trong đợt này:** healthcheck RabbitMQ dùng `check_port_connectivity` (`ping` báo `healthy` trước khi cổng AMQP mở 8–9 s); `Ingestion:InitialDelay` + `depends_on` `alert-worker`, `environmental-api`; `restart: on-failure:20` cho 6 service ứng dụng; bootstrap DB lỗi → **mã 1 + đúng một dòng FTL** (`DatabaseBootstrap`, chuỗi kết nối và mật khẩu đã che); `display` khớp `toFixed`; lỗi tải chỉ xóa khi cùng nguồn thành công.

## Giới hạn đã biết

- **Ingestion — chu kỳ đầu ở lần triển khai đầu (H2):** RabbitMQ bỏ âm thầm message không có binding, nên Ingestion nối bus trước Alert / Environmental thì mất cả chu kỳ (đã thấy 0/364, `docs/system-test-plan.md` §5.3). Giảm bằng healthcheck `check_port_connectivity`, `depends_on` và `Ingestion:InitialDelay` (30 s trong compose); đó là khoảng chờ cố định, không bảo đảm queue đã bind.
- **Ingestion — publish treo khi broker sập (H4, đã chấp nhận):** chu kỳ chờ tới khi broker về (đã đo 108 s), không báo lỗi; số đo mang timestamp lúc bắt đầu poll. Sau đó các chu kỳ dồn chạy sát nhau.
- **Alert — mất `AlertTriggered` khi publish lỗi sau khi đã ghi DB:** `active_alerts` được ghi trước, publish sau, không có outbox. Publish lỗi thì retry MassTransit thấy alert đã active nên không raise lại, event mất cho tới khi đợt đó resolve. Chưa tái hiện được tất định (`docs/system-test-plan.md` R5).
- **Alert chưa chặn số đo có timestamp tương lai** (Environmental chặn quá now + 5 phút); Ingestion luôn dùng thời điểm poll nên chỉ
  message thủ công hoặc lệch đồng hồ mới gây ra. Đã thấy thật ở 3c: một message thủ công +10 phút bị Environmental bỏ nhưng nằm trong
  `alert_db.region_readings` cho tới khi số đo mới hơn ghi đè. Hướng sửa gợi ý: thêm cùng dung sai 5 phút vào consumer của Alert.
- Queue durable của worker đang tắt vẫn nhận message (ví dụ `alert-measurement-recorded` tích 2918 message trong 3a/3b) và worker xử lý
  dồn khi bật lại — đúng thiết kế, nhưng phải tính tới khi kiểm chứng một service riêng lẻ.
- Các service dùng Npgsql in `Cannot load library libgssapi_krb5.so.2` lúc kết nối lần đầu (image không có GSSAPI) — vô hại, kết nối vẫn chạy.
- `docker compose up` tạo lại container `postgres` mỗi lần (dữ liệu trong volume vẫn còn) — chưa tìm nguyên nhân.
- **Identity — HS256 dùng khóa chung:** mọi nơi kiểm token (Identity, rồi Gateway / Environmental khi bật) đều giữ khóa có thể **phát hành**
  token. Hướng nâng cấp: RS256.
- ~~Identity — introspect API key chưa kiểm trong container~~ **đã xong** cùng Gateway (3b: thu hồi +60,5 s, 100 song song = 1 introspect).
- **Identity — access token sống tối đa 15 phút sau logout:** đánh đổi có chủ đích (logout một thiết bị không đăng xuất thiết bị khác);
  Gateway / Environmental (khi bật JWT) không có DB của Identity nên token của người bị vô hiệu hóa cũng còn dùng được ở đó tối đa 15 phút.
- **Identity — thời gian phản hồi email lạ / sai mật khẩu chỉ đo cục bộ ở client** (40 mẫu mỗi nhóm, localhost, một máy, chỉ cổng 5001:
  trung vị 257 / 254 ms, p95 287 / 275 ms) — số đo thực nghiệm, không phải chứng minh. Log của container tạm ở ca hạn token 1 phút (3b)
  bị xóa theo `--rm` nên không được đếm rò rỉ.
- **Gateway — `token_version`:** Gateway không có DB của Identity; token đã thu hồi (đổi mật khẩu / vai trò, vô hiệu hóa) vẫn qua Gateway tới
  khi hết hạn (≤ 15 phút 30 giây). Với E-route chỉ đổi được **hạn mức tầng user** (dữ liệu vốn công khai); mọi route Identity cần đăng nhập vẫn
  do Identity kiểm `token_version`; route `notif-*` không ai kiểm (xem Notification API). Đã thấy thật ở 3b.
- **Gateway — đi vòng ở dev:** cổng 5001 / 5002 / 5003 publish ra host nên bỏ qua được allowlist, rate limit, CORS, kiểm API key. Identity vẫn tự kiểm JWT,
  endpoint nội bộ vẫn cần khóa nội bộ; Environmental vốn công khai. Production: chỉ publish cổng Gateway.
- **Gateway — HS256 khóa chung:** Gateway giữ khóa **phát hành** được token (như Identity). Hướng nâng cấp RS256.
- **Gateway — rate limit trong bộ nhớ, một instance:** restart xóa bộ đếm; nhiều instance thì mỗi cái đếm riêng.
- **Gateway — mọi client từ host dev chung một IP** (`172.18.0.x`, gateway của bridge Docker Desktop) → chung mọi phân vùng IP; NAT thật (phòng
  lab) cũng vậy (lý do hạn mức mặc định cao hơn đề xuất ban đầu).
- **Gateway — thân chunked quá lớn** (không Content-Length) để lại MỘT dòng `ERR ... Unexpected end of request content` vô hại ở service đích
  (YARP đã bắt đầu chuyển tiếp khi Kestrel cắt ở 32 KB); client vẫn nhận 413. Quyết định: không đệm trước thân request.
- **Gateway — bộ nhớ limiter theo số phân vùng thật chưa đo:** mới đo bảng phân vùng (< 50 MB cho 100 000 mạng, đo thô trong test) và RSS với
  một IP (đi ngang 129–145 MiB).
- **Gateway — HTTP thuần ở dev:** cần TLS + HSTS ở production. CSP `default-src 'none'` sẽ chặn trang Swagger (Phase 3) — cần ngoại lệ.
  `AllowedHosts` dev là `*` (`GATEWAY_ALLOWED_HOSTS`); production phải liệt kê host.
- **Test log + Serilog:** `UseSerilog` trong Common gán logger tĩnh `Log.Logger`; test kiểm log phải chạy trong collection không song song.
- **Identity — đăng ký trùng trả 409** (dò được email đã đăng ký).
- **Đồng bộ subscription — nhất quán sau:** đổi subscription có hiệu lực sau tối đa khoảng 5 s + độ trễ queue; vô hiệu hóa tài khoản không có hiệu lực tức thì ở Notification. Khi Identity hoặc
  RabbitMQ sập, cảnh báo vẫn gửi theo bản cũ.
- **Chưa xác minh email:** ai cũng đăng ký được địa chỉ của người khác. Allowlist domain chỉ chặn mail ra ngoài danh sách, không phân biệt được người thật trong cùng domain; trần lý thuyết 110 mail/giờ/nạn
  nhân (10 vùng × 11 luật, cooldown 60 phút). Với MailHog không có mail nào rời khỏi máy.
- **`notification_deliveries.recipient` giữ email** làm nhật ký gửi, kể cả sau khi người dùng hủy hoặc bị khóa; chưa có retention.
- **Email trong `notification-user-subscriptions_error`** (thân message) tồn tại cho tới khi được xóa.
- **Giả mạo trên bus:** ai publish được vào broker thì thêm được người nhận; dev dùng `guest`, mọi service chung vhost `/`. Production: mỗi service một user RabbitMQ quyền tối thiểu.
- **Khôi phục `identity_db` từ sao lưu** làm `version` thụt lùi; cần thao tác tay (mục Đồng bộ subscription, Phục hồi).
- **Log `ERR` của MassTransit khi publish bị trả lại:** một dòng `S-FAULT` kèm stack trace mỗi lần thử lại (khoảng lùi tối đa 60 s), không có dữ liệu nhạy cảm. Cam kết "tối đa một Warning mỗi phút" chỉ áp cho log của service.
- **`/health` chỉ phản ánh lần nối bus đầu tiên:** Identity, Environmental, Notification trả 503 cho tới khi bus nối được lúc khởi động; sau đó vẫn 200 khi RabbitMQ sập (kiểm toàn d1). Hợp lý cho liveness; giám sát backlog bằng số user có `published_version < version`.
- **Nhiều instance publisher** chỉ gửi trùng (Notification bỏ qua nhờ Version), không phân chia việc.
- **Không có mail "đã hết cảnh báo"** (không có `AlertResolved`).
- **Notification API — `token_version`:** token đã thu hồi đọc / đánh dấu đã đọc được thông báo của chính chủ tới khi hết hạn, ≤ 15′30″ (đo được 931,6 s sau `iat`). Mọi việc khác của tài khoản vẫn do Identity kiểm.
- **Notification API — thời gian 404:** không phát hiện chênh lệch giữa id lạ và id của người khác ở quy mô đã đo (localhost, bảng 183 dòng), nhưng điều đó **không** chứng minh là không phân biệt được; bảo vệ thật là thân 404 giống hệt.
- ~~**Notification API — N4**~~ **đã bác bỏ trên trình duyệt thật** (2026-11-09): khoảng 51 ms chỉ do cách client kiểm thử ghi header và body thành hai lần TCP; Edge và Chrome chênh trung vị POST so với GET 0,35 ms (n = 150 / nhóm, ngưỡng đặt trước < 10 ms là bác bỏ).
- **Notification API — khác:** không có push (Vue phải thăm dò); con trỏ không ký (chỉ mang vị trí); `/health` không phản ánh RabbitMQ sập sau khi đã chạy, cũng không phản ánh DB; HS256 khóa chung (như Gateway).
- **Bảng `notifications` tăng khoảng 4,3 GB / năm ở quy mô giả định** (đo được 1,3 KB / dòng kể cả index, 9 000 dòng / ngày). Retention (đã đọc > 90 ngày, tất cả > 180 ngày, xóa theo lô): **TODO Phase 3**, mới thiết kế.
- **Frontend — XSS đọc được token** trong `localStorage` (đã chấp nhận, CSP là lớp giảm thiểu).
- **Frontend — không có push:** độ trễ hiển thị thông báo tới khoảng 60 s, cộng chu kỳ Ingestion.
- **Frontend — token đã thu hồi** còn đọc được thông báo của chính chủ ≤ 15′30″ (mục Notification API); mất phản hồi của `/auth/refresh` buộc đăng nhập lại (server đã xoay token, lần sau bị coi là dùng lại).
- **Frontend — chưa có trong giao diện vì backend chưa có API:** `activeAlerts` luôn `null`, cảnh báo đang hoạt động, nhật ký cảnh báo, bảng nguồn dữ liệu.
- **Frontend — chưa kiểm:** ngắt đoạn biểu đồ trên dữ liệu thật (mới kiểm bằng phản hồi history giả lập, dữ liệu dev chỉ nằm trong một giờ); Firefox, Safari; tab bị ẩn thật (e2e mô phỏng `visibilitychange`); trình duyệt có giao diện.
- **Frontend — khoảng hở nhỏ của hộp thư:** thông báo đến đúng giữa hai lần đọc DB của hai yêu cầu song song (được đếm, chưa vào danh sách) thì không có nút Refresh, huy hiệu vẫn đúng.
- **`restart: on-failure:20`:** khóa cấu hình xấu thử lại với khoảng giãn dần (đo được 10 lần trong 90 s). Đã xác nhận `MaximumRetryCount=20` bằng `docker inspect`; chưa kiểm hành vi khi tới trần (hơn 10 phút). `docker stop` thủ công không bị bật lại.
- **Mã 139 còn xảy ra ở lỗi khởi động ngoài bootstrap DB:** ví dụ dừng service .NET trong lúc đang khởi động (`docs/system-test-plan.md` R11).
- **Gateway trả 502 chậm khi backend tắt:** 2,3–4 s, chưa rõ nguyên nhân (đo ở kiểm toàn a4).
- **CI chưa chạy e2e:** job frontend (typecheck, Vitest, build) đã vào CI từ 2026-12-01; Playwright e2e vẫn chạy tay. CI chưa được xác nhận xanh trên GitHub; cục bộ có timeout hạ tầng chập chờn (mục CI).

## Lưu ý khi build Docker

Repo có `.dockerignore` loại `**/bin/` và `**/obj/`. **Đừng xóa nó.** Các Dockerfile .NET dùng
`COPY src/... src/...` rồi `dotnet publish --no-restore`; nếu `obj/` của host bị copy vào
container thì `project.assets.json` (đường dẫn Windows) ghi đè bản restore trong container và
build chết với `NETSDK1064: Package ... was not found`.

## Lưu ý vận hành

- **Thứ tự dừng sạch:** `frontend` → `gateway` → `ingestion-worker` → `alert-worker` → `environmental-api` → `identity-api` → `notification-worker` → `mailhog` → `rabbitmq` → `postgres`. Đo được: mọi service mã 0, tối đa 2,2 s (`mailhog` luôn `Exited (2)`). Dừng đồng loạt thì 4 service mã 137.
- ⚠️ **Mã 139 trong WSL sinh một dump khoảng 150 MB mỗi lần**, ghi vào `%LOCALAPPDATA%\Temp\wsl-crashes` (`core_pattern` của Docker Desktop là `wsl-capture-crash`). Ổ C giảm bất thường thì kiểm thư mục này trước.
- **Giữ ổ C trên 5 GB khi build Docker.** Đo trước và sau mỗi lần build; không tự prune.
- **Notification API cần `Jwt__SigningKey` cùng khóa với Identity / Gateway**, nếu không mọi token bị 401.

## Giai đoạn kế tiếp

- ~~Alert: luật đơn + composite, publish 2 event tương ứng.~~ **đã xong (Phase 1)**
- ~~Identity: đăng ký / đăng nhập, JWT, API key, subscription, ngưỡng.~~ **đã xong (Phase 1)**; event subscription sang Notification **đã xong (Phase 2)**. Còn lại: xác minh email
  (bắt buộc trước SMTP thật). (Introspect API key ở Gateway: **đã xong**.)
- ~~Ingestion: Open-Meteo + WAQI client + simulated fallback.~~ **đã xong (Phase 1)** — đang
  publish `MeasurementRecorded` và Alert Worker đã nhận/xử lý end-to-end.
- ~~Environmental: lưu time-series + GET current/historical.~~ **đã xong (Phase 1)** — Phase 2: retention, JWT, `activeAlerts`
  (sau `AlertResolved`).
- ~~Notification: template email, MailKit → MailHog, lưu lịch sử. Consume `AlertTriggered` +
  `CompositeAlertTriggered`.~~ **đã xong (Phase 1)**; nguồn subscription từ Identity **đã xong (Phase 2)**. API đọc `notifications` cho Vue **đã xong (Phase 2)**. Còn lại: (nếu thêm `AlertResolved` vào
  Contracts) mail hết cảnh báo, liên kết hủy đăng ký trong mail.
- ~~Gateway: JWT validation + rate limit middleware + introspect API key.~~ **đã xong (Phase 1)** — allowlist 25 route, CORS, header, API key
  (Tầng 2). Về sau: RS256, rate limit nhiều instance, TLS + HSTS, ngoại lệ CSP cho Swagger.
- ~~Frontend Vue 3 + Vite.~~ **đã xong (Phase 2)**, mục Frontend.
- ~~Kiểm toàn hệ thống (mọi container chạy cùng lúc).~~ **đã xong**, mục Kiểm toàn hệ thống.
- **Còn lại:** retention `notifications` và `readings`; EF Core migrations; CI: xác nhận xanh trên GitHub (service + frontend đã thêm 2026-12-01), CD; ~~README + sơ đồ kiến trúc~~ (đã có 2026-12-01); Swagger / OpenAPI; xuất CSV; demo script; xác minh email trước khi dùng SMTP thật; liên kết hủy đăng ký trong mail; health Degraded khi backlog; `AlertResolved` / `activeAlerts` (tùy chọn).
