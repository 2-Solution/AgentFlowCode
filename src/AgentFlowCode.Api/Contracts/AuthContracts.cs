namespace AgentFlowCode.Api.Contracts;

using AgentFlowCode.Domain;

public sealed record SignInRequest(string? UserName, string? Password);

/// <param name="Challenge">What the answer to the right password gave.</param>
/// <param name="Code">The number of the authenticator app, or a code for an emergency.</param>
public sealed record TwoFactorSignInRequest(string? Challenge, string? Code);

public sealed record PasswordRequest(string? Password);

public sealed record TwoFactorCodeRequest(string? Code);

/// <summary>To be taken over into an authenticator app; shown only while two-factor sign-in is set up.</summary>
public sealed record TwoFactorKeyDto(string Key, string Address);

/// <summary>Shown once.</summary>
public sealed record EmergencyCodesDto(IReadOnlyList<string> Codes);

public sealed record ChangeMeRequest(string? DisplayName);

public sealed record OidcSignInRequest(string? IdToken);

public sealed record SetupRequest(string? Code, string? UserName, string? DisplayName, string? Password);

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

public sealed record CreateUserRequest(string? UserName, string? DisplayName, string? Password, bool IsAdmin);

public sealed record UpdateUserRequest(string? DisplayName = null, bool? IsAdmin = null, bool? IsDisabled = null, string? NewPassword = null, bool? WithoutTwoFactor = null, bool? MayWriteSteps = null);

/// <param name="Token">Sent as "Authorization: Bearer ..." with every request.</param>
/// <param name="Challenge">Set instead of a token when a number of the authenticator app is needed as well.</param>
public sealed record SessionDto(string Token, string? Challenge = null);

/// <param name="Password">Name and password: own users or LDAP.</param>
/// <param name="NeedsSetup">There is no administrator yet.</param>
public sealed record SignInModesDto(bool Password, bool Oidc, bool NeedsSetup);

public sealed record UserDto(
    Guid Id, string UserName, string DisplayName, string Source, bool IsAdmin, bool IsDisabled, bool IsLocked, DateTimeOffset? LastSignInAt, bool HasTwoFactor = false, bool MayWriteSteps = false)
{
    public static UserDto Of(User user) => new(
        user.Id, user.UserName, user.DisplayName, user.Source, user.IsAdmin, user.IsDisabled, user.LockedUntil > DateTimeOffset.UtcNow, user.LastSignInAt, user.TwoFactorSince is not null, user.MayWriteSteps);
}
