namespace AgentFlowCode.Api.Security;

using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using AgentFlowCode.Api.Assistant;
using AgentFlowCode.Application.Assistant;
using AgentFlowCode.Application.Users;
using AgentFlowCode.Domain;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

/// <summary>Configuration section "Authentication".</summary>
public sealed class SignInOptions
{
    public const string SectionName = "Authentication";

    /// <summary>AgentFlowCode manages users itself. Keep it on until an administrator signs in another way.</summary>
    public bool Standard { get; set; } = true;

    public int SessionHours { get; set; } = 12;

    public OidcOptions Oidc { get; set; } = new();
}

/// <summary>Configuration section "Authentication:Oidc", the same for API and UI; off without an authority.</summary>
public sealed class OidcOptions
{
    public string Authority { get; set; } = string.Empty;

    public string ClientId { get; set; } = string.Empty;

    /// <summary>Claim with the groups or roles of a person.</summary>
    public string GroupClaim { get; set; } = "groups";

    /// <summary>Group that may sign in; empty lets everyone in the provider knows.</summary>
    public string RequiredGroup { get; set; } = string.Empty;

    public string AdminGroup { get; set; } = string.Empty;
}

/// <summary>
/// Turns a proof (password, directory, token of an OIDC provider) into a
/// session (ADR 0040). Every way in ends here.
/// </summary>
public sealed class SignInService(IUserStore users, ILdapDirectory ldap, IOptions<SignInOptions> options, ILogger<SignInService> logger)
{
    private const int MaxFailures = 5;
    private static readonly TimeSpan LockTime = TimeSpan.FromMinutes(15);
    private static readonly PasswordHasher<User> Hasher = new();

    /// <summary>Checked when a name is unknown, so the time of the answer does not tell.</summary>
    private static readonly string NoUserHash = Hasher.HashPassword(new User(), Guid.NewGuid().ToString());

    private readonly SignInOptions options = options.Value;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string setupCode = Convert.ToHexString(RandomNumberGenerator.GetBytes(8));
    private readonly Lazy<ConfigurationManager<OpenIdConnectConfiguration>> provider = new(() => new ConfigurationManager<OpenIdConnectConfiguration>(
        options.Value.Oidc.Authority.TrimEnd('/') + "/.well-known/openid-configuration", new OpenIdConnectConfigurationRetriever(),
        new HttpDocumentRetriever { RequireHttps = !options.Value.Oidc.Authority.StartsWith("http://localhost", StringComparison.Ordinal) }));

    public bool IsStandard => this.options.Standard;

    public bool IsOidc => this.options.Oidc.Authority.Length > 0;

    public static string HashOf(string token) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static string HashPassword(User user, string password) => Hasher.HashPassword(user, password);

    /// <summary>The reason a password is refused, or null.</summary>
    public static string? Weakness(string password) =>
        password.Length < 12 ? "A password needs at least 12 characters."
        : password.Length > 200 ? "A password has at most 200 characters."
        : password.Distinct().Count() < 5 ? "Use more different characters."
        : null;

    /// <summary>True as long as nobody can manage the users.</summary>
    public async Task<bool> NeedsSetupAsync(CancellationToken cancellationToken) =>
        this.IsStandard && !(await users.ListAsync(cancellationToken)).Any(u => u is { IsAdmin: true, IsDisabled: false });

    /// <summary>Only who can read the log of the server may create the first administrator.</summary>
    public async Task AnnounceSetupAsync(CancellationToken cancellationToken)
    {
        if (await this.NeedsSetupAsync(cancellationToken))
        {
            logger.LogWarning("There is no administrator yet. Open the UI and create one with this setup code: {SetupCode}", this.setupCode);
        }
    }

    public async Task<(string? Token, string? Error)> SetUpAsync(string code, string userName, string displayName, string password, CancellationToken cancellationToken)
    {
        await this.gate.WaitAsync(cancellationToken);
        try
        {
            if (!await this.NeedsSetupAsync(cancellationToken))
            {
                return (null, "There is an administrator already.");
            }

            if (!CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(code.Trim().ToUpperInvariant()), Encoding.UTF8.GetBytes(this.setupCode)))
            {
                return (null, "The setup code is wrong; it stands in the log of the API.");
            }

            var (user, error) = await this.CreateAsync(userName, displayName, password, isAdmin: true, cancellationToken);
            return user is null ? (null, error) : (await this.OpenSessionAsync(user, cancellationToken), null);
        }
        finally
        {
            this.gate.Release();
        }
    }

    public async Task<(User? User, string? Error)> CreateAsync(string userName, string displayName, string password, bool isAdmin, CancellationToken cancellationToken)
    {
        userName = userName.Trim();
        if (userName.Length is 0 or > 100 || userName.Any(char.IsControl))
        {
            return (null, "A user name is required, with at most 100 characters.");
        }

        if (Weakness(password) is { } weakness)
        {
            return (null, weakness);
        }

        if (await users.FindAsync(UserSource.Local, userName.ToLowerInvariant(), cancellationToken) is not null)
        {
            return (null, "This user name is taken.");
        }

        var user = new User
        {
            Subject = userName.ToLowerInvariant(),
            UserName = userName,
            DisplayName = string.IsNullOrWhiteSpace(displayName) ? userName : displayName.Trim(),
            IsAdmin = isAdmin,
        };
        user.PasswordHash = Hasher.HashPassword(user, password);
        await users.AddAsync(user, cancellationToken);
        return (user, null);
    }

    /// <summary>Signs in with name and password: own users first, then the directory. Null when refused.</summary>
    public async Task<string?> SignInAsync(string userName, string password, CancellationToken cancellationToken)
    {
        var local = this.IsStandard ? await users.FindAsync(UserSource.Local, userName.Trim().ToLowerInvariant(), cancellationToken) : null;
        if (local is not null)
        {
            return await this.CheckPasswordAsync(local.Id, password, cancellationToken) is { } user ? await this.OpenSessionAsync(user, cancellationToken) : null;
        }

        if (ldap.IsEnabled)
        {
            var person = await ldap.CheckAsync(userName.Trim(), password, cancellationToken);
            return person is null ? null : await this.ProvisionAsync(UserSource.Ldap, person, cancellationToken);
        }

        Hasher.VerifyHashedPassword(new User(), NoUserHash, password);
        return null;
    }

    /// <summary>Signs in with the ID token the UI got from the OIDC provider.</summary>
    public async Task<string?> SignInWithIdTokenAsync(string idToken, CancellationToken cancellationToken)
    {
        if (!this.IsOidc)
        {
            return null;
        }

        var oidc = this.options.Oidc;
        var configuration = await this.provider.Value.GetConfigurationAsync(cancellationToken);
        var result = await new JsonWebTokenHandler { MapInboundClaims = false }.ValidateTokenAsync(idToken, new TokenValidationParameters
        {
            ValidIssuer = configuration.Issuer,
            ValidAudience = oidc.ClientId,
            IssuerSigningKeys = configuration.SigningKeys,
        });
        if (!result.IsValid)
        {
            this.provider.Value.RequestRefresh(); // The provider may have changed its keys.
            logger.LogWarning(result.Exception, "An ID token was refused");
            return null;
        }

        var identity = result.ClaimsIdentity;
        var subject = identity.FindFirst("sub")?.Value;
        bool In(string group) => group.Length > 0 && identity.HasClaim(oidc.GroupClaim, group);
        if (string.IsNullOrEmpty(subject) || (oidc.RequiredGroup.Length > 0 && !In(oidc.RequiredGroup)))
        {
            return null;
        }

        var name = identity.FindFirst("preferred_username")?.Value ?? identity.FindFirst("email")?.Value ?? subject;
        return await this.ProvisionAsync(
            UserSource.Oidc, new DirectoryUser(subject, name, identity.FindFirst("name")?.Value ?? name, In(oidc.AdminGroup)), cancellationToken);
    }

    /// <summary>Checks the password of a local user and counts failures; five in a row lock the user for a while.</summary>
    public async Task<User?> CheckPasswordAsync(Guid userId, string password, CancellationToken cancellationToken)
    {
        // One at a time, or many attempts at once would not be counted.
        await this.gate.WaitAsync(cancellationToken);
        try
        {
            var user = await users.GetAsync(userId, cancellationToken);
            var result = Hasher.VerifyHashedPassword(user ?? new User(), user?.PasswordHash ?? NoUserHash, password);
            if (user is null or { IsDisabled: true } || user.LockedUntil > DateTimeOffset.UtcNow)
            {
                return null;
            }

            if (result == PasswordVerificationResult.Failed)
            {
                user.FailedSignIns++;
                if (user.FailedSignIns >= MaxFailures)
                {
                    user.FailedSignIns = 0;
                    user.LockedUntil = DateTimeOffset.UtcNow + LockTime;
                    logger.LogWarning("User {UserId} is locked after {Count} wrong passwords", user.Id, MaxFailures);
                }

                await users.UpdateAsync(user, cancellationToken);
                return null;
            }

            user.FailedSignIns = 0;
            user.LockedUntil = null;
            user.PasswordHash = result == PasswordVerificationResult.SuccessRehashNeeded ? Hasher.HashPassword(user, password) : user.PasswordHash;
            await users.UpdateAsync(user, cancellationToken);
            return user;
        }
        finally
        {
            this.gate.Release();
        }
    }

    /// <summary>The source says who someone is and whether they administer; being disabled here still counts.</summary>
    private async Task<string?> ProvisionAsync(string source, DirectoryUser person, CancellationToken cancellationToken)
    {
        await this.gate.WaitAsync(cancellationToken);
        try
        {
            var user = await users.FindAsync(source, person.Subject, cancellationToken);
            if (user is { IsDisabled: true })
            {
                return null;
            }

            var isNew = user is null;
            user ??= new User { Source = source, Subject = person.Subject };
            (user.UserName, user.DisplayName, user.IsAdmin) = (person.UserName, person.DisplayName, person.IsAdmin);
            await (isNew ? users.AddAsync(user, cancellationToken) : users.UpdateAsync(user, cancellationToken));
            return await this.OpenSessionAsync(user, cancellationToken);
        }
        finally
        {
            this.gate.Release();
        }
    }

    private async Task<string> OpenSessionAsync(User user, CancellationToken cancellationToken)
    {
        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        user.LastSignInAt = DateTimeOffset.UtcNow;
        await users.UpdateAsync(user, cancellationToken);
        await users.AddSessionAsync(
            new UserSession { TokenHash = HashOf(token), UserId = user.Id, ExpiresAt = DateTimeOffset.UtcNow.AddHours(this.options.SessionHours) }, cancellationToken);
        logger.LogInformation("User {UserId} signed in ({Source})", user.Id, user.Source);
        return token;
    }
}

/// <summary>Reads the session token of a request: "Authorization: Bearer ...", for the live connection also "access_token".</summary>
public sealed class SessionAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options, ILoggerFactory logger, UrlEncoder encoder, IUserStore users, IAccessKeyStore keys)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "Session";
    public const string AdminRole = "admin";

    /// <summary>Begin of every access key (ADR 0052).</summary>
    public const string KeyPrefix = "afc_";
    public const string KeyClaim = "access-key";
    public const string ChangingKey = "change";
    public const string ReadingKey = "read";

    /// <summary>A directory or provider cannot end a key here, so its people must come by now and then.</summary>
    private static readonly TimeSpan LongestAbsence = TimeSpan.FromDays(30);

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = this.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim()
            : this.Request.Path.StartsWithSegments("/hubs") ? this.Request.Query["access_token"].ToString()
            : string.Empty;
        if (token.Length == 0)
        {
            return AuthenticateResult.NoResult();
        }

        var hash = SignInService.HashOf(token);
        if (token.StartsWith(KeyPrefix, StringComparison.Ordinal))
        {
            return await this.CheckKeyAsync(hash);
        }

        if (await users.FindBySessionAsync(hash, DateTimeOffset.UtcNow, this.Context.RequestAborted) is not { } user)
        {
            return AuthenticateResult.Fail("The session is unknown or over.");
        }

        return Ticket(user, new Claim("session", hash));
    }

    /// <summary>An access key opens /mcp alone; the tools there pass it on with a mark only this process knows.</summary>
    private async Task<AuthenticateResult> CheckKeyAsync(string hash)
    {
        var now = DateTimeOffset.UtcNow;
        if (!this.Request.Path.StartsWithSegments(McpTools.Path) && !IsFromTool(this.Request.Headers[ToolRunner.PassHeader].ToString()))
        {
            return AuthenticateResult.Fail("An access key is only for MCP.");
        }

        if (await keys.FindAsync(hash, now, this.Context.RequestAborted) is not var (key, user)
            || (user.Source != UserSource.Local && (user.LastSignInAt is null || now - user.LastSignInAt > LongestAbsence)))
        {
            return AuthenticateResult.Fail("The access key is unknown or over.");
        }

        return Ticket(user, new Claim(KeyClaim, key.MayChange ? ChangingKey : ReadingKey));
    }

    private static bool IsFromTool(string pass) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(pass), Encoding.UTF8.GetBytes(ToolRunner.Pass));

    private static AuthenticateResult Ticket(User user, Claim proof)
    {
        var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.DisplayName), proof], SchemeName);
        if (user.IsAdmin)
        {
            identity.AddClaim(new Claim(ClaimTypes.Role, AdminRole));
        }

        return AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), SchemeName));
    }
}
