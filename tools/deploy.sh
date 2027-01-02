#!/bin/bash
# Brings a version of AgentFlowCode live on the machine of compose.yaml, and goes back by
# itself when it does not work (ADR 0075). A person or a stage starts it; nothing else does.
#
#   tools/deploy.sh [REF]      branch, tag or commit; left out, the checkout as it stands
#
#   --env-file FILE   keys outside the repository (default ~/.config/agentflowcode/env, if there)
#   --project NAME    compose project (default agentflowcode)
#   --pull            takes the published images instead of building; the agents are always built
#   --check           everything up to the switch: build, dump, migration on a copy
set -euo pipefail

say() { printf '%s\n' "deploy: $*"; }
fail() { printf '%s\n' "deploy: $*" >&2; exit 1; }

main() {
    local ref='' file=$HOME/.config/agentflowcode/env project=agentflowcode pull='' check=''
    while [ $# -gt 0 ]; do
        case "$1" in
            --env-file) file=$2; shift ;; --project) project=$2; shift ;; --pull) pull=1 ;; --check) check=1 ;;
            -*) fail "unknown option $1" ;; *) ref=$1 ;;
        esac
        shift
    done
    local root state services published=ghcr.io/2-solution/agentflowcode
    root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
    state=${DEPLOY_STATE:-$HOME/.local/state/agentflowcode}/$project
    read -ra services <<< "${DEPLOY_SERVICES:-api web agents stages agent-proxy}" # api and agents only together (ADR 0050).
    mkdir -p "$state" && chmod 700 "$state"
    exec 9> "$state/lock"; flock -n 9 || fail "another deploy is under way."

    cd "$root"
    if [ -n "$ref" ]; then
        [ -z "$(git status --porcelain)" ] || fail "the checkout $root has changes of its own."
        git fetch -q --tags origin
        git checkout -q --detach "$(git rev-parse -q --verify "origin/$ref^{commit}" || git rev-parse -q --verify "$ref^{commit}" || fail "there is no version $ref.")"
    fi
    VERSION=$(git rev-parse --short=12 HEAD); [ -z "$(git status --porcelain)" ] || VERSION+=-changed
    export VERSION
    local keys=(); [ ! -f "$file" ] || keys=(--env-file "$file")
    compose() { docker compose -p "$project" "${keys[@]}" "$@" < /dev/null; }
    container() { docker ps -q --filter "label=com.docker.compose.project=$project" --filter "label=com.docker.compose.service=$1" < /dev/null; }
    [ "${DATABASE_PROVIDER:-Postgres}" = Postgres ] || fail "only the database of compose.yaml can be dumped here; see docs/OPERATIONS.md."

    say "version $VERSION"
    local build=("${services[@]}") one
    if [ -n "$pull" ]; then
        build=()
        for one in "${services[@]}"; do
            if [ "$one" = agents ]; then build+=("$one"); continue; fi # Its programs are not ours to publish.
            docker pull -q "$published-$one:$VERSION" < /dev/null > /dev/null || fail "there is no published image of $one for $VERSION."
            docker tag "$published-$one:$VERSION" "$project-$one:$VERSION"
        done
    fi
    [ ${#build[@]} -eq 0 ] || compose build -q "${build[@]}"

    local database old=''
    database=$(container postgres)
    [ -z "$(container api)" ] || old=1
    if [ -z "$old" ]; then
        [ -z "$check" ] || { say "nothing runs yet; the images are ready."; return; }
        say "nothing runs yet; starting for the first time"
        compose up -d --no-build --wait --wait-timeout 180 postgres "${services[@]}"
        finish; return
    fi
    [ -n "$database" ] || fail "the database does not run."

    sql() { docker exec -i "$1" psql -qAtX -v ON_ERROR_STOP=1 -U agentflow -d "${3:-agentflow}" -c "$2" < /dev/null; }
    numbers() { sql "$1" 'select (select count(*) from tasks),(select count(*) from workflow_runs),(select count(*) from workflows),(select count(*) from projects),(select count(*) from users)'; }
    newest() { sql "$1" 'select max("MigrationId") from "__EFMigrationsHistory"'; }
    idle() { [ "$(sql "$database" "select count(*) from workflow_runs where \"State\" in ('Running','Pending')")" = 0 ]; }
    idle || fail "a run is active. Wait for it, or stop it, and start again."

    # ---------------------------------------------- the way back, and a try on a copy
    local stamp dump before migrated
    stamp=$(date +%Y%m%d-%H%M%S); dump=$state/$stamp.dump
    (umask 077; docker exec "$database" pg_dump -Fc -U agentflow -d agentflow < /dev/null > "$dump")
    before=$(newest "$database")
    say "dumped to $dump"
    try_on_copy
    if [ -n "$check" ]; then say "ready; nothing was switched."; return; fi

    for one in "${services[@]}"; do
        local running; running=$(container "$one")
        [ -z "$running" ] || docker tag "$(docker inspect -f '{{.Image}}' "$running")" "$project-$one:previous"
    done
    # The services of the last version as they were, for the way back.
    if [ -f "$state/compose.yaml" ]; then cp "$state/compose.yaml" "$state/previous.yaml"; else cp compose.yaml "$state/previous.yaml"; fi

    idle || fail "a run has started meanwhile; nothing was switched."
    local count; count=$(numbers "$database")
    say "switching ${services[*]}"
    if compose up -d --no-build --no-deps --wait --wait-timeout 120 "${services[@]}" && works "$count"; then
        finish; return
    fi
    go_back
    fail "$VERSION does not work; the version before runs again. Its log: $state/$stamp.log"
}

# Restores the dump into a database of its own and lets the new version migrate it.
try_on_copy() {
    local trial=$project-trial image after
    docker rm -f "$trial" > /dev/null 2>&1 < /dev/null || true
    docker network rm "$trial" > /dev/null 2>&1 < /dev/null || true
    # The name is filled in now: at the end of the script this function is long over.
    trap "docker rm -f '$trial' > /dev/null 2>&1 < /dev/null; docker network rm '$trial' > /dev/null 2>&1 < /dev/null" EXIT
    docker network create --internal "$trial" > /dev/null < /dev/null
    image=$(docker inspect -f '{{.Image}}' "$database")
    docker run -d --name "$trial" --network "$trial" --tmpfs /var/lib/postgresql -e POSTGRES_DB=agentflow -e POSTGRES_USER=agentflow -e POSTGRES_PASSWORD=trial "$image" > /dev/null < /dev/null
    for _ in $(seq 60); do
        # While it sets itself up it listens on the socket only.
        ! docker exec "$trial" pg_isready -q -h 127.0.0.1 -U agentflow -d agentflow < /dev/null || break; sleep 1
    done
    docker exec -i "$trial" pg_restore --exit-on-error -U agentflow -d agentflow < "$dump"
    after=$(numbers "$trial")
    docker run --rm --network "$trial" --entrypoint dotnet -e Database__Provider=Postgres \
        -e ConnectionStrings__Postgres="Host=$trial;Database=agentflow;Username=agentflow;Password=trial" \
        "$project-api:$VERSION" AgentFlowCode.Api.dll --migrate-only < /dev/null > "$state/$stamp.trial.log" 2>&1 \
        || fail "the migration fails on a copy; nothing was switched. Its log: $state/$stamp.trial.log"
    [ "$(numbers "$trial")" = "$after" ] || fail "the migration loses data on a copy; nothing was switched."
    say "the migration works on a copy ($before -> $(newest "$trial"))"
}

works() {
    local api web
    api=$(compose port api 8080); web=$(compose port web 8080)
    curl -fsS --retry 5 --retry-all-errors --retry-delay 2 -o /dev/null "http://$api/health" || return 1
    curl -fsS --retry 5 --retry-all-errors --retry-delay 2 -o /dev/null "http://$web/sign-in" || return 1
    [ "$(curl -s -o /dev/null -w '%{http_code}' "http://$api/api/tasks")" = 401 ] || { say "the API answers without a sign-in"; return 1; }
    [ "$(numbers "$database")" = "$1" ] || { say "tasks or runs are missing"; return 1; }
}

go_back() {
    say "going back"
    compose logs --no-color --tail 2000 "${services[@]}" > "$state/$stamp.log" 2>&1 || true
    migrated=$(newest "$database")
    if [ "$migrated" != "$before" ]; then
        # The version before does not know the new schema. What the new one made of it is kept under another name.
        compose stop api
        sql "$database" "alter database agentflow rename to \"failed-$stamp\"" postgres
        sql "$database" 'create database agentflow' postgres
        docker exec -i "$database" pg_restore --exit-on-error -U agentflow -d agentflow < "$dump"
    fi
    VERSION=previous docker compose -p "$project" "${keys[@]}" --project-directory "$root" -f "$state/previous.yaml" \
        up -d --no-build --no-deps --wait --wait-timeout 120 "${services[@]}" < /dev/null \
        || fail "the version before does not start either. Images: $project-*:previous, dump: $dump, log: $state/$stamp.log"
}

finish() {
    local one
    cp compose.yaml "$state/compose.yaml"
    for one in "${services[@]}"; do docker tag "$project-$one:$VERSION" "$project-$one:latest"; done # For compose without a version.
    printf '%s %s\n' "$(date -Is)" "$VERSION" >> "$state/versions"
    say "$VERSION is live"
}

main "$@"; exit
