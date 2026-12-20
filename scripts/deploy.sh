#!/usr/bin/env bash
set -euo pipefail

CURRENT_IMAGE="paylink-api:latest"
PREVIOUS_IMAGE="paylink-api:previous"

if docker image inspect "$CURRENT_IMAGE" >/dev/null 2>&1; then
  docker tag "$CURRENT_IMAGE" "$PREVIOUS_IMAGE"
  echo "Saved the running image as $PREVIOUS_IMAGE"
fi

docker compose up -d --build --remove-orphans

"$(dirname "$0")/wait-healthy.sh"

docker image prune -f >/dev/null 2>&1 || true

echo "Deploy succeeded"
