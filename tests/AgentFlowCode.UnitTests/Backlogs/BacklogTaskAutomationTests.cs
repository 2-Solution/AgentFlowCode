namespace AgentFlowCode.UnitTests.Backlogs;

using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using AgentFlowCode.UnitTests.TestDoubles;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shouldly;
using Xunit;

/// <summary>
/// Project task automation (ADR 0023): every qualifying backlog item gets
/// exactly one task attached (idempotent on refetch), the required-state
/// filter excludes non-qualifying items, and StartMode decides whether the
/// existing orchestration start path runs.
/// </summary>
public sealed class BacklogTaskAutomationTests
{
    private static readonly Guid ProjectId = Guid.NewGuid();
    private static readonly Guid BacklogId = Guid.NewGuid();
    private static readonly Guid WorkflowId = Guid.NewGuid();

    private readonly IProjectStore projectStore = Substitute.For<IProjectStore>();
    private readonly IOrchestrationService orchestration = Substitute.For<IOrchestrationService>();
    private readonly InMemoryRunPersistence persistence = new();
    private readonly MirrorItemStore itemStore = new();
    private readonly BacklogTaskAutomation automation;

    public BacklogTaskAutomationTests()
    {
        this.automation = new BacklogTaskAutomation(
            this.projectStore, new BacklogMirror(this.itemStore, Substitute.For<IBacklogSourceFactory>()), this.persistence, this.orchestration, NullLogger<BacklogTaskAutomation>.Instance);
        this.projectStore.ResolveWorkflowIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(WorkflowId);
    }

    private Project Project(ProjectAutomationSettings? settings = null)
    {
        var project = new Project { Id = ProjectId, Name = "Demo" };
        if (settings is not null)
        {
            project.AutoCreateTasks = settings.AutoCreateTasks;
            project.RequiredItemState = settings.RequiredItemState;
            project.StartMode = settings.StartMode;
        }

        return project;
    }

    private static BacklogItemsResult Fetched(IReadOnlyList<BacklogItem> items) => new(true, "connected", items);

    private static ProjectBacklog Backlog() => new() { Id = BacklogId, ProjectId = ProjectId, Name = "Demo backlog" };

    private static BacklogItem FetchedItem(string externalId = "#1", BacklogItemState state = BacklogItemState.Open, string? title = null) => new()
    {
        BacklogId = BacklogId,
        ExternalId = externalId,
        ItemTypeName = "Issue",
        Title = title ?? $"Fix {externalId}",
        State = state,
    };

    [Fact]
    public async Task DefaultSettings_AttachOneTaskPerQualifyingItem_InCreatedState()
    {
        var outcomes = await this.automation.SyncAsync(
            this.Project(), Backlog(), Fetched([FetchedItem("#1"), FetchedItem("#2")]));

        outcomes.Count.ShouldBe(2);
        outcomes.ShouldAllBe(o => o.TaskId != null && o.TaskState == TaskItemState.Created && o.Note == null);
        (await this.persistence.ListTasksAsync()).Count.ShouldBe(2);
        await this.orchestration.DidNotReceive().StartRunAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task OversizedRemoteContent_IsClampedToThePersistenceLimits()
    {
        // GitHub issue bodies easily exceed the mirrored item (4000) and the
        // attached task (2000) description columns; a real deployment
        // returned HTTP 500 (Npgsql 22001) before the clamp (2027-01-01).
        var item = FetchedItem("#long");
        item.Description = new string('x', BacklogMirror.MaxItemDescriptionLength + 5000);
        item.Title = new string('t', BacklogMirror.MaxItemTitleLength + 50);

        var outcomes = await this.automation.SyncAsync(this.Project(), Backlog(), Fetched([item]));

        var task = outcomes.Single().TaskId.ShouldNotBeNull();
        var stored = (await this.persistence.ListTasksAsync()).Single(t => t.Id == task);
        stored.Description.Length.ShouldBe(BacklogTaskAutomation.MaxTaskDescriptionLength);
        stored.Title.Length.ShouldBe(BacklogTaskAutomation.MaxTaskTitleLength);
        this.itemStore.Items.ShouldContain(i => i.Description!.Length == BacklogMirror.MaxItemDescriptionLength);
    }

    [Fact]
    public async Task Refetch_NeverCreatesDuplicates()
    {
        var backlog = Backlog();
        await this.automation.SyncAsync(this.Project(), backlog, Fetched([FetchedItem()]));
        await this.automation.SyncAsync(this.Project(), backlog, Fetched([FetchedItem()]));

        (await this.persistence.ListTasksAsync()).ShouldHaveSingleItem();
        this.itemStore.Items.ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Parents_AreFound_WhateverTheOrder_AndGoAgain()
    {
        var (part, whole) = (FetchedItem("#2"), FetchedItem("#1"));
        part.ParentKey = "#1";
        await this.automation.SyncAsync(this.Project(), Backlog(), Fetched([part, whole]));
        BacklogItem Kept(string key) => this.itemStore.Items.Single(i => i.ExternalId == key);
        Kept("#2").ParentId.ShouldBe(Kept("#1").Id);

        await this.automation.SyncAsync(this.Project(), Backlog(), Fetched([FetchedItem("#2"), FetchedItem("#1")]));
        Kept("#2").ParentId.ShouldBeNull();
    }

    [Fact]
    public async Task Refetch_KeepsTheStableItemLinkAndUpdatesInPlace()
    {
        var backlog = Backlog();
        var first = await this.automation.SyncAsync(this.Project(), backlog, Fetched([FetchedItem()]));
        var second = await this.automation.SyncAsync(
            this.Project(), backlog, Fetched([FetchedItem(title: "Renamed")]));

        second.Single().Item.Id.ShouldBe(first.Single().Item.Id);
        second.Single().Item.Title.ShouldBe("Renamed");
        second.Single().TaskId.ShouldBe(first.Single().TaskId);
    }

    [Fact]
    public async Task RequiredItemState_ExcludesNonQualifyingItems()
    {
        var project = this.Project(new ProjectAutomationSettings(true, BacklogItemState.InProgress, TaskStartMode.Manual));

        var open = (await this.automation.SyncAsync(project, Backlog(), Fetched([FetchedItem(state: BacklogItemState.Open)]))).Single();
        var inProgress = (await this.automation.SyncAsync(project, Backlog(), Fetched([FetchedItem("#2", BacklogItemState.InProgress)]))).Single();

        open.TaskId.ShouldBeNull();
        open.Note.ShouldBe("state_not_qualifying");
        inProgress.TaskId.ShouldNotBeNull();
    }

    [Fact]
    public async Task AutoCreateTasksOff_AttachesNoTasks()
    {
        var project = this.Project(new ProjectAutomationSettings(false, BacklogItemState.Open, TaskStartMode.Manual));

        var outcome = (await this.automation.SyncAsync(project, Backlog(), Fetched([FetchedItem()]))).Single();

        outcome.TaskId.ShouldBeNull();
        outcome.Note.ShouldBe("auto_create_off");
        (await this.persistence.ListTasksAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task WithoutWorkflowWiring_NoTaskIsAttachedAndLaterRefetchAttachesOne()
    {
        this.projectStore.ResolveWorkflowIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns((Guid?)null);
        var backlog = Backlog();

        var first = (await this.automation.SyncAsync(this.Project(), backlog, Fetched([FetchedItem()]))).Single();
        first.TaskId.ShouldBeNull();
        first.Note.ShouldBe("no_workflow_wired");

        this.projectStore.ResolveWorkflowIdAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(WorkflowId);
        var second = (await this.automation.SyncAsync(this.Project(), backlog, Fetched([FetchedItem()]))).Single();
        second.TaskId.ShouldNotBeNull();
    }

    [Fact]
    public async Task StartModeManual_LeavesTheTaskInTheCreatedState()
    {
        var project = this.Project(new ProjectAutomationSettings(true, BacklogItemState.Open, TaskStartMode.Manual));

        var outcome = (await this.automation.SyncAsync(project, Backlog(), Fetched([FetchedItem()]))).Single();

        outcome.TaskState.ShouldBe(TaskItemState.Created);
        await this.orchestration.DidNotReceive().StartRunAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartModeAutomatic_StartsProcessingThroughTheExistingRunStartPath()
    {
        var project = this.Project(new ProjectAutomationSettings(true, BacklogItemState.Open, TaskStartMode.Automatic));
        this.orchestration.StartRunAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new WorkflowRun());

        var outcome = (await this.automation.SyncAsync(project, Backlog(), Fetched([FetchedItem()]))).Single();

        outcome.TaskState.ShouldBe(TaskItemState.Started);
        await this.orchestration.Received(1).StartRunAsync(outcome.TaskId!.Value, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AutomaticStartFailure_LeavesTheTaskInTheCreatedState()
    {
        var project = this.Project(new ProjectAutomationSettings(true, BacklogItemState.Open, TaskStartMode.Automatic));
        this.orchestration.StartRunAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns<WorkflowRun>(_ => throw new WorkflowInferenceException("no inference binding"));

        var outcome = (await this.automation.SyncAsync(project, Backlog(), Fetched([FetchedItem()]))).Single();

        outcome.TaskId.ShouldNotBeNull();
        outcome.TaskState.ShouldBe(TaskItemState.Created);
        outcome.Note.ShouldBe("start_failed");
    }

    [Fact]
    public async Task LocalItems_AreAttachedWithoutMirroring()
    {
        var local = new BacklogItem { BacklogId = BacklogId, ItemTypeName = "Story", Title = "Local item" };

        var outcome = (await this.automation.SyncAsync(this.Project(), Backlog(), Fetched([local]))).Single();

        outcome.TaskId.ShouldNotBeNull();
        this.itemStore.Items.ShouldBeEmpty();
    }

    /// <summary>In-memory mirror store mirroring the EfBacklogItemStore semantics.</summary>
    private sealed class MirrorItemStore : IBacklogItemStore
    {
        public Task<IReadOnlyDictionary<(Guid BacklogId, BacklogItemState State), int>> CountAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public List<BacklogItem> Items { get; } = [];

        public Task<IReadOnlyList<BacklogItem>> ListAsync(Guid backlogId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<BacklogItem>>(this.Items.Where(i => i.BacklogId == backlogId).ToList());

        public Task<BacklogItem?> GetAsync(Guid itemId, CancellationToken cancellationToken = default) =>
            Task.FromResult(this.Items.FirstOrDefault(i => i.Id == itemId));

        public Task<BacklogItem?> FindAsync(Guid backlogId, string externalId, CancellationToken cancellationToken = default) =>
            Task.FromResult(this.Items.FirstOrDefault(i => i.BacklogId == backlogId && i.ExternalId == externalId));

        public Task AddAsync(BacklogItem item, CancellationToken cancellationToken = default)
        {
            this.Items.Add(item);
            return Task.CompletedTask;
        }

        public Task SavePhaseAsync(BacklogItem item, IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task UpdateAsync(BacklogItem item, IReadOnlyCollection<BacklogChange> changes, CancellationToken cancellationToken = default)
        {
            var index = this.Items.FindIndex(i => i.Id == item.Id);
            this.Items[index] = item;
            return Task.CompletedTask;
        }

        public Task<bool> DeleteAsync(Guid itemId, CancellationToken cancellationToken = default)
        {
            this.Items.RemoveAll(i => i.Id == itemId);
            return Task.FromResult(true);
        }
    }
}
