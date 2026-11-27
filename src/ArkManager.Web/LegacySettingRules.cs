using System.Globalization;
using ArkManager.Core;

namespace ArkManager.Web;

internal static class LegacySettingRules
{
    public static string? Option(SettingEntry entry, string name)
    {
        foreach (var rule in entry.Rules.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var equals = rule.IndexOf('=');
            if (equals > 0 && rule[..equals].Trim().Equals(name, StringComparison.Ordinal))
                return rule[(equals + 1)..].Trim().Trim('"');
        }
        return null;
    }

    public static string? Condition(SettingEntry entry) => Option(entry, "ConditionedOn") ?? Option(entry, "ClearWhenOff");

    public static bool Inverted(SettingEntry entry) => Option(entry, "InvertBoolean") == "true";

    public static bool Multiline(SettingEntry entry) => Option(entry, "Multiline") == "true";

    public static string? ToIni(SettingEntry entry, string? value)
    {
        if (string.IsNullOrEmpty(value))
            return null;
        if (Multiline(entry))
        {
            if (value.Length > 4096)
                throw new ManagerException("The message of the day accepts up to 4,096 characters.");
            value = value.Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\\n");
        }
        if (value.Any(character => character is '\r' or '\n' or '\0'))
            throw new ManagerException("Enter a single line for this setting.");

        if (Inverted(entry) && bool.TryParse(value, out var boolean))
            value = (!boolean).ToString();

        if (Option(entry, "WriteIfNotValue") is { } omitted && Equivalent(entry, value, omitted))
            return null;

        if (Option(entry, "WriteBoolValueIfNonEmpty") == "true")
            return bool.TryParse(value, out boolean) ? boolean.ToString() : "True";

        return Option(entry, "QuotedString") switch
        {
            "QuotedStringType.True" => "\"" + value.Trim('"') + "\"",
            "QuotedStringType.Remove" => value.Trim('"'),
            _ => value
        };
    }

    public static string? ToEditor(SettingEntry entry, string? value)
    {
        if (value is null)
            return null;
        if (Option(entry, "QuotedString") is "QuotedStringType.True" or "QuotedStringType.Remove")
            value = value.Trim('"');
        return Multiline(entry) ? value.Replace("\\n", "\n") : value;
    }

    private static bool Equivalent(SettingEntry entry, string actual, string omitted)
    {
        if (entry.Type.TrimEnd('?') is "int" or "float" or "double")
            return double.TryParse(omitted.TrimEnd('f', 'F'), NumberStyles.Float, CultureInfo.InvariantCulture, out var expectedNumber) &&
                double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var actualNumber) &&
                actualNumber == expectedNumber;
        return actual.Equals(omitted, StringComparison.OrdinalIgnoreCase);
    }
}
