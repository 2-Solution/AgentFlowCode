namespace AgentFlowCode.Application.Execution;

/// <summary>What a run changed in the code, to be read by a person (issue #48).</summary>
/// <param name="Base">Commit it started from.</param>
/// <param name="IsCut">There is more than is shown.</param>
public sealed record CodeChange(string Branch, string Base, IReadOnlyList<CodeFile> Files, bool IsCut = false)
{
    /// <summary>A page with more lines helps nobody; who needs them takes the branch.</summary>
    public const int MaxLines = 4000;

    /// <summary>Lines of one file; a generated one must not push the others out.</summary>
    public const int MaxFileLines = 600;

    /// <summary>Reads what "git diff" writes.</summary>
    public static CodeChange Parse(string branch, string baseCommit, string diff)
    {
        var files = new List<CodeFile>();
        List<CodeLine> lines = [];
        var (path, state, binary, before, after, shown, isCut) = (string.Empty, CodeFile.Changed, false, 0, 0, 0, false);
        var (added, removed, left, right) = (0, 0, 0, 0);

        void Close()
        {
            if (path.Length > 0)
            {
                files.Add(new CodeFile(path, state, added, removed, lines, binary));
            }

            (path, state, binary, lines, added, removed) = (string.Empty, CodeFile.Changed, false, [], 0, 0);
        }

        void Add(CodeLine line)
        {
            if (lines.Count < MaxFileLines && shown < MaxLines)
            {
                lines.Add(line);
                shown++;
            }
            else
            {
                isCut = true;
            }
        }

        foreach (var line in diff.Split('\n'))
        {
            // Inside a part the counts say what belongs to it: a removed line may read "--- a/file".
            if (left > 0 || right > 0)
            {
                switch (line.Length > 0 ? line[0] : ' ')
                {
                    case '+':
                        Add(new CodeLine('+', null, after++, line[1..]));
                        (added, right) = (added + 1, right - 1);
                        break;
                    case '-':
                        Add(new CodeLine('-', before++, null, line[1..]));
                        (removed, left) = (removed + 1, left - 1);
                        break;
                    case '\\':
                        break; // "No newline at end of file" is no line.
                    default:
                        Add(new CodeLine(' ', before++, after++, line.Length > 0 ? line[1..] : string.Empty));
                        (left, right) = (left - 1, right - 1);
                        break;
                }
            }
            else if (line.StartsWith("diff --git ", StringComparison.Ordinal))
            {
                Close();
                // Both names are the same, because renames are not looked for.
                var names = line["diff --git ".Length..];
                path = names[(names.Length / 2 + 1)..].Trim('"') is { Length: > 2 } name ? name[2..] : names;
            }
            else if (line.StartsWith("new file", StringComparison.Ordinal))
            {
                state = CodeFile.Added;
            }
            else if (line.StartsWith("deleted file", StringComparison.Ordinal))
            {
                state = CodeFile.Deleted;
            }
            else if (line.StartsWith("Binary files", StringComparison.Ordinal))
            {
                binary = true;
            }
            else if (line.StartsWith("@@ ", StringComparison.Ordinal) && line.IndexOf(" @@", 3, StringComparison.Ordinal) is > 0 and var end)
            {
                var places = line[3..end].Split(' ');
                ((before, left), (after, right)) = (Place(places[0]), Place(places[1]));
                Add(new CodeLine('@', null, null, line[(end + 3)..].Trim()));
            }
        }

        Close();
        return new CodeChange(branch, baseCommit, files, isCut);
    }

    /// <summary>"-12,7" is seven lines from the twelfth; without a number it is one.</summary>
    private static (int From, int Count) Place(string text)
    {
        var parts = text[1..].Split(',');
        return (int.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), parts.Length > 1 ? int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture) : 1);
    }
}

/// <param name="State">Added, Changed or Deleted.</param>
public sealed record CodeFile(string Path, string State, int AddedLines, int RemovedLines, IReadOnlyList<CodeLine> Lines, bool IsBinary = false)
{
    /// <summary>As "git diff" shows it, without more than this many characters.</summary>
    public string ToString(int most)
    {
        var text = string.Join('\n', this.Lines.Select(l => l.Kind == '@' ? $"@@ {l.Text}" : $"{l.After ?? l.Before,5} {l.Kind}{l.Text}"));
        return text.Length > most ? text[..most] + "\n(cut)" : text;
    }

    public const string Added = "Added";
    public const string Changed = "Changed";
    public const string Deleted = "Deleted";
}

/// <param name="Kind">'+' came in, '-' went out, ' ' stayed, '@' begins another part of the file.</param>
/// <param name="Before">Its number in the old file.</param>
/// <param name="After">Its number in the new file.</param>
public sealed record CodeLine(char Kind, int? Before, int? After, string Text);
