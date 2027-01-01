# ADR 0041: Every saved state of a workflow is kept

Status: accepted (issue #37)

A saved change replaced the old state for good, and nobody could tell who had
changed what.

- Each save that changes something writes a **revision**: number, person, time,
  name, description, version label and YAML, in the same transaction.
- **Restoring** writes the old state as a new revision. History is never rewritten.
- A save names the revision it is based on. If there is a newer one, nothing is
  saved and the person is told, so two people cannot overwrite each other.
- The comparison is by line, after both states went through the YAML writer: the
  editor formats differently from a person, and that is no change.
- A run keeps the YAML it started with (ADR 0039) and now also its revision number.
- Moved cards are not part of it (ADR 0032).

Workflows from before have revision 0; their state becomes revision 1 with the
first change. Deleting a workflow deletes its history.
