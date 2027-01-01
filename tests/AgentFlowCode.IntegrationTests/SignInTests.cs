namespace AgentFlowCode.IntegrationTests;

using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

/// <summary>Sign-in over the real API (issue #36, ADR 0040).</summary>
public sealed class SignInTests : IDisposable
{
    private readonly AgentFlowWebApplicationFactory factory = new();
    private readonly CancellationToken token = TestContext.Current.CancellationToken;

    public void Dispose() => this.factory.Dispose();

    [Fact]
    public async Task EveryAction_NeedsASignIn_ExceptTheSignInItself()
    {
        var anonymous = this.factory.AnonymousClient();
        var open = new List<string>();
        foreach (var action in this.factory.Services.GetRequiredService<IActionDescriptorCollectionProvider>()
            .ActionDescriptors.Items.OfType<ControllerActionDescriptor>())
        {
            var method = action.ActionConstraints!.OfType<Microsoft.AspNetCore.Mvc.ActionConstraints.HttpMethodActionConstraint>().Single().HttpMethods.Single();
            var path = System.Text.RegularExpressions.Regex.Replace(action.AttributeRouteInfo!.Template!, "{[^}]*}", Guid.Empty.ToString());
            using var request = new HttpRequestMessage(new HttpMethod(method), "/" + path)
            {
                Content = method is "GET" or "DELETE" ? null : JsonContent.Create(new { }),
            };
            if ((await anonymous.SendAsync(request, this.token)).StatusCode != HttpStatusCode.Unauthorized)
            {
                open.Add(action.ActionName);
            }
        }

        // A refused sign-in answers 401 as well.
        open.Order().ShouldBe(["Modes", "SetUp"]);
        (await anonymous.GetAsync("/health", this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await anonymous.PostAsync("/hubs/runs/negotiate", null, this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task Setup_NeedsTheCode_AndWorksOnce()
    {
        var anonymous = this.factory.AnonymousClient();
        (await anonymous.GetFromJsonAsync<SignInModesDto>("/api/auth/modes", this.token))!.NeedsSetup.ShouldBeTrue();

        var wrong = await anonymous.PostAsJsonAsync("/api/auth/setup", new SetupRequest("0000", "eve", "Eve", AgentFlowWebApplicationFactory.Password), this.token);
        wrong.StatusCode.ShouldBe(HttpStatusCode.BadRequest);

        _ = this.factory.CreateClient(); // Creates an administrator.
        (await anonymous.GetFromJsonAsync<SignInModesDto>("/api/auth/modes", this.token))!.NeedsSetup.ShouldBeFalse();
    }

    [Fact]
    public async Task Member_CannotManageUsers_AndIsOutWhenDisabled()
    {
        var admin = this.factory.CreateClient();
        var created = await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("Mia", "Mia Member", AgentFlowWebApplicationFactory.Password, false), this.token);
        var mia = (await created.Content.ReadFromJsonAsync<UserDto>(this.token))!;
        var member = await this.SignInAsync("mia", AgentFlowWebApplicationFactory.Password);

        (await member.GetAsync("/api/users", this.token)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await member.GetAsync("/api/tasks", this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await member.GetFromJsonAsync<UserDto>("/api/auth/me", this.token))!.DisplayName.ShouldBe("Mia Member");
        (await created.Content.ReadAsStringAsync(this.token)).ShouldNotContain("assword");

        await admin.PutAsJsonAsync($"/api/users/{mia.Id}", new UpdateUserRequest(IsDisabled: true), this.token);
        (await member.GetAsync("/api/tasks", this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SignOut_EndsTheSession()
    {
        _ = this.factory.CreateClient();
        var client = await this.SignInAsync("TESTER", AgentFlowWebApplicationFactory.Password);

        (await client.PostAsync("/api/auth/sign-out", null, this.token)).StatusCode.ShouldBe(HttpStatusCode.NoContent);

        (await client.GetAsync("/api/auth/me", this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task WrongPasswords_LockTheUser_EvenWhenSentAtOnce()
    {
        _ = this.factory.CreateClient();
        var anonymous = this.factory.AnonymousClient();

        var attempts = await Task.WhenAll(Enumerable.Range(0, 5).Select(i => anonymous.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("tester", $"wrong {i}"), this.token)));

        attempts.ShouldAllBe(a => a.StatusCode == HttpStatusCode.Unauthorized);
        (await anonymous.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("tester", AgentFlowWebApplicationFactory.Password), this.token))
            .StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task LiveConnection_WorksWithTheSession()
    {
        var session = this.factory.CreateClient().DefaultRequestHeaders.Authorization!.Parameter;
        await using var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(this.factory.Server.BaseAddress, "/hubs/runs"), http =>
            {
                http.HttpMessageHandlerFactory = _ => this.factory.Server.CreateHandler();
                http.Transports = Microsoft.AspNetCore.Http.Connections.HttpTransportType.LongPolling;
                http.AccessTokenProvider = () => Task.FromResult(session);
            }).Build();

        await connection.StartAsync(this.token);

        connection.State.ShouldBe(HubConnectionState.Connected);
    }

    private async Task<HttpClient> SignInAsync(string name, string password)
    {
        var client = this.factory.AnonymousClient();
        var response = await client.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest(name, password), this.token);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", (await response.Content.ReadFromJsonAsync<SessionDto>(this.token))!.Token);
        return client;
    }
}
