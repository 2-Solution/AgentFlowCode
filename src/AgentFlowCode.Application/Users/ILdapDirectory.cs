namespace AgentFlowCode.Application.Users;

/// <summary>Who a directory says someone is.</summary>
public sealed record DirectoryUser(string Subject, string UserName, string DisplayName, bool IsAdmin);

/// <summary>Checks a name and password at the directory of the company.</summary>
public interface ILdapDirectory
{
    bool IsEnabled { get; }

    /// <summary>Null when name or password are wrong, or the person is not in the group that may sign in.</summary>
    Task<DirectoryUser?> CheckAsync(string userName, string password, CancellationToken cancellationToken = default);
}
