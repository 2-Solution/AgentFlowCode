#!/usr/bin/env bash
# Runs the API tests on the real databases (ADR 0056), each in a container that is
# gone afterwards:  tools/test-databases.sh [Postgres] [SqlServer] [MySql] [MariaDb]
set -uo pipefail
cd "$(dirname "$0")/.."
names=("$@"); [ ${#names[@]} -gt 0 ] || names=(Postgres SqlServer MySql MariaDb)
dotnet build tests/AgentFlowCode.IntegrationTests -v q || exit 1
out=$(mktemp -d); secret="Try-$(od -An -N8 -tx1 /dev/urandom | tr -d ' \n')"; started=()
trap 'docker rm -fv "${started[@]}" >/dev/null 2>&1; rm -rf "$out"' EXIT

check() { # name, container, port inside, command that answers once it is up, start of the connection string
  local port; port=$(docker port "$2" "$3" | head -n 1); port=${port##*:}
  for _ in $(seq 60); do docker exec "$2" sh -c "$4" >/dev/null 2>&1 && break; sleep 1; done
  AFC_TEST_DATABASE=$1 AFC_TEST_CONNECTION=${5//PORT/$port} dotnet test --no-build --project tests/AgentFlowCode.IntegrationTests
}

run() { started+=("$1"); docker run -d --rm --name "$@" >/dev/null || exit 1; }

pids=()
for name in "${names[@]}"; do
  box="afc-test-${name,,}-$$"
  case $name in
    Postgres)
      run "$box" -p 127.0.0.1::5432 --tmpfs /var/lib/postgresql -e POSTGRES_PASSWORD="$secret" postgres:18-alpine -c max_connections=500 -c fsync=off
      check $name "$box" 5432 'pg_isready -h 127.0.0.1 -U postgres' "Host=127.0.0.1;Port=PORT;Username=postgres;Password=$secret" >"$out/$name" 2>&1 & ;;
    SqlServer)
      run "$box" -p 127.0.0.1::1433 -e ACCEPT_EULA=Y -e MSSQL_PID=Developer -e MSSQL_MEMORY_LIMIT_MB=4096 -e MSSQL_SA_PASSWORD="$secret" mcr.microsoft.com/mssql/server:2022-latest
      check $name "$box" 1433 '/opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -Q "select 1"' "Server=127.0.0.1,PORT;User Id=sa;Password=$secret;TrustServerCertificate=true" >"$out/$name" 2>&1 & ;;
    MySql)
      run "$box" -p 127.0.0.1::3306 --tmpfs /var/lib/mysql -e MYSQL_ROOT_PASSWORD="$secret" mysql:8.4 --max-connections=500 --skip-log-bin
      check $name "$box" 3306 'mysql -h 127.0.0.1 -uroot -p"$MYSQL_ROOT_PASSWORD" -e "select 1"' "Server=127.0.0.1;Port=PORT;User=root;Password=$secret" >"$out/$name" 2>&1 & ;;
    MariaDb)
      run "$box" -p 127.0.0.1::3306 --tmpfs /var/lib/mysql -e MARIADB_ROOT_PASSWORD="$secret" mariadb:11.8 --max-connections=500
      check $name "$box" 3306 'mariadb -h 127.0.0.1 -uroot -p"$MARIADB_ROOT_PASSWORD" -e "select 1"' "Server=127.0.0.1;Port=PORT;User=root;Password=$secret" >"$out/$name" 2>&1 & ;;
    *) echo "unknown: $name"; exit 1 ;;
  esac
  pids+=($!)
done
failed=0
for i in "${!names[@]}"; do
  if wait "${pids[$i]}"; then echo "ok      ${names[$i]}"; tail -n 6 "$out/${names[$i]}"
  else failed=1; echo "FAILED  ${names[$i]}"; cat "$out/${names[$i]}"; fi
done
exit $failed
