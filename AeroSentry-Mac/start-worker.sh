#!/bin/bash
# The camera worker: sends the pictures of every wall that is switched on. Start the backend and the model first.
cd "$(dirname "$0")" && source ./_common.sh
cd camera-worker && exec "$PY" -u worker.py
