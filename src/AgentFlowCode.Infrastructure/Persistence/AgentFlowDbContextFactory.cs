namespace AgentFlowCode.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

/// <summary>
/// Design-time factory for <see cref="AgentFlowDbContext"/>: used by
/// `dotnet ef migrations add/database update` without booting the API host.
/// The provider and connection string come from the environment so each
/// provider's migration assembly can be generated/applied separately
/// (ADR 0005): AGENTFLOW_DB_PROVIDER ("Sqlite" default or "Postgres") and
/// AGENTFLOW_DB_CONNECTION (defaults to a throwaway SQLite file).
/// </summary>
public sealed class AgentFlowDbContextFactory : IDesignTimeDbContextFactory<AgentFlowDbContext>
{
    public AgentFlowDbContext CreateDbContext(string[] args)
    {
        var provider = Environment.GetEnvironmentVariable("AGENTFLOW_DB_PROVIDER") ?? "Sqlite";
        var connectionString = Environment.GetEnvironmentVariable("AGENTFLOW_DB_CONNECTION")
            ?? "Data Source=design-time-placeholder.db";

        var options = new DbContextOptionsBuilder<AgentFlowDbContext>();
        if (provider.Equals("Postgres", StringComparison.OrdinalIgnoreCase))
        {
            options.UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsAssembly("AgentFlowCode.Migrations.Npgsql"));
        }
        else
        {
            options.UseSqlite(
                connectionString,
                sqlite => sqlite.MigrationsAssembly("AgentFlowCode.Migrations.Sqlite"));
        }

        return new AgentFlowDbContext(options.Options);
    }
}
