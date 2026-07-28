# Weather Home Station

A home weather station setup — an outside ESP32 + BME280 station (temperature,
humidity, pressure, and eventually wind/rain/light) plus one or more inside
ESP32 + SCD40 stations (temperature, humidity, CO2) — feeding a distributed,
event-driven backend built to practice distributed systems patterns (Kafka,
workers, CQRS-ish read/write splits) and to experiment with AI-based weather
prediction using my own sensor data.

## Target Architecture

Four systems, connected by Kafka (events) and PostgreSQL (shared source of
truth for reads):

```mermaid
flowchart TD
    OutsideStation["OUTSIDE STATION(S)\nESP32 + BME280\n(temp, humidity, pressure, wind/rain/light)"]
    InsideStation["INSIDE STATION(S)\nESP32 + SCD40\n(temp, humidity, CO2)"]
    Gateway["WeatherGateway.API\n(validation, auth, rate limit)"]
    RawTopic[["Kafka: weather.raw"]]
    Processor["WeatherProcessor.Worker\n(enrichment)"]
    ReadingsDB[("PostgreSQL: readings\n(owned by Processor)")]
    ProcessedTopic[["Kafka: weather.processed"]]
    Rules["Rules Engine Worker\n(thresholds, anomaly checks)"]
    AlertsDB[("PostgreSQL: alerts\n(owned by Rules Engine)")]
    AlertsTopic[["Kafka: weather.alerts"]]
    Notifications["WeatherNotifications.Worker"]
    SMS(["SMS\n(Google Fi email-to-SMS gateway)"])
    Predictions["Predictions Worker\n(scheduled, not built yet)"]
    ForecastTopic[["Kafka: weather.forecast"]]
    ForecastsDB[("PostgreSQL: forecasts\n(owned by Predictions)")]
    DashboardAPI["Dashboard.API\n(reads readings/alerts/forecasts, no writes)"]
    DashboardWeb["React Dashboard"]

    OutsideStation -->|HTTP/HTTPS| Gateway
    InsideStation -->|HTTP/HTTPS| Gateway
    Gateway --> RawTopic --> Processor
    Processor --> ReadingsDB
    Processor --> ProcessedTopic --> Rules
    Rules --> AlertsDB
    Rules --> AlertsTopic --> Notifications --> SMS

    ReadingsDB -.pulls history.-> Predictions
    Predictions -.-> ForecastsDB
    Predictions -.-> ForecastTopic -.-> Rules

    ReadingsDB -.-> DashboardAPI
    AlertsDB -.-> DashboardAPI
    ForecastsDB -.-> DashboardAPI
    DashboardAPI --> DashboardWeb

    classDef future stroke-dasharray: 5 5
    class Predictions,ForecastTopic,ForecastsDB future
```

| Kafka topic | Producer | Consumer(s) |
|---|---|---|
| `weather.raw` | WeatherGateway.API | WeatherProcessor.Worker |
| `weather.processed` | WeatherProcessor.Worker | Rules Engine Worker |
| `weather.forecast` | **Predictions Worker** | **Rules Engine Worker** |
| `weather.alerts` | Rules Engine Worker | WeatherNotifications.Worker |

1. **Ingestion + enrichment** — `WeatherGateway.API` → `weather.raw` (Kafka)
   → `WeatherProcessor.Worker` enriches and owns the `readings` table,
   then republishes to `weather.processed`.
2. **Dashboard** (`Dashboard.API` + React/Angular) — reads across
   `readings`, `alerts`, and `forecasts`, but owns none of them and never
   writes. No Kafka dependency; the dashboard's schema stays decoupled
   from event schemas.
3. **Rules Engine + Alerts** — consumes `weather.processed` (real-time
   thresholds) and `weather.forecast` (predicted conditions), owns the
   `alerts` table, and publishes `weather.alerts` for
   `WeatherNotifications.Worker`, which delivers SMS.
4. **Predictions** — scheduled job that pulls historical readings from
   PostgreSQL, runs a model, owns the `forecasts` table, and publishes to
   `weather.forecast` (Kafka) so the Rules Engine can evaluate it.

Each table has exactly one writer; `Dashboard.API` is the only
cross-cutting reader.

## Current Status

Six pieces of this diagram exist today (see `src/` and
`docker-compose.yml`):

- **WeatherGateway.API** — accepts readings, publishes to `weather.raw`.
- **WeatherProcessor.Worker** — consumes `weather.raw`, enriches, writes
  raw readings to **PostgreSQL**, and publishes to `weather.processed`.
- **WeatherRules.Worker** (Rules Engine Worker) — consumes
  `weather.processed`, evaluates threshold rules via
  [microsoft/RulesEngine](https://github.com/microsoft/RulesEngine), owns
  the `alerts` table in **PostgreSQL**, and publishes to `weather.alerts`.
  Rule definitions are JSON workflows stored in **Azure Blob Storage**
  (Azurite locally) rather than in code, so thresholds can change without
  a redeploy; a default rule set is seeded into the blob container on
  first run if none exists. It does not yet consume `weather.forecast`
  (Predictions Worker doesn't exist yet).
- **WeatherNotifications.Worker** — consumes `weather.alerts` and delivers
  SMS for each triggered alert via Google Fi's free email-to-SMS gateway
  (`<10-digit-number>@msg.fi.google.com`, sent over SMTP). Stateless — no
  database, no further publish — and runs as its own consumer group so a
  slow/unreachable SMTP server can't back up alert persistence in
  `WeatherRules.Worker`.
- **Dashboard.API** — read-only API over `readings` and `alerts` in
  **PostgreSQL** (`GET /api/readings`, `GET /api/readings/{stationId}/latest`,
  `GET /api/alerts`). No Kafka dependency and no writes, per the target
  design. Doesn't read `forecasts` yet (Predictions Worker doesn't exist
  yet, so that table doesn't either).
- **Dashboard.Web** — React + TypeScript (Vite) dashboard. Polls
  Dashboard.API every 30 seconds via `GET /api/readings/latest`, which
  returns the latest reading per distinct `station_id` — stations are
  discovered dynamically, so any number of `inside_NN`/`outside_NN`
  devices can report in without a config change. Also polls for recent
  alerts. Mobile-friendly responsive layout. Served via
  nginx in Docker, which reverse-proxies `/api/*` to `dashboard-api` so
  the browser never needs CORS; the Vite dev server does the same via a
  local proxy (`npm run dev`, defaults to `http://localhost:5185` for the
  API).

Predictions Worker is not built yet — the diagram above is the target
design, not the current state.
