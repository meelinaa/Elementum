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
| **Redis** | `redis` | `6379` | None | Optional second cache level of the API. Has no password, so only the other containers can reach it. |
| **REST API** | `api` | `8080` | `127.0.0.1:5093` | `Elementum.Api` (HTTP on the Docker network; TLS via `proxy`) |
| **Worker** | `worker` | `5094` | `127.0.0.1:5094` | `Elementum.Worker` background daemon |
| **Reverse proxy** | `proxy` | `80` / `443` | `80` / `443` | Caddy — only with [HTTPS](#production-cors--https) |
| **Prometheus** | `prometheus` | `9090` | `127.0.0.1:9090` | Stores the metrics — only with [Monitoring](#monitoring) |
| **Grafana** | `grafana` | `3000` | `127.0.0.1:3001` | Dashboard — only with [Monitoring](#monitoring) |

All ports except those of the reverse proxy are only reachable from this computer. To make the API reachable from the network without the proxy, set `API_BIND=0.0.0.0` in `.env`. The other settings are described in `.env.example`.

On this computer, connect to the database with `127.0.0.1` instead of `localhost`. On Windows, every new connection via `localhost` takes about 2 seconds, because it first tries the IPv6 address `::1`.

---

## Production CORS & HTTPS

Compose runs the API with `ASPNETCORE_ENVIRONMENT=Production`. Browser origins must be listed explicitly; Development-style `AllowAnyOrigin` is not used.

1. Set `CORS_ALLOWED_ORIGIN` in `.env` to the frontend origin (e.g. `https://app.example.com`). Compose maps it to `Cors__AllowedOrigins__0`.
2. For HTTPS, also start the reverse proxy (Caddy):
   ```bash
   docker compose -f docker-compose.yml -f docker-compose.edge.yml up -d --build --wait
   ```
   For a public certificate from Let's Encrypt, set `SITE_ADDRESS=https://api.example.com` in `.env`. The ports 80 and 443 must be reachable from the internet. With the default, `https://localhost`, Caddy creates its own certificate, and browsers show a warning.
3. Keep `API_BIND=127.0.0.1`. Otherwise, clients can bypass the proxy and call the API without HTTPS.

How the proxy and the API work together:

- **HTTP between them:** Compose sets `ReverseProxy__TerminateHttps=true`, so the API does not redirect to HTTPS itself.
- **Own network:** The proxy only shares a network with the API. If someone takes it over, they cannot connect to MySQL or Redis.
- **Rate limit per client:** The proxy has a fixed address, and the API accepts `X-Forwarded-For` only from there. So every client has its own limit, and a forged header has no effect. If Docker reports that another network already uses these addresses, change `EDGE_NETWORK_PREFIX` in `.env`.
- **No health checks from outside:** The proxy answers `/health` and everything below it with `404`.

For another reverse proxy, set its address in `.env` as `TRUSTED_PROXY_NETWORK`. Otherwise, all of its clients share one rate limit.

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
# Stop all containers, also those of the proxy and the monitoring. Keeps the database.
docker compose down --remove-orphans

# Delete the database, too
docker compose down --remove-orphans -v
```

The database is in the volume `elementum_mysql_data`. Its name starts with the project name in `docker-compose.yml`, so it stays the same even if this folder is renamed.

### Rebuild After Code Changes
```bash
docker compose up -d --build
```

---

## Backup and restore

Back up the database regularly, and before every update. Daily candles cannot be calculated again, because the single prices of older days are deleted. MySQL must be running. The commands work in every shell, also in PowerShell.

**Backup** to `elementum-backup.sql` in the current folder:

```bash
docker exec elementum-mysql sh -c 'MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysqldump -u root --single-transaction --add-drop-database --databases $MYSQL_DATABASE > /tmp/elementum-backup.sql'
docker cp elementum-mysql:/tmp/elementum-backup.sql elementum-backup.sql
```

**Restore** it in this folder. This replaces the whole database:

```bash
docker compose stop api worker
docker cp elementum-backup.sql elementum-mysql:/tmp/elementum-backup.sql
docker exec elementum-mysql sh -c 'MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysql -u root < /tmp/elementum-backup.sql'
docker compose up -d --wait
```

If the API or the Worker runs without Docker, stop it before and start it again afterwards.

A backup can also be from an older version. When the API and the Worker start, they update its tables. A backup does not contain any passwords, and Git ignores files called `elementum-backup*.sql`. The smoke test checks that a backup can be restored.

---

## New passwords

MySQL only uses the passwords in `.env` when it starts with an empty database. To change them later:

1. Open MySQL. This still uses the old password:
   ```bash
   docker exec -it elementum-mysql sh -c 'MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysql -u root'
   ```
2. Set the new passwords. Replace `<MYSQL_USER>` with the name in `.env`:
   ```sql
   ALTER USER 'root'@'localhost' IDENTIFIED BY '<new root password>';
   ALTER USER 'root'@'%' IDENTIFIED BY '<new root password>';
   ALTER USER '<MYSQL_USER>'@'%' IDENTIFIED BY '<new password>';
   exit
   ```
3. Set the same passwords in `.env`. Then start the containers again with the same command as before, for example `docker compose up -d --wait`.

If the API or the Worker runs without Docker, also change the password in its `appsettings.Development.json`.

---

## Updating from an older version

Older versions used the project name `docker`. Their database is in the volume `docker_mysql_data`, and Elementum now uses a new one. Move the data once:

1. [Back up](#backup-and-restore) the database. The old MySQL container must still be running.
2. Remove the old containers. This keeps the old database. You can ignore errors about containers that do not exist:
   ```bash
   docker stop elementum-mysql elementum-redis elementum-api elementum-worker elementum-proxy
   docker rm elementum-mysql elementum-redis elementum-api elementum-worker elementum-proxy
   ```
   Do not use `docker compose -p docker down` with `-v` or `--remove-orphans`. This can also affect other projects called `docker`.
3. Start the new version as usual. It creates an empty database.
4. [Restore](#backup-and-restore) the backup. When the API and the Worker start, they update its tables.

The old volume does not change, so you can still go back. When everything works, you can delete it with `docker volume rm docker_mysql_data`.

---

## Smoke test

`scripts/smoke-test.sh` starts the same stack with the reverse proxy and `docker-compose.smoke.yml` in a separate Compose project and checks it over HTTP and HTTPS. It also restores a backup. It uses its own ports, network, and volumes and a local fake upstream. It removes everything afterwards and does not touch a running Elementum stack. The CI runs it on every push.

---

## Related Documentation

- [Root README](../README.md) — Overall project architecture and getting started guide
- [Elementum.Api Endpoints](../docs/api/API-Endpoints.md) — API route reference
