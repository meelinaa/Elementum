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
2. Build and start everything, and wait until it is ready:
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

## Optional files

HTTPS and monitoring are in additional Compose files. List all files that you use in `.env`, for example:

```bash
COMPOSE_PATH_SEPARATOR=:
COMPOSE_FILE=docker-compose.yml:docker-compose.edge.yml:docker-compose.monitoring.yml
```

All commands in this document then use these files. Run them in this folder and without `-f`. Otherwise, Compose creates the API again without the settings of the missing files. With the reverse proxy, the website would then only answer with `502`.

---

## Production CORS & HTTPS

Compose runs the API with `ASPNETCORE_ENVIRONMENT=Production`. Browser origins must be listed explicitly; Development-style `AllowAnyOrigin` is not used.

1. Set `CORS_ALLOWED_ORIGIN` in `.env` to the frontend origin (e.g. `https://app.example.com`). Compose maps it to `Cors__AllowedOrigins__0`.
2. For HTTPS, add `docker-compose.edge.yml` to the [files](#optional-files) in `.env`. Then start everything again, now with the reverse proxy (Caddy):
   ```bash
   docker compose up -d --build --wait
   ```
   For a public certificate from Let's Encrypt, set `SITE_ADDRESS=https://api.example.com` in `.env`. The ports 80 and 443 must be reachable from the internet. With the default, `https://localhost`, Caddy creates its own certificate, and browsers show a warning.
3. Keep `API_BIND=127.0.0.1`. Otherwise, clients can bypass the proxy and call the API without HTTPS.

How the proxy and the API work together:

- **HTTP between them:** Compose sets `ReverseProxy__TerminateHttps=true`, so the API does not redirect to HTTPS itself.
- **Own network:** The proxy only shares a network with the API, and not with MySQL and Redis. If someone takes it over, they cannot connect to them on a Linux server. With Docker Desktop (Windows and macOS), every container can also connect to the ports of the computer. This includes the port of MySQL, which still needs a password.
- **Rate limit per client:** The proxy has a fixed address, and the API accepts `X-Forwarded-For` only from there. So every client has its own limit, and a forged header has no effect. This needs the real addresses of the clients:
  - The ports of the proxy only use IPv4, because Docker would replace the addresses of all IPv6 clients with the same one. So do not create an AAAA record for your domain.
  - Docker Desktop replaces the addresses of all clients, so they share one limit there.
- **Addresses:** If Docker reports that another network already uses the addresses of the proxy, change `EDGE_NETWORK_PREFIX` in `.env`.
- **No health checks from outside:** The proxy answers `/health` and everything below it with `404`.

For another reverse proxy, set its address in `.env` as `TRUSTED_PROXY_NETWORK`. Otherwise, all of its clients share one rate limit.

---

## Monitoring

For Prometheus and Grafana, add `docker-compose.monitoring.yml` to the [files](#optional-files) in `.env`. Then start everything again:

```bash
docker compose up -d --build --wait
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

**Services without Docker:** To see an API or a Worker that runs with `dotnet run`, only start the database and the monitoring, because the other containers use the same ports:

```bash
docker compose up -d --wait mysql grafana
```

Then set these variables in its terminal before `dotnet run`:

```powershell
# PowerShell
$env:OTEL_EXPORTER_OTLP_ENDPOINT = "http://127.0.0.1:9090/api/v1/otlp"
$env:OTEL_EXPORTER_OTLP_PROTOCOL = "http/protobuf"
```

```bash
# Bash and Zsh
export OTEL_EXPORTER_OTLP_ENDPOINT=http://127.0.0.1:9090/api/v1/otlp
export OTEL_EXPORTER_OTLP_PROTOCOL=http/protobuf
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
This stops all containers, also those of the proxy and the monitoring. It keeps the database:
```bash
docker compose down --remove-orphans
```

**This also deletes the database and cannot be undone.** Make a [backup](#backup-and-restore) first:
```bash
docker compose down --remove-orphans -v
```

The database is in the volume `elementum_mysql_data`. Its name starts with the project name in `docker-compose.yml`, so it stays the same even if this folder is renamed.

### Rebuild After Code Changes
```bash
docker compose up -d --build
```

---

## Backup and restore

Back up the database regularly, and before every update. Daily candles cannot be calculated again, because the single prices of older days are deleted. MySQL must be running.

The commands work in PowerShell, Bash, and Zsh, but not in the Windows Command Prompt (`cmd`). If one of them reports an error, do not continue.

**Backup** to `elementum-backup.sql` in the current folder. This replaces an older file. To keep it, rename it first, for example to `elementum-backup-2026-12-01.sql`:

```bash
docker exec elementum-mysql sh -c 'rm -f /tmp/backup.sql && MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysqldump -u root --single-transaction --add-drop-database --databases $MYSQL_DATABASE > /tmp/unfinished.sql && mv /tmp/unfinished.sql /tmp/backup.sql'
docker cp elementum-mysql:/tmp/backup.sql elementum-backup.sql
docker exec elementum-mysql sh -c 'rm /tmp/backup.sql'
```

**Restore** it in this folder. This replaces the whole database. If the API or the Worker runs without Docker, stop it yourself, leave out the first and the last command, and start it again afterwards:

```bash
docker compose stop api worker
docker cp elementum-backup.sql elementum-mysql:/tmp/restore.sql
docker exec elementum-mysql sh -c 'mv /tmp/restore.sql /tmp/restoring.sql && MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysql -u root < /tmp/restoring.sql && rm /tmp/restoring.sql'
docker compose start api worker
```

A backup can also be from an older version. When the API and the Worker start, they update its tables. A backup does not contain any passwords, and Git ignores files called `elementum-backup*.sql`. The smoke test checks that a backup can be restored.

---

## New passwords

MySQL only uses the passwords in `.env` when it starts with an empty database. To change them later:

1. Open MySQL. This still uses the old password. In Git Bash on Windows, put `winpty` in front of the command:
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
3. Set the same passwords in `.env`. If a password contains a dollar sign, put it in single quotes there, for example `'a$b'`. Then start the containers again with `docker compose up -d --wait`.

If the API or the Worker runs without Docker, also change the password in its `appsettings.Development.json`.

---

## Updating from an older version

You do not need these steps if you have never used an older version. Versions since 22 August 2026 used the project name `docker`, so their database is in the volume `docker_mysql_data`. Elementum now uses `elementum_mysql_data`, so copy the database once. This only reads the old volume, and it never overwrites an existing database. Run all commands in this folder. If your old volume has another name, always use that name instead of `docker_mysql_data`.

1. Before you change `.env` for the first time, copy it to `.env.before-update.local`. Git ignores this file. Then check your settings in `.env`:
   - Keep `MYSQL_DATABASE`, `MYSQL_USER`, and both passwords of the old version, because the copy contains its users. If you do not know them anymore, `docker inspect elementum-mysql` shows them as long as the old container exists. You can [change the passwords](#new-passwords) later.
   - Change `API_PORT=5000` from the old example to `API_PORT=5093`. Otherwise, the CLI does not find the API.
   - If `TRUSTED_PROXY_NETWORK` contains the network of Caddy, remove its value. It is now only needed for other proxies.
   - If `COMPOSE_PROJECT_NAME` is set in `.env` or as an environment variable, remove it permanently. If the old version also used it, set `OLD_DATABASE_VOLUME=<its value>_mysql_data` in `.env`.
   - Instead of `--profile edge` and `-f`, now use the list of [files](#optional-files).
2. If the API or the Worker runs without Docker, stop it. Then stop and remove all containers. This keeps all databases. You can ignore errors about containers that do not exist:
   ```bash
   docker stop -t 60 elementum-mysql elementum-redis elementum-api elementum-worker elementum-proxy elementum-prometheus elementum-grafana
   docker rm elementum-mysql elementum-redis elementum-api elementum-worker elementum-proxy elementum-prometheus elementum-grafana
   ```
   Do not use `docker compose -p docker down` with `-v` or `--remove-orphans`. `-v` deletes the old database, and both can affect other projects called `docker`.
3. Copy the database:
   ```bash
   docker compose -f docker-compose.yml -f docker-compose.move-database.yml run --rm -T --name elementum-mysql move-database
   ```

   | Message | What to do |
   |---------|------------|
   | `OK: The database has been copied.` | Continue with step 4. |
   | `STOP: The new volume already contains a database.` | Nothing was changed. An unfinished copy never causes this message. If you have already copied the database and have not used the old version since then, continue with step 4. Otherwise, see "Two databases" below. |
   | `STOP: This version already uses the old volume.` | Nothing was changed, and you do not need a copy. Start only MySQL with `docker compose up -d --wait mysql`, and [back up](#backup-and-restore) the database. Then continue with step 4. After that, you cannot go back to the old version without this backup. Never delete this volume, because it contains your only database. |
   | `STOP: The old database changed during the copy` | The copy is not finished, because something still uses the old volume, for example MySQL from another project. `docker ps --filter volume=docker_mysql_data` shows its container. Stop it, and repeat this step. |
   | `The container name "/elementum-mysql" is already in use` | Repeat step 2. |
   | `external volume "docker_mysql_data" not found` | Nothing was copied. If the old version had another project name, find its volume with `docker volume ls`. Then set its name in `.env`, for example `OLD_DATABASE_VOLUME=other_mysql_data`, and repeat this step. |
   | `STOP: The old volume does not contain a database of Elementum` | Nothing was changed. If the old version had another project name, set `OLD_DATABASE_VOLUME` as described above. Otherwise, the volume belongs to another project, or to a version before 22 August 2026. This version cannot update such an old database. |
   | Another error, or an interruption | The copy is not finished, so do not continue with step 4. Repeat this step when you have solved the problem. |
4. Start the new version. When the API and the Worker start, they update the tables:
   ```bash
   docker compose up -d --build --wait
   ```
   If you use them without Docker, only start MySQL with `docker compose up -d --wait mysql`, and then start them as usual.
5. Check that your old prices are there, for example in the yearly chart of the CLI.

**Two databases:** If the new version already has its own data, or if you have used the old version again since the copy, you can only keep one of the two databases. Only continue here if step 3 has shown `STOP: The new volume already contains a database.` First, set `MYSQL_DATABASE`, `MYSQL_USER`, and both passwords of the new database in `.env`.

- **Keep the new one:** Continue with step 4 (start).
- **Use the old one:**
  - Start only MySQL with `docker compose up -d --wait mysql`.
  - [Back up](#backup-and-restore) the new database, and rename the file, for example to `elementum-backup-new.sql`. Later, the data of the new version is only in this file.
  - Repeat step 1 (settings) and step 2 (containers). Then delete the new database with `docker volume rm elementum_mysql_data`.
  - Repeat step 3 (copy), and continue from there.

**Going back:** The copy does not change the old volume, so you can still go back to the old version. To do this, repeat step 2, and restore the old settings in `.env`, for example from `.env.before-update.local`. If `COMPOSE_PROJECT_NAME` was an environment variable, set it again. From then on, new prices are only saved in the old volume.

**Deleting the old volume:** When everything works, you can delete it with `docker volume rm docker_mysql_data`. This cannot be undone, so only do it if no other project uses the volume, and if you have not used the old version since the copy.

---

## Smoke test

`scripts/smoke-test.sh` starts the same stack with the reverse proxy and `docker-compose.smoke.yml` in a separate Compose project and checks it over HTTP and HTTPS. It also restores a backup. It uses its own ports, network, and volumes and a local fake upstream. It removes everything afterwards and does not touch a running Elementum stack. The CI runs it on every push.

---

## Related Documentation

- [Root README](../README.md) — Overall project architecture and getting started guide
- [Elementum.Api Endpoints](../docs/api/API-Endpoints.md) — API route reference
