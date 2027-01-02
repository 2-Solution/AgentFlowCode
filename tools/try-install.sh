#!/usr/bin/env bash
# Installs control, UI and runner from this checkout, lets the runner do a step, updates the
# control and removes everything:  tools/try-install.sh [--service]
# It changes this machine: for a machine that is thrown away, as in the CI.
set -euo pipefail
cd "$(dirname "$0")/.."
source=$PWD; host=host.docker.internal; [ "${1:-}" != --service ] || host=127.0.0.1
part() { sudo env "PATH=$PATH" "DOTNET_ROOT=${DOTNET_ROOT:-}" sh install/install.sh "$@" --source "$source"; }

part control ${1:-} | tee /tmp/control.out
setup=$(sed -n 's/^Setup code for the first administrator: //p' /tmp/control.out)
part ui ${1:-} --control "http://$host:5100"
code=$(python3 tools/try-installed.py http://127.0.0.1:5100 code "$setup")
part runner ${1:-} --control "http://$host:5100" --code "$code" --labels trial
python3 tools/try-installed.py http://127.0.0.1:5100 run trial
echo "--- again, as an update"
part control ${1:-}; part runner ${1:-}
python3 tools/try-installed.py http://127.0.0.1:5100 run trial
for p in runner ui control; do part "$p" --remove; done
