#!/bin/bash
# Tries tools/deploy.sh in a compose project of its own: first start, update, and a version
# that breaks after its migration, where the version and the data before have to come back.
set -euo pipefail
cd "$(dirname "$0")/.."
project=afcdeploy work=$(mktemp -d)
export DEPLOY_STATE=$work/state DEPLOY_SERVICES="api web" API_PORT=127.0.0.1:5390 WEB_PORT=127.0.0.1:5391 REPOS_ROOT=$work
network=$(docker network ls -q --filter name='^aipc_internal$')
[ -n "$network" ] || docker network create aipc_internal > /dev/null
clean() {
    docker compose -p $project down -v --remove-orphans > /dev/null 2>&1 || true
    # By name: the same image may have names of other projects, too.
    docker images --format "{{.Repository}}:{{.Tag}}" "$project-*" | xargs -r docker rmi > /dev/null 2>&1 || true
    [ -n "$network" ] || docker network rm aipc_internal > /dev/null 2>&1 || true
    rm -rf "$work"
}
trap clean EXIT
wrong() { echo "try-deploy: $*" >&2; exit 1; }
sql() { docker exec "$project-postgres-1" psql -qAtX -U agentflow -d "${2:-agentflow}" -c "$1"; }

echo "== first start"; tools/deploy.sh --project $project --env-file /dev/null
good=$(docker inspect -f '{{.Image}}' $project-api-1)
before=$(sql 'select count(*) from workflows'); [ "$before" -gt 0 ] || wrong "no workflows"

echo "== a check switches nothing"; tools/deploy.sh --project $project --env-file /dev/null --check | grep -q "nothing was switched"

echo "== a version that breaks"
mkdir "$work/broken"; git ls-files -z | grep -zv '^tests/' | xargs -0 cp --parents -t "$work/broken" 2>/dev/null
cd "$work/broken"; git init -q .; git add -A; git -c user.name=t -c user.email=t@example.invalid commit -qm broken
# It works on the copy, and breaks live after it has changed the schema.
sed -i 's|^        Migrate(app.ApplicationServices);|        Migrate(app.ApplicationServices); using (var s = app.ApplicationServices.CreateScope()) { s.ServiceProvider.GetRequiredService<AgentFlowDbContext>().Database.ExecuteSqlRaw("drop table workflows cascade; insert into \\"__EFMigrationsHistory\\" values (\x27299901010000_Broken\x27, \x271\x27)"); } throw new InvalidOperationException("broken on purpose");|' src/AgentFlowCode.Api/Startup.cs
grep -q "broken on purpose" src/AgentFlowCode.Api/Startup.cs || wrong "the version was not broken"
! tools/deploy.sh --project $project --env-file /dev/null || wrong "a broken version went live"
[ "$(docker inspect -f '{{.Image}}' $project-api-1)" = "$good" ] || wrong "the version before does not run"
curl -fsS -o /dev/null http://127.0.0.1:5390/health || wrong "the version before does not answer"
[ "$(sql 'select count(*) from workflows')" = "$before" ] || wrong "data is missing"
sql "select datname from pg_database" postgres | grep -q '^failed-' || wrong "the broken database was not kept"
[ "$(wc -l < "$DEPLOY_STATE/$project/versions")" = 1 ] || wrong "the broken version counts as live"
echo "try-deploy: all as it should be"
