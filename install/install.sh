#!/bin/sh
# Installs a part of AgentFlowCode on Linux: in Docker, or with --service as a
# systemd service. Run it again to update it or to change an option; what was
# said before stays.
#
#   install.sh control                                   API, database, distributor
#   install.sh ui      --control http://server:5100      the pages
#   install.sh runner  --control http://server:5100 --code CODE
#
#   --service        no Docker: a systemd service; needs the .NET SDK 10
#   --version REF    branch or tag to install (default main)
#   --dir DIR        where it is kept (default /opt/agentflowcode-PART)
#   --remove         stops it and removes the program; what it stored stays
# control and ui:
#   --port N         default 5100 for the control, 5152 for the UI
#   --listen IP      address it listens on (default 0.0.0.0, all)
# control:
#   --database KIND  Postgres, SqlServer, MySql, MariaDb or Sqlite instead of the one that
#                    comes along; its connection string in the variable DATABASE_CONNECTION
# ui:
#   --public-api URL address of the control for runners and MCP (default --control)
# runner:
#   --code CODE      from the page Resources; needed once
#   --name NAME      how it is called there (default: host name)
#   --labels a,b     what steps may ask for, besides "linux"
#   --slots N        steps at the same time (default 2)
#   --allow-http     the control is reached by http over something that protects it
set -eu

REPOSITORY=https://github.com/2-Solution/AgentFlowCode
fail() { echo "install: $*" >&2; exit 1; }
need() { command -v "$1" >/dev/null 2>&1 || fail "$2"; }

part=${1:-}; [ $# -eq 0 ] || shift
case "$part" in control|ui|runner) ;; *) sed -n '2,/^set /s/^# \{0,1\}//p' "$0" 2>/dev/null; echo "install: say control, ui or runner" >&2; exit 2 ;; esac
control=; code=; name=; labels=; slots=; service=; ref=main; dir=/opt/agentflowcode-$part; http=; remove=; source=; port=; listen=; database=; public=
while [ $# -gt 0 ]; do
    case "$1" in
        --service) service=1; shift; continue ;;
        --allow-http) http=true; shift; continue ;;
        --remove) remove=1; shift; continue ;;
    esac
    [ $# -ge 2 ] || fail "$1 needs a value."
    case "$1" in
        --control) control=${2%/} ;; --code) code=$2 ;; --name) name=$2 ;; --labels) labels=$2 ;; --slots) slots=$2 ;;
        --version) ref=$2 ;; --dir) dir=$2 ;; --source) source=$2 ;; --port) port=$2 ;; --listen) listen=$2 ;;
        --database) database=$2 ;; --public-api) public=${2%/} ;;
        *) fail "unknown option $1" ;;
    esac
    shift 2
done
case "$control$code$name$labels$slots$ref$port$listen$database$public" in *[!A-Za-z0-9:/._,\ -]*) fail "only letters, digits and : / . _ , - are possible in the values." ;; esac
case "$dir" in /*) ;; *) fail "--dir must be a full path." ;; esac
unit=agentflowcode-$part

if [ -n "$remove" ]; then
    if [ -f "/etc/systemd/system/$unit.service" ]; then
        systemctl disable --now "$unit"; rm "/etc/systemd/system/$unit.service"; systemctl daemon-reload
    fi
    [ ! -f "$dir/compose.yaml" ] || docker compose -f "$dir/compose.yaml" down
    echo "Stopped. What it stored is in $dir and the volumes ${unit}_*."
    [ "$part" != runner ] || echo "Remove it on the page Resources, too."
    exit 0
fi

mkdir -p "$dir" 2>/dev/null && [ -w "$dir" ] || fail "$dir cannot be written; run this with sudo or choose another --dir."

# An update keeps what was said before.
settings=$dir/$part.env
old() { [ ! -f "$1" ] || sed -n "s/^$2=//p" "$1" | head -n 1; }
keep() { eval "[ -n \"\$$1\" ]" || eval "$1=\$(old '$2' '$3')"; }
keep port "$dir/.env" PORT; keep listen "$dir/.env" LISTEN
case "$part" in
    control) port=${port:-5100}; keep database "$settings" Database__Provider ;;
    ui) port=${port:-5152}; keep control "$settings" Api__BaseUrl; keep public "$settings" Api__PublicUrl ;;
    runner)
        keep control "$settings" Runner__Control; keep name "$settings" Runner__Name; keep labels "$settings" Runner__Labels
        keep slots "$settings" Runner__Slots; keep http "$settings" Runner__AllowHttp; keep code "$settings" Runner__Code
        name=${name:-$(hostname)}; slots=${slots:-2}; http=${http:-false}
        [ -n "$code" ] || fail "--code is missing. Get one on the page Resources." ;;
esac
listen=${listen:-0.0.0.0}
if [ "$part" != control ]; then
    case "$control" in http://?*|https://?*) ;; *) fail "--control is the address of the API, such as https://agentflow.example:5100." ;; esac
    host=${control#*://}; host=${host%%/*}; address=${host%:*}
    if [ -z "$service" ]; then
        case "$address" in localhost|127.0.0.1) fail "inside Docker '$address' is the container itself; use the name of this machine, or host.docker.internal." ;; esac
    fi
fi

if [ -n "$service" ]; then
    need dotnet "the .NET SDK 10 is missing."
    need git "git is missing."; need curl "curl is missing."
    need systemctl "systemd is missing."
    [ "$(id -u)" = 0 ] || fail "a service needs sudo."
    [ "$part" != runner ] || [ -x /usr/bin/bwrap ] || fail "bubblewrap is missing; it is the sandbox of the agents."
else
    need docker "Docker is missing. Install it, or use --service."
    docker compose version >/dev/null 2>&1 || fail "docker compose is missing."
fi

if [ -z "$source" ]; then
    need curl "curl is missing."; need tar "tar is missing."
    source=$dir/source; rm -rf "$source.new"; mkdir -p "$source.new"
    echo "Loading version $ref ..."
    curl -fsSL "$REPOSITORY/archive/$ref.tar.gz" -o "$dir/source.tar.gz" || fail "version $ref could not be loaded."
    tar -xzf "$dir/source.tar.gz" -C "$source.new" --strip-components 1; rm "$dir/source.tar.gz"
    rm -rf "$source"; mv "$source.new" "$source"
fi

# ------------------------------------------------------------ settings
umask 077
touch "$dir/keys.env" # Keys by name, one NAME=value per line; they stay on this machine.
case "$part" in
    control)
        connection=${DATABASE_CONNECTION:-}
        case "$connection" in *\'*) fail "DATABASE_CONNECTION must not contain the character '." ;; esac
        password=$(old "$dir/.env" DATABASE_PASSWORD); profile=
        if [ -z "$database" ]; then
            if [ -n "$service" ]; then database=Sqlite; else database=Postgres; fi
        fi
        known=$(old "$settings" "ConnectionStrings__$database")
        if [ -n "$connection" ]; then connection="'$connection'"
        elif [ -n "$known" ]; then connection=$known
        elif [ "$database" = Sqlite ] && [ -n "$service" ]; then connection="'Data Source=$dir/data/agentflow.db'"
        elif [ "$database" = Postgres ] && [ -z "$service" ]; then
            password=$(head -c 24 /dev/urandom | od -An -tx1 | tr -d ' \n')
            connection="'Host=postgres;Database=agentflow;Username=agentflow;Password=$password'"
        else fail "set DATABASE_CONNECTION to the connection string of the database."
        fi
        case "$connection" in *Host=postgres\;*) profile=database ;; esac
        touch "$dir/stages.env" # Credentials of the stages.
        { echo "Database__Provider=$database"; echo "ConnectionStrings__$database=$connection"; } > "$settings" ;;
    ui) { echo "Api__BaseUrl=$control"; echo "Api__PublicUrl=${public:-$control}"; } > "$settings" ;;
    runner)
        {
            echo "Runner__Control=$control"; echo "Runner__Code=$code"; echo "Runner__Name=$name"; echo "Runner__Labels=$labels"
            echo "Runner__Slots=$slots"; echo "Runner__AllowHttp=$http"
        } > "$settings" ;;
esac
{
    echo "SOURCE=$source"; echo "PORT=$port"; echo "LISTEN=$listen"
    if [ "$part" = control ]; then echo "DATABASE_PASSWORD=$password"; echo "COMPOSE_PROFILES=$profile"; fi
} > "$dir/.env"
umask 022

# ------------------------------------------------------------ start
started=$(date +%s)
if [ -z "$service" ]; then
    cp "$source/install/$part.compose.yaml" "$dir/compose.yaml"
    if [ "$part" = runner ]; then
        [ -f "$dir/allowed-hosts.txt" ] || cp "$source/docker/agents/allowed-hosts.txt" "$dir/allowed-hosts.txt"
        number=${host##*:}
        if [ "$number" = "$host" ]; then case "$control" in https*) number=443 ;; *) number=80 ;; esac; fi
        case "$address" in *[!0-9.]*) kind=dstdomain ;; *) kind=dst ;; esac
        { echo "acl control $kind $address"; echo "acl control_port port $number"; echo "http_access allow control control_port"; } > "$dir/control.conf"
    fi
    echo "Building; the first time takes some minutes ..."
    docker compose -f "$dir/compose.yaml" up -d --build --quiet-pull
    log() { docker compose -f "$dir/compose.yaml" logs --no-log-prefix --since "$started" "$1" 2>/dev/null; }
    show="docker compose -f $dir/compose.yaml logs -f"
else
    user=agentflow-$part
    id "$user" >/dev/null 2>&1 || useradd --system --create-home --home-dir "$dir/home" --shell /usr/sbin/nologin "$user"
    case "$part" in control) program=Api ;; ui) program=Web ;; runner) program=AgentHost ;; esac
    echo "Building ..."
    dotnet publish "$source/src/AgentFlowCode.$program/AgentFlowCode.$program.csproj" -c Release -o "$dir/app.new" -v q -nologo
    for d in work data state; do mkdir -p "$dir/$d"; chown "$user:" "$dir/$d"; chmod 700 "$dir/$d"; done
    {
        echo "DOTNET_EnableDiagnostics=0"
        case "$part" in
            control)
                echo "ASPNETCORE_URLS=http://$listen:$port"; echo "DataProtection__Path=$dir/state/keys"
                echo "CodingAgents__Enabled=true"; echo "CodingAgents__BuiltIn=false"
                echo "CodingAgents__WorktreeRoot=$dir/work/trees"; echo "CodingAgents__CloneRoot=$dir/work/repos"
                echo "Results__Root=$dir/work/results"; echo "Stages__RunHere=true"; echo "Stages__StateDirectory=$dir/state/stages" ;;
            ui) echo "ASPNETCORE_URLS=http://$listen:$port"; echo "DataProtection__Path=$dir/state/keys" ;;
            runner)
                echo "Runner__StateDirectory=$dir/state"; echo "CodingAgents__WorktreeRoot=$dir/work/trees"; echo "CodingAgents__CloneRoot=$dir/work/repos"
                echo "CodingAgents__HomeRoot=$dir/home/agents"
                for agent in claude codex copilot; do
                    if found=$(command -v "$agent" 2>/dev/null); then echo "CodingAgents__Harnesses__${agent}__Command=$(readlink -f "$found")"; fi
                done ;;
        esac
    } >> "$settings"
    extra=; [ "$part" != control ] || extra="EnvironmentFile=$dir/stages.env"
    cat > "/etc/systemd/system/$unit.service" <<U
[Unit]
Description=AgentFlowCode $part
After=network-online.target
Wants=network-online.target

[Service]
Type=notify
User=$user
WorkingDirectory=$dir/app
EnvironmentFile=$settings
EnvironmentFile=$dir/keys.env
$extra
ExecStart=$(command -v dotnet) $dir/app/AgentFlowCode.$program.dll
Restart=always
RestartSec=10
ProtectSystem=strict
ReadWritePaths=$dir/work $dir/data $dir/state $dir/home
PrivateTmp=yes
NoNewPrivileges=yes

[Install]
WantedBy=multi-user.target
U
    systemctl daemon-reload; systemctl enable "$unit" 2>/dev/null
    systemctl stop "$unit" 2>/dev/null || true
    rm -rf "$dir/app"; mv "$dir/app.new" "$dir/app"
    systemctl start "$unit" || { journalctl -u "$unit" -n 20 --no-pager >&2; fail "it does not start."; }
    log() { journalctl -u "$unit" --since "@$started" -o cat --no-pager; }
    show="journalctl -fu $unit"
fi

# ------------------------------------------------------------ does it work?
tries=60; probe=$listen; [ "$probe" != 0.0.0.0 ] || probe=127.0.0.1
while :; do
    case "$part" in
        control) ! curl -fsS "http://$probe:$port/health" >/dev/null 2>&1 || break ;;
        ui) ! curl -fsS "http://$probe:$port/sign-in" >/dev/null 2>&1 || break ;;
        runner) ! log runner | grep -q "works for" || break ;;
    esac
    tries=$((tries - 1))
    if [ $tries -eq 0 ]; then
        case "$part" in control) log api ;; ui) log web ;; runner) log runner ;; esac | grep -v '^ *at ' | tail -n 15 >&2
        fail "it does not work yet. Look at the log: $show"
    fi
    sleep 1
done

echo
case "$part" in
    control)
        echo "The control answers on port $port."
        setup=$(log api | sed -n 's/.*setup code: *"\{0,1\}\([0-9A-F]\{16\}\).*/\1/p' | tail -n 1)
        [ -z "$setup" ] || echo "Setup code for the first administrator: $setup"
        echo "Next, the UI:     install.sh ui --control http://$(hostname):$port"
        echo "Back up:          the database and the keys in $([ -n "$service" ] && echo "$dir/state" || echo "the volume ${unit}_keys")"
        echo "Keys, stages:     $dir/keys.env, $dir/stages.env" ;;
    ui) echo "Open http://$(hostname):$port" ;;
    runner)
        echo "The runner '$name' works and stands on the page Resources."
        [ -n "$service" ] || echo "Sign agents in:   docker compose -f $dir/compose.yaml exec runner agent-login claude"
        [ -n "$service" ] || echo "Hosts they reach: $dir/allowed-hosts.txt"
        echo "Keys of agents:   $dir/keys.env" ;;
esac
echo "Log:              $show"
[ "$part" = runner ] || echo "It speaks http. Put a server with a certificate in front of it before others reach it over a network you do not trust."
