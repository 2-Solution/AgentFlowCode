namespace AgentFlowCode.IntegrationTests;

using AgentFlowCode.Api;
using AgentFlowCode.Api.Assistant;
using AgentFlowCode.Api.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;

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

    /// <summary>Every client is signed in as an administrator; see <see cref="AnonymousClient"/>.</summary>
    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        if (!this.anonymous)
        {
            client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", this.session.Value);
        }
    }

    private readonly Lazy<string> session;
    private bool anonymous;

    /// <summary>One file also for the hosts WithWebHostBuilder derives, so the session holds there.</summary>
    private readonly string databaseFile = Path.Combine( Path.GetTempPath(), $"afc-{Guid.NewGuid():N}.db");

    public AgentFlowWebApplicationFactory() => this.session = new Lazy<string>(() => Task.Run(async () =>
    {
        var signIn = this.Services.GetRequiredService<SignInService>();
        await signIn.CreateAsync("tester", "Tess Tester", Password, isAdmin: true, CancellationToken.None);
        return (await signIn.SignInAsync("tester", Password, CancellationToken.None))!.Token;
    }).GetAwaiter().GetResult());

    public const string Password = "correct horse battery";

    public HttpClient AnonymousClient()
    {
        this.anonymous = true;
        try
        {
            return this.CreateClient();
        }
        finally
        {
            this.anonymous = false;
        }
    }

    /// <summary>Nothing of a test stays: thousands of left directories filled the temporary one (issue #130).</summary>
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        try
        {
            if (Directory.Exists(this.ReposRoot)) { Directory.Delete(this.ReposRoot, recursive: true); }
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            foreach (var file in Directory.GetFiles(Path.GetTempPath(), Path.GetFileName(this.databaseFile) + "*")) { File.Delete(file); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Something still holds it; no reason for a test to fail.
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(this.ReposRoot);

        // tools/test-databases.sh runs the same tests on the other databases (ADR 0056).
        var provider = Environment.GetEnvironmentVariable("AFC_TEST_DATABASE") is { Length: > 0 } other ? other : "Sqlite";
        builder.UseSetting("Database:Provider", provider);
        builder.UseSetting($"ConnectionStrings:{provider}", provider == "Sqlite" ? $"Data Source={this.databaseFile}"
            : $"{Environment.GetEnvironmentVariable("AFC_TEST_CONNECTION")};Database={Path.GetFileNameWithoutExtension(this.databaseFile).Replace('-', '_')}");
        builder.UseSetting("Filesystem:Root", this.ReposRoot);
        builder.UseSetting("Events:Seconds", "0"); // Tests look themselves.
        builder.UseSetting("Reach:Minutes", "0");
        builder.UseEnvironment("Development");

        // The tools of the AI call the API itself, and the test host has no port.
        builder.ConfigureTestServices(services => services.AddHttpClient(ToolRunner.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(p => ((TestServer)p.GetRequiredService<IServer>()).CreateHandler()));
    }
}
