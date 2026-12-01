# Đối chiếu EnviroWatch với dotnet/eShop

**Nguồn:**

- Về eShop: báo cáo đọc mã tĩnh `eshop-report.docx` (15 mục, lập 01/12/2026, không nằm trong repo). Nhận định về eShop
  ghi kèm số mục, ví dụ "(eShop §6)".
- Về EnviroWatch: mã nguồn và `CLAUDE.md`, đã kiểm lại ngày 01/12/2026. Mỗi nhận định ghi đường dẫn dẫn chứng.

**Quy ước:** chỗ nào là **suy luận** (chưa kiểm bằng code hay chạy thử) thì ghi rõ *[suy luận]*. Số liệu test lấy từ
`CLAUDE.md` (đếm ngày 09/11/2026) và **chưa chạy lại** khi viết tài liệu này.

## Kết luận

EnviroWatch đi cùng hướng kiến trúc với eShop của Microsoft. Hai bên giống nhau ở các điểm chính: database riêng cho
mỗi service, các service phía sau giao tiếp qua RabbitMQ, gateway dùng YARP. Về độ tin cậy khi xử lý message, nhóm làm
chặt hơn ở vài chỗ. Nhóm thua rõ nhất ở hai mặt: quan sát hệ thống (tracing xuyên service) và tài liệu API (OpenAPI).

Lưu ý khi trình bày: eShop là bản mẫu và cố ý đơn giản hóa một số chỗ. Chính mã của nó có chú thích "trong ứng dụng
thật nên dùng Dead Letter Exchange" (eShop §6). Vì vậy nên nói "nhóm nhận ra những chỗ bản mẫu cố ý làm đơn giản và đã
xử lý", không nói "nhóm làm tốt hơn Microsoft".

## 1. Giống nhau: cho thấy nhóm hiểu đúng nguyên lý

| Nguyên lý | eShop | EnviroWatch | Dẫn chứng EnviroWatch |
|---|---|---|---|
| Database riêng cho mỗi service | 1 server Postgres, 4 database: catalogdb, identitydb, orderingdb, webhooksdb (eShop §3.1, §5) | 1 container Postgres, 4 database: `identity_db`, `environmental_db`, `alert_db`, `notification_db` | `docker-compose.yml` (`POSTGRES_MULTIPLE_DATABASES`), `scripts/init-db/init-multiple-dbs.sh` |
| Các service phía sau không gọi HTTP lẫn nhau | chỉ qua RabbitMQ (eShop §4.1) | chỉ qua RabbitMQ. **Ngoại lệ:** Gateway gọi HTTP tới endpoint nội bộ `POST /internal/api-keys/introspect` của Identity để kiểm API key | `src/Gateway/EnviroWatch.Gateway/Program.cs:45` (`AddHttpClient` introspect); `AddHttpClient` khác chỉ có ở Ingestion để gọi Open-Meteo / WAQI (`Ingestion.Worker/Hosting/IngestionServiceCollectionExtensions.cs:38-42`) |
| Phối hợp bằng sự kiện (choreography), không có service điều phối trung tâm | đặt hàng → kiểm kho → thanh toán qua 13 integration event (eShop §4.3) | số đo → cảnh báo → thông báo, cùng đồng bộ subscription, qua 4 event | `src/BuildingBlocks/EnviroWatch.Contracts/Events/` |
| Gateway dùng YARP | có, `mobile-bff` (eShop §7.1) | có, `EnviroWatch.Gateway` | `src/Gateway/EnviroWatch.Gateway/appsettings.json` (`ReverseProxy`) |
| Publish với cờ `mandatory` | có, trên mọi lần publish (eShop §4.2) | có, nhưng **chỉ** ở publisher snapshot subscription của Identity | `src/Services/Identity/EnviroWatch.Identity.Api/Messaging/MassTransitSnapshotPublisher.cs:27` |
| Queue durable, message persistent | có, cấu hình tường minh (eShop §6) | có, nhờ mặc định của MassTransit. Code không cấu hình riêng *[suy luận từ hành vi mặc định của thư viện]* | — |
| Test với container thật | có, dựng bằng Aspire (eShop §10) | có, dùng Postgres và RabbitMQ của Docker Compose đang chạy. Mỗi lần chạy tạo database `<service>_test_<guid>` và vhost `envirowatch-test-<guid>` riêng rồi tự xóa | `src/Services/Alert/EnviroWatch.Alert.Worker.Tests/Infrastructure/PostgresTestDatabase.cs`, `RabbitMqTestVirtualHost.cs` |

## 2. Những chỗ EnviroWatch chặt hơn

| Chủ đề | eShop | EnviroWatch | Dẫn chứng EnviroWatch |
|---|---|---|---|
| Xử lý lỗi ở consumer | ack cả khi lỗi, không retry, không DLX: event lỗi mất luôn (eShop §6) | MassTransit retry rồi chuyển sang queue `<queue>_error`. Notification thử lại 5 lần (5/15/30/60/120 s), Environmental và Alert 3 lần cách 2 s. Notification còn có sweeper gửi lại mail lỗi | `Notification.Worker/Messaging/NotificationEndpoint.cs:17-32`, `Environmental.Api/Messaging/EnvironmentalEndpoint.cs:10-23`, `Alert.Worker/Program.cs:51`, `Notification.Worker/Hosting/RetrySweeperService.cs` |
| Chống xử lý trùng event | không có cơ chế chung (eShop §6) | ràng buộc `UNIQUE` / khóa chính kết hợp `ON CONFLICT DO NOTHING`; cổng Version cho snapshot; claim delivery nguyên tử | `Environmental.Api/Data/PostgresReadingStore.cs:16`; `Alert.Worker/Data/AlertDbBootstrapper.cs:32`; `Notification.Worker/Data/NotificationDbBootstrapper.cs:58`, `PostgresNotificationStore.cs:85-86`; `PostgresSubscriptionSyncStore.cs:35` |
| Tách biệt database | `order-processor` đọc thẳng bảng `ordering.orders` của `ordering-api` bằng SQL (eShop §5) | không service nào nối vào database của service khác. Notification giữ bản sao subscription, cập nhật bằng event | `docker-compose.yml`: mỗi `ConnectionStrings__Default` trỏ đúng một database |
| Gateway | chỉ phục vụ app di động; web đi thẳng tới service; gateway chỉ có route (eShop §7.1) | allowlist 25 route, JWT, rate limit, CORS, API key. **Ở môi trường dev, cổng 5001–5003 vẫn mở ra host nên vẫn đi vòng Gateway được**; cổng vào duy nhất chỉ là thiết kế cho production | `src/Gateway/EnviroWatch.Gateway/appsettings.json` (25 route); `docker-compose.yml` (`ports`); `CLAUDE.md` mục *Giới hạn đã biết* |
| Phân quyền | chỉ phân biệt đã đăng nhập hay chưa (eShop §7.4) | 3 vai trò user / developer / admin; Gateway lọc theo claim, Identity kiểm lại bằng database | `Identity.Api/Data/IdentityDbBootstrapper.cs:21`; `src/Gateway/EnviroWatch.Gateway/Program.cs:55-58` |
| Health check ở production | `/health` chỉ bật khi Development (eShop §8) | `/health` không phụ thuộc môi trường, có ở 4 host HTTP (Gateway, Identity, Environmental, Notification) và nginx của frontend. Ingestion và Alert không có HTTP nên không có `/health` | `EnviroWatch.Common/Health/HealthEndpointExtensions.cs:19-25`; `Identity.Api/Program.cs:149`, `Environmental.Api/Program.cs:63`, `Notification.Worker/Program.cs:180`, `Gateway/Program.cs:150`; `frontend/nginx/default.conf:16` |
| Số test | 122 phương thức test .NET + 3 test Playwright, đếm `[TestMethod]`/`[Fact]`/`[Theory]` bằng grep (eShop §10) | **Cùng cách đếm:** khoảng 899 phương thức `[Fact]`/`[Theory]` .NET. **Ca test khi chạy** (mỗi dòng dữ liệu của `[Theory]` tính riêng): 1821 .NET + 822 frontend = 2643, cộng 39 test Playwright | grep ngày 01/12/2026; số ca test lấy từ `CLAUDE.md`, chưa chạy lại. Số lượng test không phải thước đo duy nhất |

## 3. Những chỗ eShop hơn: nhóm nên học

| Chủ đề | eShop | EnviroWatch | Dẫn chứng EnviroWatch | Mức đáng làm |
|---|---|---|---|---|
| Tracing xuyên service | OpenTelemetry cho log, metric, trace; trace đi xuyên RabbitMQ; xem trên Aspire dashboard (eShop §8) | chỉ có Serilog ghi ra console; không có OpenTelemetry | `src/BuildingBlocks/EnviroWatch.Common/Logging/`; grep `OpenTelemetry` trong `src/`, `tests/` không có kết quả | Cao nhất |
| Outbox | bảng `IntegrationEventLog` ghi cùng transaction ở catalog và ordering (eShop §6), nhưng không có job gửi lại event `PublishedFailed` | Identity có "outbox theo trạng thái" (`published_version < version`); Alert chưa có outbox (rủi ro R5) | `Identity.Api/Data/PostgresSnapshotOutbox.cs:24, 61`; `docs/system-test-plan.md` (R5) | Cao |
| Tài liệu API | OpenAPI + Scalar, versioning theo `api-version` (eShop §12) | chưa có OpenAPI hay Swagger; chỉ có tiền tố đường `/api/v1` | grep `OpenApi` / `Swagger` / `Scalar` trong csproj không có kết quả | Cao, tốn ít công |
| Gom code dùng chung | `ServiceDefaults` chứa cả phần kiểm JWT (eShop §7.3, §13) | Common có, nhưng code kiểm JWT bị chép ở 3 nơi | `Gateway/Security/GatewayJwt.cs`, `Identity.Api/Hosting/Security/JwtSetup.cs`, `Notification.Worker/Hosting/Security/JwtSetup.cs`; TODO trong `CLAUDE.md` | Vừa |
| Health của các phụ thuộc | client Aspire tự thêm check DB và broker (eShop §6, *[suy luận của báo cáo eShop]*) | `/health` không phản ánh DB hay RabbitMQ sau lúc khởi động; `AddEnviroWatchHealthChecks` không đăng ký check nào | `EnviroWatch.Common/Health/HealthEndpointExtensions.cs:13-17`; `CLAUDE.md` mục *Giới hạn đã biết* | Vừa |
| Migrations | EF Core migrations, migrate lúc khởi động (eShop §5) | `CREATE TABLE IF NOT EXISTS` trong bootstrapper của từng service | `*/Data/*DbBootstrapper.cs` | Thấp đến vừa: nên giải thích lý do hơn là làm lại |
| Quản lý version package | `Directory.Packages.props` tập trung (eShop §1) | version khai báo lặp ở từng csproj; không có `Directory.Packages.props` | gốc repo | Thấp, làm nhanh |
| CI | GitHub Actions chạy test có container (eShop §10) | CI chạy `dotnet test` cả solution nhưng không khai báo service `postgres` / `rabbitmq` nên các test cần DB có thể đỏ; frontend chưa vào CI | `.github/workflows/ci.yml` | Cao trước khi nộp |
| Khóa ký token | Duende IdentityServer, `AddDeveloperSigningCredential` (eShop §7.2). *[suy luận: khóa developer thường là khóa bất đối xứng; báo cáo không nêu thuật toán]* | HS256 dùng chung một khóa ở 3 service | `Identity.Api/Hosting/Security/JwtTokenIssuer.cs:42`; `GatewayJwt.cs:67` | Thấp; nêu rõ là hạn chế đã biết |

## 4. Khác nhau do lựa chọn, không phải đúng hay sai

- **Aspire hay Docker Compose.** eShop không có Dockerfile, chạy bằng `aspire run` và đã lên .NET 11 (eShop §1).
  Compose minh bạch hơn cho môn học vì thấy được từng container, từng cổng. Không nên chuyển sang Aspire.
- **Project Contracts dùng chung hay mỗi service tự chép event.** eShop chép event sang từng service để không phụ thuộc
  nhau lúc build (eShop §4.2). EnviroWatch dùng chung `EnviroWatch.Contracts` kèm quy tắc tương thích: chỉ thêm trường
  an toàn, thay đổi phá vỡ thì tạo record `...V2` (`CLAUDE.md` mục *Event contract*). Cả hai đều hợp lệ; nêu được đánh
  đổi này là điểm cộng.
- **Thư viện messaging.** eShop tự viết lớp bọc RabbitMQ.Client (eShop §4.2). EnviroWatch dùng MassTransit nên có sẵn
  retry, error queue và topology (các file `*Endpoint.cs` ở mục 2).
- **Tự viết JWT hay dùng IdentityServer.** IdentityServer (OIDC) là chuẩn công nghiệp nhưng quá nặng cho đồ án
  *[nhận định của nhóm]*.
- **Frontend.** eShop dùng Blazor Server, trình duyệt không gọi API trực tiếp (eShop §11). EnviroWatch dùng Vue SPA, gọi
  API qua Gateway (`frontend/src/api/client.ts`).

## 5. Đề xuất cải tiến

Xếp theo giá trị so với công sức:

1. **OpenTelemetry và một giao diện xem trace** (Jaeger, hoặc Aspire dashboard chạy độc lập; cần kiểm cách chạy cụ thể).
   *[Suy luận: MassTransit 8 phát sẵn trace qua `ActivitySource`; chưa kiểm trong repo này.]*
2. **Outbox cho Alert** để đóng R5, theo kiểu "outbox theo trạng thái" đã làm ở Identity.
3. **OpenAPI + Scalar** cho Identity, Environmental, Notification. Cần thêm ngoại lệ CSP ở Gateway (đã có trong TODO
   của `CLAUDE.md`).
4. **Sửa CI cho xanh:** thêm service `postgres` / `rabbitmq` hoặc phân nhóm test; đưa frontend vào CI.
5. **Đưa phần kiểm JWT vào Common**, học theo `ServiceDefaults`.

Không nên chép: Aspire, IdentityServer, MAUI, MediatR / DDD (domain của nhóm không cần).

## Câu trả lời ngắn để trình bày

"Chúng em đã đối chiếu với eShop của Microsoft. Hai bên chọn giống nhau ở những nguyên lý chính: database riêng cho mỗi
service, các service giao tiếp qua RabbitMQ, gateway dùng YARP. Bản mẫu cố ý đơn giản hóa vài chỗ: consumer bỏ qua
lỗi, không chống xử lý trùng, một service đọc database của service khác. Nhóm đã xử lý những chỗ đó bằng retry kèm
error queue, ràng buộc chống trùng trong database và read model cập nhật bằng event. Ngược lại, eShop có tracing xuyên
service và tài liệu OpenAPI mà nhóm chưa có, nên đó là hai cải tiến tiếp theo."

## Phụ lục: những chỗ đã sửa so với bản nháp `eshop-review.md`

| Bản nháp ghi | Thực tế trong mã EnviroWatch |
|---|---|
| Test container thật dùng **Testcontainers** | Package `Testcontainers.*` có trong `tests/EnviroWatch.IntegrationTests/EnviroWatch.IntegrationTests.csproj` nhưng không file `.cs` nào dùng. Test dùng Postgres / RabbitMQ của Compose, mỗi lần chạy có database và vhost riêng |
| `mandatory: true` ở Identity "rút ra từ sự cố H2" | Ngược thứ tự: `Mandatory` được thiết kế trong `docs/subscription-sync-design.md` (ngày 08/11). H2 phát hiện ngày 09/11 và `docs/system-test-plan.md` dẫn ngược về "bài học `Mandatory` ở đồng bộ subscription". Ingestion (nơi xảy ra H2) không dùng `Mandatory` |
| Consumer "retry 5 lần → `_error`" | Chỉ Notification retry 5 lần; Environmental và Alert retry 3 lần cách 2 s |
| "Backend không gọi HTTP lẫn nhau" | Gateway gọi HTTP tới endpoint introspect nội bộ của Identity; các service còn lại đúng là không gọi nhau |
| Gateway là "cổng vào duy nhất" | Chỉ đúng với thiết kế production; ở dev, cổng 5001–5003 được publish ra host |
| Health "bật ở mọi môi trường" | Đúng, nhưng chỉ ở 4 host HTTP và nginx; Ingestion và Alert không có `/health` |
| So 2643 test với "khoảng 122 phương thức" của eShop | Khác đơn vị đếm. Cùng cách đếm phương thức thì EnviroWatch có khoảng 899 (.NET); 2643 là số ca test khi chạy, gồm cả frontend |
| "Queue durable, message persistent (MassTransit)" ghi như đã xác nhận | Là mặc định của MassTransit, code không cấu hình; nay ghi là suy luận |
