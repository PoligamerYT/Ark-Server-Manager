using System.Text.Json;
using System.Text.RegularExpressions;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed record GameDataEntry(string Category, string Identifier, string Name, string Source);
public sealed record GameDataFile(string Name, string Version, bool Imported);

public sealed partial class GameDataLibrary(ManagerOptions options)
{
    public const int MaximumFileBytes = 8_000_000;

    public static readonly string[] Categories =
    [
        "GameMaps", "Items", "Creatures", "Engrams", "MapSpawners", "SupplyCrates",
        "Inventories", "Events", "OfficialMods", "Branches"
    ];

    private readonly object gate = new();
    private Snapshot? snapshot;
    private string StorePath => Storage.SafePath(Path.Combine(options.DataPath, "game-data-library.json"));

    public bool HasSources
    {
        get
        {
            lock (gate)
                return !string.IsNullOrWhiteSpace(options.GameDataPath) || File.Exists(StorePath);
        }
    }

    public IReadOnlyList<GameDataFile> Files()
    {
        lock (gate)
            return (snapshot ??= Load(ReadImported())).Files;
    }

    public IReadOnlyList<GameDataEntry> Search(string? category, string? query)
    {
        GameDataEntry[] entries;
        lock (gate)
            entries = (snapshot ??= Load(ReadImported())).Entries;
        return entries.Where(entry => (string.IsNullOrWhiteSpace(category) || entry.Category == category) &&
            (string.IsNullOrWhiteSpace(query) || entry.Identifier.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase) ||
             entry.Source.Contains(query, StringComparison.OrdinalIgnoreCase))).Take(100).ToArray();
    }

    public long? ExperienceCap(bool creature)
    {
        lock (gate)
        {
            var current = snapshot ??= Load(ReadImported());
            return creature ? current.CreatureExperience : current.PlayerExperience;
        }
    }

    public void Reload()
    {
        lock (gate)
            snapshot = Load(ReadImported());
    }

    public void Import(string name, string text)
    {
        CheckName(name);
        if (System.Text.Encoding.UTF8.GetByteCount(text) > MaximumFileBytes)
            throw new ManagerException("The catalog file is too large.");
        using var document = JsonDocument.Parse(text);
        lock (gate)
        {
            var imported = ReadImported();
            if (!imported.TryAdd(name, document.RootElement.Clone()))
                throw new ManagerException("An imported catalog already uses that name. Remove it before importing a replacement.");
            Save(imported);
        }
    }

    public void Remove(string? name)
    {
        lock (gate)
        {
            var imported = ReadImported();
            if (name is null)
                imported.Clear();
            else if (!imported.Remove(name))
                throw new ManagerException("The selected catalog is no longer available.");
            Save(imported);
        }
    }

    private void Save(Dictionary<string, JsonElement> imported)
    {
        if (imported.Count > 32 || imported.Values.Sum(value => (long)System.Text.Encoding.UTF8.GetByteCount(value.GetRawText())) > 32_000_000)
            throw new ManagerException("Imported catalogs may total up to 32 MB across 32 files.");
        var next = Load(imported);
        Storage.Save(StorePath, imported);
        snapshot = next;
    }

    private Dictionary<string, JsonElement> ReadImported() =>
        new(Storage.Read<Dictionary<string, JsonElement>>(StorePath) ?? [], StringComparer.OrdinalIgnoreCase);

    private Snapshot Load(Dictionary<string, JsonElement> imported)
    {
        var entries = new List<GameDataEntry>();
        var files = new List<GameDataFile>();
        long? playerExperience = null, creatureExperience = null;
        foreach (var (name, value) in imported.OrderBy(file => file.Key, StringComparer.OrdinalIgnoreCase))
            Add(name, value, true);
        if (!string.IsNullOrWhiteSpace(options.GameDataPath))
        {
            var root = Storage.SafePath(options.GameDataPath);
            if (!Directory.Exists(root))
                throw new ManagerException("The configured GameData folder was not found.");
            var originals = new DirectoryInfo(root).EnumerateFiles("*.gamedata").Take(129)
                .OrderBy(file => file.Name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (originals.Length > 128)
                throw new ManagerException("The configured GameData directory has too many files.");
            foreach (var file in originals)
            {
                if (file.Length > MaximumFileBytes)
                    throw new ManagerException($"Catalog {file.Name} exceeded the supported size.");
                using var stream = File.OpenRead(Storage.SafePath(file.FullName));
                using var json = JsonDocument.Parse(stream);
                Add(file.Name, json.RootElement, false);
            }
        }
        return new(files.ToArray(), entries.DistinctBy(entry => (entry.Category, entry.Identifier))
            .OrderBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase).ToArray(), playerExperience, creatureExperience);

        void Add(string name, JsonElement value, bool userFile)
        {
            if (value.ValueKind != JsonValueKind.Object)
                throw new ManagerException($"Catalog {name} does not contain a JSON object.");
            playerExperience ??= GetCap(value, "PlayerLevels");
            creatureExperience ??= GetCap(value, "CreatureLevels");
            var foundCategory = value.TryGetProperty("PlayerLevels", out _) || value.TryGetProperty("CreatureLevels", out _);
            foreach (var category in Categories)
            {
                if (!value.TryGetProperty(category, out var list) || list.ValueKind == JsonValueKind.Null)
                    continue;
                if (list.ValueKind != JsonValueKind.Array)
                    throw new ManagerException($"Catalog {name} has an invalid {category} list.");
                foundCategory = true;
                foreach (var row in list.EnumerateArray().Where(row => row.ValueKind == JsonValueKind.Object))
                {
                    var identifier = Text(row, "ClassName", "EventName", "ModId", "BranchName");
                    if (identifier.Length == 0)
                        continue;
                    var label = Text(row, "Description", "ModName", "Name");
                    entries.Add(new(category, identifier, label.Length == 0 ? identifier : label,
                        Path.GetFileNameWithoutExtension(name)));
                }
            }
            if (userFile && !foundCategory)
                throw new ManagerException($"Catalog {name} has no recognized game data lists.");
            files.Add(new(name, Text(value, "Version"), userFile));
        }
    }

    private static long? GetCap(JsonElement value, string property)
    {
        if (!value.TryGetProperty(property, out var levels) || levels.ValueKind != JsonValueKind.Array)
            return null;
        long? maximum = null;
        foreach (var level in levels.EnumerateArray())
            if (level.ValueKind == JsonValueKind.Object && level.TryGetProperty("XPRequired", out var experience) &&
                experience.ValueKind == JsonValueKind.Number && experience.TryGetInt64(out var xp) && xp >= 0 && xp < long.MaxValue)
                maximum = Math.Max(maximum ?? 0, xp);
        return maximum is long number ? number + 1 : null;
    }

    private static void CheckName(string name)
    {
        if (!CatalogName().IsMatch(name))
            throw new ManagerException("Select a .gamedata file with a valid filename.");
    }

    [GeneratedRegex(@"\A[\p{L}\p{N}_][\p{L}\p{N} _().-]{0,116}\.gamedata\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CatalogName();

    private static string Text(JsonElement row, params string[] keys)
    {
        foreach (var key in keys)
        {
            if (!row.TryGetProperty(key, out var value))
                continue;
            if (value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text)
                return text;
            if (value.ValueKind == JsonValueKind.Number)
                return value.GetRawText();
        }
        return "";
    }

    private sealed record Snapshot(IReadOnlyList<GameDataFile> Files, GameDataEntry[] Entries, long? PlayerExperience, long? CreatureExperience);
}
