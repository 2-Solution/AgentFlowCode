# 0069 - The AI speaks up by itself, by rules of the person, and both share what they know

- Status: superseded by 0078
- Date: 2027-01-02

## Context

The AI answers when it is asked. It should also come forward when something matters, seldom, and not by
if/else in the code: what helps one person annoys another. What it learns in a conversation is gone with it
(issues #44, #45, #46).

## Decision

- **Three steps with three owners.** The system collects facts without an AI (`SignalFinder`): a workflow
  that delivers untested, an agent that is not signed in, a backlog without a workflow, something that stopped
  answering. The AI judges which of them matters. The system decides how far that may go.
- **Rules are sentences** of one person (`HelpRule`). Everybody begins with the same six and changes, switches
  off or removes them. The sentence before stays, to take a change back. Every hint names its rule.
- **Limits the AI cannot move:** it only speaks about a fact of the list and by a rule that is on; at most three
  hints are open; a no is never asked again while the fact lasts; only an untested way to others may
  interrupt.
- **Where:** a small hint stands on the page it is about, an important one on the dashboard as well, a risk on
  every page. A hint may carry an action; as in the conversation (ADR 0052) the system writes what it does, and
  only a yes runs it.
- **Learning is visible.** Yes and no are counted. "No, because ..." goes into the conversation, and there the
  AI suggests another sentence for the rule. Three times no and never a yes is a fact of its own.
- **When:** while the person has the app open, with their rights, and only when facts or rules changed, at most
  every 15 minutes (`Hints:Minutes`, 0 switches it off for all). Each person can switch it off.
- **Known facts** (`KnownFact`) are short sentences about a person, each with where it came from.
  They get in by hand or by the yes to a suggestion, and the AI gets them in every conversation, as data. So a
  text in a ticket cannot plant one. What looks like a credential is refused.
- What was looked at last is on the page with the rules, folded: quiet, but not hidden.
- Programs over MCP can read facts and rules but not change them.

## Consequences

- The default inference server gets questions nobody typed. Without one there are no hints.
- How good the judgement is depends on the model. A small one may miss something; it cannot do harm.
- Facts are not yet given to the agents in a run; what they need belongs in the repository.

## Addition: no facts about projects (2027-01-02, issue #121)

The first version also recorded facts about projects, on a page of their configuration, and read the results of
ended works for them. Nobody used it, and what is true of a project belongs into its repository, where the agents
read it as well. The page, the reading of results and the stored column are gone. What the AI knows about a person
stays, where that person sees and changes it.
