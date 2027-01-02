namespace AgentFlowCode.IntegrationTests;

using AgentFlowCode.Application.Execution;
using System.Diagnostics;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using Microsoft.AspNetCore.Hosting;
using Shouldly;
using Xunit;

/// <summary>
/// From the ticket to the merge, as a user sets it up, at a real server started by
/// tools/test-trackers.sh (ADR 0058). Only the coding agent is a script.
/// </summary>
public sealed class RealRunTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("afc-real-run-").FullName;
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient api;

    public RealRunTests()
    {
        // The reviewer keeps what it was told, which is what this test is about.
        var agent = Path.Combine(this.root, "claude");
        File.WriteAllText(agent, """
            #!/bin/sh
            prompt=$(cat)
            case "$prompt" in
              *review-findings*) text=$(printf '%s' "$prompt" | grep -c 'to be merged into main'); git diff --stat >/dev/null
                printf '{"type":"result","is_error":false,"result":"told %s\\n```review-findings\\n{\\"findings\\": []}\\n```"}' "$text" ;;
              *) echo change > "change-$(basename "$PWD").txt"; echo '{"type":"result","is_error":false,"result":"done"}' ;;
            esac

            """);
        Assert.SkipWhen(OperatingSystem.IsWindows(), "the agent of this test is a shell script in the sandbox of Linux");
        File.SetUnixFileMode(agent, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        this.api = this.factory.WithWebHostBuilder(b => b
            .UseSetting("CodingAgents:Enabled", "true")
            .UseSetting("CodingAgents:WorktreeRoot", Path.Combine(this.root, "trees"))
            .UseSetting("CodingAgents:CloneRoot", Path.Combine(this.root, "clones"))
            .UseSetting("CodingAgents:HomeRoot", Path.Combine(this.root, "homes"))
            .UseSetting("CodingAgents:ReadOnlyPaths:0", this.root)
            .UseSetting("CodingAgents:Harnesses:claude:Command", agent)
            .UseSetting("CodingAgents:Harnesses:claude:UserId", string.Empty)).CreateClient();
    }

    public void Dispose()
    {
        this.api.Dispose();
        this.factory.Dispose();
        OwnFiles.DeleteFolder(this.root);
    }

    /// <summary>The same repository once as what it is, and once as any other git server.</summary>
    [Theory]
    [InlineData("gitea", true)]
    [InlineData("gitea", false)]
    public async Task ATicket_BecomesAReviewedChangeOnTheServer(string server, bool pullRequests)
    {
        var address = Environment.GetEnvironmentVariable($"AFC_TEST_{server.ToUpperInvariant()}");
        Assert.SkipWhen(string.IsNullOrEmpty(address), "No server; tools/test-trackers.sh starts one.");
        var secret = Environment.GetEnvironmentVariable($"AFC_TEST_{server.ToUpperInvariant()}_TOKEN")!;
        using var host = new HttpClient { BaseAddress = new Uri($"{address}/api/v1/repos/ada/web/") };
        host.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("token", secret);

        var connection = (await this.PostAsync("connections", new SaveConnectionRequest("Server", pullRequests ? "Gitea" : "Git", address, "token", null, pullRequests ? secret : $"ada:{secret}", true, null)))["id"]!.GetValue<Guid>();
        var project = await this.PostAsync("projects", new { name = "Shop", description = "" });
        var id = project["id"]!.GetValue<Guid>();
        var repository = await this.PostAsync($"projects/{id}/repositories", new SaveRepositoryRequest("web", pullRequests ? "gitea" : "git", $"{address}/ada/web", null, null, connection));
        (await this.GetAsync($"projects/{id}/repositories/{repository["id"]}/state"))["state"]!.GetValue<string>().ShouldBe("connected");
        // Other git servers check nothing, so the workflow does.
        var yaml = pullRequests ? SampleWorkflows.TicketToPullRequest
            : SampleWorkflows.TicketToPullRequest.Replace("  - kind: System\n    id: open-pull-request", "  - { kind: System, id: checks, run: checks, commands: [ls change-*.txt] }\n  - kind: System\n    id: open-pull-request");
        var workflow = (await this.PostAsync("workflows", new { name = "pr", description = "", version = "1", yaml }))["id"]!.GetValue<Guid>();
        var backlog = project["backlogs"]![0]!["id"]!.GetValue<Guid>();
        await this.PostAsync($"projects/{id}/backlogs/{backlog}/mappings", new { itemTypeName = "Story", workflowId = workflow });
        var item = await this.PostAsync($"projects/{id}/backlogs/{backlog}/items", new { title = "Cart loses items" });
        var task = (await this.PostAsync("tasks", new { projectId = id, backlogItemId = item["id"], title = "Cart loses items", description = "After an hour." }))["task"]!["id"]!.GetValue<Guid>();

        if (pullRequests)
        {
            // What a pipeline of the repository does.
            var opened = await this.RunAsync(task, r => r.CurrentNodeId == "await-checks");
            var head = (await host.GetFromJsonAsync<JsonNode>($"branches/{Uri.EscapeDataString($"agentflow/{opened.Id.ToString("N")[..12]}")}", this.token))!["commit"]!["id"]!.GetValue<string>();
            (await host.PostAsJsonAsync($"statuses/{head}", new { state = "success", context = "test" }, this.token)).EnsureSuccessStatusCode();
        }

        var waiting = await this.RunAsync(task, r => r.Questions.Any(q => q.Answer is null));
        var question = waiting.Questions.Single(q => q.Answer is null);
        var branch = $"agentflow/{waiting.Id.ToString("N")[..12]}";
        (await host.GetAsync($"branches/{Uri.EscapeDataString(branch)}", this.token)).IsSuccessStatusCode.ShouldBeTrue();
        var open = await host.GetFromJsonAsync<JsonArray>("pulls?state=open", this.token);
        open!.Count(p => p!["head"]!["ref"]!.GetValue<string>() == branch).ShouldBe(pullRequests ? 1 : 0); // Before anybody reviews.
        JsonSerializer.Serialize(waiting).ShouldContain("told 1");
        var file = $"contents/change-{waiting.Id.ToString("N")[..12]}.txt?ref=main";
        (await host.GetAsync(file, this.token)).IsSuccessStatusCode.ShouldBeFalse();

        (await this.api.PostAsJsonAsync($"/api/tasks/{task}/runs/{waiting.Id}/questions/{question.Id}/answer", new { choice = "approve" }, this.token)).EnsureSuccessStatusCode();
        await this.RunAsync(task, r => r.State == "Completed");

        (await host.GetAsync(file, this.token)).IsSuccessStatusCode.ShouldBeTrue();
        foreach (var config in Directory.EnumerateFiles(this.root, "config", SearchOption.AllDirectories))
        {
            File.ReadAllText(config).ShouldNotContain(secret);
        }
    }

    private async Task<RunDto> RunAsync(Guid task, Func<RunDto, bool> until)
    {
        for (var watch = Stopwatch.StartNew(); ; await Task.Delay(200, this.token))
        {
            var run = (await this.api.GetFromJsonAsync<RunDto>($"/api/tasks/{task}/runs/latest", this.token))!;
            if (until(run))
            {
                return run;
            }

            (run.State == "Failed" || watch.Elapsed > TimeSpan.FromSeconds(45)).ShouldBeFalse(JsonSerializer.Serialize(run));
        }
    }

    private async Task<JsonNode> GetAsync(string path) => (await this.api.GetFromJsonAsync<JsonNode>($"/api/{path}", this.token))!;

    private async Task<JsonNode> PostAsync(string path, object body)
    {
        var response = await this.api.PostAsJsonAsync($"/api/{path}", body, this.token);
        response.IsSuccessStatusCode.ShouldBeTrue($"{path}: {await response.Content.ReadAsStringAsync(this.token)}");
        return (await response.Content.ReadFromJsonAsync<JsonNode>(this.token))!;
    }
}
