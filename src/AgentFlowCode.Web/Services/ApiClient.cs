namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Api.Contracts;

/// <summary>Raised when the API rejects a workflow definition (HTTP 400).</summary>
public sealed class WorkflowValidationException(IReadOnlyList<string> errors)
    : Exception(string.Join(" | ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// Typed HTTP client for the AgentFlowCode API.
/// </summary>
public sealed class ApiClient(HttpClient http)
{
    // ------------------------------------------------------------ catalog

    public async Task<IReadOnlyList<WorkflowSummaryDto>> ListWorkflowsAsync(CancellationToken cancellationToken = default)
    {
        var workflows = await http.GetFromJsonAsync<List<WorkflowSummaryDto>>("api/workflows", cancellationToken);
        return workflows ?? [];
    }

    public async Task<IReadOnlyList<ProjectSummaryDto>> ListProjectsAsync(CancellationToken cancellationToken = default)
    {
        var projects = await http.GetFromJsonAsync<List<ProjectSummaryDto>>("api/projects", cancellationToken);
        return projects ?? [];
    }

    public async Task<ProjectDetailDto?> GetProjectAsync(Guid projectId, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync($"api/projects/{projectId}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectDetailDto>(cancellationToken);
    }

    public async Task<BacklogItemsResponse?> ListBacklogItemsAsync(
        Guid projectId, Guid backlogId, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync($"api/projects/{projectId}/backlogs/{backlogId}/items", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BacklogItemsResponse>(cancellationToken);
    }

    public async Task<TaskCreatedResponse> CreateTaskAsync(CreateTaskRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync("api/tasks", request, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.BadRequest)
        {
            var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDto>(cancellationToken);
            throw new WorkflowValidationException(problem?.Errors ?? ["The workflow definition was rejected."]);
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TaskCreatedResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while creating a task.");
    }

    public async Task<IReadOnlyList<TaskDto>> ListTasksAsync(CancellationToken cancellationToken = default)
    {
        var tasks = await http.GetFromJsonAsync<List<TaskDto>>("api/tasks", cancellationToken);
        return tasks ?? [];
    }

    public async Task<RunDto?> GetLatestRunAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync($"api/tasks/{taskId}/runs/latest", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RunDto>(cancellationToken);
    }

    public async Task<RunStartedResponse> StartRunAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsync($"api/tasks/{taskId}/runs", content: null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RunStartedResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while starting a run.");
    }

    /// <summary>Answers a question. Returns null when the run is no longer active (409).</summary>
    public async Task<string?> AnswerQuestionAsync(
        Guid taskId, Guid runId, Guid questionId, string choice, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync(
            $"api/tasks/{taskId}/runs/{runId}/questions/{questionId}/answer",
            new AnswerQuestionRequest(choice),
            cancellationToken);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return choice;
    }
}
