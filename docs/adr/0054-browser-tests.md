# 0054 - Browser tests for the whole product

- Status: accepted
- Date: 2027-01-01

## Context

Unit, API and component tests were green while pages were broken: text behind fields, lost
clicks, a page that answered 500. Until now such faults were found with throwaway browser
scripts, by hand, and only by whoever wrote them. ADR 0044 is about tests an agent runs for
the software it writes; this one is about AgentFlowCode itself.

## Decision

- A fourth test project, `tests/AgentFlowCode.E2ETests`, with Playwright for .NET: the
  language, runner and assertions of the other tests.
- API and web run as programs of their own, as in production, not inside the test. Data,
  agents and model are the test's own, so it runs anywhere without accounts.
- Every test fails on errors in the browser console. Pages and panels are checked for
  covered text and for being wider than the window, on a desk and on a phone.
- They belong to `tools/test.sh` and CI. A failure leaves picture, trace and log.
- How to write one is the skill `test`, where people and agents find it.

## Not chosen

- **Comparing screenshots**: fonts differ between machines, and each change of the look
  would be a failure.
- **Playwright for Node**: a second language and package manager for the same work.
- **Against PostgreSQL**: the browser does not see the database. What differs there belongs
  in API tests.

## Consequences

The full suite takes about a minute, and CI downloads Chromium. Only Chromium is tested.
