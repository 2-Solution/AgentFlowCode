# ADR 0037: One catalog of step types for the designer

Status: accepted (issue #34)

`StepCatalog` names the types of steps, what each does and which types can
sensibly follow it. The palette, the icons (`StepIcon`), the suggestions at the
chosen step and the hints about an unusual order all come from there. A new
type needs an entry, an icon and its default settings.

- **Advice, not a rule.** A workflow is free in its order; the parser refuses
  only what cannot run. The designer points out an unusual order.
- **Suggestions are valid.** A test walks every path of suggestions five steps
  deep and parses the result. Types that also fit the step behind come first.
- **The type follows from role and system operation**, not from a field of its
  own, so the YAML stays as it is. An architect without a question whose id is
  not `architect...` is the final verification.
- New steps get the key of their type as id (`checks`, `implementer-2`), the
  harness of the other steps, and a loop back to the nearest fitting step.
- Steps inside a parallel block are still edited as YAML.
