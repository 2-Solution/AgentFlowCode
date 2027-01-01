---
name: adr
description: Record an architecture decision as a MADR ADR in docs/adr/. Use whenever a decision shapes the codebase (framework choice, format, persistence, UI approach, adopted rules).
---

# Write an ADR

1. Pick the next free number; the file name is
   `docs/adr/NNNN-short-title.md` (kebab-case, English).
2. Use the MADR skeleton below. Status is `Accepted`, date is today.
3. Record what was ACTUALLY done (packages with versions, real file paths,
   real pitfalls hit) — not what was planned. If reality differs from an
   earlier plan, the ADR documents the reality.
4. Cross-reference other ADRs by number instead of repeating them.
5. Add one row to the table in `docs/adr/README.md`.
6. No origin-story references ("as requested by…", "the coordinator said…");
   the record must stand alone.

Skeleton:

```markdown
# NNNN — Title

- Status: Accepted
- Date: YYYY-MM-DD

## Context

## Decision Drivers

## Decision

## Consequences

## Alternatives considered
```

Existing records show the expected depth: `docs/adr/0002-declarative-yaml-format.md`
records the loader decision including the spike result and the rejected
alternative with its reason.
