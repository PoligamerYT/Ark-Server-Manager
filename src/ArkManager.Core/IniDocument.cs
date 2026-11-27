using System.Security.Cryptography;
using System.Text;

namespace ArkManager.Core;

public static class IniDocument
{
    public static string Version(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public static string? Get(string text, string section, string key) => GetValues(text, section, key).LastOrDefault();

    public static IReadOnlyList<string> GetValues(string text, string section, string key)
    {
        var lines = Parse(text);
        return Find(lines, section, key).Matches.Select(index =>
        {
            var line = lines[index].Text;
            return line[(ValueIndex(line, key) + 1)..].Trim();
        }).ToArray();
    }

    public static IReadOnlyDictionary<string, Dictionary<string, string>> ReadSections(string text)
    {
        var sections = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, string>? settings = null;
        foreach (var line in Parse(text))
        {
            if (Section(line.Text) is { } name)
            {
                if (!sections.TryGetValue(name, out settings))
                    sections[name] = settings = new(StringComparer.OrdinalIgnoreCase);
            }
            else if (settings is not null && line.Text.IndexOf('=') is var equals && equals > 0)
            {
                var key = line.Text[..equals].Trim();
                if (key.Length > 0 && key[0] is not (';' or '#' or '+' or '-' or '!' or '.'))
                    settings[key] = line.Text[(equals + 1)..].Trim();
            }
        }
        return sections;
    }

    public static string Set(string text, string section, string key, string? value)
    {
        if (value is null)
            return SetValues(text, section, key, []);
        Validate(value);
        var lines = Parse(text);
        var (matches, _) = Find(lines, section, key);
        if (matches.Count == 0)
            return SetValues(text, section, key, [value]);
        var index = matches[^1];
        var line = lines[index];
        var equals = ValueIndex(line.Text, key);
        var original = line.Text.AsSpan(equals + 1);
        var leading = original.Length - original.TrimStart().Length;
        var trailing = leading < original.Length ? original.Length - original.TrimEnd().Length : 0;
        lines[index] = line with { Text = line.Text[..(equals + 1 + leading)] + value + original[^trailing..].ToString() };
        return Render(lines);
    }

    public static string SetValues(string text, string section, string key, IReadOnlyList<string> values)
    {
        foreach (var value in values)
            Validate(value);
        var lines = Parse(text);
        var newline = lines.Select(line => line.Ending).FirstOrDefault(ending => ending.Length > 0) ?? "\n";
        var (matches, insert) = Find(lines, section, key);
        if (matches.Count > 0)
            insert = matches[0];
        var preserveNoFinalNewline = lines.Count > 0 && lines[^1].Ending.Length == 0;
        foreach (var index in matches.AsEnumerable().Reverse())
            lines.RemoveAt(index);
        if (values.Count == 0 && matches.Count == 0)
            return text;

        if (values.Count > 0)
        {
            if (insert < 0)
            {
                if (lines.Count > 0 && lines[^1].Text.Length > 0)
                    Insert(lines, lines.Count, [""], newline);
                Insert(lines, lines.Count, ["[" + section + "]"], newline);
                insert = lines.Count;
            }
            Insert(lines, insert, values.Select(value => key + "=" + value), newline);
        }

        if (preserveNoFinalNewline && lines.Count > 0)
            lines[^1] = lines[^1] with { Ending = "" };
        return Render(lines);
    }

    private static void Validate(string value)
    {
        if (value.Any(c => c is '\r' or '\n' or '\0'))
            throw new ManagerException("Use the raw editor for multiline values.");
    }

    private static (List<int> Matches, int Insert) Find(List<Line> lines, string section, string key)
    {
        var active = false;
        var insert = -1;
        var matches = new List<int>();
        for (var index = 0; index < lines.Count; index++)
        {
            var line = lines[index].Text;
            if (Section(line) is { } name)
            {
                active = Same(name, section);
                if (active)
                    insert = index + 1;
            }
            else if (active)
            {
                if (ValueIndex(line, key) >= 0)
                    matches.Add(index);
                if (line.Length != 0)
                    insert = index + 1;
            }
        }
        return (matches, insert);
    }

    private static void Insert(List<Line> lines, int index, IEnumerable<string> content, string ending)
    {
        if (index > 0 && lines[index - 1].Ending.Length == 0)
            lines[index - 1] = lines[index - 1] with { Ending = ending };
        lines.InsertRange(index, content.Select(text => new Line(text, ending)));
    }

    private static List<Line> Parse(string text)
    {
        var lines = new List<Line>();
        var start = 0;
        for (var index = 0; index < text.Length; index++)
        {
            if (text[index] is not ('\r' or '\n'))
                continue;
            var ending = text[index] == '\r' && index + 1 < text.Length && text[index + 1] == '\n' ? 2 : 1;
            lines.Add(new Line(text[start..index], text.Substring(index, ending)));
            start = index + ending;
            index = start - 1;
        }
        if (start < text.Length)
            lines.Add(new Line(text[start..], ""));
        return lines;
    }

    private static string Render(List<Line> lines)
    {
        var text = new StringBuilder();
        foreach (var line in lines)
            text.Append(line.Text).Append(line.Ending);
        return text.ToString();
    }

    private static string? Section(string line)
    {
        var trimmed = line.Trim();
        return trimmed.StartsWith('[') && trimmed.EndsWith(']') ? trimmed[1..^1] : null;
    }

    private static int ValueIndex(string line, string key)
    {
        var index = line.IndexOf('=');
        return index >= 0 && Same(line[..index].Trim(), key) ? index : -1;
    }

    private static bool Same(string left, string right) =>
        string.Equals(left, right, StringComparison.OrdinalIgnoreCase);

    private sealed record Line(string Text, string Ending);
}

