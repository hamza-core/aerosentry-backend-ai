#!/bin/bash
# ONE command: starts the database, model, face service, backend, video server and camera worker, in order.
# Safe to run again (what already runs is left alone). Every service writes its messages to logs/.
cd "$(dirname "$0")" && source ./_common.sh
mkdir -p logs

echo "1/6 database"
docker info >/dev/null 2>&1 || { echo "STOPPED: Docker is not running. Open Docker, then run this again."; exit 1; }
docker start aerosentry-sql >/dev/null || { echo "STOPPED: the database container 'aerosentry-sql' did not start."; exit 1; }
sleep 5

echo "2/6 wall model (the first start takes about a minute)"
if ! is_up http://localhost:8011/api/health; then nohup ./start-model.sh > logs/model.log 2>&1 & fi
wait_for "the model" http://localhost:8011/api/health 180

echo "3/6 face service"
if ! is_up http://localhost:8020/api/health; then nohup ./start-faces.sh > logs/faces.log 2>&1 & fi
wait_for "the face service" http://localhost:8020/api/health 120

echo "4/6 backend"
if ! is_up http://localhost:5078/swagger/index.html; then nohup ./start-backend.sh > logs/backend.log 2>&1 & fi
wait_for "the backend" http://localhost:5078/swagger/index.html 240

echo "5/6 video server"
if ! lsof -nP -iTCP:8554 -sTCP:LISTEN >/dev/null 2>&1; then nohup ./start-video.sh > logs/video.log 2>&1 & fi
sleep 3

echo "6/6 camera worker"
if ! pgrep -f "worker.py" >/dev/null; then nohup ./start-worker.sh > logs/worker.log 2>&1 & fi
sleep 2

echo
echo "Everything is running."
echo "  API page:  http://localhost:5078/swagger"
echo "  Apps use:  http://127.0.0.1:5078"
echo "  Stop all:  ./stop-all.sh        Messages: logs/"
