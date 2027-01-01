namespace AgentFlowCode.Infrastructure.Persistence;

using AgentFlowCode.Application.Stores;
using AgentFlowCode.Domain;
using Microsoft.EntityFrameworkCore;

/// <summary>
/// EF Core implementation of <see cref="IInferenceSystemStore"/>.
/// </summary>
public sealed class EfInferenceSystemStore(IDbContextFactory<AgentFlowDbContext> contextFactory)
    : IInferenceSystemStore
{
    public async Task<IReadOnlyList<InferenceSystem>> ListAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var systems = await db.InferenceSystems.ToListAsync(cancellationToken);
        return systems.OrderBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    public async Task<InferenceSystem?> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.InferenceSystems.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
    }

    public async Task<InferenceSystem?> GetByNameAsync(string name, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        return await db.InferenceSystems.FirstOrDefaultAsync(
            s => s.Name == name, cancellationToken);
    }

    public async Task AddAsync(InferenceSystem system, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        db.InferenceSystems.Add(system);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task UpdateAsync(InferenceSystem system, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.InferenceSystems.FirstOrDefaultAsync(s => s.Id == system.Id, cancellationToken);
        if (tracked is null)
        {
            throw new InvalidOperationException($"Inference server '{system.Id}' does not exist.");
        }

        tracked.Name = system.Name;
        tracked.Type = system.Type;
        tracked.BaseUrl = system.BaseUrl;
        tracked.DefaultModel = system.DefaultModel;
        tracked.Models = system.Models;
        tracked.ApiKeyEnvVar = system.ApiKeyEnvVar;
        tracked.Notes = system.Notes;
        tracked.IsDefault = system.IsDefault;
        tracked.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var tracked = await db.InferenceSystems.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (tracked is null)
        {
            return false;
        }

        db.InferenceSystems.Remove(tracked);
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task ClearDefaultExceptAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using var db = await contextFactory.CreateDbContextAsync(cancellationToken);
        var others = await db.InferenceSystems
            .Where(s => s.Id != id && s.IsDefault)
            .ToListAsync(cancellationToken);
        foreach (var other in others)
        {
            other.IsDefault = false;
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
