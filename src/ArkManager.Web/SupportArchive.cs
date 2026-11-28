using System.Globalization;
using System.IO.Compression;
using System.Text.Json;
using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal static class SupportArchive
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public static byte[] Create(Guid id, ServerManager manager, ScheduleStore schedules, SettingsCatalog catalog)
    {
        var profile = manager.Profile(id);
        var status = manager.Status(id);
        var installation = manager.Inspect(id);
        var summary = new
        {
            ManagerVersion = typeof(SupportArchive).Assembly.GetName().Version?.ToString(3),
            HostPlatform = OperatingSystem.IsWindows() ? "Windows" : "Linux",
            profile.DedicatedAppId,
            profile.GamePort,
            profile.QueryPort,
            profile.RconPort,
            status.State,
            Installation = installation,
            Schedules = schedules.List(id).Select(job => new { Operation = job.Operation.ToString(), job.NextRun, job.LastRun }),
            Backups = manager.Backups(id).Select(backup => new { backup.Created, backup.Bytes })
        };

        using var output = new MemoryStream();
        using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var entry = archive.CreateEntry("diagnostics.json").Open())
                JsonSerializer.Serialize(entry, summary, Json);

            foreach (var kind in new[] { "GameUserSettings", "Game", "Engine" })
            {
                var config = IniDocument.ReadSections(manager.ReadConfig(id, kind).Text);
                var sections = catalog.Entries.Where(entry => entry.File == kind &&
                    !entry.Key.Contains("Password", StringComparison.OrdinalIgnoreCase)).GroupBy(entry => entry.Section);
                using var writer = new StreamWriter(archive.CreateEntry(kind + ".ini").Open());
                foreach (var section in sections)
                {
                    if (!config.TryGetValue(section.Key, out var values)) continue;
                    writer.WriteLine($"[{section.Key}]");
                    foreach (var entry in section)
                    {
                        if (!values.TryGetValue(entry.Key, out var value)) continue;
                        if (entry.Type.TrimEnd('?') == "bool" && bool.TryParse(value, out var boolean))
                            writer.WriteLine($"{entry.Key}={boolean}");
                        else if (entry.Type.TrimEnd('?') is "float" or "double" or "int" &&
                            double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && double.IsFinite(number))
                            writer.WriteLine($"{entry.Key}={number.ToString(CultureInfo.InvariantCulture)}");
                    }
                }
            }
        }
        return output.ToArray();
    }
}
