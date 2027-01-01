#!/usr/bin/env bash
# Builds once, then runs the four test projects side by side. Prints the whole
# output of a project that fails.
set -uo pipefail
cd "$(dirname "$0")/.."
dotnet build AgentFlowCode.slnx -v q || exit 1
out=$(mktemp -d); trap 'rm -rf "$out"' EXIT
projects=(UnitTests Web.Tests IntegrationTests E2ETests); pids=()
for p in "${projects[@]}"; do
  dotnet test --no-build --project "tests/AgentFlowCode.$p" >"$out/$p" 2>&1 & pids+=($!)
done
failed=0
for i in "${!projects[@]}"; do
  if wait "${pids[$i]}"; then echo "ok      ${projects[$i]}"; tail -n 6 "$out/${projects[$i]}"
  else failed=1; echo "FAILED  ${projects[$i]}"; cat "$out/${projects[$i]}"; fi
done
exit $failed
