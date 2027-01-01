namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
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
}
