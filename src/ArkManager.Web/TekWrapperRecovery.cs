using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal sealed record TekLibraryPaths(string Primary, string Companion);

internal static class TekWrapperRecovery
{
    public static TekLibraryPaths Paths(string root, bool? windows = null)
    {
        var isWindows = windows ?? OperatingSystem.IsWindows();
        var binaries = Path.Combine(root, "ShooterGame", "Binaries", isWindows ? "Win64" : "Linux");
        var primary = isWindows
            ? Path.Combine(root, "Engine", "Binaries", "ThirdParty", "Steamworks", "Steamv132", "Win64", "steam_api64.dll")
            : Path.Combine(binaries, "libsteam_api.so");
        return new(Storage.SafePath(primary),
            Storage.SafePath(Path.Combine(binaries, isWindows ? "steam_api64_o.dll" : "libsteam_api_o.so")));
    }

    public static string CreateBackup(TekLibraryPaths paths, string stateRoot, string reason,
        string? managedVersion, TekNativeState native)
    {
        var id = DateTimeOffset.UtcNow.ToString("yyyyMMddHHmmssfff") + "-" + Guid.NewGuid().ToString("N")[..8];
        var directory = Storage.SafePath(Path.Combine(stateRoot, "backups", id));
        Directory.CreateDirectory(directory);
        if (File.Exists(paths.Primary)) File.Copy(paths.Primary, Path.Combine(directory, "primary.bin"));
        if (File.Exists(paths.Companion)) File.Copy(paths.Companion, Path.Combine(directory, "companion.bin"));
        Storage.Save(Path.Combine(directory, "manifest.json"),
            new TekWrapperBackupManifest(id, reason, DateTimeOffset.UtcNow, managedVersion,
                native.LibraryPresent, native.LibrarySha256, native.CompanionPresent, native.CompanionSha256));
        return id;
    }

    public static TekWrapperBackupManifest? ReadBackup(string stateRoot, string id) =>
        Storage.Read<TekWrapperBackupManifest>(Path.Combine(stateRoot, "backups", id, "manifest.json"));

    public static void RestoreBackup(TekLibraryPaths paths, string stateRoot, string id)
    {
        var manifest = ReadBackup(stateRoot, id)
            ?? throw new ManagerException("The TEKWrapper recovery backup is missing.");
        Restore(Path.Combine(stateRoot, "backups", id, "primary.bin"), paths.Primary, manifest.PrimaryExisted);
        Restore(Path.Combine(stateRoot, "backups", id, "companion.bin"), paths.Companion, manifest.CompanionExisted);
    }

    public static void AtomicCopy(string source, string destination)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tek.tmp";
        try
        {
            File.Copy(source, temporary, overwrite: false);
            if (!OperatingSystem.IsWindows() && File.Exists(destination))
                File.SetUnixFileMode(temporary, File.GetUnixFileMode(destination));
            File.Move(temporary, destination, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private static void Restore(string source, string destination, bool existed)
    {
        if (!existed)
        {
            File.Delete(destination);
            return;
        }
        if (!File.Exists(source))
            throw new ManagerException("A TEKWrapper recovery file is missing.");
        AtomicCopy(source, destination);
    }
}
