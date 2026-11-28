using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

public sealed class PanelUpdater(GitHubManagerReleases releases, ServerManager manager, IHostApplicationLifetime lifetime,
    ILogger<PanelUpdater> logger)
{
    private static readonly HttpClient Downloads = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly string? root = Environment.GetEnvironmentVariable("ARK_MANAGER_SUPERVISED_ROOT");
    public bool Available => Path.IsPathFullyQualified(root ?? "") && Storage.SamePath(Path.Combine(root!, "active"), AppContext.BaseDirectory);
    public bool CanRollback => Available && Directory.Exists(Path.Combine(root!, "previous"));
    public PanelUpdateState? Status() => Available ? Storage.Read<PanelUpdateState>(Path.Combine(root!, "update-status.json")) : null;
    public PanelUpdateState[] History() => Available ? Storage.Read<PanelUpdateState[]>(Path.Combine(root!, "update-history.json")) ?? [] : [];

    public void Queue(string expectedVersion, bool rollback = false)
    {
        if (!Available || rollback && !CanRollback) throw new ManagerException("Install the supervised native service to use this action.");
        if (!rollback && (!Version.TryParse(expectedVersion, out var parsed) || parsed <= ManagerUpdates.Current))
            throw new ManagerException("Select a newer release.");
        if (!gate.Wait(0)) throw new ManagerException("An update request is already running.");
        _ = Task.Run(() => PrepareAsync(expectedVersion, rollback));
    }

    private async Task PrepareAsync(string expectedVersion, bool rollback)
    {
        var requested = false;
        var maintenance = false;
        var startedAt = DateTimeOffset.UtcNow;
        string? preparedDirectory = null;
        try
        {
            var releaseRoot = Storage.SafePath(root!);
            var active = Storage.SafePath(Path.Combine(releaseRoot, "active"));
            var staged = Storage.SafePath(active + ".staged");
            if (Directory.Exists(staged) || File.Exists(Path.Combine(releaseRoot, "update-request.json")))
                throw new ManagerException("An update is already staged. Restart the supervised panel to process it.");
            foreach (var file in Directory.EnumerateFiles(active, "appsettings*.json"))
                if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
                    throw new ManagerException("Linked panel configuration files must be moved outside the active directory.");
            if (!rollback)
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
                timeout.CancelAfter(TimeSpan.FromMinutes(5));
                Write("Checking", expectedVersion);
                var release = await releases.LatestAsync(timeout.Token);
                if (release.Version <= ManagerUpdates.Current || release.Version.ToString() != expectedVersion)
                    throw new ManagerException("The advertised update changed. Check the release again.");
                Write("Downloading and verifying", expectedVersion);
                await ManagerUpdateStaging.StageAsync(active, new(release.Version, release.Package, release.Sha256), Downloads, timeout.Token);
                preparedDirectory = staged;
            }
            manager.BeginPanelMaintenance();
            maintenance = true;
            Write("Restarting", expectedVersion);
            Storage.Save(Path.Combine(releaseRoot, "update-request.json"),
                new PanelUpdateState(rollback ? "Rollback" : "Upgrade", expectedVersion, DateTimeOffset.UtcNow, StartedAt: startedAt));
            requested = true;
            lifetime.StopApplication();
        }
        catch (Exception exception)
        {
            logger.LogWarning(exception, "Panel update preparation failed.");
            try { Write("Failed", expectedVersion, ServerManager.Error(exception), startedAt); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        finally
        {
            if (maintenance && !requested) manager.CancelPanelMaintenance();
            if (!requested && preparedDirectory is not null)
            {
                try { Directory.Move(preparedDirectory, Path.Combine(root!, $"rejected-{Guid.NewGuid():N}")); }
                catch (IOException exception) { logger.LogWarning(exception, "Could not move the inactive release out of staging."); }
                catch (UnauthorizedAccessException exception) { logger.LogWarning(exception, "Could not move the inactive release out of staging."); }
            }
            gate.Release();
        }
    }

    private void Write(string phase, string version, string? detail = null, DateTimeOffset? startedAt = null)
    {
        var state = new PanelUpdateState(phase, version, DateTimeOffset.UtcNow, detail, startedAt);
        Storage.Save(Path.Combine(root!, "update-status.json"), state);
        if (phase == "Failed") Storage.Save(Path.Combine(root!, "update-history.json"), History().Prepend(state).Take(30).ToArray());
    }
}
