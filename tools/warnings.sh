#!/bin/sh
# Counts the C# warnings of the adopted rules in the solution and lists them
# (see docs/adr/0010-csharp-architecture-rules.md). Information only: warnings
# never fail it, a project that does not compile does. Local dotnet build.
# Usage: tools/warnings.sh [solution-or-project ...]
set -eu
B=$(cd "$(dirname "$0")/.." && pwd)
cd "$B"

TARGETS=${*:-AgentFlowCode.slnx}
OUT=$(DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 dotnet build $TARGETS --no-incremental -v q -clp:NoSummary 2>&1) || {
    printf '%s\n' "$OUT" | grep ': error ' | sort -u | head -20
    exit 1
}

# one line per finding: a file that several projects compile is reported once
F=$(printf '%s\n' "$OUT" | grep -E ': warning (CA1849|CA2016|VSTHRD002|S108):' | sed 's/ \[[^]]*\]$//; s/ (https[^)]*)//' | sort -u || true)
count() { printf '%s\n' "$F" | grep -c "warning $1:" || true; }

REPORT="### C# warnings (they do not fail the check)

| Rule | Findings |
|---|---|
| CA1849 synchronous call in an async method | $(count CA1849) |
| VSTHRD002 blocking wait for a task | $(count VSTHRD002) |
| CA2016 CancellationToken not passed on | $(count CA2016) |
| S108 empty block | $(count S108) |"
printf '%s\n\n%s\n' "$REPORT" "$F"
if [ -n "${GITHUB_STEP_SUMMARY:-}" ]; then printf '%s\n' "$REPORT" >> "$GITHUB_STEP_SUMMARY"; fi
