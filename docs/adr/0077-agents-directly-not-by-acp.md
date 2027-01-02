# 0077 The agents are started directly, not by the Agent Client Protocol

Status: accepted
Date: 2027-01-02
Extends: 0034, 0049, 0053, 0067 (issue #50)

## Context

The Agent Client Protocol (ACP) connects editors with coding agents: JSON-RPC over the input and output
of a program. One connection for all five agents would replace five, and a person could see live what an
agent does. The condition was that nothing is lost. Looked at in January 2027 in the documentation of
the protocol, of the adapters and of the programs.

## What a step needs, and what the protocol gives

| Needed | Protocol |
|---|---|
| Only the tools of the step | Asking first is up to the agent ("MAY"), so it is no limit. Tools are limited, if at all, by options of each program |
| Settings a repository cannot change | Not part of it |
| An answer in a given structure | No such field in what we read: a turn is text blocks and a reason why it stopped |
| Choice of the model | Each agent names options of its own; nothing says that the model is among them |
| Sign-in | Each agent its own way, mostly in a terminal before |
| Ending, and going on later | Ending is well defined (`session/cancel`). `session/load` and `session/resume` are optional. We do not need them: a step starts anew with its hand-over (ADR 0039) |

## Decision per program

| Program | How it speaks ACP | Decision |
|---|---|---|
| Claude Code | Adapter of the ACP organisation, over the Agent SDK. It applies the settings in the repository; no way to limit tools is described | **Direct.** `--tools` and locked settings would be lost |
| Codex | Adapter of the ACP organisation, over the app server. Sandbox and sign-in can be set | **Direct.** Nearest to a change, but it is one more program between us and the sandbox, for no gain in a step nobody watches |
| Copilot CLI | Built in, public preview. Tools are limited when it starts | **Direct.** A preview that may change is no base for the limits of a step |
| Gemini CLI | Built in. Choosing the model is marked unstable; files go through the client | **Direct.** Its documentation also says that Antigravity CLI has replaced it since June 2026 |
| OpenCode | Built in | **Direct.** Our settings of ADR 0049 already limit it, and the protocol adds none |

- Tools of a step go to all five over MCP (ADR 0067), which is where they do have one interface.
- `IAgentProcesses` and `HarnessCommand` stay the only places that know the programs, so a program can
  change to ACP alone, without the others.

## When to look again

- The protocol gets a structured answer and a binding list of tools, or
- a person should talk with an agent while it works. Then ACP is the way for that conversation, beside the
  steps.

## Consequences

- Five connections stay to be maintained. `tools/` and the tests name what each has to keep.
- For Gemini CLI its successor has to be looked at; until then it stays as it is.
