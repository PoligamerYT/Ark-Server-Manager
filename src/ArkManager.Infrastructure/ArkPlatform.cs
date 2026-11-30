using System.Diagnostics;
using System.Globalization;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public interface IArkPlatform
{
    string ServerExecutable(string root);
    string ConfigDirectory(string saved);
    string SteamCommand(ManagerOptions options);
    ProcessStartInfo GameCommand(string executable, ServerProfile profile, string? cluster);
    void ConfigureGameProcess(Process process, ServerProfile profile);
}

public sealed class ArkPlatform : IArkPlatform
{
    private readonly bool windows = OperatingSystem.IsWindows();

    public string ServerExecutable(string root) => Storage.SafePath(Path.Combine(root, "ShooterGame", "Binaries",
        windows ? "Win64" : "Linux", windows ? "ShooterGameServer.exe" : "ShooterGameServer"));

    public string ConfigDirectory(string saved) =>
        Storage.SafePath(Path.Combine(saved, "Config", windows ? "WindowsServer" : "LinuxServer"));

    public string SteamCommand(ManagerOptions options)
    {
        var names = windows ? new[] { "steamcmd.exe" } : ["steamcmd", "steamcmd.sh"];
        var configured = options.SteamCmd;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (Path.IsPathFullyQualified(configured) && File.Exists(configured))
                return Storage.SafePath(configured);
            throw new ManagerException("The configured SteamCMD executable could not be found.");
        }

        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (!Path.IsPathFullyQualified(directory))
                continue;
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory, name);
                if (File.Exists(candidate))
                    return Path.GetFullPath(candidate);
            }
        }

        throw new ManagerException("Install SteamCMD and configure its absolute executable path in the manager settings.");
    }

    public ProcessStartInfo GameCommand(string executable, ServerProfile profile, string? cluster)
    {
        var info = Command(executable);
        var map = profile.ProceduralMapName.Length == 0 ? profile.Map : "PGARK";
        var travel = FormattableString.Invariant(
            $"{map}?listen?Port={profile.GamePort}?QueryPort={profile.QueryPort}?MaxPlayers={profile.MaxPlayers}");
        if (profile.ListenAddress.Length > 0)
            travel += "?MultiHome=" + profile.ListenAddress;
        if (profile.SaveDirectoryName.Length > 0)
            travel += "?AltSaveDirectoryName=" + profile.SaveDirectoryName;
        var travelOptions = LaunchSettings.ParseTravel(profile.TravelOptions);
        if (profile.SurvivalOfTheFittest)
        {
            if (travelOptions.All(option => option.Key != "EvoEventInterval")) travel += "?EvoEventInterval=1";
            if (travelOptions.All(option => option.Key != "RingStartTime")) travel += "?RingStartTime=1000";
        }
        foreach (var (key, value) in travelOptions)
            travel += "?" + key + "=" + value;
        info.ArgumentList.Add(travel);
        info.ArgumentList.Add("-nosteamclient");
        info.ArgumentList.Add("-game");
        info.ArgumentList.Add("-server");
        info.ArgumentList.Add("-log");
        info.ArgumentList.Add("-forcelogflush");
        info.ArgumentList.Add("-stdout");
        info.ArgumentList.Add("-FullStdOutLogOutput");
        if (OperatingSystem.IsLinux() && !profile.SurvivalOfTheFittest &&
            !profile.ExtraArguments().Contains("-servergamelog", StringComparer.OrdinalIgnoreCase))
            info.ArgumentList.Add("-servergamelog");
        if (profile.TotalConversionId.Length > 0)
            info.ArgumentList.Add("-TotalConversionMod=" + profile.TotalConversionId);
        if (profile.ImprintLimit is int imprintLimit)
            info.ArgumentList.Add("-imprintlimit=" + imprintLimit.ToString(CultureInfo.InvariantCulture));
        if (cluster is not null)
        {
            info.ArgumentList.Add("-clusterid=" + profile.ClusterId);
            info.ArgumentList.Add("-ClusterDirOverride=" + cluster);
        }
        foreach (var argument in profile.ExtraArguments())
            info.ArgumentList.Add(argument);
        if (profile.TekInformation is { Enabled: true, InformationUrl.Length: > 0 } information)
            info.ArgumentList.Add("-TWInfoFileUrl=" + TekMetadata.RequireUrl(information.InformationUrl).AbsoluteUri);
        if (OperatingSystem.IsLinux() && profile.CpuAffinityMask.Length > 0)
        {
            const string taskset = "/usr/bin/taskset";
            if (!File.Exists(taskset))
                throw new ManagerException("Install the util-linux taskset command to run a server with CPU affinity.");
            var bound = Command(taskset);
            bound.WorkingDirectory = info.WorkingDirectory;
            bound.ArgumentList.Add("0x" + profile.CpuAffinityMask);
            bound.ArgumentList.Add(executable);
            foreach (var argument in info.ArgumentList)
                bound.ArgumentList.Add(argument);
            return bound;
        }
        return info;
    }

    internal static void LineBufferGameOutput(ProcessStartInfo command)
    {
        const string executable = "/usr/bin/stdbuf";
        if (!OperatingSystem.IsLinux() || !File.Exists(executable)) return;
        command.ArgumentList.Insert(0, command.FileName);
        command.ArgumentList.Insert(0, "--");
        command.ArgumentList.Insert(0, "-eL");
        command.ArgumentList.Insert(0, "-oL");
        // stdbuf execs its target in place, preserving the game PID tracked by the manager.
        command.FileName = executable;
    }

    public void ConfigureGameProcess(Process process, ServerProfile profile)
    {
        if (OperatingSystem.IsWindows() && profile.CpuAffinityMask.Length > 0)
        {
            var mask = ulong.Parse(profile.CpuAffinityMask, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
            process.ProcessorAffinity = unchecked((nint)mask);
        }
        if (profile.Priority != ServerPriority.Default)
            process.PriorityClass = profile.Priority switch
            {
                ServerPriority.Idle => ProcessPriorityClass.Idle,
                ServerPriority.BelowNormal => ProcessPriorityClass.BelowNormal,
                ServerPriority.AboveNormal => ProcessPriorityClass.AboveNormal,
                ServerPriority.High => ProcessPriorityClass.High,
                _ => ProcessPriorityClass.Normal
            };
    }

    public static ProcessStartInfo Command(string executable)
    {
        var command = new ProcessStartInfo(executable)
        {
            WorkingDirectory = Path.GetDirectoryName(executable)!,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        foreach (var key in command.Environment.Keys.Where(IsManagerKey).ToArray())
            command.Environment.Remove(key);
        return command;
    }

    private static bool IsManagerKey(string key) =>
        key.StartsWith("ARK_MANAGER_", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("Manager__", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("Kestrel__", StringComparison.OrdinalIgnoreCase) ||
        key.StartsWith("ASPNETCORE_Kestrel__", StringComparison.OrdinalIgnoreCase);
}





