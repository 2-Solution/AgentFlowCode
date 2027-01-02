namespace AgentFlowCode.Api.Controllers;

using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Mvc;

/// <summary>What happens in the repositories of a project: branches and pull requests (ADR 0061).</summary>
[ApiController]
[Route("api/projects/{id:guid}")]
[Produces("application/json")]
public sealed class ProjectWorkController(IProjectStore store, IRunPersistence runs, IRepositoryBranches branches, PullRequestDesk pullRequests) : ControllerBase
{
    [HttpGet("repositories/{repositoryId:guid}/branches")]
    [ProducesResponseType(typeof(BranchesResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Branches(Guid id, Guid repositoryId, CancellationToken cancellationToken)
    {
        if (await store.GetRepositoryAsync(id, repositoryId, cancellationToken) is not { } repository)
        {
            return this.NotFound();
        }

        var all = await runs.ListProjectRunsAsync(id, cancellationToken);
        try
        {
            var working = all.Where(r => r.State is not (RunState.Completed or RunState.Failed)).Select(r => r.RunId).ToList();
            var found = await branches.ListAsync(RunRepository.Of(Guid.Empty, repository), working, cancellationToken);
            return this.Ok(new BranchesResponse([.. found.Select(b => new BranchDto(
                b.Name, b.Commit, b.Subject, b.Author, b.At, b.Ahead, b.Behind, b.IsDefault, b.IsPushed, RunOf(all, b.Name)))]));
        }
        catch (InvalidOperationException e)
        {
            return this.Ok(new BranchesResponse([], e.Message));
        }
    }

    /// <summary>The pull requests of all repositories of the project.</summary>
    [HttpGet("pull-requests")]
    [ProducesResponseType(typeof(IReadOnlyList<RepositoryPullRequestsDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> PullRequests(Guid id, CancellationToken cancellationToken)
    {
        if (await store.GetAsync(id, cancellationToken) is not { } project)
        {
            return this.NotFound();
        }

        var all = await runs.ListProjectRunsAsync(id, cancellationToken);
        return this.Ok(await Task.WhenAll(project.Repositories.Select(async repository =>
        {
            var page = await pullRequests.ReadAsync(repository, cancellationToken);
            return new RepositoryPullRequestsDto(repository.Id, repository.Name, [.. page.PullRequests.Select(p => ToDto(p, all))], page.Problem, page.HasNone);
        })));
    }

    private static PullRequestDto ToDto(PullRequestView view, IReadOnlyList<ProjectRun> runs)
    {
        var (info, checks, review) = view;
        return new PullRequestDto(
            info.Id, info.Title, info.Url, info.Author, info.From, info.To, info.State.ToString(), info.IsDraft, info.Changed,
            checks?.State.ToString(), checks?.Details, review?.State.ToString(), review?.People, info.HasConflicts, RunOf(runs, info.From));
    }

    /// <summary>The name of the branch tells the run.</summary>
    private static WorkRunDto? RunOf(IReadOnlyList<ProjectRun> runs, string branch) =>
        branch.StartsWith("agentflow/", StringComparison.Ordinal) && runs.FirstOrDefault(r => RepositoryBranch.Of(r.RunId) == branch) is { } run
            ? new WorkRunDto(run.TaskId, run.Title, run.State.ToString()) : null;
}
