namespace AgentFlowCode.Web.Services;

using Microsoft.AspNetCore.Components.Authorization;

/// <summary>
/// The session of the signed-in person at the API (ADR 0040). It lives in the
/// encrypted sign-in cookie and never reaches a script in the browser.
/// </summary>
public sealed class SessionToken(AuthenticationStateProvider state)
{
    public const string Claim = "api-session";

    public async Task<string?> GetAsync() => (await state.GetAuthenticationStateAsync()).User.FindFirst(Claim)?.Value;
}
