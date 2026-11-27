using System.Text.Json;

namespace ArkManager.Web;

public sealed record SettingEntry(string Property, string Type, string Default, string Category, string File,
    string Section, string Key, string Rules, double? Minimum = null, double? Maximum = null, string? Requires = null, string? Units = null);

public sealed class SettingsCatalog
{
    public IReadOnlyList<SettingEntry> Entries { get; } = Load();

    private static SettingEntry[] Load()
    {
        using var resource = typeof(SettingsCatalog).Assembly.GetManifestResourceStream("ArkManager.Web.SettingCatalog.json")
            ?? throw new InvalidOperationException("Settings catalog resource is missing.");
        return JsonSerializer.Deserialize<SettingEntry[]>(resource, new JsonSerializerOptions(JsonSerializerDefaults.Web)) ?? [];
    }
}

