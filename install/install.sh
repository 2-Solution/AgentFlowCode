#!/bin/sh
# Installs a runner of AgentFlowCode on Linux: in Docker, or with --service as a
# systemd service. Run it again with other options to change or update it.
#
#   install.sh runner --control https://agentflow.example:5100 --code CODE
#
#   --name NAME      how it is called on the page Resources (default: host name)
#   --labels a,b     what steps may ask for, besides "linux"
#   --slots N        steps at the same time (default 2)
#   --service        no Docker: systemd, with bubblewrap as the sandbox
#   --version REF    branch or tag to install (default main)
#   --dir DIR        where it is kept (default /opt/agentflowcode-runner)
#   --allow-http     the control is reached by http over something that protects it
#   --remove         stops it and removes the program; what it stored stays
set -eu

REPOSITORY=https://github.com/2-Solution/AgentFlowCode
fail() { echo "install: $*" >&2; exit 1; }
need() { command -v "$1" >/dev/null 2>&1 || fail "$2"; }

part=${1:-}; [ $# -eq 0 ] || shift
[ "$part" = runner ] || { sed -n '2,16s/^# \{0,1\}//p' "$0"; exit 2; }
control=; code=; name=$(hostname); labels=; slots=2; service=; ref=main; dir=/opt/agentflowcode-runner; http=false; remove=; source=
while [ $# -gt 0 ]; do
    case "$1" in
        --service) service=1; shift; continue ;;
        --allow-http) http=true; shift; continue ;;
        --remove) remove=1; shift; continue ;;
    esac
    [ $# -ge 2 ] || fail "$1 needs a value."
    case "$1" in
        --control) control=${2%/} ;; --code) code=$2 ;; --name) name=$2 ;; --labels) labels=$2 ;; --slots) slots=$2 ;;
        --version) ref=$2 ;; --dir) dir=$2 ;; --source) source=$2 ;;
        *) fail "unknown option $1" ;;
    esac
    shift 2
done
case "$control$code$name$labels$slots$ref" in *[!A-Za-z0-9:/._,\ -]*) fail "only letters, digits and : / . _ , - are possible in the values." ;; esac

if [ -n "$remove" ]; then
    if [ -f /etc/systemd/system/agentflowcode-runner.service ] && [ -n "$service" ]; then
        systemctl disable --now agentflowcode-runner; rm /etc/systemd/system/agentflowcode-runner.service; systemctl daemon-reload
    else
        docker compose -f "$dir/compose.yaml" down
    fi
    echo "Stopped. Remove it on the page Resources, too. What it stored is in $dir and the volumes agentflowcode-runner_*."
    exit 0
fi

mkdir -p "$dir" 2>/dev/null && [ -w "$dir" ] || fail "$dir cannot be written; run this with sudo or choose another --dir."
# An update keeps what was said the first time.
if [ -f "$dir/runner.env" ]; then
    old() { sed -n "s/^Runner__$1=//p" "$dir/runner.env"; }
    [ -n "$control" ] || control=$(old Control)
    [ "$name" != "$(hostname)" ] || name=$(old Name)
    [ -n "$labels" ] || labels=$(old Labels)
    [ "$slots" != 2 ] || slots=$(old Slots)
fi
case "$control" in http://?*|https://?*) ;; *) fail "--control is the address of the API, such as https://agentflow.example:5100." ;; esac

if [ -z "$source" ]; then
    need curl "curl is missing."; need tar "tar is missing."
    source=$dir/source; rm -rf "$source.new"; mkdir -p "$source.new"
    echo "Loading version $ref ..."
    curl -fsSL "$REPOSITORY/archive/$ref.tar.gz" -o "$dir/source.tar.gz" || fail "version $ref could not be loaded."
    tar -xzf "$dir/source.tar.gz" -C "$source.new" --strip-components 1; rm "$dir/source.tar.gz"
    rm -rf "$source"; mv "$source.new" "$source"
fi

umask 077
{
    echo "Runner__Control=$control"; echo "Runner__Code=$code"; echo "Runner__Name=$name"; echo "Runner__Labels=$labels"
    echo "Runner__Slots=$slots"; echo "Runner__AllowHttp=$http"
} > "$dir/runner.env"
# Keys of agents, one NAME=value per line; they stay on this machine.
[ -f "$dir/keys.env" ] || : > "$dir/keys.env"
umask 022

if [ -z "$service" ]; then
    need docker "Docker is missing. Install it, or use --service."
    docker compose version >/dev/null 2>&1 || fail "docker compose is missing."
    sed "s/env_file: \[runner.env\]/env_file: [runner.env, keys.env]/" "$source/install/runner.compose.yaml" > "$dir/compose.yaml"
    [ -f "$dir/allowed-hosts.txt" ] || cp "$source/docker/agents/allowed-hosts.txt" "$dir/allowed-hosts.txt"
    host=${control#*://}; host=${host%%/*}; port=${host##*:}
    if [ "$port" = "$host" ]; then case "$control" in https*) port=443 ;; *) port=80 ;; esac; fi
    host=${host%:*}
    case "$host" in localhost|127.0.0.1) fail "inside Docker '$host' is the container itself; use the name of this machine, or host.docker.internal." ;; esac
    case "$host" in *[!0-9.]*) kind=dstdomain ;; *) kind=dst ;; esac
    { echo "acl control $kind $host"; echo "acl control_port port $port"; echo "http_access allow control control_port"; } > "$dir/control.conf"
    echo "Building; the first time takes some minutes ..."
    (cd "$dir" && SOURCE="$source" docker compose up -d --build --quiet-pull)
    echo
    echo "The runner '$name' is started and appears on the page Resources."
    echo "Sign agents in:   docker compose -f $dir/compose.yaml exec runner agent-login claude"
    echo "Keys of agents:   $dir/keys.env    Hosts they reach:   $dir/allowed-hosts.txt"
    echo "Look at the log:  docker compose -f $dir/compose.yaml logs -f runner"
    exit 0
fi

need dotnet "the .NET SDK 10 is missing; it builds the runner and the projects."
need git "git is missing."
[ -x /usr/bin/bwrap ] || fail "bubblewrap is missing; it is the sandbox of the agents."
need systemctl "systemd is missing."
[ "$(id -u)" = 0 ] || fail "a service needs sudo."
id agentflow-runner >/dev/null 2>&1 || useradd --system --create-home --home-dir "$dir/home" --shell /usr/sbin/nologin agentflow-runner
dotnet publish "$source/src/AgentFlowCode.AgentHost/AgentFlowCode.AgentHost.csproj" -c Release -o "$dir/app" -v q
mkdir -p "$dir/work" "$dir/state"; chown agentflow-runner: "$dir/work" "$dir/state"; chmod 700 "$dir/state"
chown root:agentflow-runner "$dir/runner.env" "$dir/keys.env"; chmod 640 "$dir/runner.env" "$dir/keys.env"
{
    echo "Runner__StateDirectory=$dir/state"; echo "CodingAgents__WorktreeRoot=$dir/work/trees"; echo "CodingAgents__CloneRoot=$dir/work/repos"
    echo "CodingAgents__HomeRoot=$dir/home/agents"
    for agent in claude codex copilot; do
        program=$(command -v "$agent" 2>/dev/null) && echo "CodingAgents__Harnesses__${agent}__Command=$(readlink -f "$program")"
    done
} >> "$dir/runner.env"
cat > /etc/systemd/system/agentflowcode-runner.service <<U
[Unit]
Description=AgentFlowCode runner
After=network-online.target
Wants=network-online.target

[Service]
Type=notify
User=agentflow-runner
WorkingDirectory=$dir/app
EnvironmentFile=$dir/runner.env
EnvironmentFile=$dir/keys.env
ExecStart=$(command -v dotnet) $dir/app/AgentFlowCode.AgentHost.dll
Restart=always
RestartSec=10
ProtectSystem=strict
ReadWritePaths=$dir/work $dir/state $dir/home
PrivateTmp=yes
NoNewPrivileges=yes

[Install]
WantedBy=multi-user.target
U
systemctl daemon-reload; systemctl enable agentflowcode-runner; systemctl restart agentflowcode-runner
echo "The runner '$name' is started and appears on the page Resources. Log: journalctl -fu agentflowcode-runner"
