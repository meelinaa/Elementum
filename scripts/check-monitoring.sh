#!/usr/bin/env bash
# ==============================================================================
# Elementum - Checks the optional monitoring without starting it
# Checks the Compose files and the Prometheus configuration, and tests the
# alert rules.
#
# Usage: bash scripts/check-monitoring.sh      Requires: Docker with Compose
# ==============================================================================
set -euo pipefail

cd "$(dirname "${BASH_SOURCE[0]}")/../docker"

# .env.example contains placeholders, so set test-only values. They win over the file.
export MYSQL_ROOT_PASSWORD="check" MYSQL_USER="check" MYSQL_PASSWORD="check"

compose() {
  docker compose --project-name elementum-check --env-file .env.example \
    -f docker-compose.yml -f docker-compose.monitoring.yml "$@"
}
trap 'compose down --volumes > /dev/null 2>&1 || true' EXIT

# The double slashes keep Git Bash on Windows from changing the paths.
promtool() {
  compose run --rm --no-deps --entrypoint promtool prometheus "$@"
}

echo "=== Checking the Compose files"
compose config --quiet
compose -f docker-compose.edge.yml config --quiet
compose -f docker-compose.move-database.yml config --quiet
echo "ok"

echo "=== Checking the Prometheus configuration"
promtool check config //etc/prometheus/prometheus.yml

echo "=== Testing the alert rules"
promtool test rules //etc/prometheus/alerts.test.yml
