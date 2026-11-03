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
src/
  BuildingBlocks/
    EnviroWatch.Contracts/       # 3 event records + EnviroMetrics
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
  EnviroWatch.IntegrationTests/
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
- **Chạy integration test:** phải `docker compose stop alert-worker` trước. Nếu container đang
  chạy, nó cũng subscribe exchange `MeasurementRecorded` nên mỗi message bị xử lý hai lần và các
  assert "chỉ MỘT alert" sẽ đỏ.

## Lưu ý khi build Docker

Repo có `.dockerignore` loại `**/bin/` và `**/obj/`. **Đừng xóa nó.** Các Dockerfile dùng
`COPY src/... src/...` rồi `dotnet publish --no-restore`; nếu `obj/` của host bị copy vào
container thì `project.assets.json` (đường dẫn Windows) ghi đè bản restore trong container và
build chết với `NETSDK1064: Package ... was not found`.

## Giai đoạn kế tiếp

- ~~Alert: luật đơn + composite, publish 2 event tương ứng.~~ **đã xong (Phase 1)**
- Identity: đăng ký / đăng nhập, JWT, API key, subscription, ngưỡng.
- Ingestion: Open-Meteo + WAQI client + simulated fallback. **Hiện chưa service nào publish
  `MeasurementRecorded`, nên Alert Worker trong Docker chạy nhưng không nhận được gì.**
- Environmental: lưu time-series + GET current/historical.
- Notification: template email, MailKit → MailHog, lưu lịch sử. Consume `AlertTriggered` +
  `CompositeAlertTriggered`.
- Gateway: JWT validation + rate limit middleware.
- Frontend Vue 3 + Vite.
