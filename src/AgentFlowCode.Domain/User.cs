namespace AgentFlowCode.Domain;

/// <summary>A person who may sign in (ADR 0040).</summary>
public sealed class User
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>"local", "ldap" or "oidc"; a name of one source is never taken for the same name of another.</summary>
    public string Source { get; set; } = UserSource.Local;

    /// <summary>Who it is at the source: the name in lower case, or the subject of the OIDC provider.</summary>
    public string Subject { get; set; } = string.Empty;

    public string UserName { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    /// <summary>Only for local users; the others prove themselves at their source.</summary>
    public string? PasswordHash { get; set; }

    /// <summary>Key of the authenticator app, encrypted; without <see cref="TwoFactorSince"/> it is not confirmed yet.</summary>
    public string? TwoFactorKey { get; set; }

    /// <summary>Since when signing in asks for a number as well; null when it does not.</summary>
    public DateTimeOffset? TwoFactorSince { get; set; }

    /// <summary>The last number used, as its step in time: none works twice.</summary>
    public long TwoFactorStep { get; set; }

    /// <summary>Hashes of the codes for an emergency that are left.</summary>
    public string? EmergencyCodes { get; set; }

    public bool IsAdmin { get; set; }

    /// <summary>May make step types, which means: may let programs run on the runners (ADR 0066).</summary>
    public bool MayWriteSteps { get; set; }

    public bool IsDisabled { get; set; }

    public int FailedSignIns { get; set; }

    public DateTimeOffset? LockedUntil { get; set; }

    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;

    public DateTimeOffset? LastSignInAt { get; set; }
}

public static class UserSource
{
    public const string Local = "local";
    public const string Ldap = "ldap";
    public const string Oidc = "oidc";
}

/// <summary>A signed-in browser or program. Only the hash of its token is kept.</summary>
public sealed class UserSession
{
    public string TokenHash { get; set; } = string.Empty;

    public Guid UserId { get; set; }

    public DateTimeOffset ExpiresAt { get; set; }
}
