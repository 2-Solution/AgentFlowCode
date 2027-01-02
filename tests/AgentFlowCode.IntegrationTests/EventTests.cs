namespace AgentFlowCode.IntegrationTests;

using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Events;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Shouldly;
using Xunit;

/// <summary>Events start workflows, once and never themselves (issue #88, ADR 0065).</summary>
public sealed class EventTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient client;
    private readonly Clock clock = new();
    private readonly Outside outside = new();
    private EventWatcher watcher;

    public EventTests()
    {
        this.client = this.factory.CreateClient();
        this.watcher = this.NewWatcher();
    }

    private IRunPersistence Runs => this.factory.Services.GetRequiredService<IRunPersistence>();

    public void Dispose()
    {
        this.client.Dispose();
        this.factory.Dispose();
    }

    [Fact]
    public async Task ANewTicket_StartsTheWorkflowOnce_AndOnlyWhenItFits()
    {
        var (project, backlog) = await this.ProjectAsync();
        var workflow = await this.WorkflowAsync(project, "- on: ticket.created\n      type: Bug");
        await this.TicketAsync(project, backlog, "From before", "Bug");
        await this.LookAsync();
        (await this.StartedAsync(workflow)).ShouldBeEmpty("the first look only learns how things stand");

        await this.TicketAsync(project, backlog, "Wish", "Story");
        await this.TicketAsync(project, backlog, "Cart loses items", "Bug");
        await this.LookAsync();
        this.watcher = this.NewWatcher(); // A restart repeats nothing.
        await this.LookAsync();

        var task = (await this.StartedAsync(workflow)).ShouldHaveSingleItem();
        (task.Title, task.StartedBy, task.State).ShouldBe(("Cart loses items", "ticket.created", TaskItemState.Started));
        (await this.Runs.GetLatestRunAsync(task.Id, this.token)).ShouldNotBeNull();
    }

    [Fact]
    public async Task ASchedule_RunsWhenItIsDue_AndMakesUpOnce()
    {
        var (project, _) = await this.ProjectAsync();
        this.clock.Now = new DateTimeOffset(this.clock.Now.UtcDateTime.Date.AddHours(this.clock.Now.UtcDateTime.Hour - 1), TimeSpan.Zero).AddMinutes(30); // No full hour between two looks.
        var workflow = await this.WorkflowAsync(project, "- on: schedule\n      cron: 0 * * * *");
        await this.LookAsync();
        this.clock.Now = this.clock.Now.AddHours(5);
        await this.LookAsync();
        await this.LookAsync();

        (await this.StartedAsync(workflow)).ShouldHaveSingleItem().Title.ShouldStartWith("Scheduled work of");
    }

    [Fact]
    public async Task AFailedRun_StartsAnotherWorkflow_ButNoneThatCausedIt()
    {
        var (project, _) = await this.ProjectAsync();
        var other = await this.WorkflowAsync(project, null);
        var first = await this.WorkflowAsync(project, "- on: run.failed");
        var second = await this.WorkflowAsync(project, "- on: run.failed");
        await this.LookAsync();

        await this.FailAsync(project, other, []);
        await this.LookAsync();
        var byFirst = (await this.StartedAsync(first)).ShouldHaveSingleItem();
        byFirst.StartedByWorkflows.ShouldBe([other]);
        (await this.StartedAsync(second)).Count.ShouldBe(1);

        // Now the run of the first one fails, which the second one had led to: nobody is left to start.
        await this.FailAsync(project, first, [other, second]);
        await this.LookAsync();
        (await this.StartedAsync(first)).Count(t => t.StartedBy is not null).ShouldBe(1);
        (await this.StartedAsync(second)).Count.ShouldBe(1);
    }

    [Fact]
    public async Task AStage_IsUnreachable_AfterTheSecondSilence_AndSaidOnce()
    {
        var (project, _) = await this.ProjectAsync();
        var stage = new StageDto(Guid.Empty, "live", 1, "Test", "Address", null, null, null, null, "https://s.example", null, null, false, [], false);
        (await this.client.PostAsJsonAsync($"/api/projects/{project}/stages", stage, this.token)).EnsureSuccessStatusCode();
        var workflow = await this.WorkflowAsync(project, "- on: stage.unreachable\n      stage: LIVE");
        await this.LookAsync();
        this.outside.IsUp = false;
        await this.LookAsync();
        (await this.StartedAsync(workflow)).ShouldBeEmpty();
        await this.LookAsync();
        await this.LookAsync();

        (await this.StartedAsync(workflow)).ShouldHaveSingleItem().Title.ShouldBe("live does not answer");
    }

    [Fact]
    public async Task CommitsAndPullRequests_AreSeen_ButNotThoseOfTheOwnRuns()
    {
        var (project, _) = await this.ProjectAsync();
        (await this.client.PostAsJsonAsync($"/api/projects/{project}/repositories", new SaveRepositoryRequest("shop", "LocalGit", "shop", null, null), this.token)).EnsureSuccessStatusCode();
        var commits = await this.WorkflowAsync(project, "- on: commits.pushed");
        var pulls = await this.WorkflowAsync(project, "- on: pull-request.opened\n      repository: shop");
        await this.LookAsync();

        this.outside.Head = ("bbb", "Fix the cart");
        this.outside.Pulls.Add(Pull("7", "cart"));
        await this.LookAsync();
        await this.LookAsync();
        (await this.StartedAsync(commits)).ShouldHaveSingleItem().Description.ShouldContain("To: bbb");
        var review = (await this.StartedAsync(pulls)).ShouldHaveSingleItem();
        (review.BaseBranch, review.Title).ShouldBe(("cart", "Pull request opened: shop #7"));

        // What the two bring about themselves comes back as an event and starts neither.
        var own = (await this.Runs.GetLatestRunAsync((await this.StartedAsync(commits)).Single().Id, this.token))!;
        var opened = (await this.Runs.GetLatestRunAsync(review.Id, this.token))!;
        this.outside.Head = ("ccc", $"Merge branch '{RepositoryBranch.Of(own.Id)}'");
        this.outside.Pulls.Add(Pull("8", RepositoryBranch.Of(opened.Id)));
        await this.LookAsync();
        (await this.StartedAsync(commits)).Count.ShouldBe(1);
        (await this.StartedAsync(pulls)).Count.ShouldBe(1);
    }

    private static PullRequestInfo Pull(string id, string from) => new(id, id, $"https://code.example/{id}", "ada", from, "main", "c" + id, PullRequestState.Open, false, null);

    private EventWatcher NewWatcher()
    {
        var services = this.factory.Services;
        return new EventWatcher(
            services.GetRequiredService<EventSources>() with { StageAccess = this.outside, Branches = this.outside, PullRequests = new PullRequestDesk(this.outside, this.clock) },
            services.GetRequiredService<IEventMarkStore>(), services.GetRequiredService<IOrchestrationService>(), NullLogger<EventWatcher>.Instance, this.clock);
    }

    private async Task LookAsync()
    {
        await Task.Delay(5, this.token); // Things happen after each other.
        this.clock.Now = this.clock.Now.AddMinutes(2);
        await this.watcher.LookAsync(alsoOutside: true, this.token);
    }

    private async Task<(Guid Project, Guid Backlog)> ProjectAsync()
    {
        var project = (await (await this.client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Shop", string.Empty, null, null), this.token)).Content.ReadFromJsonAsync<ProjectDetailDto>(this.token))!.Id;
        var backlog = (await (await this.client.PostAsJsonAsync($"/api/projects/{project}/backlogs", new SaveBacklogRequest("Ideas", "Local", null, "KEY", null, null), this.token)).Content.ReadFromJsonAsync<ProjectBacklogDto>(this.token))!.Id;
        return (project, backlog);
    }

    private async Task TicketAsync(Guid project, Guid backlog, string title, string type) =>
        (await this.client.PostAsJsonAsync($"/api/projects/{project}/backlogs/{backlog}/items", new CreateBacklogItemRequest(title, "text", type), this.token)).EnsureSuccessStatusCode();

    private async Task<Guid> WorkflowAsync(Guid project, string? events)
    {
        var id = $"care-{Guid.NewGuid():N}";
        var workflow = new WorkflowDefinition
        {
            Name = id, Title = id, WorkflowId = id, ProjectId = project,
            Yaml = $"kind: Workflow\nid: {id}\ntitle: Care\ntrigger:\n  kind: OnTaskCreated\n{(events is null ? "" : $"  events:\n    {events}\n")}actions:\n  - kind: InvokeAgent\n    id: look\n    title: Look\n    agent:\n      name: a\n      role: analyst\n      harness: stub\n",
        };
        await this.factory.Services.GetRequiredService<IWorkflowStore>().AddAsync(workflow, "tester", this.token);
        return workflow.Id;
    }

    private async Task<IReadOnlyList<TaskItem>> StartedAsync(Guid workflow) => [.. (await this.Runs.ListTasksAsync(this.token)).Where(t => t.WorkflowId == workflow)];

    private async Task FailAsync(Guid project, Guid workflow, List<Guid> chain)
    {
        var task = new TaskItem { Title = "Work", ProjectId = project, WorkflowId = workflow, StartedByWorkflows = chain };
        await this.Runs.AddTaskAsync(task, this.token);
        await this.Runs.AddRunAsync(
            new WorkflowRun { TaskId = task.Id, WorkflowYaml = "x", State = RunState.Failed, StartedAt = this.clock.Now, CompletedAt = this.clock.Now.AddSeconds(30) }, this.token);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow.AddHours(-1); // What the API writes is always later.

        public override DateTimeOffset GetUtcNow() => this.Now;
    }

    /// <summary>The servers: one repository, one stage.</summary>
    private sealed class Outside : IStageAccess, IRepositoryBranches, IPullRequestList
    {
        public bool IsUp { get; set; } = true;

        public (string Commit, string Subject) Head { get; set; } = ("aaa", "start");

        public List<PullRequestInfo> Pulls { get; } = [Pull("1", "old")];

        public Task<StageStatus> LookAsync(ProjectStage stage, CancellationToken cancellationToken) => Task.FromResult(new StageStatus(this.IsUp, null, string.Empty));

        public Task<IReadOnlyList<RepositoryBranch>> ListAsync(RunRepository repository, IReadOnlyCollection<Guid> runs, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<RepositoryBranch>>([new RepositoryBranch("main", this.Head.Commit, this.Head.Subject, "ada", DateTimeOffset.UtcNow, 0, 0) { IsDefault = true }]);

        public Task<IReadOnlyList<PullRequestInfo>?> ListAsync(RunRepository repository, CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<PullRequestInfo>?>([.. this.Pulls]);

        public Task<PullRequestView> LookAsync(RunRepository repository, PullRequestInfo pullRequest, CancellationToken cancellationToken) => Task.FromResult(new PullRequestView(pullRequest, null, null));

        public Task<CommandResult> ChangeAsync(ProjectStage stage, StageChange change, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LoadReport> LoadAsync(ProjectStage stage, AgentFlowCode.Application.WorkflowModeling.LoadSpec load, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
