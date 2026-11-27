using System.Globalization;
using System.Text.Json;
using ArkManager.Core;

namespace ArkManager.Web;

internal static class LegacySettingsImport
{
    public static (string Text, int Values) Merge(string legacyJson, string ini, string file, IEnumerable<SettingEntry> entries)
    {
        using var document = JsonDocument.Parse(legacyJson, new JsonDocumentOptions { AllowTrailingCommas = true });
        var source = document.RootElement;
        if (source.ValueKind != JsonValueKind.Object || !source.TryGetProperty("ProfileName", out _))
            throw new ManagerException("Select an ASM JSON .profile file.");

        var imported = 0;
        foreach (var entry in entries)
        {
            if (!source.TryGetProperty(entry.Property, out var value))
                continue;
            var rules = entry.Rules;
            var condition = Rule(rules, "ConditionedOn") ?? Rule(rules, "ClearWhenOff");
            if (condition is not null && (!source.TryGetProperty(condition.Trim('"'), out var enabled) ||
                enabled.ValueKind != JsonValueKind.True))
                continue;
            var formatted = Format(entry, value);
            if (formatted is null)
                continue;
            var excluded = Rule(rules, "WriteIfNotValue");
            if (excluded is not null && EqualsLegacyValue(excluded, value, formatted))
                continue;
            ini = IniDocument.Set(ini, entry.Section, entry.Key, formatted);
            imported++;
        }
        foreach (var (section, key, values) in LegacyGameOverrides.Read(source, file))
        {
            ini = IniDocument.SetValues(ini, section, key, values);
            imported += values.Length;
        }
        return (ini, imported);
    }

    private static string? Format(SettingEntry entry, JsonElement value)
    {
        var rules = entry.Rules;
        switch (value.ValueKind)
        {
            case JsonValueKind.True:
            case JsonValueKind.False:
                if (!entry.Type.StartsWith("bool", StringComparison.Ordinal))
                    return null;
                var boolean = value.GetBoolean();
                return (Rule(rules, "InvertBoolean") == "true" ? !boolean : boolean).ToString();
            case JsonValueKind.Number:
                if (entry.Type.StartsWith("int", StringComparison.Ordinal))
                    return value.TryGetInt32(out var integer) ? integer.ToString(CultureInfo.InvariantCulture) : null;
                if ((entry.Type.StartsWith("float", StringComparison.Ordinal) || entry.Type.StartsWith("double", StringComparison.Ordinal)) &&
                    value.TryGetDouble(out var number) && double.IsFinite(number))
                    return value.GetRawText();
                return null;
            case JsonValueKind.String:
                if (entry.Type != "string" || value.GetString() is not { Length: > 0 } text ||
                    text.Any(char.IsControl))
                    return null;
                if (Rule(rules, "WriteBoolValueIfNonEmpty") == "true")
                    return "True";
                return Rule(rules, "QuotedString") switch
                {
                    "QuotedStringType.True" => "\"" + text.Trim('"').Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"",
                    "QuotedStringType.Remove" => text.Trim('"'),
                    _ => text
                };
            default:
                return null;
        }
    }

    private static bool EqualsLegacyValue(string reference, JsonElement value, string formatted)
    {
        if (value.ValueKind == JsonValueKind.Number)
            return double.TryParse(reference.TrimEnd('f'), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
                value.TryGetDouble(out var actual) && actual == number;
        return string.Equals(reference.Trim('"'), formatted, StringComparison.OrdinalIgnoreCase);
    }

    private static string? Rule(string rules, string name)
    {
        foreach (var rule in rules.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = rule.IndexOf('=');
            if (equals > 0 && rule[..equals].Trim().Equals(name, StringComparison.Ordinal))
                return rule[(equals + 1)..].Trim();
        }
        return null;
    }
}
