using System.Globalization;
using System.Text.Json;
using ArkManager.Core;

namespace ArkManager.Web;

internal enum TerrainKind { Whole, Number, XY, XYZ }

internal sealed record TerrainField(string Property, string Key, TerrainKind Kind);

internal static class ProceduralTerrain
{
    public const string Key = "PGTerrainPropertiesString";
    public const string Section = "/Script/ShooterGame.ShooterGameMode";

    public static IReadOnlyList<TerrainField> Fields { get; } =
    [
        new("MapSeed", "MapSeed", TerrainKind.Whole),
        new("LandscapeRadius", "LandscapeRadius", TerrainKind.Number),
        new("WaterFrequency", "Water Frequency", TerrainKind.Number),
        new("MountainsFrequency", "Mountains Frequency", TerrainKind.Number),
        new("MountainsSlope", "Mountains Slope", TerrainKind.Number),
        new("MountainsHeight", "MountainsHeight", TerrainKind.Number),
        new("TurbulencePower", "Turbulence Power", TerrainKind.Number),
        new("ShoreSlope", "Shore Slope", TerrainKind.Number),
        new("WaterLevel", "WaterLevel", TerrainKind.Number),
        new("ShoreLineEnd", "ShoreLineEnd", TerrainKind.Number),
        new("GrassDensity", "GrassDensity", TerrainKind.Number),
        new("JungleGrassDensity", "JungleGrassDensity", TerrainKind.Number),
        new("OceanFloorLevel", "OceanFloorLevel", TerrainKind.Number),
        new("SnowBiomeSize", "SnowBiomeSize", TerrainKind.Number),
        new("RedWoodBiomeSize", "RWBiomeSize", TerrainKind.Number),
        new("MountainBiomeStart", "MountainBiomeStart", TerrainKind.Number),
        new("MountainsTreeDensity", "MountainsTreeDensity", TerrainKind.Number),
        new("JungleBiomeStart", "JungleBiomeStart", TerrainKind.Number),
        new("IslandBorderCurveExponent", "IslandBorderCurveExp", TerrainKind.Number),
        new("MaxSpawnPointHeight", "MaxSawnPointHeight", TerrainKind.Number),
        new("MountainGrassDensity", "MountainGrassDensity", TerrainKind.Number),
        new("SnowMountainGrassDensity", "SnowMountainGrassDensity", TerrainKind.Number),
        new("SnowGrassDensity", "SnowGrassDensity", TerrainKind.Number),
        new("UnderwaterObjectsDensity", "UnderwaterObjectsDensity", TerrainKind.Number),
        new("SnowMountainsTreeDensity", "SnowMountainsTreeDensity", TerrainKind.Number),
        new("TreeDensity", "TreeDensity", TerrainKind.Number),
        new("JungleTreeDensity", "JungleTreeDensity", TerrainKind.Number),
        new("RedWoodTreeDensity", "RedWoodTreeDensity", TerrainKind.Number),
        new("SnowTreeDensity", "SnowTreeDensity", TerrainKind.Number),
        new("RedwoodGrassDensity", "RedwoodGrassDensity", TerrainKind.Number),
        new("ShoreTreeDensity", "ShoreTreeDensity", TerrainKind.Number),
        new("SnowShoreTreeDensity", "SnowShoreTreeDensity", TerrainKind.Number),
        new("DeepWaterBiomesDepth", "DeepWaterBiomesDepth", TerrainKind.Number),
        new("InlandWaterObjectsDensity", "InlandWaterObjectsDensity", TerrainKind.Number),
        new("ShorelineStartOffset", "ShorelineStartOffset", TerrainKind.Number),
        new("ShorelineThickness", "ShorelineThickness", TerrainKind.Number),
        new("TreesGroundSlopeAccuracy", "TreesGroundSlopeAccuracy", TerrainKind.Number),
        new("ErosionSteps", "ErosionSteps", TerrainKind.Whole),
        new("ErosionStrength", "ErosionStrength", TerrainKind.Number),
        new("DepositionStrength", "DepositionStrength", TerrainKind.Number),
        new("MountainGeneralTreesPercent", "MountainGeneralTreesPercent", TerrainKind.Number),
        new("SnowBiomeLocation", "SnowBiomeLocation", TerrainKind.XY),
        new("RedWoodForestBiomeLocation", "RWForestBiomeLocation", TerrainKind.XY),
        new("NorthRegion1Start", "NorthRegion1Start", TerrainKind.XY),
        new("NorthRegion1End", "NorthRegion1End", TerrainKind.XY),
        new("NorthRegion2Start", "NorthRegion2Start", TerrainKind.XY),
        new("NorthRegion2End", "NorthRegion2End", TerrainKind.XY),
        new("NorthRegion3Start", "NorthRegion3Start", TerrainKind.XY),
        new("NorthRegion3End", "NorthRegion3End", TerrainKind.XY),
        new("SouthRegion1Start", "SouthRegion1Start", TerrainKind.XY),
        new("SouthRegion1End", "SouthRegion1End", TerrainKind.XY),
        new("SouthRegion2Start", "SouthRegion2Start", TerrainKind.XY),
        new("SouthRegion2End", "SouthRegion2End", TerrainKind.XY),
        new("SouthRegion3Start", "SouthRegion3Start", TerrainKind.XY),
        new("SouthRegion3End", "SouthRegion3End", TerrainKind.XY),
        new("EastRegion1Start", "EastRegion1Start", TerrainKind.XY),
        new("EastRegion1End", "EastRegion1End", TerrainKind.XY),
        new("EastRegion2Start", "EastRegion2Start", TerrainKind.XY),
        new("EastRegion2End", "EastRegion2End", TerrainKind.XY),
        new("EastRegion3Start", "EastRegion3Start", TerrainKind.XY),
        new("EastRegion3End", "EastRegion3End", TerrainKind.XY),
        new("WestRegion1Start", "WestRegion1Start", TerrainKind.XY),
        new("WestRegion1End", "WestRegion1End", TerrainKind.XY),
        new("WestRegion2Start", "WestRegion2Start", TerrainKind.XY),
        new("WestRegion2End", "WestRegion2End", TerrainKind.XY),
        new("WestRegion3Start", "WestRegion3Start", TerrainKind.XY),
        new("WestRegion3End", "WestRegion3End", TerrainKind.XY),
        new("TerrainScaleMultiplier", "TerrainScaleMultiplier", TerrainKind.XYZ),
    ];

    public static string? Import(JsonElement profile)
    {
        if (!profile.TryGetProperty("PGM_Enabled", out var enabled) || enabled.ValueKind != JsonValueKind.True ||
            !profile.TryGetProperty("PGM_Terrain", out var terrain) || terrain.ValueKind != JsonValueKind.Object)
            return null;
        var result = new List<string>();
        foreach (var field in Fields)
        {
            if (!terrain.TryGetProperty(field.Property, out var value))
                continue;
            string? formatted;
            if (field.Kind is TerrainKind.XY or TerrainKind.XYZ)
            {
                if (value.ValueKind != JsonValueKind.Object)
                    continue;
                var axes = Axes(field.Kind);
                var parts = axes.Select(axis => value.TryGetProperty(axis, out var number) && number.ValueKind == JsonValueKind.Number
                    ? Number(number.GetRawText(), TerrainKind.Number) : null).ToArray();
                formatted = parts.Any(part => part is null) ? null : "(" + string.Join(',', axes.Zip(parts, (axis, part) => $"{axis}={part}")) + ")";
            }
            else
                formatted = value.ValueKind == JsonValueKind.Number ? Number(value.GetRawText(), field.Kind) : null;
            if (formatted is not null)
                result.Add(field.Key + "=" + formatted);
        }
        return result.Count > 0 ? string.Join(';', result) : null;
    }

    public static string? Value(string? terrain, string key) => Segments(terrain)
        .Select(segment => segment.Split('=', 2))
        .LastOrDefault(parts => parts.Length == 2 && parts[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))?[1].Trim();

    public static string? Set(string? terrain, TerrainField field, string? draft)
    {
        draft = draft?.Trim();
        var formatted = string.IsNullOrEmpty(draft) ? null : Validate(draft, field.Kind);
        var entries = Segments(terrain).Where(part => !part.Split('=', 2)[0].Trim().Equals(field.Key, StringComparison.OrdinalIgnoreCase)).ToList();
        if (formatted is not null)
            entries.Add(field.Key + "=" + formatted);
        return entries.Count > 0 ? string.Join(';', entries) : null;
    }

    private static string Validate(string value, TerrainKind kind)
    {
        if (kind is TerrainKind.XY or TerrainKind.XYZ)
        {
            var axes = Axes(kind);
            var fields = ArkTuple.Parse(value);
            if (fields.Count != axes.Length || axes.Any(axis => !fields.Any(field => field.Name == axis)) ||
                fields.Any(field => Number(field.Value, TerrainKind.Number) is null))
                throw new ManagerException("Enter a finite number for each coordinate.");
            return ArkTuple.Format(axes.Select(axis => fields.Single(field => field.Name == axis)));
        }
        return Number(value, kind) ?? throw new ManagerException(kind == TerrainKind.Whole ?
            "Enter a whole number for this terrain setting." : "Enter a finite number for this terrain setting.");
    }

    private static string? Number(string value, TerrainKind kind)
    {
        if (kind == TerrainKind.Whole)
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var integer)
                ? integer.ToString(CultureInfo.InvariantCulture) : null;
        return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number)
            ? number.ToString("G", CultureInfo.InvariantCulture) : null;
    }

    private static string[] Segments(string? value) => (value ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    private static string[] Axes(TerrainKind kind) => kind == TerrainKind.XY ? ["X", "Y"] : ["X", "Y", "Z"];
}
