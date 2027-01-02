namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using Microsoft.AspNetCore.Hosting;
using Shouldly;
using Xunit;

/// <summary>Tickets on their way through a process, with real runs (issue #54, ADR 0068).</summary>
public sealed class ProcessRunTests : IDisposable
{
    private const string Workflow = """
        kind: Workflow
        id: build
        title: Build
        trigger: { kind: OnTaskCreated }
        actions:
          - { kind: InvokeAgent, id: work, agent: { name: implementer, role: implementer, harness: stub } }
          - { kind: System, id: close, run: updateTicket, state: done }
        """;

    private const string Process = """
        kind: Process
        id: p
        title: Our way
        states:
          - { id: ready, title: Ready, is: open }
          - { id: build, title: Build, is: inProgress, limit: 1, by: workflow, then: review }
          - { id: review, title: Review, is: inProgress, limit: 1, by: person }
          - { id: done, title: Done, is: done }
        moves:
          - { from: ready, to: build, rules: [described, dependencies-done], auto: true }
          - { from: review, to: done, rules: [approved, run-succeeded] }
        """;

    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient api;

    public ProcessRunTests() => this.api = this.factory.WithWebHostBuilder(b => b.UseSetting("Processes:Seconds", "1")).CreateClient();

    public void Dispose()
    {
        this.api.Dispose();
        this.factory.Dispose();
    }

    [Fact]
    public async Task Tickets_GoTheirWay_WithinTheLimits_AndAPersonAgrees()
    {
        var process = await this.PostAsync<ProcessDto>("/api/processes", new SaveProcessRequest(Process, null, 0));
        var path = await this.BacklogAsync(process.Id);
        var first = await this.PostAsync<BacklogItemDto>($"{path}/items", new CreateBacklogItemRequest("first", "Do it."));
        var second = await this.PostAsync<BacklogItemDto>($"{path}/items", new CreateBacklogItemRequest("second", "Do it, too."));
        var vague = await this.PostAsync<BacklogItemDto>($"{path}/items", new CreateBacklogItemRequest("vague", null));

        // The review takes one, so the other one waits behind it although its workflow is done. The step "done" of the workflow changes no state.
        var items = await this.WaitAsync(path, all => all.Single(i => i.Id == first.Id).Phase == "review" && all.Single(i => i.Id == second.Id).PhaseNote is not null);
        items.Single(i => i.Id == first.Id).State.ShouldBe("InProgress");
        items.Single(i => i.Id == second.Id).Phase.ShouldBe("build");
        items.Single(i => i.Id == second.Id).PhaseNote!.ShouldContain("'Review' is full (1)");
        items.Single(i => i.Id == vague.Id).Phase.ShouldBe("ready");
        (await this.api.GetFromJsonAsync<List<PossibleMoveDto>>($"{path}/items/{vague.Id}/moves", this.token))!.Single().Missing.ShouldContain("The ticket has no description.");
        (await this.MoveAsync(path, vague.Id, "done")).ShouldBe(HttpStatusCode.Conflict); // There is no such way.
        (await this.api.PutAsJsonAsync($"{path}/items/{first.Id}/state", new SetItemStateRequest("Done"), this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict); // Not past the process.

        (await this.MoveAsync(path, first.Id, "done")).ShouldBe(HttpStatusCode.OK);

        items = await this.WaitAsync(path, all => all.Single(i => i.Id == second.Id).Phase == "review");
        items.Single(i => i.Id == first.Id).State.ShouldBe("Done");
        (await this.api.GetFromJsonAsync<List<BacklogChangeDto>>($"{path}/changes", this.token))!
            .ShouldContain(c => c.What == "process" && c.Before == "Review" && c.After == "Done" && c.By == "Tess Tester" && !c.IsRun);
        (await this.api.DeleteAsync($"/api/processes/{process.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict); // In use.
    }

    [Fact]
    public async Task AChange_BasedOnAnOldRevision_OverwritesNothing()
    {
        var process = await this.PostAsync<ProcessDto>("/api/processes", new SaveProcessRequest(Process, null, 0));

        (await this.api.PutAsJsonAsync($"/api/processes/{process.Id}", new SaveProcessRequest(Process.Replace("Our way", "New way", StringComparison.Ordinal), null, 1), this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await this.api.PutAsJsonAsync($"/api/processes/{process.Id}", new SaveProcessRequest(Process, null, 1), this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await this.api.PostAsJsonAsync("/api/processes", new SaveProcessRequest("kind: Process", null, 0), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var all = (await this.api.GetFromJsonAsync<ProcessesResponse>("/api/processes", this.token))!;
        (all.Processes.Single().Title, all.Templates.Count).ShouldBe(("New way", 6));
        all.Rules.Select(r => r.Key).ShouldContain("released");
        (await this.api.DeleteAsync($"/api/processes/{process.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    private async Task<string> BacklogAsync(Guid process)
    {
        var workflow = await this.PostAsync<WorkflowSummaryDto>("/api/workflows", new { name = "build", description = "", version = "1", yaml = Workflow });
        var project = await this.PostAsync<ProjectDetailDto>("/api/projects", new CreateProjectRequest("P", string.Empty, null, null));
        var backlog = await this.PostAsync<ProjectBacklogDto>($"/api/projects/{project.Id}/backlogs", new SaveBacklogRequest("b", "local", null, null, null, [], workflow.Id, ProcessId: process));
        backlog.ProcessId.ShouldBe(process);
        return $"/api/projects/{project.Id}/backlogs/{backlog.Id}";
    }

    private async Task<HttpStatusCode> MoveAsync(string path, Guid item, string to) =>
        (await this.api.PostAsJsonAsync($"{path}/items/{item}/moves", new MoveItemRequest(to), this.token)).StatusCode;

    private async Task<List<BacklogItemDto>> WaitAsync(string path, Func<List<BacklogItemDto>, bool> until)
    {
        List<BacklogItemDto> items = [];
        for (var i = 0; i < 150; i++)
        {
            items = (await this.api.GetFromJsonAsync<List<BacklogItemDto>>($"{path}/items/kept", this.token))!;
            if (until(items))
            {
                return items;
            }

            await Task.Delay(100, this.token);
        }

        throw new TimeoutException(string.Join("; ", items.Select(i => $"{i.Title}: {i.Phase} {i.PhaseNote} {i.Run?.State}")));
    }

    private async Task<T> PostAsync<T>(string path, object body)
    {
        var response = await this.api.PostAsJsonAsync(path, body, this.token);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(this.token));
        return (await response.Content.ReadFromJsonAsync<T>(this.token))!;
    }
}
