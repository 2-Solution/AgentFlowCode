namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

public sealed class EfConnectionStore(IDbContextFactory<AgentFlowDbContext> contextFactory) : IConnectionStore, IDisposable
{
    /// <summary>Two requests at once must not both create the same connection.</summary>
    private readonly SemaphoreSlim turn = new(1, 1);

    public async Task<IReadOnlyList<Connection>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<Connection>().AsNoTracking().OrderBy(c => c.Name).ToListAsync(cancellationToken);
    }

    public async Task<Connection?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<Connection>().AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
    }

    public async Task<IReadOnlyList<ConnectionUse>> ListUsesAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var projects = await db.Projects.AsNoTracking().Select(p => new { p.Id, p.Name }).ToDictionaryAsync(p => p.Id, p => p.Name, cancellationToken);
        var repositories = await db.Set<ProjectRepository>().Where(r => r.ConnectionId != null).Select(r => new { r.ConnectionId, r.Id, r.Name, r.ProjectId }).ToListAsync(cancellationToken);
        var backlogs = await db.Set<ProjectBacklog>().Where(b => b.ConnectionId != null).Select(b => new { b.ConnectionId, b.Id, b.Name, b.ProjectId }).ToListAsync(cancellationToken);
        var stages = await db.Set<ProjectStage>().Where(s => s.ConnectionId != null).Select(s => new { s.ConnectionId, s.Id, s.Name, s.ProjectId }).ToListAsync(cancellationToken);
        return
        [
            .. repositories.Select(r => new ConnectionUse(r.ConnectionId!.Value, ConnectionUseKind.Repository, r.Id, r.Name, r.ProjectId, projects[r.ProjectId])),
            .. backlogs.Select(b => new ConnectionUse(b.ConnectionId!.Value, ConnectionUseKind.Backlog, b.Id, b.Name, b.ProjectId, projects[b.ProjectId])),
            .. stages.Select(s => new ConnectionUse(s.ConnectionId!.Value, ConnectionUseKind.Stage, s.Id, s.Name, s.ProjectId, projects[s.ProjectId])),
        ];
    }

    public async Task SaveAsync(Connection connection, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.Entry(connection).State = await db.Set<Connection>().AnyAsync(c => c.Id == connection.Id, cancellationToken) ? EntityState.Modified : EntityState.Added;
        foreach (var repository in await db.Set<ProjectRepository>().Where(r => r.ConnectionId == connection.Id).ToListAsync(cancellationToken))
        {
            repository.TokenEnvVar = connection.CredentialEnvVar;
        }

        foreach (var backlog in await db.Set<ProjectBacklog>().Where(b => b.ConnectionId == connection.Id).ToListAsync(cancellationToken))
        {
            (backlog.BaseUrl, backlog.TokenEnvVar) = (connection.Address, connection.CredentialEnvVar);
        }

        foreach (var stage in await db.Set<ProjectStage>().Where(s => s.ConnectionId == connection.Id).ToListAsync(cancellationToken))
        {
            (stage.Target, stage.CredentialEnvVar) = (connection.Address, connection.CredentialEnvVar);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        if ((await this.ListUsesAsync(cancellationToken)).Any(u => u.ConnectionId == id))
        {
            return false;
        }

        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.Set<Connection>().Where(c => c.Id == id).ExecuteDeleteAsync(cancellationToken) > 0;
    }

    public async Task AdoptAsync(CancellationToken cancellationToken = default)
    {
        await this.turn.WaitAsync(cancellationToken);
        try
        {
            await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
            var all = await db.Set<Connection>().ToListAsync(cancellationToken);
            var made = new HashSet<Guid>();

            Guid Fitting(Guid projectId, ConnectionKind kind, string? address, string? credential, bool isRepository)
            {
                var wanted = new Connection { Kind = kind, Address = Normal(kind, address), CredentialEnvVar = credential };
                bool Fits(Connection c) => c.Kind == kind && c.CredentialEnvVar == credential
                    && (isRepository ? c.Host == wanted.Host : string.Equals(c.Address, wanted.Address, StringComparison.OrdinalIgnoreCase));
                var found = all.FirstOrDefault(c => c.IsFor(projectId) && Fits(c)) ?? all.FirstOrDefault(c => made.Contains(c.Id) && Fits(c));
                if (found is null)
                {
                    var name = wanted.Address is null ? Title(kind) : wanted.IsServer ? wanted.Address : $"{Title(kind)} {wanted.Host}";
                    wanted.Name = Enumerable.Range(1, int.MaxValue).Select(n => n == 1 ? name : $"{name} {n}")
                        .First(n => !all.Any(c => string.Equals(c.Name, n, StringComparison.OrdinalIgnoreCase)));
                    db.Add(wanted);
                    all.Add(wanted);
                    made.Add(wanted.Id);
                    found = wanted;
                }

                if (!found.IsFor(projectId))
                {
                    found.ProjectIds = [.. found.ProjectIds, projectId];
                }

                return found.Id;
            }

            // Backlogs first: their address is the more exact one, such as the collection of a DevOps Server.
            foreach (var backlog in await db.Set<ProjectBacklog>().Where(b => b.ConnectionId == null && b.SourceType != BacklogSourceType.Local).ToListAsync(cancellationToken))
            {
                backlog.ConnectionId = Fitting(backlog.ProjectId, Enum.Parse<ConnectionKind>(backlog.SourceType.ToString()), backlog.BaseUrl, backlog.TokenEnvVar, false);
            }

            foreach (var repository in await db.Set<ProjectRepository>().Where(r => r.ConnectionId == null && r.SourceType != RepositorySourceType.LocalGit && r.SourceType != RepositorySourceType.Git).ToListAsync(cancellationToken))
            {
                var server = Uri.TryCreate(repository.Location, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https" ? uri.GetLeftPart(UriPartial.Authority)
                    : Connection.HostOf(repository.Location) is { } host ? $"https://{host}" : null;
                repository.ConnectionId = Fitting(repository.ProjectId, Enum.Parse<ConnectionKind>(repository.SourceType.ToString()), server, repository.TokenEnvVar, true);
            }

            foreach (var stage in await db.Set<ProjectStage>().Where(s => s.ConnectionId == null && s.Target != null
                && (s.ReachedBy == StageReach.Ssh || s.ReachedBy == StageReach.Docker || s.ReachedBy == StageReach.Kubernetes)).ToListAsync(cancellationToken))
            {
                stage.ConnectionId = Fitting(stage.ProjectId, Enum.Parse<ConnectionKind>(stage.ReachedBy.ToString()), stage.Target, stage.CredentialEnvVar, false);
            }

            await db.SaveChangesAsync(cancellationToken);
        }
        finally
        {
            this.turn.Release();
        }
    }

    public void Dispose() => this.turn.Dispose();

    private static string Title(ConnectionKind kind) => kind == ConnectionKind.AzureDevOps ? "Azure DevOps" : kind.ToString();

    /// <summary>The address of the public service is no address of its own.</summary>
    private static string? Normal(ConnectionKind kind, string? address)
    {
        var text = string.IsNullOrWhiteSpace(address) ? null : address.Trim().TrimEnd('/');
        return text is null || (kind != ConnectionKind.Jira && Connection.HostOf(text) is { } host && host == new Connection { Kind = kind }.Host) ? null : text;
    }
}
