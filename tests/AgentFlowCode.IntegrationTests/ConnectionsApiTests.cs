namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Application;
using AgentFlowCode.Application.Stores;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>Connections: one for all, some or one project, and who takes care of them (ADR 0055).</summary>
public sealed class ConnectionsApiTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient admin;

    public ConnectionsApiTests() => this.admin = this.factory.CreateClient();

    public void Dispose() => this.factory.Dispose();

    [Fact]
    public async Task AToken_IsStoredEncrypted_NeverGivenOut_AndHandedOnWhenItChanges()
    {
        var shop = await this.ProjectAsync("Shop");
        var id = await this.ConnectAsync(new("Hub", "GitHub", null, "token", null, "secret-1", true, null));
        var repository = await this.ReadAsync<ProjectRepositoryDto>(this.admin.PostAsJsonAsync(
            $"/api/projects/{shop}/repositories", new SaveRepositoryRequest("web", "github", "https://github.com/o/r", null, null, id), this.token));

        repository.ConnectionId.ShouldBe(id);
        repository.TokenEnvVar.ShouldBeNull();
        (await this.admin.GetStringAsync("/api/connections", this.token)).ShouldNotContain("secret-1");
        var store = this.factory.Services.GetRequiredService<IConnectionStore>();
        (await store.GetAsync(id, this.token))!.ProtectedToken!.ShouldNotContain("secret-1");
        Credentials.Read(Credentials.ReferenceTo(id)).ShouldBe("secret-1");

        // What a restart does: only the database and the keys remain.
        Credentials.Forget(id);
        await this.factory.Services.GetRequiredService<Api.Connections>().StartAsync(this.token);
        Credentials.Read(Credentials.ReferenceTo(id)).ShouldBe("secret-1");

        (await this.PutAsync(this.admin, id, new("Hub", "GitHub", null, "token", null, null, true, null))).ShouldBe(HttpStatusCode.OK); // Empty keeps it.
        Credentials.Read(Credentials.ReferenceTo(id)).ShouldBe("secret-1");
        (await this.PutAsync(this.admin, id, new("Hub", "GitHub", null, "variable", "HUB_TOKEN", null, true, null))).ShouldBe(HttpStatusCode.OK);
        Credentials.Read(Credentials.ReferenceTo(id)).ShouldBeNull();
        (await this.DetailAsync(shop)).Repositories.Single(r => r.Id == repository.Id).TokenEnvVar.ShouldBe("HUB_TOKEN");
        (await this.admin.DeleteAsync($"/api/connections/{id}", this.token)).StatusCode.ShouldBe(HttpStatusCode.Conflict); // Still used.
    }

    [Fact]
    public async Task AConnection_ServesItsProjectsOnly_AndNoOtherAddress()
    {
        var (shop, blog) = (await this.ProjectAsync("Shop"), await this.ProjectAsync("Blog"));
        var id = await this.ConnectAsync(new("Lab", "GitLab", "https://git.example.com", "variable", "LAB_TOKEN", null, false, [shop]));
        var good = new SaveRepositoryRequest("web", "gitlab", "https://git.example.com/o/r", null, null, id);

        (await this.PostAsync($"/api/projects/{blog}/repositories", good)).ShouldBe(HttpStatusCode.BadRequest); // Not shared with it.
        (await this.PostAsync($"/api/projects/{shop}/repositories", good with { Location = "https://evil.example.org/o/r" })).ShouldBe(HttpStatusCode.BadRequest);
        (await this.PostAsync($"/api/projects/{shop}/repositories", good with { SourceType = "github" })).ShouldBe(HttpStatusCode.BadRequest);
        // Naming its variable directly does not go around that.
        var (mia, _) = await this.PersonAsync("mia");
        (await this.PostAsync($"/api/projects/{blog}/repositories", good with { ConnectionId = null, TokenEnvVar = "LAB_TOKEN" }, mia)).ShouldBe(HttpStatusCode.BadRequest);
        (await this.PostAsync($"/api/projects/{shop}/backlogs", new SaveBacklogRequest("x", "gitlab", "https://evil.example.org", "o/r", "LAB_TOKEN", null), mia)).ShouldBe(HttpStatusCode.BadRequest);
        (await this.PostAsync($"/api/projects/{shop}/repositories", good with { ConnectionId = null, TokenEnvVar = $"stored:{id}" })).ShouldBe(HttpStatusCode.BadRequest);
        (await this.PostAsync($"/api/projects/{shop}/repositories", good)).ShouldBe(HttpStatusCode.Created);

        (await this.PutAsync(this.admin, id, new("Lab", "GitLab", "https://git.example.com", "variable", "LAB_TOKEN", null, false, [blog]))).ShouldBe(HttpStatusCode.BadRequest); // Shop still uses it.
        (await this.PutAsync(this.admin, id, new("Lab", "GitLab", "https://git.example.com", "variable", "LAB_TOKEN", null, false, [shop, blog]))).ShouldBe(HttpStatusCode.OK);
        (await this.PostAsync($"/api/projects/{blog}/repositories", good)).ShouldBe(HttpStatusCode.Created);
    }

    /// <summary>Whoever knows the address of a channel can post in it (ADR 0074).</summary>
    [Fact]
    public async Task AChannel_KeepsItsAddressSecret()
    {
        (await this.PostAsync("/api/connections", new SaveConnectionRequest("Team", "Chat", "https://chat.example.com/hook/abc", "token", null, "https://chat.example.com/hook/abc", true, null))).ShouldBe(HttpStatusCode.BadRequest);
        (await this.PostAsync("/api/connections", new SaveConnectionRequest("Team", "Chat", null, "none", null, null, true, null))).ShouldBe(HttpStatusCode.BadRequest);
        (await this.PostAsync("/api/connections", new SaveConnectionRequest("Team", "Chat", null, "token", null, "abc", true, null))).ShouldBe(HttpStatusCode.BadRequest);
        await this.ConnectAsync(new("Team", "Chat", null, "token", null, "https://chat.example.com/hook/abc", true, null));

        (await this.admin.GetStringAsync("/api/connections", TestContext.Current.CancellationToken)).ShouldNotContain("hook/abc");
        (await this.admin.GetStringAsync("/api/notification-channels", TestContext.Current.CancellationToken)).ShouldContain("Team");
    }

    /// <summary>A system without a connector sends its tickets (ADR 0057).</summary>
    [Fact]
    public async Task AnotherSystem_SendsItsTickets_WithTheTokenOfTheConnection()
    {
        var shop = await this.ProjectAsync("Shop");
        (await this.PostAsync("/api/connections", new SaveConnectionRequest("Desk", "Webhook", null, "none", null, null, true, null))).ShouldBe(HttpStatusCode.BadRequest); // Anybody could send.
        var id = await this.ConnectAsync(new("Desk", "Webhook", null, "token", null, "desk-secret", true, null));
        (await this.PostAsync($"/api/projects/{shop}/backlogs", new SaveBacklogRequest("Desk", "webhook", null, null, null, null))).ShouldBe(HttpStatusCode.BadRequest);
        var backlog = await this.ReadAsync<ProjectBacklogDto>(this.admin.PostAsJsonAsync(
            $"/api/projects/{shop}/backlogs", new SaveBacklogRequest("Desk", "webhook", null, null, null, null, ConnectionId: id), this.token));
        var other = await this.ReadAsync<ProjectBacklogDto>(this.admin.PostAsJsonAsync($"/api/projects/{shop}/backlogs", new SaveBacklogRequest("Own", "local", null, null, null, null), this.token));

        using var sender = this.factory.Server.CreateClient(); // Nobody is signed in.
        async Task<HttpResponseMessage> SendAsync(InboxTicket ticket, string? secret = "desk-secret", Guid? to = null)
        {
            sender.DefaultRequestHeaders.Authorization = secret is null ? null : new AuthenticationHeaderValue("Bearer", secret);
            return await sender.PostAsJsonAsync($"/api/projects/{shop}/backlogs/{to ?? backlog.Id}/inbox", ticket, this.token);
        }

        foreach (var (secret, to) in new (string?, Guid?)[] { (null, null), ("wrong", null), ("desk-secret", other.Id), ("desk-secret", Guid.NewGuid()) })
        {
            (await SendAsync(new("T-1", "a"), secret, to)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await SendAsync(new("T-1"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest); // New, and without a title.
        (await SendAsync(new("T-1", "a", State: "7"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await this.ReadAsync<InboxAnswer>(SendAsync(new("T-1", "Slow page", "text", "Bug", ["ui"])))).IsNew.ShouldBeTrue();
        (await this.ReadAsync<InboxAnswer>(SendAsync(new("T-1", State: "inProgress")))).IsNew.ShouldBeFalse();

        var item = (await this.admin.GetFromJsonAsync<BacklogItemsResponse>($"/api/projects/{shop}/backlogs/{backlog.Id}/items", this.token))!.Items.ShouldHaveSingleItem();
        (item.ExternalId, item.Title, item.Description, item.ItemTypeName, item.State).ShouldBe(("T-1", "Slow page", "text", "Bug", "InProgress")); // What was not said stayed.
    }

    [Theory]
    [InlineData("Gitea", "gitea", "owner/repo", "repo")]
    [InlineData("YouTrack", "youTrack", "SHOP", "SHOP} or {X")]
    [InlineData("OpenProject", "openProject", "web-shop", "a/b")]
    [InlineData("Redmine", "redmine", "web-shop", "")]
    [InlineData("ServiceNow", "serviceNow", "incident/Web team", "incident/a^ORb")]
    public async Task OwnServers_NeedAnAddress_AndAKeyThatFits(string kind, string source, string key, string wrong)
    {
        var shop = await this.ProjectAsync("Shop");
        (await this.PostAsync("/api/connections", new SaveConnectionRequest("T", kind, null, "token", null, "x", true, null))).ShouldBe(HttpStatusCode.BadRequest);
        var id = await this.ConnectAsync(new("T", kind, "https://t.example.com", "token", null, "x", true, null));
        (await this.PostAsync($"/api/projects/{shop}/backlogs", new SaveBacklogRequest("b", source, null, wrong, null, null, ConnectionId: id))).ShouldBe(HttpStatusCode.BadRequest);
        (await this.PostAsync($"/api/projects/{shop}/backlogs", new SaveBacklogRequest("b", source, null, key, null, null, ConnectionId: id))).ShouldBe(HttpStatusCode.Created);
    }

    [Fact]
    public async Task SeveralPeople_ShareADuty_AndItGivesJustThatRight()
    {
        var (shop, blog) = (await this.ProjectAsync("Shop"), await this.ProjectAsync("Blog"));
        var id = await this.ConnectAsync(new("Hub", "GitHub", null, "token", null, "one", false, [shop]));
        var (mia, miaId) = await this.PersonAsync("mia");
        var (tom, tomId) = await this.PersonAsync("tom");
        var (eve, eveId) = await this.PersonAsync("eve");
        ResponsibilityDto[] duties = [new(id, "Access", miaId), new(id, "Access", tomId), new(id, "Use", eveId)];
        (await mia.PutAsJsonAsync($"/api/responsibilities/{id}", duties, this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await this.PutAsync(mia, id, new("Hub", "GitHub", null, "token", null, "two", false, [shop]))).ShouldBe(HttpStatusCode.Forbidden);
        (await this.admin.PutAsJsonAsync($"/api/responsibilities/{id}", duties, this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        foreach (var person in new[] { mia, tom })
        {
            (await this.PutAsync(person, id, new("Hub", "GitHub", null, "token", null, "two", false, [shop]))).ShouldBe(HttpStatusCode.OK);
            (await this.PutAsync(person, id, new("Hub", "GitHub", null, "token", null, null, true, null))).ShouldBe(HttpStatusCode.Forbidden);
        }

        (await this.PutAsync(mia, id, new("Hub", "GitHub", null, "variable", "LOCALAI_API_KEY", null, false, [shop]))).ShouldBe(HttpStatusCode.BadRequest);
        (await this.PutAsync(eve, id, new("Hub", "GitHub", null, "token", null, null, false, [shop, blog]))).ShouldBe(HttpStatusCode.OK);
        (await this.PutAsync(eve, id, new("Hub", "GitHub", "https://evil.example.org", "token", null, null, false, [shop, blog]))).ShouldBe(HttpStatusCode.Forbidden);
        (await this.PostAsync("/api/connections", new SaveConnectionRequest("X", "GitHub", null, "none", null, null, true, null), eve)).ShouldBe(HttpStatusCode.Forbidden);

        var seen = (await eve.GetFromJsonAsync<ConnectionsResponse>("/api/connections", this.token))!.Connections.Single(c => c.Id == id);
        (seen.MayChangeAccess, seen.MayChangeUse).ShouldBe((false, true));
        (await eve.GetFromJsonAsync<ResponsibilitiesResponse>("/api/responsibilities", this.token))!.Responsibilities.Count.ShouldBe(3);
    }

    [Fact]
    public async Task WhatWasSetUpBefore_GetsOneConnection_ForItsProjects()
    {
        var (shop, blog) = (await this.ProjectAsync("Shop"), await this.ProjectAsync("Blog"));
        (await this.PostAsync($"/api/projects/{shop}/repositories", new SaveRepositoryRequest("a", "github", "https://github.com/o/a", null, "OLD_TOKEN"))).ShouldBe(HttpStatusCode.Created);
        (await this.PostAsync($"/api/projects/{shop}/repositories", new SaveRepositoryRequest("b", "github", "git@github.com:o/b.git", null, "OLD_TOKEN"))).ShouldBe(HttpStatusCode.Created);
        (await this.PostAsync($"/api/projects/{shop}/backlogs", new SaveBacklogRequest("issues", "github", null, "o/a", "OLD_TOKEN", null))).ShouldBe(HttpStatusCode.Created);
        (await this.PostAsync($"/api/projects/{shop}/backlogs", new SaveBacklogRequest("boards", "azureDevOps", "https://devops.example.com/main", "p", null, null))).ShouldBe(HttpStatusCode.Created);
        (await this.PostAsync($"/api/projects/{blog}/stages",
            new StageDto(Guid.Empty, "test", 1, "Test", "Ssh", "me@box", "make", null, "KEY", null, null, null, false, [], false))).ShouldBe(HttpStatusCode.OK);

        var all = (await this.admin.GetFromJsonAsync<ConnectionsResponse>("/api/connections", this.token))!.Connections;
        all.Select(c => (c.Kind, c.Address, c.CredentialVariable, c.Uses.Count, c.ForAllProjects, c.Projects.Single().Id)).ShouldBe(
            [("GitHub", null, "OLD_TOKEN", 3, false, shop), ("AzureDevOps", "https://devops.example.com/main", null, 1, false, shop), ("Ssh", "me@box", "KEY", 1, false, blog)], ignoreOrder: true);
    }

    private async Task<Guid> ProjectAsync(string name) =>
        (await this.ReadAsync<ProjectDetailDto>(this.admin.PostAsJsonAsync("/api/projects", new CreateProjectRequest(name, string.Empty, null, null), this.token))).Id;

    private async Task<ProjectDetailDto> DetailAsync(Guid project) => (await this.admin.GetFromJsonAsync<ProjectDetailDto>($"/api/projects/{project}", this.token))!;

    private async Task<Guid> ConnectAsync(SaveConnectionRequest request) =>
        (await this.ReadAsync<PersonDto>(this.admin.PostAsJsonAsync("/api/connections", request, this.token))).Id;

    private async Task<HttpStatusCode> PutAsync(HttpClient who, Guid id, SaveConnectionRequest request) =>
        (await who.PutAsJsonAsync($"/api/connections/{id}", request, this.token)).StatusCode;

    private async Task<HttpStatusCode> PostAsync<T>(string path, T body, HttpClient? who = null) =>
        (await (who ?? this.admin).PostAsJsonAsync(path, body, this.token)).StatusCode;

    private async Task<T> ReadAsync<T>(Task<HttpResponseMessage> sent)
    {
        using var response = await sent;
        response.IsSuccessStatusCode.ShouldBeTrue(await response.Content.ReadAsStringAsync(this.token));
        return (await response.Content.ReadFromJsonAsync<T>(this.token))!;
    }

    private async Task<(HttpClient Client, Guid Id)> PersonAsync(string name)
    {
        await this.admin.PostAsJsonAsync("/api/users", new CreateUserRequest(name, name, AgentFlowWebApplicationFactory.Password, false), this.token);
        var person = this.factory.AnonymousClient();
        var session = await this.ReadAsync<SessionDto>(person.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest(name, AgentFlowWebApplicationFactory.Password), this.token));
        person.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        var people = (await this.admin.GetFromJsonAsync<ResponsibilitiesResponse>("/api/responsibilities", this.token))!.People;
        return (person, people.Single(p => p.Name == name).Id);
    }
}
