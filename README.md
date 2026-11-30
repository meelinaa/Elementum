<div align="center">
  <img width="100%" alt="Elementum Banner" src="https://github.com/user-attachments/assets/ea4edcb2-94d2-41b8-8d60-de1f83949946" />

  # Elementum
  
  **A modern, full-stack .NET application for real-time precious metal price tracking and trading analytics.**

  [![CI/CD Pipeline](https://github.com/meelinaa/Elementum/actions/workflows/ci.yml/badge.svg)](https://github.com/meelinaa/Elementum/actions/workflows/ci.yml)
  ![.NET 11](https://img.shields.io/badge/.NET-11.0-512BD4?logo=dotnet)
  ![ASP.NET Core](https://img.shields.io/badge/ASP.NET_Core-11.0-512BD4?logo=dotnet)
  ![MySQL](https://img.shields.io/badge/MySQL-8.4-4479A1?logo=mysql&logoColor=white)
  ![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)
  [![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
</div>

<br />

---

## Table of Contents

- [Problem & Solution](#problem--solution)
- [Project Overview](#project-overview)
- [Tech Stack](#tech-stack)
- [Architecture & Design](#architecture--design)
- [Repository Structure](#repository-structure)
- [Prerequisites](#prerequisites)
- [Getting Started](#getting-started)
- [Running Automated Tests](#running-automated-tests)
- [Screenshots](#screenshots)
- [Related Documentation](#related-documentation)
- [License](#license)

---

## Problem & Solution

> **Problem:** Tracking precious metal spot prices over time (per metal, currency, and historical trends) usually requires manually aggregating fragmented data sources, dealing with API rate limits, and lacking consolidated technical analytics.
>
> **Solution:** **Elementum** automates periodic background price ingestion, consolidates daily candle data, and exposes real-time market overviews and technical trading indicators through a high-performance REST API and an interactive Terminal UI (CLI) — powered by a shared MySQL database with Polly v8 resilience, HybridCache L1/L2 caching, distributed locking, and IP-based rate limiting.

- **Stack:** .NET 11 (C# 15), ASP.NET Core, MySQL 8.4, Entity Framework Core, Docker & Docker Compose.
- **Key Capabilities:** Versioned endpoints (`/api/v1`), live market overviews (USD & EUR), real-time technical trading metrics (OHLC, spread, volatility %, bullish/bearish indicators), historical tick queries with `from`/`to` and `skip`/`take`, daily candles for charts, fail-fast configuration validation, Kubernetes-style health probes (`/health/live`, `/health/ready`), and 1-command Docker Compose deployment.

---

## Project Overview

**Elementum** is structured into decoupled architectural layers:

| Component | Layer | Description |
|-----------|-------|-------------|
| **Elementum.Domain** | Domain | Pure enterprise business models (`Metal`, `PriceHistory`, `DailyPriceSummary`), value objects (`Currency`, `OhlcCandle`), domain service (`TradingAnalysisCalculator`), the catalog of all metals (`MetalCatalog`), and the repository ports. |
| **Elementum.Contracts** | Contracts | DTOs of the REST API, shared by the API and the CLI. Has no dependencies. |
| **Elementum.Application** | Application | Use cases (`IngestPricesUseCase`, `LivePricesUseCase`, `GetPriceHistoryUseCase`), the quote model (`MarketQuote`), the other ports (`IMetalsApiClient`, `IDistributedLockProvider`, `IDatabaseInitializer`), mappers, and fail-fast options. |
| **Elementum.Infrastructure** | Infrastructure (Driven Adapters) | EF Core MySQL, Polly v8 (`Microsoft.Extensions.Http.Resilience`), `MetalsApiClient`, HybridCache for the price history (L1 + optional Redis L2), the live prices, and the upstream quotes (L1 only), EF Core distributed lock. |
| **Elementum.Api** | Presentation (Driving Adapter) | ASP.NET Core REST API exposing live prices, trading indicators, and historical data with IP-based Rate Limiting. |
| **Elementum.Worker** | Presentation (Driving Adapter) | Background daemon for periodic price ingestion, candle consolidation, retention cleanup, and `System.Diagnostics.Metrics` instrumentation (`IngestionMetrics`). |
| **Elementum.Cli** | Presentation (Driving Adapter) | Interactive console TUI client for the API. Only uses the contracts, not the server code: live dashboard, trading indicators, and price history charts. |
| **docker** | Deployment | Docker Compose: MySQL, Redis, API, Worker, optional Caddy. |

---

## Tech Stack

- **Runtime & Framework:** .NET 11 (C# 15)
- **Architecture:** Hexagonal / Clean Architecture (Ports & Adapters)
- **API & Security:** ASP.NET Core (REST), OpenAPI, IP-based Rate Limiting (`Microsoft.AspNetCore.RateLimiting`), `ProblemDetails` errors (RFC 9457, formerly RFC 7807), per-request timeouts
- **Configuration:** Fail-Fast Options Pattern with DataAnnotations validation (`ValidateDataAnnotations().ValidateOnStart()`)
- **Data & Persistence:** MySQL 8.4, Entity Framework Core 10 ([why not 11?](docs/adr/0008-dotnet-11-and-ef-core-10.md)), structured initialization & migrations
- **Caching & Concurrency:** Microsoft HybridCache (`Microsoft.Extensions.Caching.Hybrid`): L1 memory + optional L2 Redis. Distributed locking is **MySQL/EF**, not Redis.
- **Resilience:** Polly **v8** via `Microsoft.Extensions.Http.Resilience` (`AddStandardResilienceHandler`): HTTP timeout + retry + circuit breaker. Another circuit breaker also counts responses without a plausible quote. Database retries via Polly v8 `ResiliencePipeline` on the port decorator.
- **Observability:** Serilog with `X-Correlation-ID`, health probes (`/health/live`, `/health/ready`), and metrics with OpenTelemetry (OTLP). Optional: Prometheus with tested alert rules, and a ready-made Grafana dashboard
- **Testing:** xUnit. HTTP tests use `WebApplicationFactory` + EF **InMemory**, and persistence/migration tests use **Testcontainers MySQL**. An **end-to-end test** runs the real Worker, MySQL, and API together, and a **smoke test** checks the full Docker Compose stack over HTTP. **Architecture tests** (NetArchTest) check the dependency rules, and **mutation tests** (Stryker.NET) check the quality of the unit tests.

---

## Architecture & Design

### C4 Container & Hexagonal Architecture Model

```mermaid
flowchart TB
    subgraph Clients["Presentation"]
        CLI["Terminal CLI<br/>(Elementum.Cli)"]
        BROWSER["Web / Mobile Clients<br/>(External Consumer)"]
        WORKER["Daemon Worker<br/>(Elementum.Worker)"]
        API["REST API Host<br/>(Elementum.Api)<br/>[Rate Limiting, ETags, RFC 9457]"]
    end

    subgraph Application["Application"]
        UC_LIVE["LivePricesUseCase"]
        UC_HIST["GetPriceHistoryUseCase"]
        UC_INGEST["IngestPricesUseCase"]
        APP_PORTS["Outbound Interfaces<br/>(IMetalsApiClient, ILiveQuotesProvider,<br/>IDistributedLockProvider, IDatabaseInitializer)"]
    end

    subgraph Domain["Domain"]
        ENTITIES["Entities & Aggregates<br/>(Metal, PriceHistory, DailyPriceSummary)"]
        VO["Value Objects<br/>(Currency, OhlcCandle)"]
        DS["Domain Services<br/>(TradingAnalysisCalculator)"]
        DOMAIN_PORTS["Outbound Ports<br/>(IPriceHistoryReadRepository,<br/>IPriceHistoryWriteRepository)"]
    end

    subgraph Infrastructure["Infrastructure"]
        HIST_CACHE["CachedGetPriceHistoryUseCase<br/>[HybridCache: L1 Memory + optional L2 Redis]"]
        LIVE_CACHE["CachedLivePricesUseCase<br/>[HybridCache: L1 Memory only, 30 s]"]
        QUOTE_CACHE["CachedLiveQuotesProvider<br/>[HybridCache: L1 Memory only, 5 min]"]
        REPO_READ["ResilientPriceHistoryReadRepository<br/>[Polly v8 Pipeline, AsNoTracking]"]
        REPO_WRITE["ResilientPriceHistoryWriteRepository<br/>[Polly v8, Optimistic Concurrency]"]
        API_CLIENT["MetalsApiClient<br/>[Polly Standard Resilience]"]
        LOCK_PROV["EfCoreDistributedLockProvider<br/>[Table distributed_locks, Optimistic Concurrency]"]
    end

    subgraph External["External Systems"]
        MYSQL[("MySQL 8.4 Database<br/>[Normalized Relational Schema]")]
        REDIS[("Redis 7 (Optional)<br/>[Distributed L2 Cache]")]
        EDELMETALLE["External Metals API<br/>(api.edelmetalle.de)"]
        MONITORING["Prometheus & Grafana (Optional)<br/>[Metrics, Alerts, Dashboard]"]
    end

    CLI -->|HTTP GET /api/v1| API
    BROWSER -->|HTTP GET /api/v1| API
    WORKER -->|Periodic Trigger| UC_INGEST

    API -->|Live prices| LIVE_CACHE
    LIVE_CACHE -->|Cache miss| UC_LIVE
    API -->|History| HIST_CACHE
    HIST_CACHE -->|Cache miss| UC_HIST
    UC_LIVE --> APP_PORTS
    UC_LIVE --> DOMAIN_PORTS
    UC_HIST --> DOMAIN_PORTS
    UC_INGEST --> APP_PORTS
    UC_INGEST --> DOMAIN_PORTS

    Infrastructure -.->|Implements| APP_PORTS
    Infrastructure -.->|Implements| DOMAIN_PORTS

    HIST_CACHE -.-> REDIS
    QUOTE_CACHE -->|Cache miss| API_CLIENT
    REPO_READ --> MYSQL
    REPO_WRITE --> MYSQL
    LOCK_PROV --> MYSQL
    API_CLIENT --> EDELMETALLE
    API -.->|Metrics via OTLP| MONITORING
    WORKER -.->|Metrics via OTLP| MONITORING
```

- **Fail-Fast Configuration:** Missing connection strings, invalid URLs, and out-of-range intervals stop the host at startup. The error message names the setting and appears on the console even if no logging is configured.
- **Contract Decoupling (DTOs):** Domain and EF entities are never exposed across HTTP boundaries. All responses are projected via `PriceHistoryMapper`.
- **IP-Based Rate Limiting:** Built-in partition-based rate limiter returns `429 Too Many Requests` with ProblemDetails when limits are exceeded. `X-Forwarded-For` is only accepted from configured proxy networks, so clients cannot bypass the limit with a forged header. Health probes are not limited.
- **Upstream Protection:** Live quotes are validated before they are served or cached. Empty or implausible data leads to `502` and a timeout to `504`, instead of a response with 0 USD. Short upstream failures, including empty `200` responses, are retried.
- **Reproducible Daily Candles:** Every save recalculates the affected daily candles from all ticks of the day, in the same transaction. The result does not depend on the order, the time, or the number of runs. Each quote belongs to the UTC day of its own timestamp, so a quote that arrives after midnight still becomes the close of the previous day.
- **Safe Parallel Writes:** If another process changes the same candle in the meantime, the save is repeated with the current data (optimistic concurrency). Tests with real MySQL let another process write before every single step and break the connection before and after the commit. The Worker renews its distributed lock during a run and stops the run if the lock is lost.
- **Cache Stampede Protection:** Parallel requests for the same uncached data share one database query or one upstream call. It also completes if the client that started it disconnects. Redis is optional: if it is down, requests continue without it instead of waiting.
- **Efficient Polling:** Live prices are calculated at most every 30 seconds, no matter how many clients ask for them. Cached answers are immutable, so all requests share one instance. ETags are calculated from the content: clients that already have the current data get an empty `304` response, and every change results in a new ETag.
- **Testable Time:** All projects use the clock only through `TimeProvider`; an architecture test checks this. Midnight, retries, and expiring locks are tested with a fake clock, without real waiting times.
- **Public read API (no auth, by design):** All HTTP endpoints are GET-only market quotes (Gold, Silver, Platinum, Palladium) sourced from a public upstream (`api.edelmetalle.de`). There are no accounts, personal data, or writes to authorize. Rate limiting is the abuse control.
- **Production CORS & TLS:** Compose sets `Cors__AllowedOrigins` from `CORS_ALLOWED_ORIGIN`. HTTPS ends at an optional reverse proxy (Caddy), which only shares a network with the API. The API accepts forwarded headers only from this proxy (see the [Docker README](docker/README.md#production-cors--https)).

---

## Repository Structure

```
Elementum/
├── .config/dotnet-tools.json           # Fixed versions of the test tools (Stryker, ReportGenerator)
├── .github/                            # CI (build, tests, mutation tests, smoke test, security, Docker), releases, Dependabot
├── docker/                             # Docker Compose (MySQL + Redis + API + Worker + optional Caddy)
│   ├── docker-compose.yml
│   ├── docker-compose.edge.yml         # Optional: reverse proxy for HTTPS
│   ├── docker-compose.monitoring.yml   # Optional: Prometheus and Grafana
│   ├── docker-compose.smoke.yml        # Override for the smoke test (fake upstream, separate project)
│   ├── monitoring/                     # Alert rules with tests, Grafana dashboard
│   ├── Caddyfile                       # Settings of the reverse proxy
│   ├── .env.example
│   └── README.md
├── docs/                               # Project documentation
│   ├── adr/                            # Architecture decision records
│   ├── api/API-Endpoints.md            # REST routes & DTO contracts
│   └── screenshots/
├── scripts/                            # Local start/stop scripts and the checks of the CI
├── src/                                # Production code, grouped by layer
│   ├── Core/                           # Business core, independent of the outer layers
│   │   ├── Elementum.Contracts/        # DTOs of the REST API, shared with the CLI
│   │   ├── Elementum.Domain/           # Domain entities, value objects, constants & ports
│   │   └── Elementum.Application/      # Use cases, mappers & configuration options
│   ├── Infrastructure/                 # Driven adapters
│   │   └── Elementum.Infrastructure/   # EF Core, HybridCache, external API client & Polly resilience
│   └── Presentation/                   # Driving adapters (executable hosts)
│       ├── Elementum.Api/              # ASP.NET Core REST API & Rate Limiting
│       ├── Elementum.Worker/           # Background ingestion daemon & metrics
│       └── Elementum.Cli/              # Interactive Console CLI (TUI)
├── tests/                              # Test code only; folders mirror the projects in src/
│   ├── Elementum.UnitTests/            # Unit tests per project + Architecture/ (NetArchTest rules)
│   └── Elementum.IntegrationTests/     # HTTP (InMemory), MySQL (Testcontainers), and Worker + MySQL + API
├── .editorconfig                       # Code style and analyzer rules, checked in every build
├── .gitleaks.toml                      # Extra rules for the secret scan in CI
├── CHANGELOG.md                        # Changes, including breaking changes
├── CONTRIBUTING.md                     # Setup, guidelines, and checks for contributions
├── Directory.Build.props               # .NET version, analyzers, warnings as errors (Release), Central Package Management
├── Directory.Packages.props            # Central Package Management — single NuGet version list
├── Elementum.slnx                      # Central .NET solution (solution folders mirror src/ and tests/)
├── global.json                         # Minimum version of the .NET SDK
├── LICENSE                             # MIT
├── nuget.config
├── SECURITY.md                         # Security measures, and how to report a vulnerability
└── README.md                           # This file
```

---

## Prerequisites

- **Docker** with Docker Compose (runs MySQL 8.4, optionally also Redis, the API, and the Worker)
- **.NET 11 SDK** for options 1 and 3, the CLI, and the tests

---

## Getting Started

Every option needs the database credentials once. Run this in the repository root, then set `MYSQL_ROOT_PASSWORD`, `MYSQL_USER`, and `MYSQL_PASSWORD` in `docker/.env`:

```bash
cp docker/.env.example docker/.env
```

> [!NOTE]
> MySQL keeps the passwords from its first start. The Docker README describes [how to change them](docker/README.md#new-passwords) and [how to update an older version](docker/README.md#updating-from-an-older-version).

### Option 1: Startup Script (Windows)

Starts MySQL in Docker, then the API, Worker, and CLI in separate windows:

```powershell
.\scripts\start-all.ps1
```

You can also double-click `scripts\start-all.bat`. The script passes the credentials from `docker/.env` to the API and Worker, so no further configuration is needed. To stop everything, close the CLI window or press `Q` in the script window. You can also run `.\scripts\stop-all.ps1`.

---

### Option 2: Docker Compose (Database, API, and Worker)

1. Build and start all containers:
   ```bash
   docker compose -f docker/docker-compose.yml up -d --build --wait
   ```
2. Open the API:
   - API reference: <http://localhost:5093/scalar/v1>
   - Live prices: <http://localhost:5093/api/v1/prices/live>
   - Health: <http://localhost:5093/health/ready>
3. Start the CLI (optional, needs the .NET SDK):
   ```bash
   dotnet run --project src/Presentation/Elementum.Cli
   ```

---

### Option 3: Manual Local Development

1. Start MySQL:
   ```bash
   docker compose -f docker/docker-compose.yml up -d --wait mysql
   ```
2. In `src/Presentation/Elementum.Api` and `src/Presentation/Elementum.Worker`, copy `appsettings.Development.json.example` to `appsettings.Development.json`. Set the user and password from `docker/.env` in both copies. These files are not committed; all other settings are in `appsettings.json`.
3. Start the API, the Worker, and the CLI in separate terminals:
   ```bash
   dotnet run --project src/Presentation/Elementum.Api
   dotnet run --project src/Presentation/Elementum.Worker
   dotnet run --project src/Presentation/Elementum.Cli
   ```

---

### Optional: Monitoring

Prometheus and Grafana can be added to option 2. The dashboard shows the price import, the API requests and response times, the upstream, the database, and the resources:

```bash
docker compose -f docker/docker-compose.yml -f docker/docker-compose.monitoring.yml up -d --build --wait
```

Open <http://localhost:3001>. No login is needed. The [Docker README](docker/README.md#monitoring) describes the alerts and how to add services that run without Docker.

---

## Running Automated Tests

Docker must be running, because the persistence tests start their own MySQL container:

```bash
dotnet test Elementum.slnx
```

The CI also runs the following checks and fails if one of them fails. They work locally, too (on Windows in Git Bash):

| Check | Command |
|-------|---------|
| **Coverage:** at least 90 % of the lines and 85 % of the branches | `bash scripts/check-coverage.sh` |
| **Mutation tests:** Stryker changes the domain and the application layer in many small ways. At least 98 % of these changes must make a test fail. | `bash scripts/mutation-tests.sh` |
| **Smoke test:** builds and starts the full stack in an isolated Compose project, checks it over HTTP, and removes everything afterwards (Docker Compose 2.24.4 or newer) | `bash scripts/smoke-test.sh` |
| **Monitoring:** checks the configuration and tests the alert rules | `bash scripts/check-monitoring.sh` |
| **Vulnerable packages:** no NuGet package may have a known vulnerability with the severity High or Critical | `bash scripts/check-vulnerabilities.sh` |

Every build also checks Microsoft's recommended analyzers and the code style rules in `.editorconfig`. In Release, a violation is an error.

---

## Screenshots

All screenshots show sample data. The CLI starts in EUR, and <kbd>C</kbd> switches between EUR and USD.

### Main Menu
<img src="docs/screenshots/cli-main-menu.png" alt="Main menu of the CLI with the entries Dashboard, Trading, History, Info and Exit" width="680" />

### Dashboard
<img src="docs/screenshots/cli-dashboard.png" alt="Prices of all four metals in USD and EUR, and their change since the start of the day" width="640" />

### Trading View
<img src="docs/screenshots/cli-trading.png" alt="Trading analysis of gold: high, low, open, change, previous close and volatility" width="640" />

### History View
<img src="docs/screenshots/cli-history.png" alt="Price chart of gold for the last 30 days, with a sparkline" width="660" />

### Info
<img src="docs/screenshots/cli-info.png" alt="Information about Elementum, the address of the API and the folder of the log files" width="640" />

### API Reference
<img src="docs/screenshots/api-reference.png" alt="API reference of the endpoint for daily candles, with descriptions of all parameters and responses" width="860" />

### Monitoring
The test setup included a short outage of the metals API and more requests than the rate limit allows:

<img src="docs/screenshots/grafana-dashboard.png" alt="Grafana dashboard with the price import, the REST API, the metals API, the database, memory and CPU" width="860" />

---

## Related Documentation

- [Changelog](CHANGELOG.md) — All important changes, including breaking changes
- [Contributing](CONTRIBUTING.md) — Setup, guidelines, and checks for contributions
- [Security policy](SECURITY.md) — Security measures, and how to report a vulnerability
- [Architecture Decision Records](docs/adr/README.md) — Why Elementum is built this way, and which alternatives were considered
- [API-Endpoints.md](docs/api/API-Endpoints.md) — Complete REST API route documentation & DTOs
- [Elementum.Api README](src/Presentation/Elementum.Api/README.md) — API architecture, rate limiting & hosting
- [Elementum.Worker README](src/Presentation/Elementum.Worker/README.md) — Worker scheduling, daemon mode & metrics
- [Elementum.Cli README](src/Presentation/Elementum.Cli/README.md) — Console client navigation & keyboard shortcuts
- [Docker README](docker/README.md) — Docker Compose configuration & deployment

---

## License

[MIT](LICENSE)
