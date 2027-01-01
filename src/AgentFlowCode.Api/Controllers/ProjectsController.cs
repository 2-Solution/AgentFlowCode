namespace AgentFlowCode.Api.Controllers;

using System.Text.RegularExpressions;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Project endpoints: CRUD for projects with their repositories and backlogs
/// incl. the source wiring (Jira, GitHub, GitLab, Azure DevOps, local Git) and the
/// backlog-repository links (ADR 0011). Credentials are stored by env
/// reference only (ADR 0012).
/// </summary>
[ApiController]
[Route("api/projects")]
[Produces("application/json")]
public sealed partial class ProjectsController(
    IProjectStore store,
    IWorkflowStore workflowStore,
    IBacklogSourceFactory backlogSources,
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
            ValidateRepositoryInput(request.Repository, errors);
        }

        if (request.Backlog is not null)
        {
            ValidateBacklogInput(request.Backlog, errors);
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

        var repository = request.Repository is null
            ? new ProjectRepository { Name = $"{project.Name} repository", SourceType = RepositorySourceType.LocalGit }
            : ToDomain(request.Repository);
        var backlog = request.Backlog is null
            ? new ProjectBacklog { Name = $"{project.Name} backlog", SourceType = BacklogSourceType.Local }
            : ToDomain(request.Backlog);

        project.Repositories.Add(repository);
        project.Backlogs.Add(backlog);
        backlog.Repositories.Add(repository);

        await store.AddAsync(project, cancellationToken);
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
        ValidateRepositoryInput(request, errors);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var repository = ToDomain(request);
        repository.ProjectId = id;
        await store.AddRepositoryAsync(repository, cancellationToken);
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
        ValidateRepositoryInput(request, errors);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        repository.Name = request.Name.Trim();
        repository.SourceType = ParseRepositorySourceType(request.SourceType);
        repository.Location = request.Location.Trim();
        repository.DefaultBranch = NullIfEmpty(request.DefaultBranch);
        repository.TokenEnvVar = NullIfEmpty(request.TokenEnvVar);
        await store.UpdateRepositoryAsync(repository, cancellationToken);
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
        ValidateBacklogInput(request, errors);
        ValidateRepositoryIds(project, request.RepositoryIds, errors);
        if (errors.Count > 0)
        {
            return this.BadRequest(new ValidationProblemDto(errors));
        }

        var backlog = ToDomain(request);
        backlog.ProjectId = id;
        await store.AddBacklogAsync(backlog, cancellationToken);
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
        if (request.DefaultWorkflowId is { } defaultWorkflowId)
        {
            // Guid.Empty clears the default; a value must exist in the catalog.
            backlog.DefaultWorkflowId = defaultWorkflowId == Guid.Empty ? null : defaultWorkflowId;
        }

        await store.UpdateBacklogAsync(backlog, cancellationToken);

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

    /// <summary>List the items of a backlog. Remote sources report "not connected yet" (stub connectors).</summary>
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

        try
        {
            var result = await backlogSources.Create(backlog.SourceType).GetItemsAsync(backlog, cancellationToken);
            return this.Ok(new BacklogItemsResponse(
                result.Connected, result.State, result.Items.Select(CatalogMapper.ToDto).ToList()));
        }
        catch (ConnectorNotConnectedException)
        {
            return this.Ok(new BacklogItemsResponse(false, "not_connected_yet", []));
        }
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
                ["Items can only be created in local backlogs; remote sources are not connected yet."]));
        }

        if (string.IsNullOrWhiteSpace(request.Title))
        {
            return this.BadRequest(new ValidationProblemDto(["Title is required."]));
        }

        var item = new BacklogItem
        {
            BacklogId = backlogId,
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

    // ------------------------------------------------------------------ helpers

    private static BacklogWorkflowMappingDto ToMappingDto(
        BacklogWorkflowMapping mapping, Domain.WorkflowDefinition? workflow) => new(
        mapping.Id,
        mapping.BacklogId,
        mapping.ItemTypeName,
        mapping.WorkflowId,
        workflow?.Name,
        workflow?.Title);

    private static void ValidateRepositoryInput(SaveRepositoryRequest request, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            errors.Add("Repository name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Location))
        {
            errors.Add("Repository location is required.");
        }

        if (TryParseRepositorySourceType(request.SourceType, out _))
        {
            if (request.SourceType.Equals("localGit", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(request.TokenEnvVar))
            {
                errors.Add("A token environment variable only applies to github/gitlab/azureDevOps repositories.");
            }
        }
        else
        {
            errors.Add($"Repository source type '{request.SourceType}' is not one of: localGit, github, gitlab, azureDevOps.");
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
            errors.Add($"Backlog source type '{request.SourceType}' is not one of: jira, github, gitlab, local, azureDevOps.");
            return;
        }

        if (sourceType == BacklogSourceType.GitHub)
        {
            // The GitHub connector (ADR 0016) addresses the repository as
            // "owner/repo" in the project key; the base URL is optional
            // (defaults to https://api.github.com).
            if (!GithubRepositoryRegex().IsMatch(request.ProjectKey ?? string.Empty))
            {
                errors.Add("A GitHub backlog needs a project key in the form 'owner/repo'.");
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

        if (sourceType != BacklogSourceType.Local && string.IsNullOrWhiteSpace(request.BaseUrl))
        {
            errors.Add($"Backlog source '{request.SourceType}' requires a connection URL.");
        }
    }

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
    };

    private static ProjectBacklog ToDomain(SaveBacklogRequest request) => new()
    {
        Name = request.Name.Trim(),
        SourceType = ParseBacklogSourceType(request.SourceType),
        BaseUrl = NullIfEmpty(request.BaseUrl),
        ProjectKey = NullIfEmpty(request.ProjectKey),
        TokenEnvVar = NullIfEmpty(request.TokenEnvVar),
    };

    private static RepositorySourceType ParseRepositorySourceType(string text) =>
        TryParseRepositorySourceType(text, out var value) ? value : default;

    private static bool TryParseRepositorySourceType(string? text, out RepositorySourceType value)
    {
        value = default;
        return text is not null && Enum.TryParse(text.Replace("-", ""), ignoreCase: true, out value);
    }

    private static BacklogSourceType ParseBacklogSourceType(string text) =>
        TryParseBacklogSourceType(text, out var value) ? value : default;

    private static bool TryParseBacklogSourceType(string? text, out BacklogSourceType value)
    {
        value = default;
        return text is not null && Enum.TryParse(text.Replace("-", ""), ignoreCase: true, out value);
    }

    private static string? NullIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
