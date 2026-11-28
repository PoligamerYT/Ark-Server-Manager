using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed partial class SteamInstaller(IArkPlatform platform, SteamTools tools)
{
    public async Task RunAsync(string root, string branch, bool validate, Action<string, int?> report, CancellationToken token,
        int dedicatedApp = ServerProfile.SurvivalEvolvedServerApp)
    {
        await tools.Gate.WaitAsync(token);
        try { await RunCoreAsync(root, branch, validate, report, token, dedicatedApp.ToString(CultureInfo.InvariantCulture)); }
        finally { tools.Gate.Release(); }
    }

    private async Task RunCoreAsync(string root, string branch, bool validate, Action<string, int?> report, CancellationToken token, string appId)
    {
        var executable = tools.ResolveForExecution();
        Directory.CreateDirectory(root);
        var info = ArkPlatform.Command(executable);
        info.RedirectStandardError = true;
        info.RedirectStandardOutput = true;
        foreach (var argument in new[] { "+force_install_dir", root, "+login", "anonymous",
                     "+app_update", appId })
            info.ArgumentList.Add(argument);
        if (branch.Length > 0)
        {
            info.ArgumentList.Add("-beta");
            info.ArgumentList.Add(branch);
        }
        if (validate)
            info.ArgumentList.Add("validate");
        info.ArgumentList.Add("+quit");
        using var process = Process.Start(info) ?? throw new ManagerException("SteamCMD did not start.");
        var output = ReadAsync(process.StandardOutput);
        var errors = ReadAsync(process.StandardError);
        try
        {
            await process.WaitForExitAsync(token);
            var results = await Task.WhenAll(output, errors);
            if (process.ExitCode != 0 || !results.Any(success => success) || !File.Exists(platform.ServerExecutable(root)))
                throw new ManagerException($"SteamCMD could not verify installation of app {appId} (exit code {process.ExitCode}). Review the activity log.");
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync(CancellationToken.None);
            await Task.WhenAll(output, errors);
            throw;
        }

        async Task<bool> ReadAsync(StreamReader stream)
        {
            var installed = false;
            while (await stream.ReadLineAsync() is { } line)
            {
                if (line.Length == 0)
                    continue;
                installed |= line.Contains("Success!", StringComparison.OrdinalIgnoreCase) &&
                    line.Contains($"'{appId}'", StringComparison.Ordinal);
                var match = Percentage().Match(line);
                report(line.Length > 1000 ? line[..1000] : line,
                    match.Success && int.TryParse(match.Groups[1].Value, out var progress) ? progress : null);
            }
            return installed;
        }
    }

    public async Task<string> LatestBuildAsync(string branch, CancellationToken token, int dedicatedApp = ServerProfile.SurvivalEvolvedServerApp)
    {
        await tools.Gate.WaitAsync(token);
        try
        {
            var info = ArkPlatform.Command(tools.ResolveForExecution());
            info.RedirectStandardError = true;
            info.RedirectStandardOutput = true;
            foreach (var argument in new[] { "+login", "anonymous", "+app_info_update", "1", "+app_info_print", dedicatedApp.ToString(CultureInfo.InvariantCulture), "+quit" })
                info.ArgumentList.Add(argument);
            using var process = Process.Start(info) ?? throw new ManagerException("SteamCMD did not start.");
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            var stdout = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var stderr = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token);
                var output = await stdout;
                await stderr;
                if (process.ExitCode != 0 || ParseBranchBuild(output, branch) is not { } build)
                    throw new ManagerException("SteamCMD did not return build information for the selected branch.");
                return build;
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                await process.WaitForExitAsync();
                try { await Task.WhenAll(stdout, stderr); }
                catch (OperationCanceledException) { }
                throw;
            }
        }
        finally { tools.Gate.Release(); }
    }

    public static string? ParseBranchBuild(string metadata, string branch)
    {
        var offset = metadata.IndexOf("\"branches\"", StringComparison.OrdinalIgnoreCase);
        if (offset < 0)
            return null;
        var name = Regex.Escape(branch.Length == 0 ? "public" : branch);
        var entry = Regex.Match(metadata[offset..], $@"(?im)^\s*""{name}""\s*\{{([^{{}}]*)\}}",
            RegexOptions.None, TimeSpan.FromSeconds(1));
        if (!entry.Success)
            return null;
        var build = Regex.Match(entry.Groups[1].Value, "\"buildid\"\\s+\"([0-9]+)\"");
        return build.Success ? build.Groups[1].Value : null;
    }

    public static bool HasApp(string root, int appId) => File.Exists(ManifestPath(root, appId));

    private static string ManifestPath(string root, int appId) =>
        Storage.SafePath(Path.Combine(root, "steamapps", FormattableString.Invariant($"appmanifest_{appId}.acf")));

    public static string? BuildId(string root, int appId = ServerProfile.SurvivalEvolvedServerApp)
    {
        var path = ManifestPath(root, appId);
        if (!File.Exists(path))
            return null;
        var match = Regex.Match(File.ReadAllText(path), "\"buildid\"\\s+\"([0-9]+)\"");
        return match.Success && match.Groups[1].Value != "0" ? match.Groups[1].Value : null;
    }

    [GeneratedRegex(@"progress:\s*(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex Percentage();
}




