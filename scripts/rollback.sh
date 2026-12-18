#!/usr/bin/env bash
set -euo pipefail

if ! docker image inspect paylink-api:previous >/dev/null 2>&1; then
  echo "No previous image to roll back to"
  exit 1
fi

API_IMAGE_TAG=previous docker compose up -d --no-build api

"$(dirname "$0")/wait-healthy.sh"

echo "Rollback succeeded"
