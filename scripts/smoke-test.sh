#!/usr/bin/env bash
# ==============================================================================
# Elementum - Smoke test
# Builds and starts the whole stack (MySQL, Redis, API, Worker) from scratch,
# the way a new user does, and checks it over HTTP. Removes everything afterwards.
#
# Usage: bash scripts/smoke-test.sh      Requires: Docker with Compose, curl
# ==============================================================================
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/../docker"

export SMOKE_API_PORT="${SMOKE_API_PORT:-15093}"
SMOKE_TIMESTAMP="$(date +%s)"
export SMOKE_TIMESTAMP
base_url="http://127.0.0.1:${SMOKE_API_PORT}"

# .env.example contains placeholders, so set test-only values. They win over the file.
export MYSQL_ROOT_PASSWORD="smoke-test-root" MYSQL_USER="smoke" MYSQL_PASSWORD="smoke-test"

compose() {
  docker compose --project-name elementum-smoke --env-file .env.example \
    -f docker-compose.yml -f docker-compose.smoke.yml "$@"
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

# expect_body <description> <path> <expected text>
expect_body() {
  local body
  body="$(curl -fsS --max-time 15 "${base_url}$2")" || fail "$1: request to $2 failed"
  # A here-string instead of a pipe: with pipefail, "grep -q" could abort the pipe and report a false error.
  grep -qF "$3" <<< "$body" || fail "$1: '$3' not found in $2"
  echo "ok: $1"
}

status_of() {
  curl -s -o /dev/null --max-time 15 -w '%{http_code}' "$@"
}

echo "=== Building and starting the stack"
compose up --build --detach --wait --wait-timeout 300

echo "=== Checking"
expect_body "API is ready, database is reachable" "/health/ready" '"Status": "Healthy"'
expect_body "live prices come from the upstream" "/api/v1/prices/live" "3654.12"
expect_body "API reference is available" "/scalar/v1" "api-reference"
expect_body "OpenAPI document is available" "/openapi/v1.json" "/api/v1/prices/live"

# The Worker imports prices right after its start. A different "take" per attempt avoids the 60-second history cache.
imported=false
for attempt in $(seq 1 30); do
  history="$(curl -fsS --max-time 15 "${base_url}/api/v1/history/XAU?currency=USD&take=$((attempt + 10))")" || fail "history request failed"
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

expect_single_run "a single Worker run is successful (exit code 0)" 0
compose exec -T mysql sh -c 'MYSQL_PWD="$MYSQL_ROOT_PASSWORD" mysql -u root "$MYSQL_DATABASE"' <<< "
  INSERT INTO distributed_locks (resource, acquired_by, acquired_at_utc, expires_at_utc)
  VALUES ('lock:job:metals_ingestion', 'other instance', UTC_TIMESTAMP(), UTC_TIMESTAMP() + INTERVAL 1 HOUR);"
expect_single_run "a single Worker run is skipped while another instance holds the lock (exit code 2)" 2

# Runs last: it uses up the rate limit. A forged X-Forwarded-For must not create a new limit per request.
limited=false
for i in $(seq 1 130); do
  if [ "$(status_of -H "X-Forwarded-For: 198.51.100.$((i % 250 + 1))" "${base_url}/api/v1/prices/live")" = "429" ]; then
    limited=true
    break
  fi
done
[ "$limited" = true ] || fail "130 requests with a forged X-Forwarded-For were not limited"
echo "ok: the rate limit cannot be bypassed with a forged X-Forwarded-For (429 at request $i)"

[ "$(status_of "${base_url}/health/live")" = "200" ] || fail "/health/live is rate limited"
echo "ok: health probes are not rate limited"

echo "=== Smoke test passed"
