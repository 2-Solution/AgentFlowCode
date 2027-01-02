namespace AgentFlowCode.Web;

using System.Collections.Frozen;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

/// <summary>
/// The texts of the user interface in the language of the person (ADR 0073). The English
/// text stands in the code and is the key; one file per language holds the others.
/// </summary>
public static partial class L
{
    /// <summary>Days and times as the app always wrote them: no English reads 2/3 for the 3rd of February and for the 2nd of March.</summary>
    private static readonly CultureInfo English = CultureInfo.ReadOnly(new CultureInfo("en") { DateTimeFormat = { ShortDatePattern = "yyyy-MM-dd", ShortTimePattern = "HH:mm" } });

    private const string Folder = "AgentFlowCode.Web.Languages.";
    private static readonly FrozenDictionary<string, Language> Files = typeof(L).Assembly.GetManifestResourceNames()
        .Where(n => n.StartsWith(Folder, StringComparison.Ordinal))
        .ToFrozenDictionary(n => n[Folder.Length..^".json".Length], n => new Language(Read(n)));

    /// <summary>What a person can choose, each by its own name.</summary>
    public static IReadOnlyList<CultureInfo> Languages { get; } = [English, .. Files.Keys.Order(StringComparer.Ordinal).Select(CultureInfo.GetCultureInfo)];

    /// <summary>A text with its values, such as <c>L.T("Remove {0}", name)</c>.</summary>
    public static string T(string text, params object?[] values)
    {
        // Spaces around it belong to the place, not to the text.
        var core = text.Trim();
        var found = Current?.Texts.GetValueOrDefault(core) ?? core;
        var said = string.Format(CultureInfo.CurrentCulture, found, values);
        return core.Length == text.Length ? said : text[..text.IndexOf(core, StringComparison.Ordinal)] + said + text[(text.IndexOf(core, StringComparison.Ordinal) + core.Length)..];
    }

    /// <summary>A text that depends on a number; the number is its first value.</summary>
    public static string N(long count, string one, string many, params object?[] values) =>
        T(count == 1 || (count == 0 && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fr") ? one : many, [count, .. values]);

    /// <summary>
    /// A text that arrives as it is, such as a message of the API or the name of a kind.
    /// The API says it in English; its pattern is found again with the values in it.
    /// </summary>
    public static string Of(string? text)
    {
        if (string.IsNullOrWhiteSpace(text) || Current is not { } language) { return text ?? string.Empty; }
        if (language.Texts.TryGetValue(text.Replace("{", "{{", StringComparison.Ordinal).Replace("}", "}}", StringComparison.Ordinal), out var known)) { return string.Format(CultureInfo.CurrentCulture, known); }
        foreach (var (pattern, said) in language.Patterns)
        {
            if (pattern.Match(text) is { Success: true } match)
            {
                return string.Format(CultureInfo.CurrentCulture, said, [.. match.Groups.Values.Skip(1).Select(g => (object)g.Value)]);
            }
        }

        return text;
    }

    private static Language? Current => Files.GetValueOrDefault(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);

    private static Dictionary<string, string> Read(string name)
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream(name)!;
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)!;
    }

    [GeneratedRegex(@"\\\{(\d+)(?:[^}]*)}")]
    private static partial Regex Place();

    private sealed class Language(Dictionary<string, string> texts)
    {
        private readonly Lazy<IReadOnlyList<(Regex, string)>> _patterns = new(() => [.. texts
            // Only what has words of its own can be found again; the one with the most words first.
            .Where(t => t.Key.Contains("{0}", StringComparison.Ordinal) && t.Key.Count(char.IsLetter) > 7)
            .OrderByDescending(t => t.Key.Count(char.IsLetter))
            .Select(t => (new Regex("^" + Place().Replace(Regex.Escape(t.Key).Replace("{{", "{", StringComparison.Ordinal), "(.+?)") + "$", RegexOptions.CultureInvariant | RegexOptions.Singleline, TimeSpan.FromMilliseconds(100)), t.Value))]);

        public FrozenDictionary<string, string> Texts { get; } = texts.ToFrozenDictionary();

        public IReadOnlyList<(Regex, string)> Patterns => this._patterns.Value;
    }
}
