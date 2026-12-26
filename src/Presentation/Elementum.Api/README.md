# Elementum.Api

ASP.NET Core **REST API** for **Elementum**. It is read-only and returns the current prices, trading indicators, saved prices (ticks), and daily candles.

---

## Architectural Role

- **Controllers:** `LivePricesController` and `PriceHistoryController` call the use cases (`ILivePricesUseCase`, `IGetPriceHistoryUseCase`). They only add the `Cache-Control` header and the links to other pages.
- **Contracts (DTOs):** The application layer creates all responses (`LiveMarketOverviewDto`, `TradingPriceDto`, `PriceHistoryPageDto`, `DailyCandlesDto`). Entities never leave the API.
- **Configuration:** All options (`MetalsApiOptions`, `RateLimitingOptions`) are checked when the API starts (`ValidateDataAnnotations().ValidateOnStart()`).

[ARCHITECTURE.md](../../../ARCHITECTURE.md#answering-requests) describes how the API answers a request.

---

## Security & Operational Measures

Authentication is **intentionally omitted**. Elementum.Api is a public, read-only market-data API: GET endpoints for precious-metal spot prices and derived trading indicators. There are no user accounts, no personal data, and no write operations. The upstream vendor (`api.edelmetalle.de`) publishes the same quotes without auth. Public weather and FX APIs often use the same model: **rate limiting instead of identity**. IP-based rate limiting (100 req/min, `429` ProblemDetails) is the relevant control here — it bounds abuse and overload, it does not gate who may *see* public prices.

| Feature | Description |
|---------|-------------|
| **No authentication (by design)** | Public GET-only surface; see above. |
| **IP-Based Rate Limiting** | `Microsoft.AspNetCore.RateLimiting`, separate for every client IP address (for IPv6: every `/64` network). Exceeded limits return `429 Too Many Requests` with `ProblemDetails`. Health probes are not limited. |
| **Trusted Proxies** | `X-Forwarded-For` and `X-Forwarded-Proto` are only accepted from loopback and the networks in `ReverseProxy:TrustedNetworks` (CIDR notation). Without this, clients could forge the header and bypass the rate limit. |
| **Fail-Fast Options** | The API does not start if an option or a connection string is missing or invalid (MySQL, Redis, the address of the metals API, or the rate limit). This is checked before the migrations change the database. |
| **CORS** | Development: `AllowAnyOrigin`. Production (`FrontendPolicy`): `Cors:AllowedOrigins` from config / Compose `CORS_ALLOWED_ORIGIN` (HTTPS frontend origin). Without configured origins, no other website can read the responses. |
| **HTTPS** | Ends at the optional reverse proxy (Caddy, see the [Docker README](../../../docker/README.md#production-cors--https)). In their common network, the API only uses HTTP. |
| **Problem Details** | Standardized JSON error format (`application/problem+json`, RFC 9457, formerly RFC 7807) for all errors. Internal errors are always `500`. Only wrong requests (`400`, `404`) include a message for the caller. Messages of other errors could reveal internal details, so they are only sent in Development. |
| **Upstream Errors** | Empty, incomplete, invalid, or implausible data from the metals API returns `502`, and a timeout `504`. After two failed calls in a row, the metals API gets a break of 30 seconds. During this time, the API returns `503`, and `Retry-After` says when the break ends. Live quotes are validated before they are cached. |
| **Caching** | Price history for 60 seconds (memory and optional Redis), live prices for 30 seconds and upstream quotes for 5 minutes (memory only). ETags are calculated from the content. Parallel requests for the same data share one query or upstream call. A Redis outage does not slow down the requests. |
| **Security Headers** | A strict Content-Security-Policy, `nosniff`, `X-Frame-Options: DENY`, and `no-referrer` on every response, including errors. Only the docs page allows its one pinned, integrity-checked script. |
| **Per-Request Timeouts** | Configured timeout policies (`Strict` = 5s, `Default` = 30s, `DataCruncher` = 60s); returns `504 Gateway Timeout` when exceeded. |
| **Structured Logging & Tracing** | Serilog logging. The log lines of a request contain its `X-Correlation-ID`. The only exceptions are database queries and calls of the metals API whose result is cached. Parallel requests share them, so they do not belong to a single request. An ID sent by the client is only used if it looks like one (up to 64 letters, digits, and `.` `_` `:` `-`). Only server errors (`5xx`) are logged as errors, so client mistakes do not trigger alerts. Successful health probes are not logged. |
| **Metrics** | Requests, response times, errors, rate limit, upstream, database, and resources. Sent with OpenTelemetry (OTLP) if `OTEL_EXPORTER_OTLP_ENDPOINT` is set, so there is no public `/metrics` endpoint (see the [Docker README](../../../docker/README.md#monitoring)). Health probes do not count as requests. |
| **Health Checks** | `/health/live` (process liveness) and `/health/ready` (database connectivity). They have no rate limit, so the database is checked at most every 5 seconds, and the reverse proxy does not forward them. |
| **API Reference** | OpenAPI 3.1 document (`/openapi/v1.json`) and Scalar page (`/scalar/v1`, short link `/docs`). Enabled in Development and in Docker Compose. Controlled by `ApiDocs:Enabled`. |

---

## Configuration

| File | Content | Committed |
|------|---------|-----------|
| `appsettings.json` | All settings without secrets: logging, upstream URL, rate limit, CORS | yes |
| `appsettings.Development.json` | Local database connection | no |

Only the connection string is missing. Copy `appsettings.Development.json.example` to `appsettings.Development.json` and set the user and password. Never commit real passwords; the CI also checks for them.

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Server=127.0.0.1;Port=3307;Database=Elementum-Database;User=<MYSQL_USER>;Password=<MYSQL_PASSWORD>;"
  }
}
```

Use `127.0.0.1` instead of `localhost`. Docker publishes the database port only on this address, and on Windows every new connection via `localhost` would take about 2 seconds.

Environment variables override both files, for example `ConnectionStrings__DefaultConnection` or `RateLimiting__PermitLimit`. Redis is optional and is set with `ConnectionStrings__Redis`, for example `127.0.0.1:6379`. Only the containers can reach the Redis of the Docker setup.

---

## Running Locally

```bash
dotnet run --project src/Presentation/Elementum.Api
```

The API listens on <http://localhost:5093>. With `--launch-profile https`, it also listens on <https://localhost:7190>. The API reference is at <http://localhost:5093/scalar/v1>.

---

## Related Documentation

- [API-Endpoints.md](../../../docs/api/API-Endpoints.md) — Complete REST route and DTO documentation
- [docker/README.md](../../../docker/README.md) — Containerized deployment with Docker Compose
