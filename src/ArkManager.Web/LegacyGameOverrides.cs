using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ArkManager.Core;

namespace ArkManager.Web;

internal static partial class LegacyGameOverrides
{
    private const string Game = "/Script/ShooterGame.ShooterGameMode";

    private static readonly Shape ClassMultiplier = new(Names("ClassName Multiplier"));
    private static readonly Shape Replacement = new(Names("FromClassName ToClassName"));
    private static readonly Shape SpawnWeight = new(Names("DinoNameTag OverrideSpawnLimitPercentage SpawnLimitPercentage SpawnWeightMultiplier"));
    private static readonly Shape Engram = new(Names("EngramClassName EngramLevelRequirement EngramPointsCost EngramHidden RemoveEngramPreReq"));
    private static readonly Shape Unlock = new(Names("EngramClassName LevelToAutoUnlock"));
    private static readonly Shape Quantity = new(Names("MaxItemQuantity IgnoreMultiplier:bIgnoreMultiplier"));
    private static readonly Shape Stack = new([new("ItemClassString"), new("Quantity", Child: Quantity)]);
    private static readonly Shape Resource = new(Names("ResourceItemTypeString BaseResourceRequirement CraftingRequireExactResourceType:bCraftingRequireExactResourceType"));
    private static readonly Shape Crafting = new([new("ItemClassString"), new("BaseCraftingResourceRequirements", Child: Resource, Collection: true)]);
    private static readonly Shape SpawnEntry = new([new("AnEntryName"), new("EntryWeight"), new("NPCsToSpawnStrings", Collection: true)]);
    private static readonly Shape SpawnLimit = new(Names("NPCClassString MaxPercentageOfDesiredNumToAllow"));
    private static readonly Shape Spawn = new([new("NPCSpawnEntriesContainerClassString"), new("NPCSpawnEntries", Child: SpawnEntry, Collection: true),
        new("NPCSpawnLimits", Child: SpawnLimit, Collection: true)]);
    private static readonly Shape LootEntry = new([.. Names("ItemEntryName EntryWeight MinQuantity MaxQuantity MinQuality MaxQuality ForceBlueprint:bForceBlueprint ChanceToBeBlueprintOverride"),
        new("ItemClassStrings", Collection: true), new("ItemsWeights", Collection: true)]);
    private static readonly Shape LootSet = new([.. Names("SetName MinNumItems MaxNumItems NumItemsPower SetWeight ItemsRandomWithoutReplacement:bItemsRandomWithoutReplacement"),
        new("ItemEntries", Child: LootEntry, Collection: true)]);
    private static readonly Shape Loot = new([.. Names("SupplyCrateClassString MinItemSets MaxItemSets NumItemSetsPower SetsRandomWithoutReplacement:bSetsRandomWithoutReplacement AppendItemSets:bAppendItemSets AppendPreventIncreasingMinMaxItemSets:bAppendPreventIncreasingMinMaxItemSets"),
        new("ItemSets", Child: LootSet, Collection: true)]);

    private static readonly (string Key, string Identity, Shape Shape)[] TupleLists =
    [
        ("OverrideNamedEngramEntries", "EngramClassName", Engram), ("EngramEntryAutoUnlocks", "EngramClassName", Unlock),
        ("ConfigOverrideItemMaxQuantity", "ItemClassString", Stack), ("ConfigOverrideItemCraftingCosts", "ItemClassString", Crafting),
        ("ConfigAddNPCSpawnEntriesContainer", "NPCSpawnEntriesContainerClassString", Spawn),
        ("ConfigSubtractNPCSpawnEntriesContainer", "NPCSpawnEntriesContainerClassString", Spawn),
        ("ConfigOverrideNPCSpawnEntriesContainer", "NPCSpawnEntriesContainerClassString", Spawn),
        ("ConfigOverrideSupplyCrateItems", "SupplyCrateClassString", Loot),
        ("NPCReplacements", "FromClassName", Replacement), ("DinoSpawnWeightMultipliers", "DinoNameTag", SpawnWeight),
        ("DinoClassDamageMultipliers", "ClassName", ClassMultiplier), ("DinoClassResistanceMultipliers", "ClassName", ClassMultiplier),
        ("TamedDinoClassDamageMultipliers", "ClassName", ClassMultiplier), ("TamedDinoClassResistanceMultipliers", "ClassName", ClassMultiplier),
        ("HarvestResourceItemAmountClassMultipliers", "ClassName", ClassMultiplier)
    ];

    private static readonly string[] Multipliers =
    [
        "PerLevelStatsMultiplier_Player", "PerLevelStatsMultiplier_DinoWild", "PerLevelStatsMultiplier_DinoTamed",
        "PerLevelStatsMultiplier_DinoTamed_Add", "PerLevelStatsMultiplier_DinoTamed_Affinity", "PlayerBaseStatMultipliers",
        "MutagenLevelBoost", "MutagenLevelBoost_Bred"
    ];

    public static IEnumerable<(string Section, string Key, string[] Values)> Read(JsonElement profile, string file)
    {
        if (file == "Game")
        {
            if (ProceduralTerrain.Import(profile) is { } terrain)
                yield return (Game, ProceduralTerrain.Key, [terrain]);

            foreach (var (key, identity, shape) in TupleLists)
            {
                var values = Array(profile, key).Where(item => SafeString(Property(item, identity)) is not null)
                    .Select(item => Tuple(item, shape)).OfType<string>().ToArray();
                if (values.Length > 0)
                    yield return (Game, key, values);
            }

            var transfers = Array(profile, "PreventTransferForClassNames").Select(item => SafeString(Property(item, "DinoClassString")))
                .OfType<string>().Where(value => ClassName().IsMatch(value)).ToArray();
            if (transfers.Length > 0)
                yield return (Game, "PreventTransferForClassNames", transfers);
            foreach (var key in new[] { "PreventDinoTameClassNames", "PreventBreedingForClassNames" })
            {
                var classes = Array(profile, key).Select(item => SafeString(item)).OfType<string>()
                    .Where(value => ClassName().IsMatch(value)).ToArray();
                if (classes.Length > 0)
                    yield return (Game, key, classes);
            }

            var indices = Array(profile, "ExcludeItemIndices").Select(item => Integer(Property(item, "ItemId"))).OfType<string>().ToArray();
            if (indices.Length > 0)
                yield return (Game, "ExcludeItemIndices", indices);

            foreach (var key in Multipliers)
                foreach (var (item, index) in Array(profile, key).Take(12).Select((item, index) => (item, index)))
                    if ((key.StartsWith("Mutagen", StringComparison.Ordinal) ? Integer(item) : Number(item)) is { } number)
                        yield return (Game, $"{key}[{index}]", [number]);

            foreach (var key in new[] { "OverrideMaxExperiencePointsPlayer", "OverrideMaxExperiencePointsDino" })
                if (Integer(Unwrap(Property(profile, key))) is { } number)
                    yield return (Game, key, [number]);

            var players = Property(profile, "EnableLevelProgressions").ValueKind == JsonValueKind.True ? Levels(profile, "PlayerLevels") : [];
            var dinos = Property(profile, "EnableDinoLevelProgressions").ValueKind == JsonValueKind.True ? Levels(profile, "DinoLevels") : [];
            if (players.Length > 0)
            {
                var ramps = dinos.Length > 0 ? new[] { Ramp(players), Ramp(dinos) } : new[] { Ramp(players) };
                yield return (Game, "LevelExperienceRampOverrides", ramps);
                yield return (Game, "OverridePlayerLevelEngramPoints",
                    ["0", .. players.Select(level => level.Points.ToString(CultureInfo.InvariantCulture))]);
            }
        }

        var customKey = file switch
        {
            "Game" => "CustomGameSettings",
            "GameUserSettings" => "CustomGameUserSettings",
            "Engine" => "CustomEngineSettings",
            _ => ""
        };
        foreach (var section in Array(profile, customKey))
        {
            var name = SafeString(Property(section, "SectionName"));
            if (name is null || name.Length > 160 || name.IndexOfAny(['[', ']']) >= 0 ||
                Property(section, "IsDeleted").ValueKind == JsonValueKind.True)
                continue;
            var items = Array(section, "SectionItems").Select(item =>
                (Key: SafeString(Property(item, "ItemKey")), Value: SafeString(Property(item, "ItemValue"), allowEmpty: true)));
            foreach (var group in items.Where(item => item.Key is { } key && IniKey().IsMatch(key) && item.Value is not null)
                         .GroupBy(item => item.Key!, StringComparer.OrdinalIgnoreCase))
                yield return (name, group.Key, group.Select(item => item.Value!).ToArray());
        }
    }

    private static (long Experience, long Points)[] Levels(JsonElement profile, string key) =>
        Array(profile, key).Select(item => (Xp: Long(Property(item, "XPRequired")), Points: Long(Property(item, "EngramPoints"))))
            .Where(level => level.Xp is not null).Select(level => (Experience: level.Xp!.Value, Points: level.Points ?? 0))
            .OrderBy(level => level.Experience).ToArray();

    private static string Ramp((long Experience, long Points)[] levels) => ArkTuple.Format(levels.Select((level, index) =>
        new ArkTupleField($"ExperiencePointsForLevel[{index}]", level.Experience.ToString(CultureInfo.InvariantCulture))));

    private static string? Tuple(JsonElement item, Shape shape)
    {
        if (item.ValueKind != JsonValueKind.Object)
            return null;
        var fields = new List<ArkTupleField>();
        foreach (var field in shape.Fields)
        {
            var value = Property(item, field.Name);
            string? formatted;
            if (field.Collection)
            {
                if (field.Name == "NPCsToSpawnStrings" && SafeString(value) is { } classes)
                {
                    var names = classes.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                    if (names.Length == 0 || names.Any(name => !ClassName().IsMatch(name.Trim('"'))))
                        return null;
                    formatted = ArkTuple.FormatList(names.Select(name => Quote(name.Trim('"'))));
                }
                else if (value.ValueKind == JsonValueKind.Array)
                {
                    var children = value.EnumerateArray().Select(child => field.Child is null ? Scalar(child) : Tuple(child, field.Child)).ToArray();
                    if (children.Any(child => child is null))
                        return null;
                    formatted = ArkTuple.FormatList(children.OfType<string>());
                }
                else
                    formatted = null;
            }
            else
                formatted = field.Child is null ? Scalar(value) : Tuple(value, field.Child);

            if (formatted is not null)
                fields.Add(new(field.Key ?? field.Name, formatted));
        }
        return fields.Count == 0 ? null : ArkTuple.Format(fields);
    }

    private static string? Scalar(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => "True",
        JsonValueKind.False => "False",
        JsonValueKind.Number => Number(value),
        JsonValueKind.String when SafeString(value, allowEmpty: true) is { } text => Quote(text),
        _ => null
    };

    private static JsonElement Property(JsonElement item, string name) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(name, out var value) ? value : default;

    private static IEnumerable<JsonElement> Array(JsonElement item, string name) =>
        Property(item, name) is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    private static string? SafeString(JsonElement item, bool allowEmpty = false) =>
        item.ValueKind == JsonValueKind.String && item.GetString() is { } value &&
        (allowEmpty || !string.IsNullOrWhiteSpace(value)) && !value.Any(char.IsControl) ? value : null;

    private static string? Number(JsonElement item) =>
        item.ValueKind == JsonValueKind.Number && item.TryGetDouble(out var number) && double.IsFinite(number) ? item.GetRawText() : null;

    private static JsonElement Unwrap(JsonElement item) => item.ValueKind != JsonValueKind.Object ? item :
        Property(item, "HasValue").ValueKind == JsonValueKind.True ? Property(item, "Value") : default;

    private static long? Long(JsonElement item) =>
        item.ValueKind == JsonValueKind.Number && item.TryGetInt64(out var number) && number >= 0 ? number : null;

    private static string? Integer(JsonElement item) => Long(item)?.ToString(CultureInfo.InvariantCulture);

    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    private static Field[] Names(string fields) => fields.Split(' ').Select(value =>
    {
        var names = value.Split(':', 2);
        return new Field(names[0], names.Length == 2 ? names[1] : null);
    }).ToArray();

    [GeneratedRegex(@"^[a-zA-Z0-9_.:/\-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassName();

    [GeneratedRegex(@"^[+.!-]?[a-zA-Z0-9_][a-zA-Z0-9_.\[\]-]{0,159}$", RegexOptions.CultureInvariant)]
    private static partial Regex IniKey();

    private sealed record Shape(Field[] Fields);
    private sealed record Field(string Name, string? Key = null, Shape? Child = null, bool Collection = false);
}
