# Weather Home Station

A home weather station (ESP32 + BME280 + wind/rain/light sensors) feeding a
distributed, event-driven backend built to practice distributed systems
patterns (Kafka, workers, CQRS-ish read/write splits) and to experiment with
AI-based weather prediction using my own sensor data.

## Target Architecture

Four systems, connected by Kafka (events) and PostgreSQL (shared source of
truth for reads):

```mermaid
flowchart TD
    Station["OUTSIDE STATION\nESP32 + BME280 + Wind + Rain + Light"]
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

    Station -->|HTTP/HTTPS| Gateway --> RawTopic --> Processor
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

### Note: current enrichment is not enough for real prediction

`WeatherReading` (both `WeatherGateway.API` and `WeatherProcessor.Worker`)
only carries `Temperature`, `Humidity`, and `Pressure` — wind, rain, and
light aren't in the schema yet, despite being listed as station sensors.
`WeatherEnrichmentCalculator` only derives dew point, heat index, absolute
humidity, and vapor pressure deficit — all deterministic functions of
temperature + humidity, good for dashboard display but not new signal for
a model.

Before building the Predictions Worker:

- **Add wind + rain (+ light if easy) to the ingestion schema.** Pressure
  tendency + wind shift are the classic short-term forecasting signals;
  months of temp/humidity/pressure-only history can't be recovered later.
- **Decide where trend features live.** Instantaneous readings are weak
  predictors — 3h pressure/temp tendency matters more. `Enrich()` only
  sees one reading at a time, so this likely belongs in the Predictions
  Worker (windowed SQL query over history) rather than in enrichment.
- **Add time/seasonality features** (hour-of-day, day-of-year) cheaply at
  the Predictions Worker/query layer.
- **Handle data quality** (sensor dropout, duplicate/out-of-order
  timestamps) before relying on the logged history for training.
