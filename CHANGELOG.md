# Changelog

This file lists the most important changes. The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). As soon as there are releases, their numbers will follow [Semantic Versioning](https://semver.org/).

## Unreleased

### Breaking changes

**Fields of the API**

| Response | Before | Now |
|----------|--------|-----|
| Live prices | `exchangeRateUsdEur` | `exchangeRateEurUsd`. The value is the same: US dollars for one euro. Only the old name was wrong. |
| Live prices | `chpUsd`, `chpEur` | `changePercentUsd`, `changePercentEur` |
| Live prices | `lastUpdatedAtLocal` | Removed. It was a local time without a time zone. Use `timestamp` (Unix time, UTC). |
| Trading analysis | `exchangeRateUsdEur` | `exchangeRateEurUsd` |
| Trading analysis | `ch`, `chp` | `change`, `changePercent` |
| Trading analysis | `id` | Removed |
| Trading analysis | `status`: `BULLISH ▲` or `BEARISH ▼` | `status`: `bullish`, `unchanged`, or `bearish` |
| Live prices, trading analysis | Missing values looked like a price that had not changed. | `null`, for example `openPrice` before the first import of the day |
| Price history | `chp` | Removed. It was always empty. |

**Errors of the API**

- An unknown metal results in `404` in every endpoint.
- Invalid query values result in `400`, for example `skip=abc` or dates before 2000. The response lists all problems with the names of the parameters. Before, some of them were missing or had no name.
- Internal errors always result in `500`. Some of them used to look like errors of the client (`400`, `404`, `422`, or `499`), so no alert noticed them.

**Platform**

- Elementum needs .NET 11 (before: .NET 10). On computers with an x64 processor, .NET 11 needs one that supports x86-64-v2, for example any processor that Windows 11 supports. The Docker images already contain .NET 11. They are now based on Ubuntu 26.04 (before: 24.04).

**Database**

- On their next start, the API and the Worker update the database. This removes the columns `ch`, `chp`, `high_price`, `low_price`, `open_price`, and `prev_close_price` from `price_history`, and `created_at` from `metals`. The import never filled the columns of `price_history`. Prices and candles are kept.
- It also removes the exchange rate from `daily_price_summaries`. Nothing used it. It is roughly the price of a metal in US dollars divided by its price in euros.
- A metal with prices or candles can no longer be deleted from the table `metals`. Before, this also deleted its candles.
- Docker Compose uses a fixed version, MySQL 8.4.13. Before, it used the tag `mysql:8`, which also stands for MySQL 8.4.

**Configuration**

- The API only starts if the `RateLimiting` settings are complete. There are no hidden default values anymore. The committed `appsettings.json` contains all of them.

**Docker**

- The Compose project is called `elementum` (before: `docker`). Other projects can also have the name `docker`, so in the worst case, they used the same database. **The new version therefore starts with an empty database.** The old one is kept, and the [Docker README](docker/README.md#updating-from-an-older-version) describes how to copy it.
- All ports except those of the reverse proxy are only reachable from the same computer. `API_BIND=0.0.0.0` makes the API reachable from the network. Without `API_PORT` in `docker/.env`, the port of the API is 5093 (before: 8080). Redis does not have a port on the computer anymore, so `REDIS_PORT` has no effect.
- The reverse proxy has its own file, `docker-compose.edge.yml` (before: `--profile edge`). The [Docker README](docker/README.md#optional-files) describes how to use it. `TRUSTED_PROXY_NETWORK` is only needed for other proxies. The ports of the reverse proxy only use IPv4, because Docker would give all IPv6 clients the same address, and they would share one rate limit.

### Added

- **Daily candles:** `GET /api/v1/history/{symbol}/daily` returns up to 366 days. Unlike the single prices, candles are kept permanently.
- **Import of historical prices:** The Worker imports daily candles from a CSV file with `--import-history <file>`, and removes them again with `--remove-history <file>`. It checks the whole file first and only changes something if every line is correct. Existing candles are kept. [samples/demo-history.csv](samples/README.md) contains a year of synthetic prices to try it.
- **Monitoring:** The API and the Worker can send metrics with OpenTelemetry. A Compose file adds Prometheus with tested alert rules and a Grafana dashboard.
- **API reference:** It describes every endpoint, parameter, and value with its exact type, and says which values can be `null`. It lists all responses, including `304`, `500`, and the errors of the metals API.
- **Documentation:** A shorter README with a demo of the CLI and the known limits, a description of the architecture, architecture decision records, this changelog, a contribution guide, a security policy, and instructions for backups and new database passwords.
- **License:** MIT.
- **Checks in the CI:** A smoke test of the full Docker stack (including HTTPS and a backup), a test from the Worker to the API with a real database, mutation tests (at least 98 %), a minimum test coverage (90 % of the lines and 85 % of the branches), analyzers and code style rules, and a blocking scan of the container images.

### Changed

- **CLI:** All metals, currencies, and periods in the charts, error messages that say what to do and how long to wait, and log files with the correlation ID of the API. Every view fits into a window with 80 × 30 characters. Missing values are shown as `n/a`. It only depends on the contracts of the API. If an answer does not match them, for example because it comes from another version, it is an error. Before, missing prices were shown as 0.
- **Speed:** The live prices are calculated at most every 30 seconds. Parallel requests share one database query or one upstream call. ETags are calculated from the content.
- **Worker:** It repeats a failed run after a short time, makes up for a missed daily maintenance, and returns an exit code for single runs (`--run-once`).
- **Structure:** `src/` is grouped by layer, and `tests/` mirrors it. The contracts of the API have their own project.
- **Dependencies:** EF Core 10 with the MySQL provider from Microting (before: EF Core 9 with Pomelo), the Serilog packages for .NET 11, and a MySQL driver without known vulnerabilities.
- **Releases:** The images are only built once. Exactly these images are tested on amd64 and arm64, and only then get their tags. Before, there were no tests before a release and no arm64 images. Repeating an old release does not change `latest` anymore. Each image contains a list of its contents (SBOM).
- **Docker images:** The build no longer needs packages from the Ubuntu servers. The images do not contain `curl` anymore, and the health check is only in the Dockerfiles.
- **Start on Windows:** `scripts\start-all.bat` starts MySQL, the API, and the Worker, and you start the CLI yourself. It only reports success when the API can reach the database and the Worker answers. Before, it also started the CLI, and closing the CLI stopped everything. A warning of Docker no longer looks like an error, and a CLI that is still open no longer stops the start.
- **Log:** Every failed request and every failed run of the Worker only causes one error in the log. A request that the client cancels is no longer an error. In the Docker setup, every container keeps at most 30 MB of logs.

### Fixed

- **Daily candles:** They are calculated from all prices of a day. Before, the result depended on the order and the time of the imports. A price that arrives after midnight belongs to its own day. Once the prices of a day have been deleted, its candle never changes again, even if the retention period is extended.
- **Trading analysis:** It compares with the close of the latest earlier day with data. Before, it always used yesterday, so it was wrong after weekends and outages. In percentages, a 5 is always rounded away from zero, like in prices. Before, 0.125 % became 0.12 %.
- **Yearly chart of the CLI:** It shows the close of every month. Before, it showed averages, so the latest value was not the current price, and the change only compared averages.
- **Invalid upstream data:** Empty, invalid, or implausible quotes are rejected, for example if the prices in dollars and euros do not match the exchange rate. Before, the API could return a price of 0. The time limit now covers the whole upstream call.
- **Broken upstream:** After two failed calls in a row, it gets a break of 30 seconds, even if it does not answer at all. Before, invalid answers never caused a break. If it asks for a long pause (`Retry-After`), the call fails immediately instead of after 30 seconds.
- **Parallel instances:** Hosts that start at the same time do not disturb each other during migrations. A lost lock stops the import. If two processes save prices for the same candle, it always matches all prices.
- **Interrupted update:** If an update of the database is interrupted, the next start finishes it. Before, no further start worked without manual repairs.
- **New metals:** They are also added to existing databases. Before, their prices would never have been saved.
- **Redis:** If it is down, requests continue without it instead of waiting. In the Docker setup, the API also starts without Redis, and the Worker no longer needs it.
- **Price history:** Without dates, it contains exactly 30 days (before: 31). The link to the previous page also works for the first possible dates.
- **API:** Timeouts result in `504`, and error responses keep their status code for every `Accept` header. Responses with data are always `application/json`. The API reference works again, and the names of its parameters match the paths.
- **Single run:** The Worker also uses settings that follow `--run-once`. Before, it ignored the next argument and could delete prices that should be kept.
- **Start:** A fresh clone starts without private settings. Errors during the start are always logged. Wrong options and connection strings, including Redis, stop the start before the database is changed. If the database is not ready yet, the Worker tries again instead of stopping.

### Security

- `X-Forwarded-For` is only accepted from trusted proxies. Before, clients could use it to bypass the rate limit.
- The reverse proxy only shares a network with the API. Before, it was in the same network as MySQL and Redis.
- The rate limit applies to whole IPv6 networks (`/64`). Before, a client could get a new limit for every request by using another one of its addresses.
- `/health/ready` checks the database at most every 5 seconds, and the reverse proxy does not forward health checks. Before, anyone could cause any number of database queries.
- Correlation IDs of clients are checked, and the log contains the encoded path. So nobody can add fake entries to the log.
- All GitHub Actions are pinned to a commit.
- The CI also finds known vulnerabilities in packages that are referenced directly. Before, it only checked indirect packages. It also fails if this check does not work.
