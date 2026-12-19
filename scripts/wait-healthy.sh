#!/usr/bin/env bash
set -euo pipefail

HEALTH_URL="${HEALTH_URL:-http://localhost:8080/health}"
ATTEMPTS="${ATTEMPTS:-45}"

for _ in $(seq 1 "$ATTEMPTS"); do
  if curl -fsS "$HEALTH_URL" >/dev/null 2>&1; then
    echo "Healthy: $HEALTH_URL"
    docker compose ps
    exit 0
  fi
  state="$(docker compose ps --format '{{.State}}' api 2>/dev/null || true)"
  if [ "$state" = "exited" ] || [ "$state" = "dead" ]; then
    echo "The api container stopped before becoming healthy"
    docker compose logs --tail=100 api || true
    exit 1
  fi
  sleep 2
done

echo "Not healthy after $ATTEMPTS attempts: $HEALTH_URL"
exit 1
