using System.Formats.Tar;
using System.IO.Compression;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed class SteamTools(ManagerOptions options, IArkPlatform platform, Storage storage)
{
    public SemaphoreSlim Gate { get; } = new(1);
    private string DirectoryPath => Storage.SafePath(Path.Combine(storage.Data, "tools", "steamcmd"));
    private string ExecutableName => OperatingSystem.IsWindows() ? "steamcmd.exe" : "steamcmd.sh";
    private string BundledExecutable => Path.Combine(DirectoryPath, ExecutableName);

    public string Resolve()
    {
        if (!string.IsNullOrWhiteSpace(options.SteamCmd) || !File.Exists(BundledExecutable))
            return platform.SteamCommand(options);
        return Storage.SafePath(BundledExecutable);
    }

    public string? Detected()
    {
        try { return Resolve(); }
        catch (ManagerException) { return null; }
    }

    public async Task SetupAsync(CancellationToken token)
    {
        await Gate.WaitAsync(token);
        try
        {
            if (Detected() is not null)
                return;
            if (!string.IsNullOrWhiteSpace(options.SteamCmd))
                throw new ManagerException("Correct the configured SteamCMD path before installing SteamCMD.");
            var windows = OperatingSystem.IsWindows();
            var url = windows
                ? "https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip"
                : "https://steamcdn-a.akamaihd.net/client/installer/steamcmd_linux.tar.gz";
            var parent = Path.GetDirectoryName(DirectoryPath)!;
            Directory.CreateDirectory(parent);
            var stage = Path.Combine(parent, ".stage-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(stage);
            try
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
                await using var download = await http.GetStreamAsync(url, token);
                if (windows)
                {
                    using var zip = new ZipArchive(download);
                    var launcher = zip.GetEntry("steamcmd.exe") ??
                        throw new ManagerException("The SteamCMD archive does not contain the Windows launcher.");
                    launcher.ExtractToFile(Path.Combine(stage, ExecutableName));
                }
                else
                {
                    await using var gzip = new GZipStream(download, CompressionMode.Decompress);
                    using var tar = new TarReader(gzip);
                    while (await tar.GetNextEntryAsync(cancellationToken: token) is { } entry)
                    {
                        var name = entry.Name.TrimStart('.').TrimStart('/');
                        if (name is not ("steamcmd.sh" or "linux32/steamcmd" or "linux32/steamerrorreporter" or "linux32/libstdc++.so.6"))
                            continue;
                        if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream is null)
                            throw new ManagerException("The SteamCMD archive contains an unexpected file type.");
                        var destination = Path.Combine(stage, name);
                        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                        await using (var output = new FileStream(destination, FileMode.CreateNew))
                            await entry.DataStream.CopyToAsync(output, token);
                        File.SetUnixFileMode(destination, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                    }
                    if (!File.Exists(Path.Combine(stage, ExecutableName)) || !File.Exists(Path.Combine(stage, "linux32", "steamcmd")))
                        throw new ManagerException("The SteamCMD archive does not contain the Linux launcher.");
                }

                Directory.Move(stage, DirectoryPath);
            }
            finally
            {
                if (Directory.Exists(stage))
                    Directory.Delete(stage, recursive: true);
            }
        }
        finally
        {
            Gate.Release();
        }
    }
}

