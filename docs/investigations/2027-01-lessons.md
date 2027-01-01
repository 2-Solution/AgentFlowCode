# What the work of January 2027 taught us

Faults, causes and wrong turns beyond the
[live flow](2027-01-live-flow-and-default-workflow.md), and how we check things here.
"Seen" is what happened, not what we expect.

## Can one program with it?

| Trial | Result |
|---|---|
| Default workflow on a local chat model, four runs, same task | Nothing changed in the repository. After 6.5 minutes three were still going, one had failed at 120 s. The steps talked about code nobody had read. The title was all the first step got, so it planned other numbers than the task asked for; later reviewers judged invented code. Led to #23, #24, #25 |
| Codex on the host | Could answer but not run a command: Ubuntu allows no sandbox inside a sandbox. Led to the container (ADR 0038) |
| Claude Code in the container, small Python task, throwaway repository | Completed: plan, implementation with 17 tests, system check passed, review approved. The run reported this; nobody looked at the repository afterwards |
| Gemini CLI, OpenCode | Only against an imitated model. Locks for writing and commands held |
| Conversation on a local model (35B, tools) | Answers in 2 to 4 s, in the language of the person, with live parts and a fitting suggestion |

What has never been tried for real is listed in the issue "Try it for real".

## Faults worth remembering

| Seen | Cause | What keeps it away |
|---|---|---|
| A worktree and a branch appeared in the repository of this project | An empty location of a repository meant "here", the directory the API was started in | Empty locations are skipped, and the path has to be the top of a repository |
| Saving a workflow with real agents: 500 | Checking it built the executable one, which needs a model | Checking no longer builds |
| A backlog item was done before it was known who did it; seen on slower CI machines only | Two saves for one change; the workflow went on between them | One save, one test. A test that fails only in CI is a finding, not noise |
| The lock against plugins of OpenCode would have passed silently | After runs were separated, the host process could no longer look into the worktree, and "cannot look" counted as "none there" | The check runs where it can look, and refuses when it cannot. Found in the merge of two branches that were green alone |
| Runs were resumed before the tables existed | Recovery started before the migration | It waits for `ApplicationStarted` |
| An old tab broke after an update | New markup called a script the tab had never loaded | Calls to scripts survive a missing function |
| After an update the page AI showed huge black shapes, and a lone "AI x" stood in the corner of every page | Styles and scripts had the same address in every version and no word on how long to keep them, so the browser used its old copies. Our own checks always start with an empty browser | `MapStaticAssets`: an address per version. Checked by opening the new page with the old files |
| Menu did not collapse | The layout is static, so Blazor handlers never run there | Plain script in `sidebar.js` |
| Canvas did not redraw after a step was added | Its signature left parts of the graph out | Signature covers nodes, branches and edges |
| The model saw a done suggestion as waiting | The history said only the state by name | The history says it as a sentence |
| Application of a test survived the step | Only its parent was ended | Own process group, and a start is refused when the address already answers |
| Playwright report blank | Its page is shown without storage and cookies, on purpose | Ticket in the address and a stand-in for storage |
| `Microsoft.Bcl.Cryptography` with an advisory | Comes along with another package | Pinned in the project that brings it |

## Pitfalls while writing

- Razor: quotes inside `@onchange="…"` break the file; use a method. `&nbsp;` inside a code
  block is code.
- bUnit: signed-in pages need `AddAuthorization().SetAuthorized(…)`; scripts need
  `JSInterop` loose or set up. Start loops in `OnAfterRender(firstRender)`.
- Integration tests: one database file per factory. Tests that call the own API need the
  handler of the test server.
- Migrations for PostgreSQL: set `AGENTFLOW_DB_PROVIDER=Postgres` and
  `AGENTFLOW_DB_CONNECTION`, otherwise the SQLite model is compared.
- Use `--accent-soft`, `--danger-soft` and `af-table`; `--success` and `table` do not exist.

## How we check

- **An own instance, never the live one.** API and UI with `dotnet run` on free ports, a
  throwaway SQLite file, `StubAgents:DelaySeconds` to see running states,
  `StubAgents:BlockingReviewRounds` for review loops.
- **A real browser.** Walk through at 1440 and 390 px, look for overflow, and look at the
  pictures. Tests were green while the canvas was 2 px wide, and while the talk left no room
  for the canvas of the designer.
- **Act as the user does:** small steps of a touchpad, an open question, an old tab.
- **Say what was imitated.** Imitated hosts, models and agents prove our side only.
- **Real agents only on throwaway repositories** and in the container.
- **Merge, then test again.** Two green branches can be wrong together.
- **Comparing with AgentFlow:** read its engine, not its picture. The same steps did not
  mean the same behaviour.
