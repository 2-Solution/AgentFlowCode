namespace AgentFlowCode.IntegrationTests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Execution;
using AgentFlowCode.Application.Stages;
using AgentFlowCode.Application.WorkflowModeling;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>Stages over the real API (issue #42, ADR 0043).</summary>
public sealed class StagesApiTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public void Dispose() => this.factory.Dispose();

    [Fact]
    public async Task OnlyAnAdministrator_ChangesStages()
    {
        var admin = this.factory.CreateClient();
        var project = (await (await admin.PostAsJsonAsync("/api/projects", new CreateProjectRequest("P", string.Empty, null, null), this.token))
            .Content.ReadFromJsonAsync<ProjectDetailDto>(this.token))!;
        var path = $"/api/projects/{project.Id}/stages";
        var stage = new StageDto(Guid.Empty, "staging", 1, "Test", "Ssh", "deploy@host", "make up", null, "STAGING_KEY", "https://s.example", null, null, false, [], false);

        (await admin.PostAsJsonAsync(path, stage, this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.PostAsJsonAsync(path, stage, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // The name is taken.
        foreach (var wrong in new[]
        {
            stage with { Name = "b", Target = "-oProxyCommand=x" }, stage with { Name = "b", DeployCommand = null },
            stage with { Name = "b", CredentialEnvVar = "-----BEGIN KEY" }, stage with { Name = "b", Address = "file:///etc/passwd" },
            stage with { Name = "b", Kind = "7" },
        })
        {
            (await admin.PostAsJsonAsync(path, wrong, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        }

        await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("mia", "Mia", AgentFlowWebApplicationFactory.Password, false), this.token);
        var member = this.factory.AnonymousClient();
        var session = (await (await member.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("mia", AgentFlowWebApplicationFactory.Password), this.token))
            .Content.ReadFromJsonAsync<SessionDto>(this.token))!;
        member.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);

        var seen = (await member.GetFromJsonAsync<StagesResponse>(path, this.token))!;
        seen.MayChange.ShouldBeFalse();
        var saved = seen.Stages.ShouldHaveSingleItem();
        (await member.PutAsJsonAsync($"{path}/{saved.Id}", saved, this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.DeleteAsync($"{path}/{saved.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await admin.PutAsJsonAsync($"{path}/{saved.Id}", saved with { NeedsApproval = true }, this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<StagesResponse>(path, this.token))!.Stages.Single().NeedsApproval.ShouldBeTrue();
        (await admin.DeleteAsync($"{path}/{saved.Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
    }

    /// <summary>A person releases what the stage before has, a real commit of a real repository (issue #81).</summary>
    [Fact]
    public async Task Release_IsARun_ThatKeepsToTheRules()
    {
        var root = Directory.CreateTempSubdirectory("afc-release-").FullName;
        var changes = new Stages();
        using var host = this.factory.WithWebHostBuilder(b => b
            .UseSetting("CodingAgents:Enabled", "true").UseSetting("CodingAgents:WorktreeRoot", Path.Combine(root, "trees"))
            .UseSetting("CodingAgents:CloneRoot", Path.Combine(root, "clones")).UseSetting("CodingAgents:HomeRoot", Path.Combine(root, "homes"))
            .UseSetting("Filesystem:Root", root).UseSetting("CodingAgents:Harnesses:claude:UserId", string.Empty)
            .ConfigureServices(s => s.AddSingleton<IStageAccess>(changes)));
        var client = host.CreateClient();
        try
        {
            var first = Git(root, "git init -q -b main code && cd code && git config user.email a@b.c && git config user.name A && echo 1 > a && git add a && git commit -qm one && git rev-parse HEAD");
            var second = Git(root, "cd code && echo 2 > a && git commit -qam two && git rev-parse HEAD");
            var project = (await (await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest("P", string.Empty, null, null), this.token))
                .Content.ReadFromJsonAsync<ProjectDetailDto>(this.token))!;
            var path = $"/api/projects/{project.Id}/stages";
            async Task<StageDto> AddAsync(StageDto stage) => (await (await client.PostAsJsonAsync(path, stage, this.token)).Content.ReadFromJsonAsync<StageDto>(this.token))!;
            var old = await AddAsync(new StageDto(Guid.Empty, "old", 0, "Test", "Address", null, null, null, null, "https://o.example", null, null, false, [], false));
            var test = await AddAsync(new StageDto(Guid.Empty, "test", 1, "Test", "Ssh", "me@host", "make up", "make back", null, "https://t.example", null, null, false, [], false));
            var live = await AddAsync(new StageDto(Guid.Empty, "live", 2, "Production", "Ssh", "me@host", "make up", null, null, null, null, null, true, [], true));
            async Task<string> WhyNotAsync(StageDto stage, string? from = null)
            {
                var answer = await client.PostAsJsonAsync($"{path}/{stage.Id}/releases", new StartReleaseRequest(from), this.token);
                answer.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
                return (await answer.Content.ReadFromJsonAsync<ValidationProblemDto>(this.token))!.Errors.Single();
            }

            async Task<Guid> StartAsync(StageDto stage, string? from)
            {
                var answer = await client.PostAsJsonAsync($"{path}/{stage.Id}/releases", new StartReleaseRequest(from), this.token);
                answer.StatusCode.ShouldBe(HttpStatusCode.OK, await answer.Content.ReadAsStringAsync(this.token));
                return (await answer.Content.ReadFromJsonAsync<ReleaseStartedResponse>(this.token))!.TaskId;
            }

            async Task<StageNowDto> UntilAsync(StageDto stage, Func<StageNowDto, bool> isSo)
            {
                StageNowDto now = null!;
                for (var i = 0; i < 100; i++, await Task.Delay(50, this.token))
                {
                    now = (await client.GetFromJsonAsync<StagesResponse>(path, this.token))!.Now!.Single(n => n.StageId == stage.Id);
                    if (isSo(now))
                    {
                        return now;
                    }
                }

                throw new TimeoutException(JsonSerializer.Serialize(now));
            }

            (await WhyNotAsync(live)).ShouldContain("no repository");
            await client.PostAsJsonAsync($"/api/projects/{project.Id}/repositories", new SaveRepositoryRequest("code", "LocalGit", "code", null, null), this.token);
            (await WhyNotAsync(old)).ShouldContain("something else deploys");
            (await WhyNotAsync(live, "--upload-pack=x")).ShouldContain("no name of a branch");
            (await WhyNotAsync(live, first)).ShouldContain("has not passed 'test'");

            // Not the newest state, but one from before.
            await StartAsync(test, first);
            var there = await UntilAsync(test, n => n is { Passed: true, Coming.Count: 0 });
            there.Current!.Commit.ShouldBe(first);

            var task = await StartAsync(live, first);
            var waiting = (await UntilAsync(live, n => n.Coming is [{ State: "WaitingForUser" }])).Coming.Single();
            (waiting.TaskId, waiting.IsDeploying, waiting.Title).ShouldBe((task, false, $"Release {first[..7]} to live"));
            (await WhyNotAsync(live, first)).ShouldContain("at work already");
            changes.Done.ShouldBe([$"Deploy test {first}"]);

            var run = (await client.GetFromJsonAsync<RunDto>($"/api/tasks/{task}/runs/latest", this.token))!;
            await client.PostAsJsonAsync($"/api/tasks/{task}/runs/{run.Id}/questions/{run.Questions.Single().Id}/answer", new { choice = "approve" }, this.token);
            (await UntilAsync(live, n => n.Current is not null)).Current!.ApprovedBy.ShouldNotBeNull();
            changes.Done.ShouldBe([$"Deploy test {first}", $"Deploy live {first}"]);

            await StartAsync(test, null);
            await UntilAsync(test, n => n.Current!.Commit == second && n is { Passed: true, Coming.Count: 0 }); // The run ends a moment after its last record.
            var releases = (await client.GetFromJsonAsync<StagesResponse>($"{path}?onlyReleases=true&stageId={test.Id}&take=1", this.token))!;
            (releases.Found, releases.Records.Single().Commit).ShouldBe((2, second));

            // The dashboard tells the same (issue #87).
            var board = (await client.GetFromJsonAsync<DashboardDto>($"/api/dashboard?projectId={project.Id}", this.token))!;
            for (var i = 0; i < 100 && board.Running.Count > 0; i++, await Task.Delay(50, this.token)) // A run ends a moment after its last step.
            {
                board = (await client.GetFromJsonAsync<DashboardDto>($"/api/dashboard?projectId={project.Id}", this.token))!;
            }

            board.Projects.ShouldHaveSingleItem().Stages.Select(s => (s.Name, s.Commit)).ShouldBe([("old", null), ("test", second), ("live", first)]);
            (board.Done.Count, board.Days.Count, board.Days[^1].Finished).ShouldBe((3, 14, 3));
            (await client.GetFromJsonAsync<NeedsYouDto>("/api/needs-you", this.token))!.Runs.ShouldBeEmpty();
            (await client.GetFromJsonAsync<List<WorkflowSummaryDto>>("/api/workflows", this.token))!.Count(w => w.Name.StartsWith("Release to", StringComparison.Ordinal)).ShouldBe(2);
        }
        finally
        {
            client.Dispose();
            OwnFiles.DeleteFolder(root);
        }
    }

    private static string Git(string directory, string script)
    {
        using var shell = Process.Start(new ProcessStartInfo("sh", ["-ec", script]) { WorkingDirectory = directory, RedirectStandardOutput = true })!;
        var text = shell.StandardOutput.ReadToEnd().Trim();
        shell.WaitForExit();
        shell.ExitCode.ShouldBe(0);
        return text;
    }

    /// <summary>The servers behind the stages.</summary>
    private sealed class Stages : IStageAccess
    {
        private string? version;

        public List<string> Done { get; } = [];

        public Task<CommandResult> ChangeAsync(ProjectStage stage, StageChange change, CancellationToken cancellationToken)
        {
            this.version = change.Commit;
            this.Done.Add($"{change.Action} {stage.Name} {change.Commit}");
            return Task.FromResult(new CommandResult(true, "done"));
        }

        public Task<StageStatus> LookAsync(ProjectStage stage, CancellationToken cancellationToken) => Task.FromResult(new StageStatus(true, this.version, "answers with 200"));

        public Task<LoadReport> LoadAsync(ProjectStage stage, LoadSpec load, CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
