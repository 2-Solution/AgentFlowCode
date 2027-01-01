# ADR 0042: A workflow is a graph, written as a list

Status: accepted (issues #35, #39); changes ADR 0002 ("the order of the list is the flow")

A small fix could not skip the plan, and a forward connection could not be removed,
because the order of the list was the flow.

- The list stays. A step may name what follows: `next: <step>` or `next: end`. Without
  it the next step of the list follows, so existing workflows do not change.
- `kind: Decision` has `cases` (`when`, `is`, `to`) and `else`. It looks at facts:
  type, label, last answer, findings, changed files, changed lines. No agent decides.
- `onFailure` may lead forward. `onGiveUp` is taken when the rounds are used up. An
  agent step may have `onFailure` and `timeoutMinutes`.
- Connections lead **down** the list; only loops that count their rounds lead back.
  So every run ends. The designer sorts the list when a new connection needs it.
- A step nothing leads to is an error when saving, not while editing.
- `agent.instructions` replaces the duties of the role: an agent of one's own.

Designer: a click chooses a connection, Delete removes it and says what is no longer
reached. Removing a step leads its predecessors to its successor. Undo takes back
any change, also those in the form.

The choice of a decision and a failure the workflow went on from are in the journal
(ADR 0039), so a resumed run takes the same way.

An approval before the implementer adds to the plan; a later one no longer
replaces it.
