# 0010 — Adopted C# architecture rules from aipc

- Status: Accepted
- Date: 2027-01-01

## Context

The platform repositories share C# code hygiene rules (introduced in aipc,
aipc#818): async hygiene, no blocking waits, token passing, no silent empty
blocks. AgentFlowCode should follow the same standard so code moves between
the repositories without re-learning.

## Decision Drivers

- Identical rules across the platform's C# repositories
- Warnings must not fail builds in this slice

## Decision

The four aipc rules are adopted as warnings, worded as in aipc's
`.editorconfig`:

- `CA1849` — a synchronous call in an async method that has an async
  counterpart
- `VSTHRD002` (tool) — `.Result`, `.Wait()`, `GetAwaiter().GetResult()`
- `CA2016` — a `CancellationToken` at hand but not passed on
- `S108` (tool) — an empty block, above all an empty catch; a comment that
  says why is enough

Implementation:

- `.editorconfig` names the four rules as warnings.
- `tools/warnings.props` (imported by `Directory.Build.props`) adds
  `SonarAnalyzer.CSharp` and `Microsoft.VisualStudio.Threading.Analyzers`
  as `PrivateAssets`, plus `tools/warnings.globalconfig`, which switches
  every other analyzer rule off — only the named four count.
- `Directory.Build.props` pins `TreatWarningsAsErrors=false` and lists the
  rules (plus `NU1903`, the transitive `System.Text.Json` advisory that
  comes with the MAF package) in `WarningsNotAsErrors`.
- `tools/warnings.sh` builds the solution locally and reports the findings
  as a table; it never fails on findings, only on a broken build.

Findings are fixed or justified in a comment at the call site. Current
state: one accepted `CA2016` finding on `InProcessExecution.RunStreamingAsync`
(no `CancellationToken` overload exists; cancellation runs through the
consume loop's `WatchStreamAsync` token instead).

Test rules live in `docs/DOCUMENTATION.md` §"Architecture decisions and
tests"; the observability privacy rules (no prompts, answers, keys or
personal names in logs, spans or metrics) apply to this repository as well.

## Consequences

- The same four warnings mean the same thing in every platform repo.
- The accepted finding is visible in every `tools/warnings.sh` run until it
  is fixed or the API gains an overload.

## Alternatives considered

- Treat warnings as errors immediately: rejected for this slice, the brief
  requires non-blocking warnings; the property keeps a later tightening
  cheap.
- Enforcing rules only in CI: rejected, local runs must show the same
  findings.
