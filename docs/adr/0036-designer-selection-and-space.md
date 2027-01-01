# ADR 0036: Workflow designer: selection, standard zoom and use of the window

Status: accepted (issues #31, #32, #33)

## Decisions

- **Selection belongs to our canvas, not to the library.** Z.Blazor.Diagrams
  clears its selection on every press on the ground, also for panning.
  `FlowCanvasHost` therefore holds the list of chosen steps and applies it
  after each press. Ctrl or Shift and click adds or removes a step; a frame
  drawn with Shift, or with the tool "Select area", takes all steps it touches.
  Chosen steps move together. The step picked last is the one in the form.
- **The standard zoom is a constant (0.9).** The designer opens with it
  whether or not the whole workflow is visible. "Show all" (0) and "Zoom to
  selection" (Z) are deliberate actions. The run view keeps its camera, which
  follows the active step (ADR 0030).
- **Plus and minus zoom by 1.4** instead of 1.2 (ADR 0028), in every view.
- **The designer uses the window.** One bar on top; below it the canvas and, in
  a panel, the form of the chosen step. Only panels scroll. Lists grow to
  1600 px, running text stays at 90 characters. Below 1100 px all stacks.
- **No preview button.** The YAML tab shows what canvas and forms hold, saved or
  not. Typed YAML has to be saved before the other tabs open, since they would
  show the old state.
- **The menu runs in the browser.** The layout is rendered statically and only
  pages are interactive, so Blazor handlers in it never ran: the collapse button
  and the mobile menu were dead. `wwwroot/js/sidebar.js` handles them, before
  the first paint and without a connection.
