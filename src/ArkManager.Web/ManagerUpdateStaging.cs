using System.Formats.Tar;
using System.IO.Compression;
using System.Security.Cryptography;
using ArkManager.Core;
using ArkManager.Infrastructure;

namespace ArkManager.Web;

internal static class ManagerUpdateStaging
{
    private const long PackageLimit = 300_000_000;
    private const long ExpandedLimit = 800_000_000;

    public static async Task<int> RunAsync(IReadOnlyList<string> args)
    {
        if (args.Count != 3 || !Uri.TryCreate(args[1], UriKind.Absolute, out var manifest) ||
            !ManagerReleaseManifest.UriIsHttps(manifest))
        {
            Console.Error.WriteLine("Usage: ArkManager.Web stage-manager-update <https://manifest> <installation-directory>");
            return 2;
        }

        try
        {
            var installed = Storage.SafePath(Path.TrimEndingDirectorySeparator(Path.GetFullPath(args[2])));
            var binary = OperatingSystem.IsWindows() ? "ArkManager.Web.exe" : "ArkManager.Web";
            if (!File.Exists(Storage.SafePath(Path.Combine(installed, binary))) ||
                !File.Exists(Storage.SafePath(Path.Combine(installed, "ArkManager.Web.dll"))) ||
                !Storage.SamePath(installed, AppContext.BaseDirectory))
                throw new ManagerException("Run the updater from the installed manager release.");

            using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
            var release = await new ManagerUpdates(new ManagerOptions { ReleaseManifestUrl = manifest.AbsoluteUri }, http)
                .CheckAsync(timeout.Token);
            if (release.Version <= ManagerUpdates.Current)
            {
                Console.WriteLine("The installed manager is up to date.");
                return 3;
            }

            await StageAsync(installed, release, http, timeout.Token);
            Console.WriteLine($"Manager {release.Version} staged successfully.");
            return 0;
        }
        catch (Exception exception) when (exception is ManagerException or IOException or HttpRequestException or
            UnauthorizedAccessException or OperationCanceledException or ArgumentException or BadImageFormatException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine(exception is ManagerException ? exception.Message : "The manager update could not be staged.");
            return 1;
        }
    }

    internal static async Task StageAsync(string installed, ManagerRelease release, HttpClient http, CancellationToken token)
    {
            var binary = OperatingSystem.IsWindows() ? "ArkManager.Web.exe" : "ArkManager.Web";
            var staged = Storage.SafePath(installed + ".staged");
            if (Directory.Exists(staged) || File.Exists(staged))
                throw new ManagerException("An update is already staged for this release.");

            var scratch = Storage.SafePath(installed + ".update-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            try
            {
                var package = Path.Combine(scratch, "package.bin");
                await DownloadAsync(http, release, package, token);
                var files = Path.Combine(scratch, "files");
                Directory.CreateDirectory(files);
                Extract(package, files, token);
                if (!File.Exists(Path.Combine(files, binary)) ||
                    !File.Exists(Path.Combine(files, "ArkManager.Web.dll")) ||
                    !File.Exists(Path.Combine(files, "wwwroot", "_framework", "blazor.web.js")))
                    throw new ManagerException("The package does not contain a complete manager release.");
                var version = System.Reflection.AssemblyName.GetAssemblyName(Path.Combine(files, "ArkManager.Web.dll")).Version;
                if (version is null || new Version(version.Major, version.Minor, version.Build) != release.Version)
                    throw new ManagerException("The package version does not match the release manifest.");
                File.WriteAllText(Path.Combine(files, ".ark-update-version"), release.Version.ToString());
                Directory.Move(files, staged);
            }
            finally
            {
                if (Directory.Exists(scratch) && Storage.SamePath(scratch, Storage.SafePath(scratch)) &&
                    Storage.SamePath(Path.GetDirectoryName(scratch)!, Path.GetDirectoryName(installed)!))
                    Directory.Delete(scratch, recursive: true);
            }
    }

    private static async Task DownloadAsync(HttpClient http, ManagerRelease release, string destination, CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, release.Package);
        var api = release.Package.Host == "api.github.com" && release.Package.AbsolutePath.StartsWith(
            $"/repos/{GitHubManagerReleases.Repository}/releases/assets/", StringComparison.Ordinal);
        if (api && GitHubManagerReleases.Credential is { } credential)
        {
            request.Headers.Accept.ParseAdd("application/octet-stream");
            request.Headers.UserAgent.ParseAdd("ArkManagerWeb/1.0");
            request.Headers.Authorization = new("Bearer", credential);
        }
        using var initial = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
        using var redirected = (api || release.Package.Host == "github.com") && (int)initial.StatusCode is >= 300 and < 400 &&
            initial.Headers.Location is { IsAbsoluteUri: true, Scheme: "https" } location && location.UserInfo.Length == 0 &&
            location.Host is "release-assets.githubusercontent.com" or "objects.githubusercontent.com"
            ? await http.GetAsync(location, HttpCompletionOption.ResponseHeadersRead, token) : null;
        var response = redirected ?? initial;
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > PackageLimit)
            throw new ManagerException("The release package is unavailable or exceeds the download limit.");
        await using var source = await response.Content.ReadAsStreamAsync(token);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[64 * 1024];
        long total = 0;
        int count;
        while ((count = await source.ReadAsync(buffer, token)) > 0)
        {
            if ((total += count) > PackageLimit)
                throw new ManagerException("The release package exceeds the download limit.");
            sha.AppendData(buffer, 0, count);
            await output.WriteAsync(buffer.AsMemory(0, count), token);
        }
        if (!CryptographicOperations.FixedTimeEquals(sha.GetHashAndReset(), Convert.FromHexString(release.Sha256)))
            throw new ManagerException("The release checksum does not match the manifest.");
    }

    private static void Extract(string package, string root, CancellationToken token)
    {
        using var file = File.OpenRead(package);
        long total = 0;
        int count = 0;
        if (OperatingSystem.IsWindows())
        {
            using var archive = new ZipArchive(file, ZipArchiveMode.Read);
            foreach (var entry in archive.Entries)
            {
                if (((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000 ||
                    (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                    throw new ManagerException("The release ZIP contains a link.");
                var directory = string.IsNullOrEmpty(entry.Name);
                using var input = directory ? null : entry.Open();
                Write(entry.FullName, directory, entry.Length, input);
            }
        }
        else
        {
            using var compressed = new GZipStream(file, CompressionMode.Decompress);
            using var archive = new TarReader(compressed);
            while (archive.GetNextEntry() is { } entry)
            {
                if (entry.EntryType is not (TarEntryType.Directory or TarEntryType.RegularFile or TarEntryType.V7RegularFile))
                    throw new ManagerException("The release archive contains an unsupported entry.");
                Write(entry.Name, entry.EntryType == TarEntryType.Directory, entry.Length, entry.DataStream);
                if (entry.EntryType != TarEntryType.Directory)
                    File.SetUnixFileMode(OutputPath(entry.Name), UnixFileMode.UserRead | UnixFileMode.UserWrite |
                        UnixFileMode.GroupRead | UnixFileMode.OtherRead |
                        (entry.Mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)));
            }
        }

        void Write(string name, bool directory, long size, Stream? input)
        {
            token.ThrowIfCancellationRequested();
            if (++count > 20_000 || size < 0 || size > ExpandedLimit - total)
                throw new ManagerException("The release archive exceeds its extraction limits.");
            total += size;
            var destination = OutputPath(name);
            if (directory)
            {
                Directory.CreateDirectory(destination);
                return;
            }
            if (input is null || Storage.SamePath(destination, root))
                throw new ManagerException("The release package contains an invalid file.");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            using var target = new FileStream(destination, FileMode.CreateNew);
            var buffer = new byte[64 * 1024];
            while (size > 0)
            {
                token.ThrowIfCancellationRequested();
                var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, size));
                if (read == 0)
                    throw new ManagerException("The release package ended before the file was complete.");
                target.Write(buffer, 0, read);
                size -= read;
            }
            if (input.ReadByte() != -1)
                throw new ManagerException("The release package contains an inconsistent file length.");
        }

        string OutputPath(string name)
        {
            name = name.Replace('\\', '/');
            if (name.StartsWith("./", StringComparison.Ordinal))
                name = name[2..];
            name = name.TrimEnd('/');
            if (name.Length == 0 || name == ".")
                return root;
            if (name.Length > 400 || name.Split('/').Any(part => part is "" or "." or ".." ||
                part.Any(char.IsControl) || part.Trim() != part || part.EndsWith('.') ||
                part.IndexOfAny([':', '*', '?', '<', '>', '|', '"']) >= 0))
                throw new ManagerException("The release package contains an unsafe file path.");
            var path = Storage.SafePath(Path.Combine(root, name));
            if (!Storage.Within(path, root) || Storage.SamePath(path, root))
                throw new ManagerException("The release package contains an unsafe file path.");
            return path;
        }
    }
}
