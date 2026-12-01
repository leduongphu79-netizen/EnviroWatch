# EnviroWatch

EnviroWatch is an environmental monitoring platform built as a set of .NET microservices. It collects
air-quality and weather readings (13 metrics, including AQI, PM2.5, UV, temperature, rainfall, wind and noise)
for 28 cities in Vietnam and across Asia. It stores them as time series, evaluates 11 alert rules, and notifies
subscribed users by email and in an in-app inbox. Services communicate through RabbitMQ. Each service owns its
own PostgreSQL database. A YARP gateway is the single public entry point for the Vue 3 single-page app.

> Coursework for **AMD201**, University of Greenwich, by **Group 1**.

## Features

- **Ingestion** of 13 metrics for 28 regions every 15 minutes (configurable). In `Simulated` mode (the default) no
  network calls are made. In `Live` mode readings come from Open-Meteo and WAQI, with a simulator fallback for any
  missing metric. Each reading records its real source.
- **Time-series API**: current values, bucketed history (1–720 hours, ≤ 200 points), a map summary, and metric
  metadata with category bands (US EPA AQI / PM, European AQI for NO2 / SO2 / O3, WHO UV scale).
- **Alerting**: 7 single-metric rules and 4 composite rules (for example *respiratory risk* = AQI ≥ 101 and humidity
  ≥ 85 %). Duplicate alerts are suppressed. Each alert is tracked from *raised* to *resolved*.
- **Notifications**: plain-text and HTML email sent through MailHog in development, plus an in-app inbox with an
  unread badge. Duplicate alerts send no extra mail. Failed sends are retried, and the same rule and region mails a
  user at most once per 60 minutes.
- **Identity**: registration, login, 15-minute JWT access tokens and rotating refresh tokens. Users have one of three
  roles (`user` / `developer` / `admin`). Developers can create API keys. Users subscribe per region, with a minimum
  severity and an optional rule filter. Admins can manage users.
- **Gateway**: an allowlist of 25 routes, JWT validation, per-IP / per-user / per-key rate limiting, CORS, security
  headers and API-key introspection.
- **Frontend**: an interactive map (Leaflet), region dashboards with trend charts (uPlot), subscription management,
  notification inbox, account settings, API keys and an admin page.

## Architecture

```mermaid
flowchart LR
    user(["Browser"])
    fe["Frontend<br/>Vue 3 SPA on nginx<br/>:5173"]
    gw["Gateway (YARP)<br/>:5000"]
    osm["OpenStreetMap tiles"]
    ext["Open-Meteo / WAQI"]

    subgraph services["Services"]
        idp["Identity.Api<br/>:5001"]
        env["Environmental.Api<br/>:5002"]
        notif["Notification.Worker<br/>consumers + inbox API<br/>:5003"]
        ing["Ingestion.Worker<br/>(no HTTP)"]
        alert["Alert.Worker<br/>(no HTTP)"]
    end

    mq{{"RabbitMQ<br/>(MassTransit)"}}
    mail["MailHog<br/>SMTP :1025 / UI :8025"]

    subgraph pg["PostgreSQL 16 (one container)"]
        iddb[("identity_db")]
        envdb[("environmental_db")]
        alertdb[("alert_db")]
        notifdb[("notification_db")]
    end

    user --> fe
    user -- "REST /api/*" --> gw
    user -. "map tiles" .-> osm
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

The SPA is served by nginx, and the browser calls the API only through the Gateway. The only HTTP call between
two of our own components is the Gateway asking Identity to introspect an API key. Everything else between
services goes through RabbitMQ. See [`docs/architecture.md`](docs/architecture.md) for the event flows,
reliability mechanisms and design decisions.

### Services

| Service | Role | Host port → container | Database |
|---|---|---|---|
| `frontend` | Vue 3 SPA served by nginx; calls the API only through the Gateway | 5173 → 8080 | — |
| `gateway` | YARP reverse proxy: route allowlist, JWT, rate limits, CORS, API-key introspection | 5000 → 8080 | — |
| `identity-api` | Accounts, JWT / refresh tokens, roles, API keys, region subscriptions, admin | 5001 → 8080 | `identity_db` |
| `environmental-api` | Stores readings; current / history / map / metrics / regions / fires endpoints | 5002 → 8080 | `environmental_db` |
| `ingestion-worker` | Polls data sources and publishes `MeasurementRecorded` | — (no HTTP) | — |
| `alert-worker` | Evaluates 11 rules per region and publishes alert events | — (no HTTP) | `alert_db` |
| `notification-worker` | Consumes alerts and sends email + in-app notifications; consumes subscription snapshots; inbox API | 5003 → 8080 | `notification_db` |
| `postgres` | PostgreSQL 16, one container with 4 databases | 5432 | — |
| `rabbitmq` | Message broker (AMQP + management UI) | 5672, 15672 | — |
| `mailhog` | Development SMTP server that keeps mail in memory | 1025, 8025 | — |

Every host port can be overridden in `.env` (see `.env.example`). Ports 5001–5003 are published only for
development. In production only the Gateway (and the frontend) should be exposed.

### Events

All contracts live in `src/BuildingBlocks/EnviroWatch.Contracts` (namespace `EnviroWatch.Contracts.Events`).

| Event | Publisher | Consumer (queue) | Meaning |
|---|---|---|---|
| `MeasurementRecorded` | Ingestion | Environmental (`environmental-measurement-recorded`), Alert (`alert-measurement-recorded`) | One metric value for one region at poll time (up to 364 per cycle = 28 × 13) |
| `AlertTriggered` | Alert | Notification (`notification-alerts`) | A single-metric rule became true for a region |
| `CompositeAlertTriggered` | Alert | Notification (`notification-alerts`) | A multi-condition rule became true for a region, with its conditions and advice |
| `UserSubscriptionsSnapshot` | Identity | Notification (`notification-user-subscriptions`) | The complete, versioned subscription state of one user; each snapshot replaces the previous one |

## Tech stack

.NET 10 (ASP.NET Core minimal APIs, EF Core 10 / Npgsql), MassTransit 8 on RabbitMQ 3.13, YARP 2.3, PostgreSQL 16,
Serilog (console), MailKit, xUnit; Vue 3 + vue-router 4 + Vite + TypeScript (strict), Leaflet, uPlot, Vitest,
Playwright; Docker Compose.

The brief asked for .NET 8. The development machines only had the .NET 10 SDK, so every project targets
`net10.0`. All the libraries used are also available for .NET 8. Switching back only means changing
`TargetFramework` in `Directory.Build.props` and the Docker base images.

## Prerequisites

- **Docker Desktop** (Docker Compose v2). Keep at least 5 GB free on the system drive when building images.
- **.NET SDK 10.0.403** or newer. Only needed to build or test outside Docker. `global.json` pins this version
  with `rollForward: latestMajor`, so an older SDK fails with *"The SDK … could not be found"*.
- **Node.js ≥ 24.15**. Only needed for frontend development or tests outside Docker. Some Environmental API tests
  also need `node` on `PATH`.

## Getting started

1. Create your local configuration from the template:

   ```bash
   cp .env.example .env          # PowerShell: Copy-Item .env.example .env
   ```

2. Fill in the secrets in `.env`. Never commit this file; it is ignored by git.

   | Variable | Required? | What it is |
   |---|---|---|
   | `JWT_SIGNING_KEY` | **Yes** | Base64 of at least 32 random bytes. Shared by Identity, Gateway and Notification. If it is empty, a placeholder or too weak, Identity and Gateway refuse to start. |
   | `INTERNAL_API_KEY` | Optional | Base64 of at least 32 random bytes, different from the JWT key. Enables API-key access (Gateway ↔ Identity). If empty, API-key requests get `503`. |
   | `WAQI_API_KEY` | Optional | WAQI token, only used when `INGESTION_MODE=Live`. If empty, WAQI is skipped. |

   Generate keys with either of:

   ```bash
   openssl rand -base64 48        # JWT_SIGNING_KEY  (use 32 for INTERNAL_API_KEY)
   ```

   ```powershell
   [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(48))
   ```

   The other variables in `.env.example` (ports, polling interval, rate limits, cooldowns) have working defaults.

   > **Production:** change the Postgres password (`POSTGRES_PASSWORD`) and the RabbitMQ account
   > (`RABBITMQ_USER` / `RABBITMQ_PASSWORD`). Never use `guest` / `guest` or `postgres` / `postgres` outside
   > local development and CI.

3. Build and start everything:

   ```bash
   docker compose up -d --build
   ```

4. Check health. Each command should return HTTP 200:

   ```bash
   curl http://localhost:5000/health    # Gateway
   curl http://localhost:5001/health    # Identity
   curl http://localhost:5002/health    # Environmental
   curl http://localhost:5003/health    # Notification
   curl http://localhost:5173/health    # Frontend (nginx)
   ```

   The first ingestion cycle starts about 30 seconds after the ingestion worker (`INGESTION_INITIAL_DELAY`). The
   map fills once that cycle has been processed.

5. Optional: make your account an admin. Register in the UI first, then run:

   ```bash
   docker compose run --rm --no-deps identity-api --grant-admin <your-email>
   ```

To stop the stack cleanly, stop the services in this order: `frontend` → `gateway` → `ingestion-worker` →
`alert-worker` → `environmental-api` → `identity-api` → `notification-worker` → `mailhog` → `rabbitmq` →
`postgres`. If you stop everything at once, some services exit with code 137.

### URLs

| What | URL |
|---|---|
| Web app | <http://localhost:5173> |
| Public API (Gateway) | <http://localhost:5000/api/...> (for example `/api/environmental/regions`) |
| RabbitMQ management | <http://localhost:15672> (default `guest` / `guest`) |
| MailHog inbox | <http://localhost:8025> |

## Running the tests

### .NET

The tests use the Postgres and RabbitMQ containers from Compose. Each test run creates its own database
(`<service>_test_<guid>`) and RabbitMQ virtual host, and removes them afterwards. Running services and their data
are never touched.

```bash
docker compose up -d postgres rabbitmq
dotnet restore
dotnet build
dotnet test -m:1
```

`-m:1` runs the test projects one after another, as CI does. Without it they run in parallel against the same
Postgres and RabbitMQ, and on Docker Desktop that has caused occasional connection timeouts.

| Project | Tests | Needs running |
|---|---|---|
| `EnviroWatch.Identity.Api.Tests` | 393 | postgres, rabbitmq |
| `EnviroWatch.Notification.Worker.Tests` | 478 | postgres, rabbitmq |
| `EnviroWatch.Gateway.Tests` | 321 | — |
| `EnviroWatch.IntegrationTests` | 190 | postgres |
| `EnviroWatch.Environmental.Api.Tests` | 245 | postgres |
| `EnviroWatch.Alert.Worker.Tests` | 72 | postgres, rabbitmq |
| `EnviroWatch.Ingestion.Worker.Tests` | 122 | — |
| **Total .NET** | **1821** | |

### Frontend

```bash
cd frontend
npm ci --ignore-scripts
npm test              # Vitest: 829 tests
npm run typecheck     # vue-tsc
npm run build
```

End-to-end tests (Playwright, 39 tests) run against the full running stack and use the locally installed Edge or
Chrome. See [`frontend/e2e/README.md`](frontend/e2e/README.md).

Test counts were recounted on 2026-12-01: 1821 .NET + 829 frontend (27 files) = **2650**, all passing.

### Continuous integration

[`.github/workflows/ci.yml`](.github/workflows/ci.yml) runs on pushes and pull requests to `main`, and can also be
started manually (`workflow_dispatch`). It has two jobs:

- **.NET**: restore, Release build and `dotnet test -m:1` for the whole solution (test projects run one after
  another). Postgres 16 and RabbitMQ 3.13
  (with the management API) run as service containers. They use the test-only credentials that are hard-coded in
  the test fixtures (`postgres` / `postgres`, `guest` / `guest`), not values from `.env`. Node 24 is installed for
  the `toFixed` parity tests.
- **Frontend**: `npm ci --ignore-scripts`, typecheck, Vitest and build.

Playwright e2e tests are not part of CI; they are run by hand against the full stack.

## Known limitations

- **No email verification yet.** Anyone can subscribe any address. Only use MailHog until verification exists.
- **HS256 with one shared signing key** (Identity, Gateway, Notification). The planned upgrade is RS256.
- **Revoked access tokens keep working at the Gateway and the inbox API** for up to about 15.5 minutes. Only
  Identity checks the token version.
- **Alert has no outbox.** If publishing fails after the alert was stored, that `AlertTriggered` can be lost
  until the episode resolves. This has not been reproduced deterministically.
- **On the very first deployment, the first ingestion cycle can be lost** if the queues are not bound yet.
  RabbitMQ silently drops unroutable messages. A 30-second initial delay reduces the risk.
- **No "alert resolved" event or email.** The map's `activeAlerts` is always `null`.
- **Rate limiting is in memory on a single instance.** There is no data retention yet for `readings` and
  `notifications`.
- **CI does not run the Playwright e2e tests.** When all .NET test projects run in parallel on Docker Desktop, a
  few DB-backed tests occasionally time out on infrastructure (not on assertions). CI and the documented command
  therefore run the projects one after another with `-m:1`.

The full list is in `CLAUDE.md` (section *Giới hạn đã biết*).

## Data sources and attribution

- **[Open-Meteo](https://open-meteo.com/)**: Weather Forecast API and Air Quality API, used in `Live` mode. The
  data is licensed under **Creative Commons Attribution 4.0 International (CC BY 4.0)**
  (<https://creativecommons.org/licenses/by/4.0/>). Open-Meteo combines data from national weather services and
  other providers. See their licence page (<https://open-meteo.com/en/license>) for the upstream credits.
- **[World Air Quality Index Project](https://aqicn.org/)** (WAQI, aqicn.org): station AQI, used in `Live` mode
  only, and only when a token is configured and the station is close and recent enough. Station data originates
  from the environmental protection agencies (EPAs) that operate each monitoring station; credit goes to those
  originating agencies as well as to the World Air Quality Index Project.
- The web app shows these credits in a footer on every page (`frontend/src/components/DataAttribution.vue`). It
  also states that values are processed (rounded for display, aggregated in history charts, classified into levels)
  and which data is simulated.
- **[OpenStreetMap](https://www.openstreetmap.org/copyright)**: base map tiles, © OpenStreetMap contributors,
  shown with attribution on the map.
- **Simulated data.** Wildfire hotspots (`/fires`), wind direction and noise levels are **simulated** and are
  not real measurements. In the default `Simulated` ingestion mode, all 13 metrics come from the simulator.

## Repository layout

```
src/BuildingBlocks/   EnviroWatch.Contracts (events, metrics, region catalog), EnviroWatch.Common (logging, health)
src/Gateway/          EnviroWatch.Gateway (+ tests)
src/Services/         Identity, Environmental, Ingestion, Alert, Notification (+ tests each)
tests/                EnviroWatch.IntegrationTests (cross-service contract and table checks)
frontend/             Vue 3 app, unit/component tests, Playwright e2e, nginx config
tools/                publish-event.mjs (publish a test event through the RabbitMQ management API)
docs/                 design documents per service, system test plan, demo script
```

## Documentation

- [`docs/architecture.md`](docs/architecture.md): architecture and event flows
- Design notes per service: [`alert`](docs/alert-service-design.md), [`ingestion`](docs/ingestion-service-design.md),
  [`environmental`](docs/environmental-api-design.md), [`identity`](docs/identity-api-design.md),
  [`gateway`](docs/gateway-design.md), [`notification`](docs/notification-service-design.md),
  [`notification API`](docs/notification-api-design.md), [`subscription sync`](docs/subscription-sync-design.md),
  [`frontend`](docs/frontend-design.md)
- [`docs/system-test-plan.md`](docs/system-test-plan.md): full-system test plan and results
- [`docs/eshop-comparison.md`](docs/eshop-comparison.md): comparison with Microsoft's eShop reference (Vietnamese)
- [`docs/demo-script.md`](docs/demo-script.md): demo script (Vietnamese)
- `CLAUDE.md`: developer guide (Vietnamese)

## Team

**Group 1** — AMD201, University of Greenwich.
