namespace AgentFlowCode.Infrastructure;

using AgentFlowCode.Application;
using AgentFlowCode.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Dependency injection registration for the Infrastructure layer.
/// </summary>
public static class InfrastructureServiceCollectionExtensions
{
    /// <summary>
    /// Registers the EF Core store. <paramref name="provider"/> is
    /// "Sqlite" (default, single-user/dev) or "Postgres".
    /// </summary>
    public static IServiceCollection AddAgentFlowInfrastructure(
        this IServiceCollection services,
        string provider,
        string connectionString,
        Action<IServiceCollection>? configureLogging = null)
    {
        services.AddDbContextFactory<AgentFlowDbContext>(options =>
        {
            if (string.Equals(provider, "Postgres", StringComparison.OrdinalIgnoreCase))
            {
                options.UseNpgsql(connectionString);
            }
            else
            {
                options.UseSqlite(connectionString);
            }
        });

        // Singleton: every call opens its own DbContext via the factory, so it
        // is safe to use from background orchestration loops.
        services.AddSingleton<IRunPersistence, EfRunPersistence>();
        return services;
    }
}
