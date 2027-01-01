namespace AgentFlowCode.Infrastructure.Persistence;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

/// <summary>
/// Design-time factory for <see cref="AgentFlowDbContext"/>: used by
/// `dotnet ef migrations add/database update` without booting the API host.
/// The provider and connection string come from the environment so each
/// provider's migration assembly can be generated/applied separately
/// (ADR 0005): AGENTFLOW_DB_PROVIDER (see <see cref="DatabaseProvider.Names"/>, "Sqlite" by default) and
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
        DatabaseProvider.Use(options, provider, connectionString, isDesignTime: true);
        return new AgentFlowDbContext(options.Options);
    }
}
