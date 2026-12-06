#!/bin/bash
# The wall model (YOLO + BiLSTM), port 8011. Runs in this window; Ctrl+C stops it.
cd "$(dirname "$0")" && source ./_common.sh
exec "$PY" -u model/run_model_mac.py
