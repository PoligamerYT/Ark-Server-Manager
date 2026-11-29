using System.Security.Cryptography;
using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

public sealed class TekWrapperInstaller(ServerManager manager, TekUpstreamReleases releases, HttpClient client)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private static readonly HashSet<string> DownloadHosts =
        ["github.com", "release-assets.githubusercontent.com", "objects.githubusercontent.com"];

    public TekWrapperManagementStatus Status(Guid id)
    {
        var root = StateRoot(id);
        var state = ReadState(root);
        var backups = Directory.Exists(Path.Combine(root, "backups"))
            ? Directory.EnumerateDirectories(Path.Combine(root, "backups")).Count()
            : 0;
        return new(state, backups, File.Exists(Path.Combine(root, "transaction.json"))
            ? "An interrupted TEKWrapper operation is available for recovery." : null);
    }

    public Task<TekWrapperManagementStatus> InstallAsync(Guid id, string expectedVersion, CancellationToken token)
    {
        if (!Version.TryParse(expectedVersion, out var requested) || requested.Build < 0)
            throw new ManagerException("Select a valid TEKWrapper release version.");
        return InstallCoreAsync(id, requested, false, token);
    }

    internal async Task InstallFromTemplateAsync(Guid id, CancellationToken token)
    {
        if (!manager.Profile(id).TekWrapperInstallPending || manager.Status(id).State != "Stopped") return;
        var native = manager.InspectTekNative(id);
        if (native.Condition == TekNativeCondition.Official)
        {
            manager.ClearTekWrapperInstallRequest(id);
            return;
        }
        if (!native.Supported || !native.LibraryPresent)
            throw new ManagerException("The ARK server files do not yet support a TEKWrapper installation.");
        await InstallCoreAsync(id, null, true, token);
    }

    private async Task<TekWrapperManagementStatus> InstallCoreAsync(Guid id, Version? requested, bool fromTemplate, CancellationToken token)
    {
        await gate.WaitAsync(token);
        try
        {
            if (fromTemplate && !manager.Profile(id).TekWrapperInstallPending) return Status(id);
            RequireNoPendingRecovery(StateRoot(id));
            var native = manager.InspectTekNative(id);
            RequireInstallable(native);
            var release = await releases.LatestAsync(token, forceRefresh: true);
            if (requested is not null && release.Version != requested)
                throw new ManagerException("The latest official TEKWrapper release changed. Check again before installing.");
            var assetName = OperatingSystem.IsWindows() ? "steam_api64.dll" : "libsteam_api.so";
            var asset = release.Assets.SingleOrDefault(item => item.Name == assetName)
                ?? throw new ManagerException("The official release does not contain the library for this platform.");
            var expectedHash = TekNativeFingerprints.AssetHash(release.Version.ToString(), assetName)
                ?? throw new ManagerException("This release has no reviewed integrity fingerprint for automatic installation.");

            var temporary = Path.Combine(Path.GetTempPath(), "ark-tek-wrapper-" + Guid.NewGuid().ToString("N") + ".bin");
            try
            {
                await DownloadAsync(asset.Download, temporary, token);
                var actualHash = await HashAsync(temporary, token);
                if (!string.Equals(actualHash, expectedHash, StringComparison.OrdinalIgnoreCase))
                    throw new ManagerException("The downloaded TEKWrapper library did not match its reviewed official SHA-256.");

                var status = manager.MutateTek(id, (profile, root, stateRoot) =>
                {
                    if (fromTemplate && !profile.TekWrapperInstallPending) return Status(id);
                    var paths = TekWrapperRecovery.Paths(root);
                    var previous = ReadState(stateRoot);
                    var current = manager.InspectTekNative(id);
                    RequireInstallable(current);
                    if (previous is null && current.Condition != TekNativeCondition.NotInstalled)
                        throw new ManagerException(
                            "An externally managed TEKWrapper layout was detected. Uninstall or restore it outside the manager before installing a managed copy.");
                    if (!current.LibraryPresent)
                        throw new ManagerException("The normal Steam API library is missing from this server installation.");
                    if (previous is not null && current.Condition is not (TekNativeCondition.NotInstalled or TekNativeCondition.Official))
                        throw new ManagerException(
                            "The native Steam library layout changed or became unrecognized. Restore the installation before repairing TEKWrapper.");

                    var backupId = TekWrapperRecovery.CreateBackup(paths, stateRoot,
                        previous is null ? "Before managed installation" :
                        current.Condition == TekNativeCondition.Official ? "Before managed update" : "Before repair after SteamCMD",
                        previous?.Version, current);
                    var originalBackup = previous?.OriginalBackupId ?? backupId;
                    var previousBackup = previous?.PreviousBackupId;
                    if (previous is not null && current.Condition == TekNativeCondition.Official)
                        previousBackup = backupId;
                    Storage.Save(Path.Combine(stateRoot, "transaction.json"),
                        new TekWrapperTransaction("Install or update", backupId, DateTimeOffset.UtcNow));
                    try
                    {
                        if (!current.CompanionPresent)
                            TekWrapperRecovery.AtomicCopy(paths.Primary, paths.Companion);
                        TekWrapperRecovery.AtomicCopy(temporary, paths.Primary);
                        var installed = manager.InspectTekNative(id);
                        if (installed.Condition != TekNativeCondition.Official ||
                            installed.OfficialVersion != release.Version.ToString() ||
                            !string.Equals(installed.LibrarySha256, expectedHash, StringComparison.OrdinalIgnoreCase))
                            throw new ManagerException("The installed TEKWrapper library did not pass native-layout verification.");
                        var state = new TekWrapperManagedState(release.Version.ToString(), expectedHash, originalBackup,
                            previousBackup, DateTimeOffset.UtcNow,
                            previous is null ? "Installed" : current.Condition == TekNativeCondition.Official ? "Updated" : "Repaired");
                        Storage.Save(Path.Combine(stateRoot, "state.json"), state);
                        File.Delete(Path.Combine(stateRoot, "transaction.json"));
                        manager.TekActivity(id, $"TEKWrapper {release.Version} {state.LastOperation!.ToLowerInvariant()}.");
                        return Status(id);
                    }
                    catch
                    {
                        try
                        {
                            TekWrapperRecovery.RestoreBackup(paths, stateRoot, backupId);
                            File.Delete(Path.Combine(stateRoot, "transaction.json"));
                        }
                        catch
                        {
                            // Leave the durable transaction for explicit recovery when automatic restoration fails.
                        }
                        throw;
                    }
                });
                manager.ClearTekWrapperInstallRequest(id);
                return status;
            }
            finally
            {
                File.Delete(temporary);
            }
        }
        finally
        {
            gate.Release();
        }
    }

    public TekWrapperManagementStatus Uninstall(Guid id)
    {
        gate.Wait();
        try
        {
            return manager.MutateTek(id, (_, root, stateRoot) =>
            {
                var state = ReadState(stateRoot)
                    ?? throw new ManagerException("No manager-owned TEKWrapper installation was recorded.");
                RequireNoPendingRecovery(stateRoot);
                var paths = TekWrapperRecovery.Paths(root);
                Storage.Save(Path.Combine(stateRoot, "transaction.json"),
                    new TekWrapperTransaction("Uninstall", state.OriginalBackupId, DateTimeOffset.UtcNow));
                TekWrapperRecovery.RestoreBackup(paths, stateRoot, state.OriginalBackupId);
                var native = manager.InspectTekNative(id);
                if (native.Condition is TekNativeCondition.Official or TekNativeCondition.Incomplete or TekNativeCondition.Unreadable)
                    throw new ManagerException("The original native layout could not be verified after uninstalling TEKWrapper.");
                var archived = Path.Combine(stateRoot, $"uninstalled-{DateTimeOffset.UtcNow:yyyyMMddHHmmss}.json");
                File.Move(Path.Combine(stateRoot, "state.json"), archived, overwrite: false);
                File.Delete(Path.Combine(stateRoot, "transaction.json"));
                manager.TekActivity(id, "TEKWrapper removed and the original Steam API layout restored.");
                return Status(id);
            });
        }
        finally
        {
            gate.Release();
        }
    }

    public TekWrapperManagementStatus Rollback(Guid id)
    {
        gate.Wait();
        try
        {
            return manager.MutateTek(id, (_, root, stateRoot) =>
            {
                var state = ReadState(stateRoot)
                    ?? throw new ManagerException("No manager-owned TEKWrapper installation was recorded.");
                RequireNoPendingRecovery(stateRoot);
                if (state.PreviousBackupId is null)
                    throw new ManagerException("No previous managed TEKWrapper version is available for rollback.");
                var paths = TekWrapperRecovery.Paths(root);
                var manifest = TekWrapperRecovery.ReadBackup(stateRoot, state.PreviousBackupId)
                    ?? throw new ManagerException("The previous TEKWrapper backup is missing.");
                if (manifest.ManagedVersion is null || manifest.PrimarySha256 is null)
                    throw new ManagerException("The previous backup does not contain a managed TEKWrapper release.");
                Storage.Save(Path.Combine(stateRoot, "transaction.json"),
                    new TekWrapperTransaction("Rollback", state.PreviousBackupId, DateTimeOffset.UtcNow));
                TekWrapperRecovery.RestoreBackup(paths, stateRoot, state.PreviousBackupId);
                var native = manager.InspectTekNative(id);
                if (native.Condition != TekNativeCondition.Official || native.OfficialVersion != manifest.ManagedVersion ||
                    !string.Equals(native.LibrarySha256, manifest.PrimarySha256, StringComparison.OrdinalIgnoreCase))
                    throw new ManagerException("The previous TEKWrapper version did not pass native-layout verification.");
                Storage.Save(Path.Combine(stateRoot, "state.json"),
                    state with
                    {
                        Version = manifest.ManagedVersion, Sha256 = manifest.PrimarySha256,
                        PreviousBackupId = null, ChangedAt = DateTimeOffset.UtcNow, LastOperation = "Rolled back",
                        LastError = null
                    });
                File.Delete(Path.Combine(stateRoot, "transaction.json"));
                manager.TekActivity(id, $"TEKWrapper rolled back to {manifest.ManagedVersion}.");
                return Status(id);
            });
        }
        finally
        {
            gate.Release();
        }
    }

    public TekWrapperManagementStatus Recover(Guid id)
    {
        gate.Wait();
        try
        {
            return manager.MutateTek(id, (_, root, stateRoot) =>
            {
                var transaction = ReadTransaction(stateRoot)
                    ?? throw new ManagerException("No interrupted TEKWrapper operation was found.");
                TekWrapperRecovery.RestoreBackup(TekWrapperRecovery.Paths(root), stateRoot, transaction.BackupId);
                var native = manager.InspectTekNative(id);
                if (native.Condition is TekNativeCondition.Official or TekNativeCondition.Incomplete or
                    TekNativeCondition.Unreadable)
                    throw new ManagerException(
                        "Recovery did not restore a recognized native layout. Review the native files and recovery directory.");
                File.Delete(Path.Combine(stateRoot, "transaction.json"));
                manager.TekActivity(id, "Recovered an interrupted TEKWrapper operation.");
                return Status(id);
            });
        }
        finally
        {
            gate.Release();
        }
    }

    private string StateRoot(Guid id) => manager.TekManagementDirectory(id);

    private static TekWrapperManagedState? ReadState(string stateRoot) =>
        Storage.Read<TekWrapperManagedState>(Path.Combine(stateRoot, "state.json"));

    private static TekWrapperTransaction? ReadTransaction(string stateRoot) =>
        Storage.Read<TekWrapperTransaction>(Path.Combine(stateRoot, "transaction.json"));

    private static void RequireNoPendingRecovery(string stateRoot)
    {
        if (File.Exists(Path.Combine(stateRoot, "transaction.json")))
            throw new ManagerException("Recover the interrupted TEKWrapper operation before starting another lifecycle action.");
    }

    private static void RequireInstallable(TekNativeState native)
    {
        if (!native.Supported)
            throw new ManagerException("TEKWrapper supports x64 Survival Evolved dedicated servers on Windows and Linux.");
        if (native.Condition is TekNativeCondition.Unsupported)
            throw new ManagerException("This profile does not support the documented TEKWrapper layout.");
    }

    private async Task DownloadAsync(Uri source, string destination, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var current = source;
        for (var redirect = 0; redirect < 4; redirect++)
        {
            if (current.Scheme != Uri.UriSchemeHttps || !DownloadHosts.Contains(current.Host) ||
                current.UserInfo.Length != 0)
                throw new ManagerException("The TEKWrapper asset used an unexpected download origin.");
            using var request = new HttpRequestMessage(HttpMethod.Get, current);
            request.Headers.UserAgent.ParseAdd("ArkManagerWeb/1.0");
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if ((int)response.StatusCode is 301 or 302 or 303 or 307 or 308)
            {
                current = response.Headers.Location is { } location
                    ? location.IsAbsoluteUri ? location : new Uri(current, location)
                    : throw new ManagerException("The TEKWrapper download redirected without a destination.");
                continue;
            }
            if (!response.IsSuccessStatusCode)
                throw new ManagerException($"The TEKWrapper download returned HTTP {(int)response.StatusCode}.");
            if (response.Content.Headers.ContentLength is > 10_000_000)
                throw new ManagerException("The TEKWrapper asset is larger than the reviewed limit.");
            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
            var buffer = new byte[81920];
            long total = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, timeout.Token)) > 0)
            {
                total += read;
                if (total > 10_000_000) throw new ManagerException("The TEKWrapper asset exceeded the reviewed limit.");
                await output.WriteAsync(buffer.AsMemory(0, read), timeout.Token);
            }
            return;
        }
        throw new ManagerException("The TEKWrapper download redirected too many times.");
    }

    private static async Task<string> HashAsync(string path, CancellationToken token)
    {
        await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream, token)).ToLowerInvariant();
    }

    private sealed record TekWrapperTransaction(string Operation, string BackupId, DateTimeOffset StartedAt);
}
