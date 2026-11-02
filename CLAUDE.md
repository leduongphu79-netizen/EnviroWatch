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
4. **Database bootstrap bằng `EnsureCreatedAsync` trong Phase 0** — mỗi service
   chỉ tạo một bảng `SchemaMarker` giữ chỗ để chứng minh kết nối Postgres chạy.
   Sang Phase 1+ sẽ chuyển sang EF Core migrations đầy đủ.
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

## Giai đoạn kế tiếp (Phase 1+ ngoài scope Phase 0)

- Identity: đăng ký / đăng nhập, JWT, API key, subscription, ngưỡng.
- Ingestion: Open-Meteo + WAQI client + simulated fallback.
- Environmental: lưu time-series + GET current/historical.
- Alert: luật đơn + composite, publish 2 event tương ứng.
- Notification: template email, MailKit → MailHog, lưu lịch sử.
- Gateway: JWT validation + rate limit middleware.
- Frontend Vue 3 + Vite.
