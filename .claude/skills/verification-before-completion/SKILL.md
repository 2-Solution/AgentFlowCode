---
name: verification-before-completion
description: Evidence rule for claiming anything is done, fixed or green. Use before reporting completion of any task, in comments, reports or commit messages.
---

# Verification before completion

Never claim "done", "fixed" or "green" without evidence. The claim is the
command plus its output, not the intention.

1. Name the exact command that proves the claim, e.g.
   `dotnet test --project tests/AgentFlowCode.UnitTests`.
2. Show the decisive part of its output (failed: 0, the error line, the
   HTTP status).
3. If you cannot run the command, say so and what is missing — do not
   soften the claim ("should work", "probably green") into an assertion.
4. A build that compiles is not a test run; a unit suite is not the
   integration suite. Run what the claim covers.
5. For warnings: `tools/warnings.sh` output is the evidence (findings are
   information only); for layer rules: the ArchUnitNET facts in
   `LayerArchitectureTests`.
