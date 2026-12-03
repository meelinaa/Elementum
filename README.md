<div align="center">
  <img width="100%" alt="Elementum Banner" src="https://github.com/user-attachments/assets/ea4edcb2-94d2-41b8-8d60-de1f83949946" />

  # Elementum

  **Saves the prices of gold, silver, platinum, and palladium, and turns them into daily candles, trading indicators, and charts.**

  [![CI/CD Pipeline](https://github.com/meelinaa/Elementum/actions/workflows/ci.yml/badge.svg)](https://github.com/meelinaa/Elementum/actions/workflows/ci.yml)
  ![.NET 11](https://img.shields.io/badge/.NET-11.0-512BD4?logo=dotnet)
  ![ASP.NET Core](https://img.shields.io/badge/ASP.NET_Core-11.0-512BD4?logo=dotnet)
  ![MySQL](https://img.shields.io/badge/MySQL-8.4-4479A1?logo=mysql&logoColor=white)
  ![Docker](https://img.shields.io/badge/Docker-Compose-2496ED?logo=docker&logoColor=white)
  [![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)

  <img src="docs/screenshots/cli-demo.gif" alt="Demo of the terminal client: market overview, trading analysis of gold in EUR and USD, price chart of gold for 30 days, and of silver for 12 months" width="780" />
</div>

Elementum is a **portfolio project** for .NET. Every hour, a **Worker** imports the prices of a public metals API and calculates daily candles. A **REST API** returns the current prices, trading indicators, and the price history. A **terminal client** (CLI) shows them in tables and charts. Older daily candles can be imported from a CSV file.

Four metals would not need this much architecture. That is intended: the project shows how to build, test, and run a service whose data stays correct, even if several instances write at the same time, the connection breaks, or an update is interrupted.

## What this project shows

- **Correct data with parallel writes:** Every import calculates the daily candles from all prices of the day, in the same transaction. Their values do not depend on the order or the number of imports.
  *Evidence:* [decision record 4](docs/adr/0004-candles-from-all-ticks.md), and [tests with a real MySQL database](tests/Elementum.IntegrationTests/Infrastructure/Outbound/Data/Repositories/PriceHistoryRepositoryMySqlTests.cs) in which another process writes before every single step
- **Planned failures:** If the connection breaks while prices are being saved, the next attempt does not create duplicates. The next start finishes an interrupted database update. Implausible prices are rejected. If the metals API is broken, it gets a break, and the API tells its clients how long it takes.
  *Evidence:* tests that [break the connection](tests/Elementum.IntegrationTests/Infrastructure/Outbound/Data/Resilience/DatabaseResilienceTests.cs), [interrupt the update after every command](tests/Elementum.IntegrationTests/Infrastructure/Outbound/Data/MigrationMySqlTests.cs), or [simulate a broken metals API](tests/Elementum.IntegrationTests/Api/UpstreamResponseIntegrationTests.cs)
- **Architecture rules as tests:** In this hexagonal architecture, the core does not know the database, HTTP, or the format of the metals API. Tests check the dependencies, and also that all projects read the time through `TimeProvider`, so tests can use a fake clock. Some of them contain deliberate violations to prove that the rules work.
  *Evidence:* [architecture tests](tests/Elementum.UnitTests/Architecture), and [decision record 1](docs/adr/0001-hexagonal-architecture.md), which also names the costs of this architecture
- **Checks beyond unit tests:** On every push, the CI also changes the code of the core in many small ways, and at least 98 % of these changes must make a test fail. A smoke test starts the whole Docker setup and checks HTTPS, the rate limit, and restoring a backup. The alert rules of the monitoring have their own tests.
  *Evidence:* [CI](.github/workflows/ci.yml), [smoke test](scripts/smoke-test.sh), and [tests of the alert rules](docker/monitoring/prometheus/alerts.test.yml)

## Known limits

- **Not for trading:** The prices come from a single, public source. They are usually a few minutes old, and the API caches them for up to 5.5 minutes. If this source is down, only the saved prices are available.
- **No data from the past:** The source only offers current prices. If the Worker does not run for a whole day, this day has no candle. Older candles can only be imported from a file. The [demo file](samples/README.md) contains a year of **synthetic** prices, not real ones. Single prices are deleted after 7 days by default, and only the candles are kept.
- **No accounts:** The API is public and read-only ([why?](docs/adr/0005-public-read-only-api.md)). Each instance counts the requests for the rate limit on its own.
- **No web interface and no load tests:** There are no figures for the performance under load.

---

## Getting started

You need [Docker](https://docs.docker.com/get-docker/) with Docker Compose.

1. Get the code and create the settings:
   ```bash
   git clone https://github.com/meelinaa/Elementum.git
   cd Elementum
   cp docker/.env.example docker/.env
   ```
2. In `docker/.env`, set `MYSQL_ROOT_PASSWORD`, `MYSQL_USER`, and `MYSQL_PASSWORD`.
3. Build and start the database, the API, and the Worker:
   ```bash
   docker compose -f docker/docker-compose.yml up -d --build --wait
   ```
4. Open the [API reference](http://localhost:5093/scalar/v1) or the [current prices](http://localhost:5093/api/v1/prices/live).
5. Start the CLI (optional, needs the [.NET 11 SDK](https://dotnet.microsoft.com/download)):
   ```bash
   dotnet run --project src/Presentation/Elementum.Cli
   ```

To stop everything and keep the database:

```bash
docker compose -f docker/docker-compose.yml down --remove-orphans
```

> [!NOTE]
> MySQL keeps the passwords from its first start. The Docker README describes [how to change them](docker/README.md#new-passwords) and [how to update an older version](docker/README.md#updating-from-an-older-version).

<details>
<summary><b>Start with one click on Windows</b></summary>

After steps 1 and 2, double-click `scripts\start-all.bat`. It starts MySQL in Docker, and the API and the Worker in separate windows. As soon as both are running, it shows how to start the CLI in another terminal. This also needs the .NET 11 SDK. The script passes the passwords from `docker/.env` to the API and the Worker.

To stop everything, press `Q` in the window of the script, or run `scripts\stop-all.bat`.

</details>

<details>
<summary><b>Run the projects without Docker (except for MySQL)</b></summary>

1. After steps 1 and 2, start only MySQL:
   ```bash
   docker compose -f docker/docker-compose.yml up -d --wait mysql
   ```
2. In `src/Presentation/Elementum.Api` and `src/Presentation/Elementum.Worker`, copy `appsettings.Development.json.example` to `appsettings.Development.json`. Set the user and the password from `docker/.env` in both copies. Git ignores these files. All other settings are in `appsettings.json`.
3. Start the API, the Worker, and the CLI in separate terminals:
   ```bash
   dotnet run --project src/Presentation/Elementum.Api
   dotnet run --project src/Presentation/Elementum.Worker
   dotnet run --project src/Presentation/Elementum.Cli
   ```

</details>

**HTTPS, monitoring, and backups:** The [Docker README](docker/README.md) describes how to add a reverse proxy and the Grafana dashboard, and how to back up the database.

---

## Architecture

```mermaid
flowchart LR
    METALS["Public metals API"]
    WORKER["Worker<br/>(hourly import)"]
    API["REST API"]
    CLI["CLI"]
    MYSQL[("MySQL 8.4")]
    REDIS[("Redis<br/>(optional cache)")]
    MONITORING["Prometheus & Grafana<br/>(optional)"]

    WORKER -->|current prices| METALS
    API -->|current prices| METALS
    WORKER -->|prices, candles, lock| MYSQL
    API -->|prices, candles| MYSQL
    API -.-> REDIS
    CLI -->|HTTP| API
    WORKER -.->|metrics| MONITORING
    API -.->|metrics| MONITORING
```

The API and the Worker share the same core and the same database. [ARCHITECTURE.md](ARCHITECTURE.md) explains the projects, the most important mechanisms, and the folders. The [decision records](docs/adr/README.md) explain the reasons and the alternatives.

| Area | Technologies |
|------|--------------|
| **Platform** | .NET 11, C# 15, ASP.NET Core |
| **Data** | MySQL 8.4, Entity Framework Core 10 ([why not 11?](docs/adr/0008-dotnet-11-and-ef-core-10.md)), HybridCache with optional Redis |
| **Resilience** | Polly 8: time limits, retries, and circuit breakers |
| **Operation** | Docker Compose, Caddy, Serilog, OpenTelemetry, Prometheus, Grafana |
| **Tests** | xUnit, Testcontainers, NetArchTest, Stryker.NET |

---

## Running automated tests

Docker must be running, because some tests start their own MySQL container:

```bash
dotnet test Elementum.slnx
```

The CI also runs these checks and fails if one of them fails. They work locally, too (on Windows in Git Bash):

| Check | Command |
|-------|---------|
| **Coverage:** at least 90 % of the lines and 85 % of the branches | `bash scripts/check-coverage.sh` |
| **Mutation tests:** Stryker changes the domain and the application layer in many small ways. At least 98 % of these changes must make a test fail. | `bash scripts/mutation-tests.sh` |
| **Smoke test:** builds and starts the Docker setup in its own Compose project, checks it, and removes everything afterwards (Docker Compose 2.24.4 or newer) | `bash scripts/smoke-test.sh` |
| **Monitoring:** checks the configuration and tests the alert rules | `bash scripts/check-monitoring.sh` |
| **Vulnerable packages:** no NuGet package may have a known vulnerability with the severity High or Critical | `bash scripts/check-vulnerabilities.sh` |

Every build also checks Microsoft's recommended analyzers and the code style rules in `.editorconfig`. In Release, a violation is an error.

---

## Screenshots

All images show sample data. The [README of the CLI](src/Presentation/Elementum.Cli/README.md) contains more of them.

### API reference
<img src="docs/screenshots/api-reference.png" alt="API reference of the endpoint for daily candles, with descriptions of all parameters and responses" width="860" />

### Monitoring
The test setup included a short outage of the metals API and more requests than the rate limit allows:

<img src="docs/screenshots/grafana-dashboard.png" alt="Grafana dashboard with the price import, the REST API, the metals API, the database, memory and CPU" width="860" />

---

## Documentation

| Document | Content |
|----------|---------|
| [ARCHITECTURE.md](ARCHITECTURE.md) | Projects, mechanisms, and folders |
| [Decision records](docs/adr/README.md) | Why Elementum is built this way, and which alternatives were considered |
| [API-Endpoints.md](docs/api/API-Endpoints.md) | All endpoints with examples and errors |
| [Docker README](docker/README.md) | HTTPS, monitoring, backups, and updates |
| READMEs of the [API](src/Presentation/Elementum.Api/README.md), the [Worker](src/Presentation/Elementum.Worker/README.md), and the [CLI](src/Presentation/Elementum.Cli/README.md) | Settings and behavior of each application |
| [Samples](samples/README.md) | A year of synthetic prices to import, and how they were made |
| [Changelog](CHANGELOG.md) | All important changes, including breaking changes |
| [Contributing](CONTRIBUTING.md) | Setup, guidelines, and checks for contributions |
| [Security policy](SECURITY.md) | Security measures, and how to report a vulnerability |

## License

[MIT](LICENSE)
