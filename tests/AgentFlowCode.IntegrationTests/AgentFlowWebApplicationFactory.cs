namespace AgentFlowCode.IntegrationTests;

using AgentFlowCode.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>
/// Boots the real API over the in-memory test host. Each factory instance
/// gets its own throwaway SQLite database file, so tests stay isolated.
/// </summary>
public sealed class AgentFlowWebApplicationFactory : WebApplicationFactory<AgentFlowCode.Api.Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var databaseFile = Path.Combine(
            Path.GetTempPath(), $"agentflow-test-{Guid.NewGuid():N}.db");

        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Sqlite", $"Data Source={databaseFile}");
        builder.UseEnvironment("Development");
    }
}
