# 0066 Step types of one's own

Status: accepted
Date: 2027-01-02
Extends: 0035, 0037, 0060 (issue #90)

## Context

The steps of a workflow were a fixed set. A team that wants to write a changelog, call a tool of its
own or let a model rate something had to squeeze that into the commands of a check or into the
prompt of an agent, without fields, without results, and without a name in the designer.

## Decision

- **A step type is one YAML file** (`kind: Step`): what is stored, compared, exported and imported.

  ```yaml
  kind: Step
  id: changelog
  title: Write the changelog
  inputs:  [{ name: since, default: v1.0 }]
  results: [{ name: entries, type: number }]
  changesFiles: true
  script: |
    ./tools/changelog "$INPUT_SINCE" > CHANGES.md
    echo "entries=$(wc -l < CHANGES.md)" >> "$STEP_RESULTS"
  ```

- **Three forms.** A `script`; a script whose output a model is asked about (`ask`, and `after` for a
  script that gets the answer); or `duties` an agent does. Scripts are what the system does, duties
  are what an agent does, and the designer marks them like any other step (issue #89).
- **Values are data.** Inputs reach a script as variables (`INPUT_SINCE`), results come back through
  a file or as the JSON a model was asked for, and are checked against their type. Nothing is put
  into the text of a script. Later steps use `${changelog.entries}`; a decision looks at
  `when: result, is: changelog.entries=3`.
- **A workflow names a version**: `uses: changelog@3`. Versions never change, so a saved workflow
  and its runs stay as they were; the designer offers the newer one. Saving a workflow checks that
  the types are there, are for its project, and fit the values.
- **A right of its own.** A type runs programs on the runners. Administrators and people with
  "may make step types" change and try them; everybody uses them. A program over MCP cannot.
- **It runs where agents run**: in the worktree, on a runner, in the same sandbox with the same
  network rules, with a time limit. Labels (`needs`) choose the runner.
- **Keys are names of variables of the runner that begin with `STEP_`.** The runner, not the
  control, refuses other names, and takes the values out of what the script prints.
- **Try it** runs a type, saved or not, in a copy of a repository that is removed afterwards.
- **Icons** are a name of the set, or only the path data of an SVG: nothing in it can run or load.

## Consequences

- The network cannot be limited for a single type; the allow list of the runner decides.
- A script that is given a key can send it somewhere or write it into a result. Who may make types
  is trusted with the keys of the runners.
- `changesFiles: false` does not undo changes; they are left for the next step that commits.
- A type that a workflow uses cannot be deleted, and not be narrowed to another project.
- A trial ends after 80 seconds, because a person waits for it.
