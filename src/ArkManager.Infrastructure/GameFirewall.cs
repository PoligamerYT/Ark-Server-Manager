using System.Diagnostics;
using System.Security.Principal;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public static class GameFirewall
{
    public static async Task ApplyAsync(ServerProfile profile, string executable, bool open, CancellationToken token)
    {
        if (!OperatingSystem.IsWindows())
            throw new ManagerException("Configure inbound game ports using this host's firewall tools.");
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new ManagerException("The manager needs Windows firewall administrator privileges for this action.");

        var rule = "ArkManagerWeb-" + profile.Id.ToString("N") + "-Game";
        var name = "name=" + rule;
        var exists = await RunWindowsAsync(["show", "rule", name], token) == 0;
        if (!open)
        {
            if (exists && await RunWindowsAsync(["delete", "rule", name], token) != 0)
                throw new ManagerException("Windows Firewall did not remove the game rule.");
            return;
        }
        if (!File.Exists(executable))
            throw new ManagerException("Install the dedicated server before creating its firewall rule.");

        var settings = new[]
        {
            "dir=in", "action=allow", "protocol=UDP", "profile=domain,private", "enable=yes",
            $"localport={profile.GamePort},{profile.GamePort + 1},{profile.QueryPort}", "program=" + executable,
            "localip=" + (profile.ListenAddress.Length == 0 ? "any" : profile.ListenAddress)
        };
        string[] args = exists ? ["set", "rule", name, "new", .. settings] : ["add", "rule", name, .. settings];
        if (await RunWindowsAsync(args, token) != 0)
            throw new ManagerException("Windows Firewall did not apply the game rule.");
    }

    private static async Task<int> RunWindowsAsync(IReadOnlyList<string> arguments, CancellationToken token)
    {
        var result = await RunAsync(Path.Combine(Environment.SystemDirectory, "netsh.exe"), ["advfirewall", "firewall", .. arguments], token);
        return result.Code;
    }

    internal static async Task<(int Code, string Output)> RunAsync(string executable, IReadOnlyList<string> arguments, CancellationToken token)
    {
        var info = ArkPlatform.Command(executable);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new ManagerException("Windows Firewall could not be opened.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        finally { await Task.WhenAll(stdout, stderr); }
        return (process.ExitCode, await stdout);
    }
}
