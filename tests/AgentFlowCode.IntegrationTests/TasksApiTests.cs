namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AgentFlowCode.Application;
using Shouldly;
using Xunit;

/// <summary>End-to-end API tests: task creation, run orchestration and question answering over the real HTTP stack.</summary>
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
    public async Task CreateTask_WithInvalidYaml_ReturnsValidationProblems()
    {
        var client = this.factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/tasks", new
        {
            name = "Broken",
            description = "invalid",
            yaml = "kind: NotAWorkflow\nid: broken\nactions: []",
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

    [Fact]
    public async Task GetLatestRun_ForUnknownTask_ReturnsNotFound()
    {
        var client = this.factory.CreateClient();

        var response = await client.GetAsync($"/api/tasks/{Guid.NewGuid()}/runs/latest");

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    // ------------------------------------------------------------------ helpers

    private async Task<CreatedTask> CreateTaskAsync(HttpClient client, string yaml)
    {
        var response = await client.PostAsJsonAsync("/api/tasks", new
        {
            name = "Integration task",
            description = "Created by the integration tests",
            yaml,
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
}
