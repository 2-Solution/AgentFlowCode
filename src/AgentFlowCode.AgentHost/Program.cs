using AgentFlowCode.Infrastructure.Agents;
using AgentFlowCode.Infrastructure.Distribution;
using AgentFlowCode.Infrastructure.Stages;

// The service in the container of the agents (ADR 0038). It runs one program
// per request in the worktree of a run and listens on a unix socket only.
var builder = WebApplication.CreateSlimBuilder(args);

// The same program is the service that reaches the stages (ADR 0043). It runs
// in a container of its own: that one has the credentials and no agents.
if (builder.Configuration.GetSection(StageOptions.SectionName).Get<StageOptions>() is { RunHere: true } stages)
{
    File.Delete(stages.Socket);
    builder.WebHost.ConfigureKestrel(kestrel => kestrel.ListenUnixSocket(stages.Socket));
    var host = builder.Build();
    var commands = new LocalStageCommands(stages);
    host.MapPost("/stage", async (StageCommand command, CancellationToken cancellationToken) =>
    {
        if (Path.GetDirectoryName(Path.GetFullPath(command.Worktree)) != stages.WorktreeRoot.TrimEnd('/') || !Directory.Exists(command.Worktree))
        {
            return Results.Text("this is not the worktree of a run.", statusCode: StatusCodes.Status400BadRequest);
        }

        try
        {
            return Results.Ok(await commands.RunAsync(command, cancellationToken));
        }
        catch (InvalidOperationException e)
        {
            return Results.Text(e.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
        }
    });
    await host.StartAsync();
    File.SetUnixFileMode(stages.Socket, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
    await host.WaitForShutdownAsync();
    return;
}

var options = builder.Configuration.GetSection(CodingAgentOptions.SectionName).Get<CodingAgentOptions>() ?? new CodingAgentOptions();

// With an address of the control it is a runner of its own: it asks there for
// steps, and nothing connects to it (ADR 0060).
if (builder.Configuration.GetSection(RunnerOptions.SectionName).Get<RunnerOptions>() is { Control.Length: > 0 } runner)
{
    if (RunnerService.WhyNot(runner, options) is { } reason)
    {
        throw new InvalidOperationException(reason);
    }

    var alone = Host.CreateApplicationBuilder(args);
    alone.Services.AddSystemd();
    alone.Services.AddWindowsService(o => o.ServiceName = "AgentFlowCode Runner");
    alone.Services.AddHostedService(p => new RunnerService(
        runner, options, new LocalAgentProcesses(options), new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }), p.GetRequiredService<ILogger<RunnerService>>()));
    await alone.Build().RunAsync();
    return;
}

if (!Path.IsPathFullyQualified(options.Socket) || !Path.IsPathFullyQualified(options.WorktreeRoot))
{
    throw new InvalidOperationException("CodingAgents:Socket and CodingAgents:WorktreeRoot must be full paths.");
}

File.Delete(options.Socket); // Left behind by a container that was stopped hard.
builder.WebHost.ConfigureKestrel(kestrel =>
{
    kestrel.ListenUnixSocket(options.Socket);
    kestrel.Limits.MaxRequestBodySize = 20_000_000;
});

var app = builder.Build();
var processes = new LocalAgentProcesses(options);

app.MapPost("/status", (AgentQuestion question) => processes.WhyUnavailable(question.Harness, question.Connection) ?? string.Empty);

app.MapPost("/probe", async (AgentQuestion question, CancellationToken cancellationToken) => await processes.ProbeAsync(question.Connection!, cancellationToken) ?? string.Empty);

app.MapGet("/sign-ins", (CancellationToken cancellationToken) => processes.SignInsAsync(cancellationToken));

// A person signs a program in on the page (ADR 0072).
var logins = new LocalAgentLogins(options, processes);
app.Lifetime.ApplicationStopping.Register(logins.Dispose);
static IResult Seen(AgentLogin? login) => login is null ? Results.NotFound() : Results.Ok(login);
app.MapPost("/login/{harness}", async (string harness, CancellationToken cancellationToken) => Seen(await logins.StartAsync(harness, cancellationToken)));
app.MapGet("/login/{harness}", async (string harness, CancellationToken cancellationToken) => Seen(await logins.ReadAsync(harness, cancellationToken)));
app.MapPost("/login/{harness}/input", (string harness, LoginInput input, CancellationToken cancellationToken) => logins.WriteAsync(harness, input.Text, cancellationToken));
app.MapDelete("/login/{harness}", (string harness, CancellationToken cancellationToken) => logins.StopAsync(harness, cancellationToken));

// What the agent of a step asks its tools; the control fetches it and brings the answer.
var relay = new ToolRelay();
app.MapGet("/tools/{step:guid}", async (Guid step, CancellationToken cancellationToken) =>
    await relay.NextAsync(step, TimeSpan.FromSeconds(25), cancellationToken) is { } message ? Results.Ok(message) : Results.NoContent());
app.MapPost("/tools/{step:guid}/{message:guid}", (Guid step, Guid message, ToolReply reply) => relay.Answer(step, message, reply.Body));

app.MapPost("/run", async (AgentRequest request, CancellationToken cancellationToken) =>
{
    // One directory right below the root, whatever the caller sends.
    if (Path.GetDirectoryName(Path.GetFullPath(request.Worktree)) != options.WorktreeRoot.TrimEnd('/') || !Directory.Exists(request.Worktree))
    {
        return Results.Text("this is not the worktree of a run.", statusCode: StatusCodes.Status400BadRequest);
    }

    try
    {
        if (request.ToolsId is not { } id)
        {
            return Results.Ok(await processes.RunAsync(request, cancellationToken));
        }

        using var _ = relay.Open(id, out var answer);
        return Results.Ok(await processes.RunAsync(request with { Tools = answer }, cancellationToken));
    }
    catch (InvalidOperationException e)
    {
        return Results.Text(e.Message, statusCode: StatusCodes.Status422UnprocessableEntity);
    }
});

await app.StartAsync();
// The group is the one of the API, set by the directory; agents are not in it.
File.SetUnixFileMode(options.Socket, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.GroupWrite);
await app.WaitForShutdownAsync();
