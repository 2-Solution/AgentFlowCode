# 0001 — Five-layer architecture with ArchUnitNET enforcement

- Status: Accepted
- Date: 2027-01-01

## Context

AgentFlowCode is a web application that parses declarative workflow
definitions, runs them on the Microsoft Agent Framework, persists runs and
serves a live UI. Several teams will extend it; the dependency direction
between layers must stay visible and enforced.

## Decision Drivers

- Clear dependency direction with no cycles
- Testable core (domain and application) without a web host
- Enforced rules, not only documented ones

## Decision

Five projects with strictly increasing dependency:

1. `AgentFlowCode.Domain` — entities and state enums only, no dependencies.
2. `AgentFlowCode.Application` — workflow parsing, graph model, the MAF
   workflow factory and the orchestration service; depends only on Domain.
3. `AgentFlowCode.Infrastructure` — EF Core persistence implementing the
   `IRunPersistence` port defined in Application; depends only on Application
   and Domain.
4. `AgentFlowCode.Api` — REST endpoints, SignalR hub, startup wiring; depends
   on Application and Domain, and on Infrastructure solely as the composition
   root for the persistence port.
5. `AgentFlowCode.Web` — Blazor Server UI; depends only on the Api layer
   (DTOs and the HTTP clients), never on Domain or Infrastructure directly.

Layer rules are enforced by ArchUnitNET tests in
`tests/AgentFlowCode.UnitTests/Architecture/LayerArchitectureTests.cs`; a
violation fails the unit test suite.

## Consequences

- The orchestration core is testable without a web host (unit tests already
  use it that way).
- The Web layer sees the API contract only; API changes are visible in the
  UI at once, which is intended.
- Infrastructure is swappable behind `IRunPersistence`; the current
  EF Core implementation is the only one.

## Alternatives considered

- Single project with folders: rejected, dependency direction not
  enforceable.
- Clean Architecture with separate abstractions projects: rejected for this
  size; the Application project carries the ports itself.
