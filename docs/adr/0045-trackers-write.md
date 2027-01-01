# ADR 0045: Reading and writing trackers, and who may change a backlog

Status: accepted (issue #27)

GitHub, GitLab, Jira and Azure DevOps are read and, if the backlog says so
(`WritesBack`), written: state, comment, labels and, where the tracker has one,
the order. GitHub has no order for issues, so only labels (`wave-N`, `by-person`,
`by-agents`) show the plan there. Writing needs a token that may write; its
environment variable is named in the backlog, never its value.

**Only the system writes.** An agent gets no token and no address of a tracker. It
proposes; the system acts within one table (`BacklogRules`): a triage and the step
that applies its plan may change order, wave, dependencies, labels, worker and
workflow; the step "update ticket" may change state and comment; every other step
type may change nothing. A step reaches only the items its run was started for. A
step type that is missing from the table may do nothing.

Comments of a ticket are not read. Anyone may write one in a public repository, and
its text would reach an agent as an instruction.

Every change, also a refused or failed one, is recorded with the item, before, after
and the step or person ("What changed" in the project).

The account behind the Copilot sign-in should have no right to change issues of the
repository: its own tools are outside these rules.

An item that is missing from a complete list of the tracker is closed here. After an
incomplete list nothing is closed.
