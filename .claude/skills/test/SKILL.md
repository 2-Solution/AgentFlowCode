---
name: test
description: Write, run and judge tests of AgentFlowCode - which level a case belongs to, what makes a good case, browser (end-to-end) tests with Playwright, and how to read a failure. Use when adding or changing a feature or page, fixing a bug, or when a test fails.
---

# Tests

Four projects, all xUnit v3 on the Microsoft.Testing.Platform runner (selected by
`global.json`; do not add `Microsoft.NET.Test.Sdk` or `xunit.runner.visualstudio`,
the .NET 10 SDK rejects the VSTest target).

| Project | Runs | Finds |
|---|---|---|
| `UnitTests` | parser, graph, runs on the real MAF engine with stub agents, layer rules | wrong rules and decisions |
| `IntegrationTests` | the real API over HTTP, a throwaway SQLite file; on the other databases with `tools/test-databases.sh` after a change of store or model | wrong contracts, rights, SQL |
| `Web.Tests` | one component in bUnit, no browser, no CSS, faked API | wrong markup and state of one component |
| `E2ETests` | API, web and a browser, as a person uses them | what only shows when everything works together |

```sh
tools/test.sh                                             # all, side by side, about a minute
dotnet test --project tests/AgentFlowCode.UnitTests       # one project
dotnet test --project tests/AgentFlowCode.E2ETests --filter-class AgentFlowCode.E2ETests.RunTests
```

While you work, run the project you touch. Before you say "done", run them all.

## Which level

Take the lowest one that can go red for the reason you care about. It is faster and
says more exactly what broke. A browser test is right when the fault lies between the
parts: layout and covered text, mouse, touchpad and keyboard, focus, JavaScript, the
live connection, two people at once, sign-in, a path over several pages. Do not repeat
in the browser each rule a unit test already holds.

For a browser test read [browser-tests.md](browser-tests.md) first.

## What makes a case worth having

1. **It was red.** Every reported bug gets a test in the same change. Take the fix out,
   see the test fail for that reason, put the fix back. A test nobody saw fail proves
   nothing.
2. **It checks what a person gets**, not how the code does it: the item is in the list,
   not that a method ran.
3. **It includes what goes wrong**: empty, twice, at the same time, refused, server gone.
   Those are where the bugs were.
4. **It stands alone.** It makes its own data with names of its own, and passes alone, in
   any order and beside the others.
5. **It waits for a state, never for a time.** A fixed sleep is either too short or wasted.
6. **Its name is a sentence**: `Backlog_OpenedByManyAtOnce_AnswersEverybody`.

A red test is a finding. Look for the cause before you touch the test. Never make it
green with a longer timeout, a retry or a looser check.

## Conventions

- Assertions with Shouldly, substitutes with NSubstitute, components with
  `BunitContext` (`JSInterop.Mode = JSRuntimeMode.Loose`, check with `VerifyInvoke`).
- Orchestration tests run the real MAF engine (`MafWorkflowFactory` and
  `InMemoryRunPersistence`) and poll with `WaitForAsync`.
- Layer rules are ArchUnitNET tests in `tests/AgentFlowCode.UnitTests/Architecture/`,
  with `ResideInNamespace(regex)` and `WithoutRequiringPositiveResults()`.
- No test needs the internet, an account, a key or a real model.
