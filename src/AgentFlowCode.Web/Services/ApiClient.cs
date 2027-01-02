namespace AgentFlowCode.Web.Services;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.WorkflowModeling;

/// <summary>Raised when the API rejects a workflow definition (HTTP 400).</summary>
public sealed class WorkflowValidationException(IReadOnlyList<string> errors)
    : Exception(string.Join(" | ", errors))
{
    public IReadOnlyList<string> Errors { get; } = errors;
}

/// <summary>
/// Typed HTTP client for the AgentFlowCode API.
/// </summary>
public sealed class ApiClient
{
    private readonly HttpClient http;

    public ApiClient(HttpClient http, SessionToken? session = null)
    {
        this.http = http;

        // The sign-in of a page is known before its services are created, so this does not wait.
        if (session?.GetAsync().GetAwaiter().GetResult() is { } token)
        {
            http.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        }
    }

    // ------------------------------------------------------------ users

    public async Task<UserDto> GetMeAsync(CancellationToken cancellationToken = default) =>
        (await http.GetFromJsonAsync<UserDto>("api/auth/me", cancellationToken))!;

    public async Task<IReadOnlyList<UserDto>> ListUsersAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<UserDto>>("api/users", cancellationToken) ?? [];

    public Task ChangePasswordAsync(ChangePasswordRequest request, CancellationToken cancellationToken = default) =>
        SendAsync(http.PostAsJsonAsync("api/auth/password", request, cancellationToken));

    public Task ChangeMeAsync(ChangeMeRequest request, CancellationToken cancellationToken = default) =>
        SendAsync(http.PutAsJsonAsync("api/auth/me", request, cancellationToken));

    public Task<TwoFactorKeyDto> StartTwoFactorAsync(PasswordRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<TwoFactorKeyDto>(http.PostAsJsonAsync("api/auth/two-factor", request, cancellationToken));

    public Task<EmergencyCodesDto> ConfirmTwoFactorAsync(TwoFactorCodeRequest request, CancellationToken cancellationToken = default) =>
        SendAsync<EmergencyCodesDto>(http.PostAsJsonAsync("api/auth/two-factor/confirm", request, cancellationToken));

    public Task EndTwoFactorAsync(PasswordRequest request, CancellationToken cancellationToken = default) =>
        SendAsync(http.PostAsJsonAsync("api/auth/two-factor/off", request, cancellationToken));

    public Task CreateUserAsync(CreateUserRequest request, CancellationToken cancellationToken = default) =>
        SendAsync(http.PostAsJsonAsync("api/users", request, cancellationToken));

    public Task UpdateUserAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken = default) =>
        SendAsync(http.PutAsJsonAsync($"api/users/{id}", request, cancellationToken));

    private static async Task<T> SendAsync<T>(Task<HttpResponseMessage> sending)
    {
        using var response = await sending;
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>())!;
    }

    private static async Task SendAsync(Task<HttpResponseMessage> sending)
    {
        using var response = await sending;
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    // ------------------------------------------------------------ the AI

    public async Task<ConversationDto> GetConversationAsync(CancellationToken cancellationToken = default) =>
        (await http.GetFromJsonAsync<ConversationDto>("api/assistant", cancellationToken))!;

    public Task SayAsync(SayRequest request, CancellationToken cancellationToken = default) =>
        SendAsync(http.PostAsJsonAsync("api/assistant/messages", request, cancellationToken));

    public Task DecideAsync(Guid suggestionId, bool yes, string? secret = null, CancellationToken cancellationToken = default) =>
        SendAsync(http.PostAsJsonAsync($"api/assistant/suggestions/{suggestionId}/{(yes ? "accept" : "decline")}", new AcceptRequest(secret), cancellationToken));

    public Task ForgetConversationAsync(CancellationToken cancellationToken = default) =>
        SendAsync(http.DeleteAsync("api/assistant", cancellationToken));

    public async Task<IReadOnlyList<AccessKeyDto>> ListAccessKeysAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<AccessKeyDto>>("api/access-keys", cancellationToken) ?? [];

    public async Task<AccessKeyCreatedDto> CreateAccessKeyAsync(CreateAccessKeyRequest request, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync("api/access-keys", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AccessKeyCreatedDto>(cancellationToken))!;
    }

    public Task RemoveAccessKeyAsync(Guid id, CancellationToken cancellationToken = default) =>
        SendAsync(http.DeleteAsync($"api/access-keys/{id}", cancellationToken));

    // ------------------------------------------------------------ catalog

    public async Task<IReadOnlyList<WorkflowSummaryDto>> ListWorkflowsAsync(CancellationToken cancellationToken = default)
    {
        var workflows = await http.GetFromJsonAsync<List<WorkflowSummaryDto>>("api/workflows", cancellationToken);
        return workflows ?? [];
    }

    public async Task<WorkflowDetailDto?> GetWorkflowAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync($"api/workflows/{id}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowDetailDto>(cancellationToken);
    }

    public async Task<WorkflowDetailDto> CreateWorkflowAsync(SaveWorkflowRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync("api/workflows", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowDetailDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while creating a workflow.");
    }

    public async Task<WorkflowDetailDto> UpdateWorkflowAsync(Guid id, SaveWorkflowRequest request, int basedOn, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync($"api/workflows/{id}?basedOn={basedOn}", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowDetailDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while updating a workflow.");
    }

    public async Task<IReadOnlyList<WorkflowRevisionDto>> ListWorkflowRevisionsAsync(Guid id, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<WorkflowRevisionDto>>($"api/workflows/{id}/revisions", cancellationToken) ?? [];

    public async Task<WorkflowRevisionDto> GetWorkflowRevisionAsync(Guid id, int number, CancellationToken cancellationToken = default) =>
        (await http.GetFromJsonAsync<WorkflowRevisionDto>($"api/workflows/{id}/revisions/{number}", cancellationToken))!;

    public async Task<WorkflowDetailDto> RestoreWorkflowRevisionAsync(Guid id, int number, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsync($"api/workflows/{id}/revisions/{number}/restore", null, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<WorkflowDetailDto>(cancellationToken))!;
    }

    /// <summary>Saves the moved cards of a workflow (ADR 0032).</summary>
    public async Task SaveWorkflowLayoutAsync(Guid id, IReadOnlyDictionary<string, double[]> layout, CancellationToken cancellationToken = default)
    {
        using var response = await http.PutAsJsonAsync($"api/workflows/{id}/layout", layout, cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteWorkflowAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await http.DeleteAsync($"api/workflows/{id}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            throw new WorkflowValidationException(["The workflow is still referenced by tasks and cannot be deleted."]);
        }

        response.EnsureSuccessStatusCode();
    }

    public async Task<WorkflowValidationDto> ValidateWorkflowAsync(string yaml, Guid? projectId = null, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync(projectId is { } p ? $"api/workflows/validate?projectId={p}" : "api/workflows/validate", new ValidateWorkflowRequest(yaml), cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowValidationDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty validation response.");
    }

    public async Task<WorkflowSpec?> GetWorkflowSpecAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync($"api/workflows/{id}/spec", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        // A stored workflow whose YAML does not convert to the structured
        // form answers 400 with validation problems; map them so callers can
        // show the errors instead of crashing (issue #2).
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowSpec>(cancellationToken);
    }

    public async Task<WorkflowDetailDto> UpdateWorkflowSpecAsync(Guid id, WorkflowSpec spec, int basedOn, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync($"api/workflows/{id}/spec?basedOn={basedOn}", spec, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowDetailDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while saving the workflow.");
    }

    public async Task<WorkflowRenderDto> RenderWorkflowSpecAsync(WorkflowSpec spec, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync("api/workflows/render", spec, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowRenderDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty render response.");
    }

    public async Task<IReadOnlyList<InferenceSystemDto>> ListInferenceSystemsAsync(CancellationToken cancellationToken = default)
    {
        var systems = await http.GetFromJsonAsync<List<InferenceSystemDto>>("api/inference-systems", cancellationToken);
        return systems ?? [];
    }

    public async Task<InferenceSystemDto> SaveInferenceSystemAsync(
        SaveInferenceSystemRequest request, Guid? id = null, CancellationToken cancellationToken = default)
    {
        var response = id is null
            ? await http.PostAsJsonAsync("api/inference-systems", request, cancellationToken)
            : await http.PutAsJsonAsync($"api/inference-systems/{id}", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<InferenceSystemDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while saving an inference server.");
    }

    public async Task DeleteInferenceSystemAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await http.DeleteAsync($"api/inference-systems/{id}", cancellationToken);
        response.EnsureSuccessStatusCode();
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

    public async Task<ProjectDetailDto> CreateProjectAsync(CreateProjectRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync("api/projects", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectDetailDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while creating a project.");
    }

    public async Task<ProjectDetailDto> UpdateProjectAsync(
        Guid id, UpdateProjectRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync($"api/projects/{id}", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectDetailDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while updating a project.");
    }

    /// <summary>Sets the project's task automation rules (ADR 0023).</summary>
    public async Task<ProjectDetailDto?> SetAutomationSettingsAsync(
        Guid id, SaveAutomationSettingsRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync($"api/projects/{id}/automation-settings", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectDetailDto>(cancellationToken);
    }

    public async Task<IReadOnlyList<Application.Execution.RunResultFile>> ListResultsAsync(Guid taskId, Guid runId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<Application.Execution.RunResultFile>>($"api/tasks/{taskId}/runs/{runId}/results", cancellationToken) ?? [];

    /// <summary>What a run changed in the code; null when there is nothing to show.</summary>
    public async Task<Application.Execution.CodeChange?> GetChangeAsync(Guid taskId, Guid runId, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync($"api/tasks/{taskId}/runs/{runId}/change", cancellationToken);
        response.EnsureSuccessStatusCode();
        return response.StatusCode == System.Net.HttpStatusCode.NoContent ? null : await response.Content.ReadFromJsonAsync<Application.Execution.CodeChange>(cancellationToken);
    }

    public async Task<IReadOnlyList<AgentSignInDto>> ListAgentsAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<AgentSignInDto>>("api/agents", cancellationToken) ?? [];

    public Task SaveAgentAccessAsync(string harness, SaveAgentAccessRequest request, CancellationToken cancellationToken = default) =>
        SendAsync(http.PutAsJsonAsync($"api/agents/{harness}/access", request, cancellationToken));

    public Task RemoveAgentAccessAsync(string harness, CancellationToken cancellationToken = default) =>
        SendAsync(http.DeleteAsync($"api/agents/{harness}/access", cancellationToken));

    public Task<InferenceStateDto?> GetInferenceStateAsync(Guid id, CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<InferenceStateDto>($"api/inference-systems/{id}/state", cancellationToken);

    public async Task<IReadOnlyList<string>> ListNotificationChannelsAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<string>>("api/notification-channels", cancellationToken) ?? [];

    public async Task<IReadOnlyList<RunnerDto>> ListRunnersAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<RunnerDto>>("api/runners", cancellationToken) ?? [];

    public Task<BuiltInRunnerDto?> GetBuiltInRunnerAsync(CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<BuiltInRunnerDto>("api/runners/built-in", cancellationToken);

    public async Task<RunnerCodeDto> CreateRunnerCodeAsync(CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsync("api/runners/codes", null, cancellationToken);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RunnerCodeDto>(cancellationToken))!;
    }

    public async Task SaveRunnerAsync(Guid id, SaveRunnerRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync($"api/runners/{id}", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteRunnerAsync(Guid id, CancellationToken cancellationToken = default) =>
        (await http.DeleteAsync($"api/runners/{id}", cancellationToken)).EnsureSuccessStatusCode();

    public async Task<ConnectionsResponse?> ListConnectionsAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<ConnectionsResponse>("api/connections", cancellationToken);

    public async Task<StageStateDto?> GetConnectionStateAsync(Guid id, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<StageStateDto>($"api/connections/{id}/state", cancellationToken);

    public async Task<ConnectionContentDto?> GetConnectionContentAsync(Guid id, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<ConnectionContentDto>($"api/connections/{id}/content", cancellationToken);

    /// <summary>What a tool server offers (ADR 0067).</summary>
    public async Task<IReadOnlyList<OfferedToolDto>> ListOfferedToolsAsync(Guid connectionId, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync($"api/connections/{connectionId}/tools", cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<OfferedToolDto>>(cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<ToolUseDto>> ListToolUsesAsync(Guid runId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<ToolUseDto>>($"api/runs/{runId}/tools", cancellationToken) ?? [];

    /// <returns>Its id.</returns>
    public async Task<Guid> SaveConnectionAsync(SaveConnectionRequest request, Guid? id, CancellationToken cancellationToken = default)
    {
        var response = id is null
            ? await http.PostAsJsonAsync("api/connections", request, cancellationToken)
            : await http.PutAsJsonAsync($"api/connections/{id}", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<PersonDto>(cancellationToken))!.Id;
    }

    /// <summary>Posts a message into a channel to see whether it works.</summary>
    public async Task TryChannelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsync($"api/connections/{id}/try", null, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteConnectionAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await http.DeleteAsync($"api/connections/{id}", cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task<ResponsibilitiesResponse?> ListResponsibilitiesAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<ResponsibilitiesResponse>("api/responsibilities", cancellationToken);

    public async Task SetResponsibilitiesAsync(Guid resourceId, IReadOnlyList<ResponsibilityDto> responsibilities, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync($"api/responsibilities/{resourceId}", responsibilities, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task<StagesResponse?> GetStagesAsync(Guid projectId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<StagesResponse>($"api/projects/{projectId}/stages", cancellationToken);

    public Task<NeedsYouDto?> GetNeedsYouAsync(CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<NeedsYouDto>("api/needs-you", cancellationToken);

    public Task<DashboardDto?> GetDashboardAsync(Guid? projectId, CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<DashboardDto>($"api/dashboard{(projectId is null ? string.Empty : $"?projectId={projectId}")}", cancellationToken);

    /// <summary>What runs on the stages, and the releases that were there, newest first.</summary>
    public Task<StagesResponse?> GetReleasesAsync(Guid projectId, Guid stageId, int take, CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<StagesResponse>($"api/projects/{projectId}/stages?onlyReleases=true&take={take}{(stageId == Guid.Empty ? string.Empty : $"&stageId={stageId}")}", cancellationToken);

    public async Task StartReleaseAsync(Guid projectId, Guid stageId, string? from, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsJsonAsync($"api/projects/{projectId}/stages/{stageId}/releases", new StartReleaseRequest(from), cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task<StageStateDto?> GetStageStateAsync(Guid projectId, Guid stageId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<StageStateDto>($"api/projects/{projectId}/stages/{stageId}/state", cancellationToken);

    /// <returns>Null when the program cannot be signed in from here.</returns>
    public Task<AgentLoginDto?> StartAgentLoginAsync(string harness) => LoginAsync(http.PostAsync($"api/agents/{harness}/sign-in", null));

    public Task<AgentLoginDto?> GetAgentLoginAsync(string harness) => LoginAsync(http.GetAsync($"api/agents/{harness}/sign-in"));

    public Task AnswerAgentLoginAsync(string harness, string text) => SendAsync(http.PostAsJsonAsync($"api/agents/{harness}/sign-in/input", new AgentLoginInput(text)));

    public Task StopAgentLoginAsync(string harness) => SendAsync(http.DeleteAsync($"api/agents/{harness}/sign-in"));

    public Task<AgentHostsDto?> GetAgentHostsAsync(CancellationToken cancellationToken = default) => http.GetFromJsonAsync<AgentHostsDto>("api/agent-hosts", cancellationToken);

    public Task AllowAgentHostAsync(string address) => SendAsync(http.PostAsJsonAsync("api/agent-hosts", new AgentHostRequest(address)));

    public Task RemoveAgentHostAsync(string address) => SendAsync(http.DeleteAsync($"api/agent-hosts?address={Uri.EscapeDataString(address)}"));

    private static async Task<AgentLoginDto?> LoginAsync(Task<HttpResponseMessage> asked)
    {
        using var answer = await asked;
        return answer.StatusCode == System.Net.HttpStatusCode.NotFound ? null : await answer.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<AgentLoginDto>();
    }

    public Task<HintsResponse?> GetHintsAsync(CancellationToken cancellationToken = default) => http.GetFromJsonAsync<HintsResponse>("api/help/hints", cancellationToken);

    public Task DecideHintAsync(Guid id, bool yes, string? secret = null) =>
        SendAsync(http.PostAsJsonAsync($"api/help/hints/{id}/{(yes ? "accept" : "decline")}", new AcceptRequest(secret)));

    public Task<HelpDto?> GetHelpAsync(CancellationToken cancellationToken = default) => http.GetFromJsonAsync<HelpDto>("api/help", cancellationToken);

    public Task SaveHelpAsync(SaveHelpRequest request) => SendAsync(http.PutAsJsonAsync("api/help", request));

    /// <param name="id">Null makes a new one.</param>
    public Task SaveHelpRuleAsync(Guid? id, SaveHelpRuleRequest request) =>
        SendAsync(id is null ? http.PostAsJsonAsync("api/help/rules", request) : http.PutAsJsonAsync($"api/help/rules/{id}", request));

    public Task DeleteHelpRuleAsync(Guid id) => SendAsync(http.DeleteAsync($"api/help/rules/{id}"));

    /// <param name="projectId">Null lists what is known about the person.</param>
    public async Task<IReadOnlyList<FactDto>> ListFactsAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<FactDto>>("api/facts", cancellationToken) ?? [];

    public Task SaveFactAsync(Guid? id, SaveFactRequest request) =>
        SendAsync(id is null ? http.PostAsJsonAsync("api/facts", request) : http.PutAsJsonAsync($"api/facts/{id}", request));

    public Task DeleteFactAsync(Guid id) => SendAsync(http.DeleteAsync($"api/facts/{id}"));

    public async Task<IReadOnlyList<DeviceDto>> ListDevicesAsync(CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<DeviceDto>>("api/devices", cancellationToken) ?? [];

    public Task SaveDeviceAsync(Guid? id, SaveDeviceRequest request) =>
        SendAsync(id is null ? http.PostAsJsonAsync("api/devices", request) : http.PutAsJsonAsync($"api/devices/{id}", request));

    public Task DeleteDeviceAsync(Guid id) => SendAsync(http.DeleteAsync($"api/devices/{id}"));

    public Task<ProcessesResponse?> GetProcessesAsync(CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<ProcessesResponse>("api/processes", cancellationToken);

    /// <param name="id">Null makes a new one.</param>
    public Task<ProcessDto> SaveProcessAsync(Guid? id, SaveProcessRequest request) =>
        ReadAsync<ProcessDto>(id is null ? http.PostAsJsonAsync("api/processes", request) : http.PutAsJsonAsync($"api/processes/{id}", request));

    public async Task DeleteProcessAsync(Guid id)
    {
        var response = await http.DeleteAsync($"api/processes/{id}");
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<PossibleMoveDto>> ListMovesAsync(Guid projectId, Guid backlogId, Guid itemId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<PossibleMoveDto>>($"api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}/moves", cancellationToken) ?? [];

    public Task<BacklogItemDto> MoveItemAsync(Guid projectId, Guid backlogId, Guid itemId, string to) =>
        ReadAsync<BacklogItemDto>(http.PostAsJsonAsync($"api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}/moves", new MoveItemRequest(to)));

    public Task<RecurringResponse?> GetRecurringAsync(Guid projectId, CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<RecurringResponse>($"api/projects/{projectId}/recurring", cancellationToken);

    /// <param name="id">Null makes a new one.</param>
    public Task<RecurringDto> SaveRecurringAsync(Guid projectId, Guid? id, SaveRecurringRequest request) =>
        ReadAsync<RecurringDto>(id is null ? http.PostAsJsonAsync($"api/projects/{projectId}/recurring", request) : http.PutAsJsonAsync($"api/projects/{projectId}/recurring/{id}", request));

    public Task<RecurringDto> DoRecurringNowAsync(Guid projectId, Guid id) =>
        ReadAsync<RecurringDto>(http.PostAsync($"api/projects/{projectId}/recurring/{id}/now", null));

    public async Task DeleteRecurringAsync(Guid projectId, Guid id) =>
        (await http.DeleteAsync($"api/projects/{projectId}/recurring/{id}")).EnsureSuccessStatusCode();

    public Task<StepTypesResponse?> GetStepTypesAsync(CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<StepTypesResponse>("api/step-types", cancellationToken);

    public async Task<StepTypeDto> SaveStepTypeAsync(string key, SaveStepTypeRequest request)
    {
        var response = await http.PutAsJsonAsync($"api/step-types/{Uri.EscapeDataString(key)}", request);
        await EnsureNotValidationProblemAsync(response);
        return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StepTypeDto>())!;
    }

    public async Task DeleteStepTypeAsync(string key)
    {
        var response = await http.DeleteAsync($"api/step-types/{Uri.EscapeDataString(key)}");
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task<StepTrialDto> TryStepTypeAsync(TryStepTypeRequest request, CancellationToken cancellationToken)
    {
        var response = await http.PostAsJsonAsync("api/step-types/try", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        return (await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<StepTrialDto>(cancellationToken))!;
    }

    public Task<StageTypesResponse?> GetStageTypesAsync(CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<StageTypesResponse>("api/stage-types", cancellationToken);

    public async Task SaveStageTypeAsync(StageTypeDto type, CancellationToken cancellationToken = default)
    {
        var response = type.Id == Guid.Empty
            ? await http.PostAsJsonAsync("api/stage-types", type, cancellationToken)
            : await http.PutAsJsonAsync($"api/stage-types/{type.Id}", type, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteStageTypeAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var response = await http.DeleteAsync($"api/stage-types/{id}", cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task SaveStageAsync(Guid projectId, StageDto stage, CancellationToken cancellationToken = default)
    {
        var response = stage.Id == Guid.Empty
            ? await http.PostAsJsonAsync($"api/projects/{projectId}/stages", stage, cancellationToken)
            : await http.PutAsJsonAsync($"api/projects/{projectId}/stages/{stage.Id}", stage, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
    }

    public async Task DeleteStageAsync(Guid projectId, Guid stageId, CancellationToken cancellationToken = default) =>
        (await http.DeleteAsync($"api/projects/{projectId}/stages/{stageId}", cancellationToken)).EnsureSuccessStatusCode();

    public async Task<ProjectRepositoryDto> AddRepositoryAsync(Guid projectId, SaveRepositoryRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync($"api/projects/{projectId}/repositories", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectRepositoryDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while adding a repository.");
    }

    public async Task DeleteRepositoryAsync(Guid projectId, Guid repositoryId, CancellationToken cancellationToken = default)
    {
        var response = await http.DeleteAsync($"api/projects/{projectId}/repositories/{repositoryId}", cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    /// <summary>Updates a repository of the project (issue #7: edit in the UI).</summary>
    public async Task<ProjectRepositoryDto> UpdateRepositoryAsync(
        Guid projectId, Guid repositoryId, SaveRepositoryRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync(
            $"api/projects/{projectId}/repositories/{repositoryId}", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectRepositoryDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while updating a repository.");
    }

    /// <summary>
    /// Lightweight connection-state probe for a repository row (issue #7):
    /// "connected", "unreachable" (localGit directory missing) or
    /// "not_checked" (repository types without a connector yet).
    /// </summary>
    /// <summary>All items as they are kept, also the closed ones; asks no tracker.</summary>
    public async Task<IReadOnlyList<BacklogItemDto>> ListKeptItemsAsync(Guid projectId, Guid backlogId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<BacklogItemDto>>($"api/projects/{projectId}/backlogs/{backlogId}/items/kept", cancellationToken) ?? [];

    public Task<BacklogItemDto> SaveBacklogItemAsync(Guid projectId, Guid backlogId, Guid itemId, SaveBacklogItemRequest request, CancellationToken cancellationToken = default) =>
        ReadAsync<BacklogItemDto>(http.PutAsJsonAsync($"api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}", request, cancellationToken));

    public Task<RunListDto?> ListRunsAsync(Guid? projectId, Application.RunListView view, int take, CancellationToken cancellationToken = default)
    {
        var query = new Dictionary<string, string?>
        {
            ["projectId"] = projectId?.ToString(), ["search"] = view.Search, ["state"] = view.State, ["project"] = view.Project, ["workflow"] = view.Workflow,
            ["sort"] = view.Sort, ["descending"] = view.Descending ? "true" : "false", ["take"] = take.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };
        return http.GetFromJsonAsync<RunListDto>("api/runs?" + string.Join('&', query.Where(q => q.Value is not null).Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value!)}")), cancellationToken);
    }

    public Task<BranchesResponse?> ListBranchesAsync(Guid projectId, Guid repositoryId, CancellationToken cancellationToken = default) =>
        http.GetFromJsonAsync<BranchesResponse>($"api/projects/{projectId}/repositories/{repositoryId}/branches", cancellationToken);

    public async Task<IReadOnlyList<RepositoryPullRequestsDto>> ListPullRequestsAsync(Guid projectId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<RepositoryPullRequestsDto>>($"api/projects/{projectId}/pull-requests", cancellationToken) ?? [];

    public async Task<ConnectionStateResponse?> GetRepositoryStateAsync(
        Guid projectId, Guid repositoryId, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync(
            $"api/projects/{projectId}/repositories/{repositoryId}/state", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ConnectionStateResponse>(cancellationToken);
    }

    public async Task<ProjectBacklogDto> AddBacklogAsync(Guid projectId, SaveBacklogRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync($"api/projects/{projectId}/backlogs", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectBacklogDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while adding a backlog.");
    }

    public async Task<ProjectBacklogDto> UpdateBacklogAsync(
        Guid projectId, Guid backlogId, SaveBacklogRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync($"api/projects/{projectId}/backlogs/{backlogId}", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectBacklogDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while updating a backlog.");
    }

    public async Task DeleteBacklogAsync(Guid projectId, Guid backlogId, CancellationToken cancellationToken = default)
    {
        var response = await http.DeleteAsync($"api/projects/{projectId}/backlogs/{backlogId}", cancellationToken);
        response.EnsureSuccessStatusCode();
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

    public async Task<BacklogItemDto> AddBacklogItemAsync(
        Guid projectId, Guid backlogId, CreateBacklogItemRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync($"api/projects/{projectId}/backlogs/{backlogId}/items", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BacklogItemDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while adding a backlog item.");
    }

    public async Task DeleteBacklogItemAsync(Guid projectId, Guid backlogId, Guid itemId, CancellationToken cancellationToken = default)
    {
        var response = await http.DeleteAsync($"api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}", cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<IReadOnlyList<BacklogWorkflowMappingDto>> ListWorkflowMappingsAsync(
        Guid projectId, Guid backlogId, CancellationToken cancellationToken = default)
    {
        var mappings = await http.GetFromJsonAsync<List<BacklogWorkflowMappingDto>>(
            $"api/projects/{projectId}/backlogs/{backlogId}/mappings", cancellationToken);
        return mappings ?? [];
    }

    public async Task<BacklogWorkflowMappingDto> AddWorkflowMappingAsync(
        Guid projectId, Guid backlogId, SaveBacklogWorkflowMappingRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync(
            $"api/projects/{projectId}/backlogs/{backlogId}/mappings", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BacklogWorkflowMappingDto>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while adding a workflow mapping.");
    }

    public async Task DeleteWorkflowMappingAsync(
        Guid projectId, Guid backlogId, Guid mappingId, CancellationToken cancellationToken = default)
    {
        var response = await http.DeleteAsync(
            $"api/projects/{projectId}/backlogs/{backlogId}/mappings/{mappingId}", cancellationToken);
        response.EnsureSuccessStatusCode();
    }

    public async Task<WorkflowResolutionDto?> ResolveTaskWorkflowAsync(
        Guid projectId, Guid backlogId, Guid itemId, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync(
            $"api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}/workflow", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowResolutionDto>(cancellationToken);
    }

    public async Task<WorkflowPreviewResponseDto?> PreviewRepositoryWorkflowAsync(
        Guid projectId, Guid repositoryId, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsync(
            $"api/projects/{projectId}/repositories/{repositoryId}/workflow-preview", content: null, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<WorkflowPreviewResponseDto>(cancellationToken);
    }

    public async Task<AdoptWorkflowResponse?> AdoptWorkflowAsync(
        Guid projectId, SaveProjectWorkflowRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync($"api/projects/{projectId}/workflow", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<AdoptWorkflowResponse>(cancellationToken);
    }

    public async Task<ProjectDetailDto?> SetWorkflowAssignmentAsync(
        Guid projectId, Guid workflowId, CancellationToken cancellationToken = default)
    {
        var response = await http.PutAsJsonAsync(
            $"api/projects/{projectId}/workflow-assignment", new SaveWorkflowAssignmentRequest(workflowId), cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<ProjectDetailDto>(cancellationToken);
    }

    public async Task<BacklogItemDto?> ExportWorkflowTaskAsync(
        Guid projectId, Guid backlogId, ExportWorkflowTaskRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync(
            $"api/projects/{projectId}/backlogs/{backlogId}/workflow-export", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound
            || response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<BacklogItemDto>(cancellationToken);
    }

    public Task<TaskCreatedResponse> StartBacklogRunAsync(Guid projectId, Guid backlogId, Guid workflowId, CancellationToken cancellationToken = default) =>
        ReadAsync<TaskCreatedResponse>(http.PostAsJsonAsync($"api/projects/{projectId}/backlogs/{backlogId}/runs", new StartBacklogRunRequest(workflowId, null), cancellationToken));

    public Task<BacklogItemDto> PlanItemAsync(Guid projectId, Guid backlogId, Guid itemId, PlanItemRequest request, CancellationToken cancellationToken = default) =>
        ReadAsync<BacklogItemDto>(http.PutAsJsonAsync($"api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}/plan", request, cancellationToken));

    public Task<BacklogItemDto> SetItemStateAsync(Guid projectId, Guid backlogId, Guid itemId, string state, CancellationToken cancellationToken = default) =>
        ReadAsync<BacklogItemDto>(http.PutAsJsonAsync($"api/projects/{projectId}/backlogs/{backlogId}/items/{itemId}/state", new SetItemStateRequest(state), cancellationToken));

    public async Task<IReadOnlyList<BacklogChangeDto>> ListBacklogChangesAsync(Guid projectId, Guid backlogId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<BacklogChangeDto>>($"api/projects/{projectId}/backlogs/{backlogId}/changes", cancellationToken) ?? [];

    public async Task<IReadOnlyList<BacklogProgressDto>> GetBacklogProgressAsync(Guid taskId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<BacklogProgressDto>>($"api/tasks/{taskId}/backlog", cancellationToken) ?? [];

    public async Task<BacklogPlanDto?> GetPlanAsync(Guid taskId, Guid runId, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync($"api/tasks/{taskId}/runs/{runId}/plan", cancellationToken);
        return response.StatusCode == System.Net.HttpStatusCode.NotFound ? null : await ReadAsync<BacklogPlanDto>(Task.FromResult(response));
    }

    public Task<BacklogPlanDto> SavePlanAsync(Guid taskId, Guid runId, IReadOnlyList<Application.Backlogs.PlanEntry> entries, CancellationToken cancellationToken = default) =>
        ReadAsync<BacklogPlanDto>(http.PutAsJsonAsync($"api/tasks/{taskId}/runs/{runId}/plan", new SavePlanRequest(entries), cancellationToken));

    private static async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sending)
    {
        var response = await sending;
        await EnsureNotValidationProblemAsync(response);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>() ?? throw new HttpRequestException("The server sent an empty answer.");
    }

    public async Task<TaskCreatedResponse> CreateTaskAsync(CreateTaskRequest request, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync("api/tasks", request, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        return await response.Content.ReadFromJsonAsync<TaskCreatedResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while creating a task.");
    }

    public async Task<IReadOnlyList<TaskDto>> ListTasksAsync(CancellationToken cancellationToken = default)
    {
        var tasks = await http.GetFromJsonAsync<List<TaskDto>>("api/tasks", cancellationToken);
        return tasks ?? [];
    }

    public async Task<TaskDto?> GetTaskAsync(Guid taskId, CancellationToken cancellationToken = default)
    {
        using var response = await http.GetAsync($"api/tasks/{taskId}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TaskDto>(cancellationToken);
    }

    /// <param name="runId">An older run; without it the latest.</param>
    public async Task<RunDto?> GetRunAsync(Guid taskId, Guid? runId = null, CancellationToken cancellationToken = default)
    {
        var response = await http.GetAsync($"api/tasks/{taskId}/runs/{runId?.ToString() ?? "latest"}", cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<RunDto>(cancellationToken);
    }

    public async Task<IReadOnlyList<RunStepDto>> ListRunStepsAsync(Guid taskId, Guid runId, CancellationToken cancellationToken = default) =>
        await http.GetFromJsonAsync<List<RunStepDto>>($"api/tasks/{taskId}/runs/{runId}/steps", cancellationToken) ?? [];

    /// <summary>Repeats the failed step; returns the reason when that is not possible.</summary>
    public async Task<string?> ResumeRunAsync(Guid taskId, Guid runId, CancellationToken cancellationToken = default)
    {
        using var response = await http.PostAsync($"api/tasks/{taskId}/runs/{runId}/resume", content: null, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDto>(cancellationToken);
            return problem?.Errors.Select(L.Of).FirstOrDefault() ?? L.T("The run cannot go on.");
        }

        response.EnsureSuccessStatusCode();
        return null;
    }

    public async Task<RunStartedResponse> StartRunAsync(Guid taskId, string? baseBranch = null, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsync($"api/tasks/{taskId}/runs{(string.IsNullOrWhiteSpace(baseBranch) ? string.Empty : "?baseBranch=" + Uri.EscapeDataString(baseBranch.Trim()))}", content: null, cancellationToken);
        await EnsureNotValidationProblemAsync(response);
        return await response.Content.ReadFromJsonAsync<RunStartedResponse>(cancellationToken)
            ?? throw new InvalidOperationException("Empty response while starting a run.");
    }

    /// <summary>
    /// Answers a question: a choice question with its choice, a free-text
    /// question (ADR 0024) with the typed answer. Returns null when the run
    /// is no longer active (409).
    /// </summary>
    public async Task<string?> AnswerQuestionAsync(
        Guid taskId, Guid runId, Guid questionId, string? choice, string? answer = null, CancellationToken cancellationToken = default)
    {
        var response = await http.PostAsJsonAsync(
            $"api/tasks/{taskId}/runs/{runId}/questions/{questionId}/answer",
            new AnswerQuestionRequest(choice, answer),
            cancellationToken);

        if (response.StatusCode == System.Net.HttpStatusCode.Conflict)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return answer ?? choice;
    }

    private static async Task EnsureNotValidationProblemAsync(HttpResponseMessage response)
    {
        if (response.StatusCode is System.Net.HttpStatusCode.BadRequest or System.Net.HttpStatusCode.Conflict)
        {
            var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDto>();
            throw new WorkflowValidationException(problem?.Errors.Select(L.Of).ToList() ?? [L.T("The request was rejected.")]);
        }
    }
}