using System.Text.Json;
using System.Text.Json.Nodes;

namespace ArkManager.Core;

public sealed record TekMetadataOptions(bool Enabled = false, string? InformationUrl = null, bool Publish = false,
    string? Json = null, Guid? SharedProfileId = null);

public static class TekMetadata
{
    public static readonly string[] TextFields = ["HosterName", "ServerName", "ClusterName", "IconUrl", "Discord"];
    public static readonly string[] Descriptions = ["ServerDescription", "ClusterDescription"];
    public static readonly string[] NumericFields = ["MaxDinoLvl", "Taming", "Experience", "Harvesting", "Breeding", "Stacks"];

    public static Uri RequireUrl(string value)
    {
        if (value.Length > 2048 || value.Any(character => char.IsWhiteSpace(character) || char.IsControl(character)) ||
            !Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
            uri.Host.Length == 0 || uri.UserInfo.Length != 0 || uri.Fragment.Length != 0)
            throw new ManagerException("Enter a direct HTTP or HTTPS URL without credentials or a fragment.");
        return uri;
    }

    public static JsonObject Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        if (json.Length > 32768) throw new ManagerException("Metadata JSON must be smaller than 32 KB.");
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            RejectDuplicateFields(document.RootElement);
            if (JsonNode.Parse(json) is not JsonObject root) throw new ManagerException("Metadata must be a JSON object.");
            foreach (var field in TextFields)
            {
                if (!root.ContainsKey(field)) continue;
                if (root[field] is not JsonValue text || !text.TryGetValue<string>(out var value) ||
                    value.Length > 2048 || value.Any(char.IsControl))
                    throw new ManagerException($"{field} must contain plain text.");
                if (field is "IconUrl" or "Discord")
                {
                    var url = RequireUrl(value);
                    if (field == "Discord" && (!value.StartsWith("https://discord.gg/", StringComparison.Ordinal) || url.AbsolutePath.Length < 2))
                        throw new ManagerException("Discord must be an https://discord.gg/ invite URL.");
                }
            }
            foreach (var field in Descriptions)
            {
                if (!root.ContainsKey(field)) continue;
                if (root[field] is not JsonObject description) throw new ManagerException($"{field} must be an object.");
                foreach (var name in NumericFields)
                {
                    if (!description.ContainsKey(name)) continue;
                    if (description[name] is not JsonValue number || !number.TryGetValue<double>(out var value) ||
                        !double.IsFinite(value) || value < 0 || name == "MaxDinoLvl" && !number.TryGetValue<int>(out _))
                        throw new ManagerException($"{field}.{name} has an invalid numeric value.");
                }
                if (description.ContainsKey("Other") && (description["Other"] is not JsonArray lines || lines.Count > 6 ||
                    lines.Any(line => line is not JsonValue text || !text.TryGetValue<string>(out var value) || value.Length > 512 || value.Any(char.IsControl))))
                    throw new ManagerException($"{field}.Other accepts up to six lines of plain text.");
            }
            return root;
        }
        catch (JsonException) { throw new ManagerException("Enter valid metadata JSON."); }
    }

    private static void RejectDuplicateFields(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Object)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in node.EnumerateObject())
            {
                if (!names.Add(property.Name)) throw new ManagerException("Metadata contains a duplicate property.");
                RejectDuplicateFields(property.Value);
            }
        }
        else if (node.ValueKind == JsonValueKind.Array)
            foreach (var item in node.EnumerateArray()) RejectDuplicateFields(item);
    }

    public static JsonObject PublicDocument(string? own, string? shared)
    {
        var ownData = Parse(own);
        var cluster = Parse(shared);
        var result = new JsonObject();
        foreach (var key in TextFields)
        {
            var value = key == "ServerName" ? ownData[key] : ownData[key] ?? cluster[key];
            if (value is not null) result[key] = value.DeepClone();
        }
        foreach (var key in Descriptions)
        {
            var value = key == "ServerDescription" ? ownData[key] : ownData[key] ?? cluster[key];
            if (value is not JsonObject description) continue;
            var fields = new JsonObject();
            foreach (var name in NumericFields.Append("Other"))
                if (description[name] is { } detail) fields[name] = detail.DeepClone();
            result[key] = fields;
        }
        return result;
    }
}
