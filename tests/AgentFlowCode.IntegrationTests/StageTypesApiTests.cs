namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using Shouldly;
using Xunit;

/// <summary>Stage types of all projects over the real API (issue #72, ADR 0063).</summary>
public sealed class StageTypesApiTests : IDisposable
{
    private const string Path = "/api/stage-types";
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public void Dispose() => this.factory.Dispose();

    [Fact]
    public async Task StagesOfSeveralProjects_MeetInTheirType()
    {
        var admin = this.factory.CreateClient();
        var shop = await this.ProjectAsync(admin, "Shop");
        var pay = await this.ProjectAsync(admin, "Pay");
        async Task<HttpResponseMessage> AddAsync(Guid project, string name, string kind, Guid? type = null) => await admin.PostAsJsonAsync(
            $"/api/projects/{project}/stages", new StageDto(Guid.Empty, name, 1, kind, "Address", null, null, null, null, "https://s.example", null, null, false, [], false, null, type), this.token);

        // Without a type, as before: the name and whether it is production tell it.
        (await (await AddAsync(shop, "dev", "Test")).Content.ReadFromJsonAsync<StageDto>(this.token))!.Type.ShouldBe("Development");
        (await (await AddAsync(shop, "live", "Production")).Content.ReadFromJsonAsync<StageDto>(this.token))!.Type.ShouldBe("Production");
        var types = (await admin.GetFromJsonAsync<StageTypesResponse>(Path, this.token))!.Types;
        types.Select(t => t.Name).ShouldBe(["Development", "Test", "Production"]);

        // The type decides, whatever the kind says.
        var payLive = (await (await AddAsync(pay, "eu", "Test", types[2].Id)).Content.ReadFromJsonAsync<StageDto>(this.token))!;
        (payLive.Kind, payLive.Type).ShouldBe(("Production", "Production"));
        (await AddAsync(pay, "x", "Test", Guid.NewGuid())).StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        var seen = (await admin.GetFromJsonAsync<StageTypesResponse>(Path, this.token))!;
        seen.Stages.Where(s => s.TypeId == types[2].Id).Select(s => s.Name).ShouldBe(["live", "eu"], ignoreOrder: true);
        seen.Projects.Select(p => p.Name).ShouldBe(["Pay", "Shop"]);

        // A used one stays, and its stages follow what it says.
        (await admin.DeleteAsync($"{Path}/{types[2].Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.DeleteAsync($"{Path}/{types[1].Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await admin.PostAsJsonAsync(Path, types[0] with { Id = Guid.Empty, Name = "development" }, this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await admin.PutAsJsonAsync($"{Path}/{types[0].Id}", types[0] with { IsProduction = true }, this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await admin.GetFromJsonAsync<StagesResponse>($"/api/projects/{shop}/stages", this.token))!.Stages.Select(s => s.Kind).ShouldBe(["Production", "Production"]);
    }

    [Fact]
    public async Task OnlyAnAdministrator_ChangesTypes()
    {
        await this.factory.CreateClient().PostAsJsonAsync("/api/users", new CreateUserRequest("mia", "Mia", AgentFlowWebApplicationFactory.Password, false), this.token);
        var member = this.factory.AnonymousClient();
        var session = (await (await member.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("mia", AgentFlowWebApplicationFactory.Password), this.token))
            .Content.ReadFromJsonAsync<SessionDto>(this.token))!;
        member.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);

        var seen = (await member.GetFromJsonAsync<StageTypesResponse>(Path, this.token))!;

        seen.MayChange.ShouldBeFalse();
        (await member.PostAsJsonAsync(Path, new StageTypeDto(Guid.Empty, "Staging", 2, false), this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.PutAsJsonAsync($"{Path}/{seen.Types[0].Id}", seen.Types[0], this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.DeleteAsync($"{Path}/{seen.Types[0].Id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    private async Task<Guid> ProjectAsync(HttpClient client, string name) =>
        (await (await client.PostAsJsonAsync("/api/projects", new CreateProjectRequest(name, string.Empty, null, null), this.token)).Content.ReadFromJsonAsync<ProjectDetailDto>(this.token))!.Id;
}
