namespace AgentFlowCode.Web;

using Microsoft.AspNetCore.Components;
using System.IO;
using AgentFlowCode.Web.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Localization;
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
            .AddInteractiveServerComponents().AddHubOptions(o => o.MaximumReceiveMessageSize = 512 * 1024);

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

        WebSignIn.Add(services, this.Configuration);
        services.AddHttpClient(WebSignIn.ApiClientName, client =>
        {
            client.BaseAddress = new Uri(apiBaseUrl);
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        // Created in the scope of the page, so it speaks for the person there.
        services.AddScoped<NeedsYou>();
        services.AddScoped(provider => new ApiClient(
            new HttpClient(new ApiCalls(provider.GetRequiredService<IHttpMessageHandlerFactory>().CreateHandler(WebSignIn.ApiClientName), provider.GetRequiredService<NavigationManager>()), disposeHandler: false)
            {
                BaseAddress = new Uri(apiBaseUrl), Timeout = Timeout.InfiniteTimeSpan, // ApiCalls ends them.
            },
            provider.GetRequiredService<SessionToken>()));

        services.AddSingleton(new RunEventClientOptions(apiBaseUrl));
        services.AddScoped<RunEventClient>();
    }

    public void Configure(IApplicationBuilder app, IWebHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        // The choice of the person, else the browser's (ADR 0073); the pages keep it while they are open.
        app.UseRequestLocalization(options =>
        {
            options.SupportedCultures = options.SupportedUICultures = [.. L.Languages];
            options.DefaultRequestCulture = new RequestCulture(L.Languages[0]);
            options.RequestCultureProviders = [new CookieRequestCultureProvider(), new AcceptLanguageHeaderRequestCultureProvider()];
        });
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseAntiforgery();

        app.UseEndpoints(endpoints =>
        {
            // Every version of a file has an address of its own: a browser must never
            // show new pages with the styles and scripts it kept from before an update.
            endpoints.MapStaticAssets();
            endpoints.MapRazorComponents<Components.App>()
                .AddInteractiveServerRenderMode()
                .WithStaticAssets()
                .RequireAuthorization();
            WebSignIn.Map(endpoints);
            ResultPages.Map(endpoints);
        });
    }
}
