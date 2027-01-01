namespace AgentFlowCode.Api;

using AgentFlowCode.Api.Hubs;
using AgentFlowCode.Api.Services;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Backlogs;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Inference;
using AgentFlowCode.Application.Orchestration;
using AgentFlowCode.Application.Stores;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Infrastructure;
using AgentFlowCode.Infrastructure.Persistence;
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
        services.AddSignalR();
        services.AddEndpointsApiExplorer();
        services.AddSwaggerGen();
        services.AddHealthChecks();

        services.AddCors(options => options.AddDefaultPolicy(policy => policy
            .AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials()));

        // Application services.
        services.AddSingleton<IMafWorkflowFactory, MafWorkflowFactory>();
        services.AddSingleton<WorkflowLoader>();
        services.AddSingleton<IOrchestrationService, OrchestrationService>();
        services.AddSingleton<IRunEventBroadcaster, SignalRunEventBroadcaster>();

        // Catalog stores (EF Core, ADR 0011).
        services.AddSingleton<IWorkflowStore, EfWorkflowStore>();
        services.AddSingleton<IInferenceSystemStore, EfInferenceSystemStore>();
        services.AddSingleton<IProjectStore, EfProjectStore>();

        // Inference resolution and backlog sources (ADR 0011/0012).
        services.AddHttpClient();
        services.AddSingleton<IInferenceClientFactory, InferenceClientFactory>();
        services.AddSingleton<IInferenceSystemRegistry, InferenceSystemRegistry>();
        services.AddSingleton<IBacklogItemStore, EfBacklogItemStore>();
        services.AddSingleton<IBacklogSourceFactory, BacklogSourceFactory>();

        // Infrastructure (EF Core: SQLite default, PostgreSQL via Database:Provider).
        var provider = this.Configuration.GetValue<string>("Database:Provider") ?? "Sqlite";
        var connectionString = this.Configuration.GetConnectionString(provider)
            ?? throw new InvalidOperationException($"No connection string configured for database provider '{provider}'.");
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
    }

    public void Configure(IApplicationBuilder app, IWebHostEnvironment environment)
    {
        app.UseSerilogRequestLogging();

        // Apply the EF migrations at startup (ADR 0005): the schema lives in
        // the migrations under AgentFlowCode.Infrastructure, so SQLite and
        // PostgreSQL stay on one definition.
        this.MigrateDatabase(app);

        if (environment.IsDevelopment())
        {
            app.UseSwagger();
            app.UseSwaggerUI();
        }

        app.UseCors();
        app.UseRouting();
        app.UseAuthorization();

        app.UseEndpoints(endpoints =>
        {
            endpoints.MapControllers();
            endpoints.MapHub<RunsHub>("/hubs/runs");
            endpoints.MapHealthChecks("/health");
        });
    }

    private void MigrateDatabase(IApplicationBuilder app)
    {
        using var scope = app.ApplicationServices.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AgentFlowDbContext>();
        db.Database.Migrate();
    }
}
