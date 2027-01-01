# 0061 - Branches, pull requests, tickets and runs are shown where the work is, as they change

Status: accepted, 2027-01-01. Issues #74, #75, #76, #77, #78, #80.

## Context

Much of the work is done by runs, so what a page shows changes without the person at it. Branches and pull
requests were not shown at all, connecting a repository stood among the daily work, the backlog squeezed
everything about a ticket into one line, and the list of runs held tasks that never ran.

## Decision

**Work and setup.** Repositories and backlogs are connected in the settings. The pages of the work area show
what is in them: branches, pull requests, tickets, runs.

**Branches** are read from the bare copy the runs start from (ADR 0058), with plain git, so every host works
the same and no API limit counts. A fetch happens at most every 15 seconds however many pages are open, and
goes on when the page that asked is closed. A branch of a run that is not pushed is read from the copy of that
run and marked as such.

**Pull requests** come from the API of the code host, as that is the only place that has them. All pages share
one answer for 30 seconds. Checks, reviews and conflicts cost calls for each one; they are read for the first
30 open ones and again only when one changed or its checks still run. Plain git servers have none.

**Tickets** keep the parent and the links of their tracker. Links also come from descriptions that name another
ticket of the same backlog, and are seen from both sides. A ticket has a page of its own; its text is edited
here only for own backlogs, otherwise in the tracker. On the board a ticket whose run has started stands in
progress, whatever its state says, so a workflow need not write to the tracker for that.

**Runs** are listed as runs: several of one task are several lines, a task without one is not there.

**Live.** A page reads again every 3 to 5 seconds and asks only our API; trackers and code hosts are asked at
their own slower pace. The page renders as always, and a small script compares before and after
(`LiveArea`, `live.js`): what moved glides, what is new or gone fades, and what changed by itself lights up.
What the person at the page does glides without lighting up. Reduced motion is respected.

**Long lists** show 50 lines and load more while one scrolls, or with the button at the end (`MoreRows`). One way
for all lists.

**Every page** has a header (title, help, account, sign out) and below it a bar with what can be done there
(`PageHead`).

## Alternatives

- Push through SignalR for each project: the trackers, code hosts and git servers do not push to us, so polling
  stays anyway; a second way for a part of it is not worth it. Runs keep theirs.
- Paging: a page number means nothing in a list that changes, and the place is lost when one comes back.
- Webhooks of the code hosts: faster, but need an address reachable from outside. Possible later; the desk that
  holds the answers is the place for it.

## Consequences

- The database gains the parent and the links of a ticket, nothing else.
- A change at the code host is seen up to 45 seconds later.
- The first look at a large repository waits for its first copy; the page says so.
