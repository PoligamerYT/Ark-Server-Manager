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
            var condition = LegacySettingRules.Condition(entry);
            if (condition is not null && (!source.TryGetProperty(condition, out var enabled) ||
                enabled.ValueKind != JsonValueKind.True))
                continue;
            var formatted = Format(entry, value);
            if (formatted is null)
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
        if (value.ValueKind == JsonValueKind.Object && entry.Type.EndsWith('?'))
        {
            if (!value.TryGetProperty("HasValue", out var hasValue) || hasValue.ValueKind != JsonValueKind.True ||
                !value.TryGetProperty("Value", out var unwrapped))
                return null;
            value = unwrapped;
        }
        var text = (entry.Type.TrimEnd('?'), value.ValueKind) switch
        {
            ("bool", JsonValueKind.True or JsonValueKind.False) => value.GetBoolean().ToString(),
            ("int", JsonValueKind.Number) when value.TryGetInt32(out var integer) => integer.ToString(CultureInfo.InvariantCulture),
            ("float" or "double", JsonValueKind.Number) when value.TryGetDouble(out var number) && double.IsFinite(number) => value.GetRawText(),
            ("string", JsonValueKind.String) => value.GetString(),
            _ => null
        };
        if (string.IsNullOrEmpty(text) || text.Any(character => char.IsControl(character) &&
            !(LegacySettingRules.Multiline(entry) && character is '\r' or '\n' or '\t')))
            return null;
        if (entry.Type == "string" && LegacySettingRules.Option(entry, "WriteBoolValueIfNonEmpty") == "true")
            return bool.TrueString;
        return LegacySettingRules.ToIni(entry, text);
    }
}
