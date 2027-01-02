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

    /// <summary>Issue #111: with an authenticator app the password alone opens nothing.</summary>
    [Fact]
    public async Task TwoFactor_AsksForANumber_ThatWorksOnce_AndCanBeTurnedOff()
    {
        const string Password = AgentFlowWebApplicationFactory.Password;
        var admin = this.factory.CreateClient();
        var mia = (await (await admin.PostAsJsonAsync("/api/users", new CreateUserRequest("mia", "Mia", Password, false), this.token)).Content.ReadFromJsonAsync<UserDto>(this.token))!;
        var member = await this.SignInAsync("mia", Password);
        var elsewhere = await this.SignInAsync("mia", Password);
        var anonymous = this.factory.AnonymousClient();
        Task<HttpResponseMessage> Post(HttpClient client, string route, object body) => client.PostAsJsonAsync("/api/auth/" + route, body, this.token);
        async Task<SessionDto> KnowsPasswordAsync() => (await (await Post(anonymous, "sign-in", new SignInRequest("mia", Password))).Content.ReadFromJsonAsync<SessionDto>(this.token))!;
        static string Number(string key, int ahead = 0) => TwoFactor.NumberAt(key, TwoFactor.StepAt(DateTimeOffset.UtcNow) + ahead);

        (await Post(member, "two-factor", new PasswordRequest("wrong"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var key = (await (await Post(member, "two-factor", new PasswordRequest(Password))).Content.ReadFromJsonAsync<TwoFactorKeyDto>(this.token))!.Key;
        (await KnowsPasswordAsync()).Token.ShouldNotBeEmpty("it counts only once it is confirmed");
        (await Post(member, "two-factor/confirm", new TwoFactorCodeRequest("abc"))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var confirmed = Number(key);
        var codes = (await (await Post(member, "two-factor/confirm", new TwoFactorCodeRequest(confirmed))).Content.ReadFromJsonAsync<EmergencyCodesDto>(this.token))!.Codes;

        (await elsewhere.GetAsync("/api/auth/me", this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        var me = await (await member.GetAsync("/api/auth/me", this.token)).Content.ReadAsStringAsync(this.token);
        me.ShouldContain("\"hasTwoFactor\":true");
        me.ShouldNotContain(key);

        var asked = await KnowsPasswordAsync();
        asked.Token.ShouldBeEmpty();
        (await Post(anonymous, "sign-in/two-factor", new TwoFactorSignInRequest("made up", Number(key)))).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await Post(anonymous, "sign-in/two-factor", new TwoFactorSignInRequest(asked.Challenge, confirmed))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized, "used already");
        var session = (await (await Post(anonymous, "sign-in/two-factor", new TwoFactorSignInRequest(asked.Challenge, Number(key, 1)))).Content.ReadFromJsonAsync<SessionDto>(this.token))!;
        session.Token.ShouldNotBeEmpty();
        (await Post(anonymous, "sign-in/two-factor", new TwoFactorSignInRequest(asked.Challenge, codes[0]))).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await Post(anonymous, "sign-in/two-factor", new TwoFactorSignInRequest(asked.Challenge, codes[0]))).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // An administrator helps who lost the device.
        (await admin.PutAsJsonAsync($"/api/users/{mia.Id}", new UpdateUserRequest(WithoutTwoFactor: true), this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await KnowsPasswordAsync()).Token.ShouldNotBeEmpty();
    }

    [Fact]
    public async Task WrongNumbers_LockTheUser_AlsoWithTheRightPasswordInBetween()
    {
        const string Password = AgentFlowWebApplicationFactory.Password;
        var person = this.factory.CreateClient();
        var key = (await (await person.PostAsJsonAsync("/api/auth/two-factor", new PasswordRequest(Password), this.token)).Content.ReadFromJsonAsync<TwoFactorKeyDto>(this.token))!.Key;
        var codes = (await (await person.PostAsJsonAsync("/api/auth/two-factor/confirm", new TwoFactorCodeRequest(TwoFactor.NumberAt(key, TwoFactor.StepAt(DateTimeOffset.UtcNow))), this.token)).Content.ReadFromJsonAsync<EmergencyCodesDto>(this.token))!.Codes;
        var anonymous = this.factory.AnonymousClient();
        string? challenge = null;
        for (var i = 0; i < 5; i++)
        {
            challenge = (await (await anonymous.PostAsJsonAsync("/api/auth/sign-in", new SignInRequest("tester", Password), this.token)).Content.ReadFromJsonAsync<SessionDto>(this.token))!.Challenge;
            (await anonymous.PostAsJsonAsync("/api/auth/sign-in/two-factor", new TwoFactorSignInRequest(challenge, "WRONG-WRONG"), this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
        }

        (await anonymous.PostAsJsonAsync("/api/auth/sign-in/two-factor", new TwoFactorSignInRequest(challenge, codes[0]), this.token)).StatusCode.ShouldBe(HttpStatusCode.Unauthorized);

        // Who is signed in can still not turn it off without the password.
        (await person.PostAsJsonAsync("/api/auth/two-factor/off", new PasswordRequest("wrong"), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }

    [Fact]
    public async Task OwnName_IsChangedByThePerson()
    {
        var person = this.factory.CreateClient();
        (await person.PutAsJsonAsync("/api/auth/me", new ChangeMeRequest(" "), this.token)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        (await person.PutAsJsonAsync("/api/auth/me", new ChangeMeRequest("Tess T."), this.token)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await person.GetFromJsonAsync<UserDto>("/api/auth/me", this.token))!.DisplayName.ShouldBe("Tess T.");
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
