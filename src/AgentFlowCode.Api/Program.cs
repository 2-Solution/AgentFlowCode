namespace AgentFlowCode.Api;

using Serilog;

/// <summary>
/// Entry point of the AgentFlowCode API host.
/// </summary>
public partial class Program
{
    public static async Task Main(string[] args)
    {
        var host = Host.CreateDefaultBuilder(args)
            .UseSystemd()
            .UseWindowsService()
            .UseSerilog((context, services, loggerConfiguration) => loggerConfiguration
                .ReadFrom.Configuration(context.Configuration)
                .ReadFrom.Services(services)
                .Enrich.FromLogContext()
                .WriteTo.Console())
            .ConfigureWebHostDefaults(webBuilder => webBuilder.UseStartup<Startup>())
            .Build();
        if (args.Contains("--migrate-only"))
        {
            // A deploy tries the migration on a copy of the database first (ADR 0075); nothing else starts.
            Startup.Migrate(host.Services);
            return;
        }

        await host.RunAsync();
    }
}
