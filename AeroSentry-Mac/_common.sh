# Shared by the other scripts. Finds Python (the team's conda environment cv_env) and waits for a service to answer.
# Another Python? Start with:   AERO_PYTHON=/path/to/python ./start-all.sh
PY=""
for candidate in "$AERO_PYTHON" "$HOME/miniconda3/envs/cv_env/bin/python" "$HOME/anaconda3/envs/cv_env/bin/python" "$HOME/miniforge3/envs/cv_env/bin/python"; do
  if [ -n "$candidate" ] && [ -x "$candidate" ]; then PY="$candidate"; break; fi
done
if [ -z "$PY" ]; then echo "STOPPED: the conda environment cv_env was not found (set AERO_PYTHON=/path/to/python)"; exit 1; fi
export PYTHONDONTWRITEBYTECODE=1

# is_up URL : does this address answer?
is_up() { curl -s -f -m 3 -o /dev/null "$1"; }

# wait_for NAME URL SECONDS : waits until the address answers.
wait_for() {
  for i in $(seq 1 "$3"); do
    if is_up "$2"; then echo "  $1 is ready"; return 0; fi
    sleep 1
  done
  echo "STOPPED: $1 did not start. Read logs/ for the reason."; exit 1
}
