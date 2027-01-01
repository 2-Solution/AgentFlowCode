namespace AgentFlowCode.Application;

using System.Collections.Concurrent;

/// <summary>
/// Reads a credential by its reference: the NAME of a variable of the server
/// (ADR 0012), or "stored:id" for the token kept with a connection (ADR 0055).
/// Stored ones are held in memory, unlocked once when the server starts.
/// </summary>
public static class Credentials
{
    private const string Prefix = "stored:";

    private static readonly ConcurrentDictionary<Guid, string> Stored = new();

    public static string ReferenceTo(Guid connectionId) => Prefix + connectionId;

    public static bool IsStored(string? reference) => reference?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    public static void Keep(Guid connectionId, string token) => Stored[connectionId] = token;

    public static void Forget(Guid connectionId) => Stored.TryRemove(connectionId, out _);

    /// <summary>Null when there is none.</summary>
    public static string? Read(string? reference)
    {
        var value = string.IsNullOrWhiteSpace(reference) ? null
            : !IsStored(reference) ? Environment.GetEnvironmentVariable(reference)
            : Guid.TryParse(reference[Prefix.Length..], out var id) ? Stored.GetValueOrDefault(id) : null;
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }
}
