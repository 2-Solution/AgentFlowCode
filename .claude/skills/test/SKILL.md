---
name: test
description: Run and extend the AgentFlowCode test suite (xUnit v3 + Shouldly + NSubstitute, bUnit, ArchUnitNET). Use when adding tests or interpreting test failures.
---

# Tests

Three projects, all xUnit v3 on the Microsoft.Testing.Platform runner
(selected by `global.json`; do not re-add `Microsoft.NET.Test.Sdk` or
`xunit.runner.visualstudio` — the .NET 10 SDK rejects the VSTest target):

```sh
dotnet test --project tests/AgentFlowCode.UnitTests          # parser, graph, orchestration, architecture
dotnet test --project tests/AgentFlowCode.IntegrationTests   # API end-to-end, throwaway SQLite file per factory
dotnet test --project tests/AgentFlowCode.Web.Tests          # bUnit
```

Conventions:

- Assertions with Shouldly (`ShouldBe`, `ShouldContain`, `ShouldThrow`...),
  substitutes with NSubstitute, Blazor with `BunitContext` (JSInterop: set
  `context.JSInterop.Mode = JSRuntimeMode.Loose` and verify with
  `VerifyInvoke`).
- Orchestration tests execute the REAL MAF engine with the stub agents
  (`MafWorkflowFactory` + `InMemoryRunPersistence`); poll with the
  `WaitForAsync` helper instead of sleeping fixed durations.
- Architecture rules are ArchUnitNET tests in
  `tests/AgentFlowCode.UnitTests/Architecture/`; layer rules use
  `ResideInNamespace(regex)` and `WithoutRequiringPositiveResults()` (a
  rule with no matching types is vacuous and would otherwise fail).
- Every reported bug gets a regression test in the same change — red
  without the fix, green with it.
- Run the affected project, not the whole solution, while iterating; the
  full suite before you claim done.
