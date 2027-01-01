#!/usr/bin/env bash
# Runs the connectors against the real servers (ADR 0057), each in a container that
# is gone afterwards:  tools/test-trackers.sh [Gitea] [Forgejo] [Redmine] [OpenProject]
# YouTrack has to be set up by hand; name it with AFC_TEST_YOUTRACK (address) and
# AFC_TEST_YOUTRACK_TOKEN, with a project SHOP, and it is tested too.
set -uo pipefail
cd "$(dirname "$0")/.."
names=("$@"); [ ${#names[@]} -gt 0 ] || names=(Gitea Forgejo Redmine OpenProject)
dotnet build AgentFlowCode.slnx -v q || exit 1
out=$(mktemp -d); started=()
trap 'docker rm -fv "${started[@]}" >/dev/null 2>&1; rm -rf "$out"' EXIT
free_port() { python3 -c 'import socket; s = socket.socket(); s.bind(("127.0.0.1", 0)); print(s.getsockname()[1])'; }
run() { started+=("$1"); docker run -d --name "$@" >/dev/null || exit 1; }
up() { for _ in $(seq "$2"); do curl -s -m 3 -o /dev/null -w '%{http_code}' "$1" | grep -qE '^(200|401)$' && return; sleep 1; done; return 1; }

gitea() { # command, container, address
  local box=$2 url=$3 token
  up "$url/api/v1/version" 60 || return 1
  for person in ada mia guest; do
    docker exec -u git "$box" "$1" admin user create --username $person --password Try-12345x --email $person@example.invalid --must-change-password=false >/dev/null || return 1
  done
  token=$(docker exec -u git "$box" "$1" admin user generate-access-token --username ada --scopes all --raw --token-name t 2>/dev/null | tail -n 1)
  ask() { curl -sf -o /dev/null -H "Authorization: token $token" -H 'Content-Type: application/json' "$@"; }
  ask "$url/api/v1/user/repos" -d '{"name":"web","auto_init":true,"default_branch":"main"}' || return 1
  ask -X PUT "$url/api/v1/repos/ada/web/collaborators/mia" -d '{"permission":"write"}' || return 1
  ask "$url/api/v1/repos/ada/web/contents/.gitea/workflows/deploy.yml" -d "{\"message\":\"deploy\",\"content\":\"$(
    printf 'on:\n  workflow_dispatch:\n    inputs:\n      stage:\n        type: string\njobs:\n  a:\n    runs-on: x\n    steps:\n      - run: echo 1\n' | base64 | tr -d '\n')\"}" || return 1
  echo "$token"
}

redmine() {
  up "$2" 60 || return 1
  docker exec -e RAILS_ENV=production -e REDMINE_LANG=en "$1" bash -c 'bundle exec rake redmine:load_default_data && bundle exec rails runner "
    Setting.rest_api_enabled = 1; u = User.find_by(login: %q(admin)); u.update!(must_change_passwd: false)
    Project.create!(name: %q(Shop), identifier: %q(shop), is_public: false, trackers: Tracker.all); puts %q(KEY )+u.api_key"' 2>/dev/null | sed -n 's/^KEY //p'
}

openproject() {
  local key
  up "$2/api/v3" 300 || return 1
  key=$(docker exec "$1" bash -c 'cd /app && RAILS_ENV=production bundle exec rails runner "
    t = Token::API.new(user: User.find_by(login: %q(admin)), token_name: %q(t)); t.save!; puts %q(KEY )+t.plain_value"' 2>/dev/null | sed -n 's/^KEY //p')
  curl -sf -o /dev/null -u "apikey:$key" -H 'Content-Type: application/json' "$2/api/v3/projects" -d '{"name":"Shop","identifier":"shop"}' || return 1
  echo "$key"
}

pids=(); addresses=()
for name in "${names[@]}"; do
  box="afc-test-${name,,}-$$"; port=$(free_port); url=http://127.0.0.1:$port
  case $name in
    Gitea) run "$box" -p 127.0.0.1:$port:3000 -e GITEA__security__INSTALL_LOCK=true -e GITEA__server__ROOT_URL=$url/ gitea/gitea:1
      gitea gitea "$box" $url >"$out/$name" 2>"$out/$name.log" & ;;
    Forgejo) run "$box" -p 127.0.0.1:$port:3000 -e FORGEJO__security__INSTALL_LOCK=true -e FORGEJO__server__ROOT_URL=$url/ codeberg.org/forgejo/forgejo:14
      gitea forgejo "$box" $url >"$out/$name" 2>"$out/$name.log" & ;;
    Redmine) run "$box" -p 127.0.0.1:$port:3000 redmine:6
      redmine "$box" $url >"$out/$name" 2>"$out/$name.log" & ;;
    OpenProject) key=$(od -An -N64 -tx1 /dev/urandom | tr -d ' \n')
      run "$box" -p 127.0.0.1:$port:80 -e SECRET_KEY_BASE=$key -e OPENPROJECT_HTTPS=false -e OPENPROJECT_HOST__NAME=127.0.0.1:$port openproject/openproject:17
      openproject "$box" $url >"$out/$name" 2>"$out/$name.log" & ;;
    *) echo "unknown: $name"; exit 1 ;;
  esac
  pids+=($!); addresses+=("$url")
done
for i in "${!names[@]}"; do
  name=${names[$i]}
  if ! wait "${pids[$i]}" || [ ! -s "$out/$name" ]; then echo "$name did not come up"; cat "$out/$name.log"; docker logs "afc-test-${name,,}-$$" 2>&1 | tail -n 20; exit 1; fi
  export "AFC_TEST_${name^^}=${addresses[$i]}" "AFC_TEST_${name^^}_TOKEN=$(cat "$out/$name")"
done
failed=0
dotnet test --no-build --project tests/AgentFlowCode.UnitTests --filter-class AgentFlowCode.UnitTests.Backlogs.RealTrackerTests || failed=1
if [ -n "${AFC_TEST_GITEA:-}" ]; then # A whole run, from the ticket to the merge (ADR 0058).
  dotnet test --no-build --project tests/AgentFlowCode.IntegrationTests --filter-class AgentFlowCode.IntegrationTests.RealRunTests || failed=1
fi
exit $failed
