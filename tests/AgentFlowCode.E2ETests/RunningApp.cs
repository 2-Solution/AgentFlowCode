using AgentFlowCode.E2ETests;
using Xunit;

[assembly: AssemblyFixture(typeof(RunningApp))]

namespace AgentFlowCode.E2ETests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;

/// <summary>
/// The whole product for the tests: API and web as programs of their own on free
/// ports, a throwaway SQLite file, stub agents, a model that always answers the
/// same, and one browser. Nothing of the machine is used or changed.
/// </summary>
public sealed partial class RunningApp : IAsyncLifetime
{
    public const string Admin = "ada";
    public const string Password = "a long first password";
    /// <summary>The test model answers this by showing the resources.</summary>
    public const string ShowWish = "Show me the resources";
    public const string ModelAnswer = "The reviewer reads the change and names its findings.";

    private readonly string directory = Directory.CreateTempSubdirectory("agentflow-e2e-").FullName;
    private readonly List<Process> processes = [];
    private readonly ConcurrentQueue<string> log = new();
    private readonly TaskCompletionSource<string> setupCode = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private WebApplication? model;
    private IPlaywright? playwright;

    public string Web { get; } = $"http://127.0.0.1:{FreePort()}";

    public IBrowser Browser { get; private set; } = null!;

    /// <summary>The API, signed in as the administrator.</summary>
    public HttpClient Api { get; } = new() { BaseAddress = new Uri($"http://127.0.0.1:{FreePort()}/api/") };

    /// <summary>Cookies of the signed-in administrator.</summary>
    public string SignedIn { get; private set; } = null!;

    /// <summary>What API and web wrote, for a test that failed.</summary>
    public IEnumerable<string> Log => this.log;

    public async ValueTask InitializeAsync()
    {
        var browserInstalled = Task.Run(() => Program.Main(["install", "chromium", "--only-shell"]));
        var modelAddress = await this.StartModelAsync();
        var api = this.Api.BaseAddress!.GetLeftPart(UriPartial.Authority);
        Directory.CreateDirectory(Path.Combine(this.directory, "repos", "shop"));
        this.Start("AgentFlowCode.Api", new()
        {
            ["ASPNETCORE_URLS"] = api,
            ["ConnectionStrings__Sqlite"] = $"Data Source={Path.Combine(this.directory, "e2e.db")}",
            ["Filesystem__Root"] = Path.Combine(this.directory, "repos"),
            ["StubAgents__DelaySeconds"] = "1",
            ["StubAgents__BlockingReviewRounds"] = "1",
            ["Hints__Minutes"] = "0.02",
        });
        this.Start("AgentFlowCode.Web", new()
        {
            ["ASPNETCORE_URLS"] = this.Web,
            ["Api__BaseUrl"] = api,
            ["DataProtection__Path"] = Path.Combine(this.directory, "keys"),
        });

        var code = await this.setupCode.Task.WaitAsync(TimeSpan.FromSeconds(60));
        await this.AnswersAsync($"{this.Web}/sign-in");
        if (await browserInstalled != 0)
        {
            throw new InvalidOperationException("The browser could not be installed.");
        }

        Assertions.SetDefaultExpectTimeout(15_000);
        this.playwright = await Playwright.CreateAsync();
        this.Browser = await this.playwright.Chromium.LaunchAsync();

        // The very first visit: whoever holds the code becomes the administrator.
        await using var context = await this.Browser.NewContextAsync(new() { BaseURL = this.Web });
        var page = await context.NewPageAsync();
        await page.GotoAsync("/projects");
        await page.FillAsync("#code", code);
        await page.FillAsync("#display", "Ada Admin");
        await page.FillAsync("#user", Admin);
        await page.FillAsync("#password", Password);
        await page.ClickAsync("button[type=submit]");
        await page.WaitForSelectorAsync(".af-user-name");
        this.SignedIn = await context.StorageStateAsync();

        var session = await this.PostAsync("auth/sign-in", new { userName = Admin, password = Password });
        this.Api.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.GetProperty("token").GetString());
        await this.PostAsync("inference-systems", new
        {
            name = "Test model", type = "openai-compatible", baseUrl = modelAddress, defaultModel = "test", models = new[] { "test" }, isDefault = true,
        });
    }

    /// <summary>A repository with one commit on the server itself; returns its location.</summary>
    public string GitRepository(string branch)
    {
        var name = Unique("repo").Replace(' ', '-');
        var place = Path.Combine(this.directory, "repos", name);
        Directory.CreateDirectory(place);
        foreach (var arguments in new[] { $"init -q -b {branch}", "-c user.name=t -c user.email=t@example.invalid commit -q --allow-empty -m start" })
        {
            using var git = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = place })!;
            git.WaitForExit();
            if (git.ExitCode != 0)
            {
                throw new InvalidOperationException($"git {arguments} failed.");
            }
        }

        return name;
    }

    public async Task<JsonElement> PostAsync(string path, object body) => await ReadAsync(await this.Api.PostAsJsonAsync(path, body));

    public async Task<JsonElement> GetAsync(string path) => await ReadAsync(await this.Api.GetAsync(path));

    /// <summary>A workflow of its own, so that no test sees the changes of another.</summary>
    public async Task<string> WorkflowAsync()
    {
        var all = await this.GetAsync("workflows");
        var id = all.EnumerateArray().First(w => w.GetProperty("name").GetString() == "AgentFlow default workflow").GetProperty("id").GetString();
        var yaml = (await this.GetAsync($"workflows/{id}")).GetProperty("yaml").GetString();
        return (await this.PostAsync("workflows", new { name = Unique("Flow"), description = "For a test", version = "1.0", yaml })).GetProperty("id").GetString()!;
    }

    public async Task<(string Id, string Name, string Backlog)> ProjectAsync()
    {
        var name = Unique("Shop");
        var project = await this.PostAsync("projects", new { name, description = "For a test" });
        return (project.GetProperty("id").GetString()!, name, project.GetProperty("backlogs")[0].GetProperty("id").GetString()!);
    }

    /// <summary>Starts a run of the default workflow.</summary>
    public async Task<(string Task, string Workflow)> RunAsync()
    {
        var workflow = await this.WorkflowAsync();
        var (project, _, backlog) = await this.ProjectAsync();
        await this.PostAsync($"projects/{project}/backlogs/{backlog}/mappings", new { itemTypeName = "Story", workflowId = workflow });
        var item = await this.PostAsync($"projects/{project}/backlogs/{backlog}/items", new { title = "Cart loses items" });
        var created = await this.PostAsync("tasks", new
        {
            projectId = project, backlogItemId = item.GetProperty("id").GetString(), title = "Cart loses items", description = "After an hour the cart is empty.",
        });
        return (created.GetProperty("task").GetProperty("id").GetString()!, workflow);
    }

    public static string Unique(string name) => $"{name} {Guid.NewGuid().ToString("N")[..8]}";

    public async ValueTask DisposeAsync()
    {
        if (this.Browser is not null)
        {
            await this.Browser.DisposeAsync();
        }

        this.playwright?.Dispose();
        foreach (var process in this.processes)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            process.Dispose();
        }

        if (this.model is not null)
        {
            await this.model.DisposeAsync();
        }

        this.Api.Dispose();
        foreach (var file in new DirectoryInfo(this.directory).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.IsReadOnly))
        {
            file.IsReadOnly = false; // Git marks its objects so, and Windows would keep them.
        }

        Directory.Delete(this.directory, recursive: true);
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        return response.IsSuccessStatusCode
            ? JsonSerializer.Deserialize<JsonElement>(text.Length == 0 ? "null" : text)
            : throw new HttpRequestException($"{response.RequestMessage?.RequestUri} answered {(int)response.StatusCode}: {text}");
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    [GeneratedRegex("setup code: \"?([0-9A-F]{16})")]
    private static partial Regex SetupCode();

    private void Start(string project, Dictionary<string, string> settings)
    {
        // tests/<this>/bin/<configuration>/<framework>
        var own = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar));
        var root = own.Parent!.Parent!.Parent!.Parent!.Parent!.FullName;
        var source = Path.Combine(root, "src", project);
        var start = new ProcessStartInfo("dotnet", [Path.Combine(source, "bin", own.Parent.Name, own.Name, $"{project}.dll")])
        {
            WorkingDirectory = source, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        start.Environment["ASPNETCORE_ENVIRONMENT"] = "Development";
        foreach (var (name, value) in settings)
        {
            start.Environment[name] = value;
        }

        var process = Process.Start(start)!;
        this.processes.Add(process);
        process.OutputDataReceived += (_, e) => this.Keep(project, e.Data);
        process.ErrorDataReceived += (_, e) => this.Keep(project, e.Data);
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
    }

    private void Keep(string project, string? line)
    {
        if (line is null)
        {
            return;
        }

        this.log.Enqueue($"{project[14..]}: {line}");
        if (SetupCode().Match(line) is { Success: true } match)
        {
            this.setupCode.TrySetResult(match.Groups[1].Value);
        }
    }

    private async Task AnswersAsync(string address)
    {
        using var client = new HttpClient();
        for (var left = 120; ; left--)
        {
            try
            {
                (await client.GetAsync(address)).EnsureSuccessStatusCode();
                return;
            }
            catch (HttpRequestException e) when (left > 0)
            {
                _ = e;
                await Task.Delay(500);
            }
            catch (HttpRequestException)
            {
                throw new InvalidOperationException($"{address} does not answer.\n{string.Join('\n', this.log.TakeLast(40))}");
            }
        }
    }

    private async Task<string> StartModelAsync()
    {
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        this.model = builder.Build();
        this.model.MapGet("/v1/models", () => Results.Json(new { data = new[] { new { id = "test" } } }));
        this.model.MapPost("/v1/chat/completions", (JsonElement request) => this.HintOf(request) ?? Results.Json(new
        {
            id = "1", @object = "chat.completion", created = 1, model = "test",
            choices = new object[] { request.GetProperty("messages").EnumerateArray().Last() is var last && last.GetProperty("role").GetString() == "user" && last.GetRawText().Contains(ShowWish)
                ? new { index = 0, message = new { role = "assistant", content = (string?)null, tool_calls = new[] { new { id = "call1", type = "function", function = new { name = "show", arguments = """{"kind":"resources"}""" } } } }, finish_reason = "tool_calls" }
                : new { index = 0, message = new { role = "assistant", content = ModelAnswer }, finish_reason = "stop" } },
            usage = new { prompt_tokens = 1, completion_tokens = 1, total_tokens = 2 },
        }));
        await this.model.StartAsync();
        return $"{this.model.Urls.First()}/v1";
    }

    /// <summary>A project whose backlog without a workflow the test model says something about by itself.</summary>
    public string? HintAbout { get; set; }

    private IResult? HintOf(JsonElement request)
    {
        var messages = request.GetProperty("messages").EnumerateArray().Select(m => m.TryGetProperty("content", out var content) ? content.ToString() : string.Empty).ToList();
        if (this.HintAbout is not { } project || messages.Count != 2 || !messages[0].Contains("Nobody asked you", StringComparison.Ordinal)
            || System.Text.RegularExpressions.Regex.Match(messages[1], @$"\[(no-workflow:\S+)\][^\n]*{System.Text.RegularExpressions.Regex.Escape(project)}") is not { Success: true } fact)
        {
            return null;
        }

        var arguments = JsonSerializer.Serialize(new { fact = fact.Groups[1].Value, rule = 2, weight = "Important", text = $"Tickets of {project} start no work: no workflow is chosen." });
        return Results.Json(new
        {
            id = "1", @object = "chat.completion", created = 1, model = "test",
            choices = new[] { new { index = 0, message = new { role = "assistant", content = (string?)null, tool_calls = new[] { new { id = "call1", type = "function", function = new { name = "hint", arguments } } } }, finish_reason = "tool_calls" } },
            usage = new { prompt_tokens = 1, completion_tokens = 1, total_tokens = 2 },
        });
    }
}
