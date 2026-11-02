# Architecture

Chi tiết hơn CLAUDE.md về các luồng dữ liệu, sẽ bổ sung khi triển khai Phase 1+.

## Message flow (Phase 1 dự kiến)

```
Ingestion.Worker
   └─ publish MeasurementRecorded ─┐
                                   ▼
                       RabbitMQ (envirowatch exchange)
                                   │
         ┌─────────────────────────┼─────────────────────────┐
         ▼                                                   ▼
Environmental.Api                                       Alert.Worker
  (persist time-series)                      (evaluate rules → publish AlertTriggered /
                                                      CompositeAlertTriggered)
                                                                 │
                                                                 ▼
                                                        Notification.Worker
                                                     (template + MailKit → MailHog,
                                                      lưu lịch sử notification_db)
```
