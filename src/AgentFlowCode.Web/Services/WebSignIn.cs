namespace AgentFlowCode.Web.Services;

using System.Net.Http.Headers;
using System.Security.Claims;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;

/// <summary>Signs a browser in: the API checks the proof and gives a session, the cookie keeps it.</summary>
public static class WebSignIn
{
    public const string ApiClientName = "api";

    public static void Add(IServiceCollection services, IConfiguration configuration)
    {
        var oidc = configuration.GetSection("Authentication:Oidc").Get<OidcOptions>() ?? new OidcOptions();
        var secretName = configuration["Authentication:Oidc:ClientSecretEnvVar"];
        var authentication = services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(options =>
        {
            options.LoginPath = "/sign-in";
            options.AccessDeniedPath = "/sign-in";
            options.Cookie.Name = "AgentFlowCode";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.ExpireTimeSpan = TimeSpan.FromDays(1); // The session at the API ends earlier.
            options.Events.OnValidatePrincipal = async context =>
            {
                // A page load asks the API, so a disabled user is out at once.
                var token = context.Principal?.FindFirst(SessionToken.Claim)?.Value;
                if (token is null || await PrincipalAsync(context.HttpContext, token) is not { } principal)
                {
                    context.RejectPrincipal();
                    await context.HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                    return;
                }

                context.ReplacePrincipal(principal);
            };
        });
        if (oidc.Authority.Length > 0)
        {
            authentication.AddOpenIdConnect(options =>
            {
                options.Authority = oidc.Authority;
                options.ClientId = oidc.ClientId;
                options.ClientSecret = string.IsNullOrEmpty(secretName) ? null : Environment.GetEnvironmentVariable(secretName);
                options.RequireHttpsMetadata = !oidc.Authority.StartsWith("http://localhost", StringComparison.Ordinal);
                options.ResponseType = "code";
                options.Scope.Add("email");
                options.MapInboundClaims = false;
                options.Events.OnTokenValidated = async context =>
                {
                    using var response = await Client(context.HttpContext).PostAsJsonAsync(
                        "api/auth/sign-in/oidc", new OidcSignInRequest(context.TokenEndpointResponse?.IdToken ?? context.ProtocolMessage.IdToken));
                    var session = response.IsSuccessStatusCode ? await response.Content.ReadFromJsonAsync<SessionDto>() : null;
                    context.Principal = session is null ? null : await PrincipalAsync(context.HttpContext, session.Token);
                    if (context.Principal is null)
                    {
                        context.Fail("This account may not sign in here.");
                    }
                };
                options.Events.OnRemoteFailure = context =>
                {
                    context.Response.Redirect("/sign-in?failed=1");
                    context.HandleResponse();
                    return Task.CompletedTask;
                };
            });
        }

        services.AddAuthorization();
        services.AddCascadingAuthenticationState();
        services.AddScoped<SessionToken>();
    }

    public static void Map(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/sign-in/oidc", (string? returnUrl) => Results.Challenge(
            new AuthenticationProperties { RedirectUri = Local(returnUrl) }, [OpenIdConnectDefaults.AuthenticationScheme])).AllowAnonymous();
        endpoints.MapPost("/sign-out", async (HttpContext context, IAntiforgery antiforgery) =>
        {
            await antiforgery.ValidateRequestAsync(context);
            if (context.User.FindFirst(SessionToken.Claim)?.Value is { } token)
            {
                using var request = new HttpRequestMessage(HttpMethod.Post, "api/auth/sign-out");
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                using var _ = await Client(context).SendAsync(request);
            }

            await context.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.LocalRedirect("/sign-in");
        }).DisableAntiforgery(); // Checked above; the form is no Blazor form.
    }

    public static async Task<bool> SignInAsync(HttpContext context, string token)
    {
        if (await PrincipalAsync(context, token) is not { } principal)
        {
            return false;
        }

        await context.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
        return true;
    }

    /// <summary>Only a path of this site, never another address.</summary>
    public static string Local(string? returnUrl) =>
        returnUrl is ['/', ..] && returnUrl is not ['/', '/' or '\\', ..] && !returnUrl.Any(char.IsControl) ? returnUrl : "/";

    private static HttpClient Client(HttpContext context) =>
        context.RequestServices.GetRequiredService<IHttpClientFactory>().CreateClient(ApiClientName);

    private static async Task<ClaimsPrincipal?> PrincipalAsync(HttpContext context, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "api/auth/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await Client(context).SendAsync(request, context.RequestAborted);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        var user = (await response.Content.ReadFromJsonAsync<UserDto>(context.RequestAborted))!;
        var identity = new ClaimsIdentity(
            [new(ClaimTypes.Name, user.DisplayName), new("user-name", user.UserName), new("source", user.Source), new(SessionToken.Claim, token)],
            CookieAuthenticationDefaults.AuthenticationScheme);
        if (user.IsAdmin)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, SessionAuthenticationHandler.AdminRole));
        }

        return new ClaimsPrincipal(identity);
    }
}
