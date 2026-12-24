namespace AgentsHub.Cli.Import;

/// <summary>
///     A paragraph of an open-threads memory card: <see cref="Title" /> is its leading bold span (inner text, whitespace
///     runs as one
///     space), <see cref="Text" /> the paragraph as written.
/// </summary>
public sealed record OpenThread(string Title, string Text);

/// <summary>Reads the threads of one <c>## </c> section of an open-threads card.</summary>
public static class OpenThreadsReader
{
    /// <summary>
    ///     The paragraphs under <c>## <paramref name="section" /></c>, up to the next <c>## </c> heading, that start with
    ///     <c>**</c>;
    ///     other paragraphs are skipped.
    /// </summary>
    /// <exception cref="InvalidDataException">The section is missing, or a bold span is never closed.</exception>
    public static IReadOnlyList<OpenThread> Read(string path, string section = "Still open")
    {
        var lines = File.ReadAllLines(path);
        var heading = "## " + section;
        var start = Array.FindIndex(lines, l => l.TrimEnd() == heading);
        if (start < 0)
            throw new InvalidDataException($"{path}: no '{heading}' heading");
        var threads = new List<OpenThread>();
        var paragraph = new List<string>();
        var first = 0;
        for (var i = start + 1; i < lines.Length && !lines[i].StartsWith("## ", StringComparison.Ordinal); i++)
            if (string.IsNullOrWhiteSpace(lines[i]))
            {
                Flush();
            }
            else
            {
                if (paragraph.Count == 0)
                    first = i + 1;
                paragraph.Add(lines[i]);
            }

        Flush();
        return threads;

        void Flush()
        {
            if (paragraph.Count > 0 && paragraph[0].StartsWith("**", StringComparison.Ordinal))
            {
                var text = string.Join('\n', paragraph);
                var end = text.IndexOf("**", 2, StringComparison.Ordinal);
                if (end < 0)
                    throw new InvalidDataException($"{path}: line {first}: the bold span is not closed");
                threads.Add(new OpenThread(BacklogMapper.Collapse(text[2..end]), text));
            }

            paragraph.Clear();
        }
    }
}