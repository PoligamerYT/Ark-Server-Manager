using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal sealed record CommunitySetting(int Index, string Name, string Kind, string Section, bool Boolean, decimal Min, decimal Max)
{
    public string Display(decimal value) => Boolean ? value == 1 ? "True" : "False" : value.ToString("0.######", CultureInfo.InvariantCulture);

    public bool TryParse(string? text, out decimal value)
    {
        if (Boolean && bool.TryParse(text, out var toggle))
        {
            value = toggle ? 1 : 0;
            return true;
        }
        return decimal.TryParse(text, NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
            && Valid(value);
    }

    public bool Valid(decimal value) => value >= Min && value <= Max &&
        decimal.Round(value, 6) == value && (!Boolean || value is 0 or 1);
}

internal sealed record CommunityDifference(int Index, string Name, string? Before, string? After, string? Location = null);
internal sealed record CommunityPreview(Guid Profile, string Source, string Version, string Hash,
    Dictionary<string, string> Revisions, List<CommunityDifference> Differences, string Package, string? Title = null, string[]? Mods = null);

internal sealed class CommunityPreset
{
    private static readonly JsonDocument Contract = JsonDocument.Parse(typeof(CommunityPreset).Assembly
        .GetManifestResourceStream("Workshop.Contract")!);
    public const string Builtin = "builtin:official-baseline";
    public const string BuiltinVersion = "1";
    public const string EmptyPackage = "{\"v\":1,\"g\":\"ase\",\"s\":{}}";
    // The deployed v1 function requires a value. A release-note marker makes this carrier a no-op.
    public const string EmptyPackageCarrier = "{\"v\":1,\"g\":\"ase\",\"s\":{\"3\":1}}";
    public const string OfficialTitle = "Official Server Settings";
    private static readonly JsonElement OfficialListing = Contract.RootElement.GetProperty("baseline").GetProperty("listing");
    public static string OfficialListingId => OfficialListing.GetProperty("id").GetString()!;
    public static readonly CommunityEntry OfficialEntry = new(Builtin, OfficialListing.GetProperty("owner").GetString()!, "ARK Server Manager", OfficialTitle, "PvE / PvP",
        ["official", "pve", "pvp"], "Historical official-like settings for the original ARK: Survival Evolved network.",
        BuiltinVersion, "published", 0, 0, 0, "", null);

    public static bool IsOfficial(string? id) => id == Builtin || id == OfficialListingId;

    public static bool MatchesOfficial(string? search, string? category, string? tag, string? translated = null) =>
        (string.IsNullOrWhiteSpace(search) || search.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .All(word => (OfficialTitle + " " + OfficialEntry.Description + " PvE PvP " + translated).Contains(word, StringComparison.OrdinalIgnoreCase))) &&
        (string.IsNullOrWhiteSpace(category) || category is "PvE" or "PvP") &&
        (string.IsNullOrWhiteSpace(tag) || OfficialEntry.Tags.Contains(tag.Trim(), StringComparer.OrdinalIgnoreCase));

    public const int ModSelection = -2;
    public static Dictionary<string, string> NewProfileFiles(string package, string[]? mods = null)
    {
        var files = Decode(package).GroupBy(pair => Settings[pair.Key].Kind)
            .ToDictionary(group => group.Key, group => group.Aggregate("", (ini, pair) =>
            {
                var setting = Settings[pair.Key];
                return IniDocument.Set(ini, setting.Section, setting.Name, setting.Display(pair.Value));
            }));
        if (mods is { Length: > 0 })
            files["GameUserSettings"] = ApplyMods(files.GetValueOrDefault("GameUserSettings") ?? "", mods);
        return files;
    }

    private static string ApplyMods(string text, string[] mods) =>
        IniDocument.Set(text, "ServerSettings", "ActiveMods", string.Join(",", WorkshopInstaller.Parse(string.Join(",", mods))));

    public static readonly int MaxBytes = Contract.RootElement.GetProperty("maxBytes").GetInt32();
    public static IReadOnlyList<CommunitySetting> Settings { get; } = Contract.RootElement.GetProperty("settings").EnumerateArray()
        .Select((s, index) => new CommunitySetting(index, s[0].GetString()!, s[1].GetInt32() == 0 ? "GameUserSettings" : "Game",
            s[2].GetString()!, s[3].GetString() == "bool", s[4].GetDecimal(), s[5].GetDecimal())).ToArray();

    public static string Baseline(string mode)
    {
        if (mode is not ("pve" or "pvp")) throw new ManagerException("Choose a baseline variant.");
        var values = new Dictionary<int, decimal> { [0] = mode == "pve" ? 1 : 0 };
        foreach (var item in Contract.RootElement.GetProperty("baseline").GetProperty("values").EnumerateObject())
            values.Add(int.Parse(item.Name, CultureInfo.InvariantCulture), item.Value.GetDecimal());
        return Encode(values);
    }

    public static string OfficialVariant(string package, string mode)
    {
        if (mode is not ("pve" or "pvp")) throw new ManagerException("Choose a baseline variant.");
        var values = new Dictionary<int, decimal>(Decode(package)) { [0] = mode == "pve" ? 1 : 0 };
        return Encode(values);
    }

    public static string Hash(string package) =>
        Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(package)));

    public static string Encode(IReadOnlyDictionary<int, decimal> values)
    {
        if (values.Any(pair => pair.Key < 0 || pair.Key >= Settings.Count || !Settings[pair.Key].Valid(pair.Value)))
            throw new ManagerException("The Workshop template contains an invalid setting.");
        return "{\"v\":1,\"g\":\"ase\",\"s\":{" + string.Join(',', values.OrderBy(pair => pair.Key).Select(pair =>
            "\"" + pair.Key.ToString(CultureInfo.InvariantCulture) + "\":" + pair.Value.ToString("0.######", CultureInfo.InvariantCulture))) + "}}";
    }

    public static IReadOnlyDictionary<int, decimal> Decode(string package)
    {
        if (System.Text.Encoding.UTF8.GetByteCount(package) > MaxBytes)
            throw new ManagerException("The Workshop template is too large.");
        try
        {
            using var doc = JsonDocument.Parse(package, new JsonDocumentOptions { MaxDepth = 4 });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("v", out var version) || version.ValueKind != JsonValueKind.Number || version.GetInt32() != 1 ||
                !root.TryGetProperty("g", out var edition) || edition.ValueKind != JsonValueKind.String || edition.GetString() != "ase" ||
                !root.TryGetProperty("s", out var settings) || settings.ValueKind != JsonValueKind.Object)
                throw new ManagerException("This Workshop template format is unsupported.");
            var parsed = new Dictionary<int, decimal>();
            foreach (var pair in settings.EnumerateObject())
            {
                if (!int.TryParse(pair.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var key) ||
                    pair.Value.ValueKind != JsonValueKind.Number || !pair.Value.TryGetDecimal(out var value) || !parsed.TryAdd(key, value))
                    throw new ManagerException("The Workshop template contains an invalid setting.");
            }
            if (!string.Equals(Encode(parsed), package, StringComparison.Ordinal))
                throw new ManagerException("The Workshop template does not match its canonical format.");
            return parsed;
        }
        catch (Exception exception) when (exception is JsonException or FormatException or OverflowException)
        {
            throw new ManagerException("The Workshop template is not valid.");
        }
    }

    public static Dictionary<int, decimal> Export(IReadOnlyDictionary<string, string> files)
    {
        var values = new Dictionary<int, decimal>();
        foreach (var setting in Settings)
        {
            if (!files.TryGetValue(setting.Kind, out var text)) continue;
            var current = IniDocument.Get(text, setting.Section, setting.Name);
            if (setting.TryParse(current, out var value))
                values.Add(setting.Index, value);
        }
        return values;
    }

    public static CommunityPreview Preview(ServerManager manager, Guid profile, string source, string version, string package, string hash, string[]? mods = null)
    {
        RequireAse(manager, profile);
        if (Hash(package) != hash) throw new ManagerException("The Workshop template failed its checksum.");
        var values = Decode(package);
        var files = ReadFiles(manager, profile);
        var differences = new List<CommunityDifference>();
        foreach (var (index, value) in values)
        {
            var setting = Settings[index];
            var before = IniDocument.Get(files[setting.Kind].Text, setting.Section, setting.Name);
            if (setting.TryParse(before, out var current) && current == value) continue;
            // The current value might itself be an unexpected private string.
            differences.Add(new(index, setting.Name, before is null ? null : setting.TryParse(before, out current)
                ? setting.Display(current) : "(custom value)", setting.Display(value)));
        }
        if (mods is { Length: > 0 })
        {
            var before = IniDocument.Get(files["GameUserSettings"].Text, "ServerSettings", "ActiveMods");
            var after = string.Join(",", WorkshopInstaller.Parse(string.Join(",", mods)));
            if (before != after)
                differences.Add(new(ModSelection, "Workshop mods", before is null ? null : before.Length > 4096 ? "(custom value)" : before, after));
        }
        return new(profile, source, version, hash, files.ToDictionary(pair => pair.Key, pair => pair.Value.Version), differences, package, Mods: mods);
    }

    public static void Apply(ServerManager manager, CommunityPreview preview, IReadOnlySet<int> selected)
    {
        RequireAse(manager, preview.Profile);
        if (selected.Count == 0 || !selected.IsSubsetOf(preview.Differences.Select(item => item.Index)))
            throw new ManagerException("Select the previewed settings you want to apply.");
        var current = ReadFiles(manager, preview.Profile);
        if (current.Any(pair => pair.Value.Version != preview.Revisions[pair.Key]))
            throw new ManagerException("A configuration file changed. Preview the template again.");
        var values = Decode(preview.Package);
        var changes = selected.Where(index => index != ModSelection).Select(index => Settings[index]).GroupBy(setting => setting.Kind)
            .Select(group =>
            {
                var file = current[group.Key];
                var draft = group.Aggregate(file.Text, (text, setting) =>
                    IniDocument.Set(text, setting.Section, setting.Name, setting.Display(values[setting.Index])));
                return new ConfigurationChange(preview.Profile, group.Key, new(draft, file.Version));
            }).ToList();
        if (selected.Contains(ModSelection) && preview.Mods is { Length: > 0 } mods)
        {
            const string kind = "GameUserSettings";
            var existing = changes.FindIndex(change => change.Kind == kind);
            var draft = existing >= 0 ? changes[existing].Draft : current[kind];
            var change = new ConfigurationChange(preview.Profile, kind, draft with { Text = ApplyMods(draft.Text, mods) });
            if (existing >= 0) changes[existing] = change;
            else changes.Add(change);
        }
        manager.SaveConfigurationBatch(changes, workshopBackup: true);
    }

    private static void RequireAse(ServerManager manager, Guid profile)
    {
        if (manager.Profile(profile).SurvivalOfTheFittest)
            throw new ManagerException("This template requires ARK: Survival Evolved.");
    }

    private static Dictionary<string, ConfigFile> ReadFiles(ServerManager manager, Guid profile) => new()
    {
        ["GameUserSettings"] = manager.ReadConfig(profile, "GameUserSettings"),
        ["Game"] = manager.ReadConfig(profile, "Game")
    };
}
