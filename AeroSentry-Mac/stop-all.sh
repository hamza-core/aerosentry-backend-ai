#!/bin/bash
# Stops the model, face service, backend, video server and camera worker. (The database container is left running.)
for port in 8011 8020 5078 8554 8888; do
  for pid in $(lsof -nP -iTCP:$port -sTCP:LISTEN -t 2>/dev/null); do kill "$pid" 2>/dev/null; done
done
pkill -f "worker.py" 2>/dev/null
echo "Stopped."
