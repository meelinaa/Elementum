#!/usr/bin/env bash
# ==============================================================================
# Elementum - Smoke test
# Builds and starts the whole stack (MySQL, Redis, API, Worker, reverse proxy)
# from scratch, the way a new user does, and checks it over HTTP and HTTPS.
# Removes everything afterwards.
#
# Usage: bash scripts/smoke-test.sh      Requires: Docker with Compose, curl
#
# By default, it builds the images. The release sets SMOKE_API_IMAGE and
# SMOKE_WORKER_IMAGE to test its finished images instead.
# ==============================================================================
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/../docker"

export SMOKE_API_PORT="${SMOKE_API_PORT:-15093}" SMOKE_PROXY_PORT="${SMOKE_PROXY_PORT:-15443}"
SMOKE_TIMESTAMP="$(date +%s)"
export SMOKE_TIMESTAMP
api_url="http://127.0.0.1:${SMOKE_API_PORT}"
proxy_url="https://localhost:${SMOKE_PROXY_PORT}"

# .env.example contains placeholders, so set test-only values. They win over the file.
export MYSQL_ROOT_PASSWORD="smoke-test-root" MYSQL_USER="smoke" MYSQL_PASSWORD="smoke-test"
# Not the default, so the test also works while a proxy is running.
export EDGE_NETWORK_PREFIX="10.91.74"

compose() {
  docker compose --project-name elementum-smoke --env-file .env.example \
    -f docker-compose.yml -f docker-compose.edge.yml -f docker-compose.smoke.yml "$@"
}

cleanup() {
  local status=$?
  if [ "$status" -ne 0 ]; then
    echo "=== Smoke test FAILED. Container status and logs:"
    compose ps --all || true
    compose logs --tail 50 || true
  fi
  compose down --volumes --rmi local > /dev/null 2>&1 || true
  exit "$status"
}
trap cleanup EXIT

fail() {
  echo "FAILED: $*" >&2
  exit 1
}

# -k:              the proxy creates the certificate for localhost itself, so curl does not know its issuer.
# -4:              the ports only listen on 127.0.0.1. On Windows, trying the IPv6 address first takes 2 seconds.
# --path-as-is:    curl must not change paths like /x/../health.
request() {
  curl -sk4 --path-as-is --max-time 15 "$@"
}

# Prints 000 if there is no answer. Without "|| true", the script would then stop without any message.
status_of() {
  request -o /dev/null -w '%{http_code}' "$@" || true
}

# expect_body <description> <URL> <expected text>
expect_body() {
  local body
  body="$(request -fS "$2")" || fail "$1: request to $2 failed"
  # A here-string instead of a pipe: with pipefail, "grep -q" could abort the pipe and report a false error.
  grep -qF "$3" <<< "$body" || fail "$1: '$3' not found in $2"
  echo "ok: $1"
}

if [ -n "${SMOKE_API_IMAGE:-}${SMOKE_WORKER_IMAGE:-}" ]; then
  echo "=== Starting the stack with finished images"
  # Compose uses images with these names instead of building them. The cleanup only removes the names.
  docker tag "${SMOKE_API_IMAGE:?is missing}" elementum-smoke-api
  docker tag "${SMOKE_WORKER_IMAGE:?is missing}" elementum-smoke-worker
  compose up --no-build --detach --wait --wait-timeout 300
else
  echo "=== Building and starting the stack"
  compose up --build --detach --wait --wait-timeout 300
fi

echo "=== Checking the API"
expect_body "API is ready, database is reachable" "${api_url}/health/ready" '"Status": "Healthy"'
expect_body "live prices come from the upstream" "${api_url}/api/v1/prices/live" "3654.12"
expect_body "API reference is available" "${api_url}/scalar/v1" "api-reference"
expect_body "OpenAPI document is available" "${api_url}/openapi/v1.json" "/api/v1/prices/live"

# The Worker imports prices right after its start. A different "take" per attempt avoids the 60-second history cache.
imported=false
for attempt in $(seq 1 30); do
  history="$(request -fS "${api_url}/api/v1/history/XAU?currency=USD&take=$((attempt + 10))")" || fail "history request failed"
  if grep -qF "3654.12" <<< "$history"; then
    imported=true
    break
  fi
  sleep 2
done
[ "$imported" = true ] || fail "the Worker did not import any prices"
echo "ok: the Worker imported prices"

api_log="$(compose logs --no-log-prefix api)"
grep -qF "API service started" <<< "$api_log" || fail "the API start message is missing in the log"
echo "ok: the API writes its log to the console"

echo "=== Checking the reverse proxy"
expect_body "live prices are available over HTTPS" "${proxy_url}/api/v1/prices/live" "3654.12"

# Other spellings of the same path must not help, either.
for path in /health /health/ /health/live /health/ready /health/ready/ /HEALTH/ready /%68ealth/ready \
  //health/ready /health//ready /x/../health/ready; do
  status="$(status_of "${proxy_url}${path}")"
  [ "$status" = "404" ] || fail "the proxy answers ${path} with ${status} instead of 404"
done
echo "ok: the health endpoints are not available through the proxy"

# Another container must be able to connect. Otherwise, this check would always be successful.
mysql_address="$(compose exec -T upstream getent hosts mysql | cut -d ' ' -f 1)"
compose exec -T upstream nc -z -w 3 "$mysql_address" 3306 || fail "MySQL is not reachable from its own network"
if compose exec -T proxy nc -z -w 3 "$mysql_address" 3306; then
  fail "the proxy can connect to MySQL through its networks"
fi
echo "ok: the proxy cannot connect to MySQL through its networks"

echo "=== Checking the Worker"
# A clean stop ends with exit code 0. If Docker had to kill the process, it would be 137.
compose stop worker > /dev/null 2>&1
worker_exit_code="$(compose ps --all --format '{{.ExitCode}}' worker)"
[ "$worker_exit_code" = "0" ] || fail "the Worker did not stop cleanly (exit code ${worker_exit_code})"
echo "ok: the Worker stops cleanly"

# expect_single_run <description> <expected exit code>
expect_single_run() {
  local output status=0
  output="$(compose run --rm --no-deps worker --run-once 2>&1)" || status=$?
  if [ "$status" -ne "$2" ]; then
    echo "$output"
    fail "$1: exit code ${status} instead of $2"
  fi
  echo "ok: $1"
}

# mysql_sql: runs the SQL statements from stdin as root
mysql_sql() {
  compose exec -T mysql sh -c 'MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysql -u root $MYSQL_DATABASE'
}

expect_single_run "a single Worker run is successful (exit code 0)" 0
mysql_sql <<< "
  INSERT INTO distributed_locks (resource, acquired_by, acquired_at_utc, expires_at_utc)
  VALUES ('lock:job:metals_ingestion', 'other instance', UTC_TIMESTAMP(), UTC_TIMESTAMP() + INTERVAL 1 HOUR);"
expect_single_run "a single Worker run is skipped while another instance holds the lock (exit code 2)" 2

echo "=== Checking backup and restore (the same commands as in docker/README.md)"
compose exec -T mysql sh -c 'rm -f /tmp/backup.sql && MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysqldump -u root --single-transaction --add-drop-database --databases $MYSQL_DATABASE > /tmp/unfinished.sql && mv /tmp/unfinished.sql /tmp/backup.sql'
compose stop api worker > /dev/null 2>&1
mysql_sql <<< "DROP TABLE price_history, daily_price_summaries, metals, distributed_locks, __EFMigrationsHistory;"
compose exec -T mysql sh -c 'mv /tmp/backup.sql /tmp/restore.sql'
compose exec -T mysql sh -c 'mv /tmp/restore.sql /tmp/restoring.sql && MYSQL_PWD=$MYSQL_ROOT_PASSWORD mysql -u root < /tmp/restoring.sql && rm /tmp/restoring.sql'
compose up --detach --wait --wait-timeout 60 api > /dev/null 2>&1 || fail "the API does not start with the restored database"
expect_body "the restored database contains the imported prices" "${api_url}/api/v1/history/XAU?currency=USD" "3654.12"

echo "=== Checking the rate limit (uses it up, so this must be the last check)"
# expect_rate_limit <description> <URL>: a forged X-Forwarded-For must not create a new limit for each request.
# The limit is 100 requests per minute. A new minute can start during the test, so more than twice as many are needed.
expect_rate_limit() {
  local i
  for i in $(seq 1 201); do
    if [ "$(status_of -H "X-Forwarded-For: 198.51.100.$((i % 250 + 1))" "$2/api/v1/prices/live")" = "429" ]; then
      echo "ok: $1 (429 at request $i)"
      return
    fi
  done
  fail "$1: 201 requests were not limited"
}

expect_rate_limit "a forged X-Forwarded-For does not bypass the rate limit of the proxy" "$proxy_url"

# The API only knows the clients behind the proxy if it trusts the proxy. Otherwise, all of them would be limited now.
other_client="$(compose exec -T client wget -q -O - http://proxy/api/v1/prices/live)" \
  || fail "another client behind the proxy shares the same rate limit"
grep -qF "3654.12" <<< "$other_client" || fail "another client behind the proxy does not get any prices"
echo "ok: every client behind the proxy has its own rate limit"

# The API must only trust the proxy itself, not its whole network.
compose exec -T client sh -c '
  url=http://api:8080 # If the whole address is in one piece, the secret scan takes it for a key.
  for i in $(seq 1 201); do
    wget -q -O /dev/null --header "X-Forwarded-For: 198.51.100.$((i % 250 + 1))" "$url/api/v1/prices/live" 2>&1 \
      | grep -q " 429 " && exit 0
  done
  exit 1' || fail "a client in the network of the proxy can bypass the rate limit with a forged X-Forwarded-For"
echo "ok: the API only trusts the proxy, not its whole network"

expect_rate_limit "a forged X-Forwarded-For does not bypass the rate limit of the API" "$api_url"

[ "$(status_of "${api_url}/health/live")" = "200" ] || fail "/health/live is rate limited"
echo "ok: health probes are not rate limited"

echo "=== Smoke test passed"
