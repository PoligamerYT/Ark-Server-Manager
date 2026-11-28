using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using ArkManager.Core;
using ArkManager.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

if (args is not [var releases, var data, ..] || !Path.IsPathFullyQualified(releases) || !Path.IsPathFullyQualified(data))
{
    Console.Error.WriteLine("Usage: ArkManager.Supervisor <release directory> <data directory> [port]");
    return 2;
}
var port = args.Length > 2 && int.TryParse(args[2], out var selected) ? selected : 5080;
if (port is < 1024 or > 65535 || Storage.Within(data, releases) || Storage.Within(releases, data))
    return 2;

var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { ContentRootPath = AppContext.BaseDirectory });
builder.Services.AddWindowsService(service => service.ServiceName = "ArkManagerWeb");
builder.Services.AddSingleton(new InstallLayout(Storage.SafePath(releases), Storage.SafePath(data), port));
builder.Services.AddHostedService<PanelSupervisor>();
await builder.Build().RunAsync();
return Environment.ExitCode;

sealed record InstallLayout(string Root, string Data, int Port);

sealed class PanelSupervisor(InstallLayout layout, ILogger<PanelSupervisor> logger) : BackgroundService
{
    private string Active => Path.Combine(layout.Root, "active");
    private string Staged => Active + ".staged";
    private string Previous => Path.Combine(layout.Root, "previous");
    private string Backup => Path.Combine(layout.Root, "rollback");
    private string Request => Path.Combine(layout.Root, "update-request.json");
    private string Journal => Path.Combine(layout.Root, "update-transaction.json");
    private string History => Path.Combine(layout.Root, "update-history.json");
    private string Status => Path.Combine(layout.Root, "update-status.json");
    private string Endpoint => $"http://127.0.0.1:{layout.Port}";
    private string ListenEndpoint => $"http://0.0.0.0:{layout.Port}";
    private static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(2) };
    private readonly string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));

    protected override async Task ExecuteAsync(CancellationToken token)
    {
        Directory.CreateDirectory(layout.Root);
        using var lease = new FileStream(Storage.SafePath(Path.Combine(layout.Root, "supervisor.lock")), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
        Process? child = null;
        try
        {
            Recover();
            while (!token.IsCancellationRequested)
            {
                if (Storage.Read<PanelUpdateState>(Request) is { } request)
                    child = await Apply(request, token);
                child ??= Start(Active);
                await child.WaitForExitAsync(token);
                child.Dispose();
                child = null;
                if (!File.Exists(Request)) await Task.Delay(TimeSpan.FromSeconds(3), token);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error)
        {
            logger.LogCritical(error, "Panel supervision stopped.");
            Environment.ExitCode = 1;
            throw;
        }
        finally { await Stop(child); }
    }

    private async Task<Process?> Apply(PanelUpdateState request, CancellationToken token)
    {
        Process? next = null;
        var rollback = request.Phase == "Rollback";
        var candidate = rollback ? Previous : Staged;
        var version = request.Version;
        var started = request.StartedAt ?? request.At;
        try
        {
            if (!rollback && request.Phase != "Upgrade") throw new InvalidDataException("Unsupported update request.");
            var oldVersion = VersionOf(Active);
            var nextVersion = VersionOf(candidate);
            if (!rollback && (nextVersion <= oldVersion || nextVersion.ToString(3) != request.Version ||
                File.ReadAllText(Storage.SafePath(Path.Combine(candidate, ".ark-update-version"))).Trim() != request.Version))
                throw new InvalidDataException("The staged release does not match the update request.");
            version = nextVersion.ToString(3);
            Write("Installing", version);
            foreach (var file in Directory.EnumerateFiles(Active, "appsettings*.json"))
                File.Copy(Storage.SafePath(file), Storage.SafePath(Path.Combine(candidate, Path.GetFileName(file))), overwrite: true);
            Storage.Save(Journal, request with { Version = version });
            Directory.Move(Storage.SafePath(Active), Storage.SafePath(Backup));
            Directory.Move(Storage.SafePath(candidate), Storage.SafePath(Active));
            next = Start(Active, suppressAutoStart: true);
            Write("Validating", version);
            await Ready(next, version, token);
            if (Directory.Exists(Previous))
                Directory.Move(Storage.SafePath(Previous), Storage.SafePath(Path.Combine(layout.Root, "retired-" + Guid.NewGuid().ToString("N"))));
            Directory.Move(Storage.SafePath(Backup), Storage.SafePath(Previous));
            File.Delete(Journal);
            File.Delete(Request);
            Write(rollback ? "Rolled back" : "Completed", version, terminal: true, started: started);
            PruneRecoveryCopies();
            return next;
        }
        catch (Exception error)
        {
            await Stop(next);
            var restored = RestoreBackup();
            File.Delete(Journal);
            File.Delete(Request);
            if (Directory.Exists(Staged))
                Directory.Move(Storage.SafePath(Staged), Storage.SafePath(Path.Combine(layout.Root, "rejected-" + Guid.NewGuid().ToString("N"))));
            logger.LogError(error, "Panel update to {Version} failed.", version);
            if (restored && !token.IsCancellationRequested)
            {
                var original = Start(Active, suppressAutoStart: true);
                try { await Ready(original, VersionOf(Active).ToString(3), token); }
                catch { await Stop(original); throw; }
                Write("Rolled back", version, "The candidate failed health checks. The previous version passed readiness.", terminal: true, started: started);
                PruneRecoveryCopies();
                return original;
            }
            Write(restored ? "Rolled back" : "Failed", version, "Open the native service log for details.", terminal: true, started: started);
            PruneRecoveryCopies();
            return null;
        }
    }

    private void Recover()
    {
        if (!File.Exists(Journal) && !Directory.Exists(Backup)) return;
        var request = Storage.Read<PanelUpdateState>(Journal);
        var restored = RestoreBackup();
        File.Delete(Journal);
        File.Delete(Request);
        Write(restored ? "Recovered previous release" : "Interrupted", request?.Version ?? "", terminal: true, started: request?.StartedAt ?? request?.At);
    }

    private bool RestoreBackup()
    {
        if (!Directory.Exists(Backup)) return false;
        if (Directory.Exists(Active))
            Directory.Move(Storage.SafePath(Active), Storage.SafePath(Path.Combine(layout.Root, "failed-" + Guid.NewGuid().ToString("N"))));
        Directory.Move(Storage.SafePath(Backup), Storage.SafePath(Active));
        return true;
    }

    private Process Start(string active, bool suppressAutoStart = false)
    {
        var binary = Storage.SafePath(Path.Combine(active, OperatingSystem.IsWindows() ? "ArkManager.Web.exe" : "ArkManager.Web"));
        var info = new ProcessStartInfo(binary) { UseShellExecute = false, WorkingDirectory = active, CreateNoWindow = true };
        info.Environment["ARK_MANAGER_SUPERVISED_ROOT"] = layout.Root;
        info.Environment["ARK_MANAGER_READY_TOKEN"] = nonce;
        info.Environment["Manager__DataPath"] = layout.Data;
        if (suppressAutoStart) info.Environment["ARK_MANAGER_SKIP_AUTOSTART"] = "1";
        info.ArgumentList.Add("--urls");
        info.ArgumentList.Add(ListenEndpoint);
        var secret = Storage.SafePath(Path.Combine(layout.Data, "bootstrap-password"));
        if (File.Exists(secret)) info.Environment["ARK_MANAGER_ADMIN_PASSWORD"] = File.ReadAllText(secret).Trim();
        var releaseToken = Storage.SafePath(Path.Combine(layout.Data, "github-release-token"));
        if (File.Exists(releaseToken)) info.Environment["ARK_MANAGER_GITHUB_TOKEN"] = File.ReadAllText(releaseToken).Trim();
        return Process.Start(info) ?? throw new IOException("Could not launch the web panel.");
    }

    private async Task Ready(Process process, string version, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(45));
        while (!process.HasExited)
        {
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint + "/health/ready");
                request.Headers.Add("X-Ark-Manager-Ready", nonce);
                using var response = await Http.SendAsync(request, timeout.Token);
                if (response.IsSuccessStatusCode)
                {
                    using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
                    if (document.RootElement.GetProperty("version").GetString() == version &&
                        document.RootElement.GetProperty("profiles").TryGetInt32(out _)) return;
                }
            }
            catch (HttpRequestException) { }
            catch (OperationCanceledException) when (!timeout.IsCancellationRequested) { }
            await Task.Delay(500, timeout.Token);
        }
        throw new IOException("The candidate panel exited before becoming ready.");
    }

    private static Version VersionOf(string root) => AssemblyName.GetAssemblyName(Storage.SafePath(Path.Combine(root, "ArkManager.Web.dll"))).Version
        ?? throw new InvalidDataException("Missing manager version metadata.");

    private async Task Stop(Process? child)
    {
        if (child is null) return;
        using (child)
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: false);
                await child.WaitForExitAsync();
            }
        }
    }

    private void PruneRecoveryCopies()
    {
        var configured = Environment.GetEnvironmentVariable("ARK_MANAGER_RELEASE_RETENTION");
        var keep = int.TryParse(configured, out var limit) ? Math.Clamp(limit, 0, 10) : 1;
        try
        {
            var copies = Directory.EnumerateDirectories(layout.Root).Select(path => new DirectoryInfo(path))
                .Where(dir => (dir.Attributes & FileAttributes.ReparsePoint) == 0 &&
                    dir.Name.Split('-', 2) is [("retired" or "rejected" or "failed"), var id] && Guid.TryParseExact(id, "N", out _))
                .OrderByDescending(dir => dir.LastWriteTimeUtc).Skip(keep).ToArray();
            foreach (var copy in copies)
            {
                var path = Storage.SafePath(copy.FullName);
                if (Storage.SamePath(Path.GetDirectoryName(path)!, layout.Root)) Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ManagerException)
        {
            logger.LogWarning(error, "Could not remove older panel recovery copies.");
        }
    }

    private void Write(string phase, string version, string? detail = null, bool terminal = false, DateTimeOffset? started = null)
    {
        var result = new PanelUpdateState(phase, version, DateTimeOffset.UtcNow, detail, started);
        Storage.Save(Status, result);
        if (terminal) Storage.Save(History, (Storage.Read<PanelUpdateState[]>(History) ?? []).Prepend(result).Take(30).ToArray());
    }
}
