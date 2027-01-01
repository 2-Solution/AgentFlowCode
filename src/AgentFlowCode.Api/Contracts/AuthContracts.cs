namespace AgentFlowCode.Api.Contracts;

using AgentFlowCode.Domain;

public sealed record SignInRequest(string? UserName, string? Password);

public sealed record OidcSignInRequest(string? IdToken);

public sealed record SetupRequest(string? Code, string? UserName, string? DisplayName, string? Password);

public sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);

public sealed record CreateUserRequest(string? UserName, string? DisplayName, string? Password, bool IsAdmin);

public sealed record UpdateUserRequest(string? DisplayName = null, bool? IsAdmin = null, bool? IsDisabled = null, string? NewPassword = null);

/// <param name="Token">Sent as "Authorization: Bearer ..." with every request.</param>
public sealed record SessionDto(string Token);

/// <param name="Password">Name and password: own users or LDAP.</param>
/// <param name="NeedsSetup">There is no administrator yet.</param>
public sealed record SignInModesDto(bool Password, bool Oidc, bool NeedsSetup);

public sealed record UserDto(
    Guid Id, string UserName, string DisplayName, string Source, bool IsAdmin, bool IsDisabled, bool IsLocked, DateTimeOffset? LastSignInAt)
{
    public static UserDto Of(User user) => new(
        user.Id, user.UserName, user.DisplayName, user.Source, user.IsAdmin, user.IsDisabled, user.LockedUntil > DateTimeOffset.UtcNow, user.LastSignInAt);
}
