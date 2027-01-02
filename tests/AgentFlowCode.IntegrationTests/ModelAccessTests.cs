namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Shouldly;
using Xunit;

/// <summary>How an agent reaches a model, and what an endpoint speaks (ADR 0053).</summary>
public sealed class ModelAccessTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;
    private readonly HttpClient admin;

    public ModelAccessTests() => this.admin = this.factory.CreateClient();

    public void Dispose() => this.factory.Dispose();

    [Fact]
    public async Task Access_IsChosenChangedAndTakenBack()
    {
        var id = await this.AddAsync("http://localhost:1/v1");
        (await this.PutAsync("claude", new("endpoint", id, null))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        var claude = await this.AgentAsync("claude");
        (claude.Access, claude.Endpoint, claude.Model, claude.IsSetUp).ShouldBe(("endpoint", "Models", "m", true));
        (await this.AgentAsync("codex")).IsSetUp.ShouldBeFalse();

        (await this.PutAsync("claude", new("subscription", null, null))).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await this.AgentAsync("claude")).Endpoint.ShouldBeNull();

        // The endpoint goes, the choice stays and says what is missing.
        await this.PutAsync("claude", new("endpoint", id, null));
        (await this.admin.DeleteAsync($"/api/inference-systems/{id}", this.token)).IsSuccessStatusCode.ShouldBeTrue();
        claude = await this.AgentAsync("claude");
        (claude.Access, claude.EndpointId).ShouldBe(("endpoint", null));

        (await this.admin.DeleteAsync("/api/agents/claude/access", this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);
        (await this.AgentAsync("claude")).Access.ShouldBeNull();
    }

    [Fact]
    public async Task Access_RefusesWhatCannotWork_AndEverybodyButAdministrators()
    {
        foreach (var (harness, request) in new (string, SaveAgentAccessRequest)[]
        {
            ("nobody", new("subscription", null, null)), ("claude", new("magic", null, null)), ("claude", new("endpoint", Guid.NewGuid(), null)),
            ("opencode", new("subscription", null, "no-provider")), ("claude", new("subscription", null, "--danger")), ("claude", new("subscription", null, "a b")),
        })
        {
            (await this.PutAsync(harness, request)).StatusCode.ShouldBe(HttpStatusCode.BadRequest, $"{harness} {request}");
        }

        using var member = await this.MemberAsync();
        // Issue #107: who names the variable of a key and the address it goes to must be an administrator.
        var server = new SaveInferenceSystemRequest("Mine", "openai-compatible", "http://localhost/v1", "m", [], "SOME_KEY", null, false);
        (await member.PostAsJsonAsync("/api/inference-systems", server, this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.PutAsJsonAsync($"/api/inference-systems/{Guid.NewGuid()}", server, this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.DeleteAsync($"/api/inference-systems/{Guid.NewGuid()}", this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.PutAsJsonAsync("/api/agents/claude/access", new SaveAgentAccessRequest("subscription", null, null), this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task Endpoint_TellsItsModelsAndInterfaces_WithoutStartingAModel()
    {
        var asked = new List<string>();
        var builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        await using var server = builder.Build();
        server.Urls.Add("http://127.0.0.1:0");
        server.MapGet("/v1/models", () => Results.Json(new { data = new[] { new { id = "m" }, new { id = "b" } } }));
        server.MapPost("/v1/messages", async (HttpRequest request) =>
        {
            lock (asked) { asked.Add("messages"); }
            return await new StreamReader(request.Body).ReadToEndAsync() == "{" ? Results.BadRequest() : Results.Ok();
        });
        await server.StartAsync(this.token);

        var id = await this.AddAsync(server.Urls.First() + "/v1");
        var state = await this.admin.GetFromJsonAsync<InferenceStateDto>($"/api/inference-systems/{id}/state", this.token);

        state!.IsReachable.ShouldBeTrue();
        state.Problem.ShouldBeNull();
        state.Models.ShouldBe(["b", "m"]);
        state.Interfaces.ShouldBe(["messages"]);
        asked.ShouldHaveSingleItem();

        await server.StopAsync(this.token);
        var gone = await this.admin.GetFromJsonAsync<InferenceStateDto>($"/api/inference-systems/{id}/state", this.token);
        gone!.IsReachable.ShouldBeFalse();
        gone.Interfaces.ShouldBeNull();
    }

    private async Task<Guid> AddAsync(string url) =>
        (await (await this.admin.PostAsJsonAsync("/api/inference-systems", new SaveInferenceSystemRequest("Models", "openai-compatible", url, "m", [], null, null, true), this.token))
            .Content.ReadFromJsonAsync<InferenceSystemDto>(this.token))!.Id;

    [Fact]
    public async Task HostsAndSignIns_AreForAdministratorsOnly()
    {
        using var member = await this.MemberAsync();
        (await member.PostAsJsonAsync("/api/agent-hosts", new AgentHostRequest("http://llm.lan:8080"), this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.DeleteAsync("/api/agent-hosts?address=http%3A%2F%2Fllm.lan%3A8080", this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.PostAsync("/api/agents/claude/sign-in", null, this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.GetAsync("/api/agents/claude/sign-in", this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.PostAsJsonAsync("/api/agents/claude/sign-in/input", new AgentLoginInput("x"), this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        // No agents and no proxy run beside the tests, and both say so.
        (await this.admin.GetFromJsonAsync<AgentHostsDto>("/api/agent-hosts", this.token))!.IsManaged.ShouldBeFalse();
        (await this.admin.PostAsJsonAsync("/api/agent-hosts", new AgentHostRequest("http://llm.lan:8080"), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await this.admin.PostAsync("/api/agents/claude/sign-in", null, this.token)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await this.admin.PostAsJsonAsync("/api/agents/claude/sign-in/input", new AgentLoginInput("a\nb"), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    private async Task<HttpClient> MemberAsync()
    {
        await this.admin.PostAsJsonAsync("/api/users", new CreateUserRequest("mia", "Mia", AgentFlowWebApplicationFactory.Password, false), this.token);
        var member = this.factory.CreateClient();
        var session = await (await member.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("mia", AgentFlowWebApplicationFactory.Password), this.token)).Content.ReadFromJsonAsync<SessionDto>(this.token);
        member.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session!.Token);
        return member;
    }

    private Task<HttpResponseMessage> PutAsync(string harness, SaveAgentAccessRequest request) => this.admin.PutAsJsonAsync($"/api/agents/{harness}/access", request, this.token);

    private async Task<AgentSignInDto> AgentAsync(string harness) =>
        (await this.admin.GetFromJsonAsync<List<AgentSignInDto>>("/api/agents", this.token))!.Single(a => a.Harness == harness);
}
