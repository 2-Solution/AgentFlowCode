namespace AgentFlowCode.Api;

using AgentFlowCode.Api.Assistant;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Assistant;
using AgentFlowCode.Application.Users;
using AgentFlowCode.Infrastructure.Backlogs;
using AgentFlowCode.Infrastructure.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using AgentFlowCode.Api.Controllers;
using AgentFlowCode.Infrastructure.Agents;
using AgentFlowCode.Infrastructure.Distribution;
using AgentFlowCode.Api.Filesystem;
using AgentFlowCode.Api.Hubs;
using AgentFlowCode.Api.Services;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Infrastructure.Stages;
using AgentFlowCode.Application.WorkflowDerivation;
using AgentFlowCode.Domain;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Infrastructure;
using AgentFlowCode.Infrastructure.Notifications;
using AgentFlowCode.Infrastructure.Persistence;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Serilog;

/// <summary>
/// Real Startup class: wires Infrastructure, Application services, SignalR,
/// Swagger and the REST pipeline.
/// </summary>
public sealed class Startup(IConfiguration configuration)
{
    public IConfiguration Configuration { get; } = configuration;

    public void ConfigureServices(IServiceCollection services)
    {
        services.AddControllers()
            .AddJsonOptions(options => options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase);
        // Everything needs a sign-in; what does not says so itself (ADR 0040).
        services.Configure<SignInOptions>(this.Configuration.GetSection(SignInOptions.SectionName));
        services.Configure<LdapOptions>(this.Configuration.GetSection(LdapOptions.SectionName));
        services.AddSingleton<IUserStore, EfUserStore>();
        services.AddSingleton<ILdapDirectory, LdapDirectory>();
        services.AddSingleton<SignInService>();
        services.AddSingleton<IAccessKeyStore, EfAccessKeyStore>();
        services.AddAuthentication(SessionAuthenticationHandler.SchemeName)
            .AddScheme<AuthenticationSchemeOptions, SessionAuthenticationHandler>(SessionAuthenticationHandler.SchemeName, null);
        services.AddAuthorizationBuilder().SetFallbackPolicy(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());

        // The AI in the app, and the same tools for programs over MCP (ADR 0052).
        services.AddHttpContextAccessor();
        services.AddSingleton<IConversationStore, EfConversationStore>();
        services.AddSingleton<IAssistantModel, AssistantModel>();
        services.AddSingleton<ToolRunner>();
        services.AddSingleton<SuggestionMaker>();
        services.AddSingleton<ConversationService>();
        services.AddSingleton<HintService>();
        services.AddHttpClient(ToolRunner.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false });
        McpTools.Add(services);

        services.AddSignalR();
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen();
        services.AddHealthChecks();

        // Application services.
        services.AddSingleton(new StubAgentOptions(
            TimeSpan.FromSeconds(this.Configuration.GetValue("StubAgents:DelaySeconds", 0.0)),
            this.Configuration.GetValue("StubAgents:BlockingReviewRounds", 0)));
        services.Configure<CodingAgentOptions>(this.Configuration.GetSection(CodingAgentOptions.SectionName));
        services.PostConfigure<CodingAgentOptions>(o => o.LocalRoot = this.Configuration.GetSection(FilesystemOptions.SectionName).Get<FilesystemOptions>()?.Root ?? new FilesystemOptions().Root);
        services.AddSingleton<IGitRemotes>(p => p.GetRequiredService<PullRequests>());
        services.AddSingleton<IRepositoryReader, RepositoryReader>();
        services.AddSingleton<IAgentAccessStore, EfAgentAccessStore>();
        // Who does the work, and where: the built-in runner or one that registered (ADR 0060).
        services.AddSingleton<IRunnerStore, EfRunnerStore>();
        services.AddSingleton<RunnerCodes>();
        services.AddSingleton<Distributor>();
        services.AddSingleton(p => new AgentHosts(p.GetRequiredService<Microsoft.Extensions.Options.IOptions<CodingAgentOptions>>().Value));
        services.AddSingleton<IAgentLogins>(p => p.GetRequiredService<Microsoft.Extensions.Options.IOptions<CodingAgentOptions>>().Value is var o && !(o.Enabled && o.BuiltIn) ? new NoAgentLogins()
            : o.Socket.Length > 0 ? new RemoteAgentLogins(o.Socket) : new LocalAgentLogins(o, p.GetRequiredService<IAgentProcesses>()));
        services.AddSingleton<IAgentProcesses>(p => p.GetRequiredService<Distributor>());
        services.AddSingleton<CodingAgents>();
        services.AddSingleton<ICodingAgents>(p => p.GetRequiredService<CodingAgents>());
        services.AddSingleton<IRepositoryBranches>(p => p.GetRequiredService<CodingAgents>());
        services.Configure<PullRequestOptions>(this.Configuration.GetSection(PullRequestOptions.SectionName));
        services.Configure<ResultOptions>(this.Configuration.GetSection(ResultOptions.SectionName));
        services.AddSingleton<IRunResults, RunResults>();
        services.AddSingleton<PullRequests>();
        services.AddSingleton<IPullRequests>(p => p.GetRequiredService<PullRequests>());
        services.AddSingleton<IPipelines>(p => p.GetRequiredService<PullRequests>());
        services.AddSingleton<IPullRequestList>(p => p.GetRequiredService<PullRequests>());
        services.AddSingleton<PullRequestDesk>();

        // Stages (ADR 0043).
        services.Configure<StageOptions>(this.Configuration.GetSection(StageOptions.SectionName));
        services.AddSingleton<IStageStore, EfStageStore>();
        services.AddSingleton<IStageTypeStore, EfStageTypeStore>();
        services.AddSingleton<IStepTypeStore, EfStepTypeStore>();
        services.AddSingleton<StepTrial>();
        services.AddSingleton<IConnectionStore, EfConnectionStore>();
        services.AddSingleton<IToolUseStore, EfToolUseStore>();
        services.AddSingleton<IToolServers, ToolServers>();
        services.AddSingleton<IResponsibilityStore, EfResponsibilityStore>();
        services.AddSingleton<Connections>();
        services.AddSingleton<ConnectionContents>();
        // Tokens of connections are encrypted with these keys (ADR 0055); losing them means entering the tokens again.
        services.AddDataProtection().SetApplicationName("AgentFlowCode.Api").PersistKeysToFileSystem(new DirectoryInfo(
            this.Configuration.GetValue<string>("DataProtection:Path") ?? Path.Combine(Path.GetTempPath(), "agentflowcode-api-keys")));
        services.AddSingleton<IStageAccess, StageAccess>();
        services.AddSingleton<StageTools>();
        services.AddSingleton<StageReleases>();
        var stageOptions = this.Configuration.GetSection(StageOptions.SectionName).Get<StageOptions>() ?? new StageOptions();
        services.AddSingleton(SystemStepOptions.Default with { HealthTimeout = TimeSpan.FromMinutes(stageOptions.HealthMinutes) });
        services.AddHttpClient(StageAccess.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.MaxResponseContentBufferSize = 5_000_000;
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false }); // A test stage must not lead to production.
        services.AddHttpClient(PullRequests.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(60))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
        services.Configure<NotificationOptions>(this.Configuration.GetSection(NotificationOptions.SectionName));
        services.AddHttpClient(Notifier.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(20))
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false }).RemoveAllLoggers(); // The address is a secret.
        services.AddSingleton<INotifier, Notifier>();
        services.AddSingleton<IMafWorkflowFactory, MafWorkflowFactory>();
        services.AddSingleton<WorkflowLoader>();
        services.AddSingleton<OrchestrationService>();
        services.AddSingleton<IOrchestrationService>(provider => provider.GetRequiredService<OrchestrationService>());
        services.AddHostedService<RunRecovery>();
        services.AddSingleton<Application.Events.IEventMarkStore, EfEventMarkStore>();
        services.AddSingleton<Application.Events.EventSources>();
        services.AddSingleton<Application.Events.EventWatcher>();
        services.AddSingleton<Application.Processes.IProcessStore, EfProcessStore>();
        services.AddSingleton<Application.Processes.IProcessRuleSource, Application.Processes.TicketRules>();
        services.AddSingleton<Application.Processes.IProcessRuleSource, Application.Stages.CodeRules>();
        services.AddSingleton<Application.Processes.ProcessRules>();
        services.AddSingleton<Application.Processes.ProcessDesk>();
        services.AddSingleton<Application.Processes.IRecurringStore, EfRecurringStore>();
        services.AddSingleton<Application.Hints.IHelpStore, EfHelpStore>();
        services.AddSingleton<Application.Hints.IFactStore, EfFactStore>();
        services.AddSingleton<Application.Hints.IDeviceStore, EfDeviceStore>();
        services.AddSingleton<Application.Hints.SignalFinder>();
        services.AddSingleton<Application.Processes.RecurringDesk>();
        services.AddHostedService<ProcessClock>();
        services.AddSingleton<ReachClock>();
        services.AddHostedService(s => s.GetRequiredService<ReachClock>());
        services.AddHostedService<EventClock>();
        services.AddSingleton<IRunEventBroadcaster, SignalRunEventBroadcaster>();

        // Catalog stores (EF Core, ADR 0011).
        services.AddSingleton<IWorkflowStore, EfWorkflowStore>();
        services.AddSingleton<IInferenceSystemStore, EfInferenceSystemStore>();
        services.AddSingleton<IProjectStore, EfProjectStore>();

        // Inference resolution and backlog sources (ADR 0011/0012).
        services.AddHttpClient();
        services.AddHttpClient(GithubBacklogSource.HttpClientName, client =>
        {
            client.BaseAddress = new Uri(GithubBacklogSource.DefaultApiBase);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AgentFlowCode");
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddHttpClient(AzureDevOpsBacklogSource.HttpClientName, client =>
        {
            // Azure DevOps Services default; Server backlogs carry their own
            // absolute base URL and address their project relative to it
            // (ADR 0019).
            client.BaseAddress = new Uri(AzureDevOpsBacklogSource.CloudApiBase);
            client.Timeout = TimeSpan.FromSeconds(15);
        });
        services.AddSingleton<IInferenceClientFactory, InferenceClientFactory>();
        services.AddSingleton<IInferenceSystemRegistry, InferenceSystemRegistry>();
        services.AddSingleton<IBacklogItemStore, EfBacklogItemStore>();
        services.AddSingleton<IBacklogSourceFactory, BacklogSourceFactory>();
        // Project task automation (ADR 0023): mirrors fetched backlog items
        // and attaches one task per qualifying item.
        services.AddSingleton<BacklogTaskAutomation>();
        services.AddSingleton<BacklogMirror>();
        services.AddSingleton<IBacklogPlanStore, EfBacklogPlanStore>();
        services.AddSingleton<BacklogDesk>();
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<BacklogServices>(provider) with
        {
            PollInterval = TimeSpan.FromSeconds(this.Configuration.GetValue("Backlogs:PollSeconds", 5.0)),
        });
        services.AddSingleton<ITrackers, Trackers>();
        services.AddHttpClient(TrackerToken.HttpClientName, client =>
        {
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AgentFlowCode");
            client.Timeout = TimeSpan.FromSeconds(20);
        }).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false }); // A redirect would carry the token elsewhere.

        // Repo-derived workflow preview (ADR 0020): heuristic scanner, the
        // optional LLM refinement pass over the configured default inference
        // system and the allow-listed read access to repository directories.
        services.AddSingleton<RepoWorkflowScanner>();
        services.AddSingleton<IWorkflowRefiner, InferenceWorkflowRefiner>();
        services.AddSingleton<IRepoFileAccess, RepoFileAccess>();

        // Infrastructure (EF Core: SQLite by default, others by Database:Provider, ADR 0056).
        var provider = this.Configuration.GetValue<string>("Database:Provider") ?? "Sqlite";
        var connectionString = this.Configuration.GetConnectionString(provider);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException($"No connection string ConnectionStrings:{provider} is set for Database:Provider '{provider}' (one of: {string.Join(", ", DatabaseProvider.Names)}).");
        }

        services.AddAgentFlowInfrastructure(provider, connectionString);

        services.Configure<ApiBehaviorOptions>(options =>
        {
            options.InvalidModelStateResponseFactory = context =>
            {
                var errors = context.ModelState
                    .SelectMany(kvp => kvp.Value?.Errors.Select(e => e.ErrorMessage) ?? [])
                    .ToList();
                return new BadRequestObjectResult(new Contracts.ValidationProblemDto(errors));
            };
        });

        // Read-only directory picker root (ADR 0015).
        services.Configure<FilesystemOptions>(this.Configuration.GetSection(FilesystemOptions.SectionName));
    }

    public void Configure(IApplicationBuilder app, IWebHostEnvironment environment)
    {
        app.UseSerilogRequestLogging();

        // Apply the EF migrations at startup (ADR 0005): the schema lives in
        // the migrations under the per-provider migrations assemblies, so
        // SQLite and PostgreSQL stay on one definition.
        this.MigrateDatabase(app);
        app.ApplicationServices.GetRequiredService<Connections>().StartAsync(CancellationToken.None).GetAwaiter().GetResult();

        app.ApplicationServices.GetRequiredService<SignInService>().AnnounceSetupAsync(CancellationToken.None).GetAwaiter().GetResult();

        // Seed the workflow catalog with the built-in samples when empty
        // (the AgentFlow default workflow among them).
        this.SeedSampleWorkflows(app);

        if (environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();

        app.UseEndpoints(endpoints =>
        {
            endpoints.MapControllers();
            endpoints.MapHub<RunsHub>("/hubs/runs");
            endpoints.MapMcp(McpTools.Path);
            endpoints.MapHealthChecks("/health").AllowAnonymous();
        });
    }

    private void MigrateDatabase(IApplicationBuilder app)
    {
        using var scope = app.ApplicationServices.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AgentFlowDbContext>();
        db.Database.Migrate();
    }

    /// <summary>
    /// Adds the built-in sample workflows (SampleWorkflows.All, including
    /// the AgentFlow default workflow) to the catalog once, when it is
    /// still empty. Idempotent: a non-empty catalog is left untouched so
    /// operator deletions stick.
    /// </summary>
    private void SeedSampleWorkflows(IApplicationBuilder app)
    {
        using var scope = app.ApplicationServices.CreateScope();
        var store = scope.ServiceProvider.GetRequiredService<IWorkflowStore>();
        if (store.ListAsync().GetAwaiter().GetResult().Count > 0)
        {
            return;
        }

        foreach (var (name, yaml) in SampleWorkflows.All)
        {
            store.AddAsync(new WorkflowDefinition
            {
                Name = name,
                Description = $"Built-in sample: {name}",
                Yaml = yaml,
            }).GetAwaiter().GetResult();
        }
    }
}
