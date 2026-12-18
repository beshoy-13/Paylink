#!/usr/bin/env bash
set -euo pipefail

HEALTH_URL="${HEALTH_URL:-http://localhost:8080/health}"
ATTEMPTS="${ATTEMPTS:-30}"

for _ in $(seq 1 "$ATTEMPTS"); do
  if curl -fsS "$HEALTH_URL" >/dev/null 2>&1; then
    echo "Healthy: $HEALTH_URL"
    exit 0
  fi
  sleep 2
done

echo "Not healthy after $ATTEMPTS attempts: $HEALTH_URL"
exit 1
