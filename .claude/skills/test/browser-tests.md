# Browser tests

`tests/AgentFlowCode.E2ETests`, Playwright for .NET with Chromium. Why they exist and
why they are built this way: ADR 0054.

## How it runs

`RunningApp` starts once for all tests: the built API and web as programs of their own on
free ports, an empty SQLite file in a temporary folder, stub agents (one second per step,
the first review finds something) and a small model server that always gives the same
answer. It creates the first administrator through the page. Everything is thrown away at
the end. The first run downloads Chromium.

`BrowserTest` gives each test a browser context of its own, already signed in, and fails the
test on any error in the browser console.

## A new case

```csharp
[Fact]
public Task Item_IsAdded_FromThePanel() => this.InBrowserAsync(async page =>
{
    var (project, _, _) = await this.App.ProjectAsync();   // data of its own, over the API
    await OpenAsync(page, $"/projects/{project}");         // waits until the page reacts
    await page.GetByRole(AriaRole.Button, new() { Name = "New item" }).ClickAsync();
    await page.FillAsync("#item-title", "Show opening hours");
    await page.ClickAsync(".side button[type=submit]");
    await Expect(page.Locator(".backlog-items-block")).ToContainTextAsync("Show opening hours");
    await LooksRightAsync(page);
});
```

- **Prepare over the API, act in the browser.** Only what the test is about is clicked.
  `ProjectAsync`, `WorkflowAsync`, `RunAsync` and `PostAsync` do the rest.
- **`OpenAsync`, not `GotoAsync`.** The server sends a finished page before it reacts. A
  click in between is lost, and the test fails now and then.
- **`Expect(...)` waits, Shouldly does not.** `CountAsync`, `AllInnerTextsAsync` and
  `BoundingBoxAsync` read at once; wait with an `Expect` first.
- **`RestAsync` for what glides**: zoom, panels, the input of the chat.
- **Find things as a person does**: by role and name, else by `id`. Classes only where there
  is nothing else. Not by position in the markup.
- **`LooksRightAsync` on every new page and panel**, at 1440 and 390 wide. It finds covered
  text and a page wider than the window. A new page also goes into the list in
  `PageTests`, a new form into the one in `FormTests`.
- **Never count what all tests share**, such as all tasks: others run beside you.
- **An error you provoke** goes into `Expected`, as narrow as possible.

It cannot see whether a page is beautiful or clear. Look at new pages yourself, in light
and dark.

## When one fails

The folder `bin/Debug/net10.0/TestResults/e2e/<class>.<test>.<width>` holds `page.png`,
`log.txt` (browser errors, then API and web) and `trace.zip`, every step with pictures, for
<https://trace.playwright.dev> (it opens the file in your browser). In CI they are the
artifact `e2e-failures`. Read in this order: the message, `log.txt`, the picture. A
timeout is mostly an error further up.

## What they found on their first day

Good examples of what to test, each one missed by 650 other tests:

| Found | Cause | Held by |
|---|---|---|
| Labels hidden behind their fields | a margin that only fits one kind of form | `Forms_OpenAtTheSide...` |
| The AI page answers 500 | two workflows with one title, title used as `@key` | `Ai_ShowsTheRouting...` |
| A page breaks when two people open a backlog | reading attaches tasks, both did | `Backlog_OpenedByManyAtOnce...` |
| Tasks wider than a phone | a table that does not scroll | `EveryPage_IsReadable...` |
