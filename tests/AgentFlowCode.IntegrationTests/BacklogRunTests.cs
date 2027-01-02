namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>A run over a backlog from the triage to the last wave (issue #40, ADR 0046).</summary>
public sealed class BacklogRunTests : IDisposable
{
    private const string Ticket = """
        kind: Workflow
        id: ticket
        title: Ticket
        trigger: { kind: OnTaskCreated }
        actions:
          - { kind: InvokeAgent, id: work, agent: { name: implementer, role: implementer, harness: stub } }
          - { kind: System, id: close, run: updateTicket, state: done }
        """;

    private const string Plan = """
        kind: Workflow
        id: plan
        title: Plan
        trigger: { kind: OnBacklog }
        actions:
          - { kind: InvokeAgent, id: triage, agent: { name: triage, role: triage, harness: stub } }
          - kind: InvokeAgent
            id: ok
            agent: { name: approval, role: approval, harness: stub }
            question: { prompt: Plan like this?, choices: [approve, revise], default: approve, loopOn: revise, loopTarget: triage, maxLoops: 3 }
          - { kind: System, id: apply, run: applyPlan }
          - { kind: System, id: waves, run: startWaves, limit: 1 }
        """;

    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient api;

    public BacklogRunTests() =>
        this.api = this.factory.WithWebHostBuilder(b => b.UseSetting("Backlogs:PollSeconds", "0.05")).CreateClient();

    public void Dispose()
    {
        this.api.Dispose();
        this.factory.Dispose();
    }

    [Fact]
    public async Task Triage_IsChangedByAPerson_AndWorkedOffInWaves()
    {
        var ticket = await this.PostAsync<WorkflowSummaryDto>("/api/workflows", new { name = "ticket", description = "", version = "1", yaml = Ticket });
        var plan = await this.PostAsync<WorkflowSummaryDto>("/api/workflows", new { name = "plan", description = "", version = "1", yaml = Plan });
        var project = await this.PostAsync<ProjectDetailDto>("/api/projects", new CreateProjectRequest("P", string.Empty, null, null));
        var backlog = await this.PostAsync<ProjectBacklogDto>($"/api/projects/{project.Id}/backlogs", new SaveBacklogRequest("b", "local", null, null, null, [], ticket.Id));
        var path = $"/api/projects/{project.Id}/backlogs/{backlog.Id}";
        var items = new List<BacklogItemDto>();
        foreach (var title in new[] { "one", "two", "three" })
        {
            items.Add(await this.PostAsync<BacklogItemDto>($"{path}/items", new CreateBacklogItemRequest(title, null)));
        }

        // A workflow for tickets cannot take a backlog.
        (await this.api.PostAsJsonAsync($"{path}/runs", new StartBacklogRunRequest(ticket.Id, null), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var started = await this.PostAsync<TaskCreatedResponse>($"{path}/runs", new StartBacklogRunRequest(plan.Id, null));
        var run = $"/api/tasks/{started.Task.Id}/runs/{started.RunId}";
        var waiting = await this.WaitAsync(started.Task.Id, r => r.Questions.Any(q => q.Answer is null));

        // The person puts "three" first, gives "one" to a person and lets "two" wait for it.
        var proposal = (await this.api.GetFromJsonAsync<BacklogPlanDto>($"{run}/plan", this.token))!;
        proposal.Entries.Select(e => e.Title).ShouldBe(["one", "two", "three"]);
        proposal.Workflows.ShouldNotContain(w => w.Name == "plan");
        var (one, two, three) = (proposal.Entries[0], proposal.Entries[1], proposal.Entries[2]);
        var saved = await this.api.PutAsJsonAsync($"{run}/plan", new SavePlanRequest(
            [three with { Wave = 1, Title = "renamed" }, one with { Wave = 2, By = Domain.BacklogWorker.Person, AssignedTo = "Mia" }, two with { Wave = 1, DependsOn = [one.ItemId] }]), this.token);
        var changed = (await saved.Content.ReadFromJsonAsync<BacklogPlanDto>(this.token))!;
        changed.Entries.Select(e => (e.Title, e.Wave)).ShouldBe([("three", 1), ("one", 2), ("two", 2)]);
        changed.ChangedBy.ShouldBe("Tess Tester");

        var question = waiting.Questions.Single(q => q.Answer is null);
        (await this.api.PostAsJsonAsync($"{run}/questions/{question.Id}/answer", new { choice = "approve" }, this.token)).EnsureSuccessStatusCode();

        // Wave 1 runs alone; then the run waits for the person.
        var progress = await this.WaitForItemsAsync(started.Task.Id, p => p.Single(i => i.Item.Title == "three").Item.State == "Done");
        progress.Single(i => i.Item.Title == "two").RunState.ShouldBeNull();
        (await this.api.PutAsJsonAsync($"{run}/plan", new SavePlanRequest(changed.Entries), this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await this.api.PostAsJsonAsync("/api/tasks", new { projectId = project.Id, backlogItemId = one.ItemId, title = "x", description = "" }, this.token))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest); // Agents do not start what a person does.

        (await this.api.PutAsJsonAsync($"{path}/items/{one.ItemId}/state", new SetItemStateRequest("done"), this.token)).EnsureSuccessStatusCode();
        (await this.WaitAsync(started.Task.Id, r => r.State is "Completed" or "Failed")).State.ShouldBe("Completed");
        var end = (await this.api.GetFromJsonAsync<List<BacklogProgressDto>>($"/api/tasks/{started.Task.Id}/backlog", this.token))!;
        end.ShouldAllBe(i => i.Item.State == "Done");

        var changes = (await this.api.GetFromJsonAsync<List<BacklogChangeDto>>($"{path}/changes", this.token))!;
        changes.ShouldContain(c => c.Item == "one" && c.What == "done by" && c.After == "a person (Mia)" && c.By == "apply" && c.IsRun);
        changes.ShouldContain(c => c.Item == "one" && c.What == "state" && c.By == "Tess Tester" && !c.IsRun);
        changes.ShouldContain(c => c.Item == "two" && c.What == "state" && c.By == "close");
    }

    /// <summary>Own items have parts and can be rewritten; every run of one is in the list (issue #74, #77).</summary>
    [Fact]
    public async Task OwnItems_HaveParts_AndEveryRunIsListed()
    {
        var ticket = await this.PostAsync<WorkflowSummaryDto>("/api/workflows", new { name = "parts", description = "", version = "1", yaml = Ticket.Replace("id: ticket", "id: parts", StringComparison.Ordinal) });
        var project = await this.PostAsync<ProjectDetailDto>("/api/projects", new CreateProjectRequest("Parts", string.Empty, null, null));
        var backlog = await this.PostAsync<ProjectBacklogDto>($"/api/projects/{project.Id}/backlogs", new SaveBacklogRequest("b", "local", null, null, null, [], ticket.Id));
        var path = $"/api/projects/{project.Id}/backlogs/{backlog.Id}";
        var whole = await this.PostAsync<BacklogItemDto>($"{path}/items", new CreateBacklogItemRequest("whole", null, "Epic"));
        var part = await this.PostAsync<BacklogItemDto>($"{path}/items", new CreateBacklogItemRequest("part", null, null, whole.Id));
        part.ParentId.ShouldBe(whole.Id);

        (await this.api.PutAsJsonAsync($"{path}/items/{whole.Id}", new SaveBacklogItemRequest("whole", null, "Epic", part.Id), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await this.api.PutAsJsonAsync($"{path}/items/{part.Id}", new SaveBacklogItemRequest("the part", "text", "Bug", whole.Id), this.token)).EnsureSuccessStatusCode();
        var kept = (await this.api.GetFromJsonAsync<List<BacklogItemDto>>($"{path}/items/kept", this.token))!;
        kept.Single(i => i.Id == part.Id).ShouldSatisfyAllConditions(i => (i.Title, i.Description, i.ItemTypeName, i.ParentId).ShouldBe(("the part", "text", "Bug", whole.Id)));
        (await this.api.GetFromJsonAsync<List<BacklogChangeDto>>($"{path}/changes", this.token))!.Where(c => c.ItemId == part.Id).Select(c => c.What).ShouldContain("title");

        (await this.api.GetFromJsonAsync<RunListDto>($"/api/runs?projectId={project.Id}", this.token))!.All.ShouldBe(0);
        var task = await this.PostAsync<TaskCreatedResponse>("/api/tasks", new { projectId = project.Id, backlogItemId = part.Id, title = "the part", description = "" });
        await this.WaitAsync(task.Task.Id, r => r.State is "Completed");
        (await this.api.PostAsJsonAsync($"/api/tasks/{task.Task.Id}/runs", new { }, this.token)).EnsureSuccessStatusCode();

        var runs = (await this.api.GetFromJsonAsync<RunListDto>($"/api/runs?projectId={project.Id}", this.token))!;
        runs.Runs.Select(r => (r.Title, r.Number, r.Of)).ShouldBe([("the part", 2, 2), ("the part", 1, 2)]);
        (await this.api.GetFromJsonAsync<RunListDto>($"/api/runs?projectId={project.Id}&take=1", this.token))!.ShouldSatisfyAllConditions(r => r.Runs.Count.ShouldBe(1), r => r.Found.ShouldBe(2));
        (await this.api.GetFromJsonAsync<RunDto>($"/api/tasks/{task.Task.Id}/runs/{runs.Runs[1].RunId}", this.token))!.State.ShouldBe("Completed"); // The older one is still there to look at.
        (await this.api.GetFromJsonAsync<List<ProjectSummaryDto>>("/api/projects", this.token))!.Single(p => p.Id == project.Id).BacklogCount.ShouldBe(2);
    }

    [Fact]
    public async Task Person_PlansAnItem_AtAnyTime()
    {
        var other = await this.PostAsync<WorkflowSummaryDto>("/api/workflows", new { name = "other", description = "", version = "1", yaml = Ticket.Replace("id: ticket", "id: other", StringComparison.Ordinal) });
        var plan = await this.PostAsync<WorkflowSummaryDto>("/api/workflows", new { name = "plan", description = "", version = "1", yaml = Plan });
        var project = await this.PostAsync<ProjectDetailDto>("/api/projects", new CreateProjectRequest("P", string.Empty, null, null));
        var path = $"/api/projects/{project.Id}/backlogs/{project.Backlogs[0].Id}";
        var item = await this.PostAsync<BacklogItemDto>($"{path}/items", new CreateBacklogItemRequest("one", null));

        (await this.api.PutAsJsonAsync($"{path}/items/{item.Id}/plan", new PlanItemRequest(3, "agents", null, other.Id), this.token)).EnsureSuccessStatusCode();
        (await this.api.PutAsJsonAsync($"{path}/items/{item.Id}/plan", new PlanItemRequest(0, "agents", null, null), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await this.api.PutAsJsonAsync($"{path}/items/{item.Id}/plan", new PlanItemRequest(1, "agents", null, plan.Id), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var kept = (await this.api.GetFromJsonAsync<BacklogItemsResponse>($"{path}/items", this.token))!.Items.Single();
        (kept.Wave, kept.WorkflowId).ShouldBe((3, other.Id));
        (await this.api.GetFromJsonAsync<WorkflowResolutionDto>($"{path}/items/{item.Id}/workflow", this.token))!.WorkflowName.ShouldBe("other");
    }

    /// <summary>A run over a backlog goes on as soon as an item is done; its record has to be there by then.</summary>
    [Fact]
    public async Task Item_IsNeverSeenChanged_WithoutItsRecord()
    {
        using var host = this.factory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            var usual = s.Last(d => d.ServiceType == typeof(IBacklogPlanStore));
            s.AddSingleton<IBacklogPlanStore>(p => new SlowRecord((IBacklogPlanStore)ActivatorUtilities.CreateInstance(p, usual.ImplementationType!)));
        }));
        var project = await this.PostAsync<ProjectDetailDto>("/api/projects", new CreateProjectRequest("P", string.Empty, null, null));
        var path = $"/api/projects/{project.Id}/backlogs/{project.Backlogs[0].Id}";
        var item = await this.PostAsync<BacklogItemDto>($"{path}/items", new CreateBacklogItemRequest("one", null));
        using var slow = host.CreateClient();

        var plan = slow.PutAsJsonAsync($"{path}/items/{item.Id}/plan", new PlanItemRequest(3, "agents", null, null), this.token);
        await this.PollAsync<BacklogItemsResponse>($"{path}/items", r => r.Items.Single().Wave == 3);
        var planned = (await this.api.GetFromJsonAsync<List<BacklogChangeDto>>($"{path}/changes", this.token))!;
        (await plan).EnsureSuccessStatusCode();

        var state = slow.PutAsJsonAsync($"{path}/items/{item.Id}/state", new SetItemStateRequest("done"), this.token);
        await this.PollAsync<BacklogItemsResponse>($"{path}/items", r => r.Items.Single().State == "Done");
        var closed = (await this.api.GetFromJsonAsync<List<BacklogChangeDto>>($"{path}/changes", this.token))!;
        (await state).EnsureSuccessStatusCode();

        planned.ShouldContain(c => c.What == "wave" && c.After == "3");
        closed.ShouldContain(c => c.What == "state" && c.After == "Done");
    }

    /// <summary>Takes long to record a change on its own, as a busy machine does.</summary>
    private sealed class SlowRecord(IBacklogPlanStore inner) : IBacklogPlanStore
    {
        public Task<BacklogProposal?> GetProposalAsync(Guid runId, CancellationToken cancellationToken = default) => inner.GetProposalAsync(runId, cancellationToken);

        public Task SaveProposalAsync(BacklogProposal proposal, CancellationToken cancellationToken = default) => inner.SaveProposalAsync(proposal, cancellationToken);

        public async Task AddChangesAsync(IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default)
        {
            await Task.Delay(1000, cancellationToken);
            await inner.AddChangesAsync(changes, cancellationToken);
        }

        public Task<IReadOnlyList<BacklogChange>> ListChangesAsync(Guid backlogId, CancellationToken cancellationToken = default) => inner.ListChangesAsync(backlogId, cancellationToken);
    }

    private async Task<T> PostAsync<T>(string path, object body)
    {
        var response = await this.api.PostAsJsonAsync(path, body, this.token);
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(this.token));
        return (await response.Content.ReadFromJsonAsync<T>(this.token))!;
    }

    private Task<RunDto> WaitAsync(Guid taskId, Func<RunDto, bool> until) => this.PollAsync($"/api/tasks/{taskId}/runs/latest", until);

    private Task<List<BacklogProgressDto>> WaitForItemsAsync(Guid taskId, Func<List<BacklogProgressDto>, bool> until) => this.PollAsync($"/api/tasks/{taskId}/backlog", until);

    private async Task<T> PollAsync<T>(string path, Func<T, bool> until)
    {
        for (var i = 0; ; i++)
        {
            var body = await this.api.GetStringAsync(path, this.token);
            var value = System.Text.Json.JsonSerializer.Deserialize<T>(body, System.Text.Json.JsonSerializerOptions.Web)!;
            if (until(value))
            {
                return value;
            }

            i.ShouldBeLessThan(200, body.Length > 1500 ? body[..1500] : body);
            await Task.Delay(50, this.token);
        }
    }
}
