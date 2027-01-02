namespace AgentFlowCode.IntegrationTests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Execution;
using Microsoft.AspNetCore.Hosting;
using Shouldly;
using Xunit;

/// <summary>Work that comes again and again, over the real API with real repositories (issue #69, ADR 0068).</summary>
public sealed class RecurringTests : IDisposable
{
    private const string Check = "kind: Step\nid: look\ntitle: Look\nresults: [{ name: work, type: yesNo }]\nscript: |\n  cat todo.txt\n  if [ -s todo.txt ]; then echo work=true >> \"$STEP_RESULTS\"; else echo work=false >> \"$STEP_RESULTS\"; fi";
    private const string Workflow = """
        kind: Workflow
        id: do
        title: Do
        trigger: { kind: OnTaskCreated }
        actions:
          - kind: InvokeAgent
            id: work
            agent: { name: implementer, role: implementer, harness: stub }
            question: { prompt: Is it fine?, choices: [yes, no], default: yes, mode: ask }
        """;

    private readonly string root = Directory.CreateTempSubdirectory("afc-recurring-").FullName;
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient api;

    public RecurringTests() => this.api = this.factory.WithWebHostBuilder(b => b
        .UseSetting("CodingAgents:Enabled", "true")
        .UseSetting("CodingAgents:WorktreeRoot", Path.Combine(this.root, "trees"))
        .UseSetting("CodingAgents:CloneRoot", Path.Combine(this.root, "clones"))
        .UseSetting("CodingAgents:HomeRoot", Path.Combine(this.root, "homes"))
        .UseSetting("Filesystem:Root", this.root)
        .UseSetting("Processes:Seconds", "1")).CreateClient();

    public void Dispose()
    {
        this.api.Dispose();
        this.factory.Dispose();
        OwnFiles.DeleteFolder(this.root);
    }

    [Fact]
    public async Task EachRepositoryWithWork_GetsATicketWithARun_AndNeverTwoAtOnce()
    {
        var (busy, idle) = (this.Repository("busy", "old package\n"), this.Repository("idle", string.Empty));
        var project = await this.PostAsync<ProjectDetailDto>("/api/projects", new CreateProjectRequest("P", string.Empty, null, null));
        var first = await this.PostAsync<ProjectRepositoryDto>($"/api/projects/{project.Id}/repositories", new SaveRepositoryRequest("busy", "localGit", busy, "main", null));
        var second = await this.PostAsync<ProjectRepositoryDto>($"/api/projects/{project.Id}/repositories", new SaveRepositoryRequest("idle", "localGit", idle, "main", null));
        var backlog = await this.PostAsync<ProjectBacklogDto>($"/api/projects/{project.Id}/backlogs", new SaveBacklogRequest("b", "local", null, null, null, []));
        var workflow = await this.PostAsync<WorkflowSummaryDto>("/api/workflows", new { name = "do", description = "", version = "1", yaml = Workflow });
        (await this.api.PutAsJsonAsync("/api/step-types/look", new { yaml = Check, projectId = (Guid?)null, basedOn = 0 }, this.token)).EnsureSuccessStatusCode();
        var path = $"/api/projects/{project.Id}/recurring";
        var request = new SaveRecurringRequest("Packages", "Update them.", backlog.Id, workflow.Id, [], "schedule", "0 5 * * 1", "Europe/Berlin", "look", null);

        (await this.api.PostAsJsonAsync(path, request with { Cron = "nonsense" }, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await this.api.PostAsJsonAsync(path, request with { On = "cycle.started" }, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // No process, no cycles.
        (await this.api.PostAsJsonAsync(path, request with { CheckStep = "check-upstream" }, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // Its address is missing.
        var work = await this.PostAsync<RecurringDto>(path, request);
        work.Next.ShouldNotBeNull();
        await this.PostAsync<RecurringDto>($"{path}/{work.Id}/now", new { });

        var turns = await this.WaitAsync(path, t => t.Count == 2 && t.All(x => !x.IsDue && !x.Note.Contains("running")));
        turns.Single(t => t.RepositoryId == second.Id).ShouldSatisfyAllConditions(t => t.Note.ShouldBe("Nothing to do."), t => t.ItemId.ShouldBeNull());
        turns.Single(t => t.RepositoryId == first.Id).ItemId.ShouldNotBeNull();
        var items = (await this.api.GetFromJsonAsync<List<BacklogItemDto>>($"/api/projects/{project.Id}/backlogs/{backlog.Id}/items/kept", this.token))!;
        var ticket = items.ShouldHaveSingleItem();
        ticket.Title.ShouldBe("Packages: busy");
        ticket.Description!.ShouldContain("old package");
        ticket.TaskId.ShouldNotBeNull();

        // Its run waits for a person, so the next one waits for it.
        await this.PostAsync<RecurringDto>($"{path}/{work.Id}/now", new { });
        turns = await this.WaitAsync(path, t => t.Any(x => x.Note.StartsWith("Waits until", StringComparison.Ordinal)) && t.Single(x => x.RepositoryId == second.Id).Note == "Nothing to do.");
        turns.Single(t => t.RepositoryId == first.Id).IsDue.ShouldBeTrue();

        (await this.api.PutAsJsonAsync($"/api/projects/{project.Id}/backlogs/{backlog.Id}/items/{ticket.Id}/state", new SetItemStateRequest("Done"), this.token)).EnsureSuccessStatusCode();
        turns = await this.WaitAsync(path, t => t.Single(x => x.RepositoryId == first.Id) is { IsDue: false, ItemId: { } id } && id != ticket.Id);
        (await this.api.DeleteAsync($"{path}/{work.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    private string Repository(string name, string todo)
    {
        var path = Path.Combine(this.root, name);
        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, "todo.txt"), todo);
        foreach (var arguments in new[] { "init -q -b main", "add .", "-c user.name=t -c user.email=t@example.org commit -q -m first" })
        {
            using var git = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = path })!;
            git.WaitForExit();
            git.ExitCode.ShouldBe(0);
        }

        return path;
    }

    private async Task<IReadOnlyList<RecurringTurnDto>> WaitAsync(string path, Func<IReadOnlyList<RecurringTurnDto>, bool> until)
    {
        IReadOnlyList<RecurringTurnDto> turns = [];
        for (var i = 0; i < 300; i++)
        {
            turns = (await this.api.GetFromJsonAsync<RecurringResponse>(path, this.token))!.Work.Single().Turns;
            if (until(turns))
            {
                return turns;
            }

            await Task.Delay(100, this.token);
        }

        throw new TimeoutException(string.Join("; ", turns));
    }

    private async Task<T> PostAsync<T>(string path, object body)
    {
        var response = await this.api.PostAsJsonAsync(path, body, this.token);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(this.token));
        return (await response.Content.ReadFromJsonAsync<T>(this.token))!;
    }
}
