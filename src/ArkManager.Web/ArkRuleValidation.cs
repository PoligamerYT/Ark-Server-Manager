using System.Globalization;
using ArkManager.Core;

namespace ArkManager.Web;

internal static class ArkRuleValidation
{
    public static void Validate(string key, string serialized)
    {
        var rule = Fields(serialized);
        switch (key)
        {
            case "OverrideNamedEngramEntries":
                Identifier(rule, "EngramClassName");
                Integer(rule, "EngramLevelRequirement", 0);
                Integer(rule, "EngramPointsCost", 0);
                Boolean(rule, "EngramHidden");
                Boolean(rule, "RemoveEngramPreReq");
                break;
            case "EngramEntryAutoUnlocks":
                Identifier(rule, "EngramClassName");
                Integer(rule, "LevelToAutoUnlock", 0);
                break;
            case "ConfigOverrideItemMaxQuantity":
                Identifier(rule, "ItemClassString");
                var stack = Fields(Required(rule, "Quantity"));
                Integer(stack, "MaxItemQuantity", 1);
                Boolean(stack, "bIgnoreMultiplier");
                break;
            case "ConfigOverrideItemCraftingCosts":
                Identifier(rule, "ItemClassString");
                foreach (var resource in Records(rule, "BaseCraftingResourceRequirements", true))
                {
                    Identifier(resource, "ResourceItemTypeString");
                    Number(resource, "BaseResourceRequirement", 0);
                    Boolean(resource, "bCraftingRequireExactResourceType");
                }
                break;
            case "NPCReplacements":
                Identifier(rule, "FromClassName");
                Identifier(rule, "ToClassName", allowEmpty: true);
                break;
            case "DinoSpawnWeightMultipliers":
                Identifier(rule, "DinoNameTag");
                Number(rule, "SpawnWeightMultiplier", 0);
                if (Boolean(rule, "OverrideSpawnLimitPercentage") == true)
                    Number(rule, "SpawnLimitPercentage", 0, 1);
                break;
            case "ConfigAddNPCSpawnEntriesContainer":
            case "ConfigSubtractNPCSpawnEntriesContainer":
            case "ConfigOverrideNPCSpawnEntriesContainer":
                ValidateSpawn(rule, key == "ConfigSubtractNPCSpawnEntriesContainer");
                break;
            case "ConfigOverrideSupplyCrateItems":
                ValidateLoot(rule);
                break;
            case "DinoClassDamageMultipliers":
            case "DinoClassResistanceMultipliers":
            case "TamedDinoClassDamageMultipliers":
            case "TamedDinoClassResistanceMultipliers":
            case "HarvestResourceItemAmountClassMultipliers":
                Identifier(rule, "ClassName");
                Number(rule, "Multiplier", 0);
                break;
            case "LevelExperienceRampOverrides":
                long last = 0;
                for (var index = 0; index < rule.Count; index++)
                    last = Integer(rule, $"ExperiencePointsForLevel[{index}]", last);
                break;
        }
    }

    private static void ValidateSpawn(Dictionary<string, string> rule, bool subtract)
    {
        Identifier(rule, "NPCSpawnEntriesContainerClassString");
        var entries = Records(rule, "NPCSpawnEntries", false);
        var limits = Records(rule, "NPCSpawnLimits", false);
        if (entries.Count + limits.Count == 0)
            throw new ManagerException("Add at least one spawn entry or spawn limit.");
        foreach (var entry in entries)
        {
            if (!subtract || entry.ContainsKey("EntryWeight"))
                Number(entry, "EntryWeight", 0);
            ClassValues(entry, "NPCsToSpawnStrings");
        }
        foreach (var limit in limits)
        {
            Identifier(limit, "NPCClassString");
            if (!subtract || limit.ContainsKey("MaxPercentageOfDesiredNumToAllow"))
                Number(limit, "MaxPercentageOfDesiredNumToAllow", 0, 1);
        }
    }

    private static void ValidateLoot(Dictionary<string, string> rule)
    {
        Identifier(rule, "SupplyCrateClassString");
        Range(rule, "MinItemSets", "MaxItemSets");
        foreach (var set in Records(rule, "ItemSets", true))
        {
            Range(set, "MinNumItems", "MaxNumItems");
            Number(set, "SetWeight", 0);
            foreach (var entry in Records(set, "ItemEntries", true))
            {
                Range(entry, "MinQuantity", "MaxQuantity");
                Range(entry, "MinQuality", "MaxQuality");
                Number(entry, "EntryWeight", 0);
                Boolean(entry, "bForceBlueprint");
                var classes = ClassValues(entry, "ItemClassStrings");
                var weights = ArkTuple.ParseList(Required(entry, "ItemsWeights"));
                if (weights.Count != classes)
                    throw new ManagerException("Provide one weight for each supply crate item class.");
                foreach (var weight in weights)
                    ValidateNumber(weight, "Item weight", 0, double.MaxValue);
            }
        }
    }

    private static int ClassValues(Dictionary<string, string> rule, string field)
    {
        var values = ArkTuple.ParseList(Required(rule, field));
        if (values.Count == 0)
            throw new ManagerException($"Add at least one class to {field}.");
        foreach (var value in values)
            ValidateIdentifier(value, field, allowEmpty: false);
        return values.Count;
    }

    private static void Range(Dictionary<string, string> fields, string minimum, string maximum) =>
        Number(fields, maximum, Number(fields, minimum, 0));

    private static Dictionary<string, string> Fields(string value)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var field in ArkTuple.Parse(value))
            if (!result.TryAdd(field.Name, field.Value))
                throw new ManagerException($"The rule contains duplicate field {field.Name}.");
        return result;
    }

    private static IReadOnlyList<Dictionary<string, string>> Records(Dictionary<string, string> fields, string name, bool required)
    {
        if (!fields.TryGetValue(name, out var value) && !required)
            return [];
        var records = ArkTuple.ParseList(value ?? Required(fields, name));
        if (required && records.Count == 0)
            throw new ManagerException($"Add at least one entry to {name}.");
        return records.Select(Fields).ToArray();
    }

    private static void Identifier(Dictionary<string, string> fields, string name, bool allowEmpty = false) =>
        ValidateIdentifier(Required(fields, name, allowEmpty), name, allowEmpty);

    private static void ValidateIdentifier(string raw, string name, bool allowEmpty)
    {
        var id = raw.Trim('"');
        if (allowEmpty && id.Length == 0)
            return;
        if (id.Length is < 1 or > 512 || id.Any(character => !char.IsAsciiLetterOrDigit(character) &&
            character is not ('_' or '-' or '.' or '/' or ':' or '\'')))
            throw new ManagerException($"Enter a valid ARK identifier for {name}.");
    }

    private static bool? Boolean(Dictionary<string, string> fields, string name) =>
        !fields.TryGetValue(name, out var value) ? null : bool.TryParse(value, out var number) ? number :
            throw new ManagerException($"Use True or False for {name}.");

    private static long Integer(Dictionary<string, string> fields, string name, long minimum)
    {
        if (!long.TryParse(Required(fields, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < minimum)
            throw new ManagerException($"Enter a whole number of at least {minimum} for {name}.");
        return value;
    }

    private static double Number(Dictionary<string, string> fields, string name, double minimum, double maximum = double.MaxValue) =>
        ValidateNumber(Required(fields, name), name, minimum, maximum);

    private static double ValidateNumber(string value, string name, double minimum, double maximum)
    {
        if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) ||
            !double.IsFinite(number) || number < minimum || number > maximum)
            throw new ManagerException(maximum == double.MaxValue ? $"Enter a number of at least {minimum} for {name}." :
                $"Enter a number between {minimum} and {maximum} for {name}.");
        return number;
    }

    private static string Required(Dictionary<string, string> fields, string name, bool allowEmpty = false) =>
        fields.TryGetValue(name, out var value) && (allowEmpty || !string.IsNullOrWhiteSpace(value)) ? value :
            throw new ManagerException($"Set {name} before applying the rule.");
}
