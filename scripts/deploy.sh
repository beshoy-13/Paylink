#!/usr/bin/env bash
set -euo pipefail

CURRENT_IMAGE="paylink-api:latest"
PREVIOUS_IMAGE="paylink-api:previous"

if docker image inspect "$CURRENT_IMAGE" >/dev/null 2>&1; then
  docker tag "$CURRENT_IMAGE" "$PREVIOUS_IMAGE"
  echo "Saved the running image as $PREVIOUS_IMAGE"
fi

docker compose up -d --build

"$(dirname "$0")/wait-healthy.sh"

echo "Deploy succeeded"
