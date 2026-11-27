namespace ArkManager.Core;

public sealed record ArkTupleField(string Name, string Value);

public static class ArkTuple
{
    public static IReadOnlyList<ArkTupleField> Parse(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith('(') || !trimmed.EndsWith(')'))
            throw new ManagerException("Use an Unreal rule enclosed in parentheses.");
        var fields = new List<ArkTupleField>();
        foreach (var field in Split(trimmed[1..^1]))
        {
            var equals = field.IndexOf('=');
            if (equals < 1 || !ValidName(field[..equals].Trim()))
                throw new ManagerException("Each rule field needs a name and a value.");
            fields.Add(new(field[..equals].Trim(), field[(equals + 1)..].Trim()));
        }
        return fields;
    }

    public static string Format(IEnumerable<ArkTupleField> fields)
    {
        var parts = new List<string>();
        foreach (var field in fields)
        {
            if (!ValidName(field.Name) || Split(field.Value).Count != 1)
                throw new ManagerException("Use a field name and a single Unreal value.");
            parts.Add(field.Name + "=" + field.Value.Trim());
        }
        if (parts.Count == 0)
            throw new ManagerException("Add at least one field to the rule.");
        return "(" + string.Join(',', parts) + ")";
    }

    public static IReadOnlyList<string> ParseList(string value)
    {
        var text = value.Trim();
        if (!text.StartsWith('(') || !text.EndsWith(')'))
            throw new ManagerException("Use an Unreal list enclosed in parentheses.");
        var entries = Split(text[1..^1]).Select(entry => entry.Trim()).ToArray();
        if (entries.Any(string.IsNullOrEmpty))
            throw new ManagerException("Each list entry needs a value.");
        return entries;
    }

    public static string FormatList(IEnumerable<string> values)
    {
        var entries = values.Select(value => value.Trim()).ToArray();
        if (entries.Any(entry => Split(entry).Count != 1))
            throw new ManagerException("Enter one Unreal value in each list entry.");
        return "(" + string.Join(',', entries) + ")";
    }

    private static List<string> Split(string text)
    {
        var parts = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
            return parts;
        var start = 0;
        var depth = 0;
        var quoted = false;
        for (var index = 0; index < text.Length; index++)
        {
            var character = text[index];
            if (character is '\r' or '\n' or '\0')
                throw new ManagerException("Unreal rules must fit on one line.");
            if (quoted)
            {
                if (character == '\\' && index + 1 < text.Length && text[index + 1] is '"' or '\\')
                    index++;
                else if (character == '"')
                    quoted = false;
                continue;
            }
            if (character == '"') quoted = true;
            else if (character == '(') depth++;
            else if (character == ')') depth--;
            else if (character == ',' && depth == 0)
            {
                parts.Add(text[start..index]);
                start = index + 1;
            }
            if (depth < 0)
                throw new ManagerException("The rule has an unmatched closing parenthesis.");
        }
        if (quoted || depth != 0)
            throw new ManagerException("Close the rule's quotes and parentheses.");
        parts.Add(text[start..]);
        return parts;
    }

    private static bool ValidName(string name)
    {
        var bracket = name.IndexOf('[');
        if (bracket >= 0)
        {
            if (!name.EndsWith(']') || bracket == name.Length - 2 ||
                !name[(bracket + 1)..^1].All(char.IsAsciiDigit))
                return false;
            name = name[..bracket];
        }
        return name.Length > 0 && (char.IsAsciiLetter(name[0]) || name[0] == '_') &&
            name.All(character => char.IsAsciiLetterOrDigit(character) || character == '_');
    }
}
