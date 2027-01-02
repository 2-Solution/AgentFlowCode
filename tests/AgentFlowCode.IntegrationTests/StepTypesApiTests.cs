namespace AgentFlowCode.IntegrationTests;

using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application.Execution;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Shouldly;
using Xunit;

/// <summary>Step types people made, over the real API (issue #90, ADR 0066).</summary>
public sealed class StepTypesApiTests : IDisposable
{
    private const string Path = "/api/step-types";
    private const string Count = "kind: Step\nid: count\ntitle: Count\ninputs: [{ name: word, required: true }]\nresults: [{ name: lines, type: number }]\nscript: echo \"lines=$(grep -c \"$INPUT_WORD\" a.txt)\" > \"$STEP_RESULTS\"";
    private readonly string root = Directory.CreateTempSubdirectory("afc-steps-").FullName;
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly WebApplicationFactory<Api.Program> server;
    private readonly HttpClient admin;
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public StepTypesApiTests()
    {
        this.server = this.factory.WithWebHostBuilder(b => b
            .UseSetting("CodingAgents:Enabled", "true")
            .UseSetting("CodingAgents:WorktreeRoot", System.IO.Path.Combine(this.root, "trees"))
            .UseSetting("CodingAgents:CloneRoot", System.IO.Path.Combine(this.root, "clones"))
            .UseSetting("CodingAgents:HomeRoot", System.IO.Path.Combine(this.root, "homes"))
            .UseSetting("Filesystem:Root", this.root));
        this.admin = this.server.CreateClient();
    }

    public void Dispose()
    {
        this.admin.Dispose();
        this.server.Dispose();
        this.factory.Dispose();
        OwnFiles.DeleteFolder(this.root);
    }

    [Fact]
    public async Task ATicketRuns_WithTheVersionItsWorkflowNames()
    {
        var (project, _) = await this.ProjectAsync();
        (await this.SaveAsync("count", Count, 0)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await this.SaveAsync("count", Count, 0)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await this.SaveAsync("other", Count, 0)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await this.SaveAsync("count", "kind: Step\nid: count", 1)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        // What does not fit the type is refused when the workflow is saved.
        string Flow(string uses, string with) => $"kind: Workflow\nid: own\ntitle: Own\ntrigger: {{ kind: OnTaskCreated }}\nactions:\n  - {{ kind: Step, id: lines, uses: {uses}{with} }}\n";
        Task<HttpResponseMessage> CreateAsync(string yaml) => this.admin.PostAsJsonAsync("/api/workflows", new SaveWorkflowRequest("own", "d", "1", yaml), this.token);
        (await (await CreateAsync(Flow("count@1", string.Empty))).Content.ReadAsStringAsync(this.token)).ShouldContain("is missing");
        (await (await CreateAsync(Flow("count@2", ", with: { word: a }"))).Content.ReadAsStringAsync(this.token)).ShouldContain("no step type");
        var workflow = (await (await CreateAsync(Flow("count@1", ", with: { word: a }"))).Content.ReadFromJsonAsync<WorkflowDetailDto>(this.token))!;

        // A new version changes nothing in the workflow.
        (await this.SaveAsync("count", Count.Replace("grep -c", "grep -vc", StringComparison.Ordinal), 1)).StatusCode.ShouldBe(HttpStatusCode.OK);
        var type = (await this.admin.GetFromJsonAsync<StepTypesResponse>(Path, this.token))!.Types.ShouldHaveSingleItem();
        type.Versions.Select(v => v.Number).ShouldBe([2, 1]);
        type.UsedBy.ShouldHaveSingleItem().ShouldBe(new StepTypeUseDto(workflow.Id, "own", 1));
        (await this.admin.DeleteAsync($"{Path}/count", this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict);

        var backlog = $"/api/projects/{project}/backlogs/{(await this.admin.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{project}", this.token))!.Backlogs[0].Id}";
        (await this.admin.PostAsJsonAsync($"{backlog}/mappings", new { itemTypeName = "Story", workflowId = workflow.Id }, this.token)).EnsureSuccessStatusCode();
        var ticket = await (await this.admin.PostAsJsonAsync($"{backlog}/items", new { title = "Count" }, this.token)).Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonNode>(this.token);
        (await this.admin.PostAsJsonAsync("/api/tasks", new { projectId = project, title = "Count", description = "x" }, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // Once an error of the server.
        var created = await (await this.admin.PostAsJsonAsync("/api/tasks", new { projectId = project, backlogItemId = ticket!["id"], title = "Count", description = "x" }, this.token)).Content.ReadFromJsonAsync<System.Text.Json.Nodes.JsonNode>(this.token);
        var run = await this.EndAsync(Guid.Parse(created!["task"]!["id"]!.ToString()));
        run.State.ShouldBe("Completed", run.Nodes.FirstOrDefault(n => n.ErrorMessage is not null)?.ErrorMessage);
        run.Nodes.ShouldContain(n => n.NodeId == "lines" && n.Output!.Contains("lines: 2"));

    }

    [Fact]
    public async Task ATypeOfOneProject_IsNotForAnother_AndCannotBecomeItWhileItIsUsed()
    {
        var (project, _) = await this.ProjectAsync();
        (await this.SaveAsync("count", Count, 0)).EnsureSuccessStatusCode();
        const string yaml = "kind: Workflow\nid: own\ntitle: Own\ntrigger: { kind: OnTaskCreated }\nactions:\n  - { kind: Step, id: lines, uses: count@1, with: { word: a } }\n";
        var workflow = (await (await this.admin.PostAsJsonAsync("/api/workflows", new SaveWorkflowRequest("own", "d", "1", yaml), this.token)).Content.ReadFromJsonAsync<WorkflowDetailDto>(this.token))!;

        (await (await this.SaveAsync("count", Count, 1, project)).Content.ReadAsStringAsync(this.token)).ShouldContain("outside the project");

        (await this.admin.DeleteAsync($"/api/workflows/{workflow.Id}", this.token)).EnsureSuccessStatusCode();
        (await this.SaveAsync("count", Count, 1, project)).EnsureSuccessStatusCode();
        (await this.admin.GetFromJsonAsync<StepTypesResponse>(Path, this.token))!.Types.ShouldHaveSingleItem().UsedBy.ShouldBeEmpty();
        async Task<bool> FitsAsync(string query) => (await (await this.admin.PostAsJsonAsync($"/api/workflows/validate{query}", new ValidateWorkflowRequest(yaml), this.token)).Content.ReadFromJsonAsync<WorkflowValidationDto>(this.token))!.IsValid;
        (await FitsAsync(string.Empty)).ShouldBeFalse();
        (await FitsAsync($"?projectId={project}")).ShouldBeTrue();
        (await this.admin.DeleteAsync($"{Path}/count", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await this.admin.DeleteAsync($"{Path}/count", this.token)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Changing_IsARightOfItsOwn()
    {
        var (project, repository) = await this.ProjectAsync();
        var mia = (await (await this.admin.PostAsJsonAsync("/api/users", new CreateUserRequest("mia", "Mia", AgentFlowWebApplicationFactory.Password, false), this.token)).Content.ReadFromJsonAsync<UserDto>(this.token))!;
        using var member = this.server.CreateClient();
        member.DefaultRequestHeaders.Authorization = null;
        var session = (await (await member.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("mia", AgentFlowWebApplicationFactory.Password), this.token)).Content.ReadFromJsonAsync<SessionDto>(this.token))!;
        member.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        var trial = new TryStepTypeRequest(Count, new() { ["word"] = "b" }, project, repository);

        (await member.GetFromJsonAsync<StepTypesResponse>(Path, this.token))!.MayChange.ShouldBeFalse();
        (await member.PutAsJsonAsync($"{Path}/count", new SaveStepTypeRequest(Count, null, 0), this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.PostAsJsonAsync($"{Path}/try", trial, this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.DeleteAsync($"{Path}/count", this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        (await this.admin.PutAsJsonAsync($"/api/users/{mia.Id}", new UpdateUserRequest(MayWriteSteps: true), this.token)).EnsureSuccessStatusCode();

        (await member.GetFromJsonAsync<StepTypesResponse>(Path, this.token))!.MayChange.ShouldBeTrue();
        var tried = await member.PostAsJsonAsync($"{Path}/try", trial, this.token);
        tried.StatusCode.ShouldBe(HttpStatusCode.OK, await tried.Content.ReadAsStringAsync(this.token));
        (await tried.Content.ReadFromJsonAsync<StepTrialDto>(this.token))!.Results["lines"].ShouldBe("1");
        (await member.PostAsJsonAsync($"{Path}/try", trial with { With = [] }, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await member.PutAsJsonAsync($"/api/users/{mia.Id}", new UpdateUserRequest(IsAdmin: true), this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private Task<HttpResponseMessage> SaveAsync(string key, string yaml, int basedOn, Guid? project = null) =>
        this.admin.PutAsJsonAsync($"{Path}/{key}", new SaveStepTypeRequest(yaml, project, basedOn), this.token);

    private async Task<RunDto> EndAsync(Guid task)
    {
        for (var watch = Stopwatch.StartNew(); ; await Task.Delay(100, this.token))
        {
            var response = await this.admin.GetAsync($"/api/tasks/{task}/runs/latest", this.token);
            if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<RunDto>(this.token) is { State: "Completed" or "Failed" } run)
            {
                return run;
            }

            watch.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
        }
    }

    private async Task<(Guid Project, Guid Repository)> ProjectAsync()
    {
        var place = Directory.CreateDirectory(System.IO.Path.Combine(this.root, "shop")).FullName;
        File.WriteAllText(System.IO.Path.Combine(place, "a.txt"), "a\na b\n");
        foreach (var arguments in new[] { "init -q -b main", "add -A", "-c user.name=t -c user.email=t@example.invalid commit -q -m start" })
        {
            using var git = Process.Start(new ProcessStartInfo("git", arguments) { WorkingDirectory = place })!;
            await git.WaitForExitAsync(this.token);
            git.ExitCode.ShouldBe(0);
        }

        var project = (await (await this.admin.PostAsJsonAsync("/api/projects", new CreateProjectRequest("Shop", string.Empty, null, null), this.token)).Content.ReadFromJsonAsync<ProjectDetailDto>(this.token))!.Id;
        var repository = await this.admin.PostAsJsonAsync($"/api/projects/{project}/repositories", new SaveRepositoryRequest("shop", "localGit", "shop", "main", null, null), this.token);
        repository.IsSuccessStatusCode.ShouldBeTrue(await repository.Content.ReadAsStringAsync(this.token));
        return (project, (await repository.Content.ReadFromJsonAsync<ProjectRepositoryDto>(this.token))!.Id);
    }
}
