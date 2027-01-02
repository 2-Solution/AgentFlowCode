namespace AgentFlowCode.Api.Controllers;

using System.Text.RegularExpressions;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Filesystem;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.WorkflowDerivation;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

/// <summary>
/// Project endpoints: CRUD for projects with their repositories and backlogs
/// incl. the source wiring (Jira, GitHub, GitLab, Azure DevOps, local Git) and the
/// backlog-repository links (ADR 0011). Credentials are stored by env
/// reference only (ADR 0012). Also carries the project workflow assignment,
/// the repo-derived workflow preview and the workflow export as backlog task
/// (ADR 0020).
/// </summary>
[ApiController]
[Route("api/projects")]
[Produces("application/json")]
public sealed partial class ProjectsController(
    IProjectStore store,
    IWorkflowStore workflowStore,
    IBacklogSourceFactory backlogSources,
    BacklogTaskAutomation taskAutomation,
    IRunPersistence runs,
    IRepositoryReader repositoryReader,
    Connections connections,
    Application.Processes.IProcessStore processes,
    IWorkflowRefiner workflowRefiner,
    WorkflowLoader workflowLoader,
    ILogger<ProjectsController> logger) : ControllerBase
{
    // ---------------------------------------------------------------- project

    /// <summary>List all projects.</summary>
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ProjectSummaryDto>), StatusCodes.Status200OK)]
    public async Task<IActionResult> List(CancellationToken cancellationToken)
    {
        var projects = await store.ListAsync(cancellationToken);
        return this.Ok(projects.Select(CatalogMapper.ToSummaryDto).ToList());
    }

    /// <summary>
    /// Create a project. By default exactly one repository and one backlog are
    /// created and linked; explicit inputs override the defaults.
    /// </summary>
    [HttpPost]
    [ProducesResponseType(typeof(ProjectDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Create([FromBody] CreateProjectRequest request, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Name is required.");
        }

        if (request.Repository is not null)
        {
            request = request with { Repository = Sorted(request.Repository) };
            this.ValidateRepositoryInput(request.Repository!, errors);
            request = request with { Repository = await this.ChooseAsync(null, request.Repository, errors, cancellationToken) };
        }

        if (request.Backlog is not null)
        {
            request = request with { Backlog = await this.ChooseAsync(null, request.Backlog, errors, cancellationToken) };
            ValidateBacklogInput(request.Backlog!, errors);
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var project = new Project
        {
            Name = request.Name.Trim(),
            Description = request.Description,
        };

        var repository = request.Repository is null ? null : ToDomain(request.Repository);
        var backlog = request.Backlog is null
            ? new ProjectBacklog { Name = $"{project.Name} backlog", SourceType = BacklogSourceType.Local }
            : ToDomain(request.Backlog);
        if (request.Backlog?.DefaultWorkflowId is { } workflowId && workflowId != Guid.Empty)
        {
            backlog.DefaultWorkflowId = workflowId;
        }

        project.Backlogs.Add(backlog);
        if (repository is not null)
        {
            project.Repositories.Add(repository);
            backlog.Repositories.Add(repository);
        }

        await store.AddAsync(project, cancellationToken);
        await connections.AdoptAsync(cancellationToken);
        logger.LogInformation("Created project {ProjectId} ({Name})", project.Id, project.Name);

        var created = await store.GetAsync(project.Id, cancellationToken);
        return this.CreatedAtAction(nameof(this.Get), new { id = project.Id }, CatalogMapper.ToDto(created!));
    }

    /// <summary>Get a project with repositories, backlogs and links.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ProjectDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var project = await store.GetAsync(id, cancellationToken);
        return project is null ? this.NotFound() : this.Ok(CatalogMapper.ToDto(project));
    }

    /// <summary>Update the project basics (name, description).</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(ProjectDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Update(
        Guid id, [FromBody] UpdateProjectRequest request, CancellationToken cancellationToken)
    {
        var project = await store.GetAsync(id, cancellationToken);
        if (project is null)
        {
            return this.NotFound();
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Name is required.");
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        project.Name = request.Name.Trim();
        project.Description = request.Description;
        await store.UpdateBasicsAsync(project, cancellationToken);
        return this.Ok(CatalogMapper.ToDto(project));
    }

    /// <summary>
    /// Sets the project's task automation rules (ADR 0023): whether new
    /// backlog items get a task attached by default, the internal item
    /// state that qualifies, and whether the attached task starts
    /// processing automatically or waits in the created state.
    /// </summary>
    [HttpPut("{id:guid}/automation-settings")]
    [ProducesResponseType(typeof(ProjectDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetAutomationSettings(
        Guid id, [FromBody] SaveAutomationSettingsRequest request, CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        if (!Enum.TryParse<BacklogItemState>(request.RequiredItemState, ignoreCase: true, out var requiredState))
        {
            errors.Add($"RequiredItemState '{request.RequiredItemState}' is not one of: open, inProgress, done, closed.");
        }

        if (!Enum.TryParse<TaskStartMode>(request.StartMode, ignoreCase: true, out var startMode))
        {
            errors.Add($"StartMode '{request.StartMode}' is not one of: manual, automatic.");
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        if (!await store.UpdateAutomationSettingsAsync(
                id, new ProjectAutomationSettings(request.AutoCreateTasks, requiredState, startMode), cancellationToken))
        {
            return this.NotFound();
        }

        var updated = await store.GetAsync(id, cancellationToken);
        return this.Ok(CatalogMapper.ToDto(updated!));
    }

    /// <summary>Delete a project (fails while tasks still reference it).</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var result = await store.DeleteAsync(id, cancellationToken);
        return result switch
        {
            ProjectDeleteResult.Deleted => this.NoContent(),
            ProjectDeleteResult.ReferencedByTasks => this.Conflict(new ValidationProblemDto(
                ["The project still has tasks and cannot be deleted."])),
            _ => this.NotFound(),
        };
    }

    // ------------------------------------------------------------ repositories

    /// <summary>Add a repository to the project.</summary>
    [HttpPost("{id:guid}/repositories")]
    [ProducesResponseType(typeof(ProjectRepositoryDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddRepository(
        Guid id, [FromBody] SaveRepositoryRequest request, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is null)
        {
            return this.NotFound();
        }

        var errors = new List<string>();
        request = Sorted(request);
        this.ValidateRepositoryInput(request, errors);
        request = await this.ChooseAsync(id, request, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var repository = ToDomain(request);
        repository.ProjectId = id;
        await store.AddRepositoryAsync(repository, cancellationToken);
        await connections.AdoptAsync(cancellationToken);
        return this.CreatedAtAction(nameof(this.Get), new { id }, CatalogMapper.ToDto(repository));
    }

    /// <summary>Update a repository of the project.</summary>
    [HttpPut("{id:guid}/repositories/{repositoryId:guid}")]
    [ProducesResponseType(typeof(ProjectRepositoryDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateRepository(
        Guid id, Guid repositoryId, [FromBody] SaveRepositoryRequest request, CancellationToken cancellationToken)
    {
        var repository = await store.GetRepositoryAsync(id, repositoryId, cancellationToken);
        if (repository is null)
        {
            return this.NotFound();
        }

        var errors = new List<string>();
        request = Sorted(request);
        this.ValidateRepositoryInput(request, errors);
        request = await this.ChooseAsync(id, request, errors, cancellationToken);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        repository.Name = request.Name.Trim();
        repository.SourceType = ParseRepositorySourceType(request.SourceType);
        repository.Location = request.Location.Trim();
        repository.DefaultBranch = NullIfEmpty(request.DefaultBranch);
        repository.TokenEnvVar = NullIfEmpty(request.TokenEnvVar);
        repository.ConnectionId = request.ConnectionId;
        await store.UpdateRepositoryAsync(repository, cancellationToken);
        await connections.AdoptAsync(cancellationToken);
        return this.Ok(CatalogMapper.ToDto(repository));
    }

    /// <summary>Remove a repository from the project (also removes its backlog links).</summary>
    [HttpDelete("{id:guid}/repositories/{repositoryId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteRepository(
        Guid id, Guid repositoryId, CancellationToken cancellationToken)
    {
        return await store.DeleteRepositoryAsync(id, repositoryId, cancellationToken)
            ? this.NoContent()
            : this.NotFound();
    }

    /// <summary>
    /// Asks the repository itself, with the token of its connection: "connected",
    /// "unreachable" or "no_branch" when its default branch is not there.
    /// </summary>
    [HttpGet("{id:guid}/repositories/{repositoryId:guid}/state")]
    [ProducesResponseType(typeof(ConnectionStateResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetRepositoryState(
        Guid id, Guid repositoryId, CancellationToken cancellationToken)
    {
        var repository = await store.GetRepositoryAsync(id, repositoryId, cancellationToken);
        if (repository is null)
        {
            return this.NotFound();
        }

        var state = await repositoryReader.ProblemAsync(RunRepository.Of(Guid.Empty, repository), cancellationToken) ?? "connected";
        return this.Ok(new ConnectionStateResponse(state));
    }

    // ---------------------------------------------------------------- backlogs

    /// <summary>Add a backlog to the project.</summary>
    [HttpPost("{id:guid}/backlogs")]
    [ProducesResponseType(typeof(ProjectBacklogDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AddBacklog(
        Guid id, [FromBody] SaveBacklogRequest request, CancellationToken cancellationToken)
    {
        var project = await store.GetAsync(id, cancellationToken);
        if (project is null)
        {
            return this.NotFound();
        }

        var errors = new List<string>();
        request = await this.ChooseAsync(id, request, errors, cancellationToken);
        ValidateBacklogInput(request, errors);
        ValidateRepositoryIds(project, request.RepositoryIds, errors);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var backlog = ToDomain(request);
        backlog.ProjectId = id;
        if (request.DefaultWorkflowId is { } defaultWorkflowId && defaultWorkflowId != Guid.Empty)
        {
            // The create form offers the ADR 0013 fallback workflow; honor it
            // (the mapping helper above only covers the shared fields).
            backlog.DefaultWorkflowId = defaultWorkflowId;
        }

        backlog.ProcessId = request.ProcessId is { } process && process != Guid.Empty ? process : null;
        await store.AddBacklogAsync(backlog, cancellationToken);
        await connections.AdoptAsync(cancellationToken);
        if (request.RepositoryIds is { Count: > 0 })
        {
            await store.SetBacklogRepositoriesAsync(backlog.Id, request.RepositoryIds, cancellationToken);
        }

        var created = await store.GetBacklogAsync(id, backlog.Id, cancellationToken);
        return this.CreatedAtAction(nameof(this.Get), new { id }, CatalogMapper.ToDto(created!));
    }

    /// <summary>Update a backlog of the project (wiring and repository links).</summary>
    [HttpPut("{id:guid}/backlogs/{backlogId:guid}")]
    [ProducesResponseType(typeof(ProjectBacklogDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> UpdateBacklog(
        Guid id, Guid backlogId, [FromBody] SaveBacklogRequest request, CancellationToken cancellationToken)
    {
        var project = await store.GetAsync(id, cancellationToken);
        var backlog = await store.GetBacklogAsync(id, backlogId, cancellationToken);
        if (project is null || backlog is null)
        {
            return this.NotFound();
        }

        var errors = new List<string>();
        request = await this.ChooseAsync(id, request, errors, cancellationToken);
        ValidateBacklogInput(request, errors);
        ValidateRepositoryIds(project, request.RepositoryIds, errors);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        backlog.Name = request.Name.Trim();
        backlog.SourceType = ParseBacklogSourceType(request.SourceType);
        backlog.BaseUrl = NullIfEmpty(request.BaseUrl);
        backlog.ProjectKey = NullIfEmpty(request.ProjectKey);
        backlog.TokenEnvVar = NullIfEmpty(request.TokenEnvVar);
        backlog.ConnectionId = request.ConnectionId;
        backlog.WritesBack = request.WritesBack ?? backlog.WritesBack;
        if (request.DefaultWorkflowId is { } defaultWorkflowId)
        {
            // Guid.Empty clears the default; a value must exist in the catalog.
            backlog.DefaultWorkflowId = defaultWorkflowId == Guid.Empty ? null : defaultWorkflowId;
        }

        if (request.ProcessId is { } process)
        {
            backlog.ProcessId = process == Guid.Empty ? null : process;
        }

        await store.UpdateBacklogAsync(backlog, cancellationToken);
        await connections.AdoptAsync(cancellationToken);

        if (request.RepositoryIds is not null)
        {
            await store.SetBacklogRepositoriesAsync(backlogId, request.RepositoryIds, cancellationToken);
        }

        var updated = await store.GetBacklogAsync(id, backlogId, cancellationToken);
        return this.Ok(CatalogMapper.ToDto(updated!));
    }

    /// <summary>Remove a backlog from the project.</summary>
    [HttpDelete("{id:guid}/backlogs/{backlogId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteBacklog(
        Guid id, Guid backlogId, CancellationToken cancellationToken)
    {
        return await store.DeleteBacklogAsync(id, backlogId, cancellationToken)
            ? this.NoContent()
            : this.NotFound();
    }

    // ------------------------------------------------------------ backlog items

    /// <summary>
    /// List the items of a backlog. Connected sources go through the task
    /// automation first (ADR 0023): items are mirrored into the local store
    /// keyed on (backlog, external id) and every qualifying item gets a task
    /// attached per the project's rules — the response reports the attached
    /// task per item.
    /// </summary>
    [HttpGet("{id:guid}/backlogs/{backlogId:guid}/items")]
    [ProducesResponseType(typeof(BacklogItemsResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListBacklogItems(
        Guid id, Guid backlogId, CancellationToken cancellationToken)
    {
        var backlog = await store.GetBacklogAsync(id, backlogId, cancellationToken);
        if (backlog is null)
        {
            return this.NotFound();
        }

        var result = await backlogSources.Create(backlog.SourceType).GetItemsAsync(backlog, cancellationToken);
        if (!result.Connected)
        {
            return this.Ok(new BacklogItemsResponse(
                false, result.State, result.Items.Select(CatalogMapper.ToDto).ToList()));
        }

        var project = await store.GetAsync(id, cancellationToken);
        if (project is null)
        {
            return this.NotFound();
        }

        var outcomes = await taskAutomation.SyncAsync(project, backlog, result, cancellationToken);
        var progress = await runs.ListProgressAsync(cancellationToken);
        var items = outcomes.Select(outcome => CatalogMapper.ToDto(outcome.Item) with
        {
            TaskId = outcome.TaskId,
            TaskState = outcome.TaskState?.ToString(),
            Run = outcome.TaskId is { } task ? RunMapper.ToDto(progress.GetValueOrDefault(task)) : null,
        }).ToList();
        return this.Ok(new BacklogItemsResponse(result.Connected, result.State, items));
    }

    /// <summary>Add an item to a backlog (local backlogs only this slice).</summary>
    [HttpPost("{id:guid}/backlogs/{backlogId:guid}/items")]
    [ProducesResponseType(typeof(BacklogItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddBacklogItem(
        Guid id, Guid backlogId, [FromBody] CreateBacklogItemRequest request, CancellationToken cancellationToken)
    {
        var backlog = await store.GetBacklogAsync(id, backlogId, cancellationToken);
        if (backlog is null)
        {
            return this.NotFound();
        }

        if (backlog.SourceType != BacklogSourceType.Local)
        {
            return this.Conflict(new ValidationProblemDto(
                ["Items can only be created in local backlogs; the others get them from their tracker."]));
        }

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return this.BadRequest(new ValidationProblemDto(["Title is required."]));
        }

        if (request.ParentId is { } parent && (await store.GetBacklogItemAsync(parent, cancellationToken))?.BacklogId != backlogId)
        {
            return this.BadRequest(new ValidationProblemDto(["An item can only be a part of another one of the same backlog."]));
        }

        var item = new BacklogItem
        {
            BacklogId = backlogId,
            ParentId = request.ParentId,
            ItemTypeName = string.IsNullOrWhiteSpace(request.ItemTypeName)
                ? "Story"
                : request.ItemTypeName.Trim(),
            Title = request.Title.Trim(),
            Description = request.Description,
        };
        await store.AddBacklogItemAsync(item, cancellationToken);
        return this.CreatedAtAction(nameof(this.ListBacklogItems), new { id, backlogId }, CatalogMapper.ToDto(item));
    }

    /// <summary>Remove an item from a backlog.</summary>
    [HttpDelete("{id:guid}/backlogs/{backlogId:guid}/items/{itemId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteBacklogItem(
        Guid id, Guid backlogId, Guid itemId, CancellationToken cancellationToken)
    {
        var backlog = await store.GetBacklogAsync(id, backlogId, cancellationToken);
        if (backlog is null)
        {
            return this.NotFound();
        }

        var item = await store.GetBacklogItemAsync(itemId, cancellationToken);
        if (item is null || item.BacklogId != backlogId)
        {
            return this.NotFound();
        }

        await store.DeleteBacklogItemAsync(itemId, cancellationToken);
        return this.NoContent();
    }

    // ------------------------------------------------------ workflow wiring

    /// <summary>List the workflow mappings of a backlog (item type -> workflow, ADR 0013).</summary>
    [HttpGet("{id:guid}/backlogs/{backlogId:guid}/mappings")]
    [ProducesResponseType(typeof(IReadOnlyList<BacklogWorkflowMappingDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListWorkflowMappings(
        Guid id, Guid backlogId, CancellationToken cancellationToken)
    {
        if (await store.GetBacklogAsync(id, backlogId, cancellationToken) is null)
        {
            return this.NotFound();
        }

        var mappings = await store.ListWorkflowMappingsAsync(backlogId, cancellationToken);
        var dtos = new List<BacklogWorkflowMappingDto>();
        foreach (var mapping in mappings)
        {
            var workflow = await workflowStore.GetAsync(mapping.WorkflowId, cancellationToken);
            dtos.Add(ToMappingDto(mapping, workflow));
        }

        return this.Ok(dtos);
    }

    /// <summary>Wire a backlog item type to a workflow (ADR 0013).</summary>
    [HttpPost("{id:guid}/backlogs/{backlogId:guid}/mappings")]
    [ProducesResponseType(typeof(BacklogWorkflowMappingDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> AddWorkflowMapping(
        Guid id, Guid backlogId, [FromBody] SaveBacklogWorkflowMappingRequest request, CancellationToken cancellationToken)
    {
        if (await store.GetBacklogAsync(id, backlogId, cancellationToken) is null)
        {
            return this.NotFound();
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.ItemTypeName))
        {
            errors.Add("ItemTypeName is required.");
        }

        var workflow = request.WorkflowId != default
            ? await workflowStore.GetAsync(request.WorkflowId, cancellationToken)
            : null;
        if (workflow is null)
        {
            errors.Add($"Workflow '{request.WorkflowId}' does not exist in the catalog.");
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var mapping = await store.AddWorkflowMappingAsync(new BacklogWorkflowMapping
        {
            BacklogId = backlogId,
            ItemTypeName = request.ItemTypeName.Trim(),
            WorkflowId = request.WorkflowId,
        }, cancellationToken);

        return mapping is null
            ? this.Conflict(new ValidationProblemDto(
                [$"Item type '{request.ItemTypeName}' is already wired to a workflow on this backlog."]))
            : this.CreatedAtAction(nameof(this.ListWorkflowMappings), new { id, backlogId }, ToMappingDto(mapping, workflow));
    }

    /// <summary>Remove a workflow mapping from a backlog.</summary>
    [HttpDelete("{id:guid}/backlogs/{backlogId:guid}/mappings/{mappingId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> DeleteWorkflowMapping(
        Guid id, Guid backlogId, Guid mappingId, CancellationToken cancellationToken)
    {
        if (await store.GetBacklogAsync(id, backlogId, cancellationToken) is null)
        {
            return this.NotFound();
        }

        return await store.DeleteWorkflowMappingAsync(mappingId, cancellationToken)
            ? this.NoContent()
            : this.NotFound();
    }

    /// <summary>Show which workflow a backlog item resolves to for task creation (ADR 0013).</summary>
    [HttpGet("{id:guid}/backlogs/{backlogId:guid}/items/{itemId:guid}/workflow")]
    [ProducesResponseType(typeof(WorkflowResolutionDto), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ResolveItemWorkflow(
        Guid id, Guid backlogId, Guid itemId, CancellationToken cancellationToken)
    {
        var backlog = await store.GetBacklogAsync(id, backlogId, cancellationToken);
        if (backlog is null)
        {
            return this.NotFound();
        }

        var item = await store.GetBacklogItemAsync(itemId, cancellationToken);
        if (item is null || item.BacklogId != backlogId)
        {
            return this.NotFound();
        }

        var workflowId = await store.ResolveWorkflowIdAsync(itemId, cancellationToken);
        if (workflowId is not { } catalogId || await workflowStore.GetAsync(catalogId, cancellationToken) is not { } workflow)
        {
            return this.Ok(new WorkflowResolutionDto(
                null, null, null,
                $"No workflow is wired for items of type '{item.ItemTypeName}'"
                + " and no default workflow is set on the backlog."));
        }

        return this.Ok(new WorkflowResolutionDto(catalogId, workflow.Name, workflow.Title, null));
    }

    // ------------------------------------------- workflow assignment/derivation

    /// <summary>
    /// Sets the project's workflow assignment (ADR 0020): a catalog workflow
    /// (global or project-owned custom). Guid.Empty clears the assignment.
    /// </summary>
    [HttpPut("{id:guid}/workflow-assignment")]
    [ProducesResponseType(typeof(ProjectDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> SetWorkflowAssignment(
        Guid id, [FromBody] SaveWorkflowAssignmentRequest request, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is null)
        {
            return this.NotFound();
        }

        if (request.WorkflowId != Guid.Empty
            && await workflowStore.GetAsync(request.WorkflowId, cancellationToken) is null)
        {
            return this.BadRequest(new ValidationProblemDto(
                [$"Workflow '{request.WorkflowId}' does not exist in the catalog."]));
        }

        await store.SetWorkflowAssignmentAsync(
            id, request.WorkflowId == Guid.Empty ? null : request.WorkflowId, cancellationToken);
        var updated = await store.GetAsync(id, cancellationToken);
        return this.Ok(CatalogMapper.ToDto(updated!));
    }

    /// <summary>
    /// Adopts a workflow YAML as the project's own custom workflow and
    /// assigns it (ADR 0020): the definition enters the catalog scoped to
    /// the project and becomes the project's workflow assignment.
    /// </summary>
    [HttpPost("{id:guid}/workflow")]
    [ProducesResponseType(typeof(AdoptWorkflowResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> AdoptWorkflow(
        Guid id, [FromBody] SaveProjectWorkflowRequest request, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is null)
        {
            return this.NotFound();
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Name is required.");
        }

        (WorkflowDefinitionModel? model, WorkflowGraph? graph) = (null, null);
        if (string.IsNullOrWhiteSpace(request.Yaml))
        {
            errors.Add("Yaml is required.");
        }
        else
        {
            try
            {
                (model, graph) = await workflowLoader.CheckAsync(request.Yaml, id, cancellationToken);
            }
            catch (WorkflowParseException ex)
            {
                errors.AddRange(ex.Errors);
            }
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var workflow = new Domain.WorkflowDefinition
        {
            Name = request.Name.Trim(),
            Description = "Project custom workflow (ADR 0020).",
            Yaml = request.Yaml,
            ProjectId = id,
            WorkflowId = model!.Id,
            Title = model.Title,
        };
        await workflowStore.AddAsync(workflow, this.User.Identity?.Name, cancellationToken);
        await store.SetWorkflowAssignmentAsync(id, workflow.Id, cancellationToken);
        logger.LogInformation("Adopted workflow {WorkflowCatalogId} ({WorkflowId}) for project {ProjectId}",
            workflow.Id, model.Id, id);

        var updated = await store.GetAsync(id, cancellationToken);
        return this.CreatedAtAction(
            nameof(this.Get), new { id }, new AdoptWorkflowResponse(workflow.Id, CatalogMapper.ToDto(updated!)));
    }

    /// <summary>
    /// Derives a workflow preview from a repository of the project (ADR 0020):
    /// a deterministic heuristic scan of the repository directory below the
    /// configured root (ADR 0015), optionally refined by the configured
    /// inference server. The preview is not persisted.
    /// </summary>
    [HttpPost("{id:guid}/repositories/{repositoryId:guid}/workflow-preview")]
    [ProducesResponseType(typeof(WorkflowPreviewResponseDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PreviewRepositoryWorkflow(
        Guid id, Guid repositoryId, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is null)
        {
            return this.NotFound();
        }

        var repository = await store.GetRepositoryAsync(id, repositoryId, cancellationToken);
        if (repository is null)
        {
            return this.NotFound();
        }

        WorkflowDerivationResult derivation;
        try
        {
            using var files = await repositoryReader.FilesAsync(RunRepository.Of(Guid.Empty, repository), cancellationToken);
            derivation = new RepoWorkflowScanner(new RepoFileAccess(Options.Create(new FilesystemOptions { Root = Path.GetDirectoryName(files.Directory)! })))
                .Derive(Path.GetFileName(files.Directory));
        }
        catch (InvalidOperationException e)
        {
            return this.BadRequest(new ValidationProblemDto([e.Message]));
        }

        var refinement = await workflowRefiner.RefineAsync(derivation.Draft, derivation.Report, cancellationToken);
        var spec = refinement?.Spec ?? derivation.Draft;

        string? yaml = null;
        GraphDto? graph = null;
        if (spec.Nodes.Count > 0)
        {
            yaml = WorkflowYamlWriter.Write(spec);
            var parsed = workflowLoader.Validate(yaml);
            graph = RunMapper.ToGraphDto(parsed.Graph);
        }

        return this.Ok(new WorkflowPreviewResponseDto(
            spec.Nodes.Count > 0,
            spec,
            yaml,
            graph,
            derivation.Report.Select(entry => new WorkflowDerivationReportEntryDto(
                entry.File, entry.Signal, entry.Strength, entry.ProposedActionId, entry.ProposedTitle, entry.Note))
                .ToList(),
            refinement is not null,
            refinement?.Note));
    }

    /// <summary>
    /// Exports a workflow as a backlog task (ADR 0020): the task asks for
    /// maintaining the deterministic workflow as agent guidelines in the
    /// repository. No repository or filesystem write happens here — the
    /// backlog wiring (ADR 0013) processes the task in a run.
    /// </summary>
    [HttpPost("{id:guid}/backlogs/{backlogId:guid}/workflow-export")]
    [ProducesResponseType(typeof(BacklogItemDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ValidationProblemDto), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> ExportWorkflowTask(
        Guid id, Guid backlogId, [FromBody] ExportWorkflowTaskRequest request, CancellationToken cancellationToken)
    {
        var backlog = await store.GetBacklogAsync(id, backlogId, cancellationToken);
        if (backlog is null)
        {
            return this.NotFound();
        }

        if (backlog.SourceType != BacklogSourceType.Local)
        {
            return this.Conflict(new ValidationProblemDto(
                ["The workflow export can only be added to local backlogs; remote sources are not connected yet."]));
        }

        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Yaml))
        {
            errors.Add("Yaml is required.");
        }

        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var item = new BacklogItem
        {
            BacklogId = backlogId,
            ItemTypeName = "Task",
            Title = $"Maintain deterministic workflow guidelines: {request.Name.Trim()}",
            Description = "The deterministic workflow was derived and adopted in AgentFlowCode; "
                + "maintain it as agent guidelines in the repository (ADR 0020).\n\n"
                + "```yaml\n" + request.Yaml.Trim() + "\n```",
        };
        await store.AddBacklogItemAsync(item, cancellationToken);
        logger.LogInformation("Exported workflow as backlog item {BacklogItemId} in backlog {BacklogId}",
            item.Id, backlogId);

        return this.CreatedAtAction(nameof(this.ListBacklogItems), new { id, backlogId }, CatalogMapper.ToDto(item));
    }

    // ------------------------------------------------------------------ helpers

    private static BacklogWorkflowMappingDto ToMappingDto(
        BacklogWorkflowMapping mapping, Domain.WorkflowDefinition? workflow) => new(
        mapping.Id,
        mapping.BacklogId,
        mapping.ItemTypeName,
        mapping.WorkflowId,
        workflow?.Name,
        workflow?.Title);

    /// <summary>Takes address and token from the chosen connection (ADR 0055); errors say why it cannot be used.</summary>
    private async Task<SaveRepositoryRequest> ChooseAsync(Guid? projectId, SaveRepositoryRequest request, List<string> errors, CancellationToken cancellationToken)
    {
        ConnectionKind? kind = Enum.TryParse<ConnectionKind>(ParseRepositorySourceType(request.SourceType).ToString(), out var parsed) ? parsed : null;
        var connection = await connections.ChooseAsync(
            projectId, request.ConnectionId, kind, Connection.HostOf(request.Location), request.TokenEnvVar, this.User.IsInRole(Security.SessionAuthenticationHandler.AdminRole), errors, cancellationToken);
        return connection is null ? request with { ConnectionId = null } : request with { TokenEnvVar = connection.CredentialEnvVar };
    }

    private async Task<SaveBacklogRequest> ChooseAsync(Guid? projectId, SaveBacklogRequest request, List<string> errors, CancellationToken cancellationToken)
    {
        ConnectionKind? kind = Enum.TryParse<ConnectionKind>(ParseBacklogSourceType(request.SourceType).ToString(), out var parsed) ? parsed : null;
        if (request.ProcessId is { } process && process != Guid.Empty && (await processes.GetAsync(process, cancellationToken) is not { } found || (found.ProjectId is { } owner && owner != projectId)))
        {
            errors.Add("This process does not exist or belongs to another project.");
        }

        var connection = await connections.ChooseAsync(
            projectId, request.ConnectionId, kind, request.ConnectionId is null ? Connection.HostOf(request.BaseUrl) : null, request.TokenEnvVar, this.User.IsInRole(Security.SessionAuthenticationHandler.AdminRole), errors, cancellationToken);
        return connection is null ? request with { ConnectionId = null } : request with { BaseUrl = connection.Address, TokenEnvVar = connection.CredentialEnvVar };
    }

    /// <summary>The form has one entry for every other repository; its address tells whether that is a path on this server.</summary>
    private static SaveRepositoryRequest Sorted(SaveRepositoryRequest request) =>
        TryParseRepositorySourceType(request.SourceType, out var type) && type is RepositorySourceType.Git or RepositorySourceType.LocalGit
            ? request with { SourceType = (GitAddress.IsRemote(request.Location) ? RepositorySourceType.Git : RepositorySourceType.LocalGit).ToString() }
            : request;

    private void ValidateRepositoryInput(SaveRepositoryRequest request, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Repository name is required.");
        }

        if (!string.IsNullOrWhiteSpace(request.DefaultBranch) && !GitAddress.IsBranch(request.DefaultBranch.Trim()))
        {
            errors.Add("The default branch is no name of a branch.");
        }

        if (!TryParseRepositorySourceType(request.SourceType, out var type))
        {
            errors.Add($"Repository source type '{request.SourceType}' is not one of: {string.Join(", ", Enum.GetNames<RepositorySourceType>())}.");
            return;
        }

        var location = request.Location?.Trim() ?? string.Empty;
        if (location.Length == 0)
        {
            errors.Add("Repository location is required.");
        }
        else if (Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.UserInfo.Contains(':'))
        {
            errors.Add("The address must not contain a password; enter it at a connection.");
        }
        else if (type == RepositorySourceType.LocalGit)
        {
            if (!this.User.IsInRole(Security.SessionAuthenticationHandler.AdminRole))
            {
                errors.Add("Only an administrator names a repository on the server itself. Enter an address with https or ssh.");
            }

            if (location.IndexOf(':') is not (-1 or 1) || // "C:\\" is a path.
                 location.Split('/', '\\').Contains(".."))
            {
                errors.Add("Enter an address with https or ssh, or a path below the directory for repositories of the server.");
            }
        }

        if (type is RepositorySourceType.LocalGit or RepositorySourceType.Git && !string.IsNullOrWhiteSpace(request.TokenEnvVar))
        {
            errors.Add("A token environment variable only applies to repositories at a code host; choose a connection.");
        }
    }

    private static void ValidateBacklogInput(SaveBacklogRequest request, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Backlog name is required.");
        }

        if (!TryParseBacklogSourceType(request.SourceType, out var sourceType))
        {
            errors.Add($"Backlog source type '{request.SourceType}' is not one of: {string.Join(", ", Enum.GetNames<BacklogSourceType>())}.");
            return;
        }

        if (sourceType == BacklogSourceType.GitHub)
        {
            // The GitHub connector (ADR 0016) addresses the repository as
            // "owner/repo" in the project key; the base URL is optional
            // (defaults to https://api.github.com).
            if (!GithubRepositoryRegex().IsMatch(request.ProjectKey ?? string.Empty) && GithubBoard.Read(request.ProjectKey) is null)
            {
                errors.Add("A GitHub backlog needs a project key in the form 'owner/repo', or the address of a project board such as 'orgs/acme/projects/4'.");
            }

            return;
        }

        if (sourceType == BacklogSourceType.AzureDevOps)
        {
            // The Azure DevOps connector (ADR 0019) runs in one of two
            // modes: cloud (no base URL, project key "org/project" or
            // "org/project/team" against https://dev.azure.com) or Server
            // (absolute http(s) base URL, project key "project" or
            // "project/team").
            var isServerMode = !string.IsNullOrWhiteSpace(request.BaseUrl);
            if (isServerMode
                && (!Uri.TryCreate(request.BaseUrl.Trim(), UriKind.Absolute, out var serverUrl)
                    || (serverUrl.Scheme != Uri.UriSchemeHttp && serverUrl.Scheme != Uri.UriSchemeHttps)))
            {
                errors.Add("An Azure DevOps Server backlog needs an absolute http(s) connection URL.");
            }

            var keyPattern = isServerMode ? AzureDevOpsServerKeyRegex() : AzureDevOpsCloudKeyRegex();
            if (!keyPattern.IsMatch(request.ProjectKey ?? string.Empty))
            {
                errors.Add(isServerMode
                    ? "An Azure DevOps Server backlog needs a project key in the form 'project' or 'project/team'."
                    : "An Azure DevOps cloud backlog needs a project key in the form 'org/project' or 'org/project/team'.");
            }

            return;
        }

        if (sourceType == BacklogSourceType.GitLab && !GitLabProjectRegex().IsMatch(request.ProjectKey ?? string.Empty))
        {
            errors.Add("A GitLab backlog needs a project key in the form 'group/project'.");
        }

        if (sourceType == BacklogSourceType.Jira && !JiraProjectRegex().IsMatch(request.ProjectKey ?? string.Empty))
        {
            errors.Add("A Jira backlog needs the key of the project, such as 'SHOP'.");
        }

        var key = request.ProjectKey?.Trim() ?? string.Empty;
        var wrong = sourceType switch
        {
            BacklogSourceType.Gitea when !GithubRepositoryRegex().IsMatch(key) => "A Gitea or Forgejo backlog needs a project key in the form 'owner/repository'.",
            BacklogSourceType.Linear when !WordRegex().IsMatch(key) => "A Linear backlog needs the key of the team, such as 'ENG'.",
            BacklogSourceType.YouTrack when !WordRegex().IsMatch(key) => "A YouTrack backlog needs the id of the project, such as 'SHOP'.",
            BacklogSourceType.OpenProject or BacklogSourceType.Redmine when !WordRegex().IsMatch(key) => "The backlog needs the identifier of the project, as in its address, such as 'web-shop'.",
            BacklogSourceType.ServiceNow when !ServiceNowKeyRegex().IsMatch(key) => "A ServiceNow backlog needs a table, such as 'incident', or a table and a group, such as 'incident/Web team'.",
            BacklogSourceType.Webhook when string.IsNullOrWhiteSpace(request.TokenEnvVar) => "Choose the connection of the system that sends the tickets; its token lets them in.",
            _ => null,
        };
        if (wrong is not null)
        {
            errors.Add(wrong);
        }

        if (sourceType != BacklogSourceType.Local && (string.IsNullOrWhiteSpace(request.BaseUrl)
            ? Enum.TryParse<ConnectionKind>(sourceType.ToString(), out var kind) && new Connection { Kind = kind }.NeedsAddress
            : !Uri.TryCreate(request.BaseUrl.Trim(), UriKind.Absolute, out var server) || server.Scheme is not ("http" or "https")))
        {
            errors.Add($"Backlog source '{request.SourceType}' requires a connection URL.");
        }
    }

    [GeneratedRegex(@"^[^\s/]+(/[^\s/]+)+$")]
    private static partial Regex GitLabProjectRegex();

    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9_.-]*$")]
    private static partial Regex WordRegex();

    [GeneratedRegex(@"^[a-z][a-z0-9_]*(/[^/^]+)?$")]
    private static partial Regex ServiceNowKeyRegex();

    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9_]+$")]
    private static partial Regex JiraProjectRegex();

    [GeneratedRegex(@"^[^\s/]+/[^\s/]+$")]
    private static partial Regex GithubRepositoryRegex();

    [GeneratedRegex(@"^[^\s/]+/[^\s/]+(/[^\s/]+)?$")]
    private static partial Regex AzureDevOpsCloudKeyRegex();

    [GeneratedRegex(@"^[^\s/]+(/[^\s/]+)?$")]
    private static partial Regex AzureDevOpsServerKeyRegex();

    private static void ValidateRepositoryIds(Project? project, IReadOnlyList<Guid>? repositoryIds, List<string> errors)
    {
        if (repositoryIds is null || project is null)
        {
            return;
        }

        var known = project.Repositories.Select(r => r.Id).ToHashSet();
        foreach (var repositoryId in repositoryIds.Where(id => !known.Contains(id)))
        {
            errors.Add($"Repository '{repositoryId}' does not belong to this project.");
        }
    }

    private static ProjectRepository ToDomain(SaveRepositoryRequest request) => new()
    {
        Name = request.Name.Trim(),
        SourceType = ParseRepositorySourceType(request.SourceType),
        Location = request.Location.Trim(),
        DefaultBranch = NullIfEmpty(request.DefaultBranch),
        TokenEnvVar = NullIfEmpty(request.TokenEnvVar),
        ConnectionId = request.ConnectionId,
    };

    private static ProjectBacklog ToDomain(SaveBacklogRequest request) => new()
    {
        Name = request.Name.Trim(),
        SourceType = ParseBacklogSourceType(request.SourceType),
        BaseUrl = NullIfEmpty(request.BaseUrl),
        ProjectKey = NullIfEmpty(request.ProjectKey),
        TokenEnvVar = NullIfEmpty(request.TokenEnvVar),
        ConnectionId = request.ConnectionId,
        WritesBack = request.WritesBack ?? false,
    };

    private static RepositorySourceType ParseRepositorySourceType(string text) =>
        TryParseRepositorySourceType(text, out var value) ? value : default;

    private static bool TryParseRepositorySourceType(string? text, out RepositorySourceType value)
    {
        value = default;
        return text is not null && Enum.TryParse(text.Replace("-", ""), ignoreCase: true, out value) && Enum.IsDefined(value);
    }

    private static BacklogSourceType ParseBacklogSourceType(string text) =>
        TryParseBacklogSourceType(text, out var value) ? value : default;

    private static bool TryParseBacklogSourceType(string? text, out BacklogSourceType value)
    {
        value = default;
        return text is not null && Enum.TryParse(text.Replace("-", ""), ignoreCase: true, out value) && Enum.IsDefined(value);
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
