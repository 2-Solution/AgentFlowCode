namespace AgentFlowCode.E2ETests;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using Microsoft.Playwright;
using Shouldly;
using Xunit;

/// <summary>
/// Opens pages the way a person does. Every test fails on an error in the browser
/// too. A failed one leaves a picture, a trace and the log in
/// <c>TestResults/e2e</c>.
/// </summary>
public abstract class BrowserTest(RunningApp app)
{
    protected RunningApp App { get; } = app;

    /// <summary>Errors a test expects, as parts of their text.</summary>
    protected List<string> Expected { get; } = [];

    protected async Task InBrowserAsync(
        Func<IPage, Task> steps, int width = 1440, int height = 900, bool signedIn = true, [CallerMemberName] string name = "")
    {
        await using var context = await this.App.Browser.NewContextAsync(new()
        {
            BaseURL = this.App.Web,
            ViewportSize = new() { Width = width, Height = height },
            StorageState = signedIn ? this.App.SignedIn : null,
            ColorScheme = ColorScheme.Dark,
        });
        context.SetDefaultTimeout(15_000);
        await context.Tracing.StartAsync(new() { Screenshots = true, Snapshots = true });
        var page = await context.NewPageAsync();
        var errors = new ConcurrentQueue<string>();
        page.PageError += (_, e) => errors.Enqueue(e);
        page.Console += (_, m) =>
        {
            if (m.Type == "error")
            {
                errors.Enqueue($"{m.Text} {m.Location}");
            }
        };
        try
        {
            await steps(page);
            errors.Where(e => !this.Expected.Any(e.Contains)).ShouldBeEmpty();
        }
        catch
        {
            var folder = Path.Combine(AppContext.BaseDirectory, "TestResults", "e2e", $"{this.GetType().Name}.{name}.{width}");
            Directory.CreateDirectory(folder);
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, "page.png") });
            await context.Tracing.StopAsync(new() { Path = Path.Combine(folder, "trace.zip") });
            await File.WriteAllLinesAsync(Path.Combine(folder, "log.txt"), [.. errors, string.Empty, .. this.App.Log.TakeLast(400)]);
            throw;
        }
    }

    /// <summary>Goes to a page of the settings; their menu takes the place of the normal one (issue #71).</summary>
    protected static async Task SettingsAsync(IPage page, string entry)
    {
        if (await page.Locator(".af-nav a[title=Configuration]:not(.active)").CountAsync() > 0)
        {
            await page.ClickAsync(".af-nav a[title=Configuration]:not(.active)");
        }

        await page.ClickAsync($".af-nav a[title={entry}]");
    }

    /// <summary>Opens a page and waits until it reacts: its connection has delivered and is quiet.</summary>
    protected static async Task OpenAsync(IPage page, string path)
    {
        var frames = 0;
        var last = Environment.TickCount64;
        void Connected(object? sender, IWebSocket socket) => socket.FrameReceived += (_, _) =>
        {
            Interlocked.Increment(ref frames);
            Interlocked.Exchange(ref last, Environment.TickCount64);
        };
        // What the page before still hears does not count.
        var hasLeft = false;
        void Left(object? sender, IFrame frame)
        {
            if (!hasLeft && frame == page.MainFrame)
            {
                hasLeft = true;
                Interlocked.Exchange(ref frames, 0);
            }
        }

        page.WebSocket += Connected;
        page.FrameNavigated += Left;
        try
        {
            (await page.GotoAsync(path)).ShouldNotBeNull().Status.ShouldBe(200, $"{path} failed");
            for (var until = Environment.TickCount64 + 15_000; frames < 2 || Environment.TickCount64 - Interlocked.Read(ref last) < 300; await Task.Delay(50))
            {
                (Environment.TickCount64 < until).ShouldBeTrue($"{path} did not come to rest.");
            }
        }
        finally
        {
            page.WebSocket -= Connected;
            page.FrameNavigated -= Left;
        }
    }

    /// <summary>Waits until a value holds still, for what glides on the screen.</summary>
    protected static async Task<double> RestAsync(Func<Task<double>> read)
    {
        var (value, same) = (await read(), 0);
        for (var left = 80; same < 4 && left > 0; left--)
        {
            await Task.Delay(50);
            var next = await read();
            (value, same) = (next, Math.Abs(next - value) < 0.0005 ? same + 1 : 0);
        }

        return value;
    }

    protected static Task<double> ZoomAsync(IPage page) => page.Locator(".diagram-html-layer").First.EvaluateAsync<double>(
        "e => new DOMMatrix(getComputedStyle(e).transform).a");

    protected static async Task<LocatorBoundingBoxResult> BoxAsync(ILocator element) => (await element.BoundingBoxAsync()).ShouldNotBeNull();

    protected static async Task DragAsync(IPage page, float fromX, float fromY, float toX, float toY)
    {
        await page.Mouse.MoveAsync(fromX, fromY);
        await page.Mouse.DownAsync();
        await page.Mouse.MoveAsync((fromX + toX) / 2, (fromY + toY) / 2, new() { Steps = 5 });
        await page.Mouse.MoveAsync(toX, toY, new() { Steps = 5 });
        await page.Mouse.UpAsync();
    }

    /// <summary>Pictures for a person who wants to look at it: SHOTS names the folder.</summary>
    protected static async Task ShotAsync(IPage page, string name)
    {
        if (Environment.GetEnvironmentVariable("SHOTS") is { Length: > 0 } folder)
        {
            await page.ScreenshotAsync(new() { Path = Path.Combine(folder, $"p-{name}.png") });
        }
    }

    /// <summary>What a picture shows at once and a component test cannot see: covered text, and a page wider than the window.</summary>
    protected static async Task LooksRightAsync(IPage page)
    {
        // What glides to its place covers others on its way.
        await page.WaitForFunctionAsync("() => document.getAnimations().every(a => a.playState !== 'running' || a.effect.getTiming().iterations === Infinity)");
        (await page.EvaluateAsync<int>("() => document.documentElement.scrollWidth - innerWidth")).ShouldBeLessThanOrEqualTo(0, "the page is wider than the window");
        (await page.EvaluateAsync<string[]>(
            """
            () => {
              const open = document.querySelector('.side'), found = [];
              for (const e of (open ?? document).querySelectorAll('label, h1, h2, h3, button, .section-label, .hint')) {
                const walk = document.createTreeWalker(e, NodeFilter.SHOW_TEXT);
                for (let t; (t = walk.nextNode());) {
                  if (!t.data.trim() || t.parentElement.closest('.af-dock, option, .diagram-html-layer')) continue;
                  const range = document.createRange(); range.selectNodeContents(t);
                  const r = range.getClientRects()[0];
                  if (!r || r.width < 2 || r.top < 0 || r.bottom > innerHeight || r.left < 0 || r.right > innerWidth) continue;
                  for (const part of [.25, .75]) {
                    const x = r.left + Math.min(r.width / 2, 20), y = r.top + r.height * part, top = document.elementFromPoint(x, y);
                    // Scrolled out of a list with a scroll bar of its own.
                    let isCut = false;
                    for (let box = e; box && box !== document.body; box = box.parentElement) {
                      const b = box.getBoundingClientRect();
                      isCut ||= getComputedStyle(box).overflowY !== 'visible' && (y < b.top || y > b.bottom);
                    }
                    if (isCut) continue;
                    // The input stays in view while the rest scrolls beneath it.
                    if (top?.closest('.talk-compose') && !e.closest('.talk-compose') && scrollY + innerHeight < document.documentElement.scrollHeight - 1) continue;
                    // The same for the bar at the top of a phone, once the page is scrolled.
                    if (top?.closest('.af-mobilebar') && scrollY > 0) continue;
                    if (top && !top.contains(t) && !e.contains(top)) { found.push(`${t.data.trim()} is covered by ${top.tagName} ${top.className}`); break; }
                  }
                }
              }
              return found;
            }
            """)).ShouldBeEmpty();
    }
}
