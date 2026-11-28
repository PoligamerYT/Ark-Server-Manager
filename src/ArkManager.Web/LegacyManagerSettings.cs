using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using ArkManager.Core;

namespace ArkManager.Web;

internal static class LegacyManagerSettings
{
    public static int Run(IReadOnlyList<string> args)
    {
        if (args.Count != 3)
        {
            Console.Error.WriteLine("Usage: ArkManager.Web migrate-asm-settings <user.config> <output.json>");
            return 2;
        }

        try
        {
            using var input = File.OpenRead(args[1]);
            var (json, count) = Export(input);
            using var target = new FileStream(args[2], FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var writer = new StreamWriter(target);
            writer.Write(json);
            Console.WriteLine($"Exported {count} manager preferences.");
            return 0;
        }
        catch (Exception exception) when (exception is XmlException or IOException or UnauthorizedAccessException or ManagerException)
        {
            Console.Error.WriteLine(exception.Message);
            return 1;
        }
    }

    public static (string Json, int Count) Export(Stream input)
    {
        var settings = Read(input);
        if (settings.Count == 0)
            throw new ManagerException("No supported ASM manager preferences were present.");
        return (JsonSerializer.Serialize(new { Manager = settings }, new JsonSerializerOptions { WriteIndented = true }), settings.Count);
    }

    private static Dictionary<string, object> Read(Stream input)
    {
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 2_000_000
        });
        var xml = XDocument.Load(reader);
        var section = xml.Root?.Element("userSettings")?.Elements().FirstOrDefault(item =>
            item.Name.LocalName.EndsWith(".Config", StringComparison.Ordinal) || item.Name.LocalName == "Config");
        if (section is null)
            throw new ManagerException("Select a .NET user.config file from the desktop ASM installation.");

        var old = section.Elements("setting").Where(setting => setting.Attribute("name") is not null)
            .GroupBy(setting => setting.Attribute("name")!.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last().Element("value")?.Value.Trim() ?? "", StringComparer.OrdinalIgnoreCase);
        var result = new Dictionary<string, object>();
        if (old.TryGetValue("CultureName", out var language) && PortalText.LegacyCulture(language) is { } culture)
            result["DefaultCulture"] = culture;
        if (old.TryGetValue("MachinePublicIP", out var ip) && IPAddress.TryParse(ip, out var address) &&
            address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address) && !address.Equals(IPAddress.Any))
            result["PublicGameAddress"] = address.ToString();

        if (old.TryGetValue("BackupPath", out var backup) && IsAbsolute(backup))
            result["BackupPath"] = backup;
        if (old.TryGetValue("AutoBackup_BackupPeriod", out var backupPeriod) && int.TryParse(backupPeriod, out var backupMinutes) && backupMinutes is >= 1 and <= 525600)
            result["LegacyBackupMinutes"] = backupMinutes;
        if (old.TryGetValue("AutoUpdate_UpdatePeriod", out var updatePeriod) && int.TryParse(updatePeriod, out var updateMinutes) && updateMinutes is >= 1 and <= 525600)
            result["LegacyUpdateMinutes"] = updateMinutes;
        if (old.TryGetValue("ServerShutdown_WorldSaveDelay", out var delay) && int.TryParse(delay, out var seconds) && seconds is >= 0 and <= 600)
        {
            result["LiveBackupSaveDelaySeconds"] = seconds;
            result["ShutdownSaveDelaySeconds"] = seconds;
        }
        if (old.TryGetValue("ServerShutdown_SendShutdownMessages", out var notices) && bool.TryParse(notices, out var send) && send &&
            old.TryGetValue("ServerShutdown_GracePeriod", out var countdown) && int.TryParse(countdown, out var noticeMinutes) && noticeMinutes is >= 0 and <= 60)
            result["ShutdownNoticeSeconds"] = noticeMinutes * 60;
        if (old.TryGetValue("AutoRestart_EnabledGracePeriod", out var restartGrace) && bool.TryParse(restartGrace, out var enabled) && enabled &&
            old.TryGetValue("AutoRestart_GracePeriod", out var grace) && int.TryParse(grace, out var graceMinutes) && graceMinutes is >= 0 and <= 525600)
            result["ScheduledRestartGraceMinutes"] = graceMinutes;
        if (old.TryGetValue("DataDir", out var data) && IsAbsolute(data))
        {
            var separator = data.Contains('\\') ? "\\" : "/";
            var legacyRoot = data.TrimEnd('\\', '/') + separator;
            result["ServerRoots"] = new[] { legacyRoot + "Servers" };
            result["ClusterPath"] = legacyRoot + "Clusters";
            result.TryAdd("BackupPath", legacyRoot + "_backup_");
            if (OperatingSystem.IsWindows())
            {
                var steam = Path.Combine(data, "SteamCMD", "SteamCMD.exe");
                if (File.Exists(steam))
                    result["SteamCmd"] = steam;
            }
        }

        // The web manager creates its own credentials and automation state.
        return result;
    }

    private static bool IsAbsolute(string value) => value.Length <= 4096 && !value.Any(char.IsControl) &&
        (Path.IsPathFullyQualified(value) ||
            value is [var letter, ':', '\\' or '/', ..] && char.IsAsciiLetter(letter));
}
