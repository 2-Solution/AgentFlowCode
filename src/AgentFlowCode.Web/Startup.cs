namespace AgentFlowCode.Web;

using System.IO;
using AgentFlowCode.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Serilog;

/// <summary>
/// Real Startup class of the Blazor Server host: registers the API client
/// (typed HttpClient) and the SignalR run-event client, and enables server
/// interactivity for the pages.
/// </summary>
public sealed class Startup(IConfiguration configuration)
{
    public IConfiguration Configuration { get; } = configuration;

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddRazorComponents()
            .AddInteractiveServerComponents();

        // Persist the Data Protection keys (antiforgery tokens, circuit
        // authentication) outside the container filesystem: without this,
        // every container restart regenerates the key ring and interactive
        // forms/POSTs fail with "key not found in key ring" until the
        // browser reloads (ADR 0004).
        var dataProtectionPath = this.Configuration.GetValue<string>("DataProtection:Path")
            ?? Path.Combine(Path.GetTempPath(), "agentflowcode-keys");
        services.AddDataProtection()
            .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath))
            .SetApplicationName("AgentFlowCode.Web");

        var apiBaseUrl = this.Configuration.GetValue<string>("Api:BaseUrl")
            ?? "http://localhost:5000";

        services.AddHttpClient<ApiClient>(client =>
        {
            client.BaseAddress = new Uri(apiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        services.AddSingleton(new RunEventClientOptions(apiBaseUrl));
        services.AddSingleton<RunEventClient>();
    }

    public void Configure(IApplicationBuilder app, IWebHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        app.UseStaticFiles();
        app.UseRouting();
        app.UseAntiforgery();

        app.UseEndpoints(endpoints =>
        {
            endpoints.MapRazorComponents<Components.App>()
                .AddInteractiveServerRenderMode();
        });
    }
}
