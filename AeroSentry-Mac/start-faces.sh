#!/bin/bash
# The face service, port 8020 (used for the authorized people). Runs in this window; Ctrl+C stops it.
cd "$(dirname "$0")" && source ./_common.sh
cd face-service && exec "$PY" -m uvicorn app:app --host 127.0.0.1 --port 8020
