# EnviroWatch — Architecture

This document expands the overview in the [README](../README.md). The per-service design documents in this folder
record each decision and its test results in detail. `CLAUDE.md` is the developer guide.

## 1. Components

```mermaid
flowchart LR
    user(["Browser"])
    fe["Frontend<br/>Vue 3 SPA on nginx<br/>:5173"]
    gw["Gateway (YARP)<br/>:5000"]
    ext["Open-Meteo / WAQI"]

    subgraph services["Services"]
        idp["Identity.Api<br/>:5001"]
        env["Environmental.Api<br/>:5002"]
        notif["Notification.Worker<br/>consumers + inbox API<br/>:5003"]
        ing["Ingestion.Worker<br/>(no HTTP)"]
        alert["Alert.Worker<br/>(no HTTP)"]
    end

    mq{{"RabbitMQ<br/>(MassTransit)"}}
    mail["MailHog"]

    subgraph pg["PostgreSQL 16 (one container)"]
        iddb[("identity_db")]
        envdb[("environmental_db")]
        alertdb[("alert_db")]
        notifdb[("notification_db")]
    end

    user --> fe
    user -- "REST /api/*" --> gw
    gw -- "proxy + API-key introspection" --> idp
    gw -- proxy --> env
    gw -- proxy --> notif

    ing -- "HTTP poll (Live mode)" --> ext
    ing -- MeasurementRecorded --> mq
    mq -- MeasurementRecorded --> env
    mq -- MeasurementRecorded --> alert
    alert -- "AlertTriggered /<br/>CompositeAlertTriggered" --> mq
    idp -- UserSubscriptionsSnapshot --> mq
    mq -- "alerts + snapshots" --> notif
    notif -- SMTP --> mail

    idp --- iddb
    env --- envdb
    alert --- alertdb
    notif --- notifdb
```

| Component | Project | Kind | Owns |
|---|---|---|---|
| Gateway | `src/Gateway/EnviroWatch.Gateway` | ASP.NET Core + YARP | nothing (state kept in memory: rate-limit counters, introspection cache) |
| Identity | `src/Services/Identity/EnviroWatch.Identity.Api` | Web API | `identity_db`: `users`, `subscriptions`, `refresh_tokens`, `login_throttle`, `api_keys` |
| Environmental | `src/Services/Environmental/EnviroWatch.Environmental.Api` | Web API + consumer | `environmental_db`: `readings` |
| Ingestion | `src/Services/Ingestion/EnviroWatch.Ingestion.Worker` | Worker (no HTTP) | nothing |
| Alert | `src/Services/Alert/EnviroWatch.Alert.Worker` | Worker (no HTTP) | `alert_db`: `active_alerts`, `alert_events`, `region_readings` |
| Notification | `src/Services/Notification/EnviroWatch.Notification.Worker` | Web host: consumers + inbox API | `notification_db`: `subscriptions` (read model), `subscription_sync_state`, `notifications`, `notification_deliveries` |
| Frontend | `frontend/` | Vue 3 SPA on nginx | nothing on the server (the session is kept in the browser's `localStorage`) |

**Shared building blocks.** `EnviroWatch.Contracts` holds the 4 event records, the 13 metric names
(`EnviroMetrics`) and the catalog of 28 regions (`RegionCatalog`, with frozen GUIDs and slugs). It has no package
dependencies. `EnviroWatch.Common` holds the infrastructure: Serilog setup, the `/health` endpoint, exception
middleware and database-bootstrap error handling.

## 2. Communication rules

- **Asynchronous by default.** Services never call each other's HTTP APIs. Data moves through RabbitMQ using
  MassTransit (publish/subscribe, one exchange per message type).
- **One synchronous exception.** The Gateway calls Identity's internal endpoint `POST /internal/api-keys/introspect`
  to validate an `X-Api-Key`. That endpoint is not routable through the Gateway and requires a separate internal
  key. Results are cached for 60 s (valid) or 10 s (invalid). If Identity is unavailable, the Gateway returns
  `503` (fail closed).
- **External calls.** Only Ingestion calls the outside world: Open-Meteo and WAQI, in `Live` mode only.
- **Database per service.** One Postgres container hosts four databases. No service connects to another
  service's database. Each connection string in `docker-compose.yml` names exactly one database. Notification
  keeps its own copy of subscriptions, fed by events from Identity (§4).

## 3. Main flow: measurement → alert → notification

```mermaid
sequenceDiagram
    autonumber
    participant ING as Ingestion.Worker
    participant MQ as RabbitMQ
    participant ENV as Environmental.Api
    participant ALT as Alert.Worker
    participant NOT as Notification.Worker
    participant SMTP as MailHog
    participant UI as Vue SPA (via Gateway)

    ING->>MQ: MeasurementRecorded (one per metric per region, up to 364 per cycle)
    par stored for the dashboard
        MQ->>ENV: queue environmental-measurement-recorded
        ENV->>ENV: INSERT INTO readings ... ON CONFLICT DO NOTHING
    and evaluated for alerts
        MQ->>ALT: queue alert-measurement-recorded (partitioned by region)
        ALT->>ALT: upsert region_readings, evaluate 11 rules on the region snapshot
    end
    alt a rule becomes true
        ALT->>ALT: INSERT active_alerts + alert_events('raised')
        ALT->>MQ: AlertTriggered or CompositeAlertTriggered
        MQ->>NOT: queue notification-alerts
        NOT->>NOT: match subscriptions, INSERT notifications + notification_deliveries
        NOT->>SMTP: email (unless the 60-minute cooldown applies)
    else a rule is no longer true
        ALT->>ALT: DELETE active_alerts, alert_events('resolved') (no event on the bus)
    end
    UI->>NOT: GET /api/notifications/unread-count every 60 s
    UI->>ENV: GET /api/environmental/map, /regions/{slug}/current, /history
```

Key behaviours:

- **Ingestion** polls every `Ingestion:PollInterval` (15 minutes by default). For each metric it uses the
  highest-priority source that succeeded, after a range check. `Timestamp` is the poll time.
- **Environmental** uses `(region_id, metric, recorded_at)` as the primary key. A redelivered message adds no
  second row. "Current" is the latest row per metric, so out-of-order messages never move it backwards. Malformed
  messages are logged and dropped, not retried.
- **Alert** keeps a per-region snapshot, ignoring readings older than `Alert:ReadingTtl` (30 minutes). It raises
  each rule at most once per episode, enforced by `UNIQUE(region_id, rule_code)` on `active_alerts`. That state
  survives restarts. The event carries `Timestamp = since` of the episode.
- **Notification** picks recipients from its local `subscriptions` read model: matching region, severity at least
  the user's minimum, and the rule allowed. It ignores a duplicate alert with the same
  `(RuleId, RegionId, Timestamp)` thanks to `UNIQUE (rule_id, region_id, alert_since, user_id)` on `notifications`. Each delivery is claimed atomically, so a
  MassTransit retry and the retry sweeper can never both send the same mail. The in-app notification is created
  even when the email is suppressed by the cooldown or rejected by the domain allowlist.

## 4. Subscription flow: Identity → Notification

```mermaid
sequenceDiagram
    autonumber
    participant UI as Vue SPA
    participant GW as Gateway
    participant ID as Identity.Api
    participant MQ as RabbitMQ
    participant NOT as Notification.Worker

    UI->>GW: PUT /api/identity/me/subscriptions/{region}
    GW->>ID: PUT /api/v1/me/subscriptions/{region} (JWT checked by both)
    ID->>ID: same transaction: write subscription, users.version += 1
    ID-->>UI: 200
    loop every 5 s (SubscriptionSnapshotPublisherService)
        ID->>ID: SELECT users WHERE published_version < version (user + subscriptions in one statement)
        ID->>MQ: UserSubscriptionsSnapshot (Mandatory = true, publisher confirm)
        ID->>ID: published_version = version
    end
    MQ->>NOT: queue notification-user-subscriptions (partitioned by UserId)
    NOT->>NOT: version gate on subscription_sync_state (older or equal version is ignored)
    NOT->>NOT: upsert subscriptions, retire rows not in the snapshot (enabled = false, keep id)
```

- **State-based outbox.** There is no outbox table. The work to do is "users whose `published_version` is lower
  than `version`". The API never touches the bus. If the broker is down, the publisher backs off from 1 s up to
  60 s and simply tries again later.
- **`Mandatory = true`.** RabbitMQ silently drops a message that has no bound queue but still confirms it. With
  this flag, such a message raises an error, so it is not marked as published and will be retried. Identity and
  Notification can therefore start in any order.
- **Snapshots replace state.** Each snapshot carries the user's full subscription list, so a lost or duplicated
  message is repaired by the next one. To repair everything, the CLI `identity-api --republish-subscriptions`
  bumps every user's version.
- **Rows are never deleted** from Notification's read model. Notifications reference subscriptions by id, and the
  email cooldown is keyed on that id.

## 5. Reliability mechanisms

| Concern | Mechanism | Where |
|---|---|---|
| Duplicate measurement | Primary key + `ON CONFLICT DO NOTHING` | Environmental `readings` |
| Duplicate alert | `UNIQUE(region_id, rule_code)` on active alerts | Alert `active_alerts` |
| Duplicate notification / email | `UNIQUE (rule_id, region_id, alert_since, user_id)` + `ON CONFLICT DO NOTHING`; atomic claim (`UPDATE … RETURNING`, `FOR UPDATE SKIP LOCKED`) | Notification |
| Stale or reordered snapshot | Version gate `INSERT … ON CONFLICT … WHERE version < EXCLUDED.version` | Notification `subscription_sync_state` |
| Consumer failure | MassTransit retry, then the `<queue>_error` queue. Environmental and Alert retry 3 × 2 s; Notification alerts 5 s / 15 s / 30 s / 60 s / 120 s; snapshots 1 s / 5 s / 15 s / 30 s / 60 s | `*Endpoint.cs`, `Alert.Worker/Program.cs` |
| Email failure | Retry sweeper every 5 minutes, at most 10 attempts, abandoned after 6 hours; SMTP 5xx for a recipient → `rejected` | Notification |
| Unroutable publish | `Mandatory = true` + publisher confirm | Identity snapshot publisher |
| Ordering per key | MassTransit partitioner by `RegionId` (Alert) and by `UserId` (subscription snapshots) | Alert, Notification |
| Start-up failure | Exactly one `FTL` log line, exit code 1, then `restart: on-failure:20` | the 6 application services |
| Broker outage | MassTransit reconnects; the container keeps running | all services |

**Known gaps** (also in the README): Alert writes `active_alerts` before publishing, with no outbox, so an event
can be lost if the publish fails. The first ingestion cycle of a brand-new deployment can be dropped if the queues
are not bound yet. There is no `AlertResolved` event.

## 6. Security at the edge

The Gateway applies its checks in a fixed middleware order (`src/Gateway/EnviroWatch.Gateway/Program.cs`,
`docs/gateway-design.md` §4.1):

1. **Request id, access log, header hygiene.** Spoofable identity and forwarding headers are stripped, and
   security headers are added.
2. **Flood limit per IP.** 1500 requests per minute, applied before anything expensive, including CORS
   preflights.
3. **Body size limit** (32 KB) and **CORS** (a single configured origin).
4. **Routing against an allowlist of 25 routes**, each with fixed methods. Unknown paths, `/internal/...` and the
   health endpoints of the services all fall through to the same `404`.
5. **Authentication.** JWT (HS256, issuer / audience, 30 s clock skew) or an API key on the public data routes.
   A bad credential returns `401`; it is never downgraded to anonymous.
6. **Authorization by role** (`user` / `developer` / `admin`). Identity re-checks the role and `token_version`
   against its database.
7. **Rate-limit policies**, partitioned by the verified identity. `auth-strict` 20/min per IP, `auth-token` 30,
   anonymous data 240, user data 600, developer data 1200, `account` 120.

When proxying, `Authorization` is forwarded only to Identity and Notification. `X-Api-Key` is never forwarded.

Identity hashes passwords with BCrypt (enhanced mode, SHA-384 pre-hash, work factor 12). It stores only SHA-256
hashes of refresh tokens and API keys. Logs never contain keys, tokens, passwords or full email addresses.

## 7. Design decisions

1. **One Postgres container, four databases.** This is cheaper in development and still isolates each service.
   Splitting the databases later only changes connection strings.
2. **Ingestion and Alert expose no HTTP.** They only need the broker.
3. **A real RabbitMQ broker, even in development and tests**, so messaging behaves as it will in production.
4. **Schema bootstrap with idempotent `CREATE TABLE IF NOT EXISTS`** instead of EF Core migrations, because
   `EnsureCreated` does nothing once a database already has a table. Moving to EF migrations is a TODO.
5. **Shared contracts project** with a compatibility rule. A published record keeps its name, types and meaning.
   New fields are allowed only if their absence is safe. Breaking changes get a new `...V2` record that is
   published in parallel.
6. **Console-only structured logging** (Serilog to stdout, read with `docker compose logs`).
7. **Docker Compose rather than an orchestrator.** Each container and port is visible, which suits the course.
