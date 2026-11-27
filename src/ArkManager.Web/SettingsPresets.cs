using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

public sealed record SettingsPreset(Guid Id, string Name, string File, IReadOnlyList<PresetValue> Values);
public sealed record PresetValue(string Section, string Key, string Value);

public sealed class SettingsPresets(Storage storage, SettingsCatalog catalog)
{
    private readonly object gate = new();
    private string FilePath => Storage.SafePath(Path.Combine(storage.Data, "presets.json"));

    public IReadOnlyList<SettingsPreset> List(string file)
    {
        lock (gate)
            return Read().Where(preset => preset.File == file).OrderBy(preset => preset.Name).ToArray();
    }

    public SettingsPreset Save(string name, string file, string? category, string ini)
    {
        name = name.Trim();
        if (name.Length is < 1 or > 80 || name.Any(char.IsControl))
            throw new ManagerException("Enter a preset name from 1 to 80 characters.");
        var sections = IniDocument.ReadSections(ini);
        var values = new List<PresetValue>();
        foreach (var entry in Eligible(file, category))
            if (sections.TryGetValue(entry.Section, out var keys) && keys.TryGetValue(entry.Key, out var value))
                values.Add(new(entry.Section, entry.Key, value));
        if (values.Count == 0)
            throw new ManagerException("Set at least one gameplay value in the selected category before saving a preset.");

        lock (gate)
        {
            var presets = Read().ToList();
            if (presets.Any(preset => preset.File == file && preset.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                throw new ManagerException("A preset already uses that name for this configuration file.");
            if (presets.Count >= 100)
                throw new ManagerException("Remove a preset before adding another.");
            var result = new SettingsPreset(Guid.NewGuid(), name, file, values);
            presets.Add(result);
            Storage.Save(FilePath, presets);
            return result;
        }
    }

    public string Apply(Guid id, string file, string ini)
    {
        var preset = List(file).FirstOrDefault(preset => preset.Id == id)
            ?? throw new ManagerException("The selected preset no longer exists.");
        var eligible = Eligible(file, null).Select(entry => (entry.Section, entry.Key)).ToHashSet();
        foreach (var value in preset.Values)
            if (eligible.Contains((value.Section, value.Key)))
                ini = IniDocument.Set(ini, value.Section, value.Key, value.Value);
        return ini;
    }

    public void Delete(Guid id, string file)
    {
        lock (gate)
            Storage.Save(FilePath, Read().Where(preset => preset.Id != id || preset.File != file).ToArray());
    }

    private IEnumerable<SettingEntry> Eligible(string file, string? category) =>
        catalog.Entries.Where(entry => entry.File == file && entry.Category != "Administration" &&
            (string.IsNullOrEmpty(category) || entry.Category == category) &&
            !entry.Key.Contains("Password", StringComparison.OrdinalIgnoreCase) &&
            !entry.Key.Contains("Token", StringComparison.OrdinalIgnoreCase));

    private SettingsPreset[] Read() => Storage.Read<SettingsPreset[]>(FilePath) ?? [];
}
