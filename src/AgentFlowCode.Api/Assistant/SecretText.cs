namespace AgentFlowCode.Api.Assistant;

using System.Text.RegularExpressions;

/// <summary>
/// Keeps credentials out of the conversation (issue #103): what a person writes is
/// looked at before it is kept or sent to a model. It knows the usual forms, not every one.
/// </summary>
public static partial class SecretText
{
    public const string Refusal = "This looks like a password, token or key, so it was not sent. Enter it in the field for it, not in the conversation.";

    public static bool IsIn(string text) => Known().IsMatch(text) || Named().IsMatch(text);

    /// <summary>The text with every credential it finds taken out.</summary>
    public static string Without(string text) => Named().Replace(Known().Replace(text, "..."), "...");

    /// <summary>Somebody is asked to write a credential.</summary>
    public static bool IsAskedFor(string text) => Sentences().Split(text).Any(s => Word().IsMatch(s) && Request().IsMatch(s));

    [GeneratedRegex("""
        \bgh[opusr]_[A-Za-z0-9]{20,} | \bgithub_pat_\w{20,} | \bglpat-[\w-]{15,} | \bxox[abeprs]-[\w-]{10,} | \bsk-[\w-]{20,} | \bAKIA[0-9A-Z]{16}\b | \bAIza[\w-]{30,}
        | \bATATT[\w=-]{20,} | \blin_api_\w{20,} | \bperm[:-][\w.=-]{20,} | \beyJ[\w-]{10,}\.[\w-]{10,}\.[\w-]{10,} | -----BEGIN[ A-Z]*PRIVATE[ ]KEY | ://[^\s/:@]+:[^\s/@]+@
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Known();

    /// <summary>"password: abc12345": a name, and then something with letters and digits.</summary>
    [GeneratedRegex("""\b(?:pass(?:word|wort|wd)|pwd|pw|kennwort|token|secret|api[ _-]?key)\b["']?\s*(?:\bis\b|\bist\b|\blautet\b|=|:)\s*["']?(?=\S*[0-9])(?=\S*[A-Za-z])\S{8,}""", RegexOptions.IgnoreCase)]
    private static partial Regex Named();

    [GeneratedRegex(@"(?<=[.!?])\s+|\n")]
    private static partial Regex Sentences();

    [GeneratedRegex(@"\b(?:pass(?:word|wort)|kennwort|(?:access[ -]?|api[ -]?|zugriffs)?token|secret|api[ -]?(?:key|schlüssel)|private[rn]?[ -]?(?:key|schlüssel)|credentials?|zugangsdaten)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Word();

    [GeneratedRegex(@"\b(?:what is|which is|wie lautet|was ist|(?:please|bitte)\b.*\b(?:enter|give|send|paste|provide|share|tell|gib|nenne?|schicke?|sende?|teile?|füge?|eingeben|angeben)|(?:give|send|paste|provide|share|tell)\b.*\b(?:me|your|the)|(?:gib|nenne?|schicke?|sende?)\b.*\b(?:mir|dein|ihr|den|das|die))\b", RegexOptions.IgnoreCase)]
    private static partial Regex Request();
}
