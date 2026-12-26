# Architecture

This document explains **how** Elementum works. The [decision records](docs/adr/README.md) explain **why** it is built this way, and which alternatives were considered.

- [Projects](#projects)
- [Importing prices](#importing-prices)
- [Importing historical prices](#importing-historical-prices)
- [Answering requests](#answering-requests)
- [Handling failures](#handling-failures)
- [Components](#components)
- [Folders](#folders)

---

## Projects

Elementum has a hexagonal architecture (ports and adapters). The core contains the rules and the use cases. Everything external is behind an interface (port), and the infrastructure implements these interfaces (adapters). Dependencies only point inwards, and [architecture tests](tests/Elementum.UnitTests/Architecture) check this.

| Project | Layer | Content | Depends on |
|---------|-------|---------|------------|
| **Elementum.Domain** | Core | Entities (`Metal`, `PriceHistory`, `DailyPriceSummary`), value objects (`Currency`, `OhlcCandle`), the calculation of the trading indicators (`TradingAnalysisCalculator`), the catalog of all metals (`MetalCatalog`), and the ports for saving and reading prices | – |
| **Elementum.Contracts** | Core | DTOs of the REST API. The API and the CLI share them. All fields except the links to other pages are required. If a value can be missing, it is `null`. | – |
| **Elementum.Application** | Core | Use cases (import, daily maintenance, live prices, price history, import of historical prices), the quote model (`MarketQuote`) and its checks, options, and the other ports (`IMetalsApiClient`, `IDistributedLockProvider`, `IDatabaseInitializer`) | Domain, Contracts |
| **Elementum.Infrastructure** | Infrastructure | EF Core with MySQL, the client of the metals API, caching, retries and circuit breakers (Polly), the lock, and the export of the metrics | Application, Domain |
| **Elementum.Api** | Presentation | REST API with rate limiting, ETags, security headers, and the API reference | Application, Infrastructure |
| **Elementum.Worker** | Presentation | Imports prices on a schedule, or once with `--run-once`. Imports or removes historical candles from a file with `--import-history` and `--remove-history`. | Application, Infrastructure |
| **Elementum.Cli** | Presentation | Terminal client of the REST API. It does not contain any server code. | Contracts |

## Importing prices

1. **Schedule:** The Worker runs at its start, and then half a second after every full hour (UTC). It repeats a failed or skipped run after 1, 2, 4, … minutes.
2. **Database:** Until this has succeeded once, every run first applies the pending migrations and adds missing metals. MySQL may still be starting, for example after restarting the computer.
3. **Lock:** A run needs a lock in MySQL, so normally only one Worker imports at a time ([record 3](docs/adr/0003-distributed-lock-in-mysql.md)). Even if two imports overlap, the data stays correct. The lock is valid for 30 seconds and is renewed during the run. If it is lost, the run stops.
4. **Checks:** The prices must be plausible. Each metal has its own limits, and the prices in dollars and euros must match the exchange rate, with a difference of at most 2 %.
5. **Saving:** The new prices (ticks) are saved together with their daily candles, in one transaction. Each candle is calculated from all ticks of its day ([record 4](docs/adr/0004-candles-from-all-ticks.md)). A quote belongs to the UTC day of its own timestamp, so a quote that arrives after midnight still becomes the close of the previous day. If another process changes the same candle in the meantime, the save is repeated with the current data (optimistic concurrency).
6. **Daily maintenance:** It runs once a day and after every start. It calculates the candles of all days that still have ticks. Days that are older than the retention period (7 days by default) are finished: their candles are calculated for the last time, and their ticks are deleted, in the same transaction. After that, these candles never change again.

## Importing historical prices

The metals API only offers current prices. Older daily candles come from a CSV file: `--import-history <file>` imports them, and `--remove-history <file>` removes them again.

1. **Checks:** The Worker reads the whole file, and the use case checks every line: metal, currency (USD or EUR), a finished day, at most 4 decimals, plausible prices, and a low and a high that fit to the open and the close. Each metal, currency, and day may appear only once. If one line is wrong, the log lists all errors with their line numbers, and nothing is changed.
2. **Lock:** The command holds the lock of the import of prices, so it never runs at the same time as an import or the daily maintenance.
3. **Saving:** All candles are added in one transaction. A day that already has a candle keeps it.
4. **Removing:** Only candles with exactly the same prices are removed, and never those of days with ticks. So a removal cannot delete what the Worker saved.

## Answering requests

1. **Rate limit:** Each client has its own limit, which applies to an IPv4 address or an IPv6 network (`/64`). `X-Forwarded-For` is only accepted from trusted proxies, so clients cannot forge their address. Health checks have no rate limit. The database check is therefore cached for 5 seconds, and the reverse proxy does not forward any health checks.
2. **Validation:** Wrong values result in `400`. The response lists all problems.
3. **Live prices:** The use case combines the current quote with the candles of its day and of the 7 days before. If there are no saved prices for a value, it is `null`. Otherwise, it would look like a price that has not changed.
4. **Caching:** Quotes stay in memory for 5 minutes and calculated answers for 30 seconds. The price history stays in memory and, if it is configured, in Redis for 60 seconds ([record 6](docs/adr/0006-caching.md)). Parallel requests for the same data share one database query or one call of the metals API. If the client that started it disconnects, it continues for the others. A call of the metals API continues even without any client, and new clients join it. So its quote is not lost, and a failure always counts.
5. **ETags:** They are calculated from the content. Clients that already have the current data get an empty `304` response.
6. **Errors:** They are documents in the format of RFC 9457. Only wrong requests result in a `4xx` status. Everything else is an error of the server or of the metals API (`5xx`), so the alerts notice it. Internal details only appear in the log, together with the correlation ID that every response contains.

## Handling failures

| Failure | What happens |
|---------|--------------|
| **Wrong settings** | If an option or a connection string is missing or wrong, the API and the Worker do not start, and the log says which one. This is checked before anything changes the database. |
| **Connection to the database** | Reading and saving prices is repeated as a whole. If only the answer of a commit was lost, the prices are not saved twice. |
| **Interrupted migration** | The next start finishes it, because every step can be repeated ([record 9](docs/adr/0009-repeatable-migrations.md)). |
| **Metals API** | Each call has a time limit, and short failures are repeated. Empty or implausible data also counts as a failure. After two failed calls in a row, the metals API gets a break of 30 seconds, even if it does not answer at all. During the break, the API returns `503` with the remaining time (`Retry-After`). If the metals API asks for a pause of more than 10 seconds, the call fails immediately. |
| **Redis is down** | Requests continue without it instead of waiting. |
| **Several instances start at the same time** | Only one of them applies the migrations, and the others wait for it. |
| **A service stops** | The alert `ServiceDown` notices it, even if nobody sends a request. Other alerts notice failed imports, a failed maintenance, quotes that never change, server errors, and slow responses. |

Other design decisions:

- **Time:** All projects read the time through `TimeProvider`, and an architecture test checks this. So tests can use a fake clock, for example for midnight, retries, and expiring locks.
- **No authentication:** The API only returns public prices ([record 5](docs/adr/0005-public-read-only-api.md)). In production, only the websites in `CORS_ALLOWED_ORIGIN` may read the responses.
- **HTTPS:** It ends at an optional reverse proxy. The proxy only shares a network with the API, and not with MySQL and Redis (see the [Docker README](docker/README.md#production-cors--https)).

---

## Components

These diagrams show the classes that take part in a request or an import. The shape shows the layer:

- **Rounded ends:** presentation
- **Rounded corners:** application (core)
- **Rectangle:** infrastructure
- **Cylinder or slanted sides:** external systems

Arrows show who calls whom. The core only knows its ports. For example, `LiveQuotesProvider` calls `IMetalsApiClient`, and the infrastructure provides `MetalsApiClient` for it. The classes starting with `Cached` and `Resilient` are decorators: they implement the same interface as the class behind them, and add caching or retries.

### Requests to the API

```mermaid
flowchart TB
    CLIENT(["CLI and other clients"]) -->|HTTP| API(["REST API"])

    API -->|live prices| LIVE_CACHE["CachedLivePricesUseCase<br/>(memory, 30 s)"]
    LIVE_CACHE --> LIVE("LivePricesUseCase")
    LIVE --> QUOTES_CACHE["CachedLiveQuotesProvider<br/>(memory, 5 min,<br/>circuit breaker)"]
    QUOTES_CACHE --> QUOTES("LiveQuotesProvider<br/>(checks the quote)")
    QUOTES --> CALL["MetalsApiClient<br/>(time limits, retries,<br/>circuit breaker)"]
    CALL --> METALS[/"Metals API"/]

    API -->|price history| HISTORY_CACHE["CachedGetPriceHistoryUseCase<br/>(memory and Redis, 60 s)"]
    HISTORY_CACHE --> HISTORY("GetPriceHistoryUseCase")
    HISTORY_CACHE -.-> REDIS[("Redis<br/>(optional)")]

    LIVE --> READ["ResilientPriceHistory-<br/>ReadRepository<br/>(retries)"]
    HISTORY --> READ
    READ --> REPOSITORY["PriceHistoryRepository"]
    REPOSITORY --> MYSQL[("MySQL")]

    classDef presentation fill:#dbeafe,stroke:#2563eb,color:#111827
    classDef core fill:#fef3c7,stroke:#b45309,color:#111827
    classDef infrastructure fill:#dcfce7,stroke:#15803d,color:#111827
    classDef external fill:#f3f4f6,stroke:#4b5563,color:#111827
    class CLIENT,API presentation
    class LIVE,QUOTES,HISTORY core
    class LIVE_CACHE,QUOTES_CACHE,CALL,HISTORY_CACHE,READ,REPOSITORY infrastructure
    class METALS,REDIS,MYSQL external
```

### A run of the Worker

```mermaid
flowchart TB
    JOB(["Worker: MetalsIngestionJob"])

    JOB -->|"1: migrations"| INITIALIZER["DatabaseInitializer"]
    JOB -->|"2: lock"| LOCK["EfCoreDistributed-<br/>LockProvider"]
    JOB -->|"3: import"| INGEST("IngestPricesUseCase")
    JOB -->|"4: once a day"| MAINTENANCE("RunDailyMaintenance-<br/>UseCase")

    INGEST --> QUOTES("LiveQuotesProvider<br/>(checks the quote)")
    QUOTES --> CALL["MetalsApiClient<br/>(time limits, retries,<br/>circuit breaker)"]
    CALL --> METALS[/"Metals API"/]

    INGEST --> REPOSITORIES["Resilient repositories<br/>(retries)"]
    MAINTENANCE --> REPOSITORIES
    REPOSITORIES --> REPOSITORY["PriceHistoryRepository<br/>(optimistic concurrency)"]

    INITIALIZER --> MYSQL[("MySQL")]
    LOCK --> MYSQL
    REPOSITORY --> MYSQL

    classDef presentation fill:#dbeafe,stroke:#2563eb,color:#111827
    classDef core fill:#fef3c7,stroke:#b45309,color:#111827
    classDef infrastructure fill:#dcfce7,stroke:#15803d,color:#111827
    classDef external fill:#f3f4f6,stroke:#4b5563,color:#111827
    class JOB presentation
    class INGEST,MAINTENANCE,QUOTES core
    class INITIALIZER,LOCK,CALL,REPOSITORIES,REPOSITORY infrastructure
    class METALS,MYSQL external
```

With `--import-history` and `--remove-history`, the Worker runs `HistoryImportJob` instead. It uses the same steps 1 and 2, and then `ImportHistoryUseCase`.

The API and the Worker can also send metrics to Prometheus (OTLP).

---

## Folders

```
Elementum/
├── .config/dotnet-tools.json           # Fixed versions of the tools (Stryker, ReportGenerator, dotnet-ef)
├── .github/                            # CI (build, tests, mutation tests, smoke test, security, Docker), releases, Dependabot
├── docker/                             # Docker Compose
│   ├── docker-compose.yml              # MySQL, Redis, API, and Worker
│   ├── docker-compose.edge.yml         # Optional: reverse proxy for HTTPS
│   ├── docker-compose.monitoring.yml   # Optional: Prometheus and Grafana
│   ├── docker-compose.move-database.yml # Once: copies the database of an older version
│   ├── docker-compose.smoke.yml        # Override for the smoke test (fake metals API, separate project)
│   ├── monitoring/                     # Alert rules with tests, Grafana dashboard
│   ├── Caddyfile                       # Settings of the reverse proxy
│   └── .env.example
├── docs/
│   ├── adr/                            # Decision records
│   ├── api/API-Endpoints.md            # All endpoints with examples and errors
│   └── screenshots/
├── samples/                            # Synthetic demo history to import, and the script that made it
├── scripts/                            # Local start/stop scripts and the checks of the CI
├── src/                                # Production code, grouped by layer
│   ├── Core/                           # Independent of the outer layers
│   │   ├── Elementum.Contracts/
│   │   ├── Elementum.Domain/
│   │   └── Elementum.Application/
│   ├── Infrastructure/
│   │   └── Elementum.Infrastructure/
│   └── Presentation/                   # The three applications
│       ├── Elementum.Api/
│       ├── Elementum.Worker/
│       └── Elementum.Cli/
├── tests/                              # The folders mirror the projects in src/
│   ├── Shared/                         # Sample data for both test projects
│   ├── Elementum.UnitTests/            # Unit tests, and Architecture/ with the architecture tests
│   └── Elementum.IntegrationTests/     # API (in memory), MySQL (Testcontainers), Worker + MySQL + API, CLI + API
├── .editorconfig                       # Code style and analyzer rules, checked in every build
├── .gitleaks.toml                      # Extra rules for the secret scan in the CI
├── Directory.Build.props               # .NET version, analyzers, warnings as errors (Release)
├── Directory.Packages.props            # Versions of all NuGet packages
├── Elementum.slnx                      # Solution. Its folders mirror src/ and tests/.
├── global.json                         # Minimum version of the .NET SDK
└── nuget.config
```
