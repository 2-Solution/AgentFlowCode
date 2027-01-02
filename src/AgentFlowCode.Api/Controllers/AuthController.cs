namespace AgentFlowCode.Api.Controllers;

using System.Security.Claims;
using AgentFlowCode.Api.Contracts;
using AgentFlowCode.Api.Security;
using AgentFlowCode.Application.Users;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

/// <summary>Sign-in, sign-out and the signed-in person (ADR 0040).</summary>
[ApiController]
[Route("api/auth")]
[Produces("application/json")]
public sealed class AuthController(SignInService signIn, ILdapDirectory ldap, IUserStore users) : ControllerBase
{
    /// <summary>Which ways to sign in exist.</summary>
    [HttpGet("modes")]
    [AllowAnonymous]
    public async Task<SignInModesDto> Modes(CancellationToken cancellationToken) =>
        new(signIn.IsStandard || ldap.IsEnabled, signIn.IsOidc, await signIn.NeedsSetupAsync(cancellationToken));

    [HttpPost("sign-in")]
    [AllowAnonymous]
    public async Task<IActionResult> SignIn([FromBody] SignInRequest request, CancellationToken cancellationToken) =>
        await signIn.SignInAsync(request.UserName ?? string.Empty, request.Password ?? string.Empty, cancellationToken) is { } session
            ? this.Ok(session)
            : this.Unauthorized(new ValidationProblemDto(["Name or password is wrong, or the user is locked for a while."]));

    /// <summary>The second part for who has an authenticator app (ADR 0064). 400: the password is needed again.</summary>
    [HttpPost("sign-in/two-factor")]
    [AllowAnonymous]
    public async Task<IActionResult> SignInTwoFactor([FromBody] TwoFactorSignInRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.Challenge))
        {
            return this.Unauthorized(new ValidationProblemDto(["Sign in with name and password first."]));
        }

        var (isInTime, token) = await signIn.SignInWithNumberAsync(request.Challenge, request.Code ?? string.Empty, cancellationToken);
        return token is not null ? this.Ok(new SessionDto(token))
            : isInTime ? this.Unauthorized(new ValidationProblemDto(["This number is wrong or used already, or the user is locked for a while."]))
            : this.BadRequest(new ValidationProblemDto(["That took too long. Sign in again."]));
    }

    [HttpPost("sign-in/oidc")]
    [AllowAnonymous]
    public async Task<IActionResult> SignInOidc([FromBody] OidcSignInRequest request, CancellationToken cancellationToken) =>
        await signIn.SignInWithIdTokenAsync(request.IdToken ?? string.Empty, cancellationToken) is { } token
            ? this.Ok(new SessionDto(token))
            : this.Unauthorized(new ValidationProblemDto(["This account may not sign in here."]));

    /// <summary>Creates the first administrator with the code from the log of the API.</summary>
    [HttpPost("setup")]
    [AllowAnonymous]
    public async Task<IActionResult> SetUp([FromBody] SetupRequest request, CancellationToken cancellationToken)
    {
        var (token, error) = await signIn.SetUpAsync(
            request.Code ?? string.Empty, request.UserName ?? string.Empty, request.DisplayName ?? string.Empty, request.Password ?? string.Empty, cancellationToken);
        return token is null ? this.BadRequest(new ValidationProblemDto([error!])) : this.Ok(new SessionDto(token));
    }

    [HttpGet("me")]
    public async Task<IActionResult> Me(CancellationToken cancellationToken) =>
        await users.GetAsync(this.UserId, cancellationToken) is { } user ? this.Ok(UserDto.Of(user)) : this.Unauthorized();

    /// <summary>Changes the own name; from a directory or provider it comes from there.</summary>
    [HttpPut("me")]
    public async Task<IActionResult> ChangeMe([FromBody] ChangeMeRequest request, CancellationToken cancellationToken)
    {
        var name = request.DisplayName?.Trim() ?? string.Empty;
        if (name.Length is 0 or > 200 || await users.GetAsync(this.UserId, cancellationToken) is not { Source: UserSource.Local } user)
        {
            return this.BadRequest(new ValidationProblemDto([name.Length is 0 or > 200 ? "A name is required, with at most 200 characters." : "Your name is managed where your account comes from."]));
        }

        user.DisplayName = name;
        await users.UpdateAsync(user, cancellationToken);
        return this.Ok(UserDto.Of(user));
    }

    /// <summary>Gives a key for an authenticator app; nothing changes until a number of it is confirmed.</summary>
    [HttpPost("two-factor")]
    public async Task<IActionResult> StartTwoFactor([FromBody] PasswordRequest request, CancellationToken cancellationToken) =>
        await signIn.StartTwoFactorAsync(this.UserId, request.Password ?? string.Empty, cancellationToken) is { } key
            ? this.Ok(key)
            : this.BadRequest(new ValidationProblemDto(["The password is wrong, or two-factor sign-in is on already."]));

    /// <summary>Turns it on; every other session of the user ends.</summary>
    [HttpPost("two-factor/confirm")]
    public async Task<IActionResult> ConfirmTwoFactor([FromBody] TwoFactorCodeRequest request, CancellationToken cancellationToken)
    {
        if (await signIn.ConfirmTwoFactorAsync(this.UserId, request.Code ?? string.Empty, cancellationToken) is not { } codes)
        {
            return this.BadRequest(new ValidationProblemDto(["This number is wrong. Is the clock of the device right?"]));
        }

        await users.RemoveSessionsAsync(this.UserId, this.User.FindFirstValue("session"), cancellationToken);
        return this.Ok(new EmergencyCodesDto(codes));
    }

    [HttpPost("two-factor/off")]
    public async Task<IActionResult> EndTwoFactor([FromBody] PasswordRequest request, CancellationToken cancellationToken)
    {
        if (await signIn.CheckPasswordAsync(this.UserId, request.Password ?? string.Empty, cancellationToken) is not { } user)
        {
            return this.BadRequest(new ValidationProblemDto(["The password is wrong."]));
        }

        SignInService.ForgetTwoFactor(user);
        await users.UpdateAsync(user, cancellationToken);
        return this.NoContent();
    }

    [HttpPost("sign-out")]
    public async Task<IActionResult> SignOutSession(CancellationToken cancellationToken)
    {
        await users.RemoveSessionAsync(this.User.FindFirstValue("session")!, cancellationToken);
        return this.NoContent();
    }

    /// <summary>Changes the own password; every other session of the user ends.</summary>
    [HttpPost("password")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var next = request.NewPassword ?? string.Empty;
        if (SignInService.Weakness(next) is { } weakness)
        {
            return this.BadRequest(new ValidationProblemDto([weakness]));
        }

        if (await users.GetAsync(this.UserId, cancellationToken) is not { Source: UserSource.Local }
            || await signIn.CheckPasswordAsync(this.UserId, request.CurrentPassword ?? string.Empty, cancellationToken) is not { } user)
        {
            return this.BadRequest(new ValidationProblemDto(["The current password is wrong."]));
        }

        user.PasswordHash = SignInService.HashPassword(user, next);
        await users.UpdateAsync(user, cancellationToken);
        await users.RemoveSessionsAsync(user.Id, this.User.FindFirstValue("session"), cancellationToken);
        return this.NoContent();
    }

    private Guid UserId => Guid.Parse(this.User.FindFirstValue(ClaimTypes.NameIdentifier)!);
}

/// <summary>Management of the users, for administrators.</summary>
[ApiController]
[Route("api/users")]
[Produces("application/json")]
[Authorize(Roles = SessionAuthenticationHandler.AdminRole)]
public sealed class UsersController(SignInService signIn, IUserStore users) : ControllerBase
{
    [HttpGet]
    public async Task<IReadOnlyList<UserDto>> List(CancellationToken cancellationToken) =>
        [.. (await users.ListAsync(cancellationToken)).Select(UserDto.Of)];

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateUserRequest request, CancellationToken cancellationToken)
    {
        if (!signIn.IsStandard)
        {
            return this.BadRequest(new ValidationProblemDto(["Own users are switched off."]));
        }

        var (user, error) = await signIn.CreateAsync(
            request.UserName ?? string.Empty, request.DisplayName ?? string.Empty, request.Password ?? string.Empty, request.IsAdmin, cancellationToken);
        return user is null ? this.BadRequest(new ValidationProblemDto([error!])) : this.Ok(UserDto.Of(user));
    }

    /// <summary>Changes name, role, state or password of a user. What is null stays.</summary>
    [HttpPut("{id:guid}")]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateUserRequest request, CancellationToken cancellationToken)
    {
        if (await users.GetAsync(id, cancellationToken) is not { } user)
        {
            return this.NotFound();
        }

        if (user.Source != UserSource.Local && (request.DisplayName is not null || request.IsAdmin is not null || request.NewPassword is not null))
        {
            return this.BadRequest(new ValidationProblemDto(["Name, role and password of this user are managed where the user comes from."]));
        }

        var own = id.ToString() == this.User.FindFirstValue(ClaimTypes.NameIdentifier);
        if (own && (request.IsDisabled == true || request.IsAdmin == false))
        {
            return this.BadRequest(new ValidationProblemDto(["You cannot disable yourself or give up your own administration."]));
        }

        if (request.NewPassword is { } password)
        {
            if (SignInService.Weakness(password) is { } weakness)
            {
                return this.BadRequest(new ValidationProblemDto([weakness]));
            }

            user.PasswordHash = SignInService.HashPassword(user, password);
            (user.FailedSignIns, user.LockedUntil) = (0, null);
        }

        if (request.WithoutTwoFactor == true)
        {
            SignInService.ForgetTwoFactor(user);
        }

        user.DisplayName = string.IsNullOrWhiteSpace(request.DisplayName) ? user.DisplayName : request.DisplayName.Trim();
        user.IsAdmin = request.IsAdmin ?? user.IsAdmin;
        user.MayWriteSteps = request.MayWriteSteps ?? user.MayWriteSteps;
        user.IsDisabled = request.IsDisabled ?? user.IsDisabled;
        await users.UpdateAsync(user, cancellationToken);
        if (user.IsDisabled || request.NewPassword is not null)
        {
            await users.RemoveSessionsAsync(id, own ? this.User.FindFirstValue("session") : null, cancellationToken);
        }

        return this.Ok(UserDto.Of(user));
    }
}
