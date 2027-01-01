# ADR 0044: End-to-end tests, load tests and design, and the files they leave

Status: accepted (issue #41)

**End-to-end tests** (`run: endToEndTests`) run the commands of the step, either
against a stage (`stage:`) or against the application the system starts from the
worktree (`start:` and a local `address:`). The commands get `BASE_URL` and
`RESULTS_DIR`. The start is refused when something else answers at the address, or
the tests would judge the wrong program. So two runs that use the same port in the
same container cannot test at the same time; the second one fails with that reason.

**Load tests** (`run: loadTest`) send GET requests to a stage. The system sends them,
not a script: target, load (at most 200 at a time, 10 minutes) and limits are those
of the step. 95 of 100 answers within `p95Ms` and at most `errorPercent` errors pass.
Redirects are not followed, so a test stage cannot lead to production.

Both follow `StageRules`: never on production, and a stage that has another commit
is refused. A failure goes back to the implementer.

**Design** is an agent with the role `designer`. It writes no files; it hands over
each screen as a ```` ```design name.html ```` block. An approval behind it makes the
design part of what the implementer works by.

**Files.** What a step writes to `RESULTS_DIR`, and every screen, is kept below
`Results:Root`, by run, step and round. Links are not followed, 500 files or 100 MB
per step are the limit. The folder leaves the worktree, so it is never committed.
An agent may have written these files. The web therefore serves them with the
policy `sandbox allow-scripts` and no network: a report works, but cannot act as
the person who opens it. Its address holds a ticket for the files of this
run, valid for an hour, since a page without an origin gets no cookie.

The container of the agents has Chromium for Playwright. It reaches only allowed
hosts over HTTPS: add a test stage to `docker/agents/allowed-hosts.txt`.

Not chosen: a load generator such as k6 (a script by an agent would pick target and
limits), and results in the database (videos are large).
