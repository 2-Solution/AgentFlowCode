namespace AgentFlowCode.IntegrationTests;

using AgentFlowCode.Api.Contracts;
using System.Net;
using System.Net.Http.Json;
using AgentFlowCode.Application;
using Shouldly;
using Xunit;

/// <summary>End-to-end API tests: catalog seeding, task creation, run orchestration and question answering over the real HTTP stack.</summary>
public sealed class TasksApiTests : IClassFixture<AgentFlowWebApplicationFactory>
{
    private readonly AgentFlowWebApplicationFactory factory;

    public TasksApiTests(AgentFlowWebApplicationFactory factory) => this.factory = factory;

    [Fact]
    public async Task CreateTask_AutoWorkflow_RunsToCompletionWithoutInteraction()
    {
        var client = this.factory.CreateClient();
        var created = await this.CreateTaskAsync(client, SampleWorkflows.ArchitectImplementerReviewerAuto);

        created.RunState.ShouldBeOneOf("Running", "Completed");

        var run = await this.WaitForAsync(client, created, run => run.State == "Completed");

        run.FinalOutput.ShouldNotBeNull();
        run.Nodes.ShouldAllBe(n => n.State == "Completed");
        run.Questions.ShouldHaveSingleItem().Answer.ShouldBe("approve");
        run.Graph.Nodes.Length.ShouldBe(3);
        run.Graph.Mermaid.ShouldContain("flowchart TD");
    }

    [Fact]
    public async Task CreateTask_AskWorkflow_ParksRunUntilQuestionIsAnswered()
    {
        var client = this.factory.CreateClient();
        var created = await this.CreateTaskAsync(client, SampleWorkflows.ArchitectImplementerReviewer);

        var waiting = await this.WaitForAsync(client, created, run => run.State == "WaitingForUser");
        (await client.GetFromJsonAsync<NeedsYouDto>("/api/needs-you", TestContext.Current.CancellationToken))!.Runs.ShouldContain(r => r.RunId == waiting.Id); // Issue #122.

        var question = waiting.Questions.Single(q => q.Answer is null);
        question.Mode.ShouldBe("Ask");
        question.Prompt.ShouldNotBeNull();

        var response = await client.PostAsJsonAsync(
            $"/api/tasks/{created.Task.Id}/runs/{created.RunId}/questions/{question.Id}/answer",
            new { choice = "approve" });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        var run = await this.WaitForAsync(client, created, r => r.State == "Completed");
        run.Questions.Single(q => q.Id == question.Id).Answer.ShouldBe("approve");
        run.Nodes.ShouldAllBe(n => n.State == "Completed");
    }

    [Fact]
    public async Task CreateTask_WithUnknownReferences_ReturnsValidationProblems()
    {
        var client = this.factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = Guid.Empty,
            backlogItemId = Guid.Empty,
            title = "Broken",
            description = "unknown references",
        });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem.ShouldNotBeNull();
        problem!.Errors.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task AnswerQuestion_WithUnknownChoice_ReturnsBadRequest()
    {
        var client = this.factory.CreateClient();
        var created = await this.CreateTaskAsync(client, SampleWorkflows.ArchitectImplementerReviewer);

        var waiting = await this.WaitForAsync(client, created, run => run.State == "WaitingForUser");
        var question = waiting.Questions.Single(q => q.Answer is null);

        var response = await client.PostAsJsonAsync(
            $"/api/tasks/{created.Task.Id}/runs/{created.RunId}/questions/{question.Id}/answer",
            new { choice = "not-a-choice" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    // ------------------------------------------------------ free text (ADR 0024)

    [Fact]
    public async Task AnswerQuestion_AgentOptions_AcceptsTheTypedAnswer()
    {
        var client = this.factory.CreateClient();
        var created = await this.CreateTaskAsync(client, SampleWorkflows.AgentFlowDefault);

        var waiting = await this.WaitForAsync(client, created, run => run.State == "WaitingForUser");
        var question = waiting.Questions.Single(q => q.Answer is null);
        // The agent proposed the options itself (ADR 0029); typing stays possible.
        question.Choices.Length.ShouldBe(3);

        var response = await client.PostAsJsonAsync(
            $"/api/tasks/{created.Task.Id}/runs/{created.RunId}/questions/{question.Id}/answer",
            new { answer = "Billing must stay reversible; no other open points." });
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        // The next question is the requirements approval (fixed choices).
        // Questions come back unordered (persistence), so select by node id.
        var approval = await this.WaitForAsync(
            client, created, run => run.Questions.Any(q => q.NodeId == "requirements-approval" && q.Answer is null));
        var approvalQuestion = approval.Questions.Single(q => q.NodeId == "requirements-approval" && q.Answer is null);
        approvalQuestion.Choices.ShouldNotBeEmpty();

        var approvalResponse = await client.PostAsJsonAsync(
            $"/api/tasks/{created.Task.Id}/runs/{created.RunId}/questions/{approvalQuestion.Id}/answer",
            new { choice = "approve" });
        approvalResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        // The findings decide by themselves; a person confirms the end (ADR 0031).
        var confirm = await this.WaitForAsync(
            client, created, run => run.Questions.Any(q => q.NodeId == "ready-for-pr" && q.Answer is null));
        var confirmQuestion = confirm.Questions.Single(q => q.NodeId == "ready-for-pr" && q.Answer is null);
        var confirmResponse = await client.PostAsJsonAsync(
            $"/api/tasks/{created.Task.Id}/runs/{created.RunId}/questions/{confirmQuestion.Id}/answer",
            new { choice = "approve" });
        confirmResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        var run = await this.WaitForAsync(client, created, r => r.State == "Completed");
        run.Questions.Single(q => q.NodeId == "architect").Answer
            .ShouldBe("Billing must stay reversible; no other open points.");
    }

    [Fact]
    public async Task AnswerQuestion_FreeTextQuestion_WithBlankAnswer_ReturnsBadRequest()
    {
        var client = this.factory.CreateClient();
        var created = await this.CreateTaskAsync(client, SampleWorkflows.AgentFlowDefault);

        var waiting = await this.WaitForAsync(client, created, run => run.State == "WaitingForUser");
        var question = waiting.Questions.Single(q => q.Answer is null);

        var response = await client.PostAsJsonAsync(
            $"/api/tasks/{created.Task.Id}/runs/{created.RunId}/questions/{question.Id}/answer",
            new { answer = "   " });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.ShouldContain(e => e.Contains("required", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task AnswerQuestion_FreeTextQuestion_WithChoiceField_ReturnsBadRequest()
    {
        // Backward compatibility: the choice field answers choice questions
        // only; a free-text question needs the answer field (ADR 0024).
        var client = this.factory.CreateClient();
        var created = await this.CreateTaskAsync(client, SampleWorkflows.AgentFlowDefault
            .Replace("agentChoices: true", string.Empty).Replace("freeText: true", string.Empty));

        var waiting = await this.WaitForAsync(client, created, run => run.State == "WaitingForUser");
        var question = waiting.Questions.Single(q => q.Answer is null);

        var response = await client.PostAsJsonAsync(
            $"/api/tasks/{created.Task.Id}/runs/{created.RunId}/questions/{question.Id}/answer",
            new { choice = "approve" });

        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task GetLatestRun_ForUnknownTask_ReturnsNotFound()
    {
        var client = this.factory.CreateClient();

        var response = await client.GetAsync($"/api/tasks/{Guid.NewGuid()}/runs/latest");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CreateTask_WithoutWorkflowWiring_IsRejectedWithGuidance()
    {
        var client = this.factory.CreateClient();
        var projectResponse = await client.PostAsJsonAsync("/api/projects", new { name = "Unwired project", description = "" });
        var project = await projectResponse.Content.ReadFromJsonAsync<ProjectDetail>();
        var backlog = project!.Backlogs.Single();

        var itemResponse = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/backlogs/{backlog.Id}/items",
            new { title = "Unwired item" });
        var item = await itemResponse.Content.ReadFromJsonAsync<BacklogItem>();

        var resolution = await client.GetAsync(
            $"/api/projects/{project.Id}/backlogs/{backlog.Id}/items/{item!.Id}/workflow");
        resolution.StatusCode.ShouldBe(HttpStatusCode.OK);
        var resolutionDto = await resolution.Content.ReadFromJsonAsync<Resolution>();
        resolutionDto!.WorkflowCatalogId.ShouldBeNull();
        resolutionDto.Error.ShouldContain("Story");

        var response = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = project.Id,
            backlogItemId = item.Id,
            title = "Unwired task",
            description = "no wiring yet",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblem>();
        problem!.Errors.ShouldContain(e => e.Contains("Story"));
    }

    [Fact]
    public async Task BacklogMapping_DuplicateItemType_IsRejected()
    {
        var client = this.factory.CreateClient();
        var projectResponse = await client.PostAsJsonAsync("/api/projects", new { name = "Wiring project", description = "" });
        var project = await projectResponse.Content.ReadFromJsonAsync<ProjectDetail>();
        var backlog = project!.Backlogs.Single();

        var workflowResponse = await client.PostAsJsonAsync("/api/workflows", new
        {
            name = $"Integration workflow {Guid.NewGuid():N}",
            description = string.Empty,
            version = "1.0",
            yaml = SampleWorkflows.ArchitectImplementerReviewerAuto,
        });
        var workflow = await workflowResponse.Content.ReadFromJsonAsync<WorkflowDetail>();

        var first = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/backlogs/{backlog.Id}/mappings",
            new { itemTypeName = "Story", workflowId = workflow!.Id });
        first.StatusCode.ShouldBe(HttpStatusCode.Created);

        var duplicate = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/backlogs/{backlog.Id}/mappings",
            new { itemTypeName = "Story", workflowId = workflow.Id });
        duplicate.StatusCode.ShouldBe(HttpStatusCode.Conflict);
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>Seeds a project (default repository + backlog), a workflow, the backlog wiring (ADR 0013)
    /// and a backlog item, then creates and runs a task from the backlog item.</summary>
    private async Task<CreatedTask> CreateTaskAsync(HttpClient client, string yaml)
    {
        var projectResponse = await client.PostAsJsonAsync("/api/projects", new { name = "Integration project", description = "" });
        projectResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var project = await projectResponse.Content.ReadFromJsonAsync<ProjectDetail>();

        var workflowResponse = await client.PostAsJsonAsync("/api/workflows", new
        {
            name = $"Integration workflow {Guid.NewGuid():N}",
            description = "Created by the integration tests",
            version = "1.0",
            yaml,
        });
        workflowResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var workflow = await workflowResponse.Content.ReadFromJsonAsync<WorkflowDetail>();

        var backlog = project!.Backlogs.Single();
        var mappingResponse = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/backlogs/{backlog.Id}/mappings",
            new { itemTypeName = "Story", workflowId = workflow!.Id });
        mappingResponse.StatusCode.ShouldBe(HttpStatusCode.Created);

        var itemResponse = await client.PostAsJsonAsync(
            $"/api/projects/{project.Id}/backlogs/{backlog.Id}/items",
            new { title = "Integration backlog item", description = "Created by the integration tests" });
        itemResponse.StatusCode.ShouldBe(HttpStatusCode.Created);
        var item = await itemResponse.Content.ReadFromJsonAsync<BacklogItem>();

        var response = await client.PostAsJsonAsync("/api/tasks", new
        {
            projectId = project.Id,
            backlogItemId = item!.Id,
            title = "Integration task",
            description = "Created by the integration tests",
        });
        response.StatusCode.ShouldBe(HttpStatusCode.Created);

        var created = await response.Content.ReadFromJsonAsync<CreatedTask>();
        created.ShouldNotBeNull();
        return created!;
    }

    private async Task<RunDto> WaitForAsync(
        HttpClient client, CreatedTask created, Func<RunDto, bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(30);
        while (DateTime.UtcNow < deadline)
        {
            var response = await client.GetAsync($"/api/tasks/{created.Task.Id}/runs/latest");
            if (response.StatusCode == HttpStatusCode.OK)
            {
                var run = await response.Content.ReadFromJsonAsync<RunDto>();
                if (run is not null && condition(run))
                {
                    return run;
                }
            }

            await Task.Delay(50);
        }

        throw new TimeoutException("Run did not reach the expected state in time.");
    }

    private sealed record CreatedTask(TaskDto Task, Guid RunId, string RunState);

    private sealed record TaskDto(Guid Id, string Title, string Description, DateTimeOffset CreatedAt,
        Guid? ProjectId, Guid? WorkflowCatalogId, Guid? BacklogItemId,
        string? ProjectName, string? WorkflowName, string? WorkflowId, string? WorkflowTitle);

    private sealed record ProjectDetail(Guid Id, string Name, string Description, DateTimeOffset CreatedAt,
        ProjectRepositoryDto[] Repositories, ProjectBacklogDto[] Backlogs);

    private sealed record ProjectRepositoryDto(Guid Id, string Name, string SourceType, string Location,
        string? DefaultBranch, string? TokenEnvVar);

    private sealed record ProjectBacklogDto(Guid Id, string Name, string SourceType, string? BaseUrl,
        string? ProjectKey, string? TokenEnvVar, Guid[] RepositoryIds, Guid? DefaultWorkflowId);

    private sealed record BacklogItem(Guid Id, string? ExternalId, string ItemTypeName, string Title,
        string? Description, DateTimeOffset CreatedAt);

    private sealed record WorkflowDetail(Guid Id, string Name, string Description, string Version, string Yaml,
        string? WorkflowId, string? Title, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, RunGraphDto Graph);

    private sealed record RunDto(Guid Id, Guid TaskId, string State, string? CurrentNodeId,
        DateTimeOffset StartedAt, DateTimeOffset? CompletedAt, string? FinalOutput, string? ErrorMessage,
        RunGraphDto Graph, RunNodeDto[] Nodes, RunQuestionDto[] Questions);

    private sealed record RunGraphDto(string WorkflowId, string Title, string Description, string TriggerKind, RunGraphNodeDto[] Nodes, RunGraphEdgeDto[] Edges, string Mermaid);

    private sealed record RunGraphNodeDto(string Id, string Title, string Role, string State);

    private sealed record RunGraphEdgeDto(string From, string To, string? Label, bool IsLoop);

    private sealed record RunNodeDto(string NodeId, string State, int Iteration);

    private sealed record RunQuestionDto(Guid Id, string NodeId, string Prompt, string[] Choices,
        string Mode, string? Answer, bool AutoAnswered);

    private sealed record ValidationProblem(string[] Errors);

    private sealed record Resolution(Guid? WorkflowCatalogId, string? WorkflowName, string? WorkflowTitle, string? Error);
}
