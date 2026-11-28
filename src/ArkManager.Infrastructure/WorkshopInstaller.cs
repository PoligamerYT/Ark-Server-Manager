using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed class WorkshopInstaller(SteamTools tools)
{
    private const uint PackageTag = 0x9E2A83C1;

    public static string[] Parse(string? value)
    {
        var ids = (value ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (ids.Length > 200 || ids.Any(id => !ulong.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
                || number == 0 || number.ToString(CultureInfo.InvariantCulture) != id) ||
            ids.Distinct().Count() != ids.Length)
            throw new ManagerException("Enter up to 200 distinct numeric Workshop IDs in load order.");
        return ids;
    }

    public bool Installed(string root, string id)
    {
        var mods = Path.Combine(root, "ShooterGame", "Content", "Mods");
        return Directory.Exists(Storage.SafePath(Path.Combine(mods, id))) &&
            File.Exists(Storage.SafePath(Path.Combine(mods, id + ".mod")));
    }

    public DateTimeOffset? InstalledAt(string root, string id)
    {
        if (!Installed(root, id)) return null;
        var descriptor = Storage.SafePath(Path.Combine(root, "ShooterGame", "Content", "Mods", id + ".mod"));
        return File.GetLastWriteTimeUtc(descriptor);
    }

    public string? ReadMap(string root, string id)
    {
        if (!Installed(root, id))
            return null;
        var descriptor = Storage.SafePath(Path.Combine(root, "ShooterGame", "Content", "Mods", id + ".mod"));
        using var reader = new BinaryReader(File.OpenRead(descriptor));
        if (reader.ReadUInt64().ToString(CultureInfo.InvariantCulture) != id)
            throw new ManagerException("The Workshop map descriptor does not match its item ID.");
        ReadString(reader);
        ReadString(reader);
        return ReadCount(reader, 2048) > 0 ? ReadString(reader) : null;
    }

    public async Task InstallAsync(string root, string[] ids, Action<string, int?> report, CancellationToken token,
        int gameApp = ServerProfile.SurvivalEvolvedApp)
    {
        if (ids.Length == 0)
            throw new ManagerException("Set at least one Workshop ID before downloading.");
        var executable = tools.Resolve();
        await tools.Gate.WaitAsync(token);
        try
        {
            for (var index = 0; index < ids.Length; index++)
            {
                var id = ids[index];
                report("Downloading Workshop item " + id, index * 100 / ids.Length);
                var output = await DownloadAsync(executable, gameApp.ToString(CultureInfo.InvariantCulture), id, token);
                InstallItem(root, output, id, token);
                report("Installed Workshop item " + id, (index + 1) * 100 / ids.Length);
            }
        }
        finally
        {
            tools.Gate.Release();
        }
    }

    private static async Task<string> DownloadAsync(string executable, string appId, string id, CancellationToken token)
    {
        var info = ArkPlatform.Command(executable);
        info.RedirectStandardOutput = true;
        info.RedirectStandardError = true;
        foreach (var argument in new[] { "+login", "anonymous", "+workshop_download_item", appId, id,
                     "validate", "+quit" })
            info.ArgumentList.Add(argument);
        using var process = Process.Start(info) ?? throw new ManagerException("SteamCMD did not start.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(token);
        }
        catch (OperationCanceledException)
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            await Task.WhenAll(stdout, stderr);
            throw;
        }
        var output = string.Join("\n", await Task.WhenAll(stdout, stderr));
        var match = System.Text.RegularExpressions.Regex.Match(output,
            $"""Success\. Downloaded item {id}\s+to "([^"]+)" """.TrimEnd(),
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (process.ExitCode != 0 || !match.Success || !Path.IsPathFullyQualified(match.Groups[1].Value))
            throw new ManagerException($"SteamCMD did not download Workshop item {id}. Check Steam availability and access for this item.");
        var directory = Storage.SafePath(match.Groups[1].Value);
        var parent = Path.GetDirectoryName(directory);
        if (Path.GetFileName(directory) != id || Path.GetFileName(parent) != appId ||
            Path.GetFileName(Path.GetDirectoryName(parent)) != "content")
            throw new ManagerException("SteamCMD returned an unexpected Workshop cache path.");
        return directory;
    }

    private static void InstallItem(string root, string workshop, string id, CancellationToken token)
    {
        var cooked = Path.Combine(workshop, OperatingSystem.IsWindows() ? "WindowsNoEditor" : "LinuxNoEditor");
        if (!Directory.Exists(cooked))
        {
            cooked = Path.Combine(workshop, "WindowsNoEditor");
            if (!Directory.Exists(cooked))
                cooked = workshop;
        }

        var infoPath = Path.Combine(workshop, "mod.info");
        if (!File.Exists(infoPath))
            infoPath = Path.Combine(cooked, "mod.info");
        if (!File.Exists(infoPath))
            throw new ManagerException("The Workshop item has no ARK mod.info file.");

        string[] maps;
        using (var reader = new BinaryReader(File.OpenRead(Storage.SafePath(infoPath))))
        {
            ReadString(reader);
            maps = new string[ReadCount(reader, 2048)];
            for (var i = 0; i < maps.Length; i++)
                maps[i] = ReadString(reader);
        }

        var metadata = new Dictionary<string, string>();
        var metaPath = Path.Combine(workshop, "modmeta.info");
        if (!File.Exists(metaPath))
            metaPath = Path.Combine(cooked, "modmeta.info");
        if (File.Exists(metaPath))
        {
            using var reader = new BinaryReader(File.OpenRead(Storage.SafePath(metaPath)));
            var count = ReadCount(reader, 2048);
            for (var i = 0; i < count; i++)
                metadata[ReadString(reader)] = ReadString(reader);
        }

        var mods = Storage.SafePath(Path.Combine(root, "ShooterGame", "Content", "Mods"));
        var destination = Storage.SafePath(Path.Combine(mods, id));
        var descriptor = Storage.SafePath(destination + ".mod");
        var staging = Path.Combine(mods, ".stage-" + Guid.NewGuid().ToString("N"));
        var archived = Path.Combine(mods, ".previous-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var file in BackupStore.Walk(cooked).Where(File.Exists))
            {
                token.ThrowIfCancellationRequested();
                if (file.EndsWith(".uncompressed_size", StringComparison.OrdinalIgnoreCase))
                    continue;
                var relative = Path.GetRelativePath(cooked, file);
                var target = Path.Combine(staging, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                if (file.EndsWith(".z", StringComparison.OrdinalIgnoreCase))
                    Expand(file, target[..^2], token);
                else
                    File.Copy(file, target);
                if (metadata.Count == 0 && Path.GetFileName(file).Contains("PrimalGameData", StringComparison.OrdinalIgnoreCase))
                    metadata["ModType"] = "1";
            }

            using (var writer = new BinaryWriter(File.Create(staging + ".mod")))
            {
                writer.Write(ulong.Parse(id, CultureInfo.InvariantCulture));
                WriteString(writer, "ModName");
                WriteString(writer, "");
                writer.Write(maps.Length);
                foreach (var map in maps)
                    WriteString(writer, map);
                writer.Write(4280483635u);
                writer.Write(2);
                writer.Write((byte)(metadata.ContainsKey("ModType") ? 1 : 0));
                writer.Write(metadata.Count);
                foreach (var pair in metadata)
                {
                    WriteString(writer, pair.Key);
                    WriteString(writer, pair.Value);
                }
            }
            token.ThrowIfCancellationRequested();
            var hadDirectory = Directory.Exists(destination);
            if (hadDirectory)
            {
                foreach (var child in BackupStore.Walk(destination))
                    Storage.SafePath(child);
                Directory.Move(destination, archived);
            }
            try
            {
                Directory.Move(staging, destination);
                File.Move(staging + ".mod", descriptor, overwrite: true);
            }
            catch
            {
                if (Directory.Exists(destination))
                    Directory.Move(destination, staging);
                if (hadDirectory)
                    Directory.Move(archived, destination);
                throw;
            }
            if (hadDirectory)
                Directory.Delete(archived, recursive: true);
        }
        finally
        {
            if (Directory.Exists(staging))
                Directory.Delete(staging, recursive: true);
            File.Delete(staging + ".mod");
        }
    }

    private static int ReadCount(BinaryReader reader, int max)
    {
        var count = reader.ReadInt32();
        if (count < 0 || count > max)
            throw new ManagerException("The Workshop item contains invalid metadata.");
        return count;
    }

    private static string ReadString(BinaryReader reader)
    {
        var size = reader.ReadInt32();
        if (size is < -32768 or > 65536)
            throw new ManagerException("The Workshop metadata contains an invalid string size.");
        var bytes = new byte[size < 0 ? -size * 2 : size];
        reader.BaseStream.ReadExactly(bytes);
        return (size < 0 ? Encoding.Unicode : Encoding.UTF8).GetString(bytes).TrimEnd('\0');
    }

    private static void WriteString(BinaryWriter writer, string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        writer.Write(bytes.Length + 1);
        writer.Write(bytes);
        writer.Write((byte)0);
    }

    private static void Expand(string source, string destination, CancellationToken token)
    {
        using var reader = new BinaryReader(File.OpenRead(source));
        if (reader.ReadUInt64() != PackageTag)
            throw new ManagerException("The Workshop item uses an unrecognized compression format.");
        var blockSize = reader.ReadInt64();
        if (blockSize == PackageTag)
            blockSize = 131072;
        var compressed = reader.ReadInt64();
        var uncompressed = reader.ReadInt64();
        if (blockSize is < 1 or > 8_388_608 || uncompressed < 0 || compressed < 0 ||
            compressed > reader.BaseStream.Length || uncompressed / blockSize > 1_000_000)
            throw new ManagerException("The Workshop item has an invalid compression header.");
        var count = (int)((uncompressed + blockSize - 1) / blockSize);
        var blocks = new (int Input, int Output)[count];
        for (var i = 0; i < count; i++)
        {
            var input = reader.ReadInt64();
            var output = reader.ReadInt64();
            if (input is < 1 or > 16_777_216 || output != Math.Min(blockSize, uncompressed - i * blockSize))
                throw new ManagerException("The Workshop item has an invalid compressed block.");
            blocks[i] = ((int)input, (int)output);
        }
        using var file = new FileStream(destination, FileMode.CreateNew);
        var decoded = new byte[(int)blockSize];
        foreach (var block in blocks)
        {
            token.ThrowIfCancellationRequested();
            var data = reader.ReadBytes(block.Input);
            if (data.Length != block.Input)
                throw new EndOfStreamException();
            using var payload = new MemoryStream(data);
            using var inflater = new ZLibStream(payload, CompressionMode.Decompress);
            inflater.ReadExactly(decoded.AsSpan(0, block.Output));
            if (inflater.ReadByte() != -1)
                throw new ManagerException("The Workshop item expanded beyond its declared size.");
            file.Write(decoded, 0, block.Output);
        }
    }
}


