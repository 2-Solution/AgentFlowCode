namespace AgentFlowCode.IntegrationTests;

using AgentFlowCode.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

/// <summary>
/// Boots the real API over the in-memory test host. Each factory instance
/// gets its own throwaway SQLite database file and its own empty filesystem
/// root directory (ADR 0015), so tests stay isolated.
/// </summary>
public sealed class AgentFlowWebApplicationFactory : WebApplicationFactory<AgentFlowCode.Api.Program>
{
    /// <summary>Empty filesystem root the tests can place fixture repositories under.</summary>
    public string ReposRoot { get; } = Path.Combine(
        Path.GetTempPath(), $"agentflow-repos-{Guid.NewGuid():N}");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(this.ReposRoot);
        var databaseFile = Path.Combine(
            Path.GetTempPath(), $"agentflow-test-{Guid.NewGuid():N}.db");

        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("ConnectionStrings:Sqlite", $"Data Source={databaseFile}");
        builder.UseSetting("Filesystem:Root", this.ReposRoot);
        builder.UseEnvironment("Development");
    }
}
