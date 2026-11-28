using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using ArkManager.Core;

namespace ArkManager.Web;

internal sealed class LegacyLocalization(ManagerOptions options, ILogger<PortalText> logger)
{
    private static readonly XName StringElement = XName.Get("String", "clr-namespace:System;assembly=mscorlib");
    private static readonly XName ResourceKey = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");
    private static readonly Dictionary<string, string?[]> Keys = LoadKeys();
    private readonly ConcurrentDictionary<string, Dictionary<string, string>> dictionaries = new(StringComparer.OrdinalIgnoreCase);

    public string? Setting(string property, int index)
    {
        if (options.LegacyLocalizationPath is null || !Keys.TryGetValue(property, out var keys) || keys[index] is not { } key)
            return null;
        var culture = PortalText.LegacyCulture(CultureInfo.CurrentUICulture.Name) switch
        {
            "es" => "es-ES",
            "en" or null => "en-US",
            var other => other
        };
        return dictionaries.GetOrAdd(culture, Read).GetValueOrDefault(key);
    }

    private Dictionary<string, string> Read(string culture)
    {
        if (options.LegacyLocalizationPath is not { } directory)
            return [];
        var file = Path.Combine(directory, culture, culture + ".xaml");
        if (!File.Exists(file)) return [];
        try
        {
            using var input = File.OpenRead(file);
            using var reader = XmlReader.Create(input, new XmlReaderSettings
            {
                DtdProcessing = DtdProcessing.Prohibit,
                XmlResolver = null,
                MaxCharactersInDocument = 4_000_000
            });
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var item in XDocument.Load(reader).Root?.Elements(StringElement) ?? [])
            {
                if (item.HasElements || item.Attribute(ResourceKey)?.Value is not { Length: > 0 } key)
                    continue;
                var text = item.Value.Trim();
                if (text.Length is > 0 and <= 4096)
                    values.TryAdd(key, text);
            }
            return values;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or XmlException)
        {
            logger.LogWarning(exception, "Could not read the desktop ASM language dictionary for {Culture}.", culture);
            return [];
        }
    }

    private static Dictionary<string, string?[]> LoadKeys()
    {
        using var stream = typeof(PortalText).Assembly.GetManifestResourceStream("ArkManager.Web.LegacySettingLocales.json")
            ?? throw new InvalidOperationException("Setting translation map is missing.");
        return JsonSerializer.Deserialize<Dictionary<string, string?[]>>(stream) ?? [];
    }
}
