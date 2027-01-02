namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// EF Core implementation of <see cref="IProjectStore"/>; aggregate loads
/// include the repositories, the backlogs and their repository links.
/// </summary>
public sealed class EfProjectStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IProjectStore
{
    public async Task<IReadOnlyList<Project>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var projects = await db.Projects.Include(p => p.Repositories).Include(p => p.Backlogs).AsSplitQuery().ToListAsync(cancellationToken);
        return projects.OrderByDescending(p => p.CreatedAt).ToList();
    }

    public async Task<Project?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Projects
            .Include(p => p.Repositories)
            .Include(p => p.Backlogs)
            .ThenInclude(b => b.Repositories)
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
    }

    public async Task AddAsync(Project project, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Projects.Add(project);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateBasicsAsync(Project project, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Projects.FirstOrDefaultAsync(p => p.Id == project.Id, cancellationToken);
        if (tracked is null)
        {
            throw new InvalidOperationException($"Project '{project.Id}' does not exist.");
        }

        tracked.Name = project.Name;
        tracked.Description = project.Description;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> UpdateAutomationSettingsAsync(
        Guid projectId, ProjectAutomationSettings settings, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        tracked.AutoCreateTasks = settings.AutoCreateTasks;
        tracked.RequiredItemState = settings.RequiredItemState;
        tracked.StartMode = settings.StartMode;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<ProjectDeleteResult> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var referenced = await db.Tasks.AnyAsync(t => t.ProjectId == id, cancellationToken);
        if (referenced)
        {
            return ProjectDeleteResult.ReferencedByTasks;
        }

        var tracked = await db.Projects.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (tracked is null)
        {
            return ProjectDeleteResult.NotFound;
        }

        db.Projects.Remove(tracked);
        await db.SaveChangesAsync(cancellationToken);
        return ProjectDeleteResult.Deleted;
    }

    public async Task<ProjectRepository?> GetRepositoryAsync(
        Guid projectId, Guid repositoryId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<ProjectRepository>()
            .FirstOrDefaultAsync(r => r.Id == repositoryId && r.ProjectId == projectId, cancellationToken);
    }

    public async Task AddRepositoryAsync(ProjectRepository repository, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Set<ProjectRepository>().Add(repository);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateRepositoryAsync(ProjectRepository repository, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Set<ProjectRepository>()
            .FirstOrDefaultAsync(r => r.Id == repository.Id, cancellationToken);
        if (tracked is null)
        {
            throw new InvalidOperationException($"Repository '{repository.Id}' does not exist.");
        }

        tracked.Name = repository.Name;
        tracked.SourceType = repository.SourceType;
        tracked.Location = repository.Location;
        tracked.DefaultBranch = repository.DefaultBranch;
        tracked.TokenEnvVar = repository.TokenEnvVar;
        tracked.ConnectionId = repository.ConnectionId;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteRepositoryAsync(
        Guid projectId, Guid repositoryId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Set<ProjectRepository>()
            .FirstOrDefaultAsync(r => r.Id == repositoryId && r.ProjectId == projectId, cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        // Not every database clears the links itself (ADR 0056).
        foreach (var backlog in await db.Set<ProjectBacklog>().Include(b => b.Repositories).Where(b => b.Repositories.Any(r => r.Id == repositoryId)).ToListAsync(cancellationToken))
        {
            backlog.Repositories.Remove(tracked);
        }

        db.Set<ProjectRepository>().Remove(tracked);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<ProjectBacklog?> GetBacklogAsync(
        Guid projectId, Guid backlogId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<ProjectBacklog>()
            .Include(b => b.Repositories)
            .FirstOrDefaultAsync(b => b.Id == backlogId && b.ProjectId == projectId, cancellationToken);
    }

    public async Task AddBacklogAsync(ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Set<ProjectBacklog>().Add(backlog);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateBacklogAsync(ProjectBacklog backlog, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Set<ProjectBacklog>()
            .Include(b => b.Repositories)
            .FirstOrDefaultAsync(b => b.Id == backlog.Id, cancellationToken);
        if (tracked is null)
        {
            throw new InvalidOperationException($"Backlog '{backlog.Id}' does not exist.");
        }

        tracked.Name = backlog.Name;
        tracked.SourceType = backlog.SourceType;
        tracked.BaseUrl = backlog.BaseUrl;
        tracked.ProjectKey = backlog.ProjectKey;
        tracked.TokenEnvVar = backlog.TokenEnvVar;
        tracked.ConnectionId = backlog.ConnectionId;
        tracked.DefaultWorkflowId = backlog.DefaultWorkflowId;
        tracked.WritesBack = backlog.WritesBack;
        tracked.ProcessId = backlog.ProcessId;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteBacklogAsync(
        Guid projectId, Guid backlogId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Set<ProjectBacklog>()
            .FirstOrDefaultAsync(b => b.Id == backlogId && b.ProjectId == projectId, cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        // Not every database does this itself (ADR 0056).
        foreach (var task in await db.Tasks.Where(t => t.BacklogId == backlogId).ToListAsync(cancellationToken))
        {
            task.BacklogId = null;
        }

        db.Set<ProjectBacklog>().Remove(tracked);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> SetBacklogRepositoriesAsync(
        Guid backlogId, IReadOnlyList<Guid> repositoryIds, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var backlog = await db.Set<ProjectBacklog>()
            .Include(b => b.Repositories)
            .FirstOrDefaultAsync(b => b.Id == backlogId, cancellationToken);
        if (backlog is null)
        {
            return false;
        }

        var repositories = await db.Set<ProjectRepository>()
            .Where(r => repositoryIds.Contains(r.Id) && r.ProjectId == backlog.ProjectId)
            .ToListAsync(cancellationToken);

        if (repositories.Count != repositoryIds.Distinct().Count())
        {
            // Some ids do not exist or do not belong to the backlog's project.
            return false;
        }

        backlog.Repositories.Clear();
        foreach (var repository in repositories)
        {
            backlog.Repositories.Add(repository);
        }

        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<BacklogItem>> ListBacklogItemsAsync(
        Guid backlogId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var items = await db.Set<BacklogItem>()
            .Where(i => i.BacklogId == backlogId)
            .ToListAsync(cancellationToken);
        return items.OrderBy(i => i.CreatedAt).ToList();
    }

    public async Task<BacklogItem?> GetBacklogItemAsync(
        Guid backlogItemId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<BacklogItem>()
            .FirstOrDefaultAsync(i => i.Id == backlogItemId, cancellationToken);
    }

    public async Task AddBacklogItemAsync(BacklogItem item, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Set<BacklogItem>().Add(item);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteBacklogItemAsync(
        Guid backlogItemId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Set<BacklogItem>()
            .FirstOrDefaultAsync(i => i.Id == backlogItemId, cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        db.Set<BacklogItem>().Remove(tracked);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<BacklogWorkflowMapping>> ListWorkflowMappingsAsync(
        Guid backlogId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var mappings = await db.Set<BacklogWorkflowMapping>()
            .Where(m => m.BacklogId == backlogId)
            .ToListAsync(cancellationToken);
        return mappings.OrderBy(m => m.ItemTypeName, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<BacklogWorkflowMapping?> AddWorkflowMappingAsync(
        BacklogWorkflowMapping mapping, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var duplicate = await db.Set<BacklogWorkflowMapping>()
            .AnyAsync(m => m.BacklogId == mapping.BacklogId
                && m.ItemTypeName == mapping.ItemTypeName, cancellationToken);
        if (duplicate)
        {
            return null;
        }

        db.Set<BacklogWorkflowMapping>().Add(mapping);
        await db.SaveChangesAsync(cancellationToken);
        return mapping;
    }

    public async Task<bool> DeleteWorkflowMappingAsync(
        Guid mappingId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Set<BacklogWorkflowMapping>()
            .FirstOrDefaultAsync(m => m.Id == mappingId, cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        db.Set<BacklogWorkflowMapping>().Remove(tracked);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<bool> SetWorkflowAssignmentAsync(
        Guid projectId, Guid? workflowId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.Projects.FirstOrDefaultAsync(p => p.Id == projectId, cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        tracked.DefaultWorkflowId = workflowId;
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<Guid?> ResolveWorkflowIdAsync(
        Guid backlogItemId, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var item = await db.Set<BacklogItem>()
            .FirstOrDefaultAsync(i => i.Id == backlogItemId, cancellationToken);
        if (item is null)
        {
            return null;
        }

        // Chosen for this item alone (ADR 0046); gone when the workflow was deleted.
        if (item.WorkflowId is { } own && await db.Workflows.AnyAsync(w => w.Id == own, cancellationToken))
        {
            return own;
        }

        var mappingWorkflowId = await db.Set<BacklogWorkflowMapping>()
            .Where(m => m.BacklogId == item.BacklogId && m.ItemTypeName == item.ItemTypeName)
            .Select(m => (Guid?)m.WorkflowId)
            .FirstOrDefaultAsync(cancellationToken);
        if (mappingWorkflowId is { } mapped)
        {
            return mapped;
        }

        // ADR 0020: the project's workflow assignment (its own custom
        // workflow or an assigned catalog workflow) outranks the backlog
        // default (the former "global default" of ADR 0013).
        var backlog = await db.Set<ProjectBacklog>()
            .Where(b => b.Id == item.BacklogId)
            .Select(b => new { b.ProjectId, b.DefaultWorkflowId })
            .FirstOrDefaultAsync(cancellationToken);
        if (backlog is null)
        {
            return null;
        }

        var projectWorkflowId = await db.Projects
            .Where(p => p.Id == backlog.ProjectId)
            .Select(p => p.DefaultWorkflowId)
            .FirstOrDefaultAsync(cancellationToken);
        if (projectWorkflowId is { } assigned
            && await db.Workflows.AnyAsync(w => w.Id == assigned, cancellationToken))
        {
            return assigned;
        }

        return backlog.DefaultWorkflowId;
    }
}
