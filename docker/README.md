# Elementum — Docker Compose Deployment

Docker Compose stack for **MySQL 8.4**, **Redis 7**, **Elementum.Api**, and **Elementum.Worker** (background ingestion daemon), with an optional Caddy reverse proxy.

---

## Prerequisites

- [Docker](https://docs.docker.com/get-docker/) & Docker Compose

---

## Quick Start

1. Navigate to this directory:
   ```bash
   cd docker
   cp .env.example .env
   ```
   Set `MYSQL_ROOT_PASSWORD`, `MYSQL_USER`, and `MYSQL_PASSWORD` in `.env` before starting (placeholders in `.env.example` only — never commit real secrets).
2. Build and start the full stack, and wait until it is ready:
   ```bash
   docker compose up -d --build --wait
   ```
3. Open the API reference at <http://localhost:5093/scalar/v1>.

Without `.env`, Compose stops with a message that says what to do.

---

## Services & Ports

| Service | Compose Name | Internal Port | Host Port (Default) | Description |
|---------|--------------|---------------|---------------------|-------------|
| **MySQL** | `mysql` | `3306` | `127.0.0.1:3307` | Database. The API creates and updates the tables when it starts, and the Worker does this in its first run (EF Core migrations). |
| **Redis** | `redis` | `6379` | `127.0.0.1:6379` | Optional second cache level. Has no password, so it is only reachable from this computer. |
| **REST API** | `api` | `8080` | `127.0.0.1:5093` | `Elementum.Api` (HTTP on the Docker network; TLS via `proxy`) |
| **Worker** | `worker` | `5094` | `127.0.0.1:5094` | `Elementum.Worker` background daemon |
| **Reverse proxy** | `proxy` | `80` / `443` | `80` / `443` | Caddy — profile `edge` only; HTTPS termination |
| **Prometheus** | `prometheus` | `9090` | `127.0.0.1:9090` | Stores the metrics — only with [Monitoring](#monitoring) |
| **Grafana** | `grafana` | `3000` | `127.0.0.1:3001` | Dashboard — only with [Monitoring](#monitoring) |

All ports except those of the reverse proxy are only reachable from this computer. To make the API reachable from the network without the proxy, set `API_BIND=0.0.0.0` in `.env`. The other settings are described in `.env.example`.

On this computer, connect to the database with `127.0.0.1` instead of `localhost`. On Windows, every new connection via `localhost` takes about 2 seconds, because it first tries the IPv6 address `::1`.

---

## Production CORS & HTTPS

Compose runs the API with `ASPNETCORE_ENVIRONMENT=Production`. Browser origins must be listed explicitly; Development-style `AllowAnyOrigin` is not used.

1. Set `CORS_ALLOWED_ORIGIN` in `.env` to the frontend origin (e.g. `https://app.example.com`). Compose maps it to `Cors__AllowedOrigins__0`.
2. TLS terminates at the reverse proxy, not in Kestrel:
   ```bash
   docker compose --profile edge up -d
   ```
   Caddy (`docker/Caddyfile`) listens on 80/443 and proxies to `api:8080`. Set `SITE_ADDRESS=https://api.example.com` for public Let's Encrypt; `https://localhost` uses Caddy's local TLS.
3. The API sets `ReverseProxy__TerminateHttps=true` so it does **not** HTTP→HTTPS-redirect on the internal port.
4. Tell the API to trust the proxy. Otherwise, it sees all clients as one (the proxy), and they share one rate limit:
   1. Start the stack once, then find its network:
      ```bash
      docker inspect elementum-proxy --format '{{range $name, $_ := .NetworkSettings.Networks}}{{$name}}{{end}}'
      ```
   2. Show the subnet of this network, e.g. `172.18.0.0/16`:
      ```bash
      docker network inspect <network> --format '{{(index .IPAM.Config 0).Subnet}}'
      ```
   3. Set the subnet in `.env` as `TRUSTED_PROXY_NETWORK` and start the stack again.

Keep `API_BIND=127.0.0.1` when the proxy is used. Docker can make direct requests look as if they came from the trusted network. Clients could then forge `X-Forwarded-For` and bypass the rate limit.

---

## Monitoring

Prometheus and Grafana are in an additional Compose file. Start them together with the rest:

```bash
docker compose -f docker-compose.yml -f docker-compose.monitoring.yml up -d --build --wait
```

- **Dashboard:** <http://localhost:3001>. Everyone on this computer can see it, but nobody can change it. There is no login, so there is no default password, either.
- **Prometheus:** <http://localhost:9090>. Keeps the metrics for 15 days.

The API and the Worker send their metrics to Prometheus every 15 seconds (OpenTelemetry, OTLP). They do not have a `/metrics` endpoint. Without this Compose file, they do not collect any metrics.

**Alerts** (`monitoring/prometheus/alerts.yml`) are shown in Prometheus, and the dashboard shows how many are active:

| Alert | Meaning |
|-------|---------|
| `ServiceDown` | The API or the Worker no longer sends metrics. |
| `NoSuccessfulImport` | No prices were imported for more than two hours, for example because the metals API or MySQL is down. |
| `FrozenQuotes` | The metals API has been sending the same quote for more than four days. Weekends and holidays are shorter. |
| `MaintenanceFailed` | The daily maintenance failed at least three times in four hours. Prices are still imported. |
| `ApiServerErrors` | More than 5 % of the API requests fail, and at least 10 of them in 10 minutes. |
| `ApiSlow` | The slowest 5 % of the API requests take longer than one second. |

To get notified, for example by email, add an [Alertmanager](https://prometheus.io/docs/alerting/latest/alertmanager/). `scripts/check-monitoring.sh` checks the configuration and runs the tests of the rules (`alerts.test.yml`). The CI does this on every push.

**Services without Docker:** to see an API or a Worker that runs with `dotnet run`, set these variables before starting it:

```bash
OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:9090/api/v1/otlp
OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf
```

Any other system that supports OTLP works the same way.

---

## Health checks

| Service | Probe | Path |
|---------|--------|------|
| **MySQL** | Compose `healthcheck` | `mysqladmin ping` over TCP. Over the socket, MySQL already answers during its first setup, when the API and Worker cannot connect yet. |
| **API** | `HEALTHCHECK` in the Dockerfile | `GET /health/live` (process-up; `/health/ready` still checks MySQL) |
| **Worker** | `HEALTHCHECK` in the Dockerfile | `GET /health/live` (process-up; `GET /health` still runs DB + upstream checks) |

MySQL, Prometheus, and Grafana have a fixed version. The integration tests use the same MySQL image. The other images use floating tags (`redis:7-alpine`, `caddy:2-alpine`, `dotnet/sdk:11.0`). Pin by digest when a release must be bit-reproducible.

---

## Common Commands

### View Logs
```bash
# Follow API logs
docker compose logs -f api

# Follow Worker logs
docker compose logs -f worker

# Follow MySQL logs
docker compose logs -f mysql

# Combined log stream
docker compose logs -f
```

### Stop Services
```bash
# Stop containers (preserves database data)
docker compose down

# Stop and delete all data, e.g. to change the database credentials
docker compose down -v
```

The database is in the volume `docker_mysql_data`. Its name starts with the project name in `docker-compose.yml`, so it stays the same even if this folder is renamed.

### Rebuild After Code Changes
```bash
docker compose up -d --build
```

---

## Smoke test

`scripts/smoke-test.sh` starts the same stack with `docker-compose.smoke.yml` in a separate Compose project and checks it over HTTP. It uses its own port and volume and a local fake upstream. It removes everything afterwards and does not touch a running Elementum stack. The CI runs it on every push.

---

## Related Documentation

- [Root README](../README.md) — Overall project architecture and getting started guide
- [Elementum.Api Endpoints](../docs/api/API-Endpoints.md) — API route reference
