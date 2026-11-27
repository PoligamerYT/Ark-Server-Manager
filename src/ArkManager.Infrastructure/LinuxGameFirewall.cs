using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

internal static class LinuxGameFirewall
{
    private const string Marker = "Managed by ARK Server Manager Web";
    private static readonly SemaphoreSlim Gate = new(1, 1);

    public static async Task ApplyAsync(ServerProfile profile, string executable, string? zone, bool open,
        Action<string, int?> report, CancellationToken token)
    {
        if (!OperatingSystem.IsLinux() || string.IsNullOrWhiteSpace(zone) || !ValidZone(zone))
            throw new ManagerException("Set a valid Manager:LinuxFirewallZone to enable firewalld changes.");
        var firewall = new[] { "/usr/bin/firewall-cmd", "/usr/sbin/firewall-cmd" }.FirstOrDefault(File.Exists)
            ?? throw new ManagerException("Install firewalld before managing game ports.");
        if (open && !File.Exists(executable))
            throw new ManagerException("Install the dedicated server before creating its firewall rule.");

        await Gate.WaitAsync(token);
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            await Apply(firewall, profile, zone, open, report, timeout.Token);
        }
        finally { Gate.Release(); }
    }

    private static async Task Apply(string firewall, ServerProfile profile, string zone, bool open,
        Action<string, int?> report, CancellationToken token)
    {
        await Required("--state");
        var permanentZones = Words(await Required("--permanent", "--get-zones"));
        var runtimeZones = Words(await Required("--get-zones"));
        if (open && !permanentZones.Contains(zone, StringComparer.Ordinal))
            throw new ManagerException("The configured firewalld zone does not exist.");
        var prefix = "arkmgr-" + profile.Id.ToString("N") + "-";
        var description = Marker + " " + profile.Id.ToString("D");
        var document = ServiceDocument(profile, description);
        var revision = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(zone + "\n" + document)))[..12].ToLowerInvariant();
        var name = prefix + revision;
        var permanentServices = Words(await Required("--permanent", "--get-services")).Where(OwnedName).ToArray();
        var runtimeServices = Words(await Required("--get-services")).Where(OwnedName).ToHashSet(StringComparer.Ordinal);

        var activateNow = runtimeServices.Contains(name) && runtimeZones.Contains(zone, StringComparer.Ordinal);
        if (open)
        {
            if (!permanentServices.Contains(name, StringComparer.Ordinal))
            {
                var temp = Path.Combine(Path.GetTempPath(), name + "-" + Guid.NewGuid().ToString("N") + ".xml");
                try
                {
                    await File.WriteAllTextAsync(temp, document, new UTF8Encoding(false), token);
                    await Required("--permanent", "--new-service-from-file=" + temp, "--name=" + name);
                }
                finally { File.Delete(temp); }
            }
            else
                await VerifyOwner(name);
            await Required("--permanent", "--zone=" + zone, "--add-service=" + name);
            if (activateNow)
                await Required("--zone=" + zone, "--add-service=" + name);
        }

        foreach (var old in permanentServices.Concat(runtimeServices).Distinct(StringComparer.Ordinal))
        {
            if (open && old == name)
                continue;
            if (permanentServices.Contains(old, StringComparer.Ordinal))
                await VerifyOwner(old);
            if (runtimeServices.Contains(old) && (!open || activateNow))
                foreach (var runtimeZone in runtimeZones)
                    await RemoveBinding(old, runtimeZone, permanent: false);
            if (permanentServices.Contains(old, StringComparer.Ordinal))
            {
                foreach (var permanentZone in permanentZones)
                    await RemoveBinding(old, permanentZone, permanent: true);
                await Required("--permanent", "--delete-service=" + old);
            }
        }

        if (open && !activateNow)
            report("The firewalld service is saved. It takes effect after the firewall configuration is reloaded.", null);

        bool OwnedName(string value) => value.StartsWith(prefix, StringComparison.Ordinal) && value.Length == prefix.Length + 12 &&
            value.AsSpan(prefix.Length).ToString().All(Uri.IsHexDigit);

        async Task VerifyOwner(string service)
        {
            var actual = await Required("--permanent", "--service=" + service, "--get-description");
            if (!string.Equals(actual.Trim(), description, StringComparison.Ordinal))
                throw new ManagerException("A firewall service uses the manager's name with a different description.");
        }

        async Task RemoveBinding(string service, string bindingZone, bool permanent)
        {
            string[] settings = permanent ? ["--permanent", "--zone=" + bindingZone] : ["--zone=" + bindingZone];
            var (code, _) = await GameFirewall.RunAsync(firewall, [.. settings, "--query-service=" + service], token);
            if (code == 0)
                await Required([.. settings, "--remove-service=" + service]);
            else if (code != 1)
                throw new ManagerException("The firewalld rule could not be inspected.");
        }

        async Task<string> Required(params string[] arguments)
        {
            var (code, output) = await GameFirewall.RunAsync(firewall, arguments, token);
            return code == 0 ? output :
                throw new ManagerException($"firewalld returned exit code {code}. Check its service status and the manager account's firewall authorization.");
        }
    }

    private static bool ValidZone(string zone) => zone.Length <= 64 &&
        zone.All(character => char.IsAsciiLetterOrDigit(character) || character is '_' or '-');

    private static string[] Words(string value) => value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

    private static string ServiceDocument(ServerProfile profile, string description)
    {
        var service = new XElement("service", new XElement("short", "ARK game ports"), new XElement("description", description));
        foreach (var port in new[] { profile.GamePort, profile.GamePort + 1, profile.QueryPort })
            service.Add(new XElement("port", new XAttribute("port", port.ToString(CultureInfo.InvariantCulture)), new XAttribute("protocol", "udp")));
        if (profile.ListenAddress.Length > 0)
            service.Add(new XElement("destination", new XAttribute("ipv4", profile.ListenAddress)));
        return service.ToString(SaveOptions.DisableFormatting);
    }
}
