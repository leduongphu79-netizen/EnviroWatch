# EnviroWatch — feature prototype

Small, dependency-free prototype for the lecturer review. It shows **how each environmental measurement is collected, classified and alerted on**. It is *not* the final microservices system (that will be ASP.NET Core + RabbitMQ + PostgreSQL after the idea is approved); each file here maps to a future service.

Requires Node.js 20+ (no `npm install` needed).

## Run

```bash
# Web dashboard (simulated data, 24 h of back-filled history)
npm start                       # http://localhost:3000  (dashboard)
                                # http://localhost:3000/map.html  (regional AQI map)

# One-shot console view: region + scenario
node src/cli.js hcmc normal
node src/cli.js hanoi pollution-humid     # single + composite alert
node src/cli.js hcmc heatwave
node src/cli.js danang storm
node src/cli.js hcmc loud-event

# Tests (12)
npm test
```

## Real data (run on your own machine — the build sandbox could not reach these APIs)

```bash
MODE=live npm start                          # Open-Meteo + simulated noise
MODE=live WAQI_API_KEY=xxxx npm start          # + WAQI real stations (free token: https://aqicn.org/data-platform/token/)
```

In live mode, any metric an adapter fails to provide is filled by the simulator and labelled `simulated-fallback`, so a source outage is visible in the **Data sources** table instead of breaking the page.
**The live adapters are covered by unit tests with mocked responses but have not yet been run against the real APIs — check the first live run.**

## What to show the lecturer

| Feature | Where to see it |
|---|---|
| 13 measurements (AQI, PM2.5, PM10, CO, NO₂, SO₂, O₃, temperature, humidity, UV, rainfall, wind, noise) | dashboard cards: value, unit, category colour, source, 24 h trend |
| Pluggable data sources (`IDataSourceAdapter`) | `src/adapters/` — `openMeteo.js`, `waqi.js`, `simulated.js` (also used for noise) |
| Multiple sources for one metric | card shows "other source"; WAQI wins for AQI, Open-Meteo for the rest (`src/store.js`) |
| Classification (Good → Hazardous etc.) | `src/metrics.js` |
| Single-metric alerts | `src/alerts.js` → `RULES` (7 rules) |
| **Composite** cross-metric alerts | `RULES` (4 rules): polluted+humid, hot+humid, sun+heat, wind+rain |
| Alert deduplication + resolved events | `AlertTracker` — one event while a condition persists, "resolved" when it clears |
| Source failure isolation | `src/ingestor.js` — one failing adapter does not stop the others |
| Trigger alerts on demand | demo scenario buttons: pollution+humid, heatwave, storm, loud event |
| **Regional AQI map** (`/map.html`) | 28 cities across Vietnam + SE Asia, colour-coded markers, click for details, live-polluted ranking |
| **Map layer toggles** | Top-right of the map: three switches — Air quality stations (default on), Fires biomass burning (simulated FIRMS-style hotspots), Wind direction (per-region arrows) |

## REST endpoints (preview of the public API)

`GET /api/regions` · `/api/map` · `/api/fires` · `/api/current?region=hcmc` · `/api/history?region=hcmc&metric=aqi&hours=24` · `/api/alerts?region=hcmc` · `/api/sources?region=hcmc` · `/api/rules` · `/api/metrics` · `POST /api/scenario {region, scenario}`

## Mapping to the final architecture

| Prototype | Final service |
|---|---|
| `src/adapters/*`, `src/ingestor.js` | Data Ingestion Service |
| `src/store.js`, `/api/current`, `/api/history` | Environmental API Service (PostgreSQL time-series) |
| `src/alerts.js` | Alert Service (`AlertTriggered` / `CompositeAlertTriggered` events) |
| `console.log("[ALERT …]")` in `src/app.js` | Notification Service (email / in-app) |
| *(not in prototype)* | Identity/User, API Gateway, RabbitMQ, Vue dashboard, Docker Compose, CI/CD |

## Notes

- Category thresholds: AQI/PM2.5/PM10 follow US EPA, NO₂/SO₂/O₃ follow the European AQI hourly bands, UV follows WHO; CO, temperature, humidity, rainfall, wind and noise bands are illustrative and should be reviewed.
- Map uses Leaflet (bundled in `public/vendor/leaflet/`, no CDN needed) and OpenStreetMap tiles (free, requires internet on the viewer's machine). OSM attribution appears on the map as required by their licence.
- Open-Meteo's free tier is for non-commercial use; check its terms before the final report.
