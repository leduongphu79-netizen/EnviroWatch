# EnviroWatch

Nền tảng giám sát môi trường (air quality, weather, UV, noise) — đồ án AMD201,
University of Greenwich. Kiến trúc microservices trên .NET 10 + MassTransit +
RabbitMQ + PostgreSQL + YARP.

Xem [`CLAUDE.md`](./CLAUDE.md) cho cấu trúc thư mục, port map, quyết định
kiến trúc và quy ước đặt tên.

## Khởi động nhanh

```bash
cp .env.example .env
docker compose up -d --build
curl http://localhost:5000/health
curl http://localhost:5001/health
curl http://localhost:5002/health
```

- Gateway: http://localhost:5000
- Identity API: http://localhost:5001
- Environmental API: http://localhost:5002
- RabbitMQ UI: http://localhost:15672 (guest/guest)
- MailHog UI: http://localhost:8025
