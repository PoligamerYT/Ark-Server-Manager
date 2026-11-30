using System.IO.Compression;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed class BackupStore(Storage storage)
{
    public IReadOnlyList<BackupInfo> List(Guid id)
    {
        var path = storage.Backups(id);
        return Directory.Exists(path)
            ? new DirectoryInfo(path).EnumerateFiles("*.zip")
                .Where(file => !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
                .OrderByDescending(file => file.Name)
                .Select(file => new BackupInfo(file.Name, file.LastWriteTimeUtc, file.Length)).ToArray()
            : [];
    }

    public async Task CreateAsync(ServerProfile profile, string saved, Action<string, int?> report, CancellationToken token)
    {
        if (!Directory.Exists(saved))
            throw new ManagerException("This installation does not have a Saved directory.");
        var files = Walk(saved).Where(File.Exists).ToArray();
        var root = storage.Backups(profile.Id);
        Directory.CreateDirectory(root);
        var name = DateTimeOffset.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff") + ".zip";
        var temp = Path.Combine(root, name + ".partial");
        try
        {
            await using (var stream = File.Create(temp))
            using (var zip = new ZipArchive(stream, ZipArchiveMode.Create))
            {
                for (var i = 0; i < files.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var file = Storage.SafePath(files[i]);
                    var relative = Path.GetRelativePath(saved, file).Replace(Path.DirectorySeparatorChar, '/');
                    var entry = zip.CreateEntry(relative, CompressionLevel.Fastest);
                    await using var input = File.OpenRead(file);
                    await using var output = entry.Open();
                    await input.CopyToAsync(output, token);
                    var before = i * 100 / files.Length;
                    var after = (i + 1) * 100 / files.Length;
                    if (after != before)
                        report("Archiving save data", after);
                }
            }
            File.Move(temp, Path.Combine(root, name));
        }
        finally
        {
            File.Delete(temp);
        }
        foreach (var old in List(profile.Id).Skip(profile.RetainBackups))
            File.Delete(Storage.SafePath(Path.Combine(root, old.Name)));
    }

    public async Task RestoreAsync(ServerProfile profile, string saved, string name,
        Action<string, int?> report, CancellationToken token)
    {
        if (!List(profile.Id).Any(backup => backup.Name == name))
            throw new ManagerException("The selected backup was not found.");
        Recover(saved);
        var archive = Storage.SafePath(Path.Combine(storage.Backups(profile.Id), name));
        var stage = saved + ".restore-" + Guid.NewGuid().ToString("N");
        var previous = saved + ".previous-" + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            using (var zip = ZipFile.OpenRead(archive))
            {
                var entries = zip.Entries.Where(entry => entry.Name.Length > 0)
                    .Select(entry => (Entry: entry, Relative: ArchivePath(entry))).ToArray();
                var world = WorldName(profile) + ".ark";
                var folder = SaveFolder(profile) + "/";
                var legacy = entries.Any(entry => EntryEquals(entry.Relative, world)) &&
                    (Path.GetFileNameWithoutExtension(name).StartsWith(WorldName(profile) + "_", StringComparison.OrdinalIgnoreCase) ||
                     entries.Any(entry => !entry.Relative.Contains('/') && IsCharacterData(entry.Relative)));
                if (legacy)
                {
                    var hasSaveGames = entries.Any(entry => entry.Relative.StartsWith("SaveGames/", StringComparison.OrdinalIgnoreCase));
                    if (Directory.Exists(saved))
                        await CopyUnaffectedSaveFilesAsync(saved, stage, folder, world, hasSaveGames, token);
                    entries = entries.Where(entry => entry.Relative.StartsWith("SaveGames/", StringComparison.OrdinalIgnoreCase) ||
                        IsLegacyWorldFile(entry.Relative, world)).Select(entry =>
                            (entry.Entry, entry.Relative.StartsWith("SaveGames/", StringComparison.OrdinalIgnoreCase)
                                ? "SaveGames/" + entry.Relative["SaveGames/".Length..]
                                : folder + (EntryEquals(entry.Relative, world) ? world : entry.Relative))).ToArray();
                }
                for (var i = 0; i < entries.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var (entry, relative) = entries[i];
                    var target = Path.GetFullPath(Path.Combine(stage, relative));
                    if (!Storage.Within(target, stage))
                        throw new ManagerException("A backup entry does not belong to the save directory.");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    await using var source = entry.Open();
                    await using var destination = new FileStream(target, FileMode.CreateNew);
                    await source.CopyToAsync(destination, token);
                    if ((i + 1) * 100 / entries.Length != i * 100 / entries.Length)
                        report("Extracting backup", (i + 1) * 100 / entries.Length);
                }
            }

            token.ThrowIfCancellationRequested();
            var journal = saved + ".restore.json";
            Storage.Save(journal, new RestoreJournal(Path.GetFileName(stage), Path.GetFileName(previous)));
            var hadOriginal = Directory.Exists(saved);
            if (hadOriginal)
                Directory.Move(saved, previous);
            try
            {
                Directory.Move(stage, saved);
            }
            catch
            {
                if (hadOriginal)
                    Directory.Move(previous, saved);
                File.Delete(journal);
                throw;
            }
            File.Delete(journal);
            if (hadOriginal)
                report("Previous save data retained in " + Path.GetFileName(previous), null);
        }
        finally
        {
            if (Directory.Exists(stage))
                Directory.Delete(stage, recursive: true);
        }
    }

    private static string ArchivePath(ZipArchiveEntry entry)
    {
        var path = entry.FullName.Replace('\\', '/');
        if (path.Split('/').Any(part => part is "" or "." or ".." || part.Contains(':') ||
            (OperatingSystem.IsWindows() && (part.EndsWith(' ') || part.EndsWith('.')))))
            throw new ManagerException("The backup contains an invalid file path.");
        return path;
    }

    private static async Task CopyUnaffectedSaveFilesAsync(string saved, string stage, string folder,
        string world, bool replaceSaveGames, CancellationToken token)
    {
        foreach (var path in Walk(saved))
        {
            token.ThrowIfCancellationRequested();
            var relative = Path.GetRelativePath(saved, path).Replace(Path.DirectorySeparatorChar, '/');
            if ((replaceSaveGames && relative.StartsWith("SaveGames/", StringComparison.OrdinalIgnoreCase)) ||
                (relative.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && IsLegacyWorldFile(relative[folder.Length..], world)))
                continue;
            var target = Path.Combine(stage, relative);
            if (Directory.Exists(path))
            {
                Directory.CreateDirectory(target);
                continue;
            }
            await using var input = File.OpenRead(path);
            await using var output = new FileStream(target, FileMode.CreateNew);
            await input.CopyToAsync(output, token);
        }
    }

    private static bool EntryEquals(string value, string expected) => value.Equals(expected, StringComparison.OrdinalIgnoreCase);
    private static bool IsLegacyWorldFile(string path, string world) =>
        !path.Contains('/') && (EntryEquals(path, world) || IsCharacterData(path));

    public IReadOnlyList<WorldSnapshot> WorldSnapshots(ServerProfile profile, string saved)
    {
        var root = Storage.SafePath(Path.Combine(saved, SaveFolder(profile)));
        if (!Directory.Exists(root))
            return [];
        var prefix = WorldName(profile) + "_";
        return new DirectoryInfo(root).EnumerateFiles()
            .Where(file => file.Name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                file.Extension.Equals(".ark", StringComparison.OrdinalIgnoreCase) &&
                !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .Select(file => new WorldSnapshot(file.Name, file.LastWriteTimeUtc, file.Length)).ToArray();
    }

    public async Task RestoreWorldAsync(ServerProfile profile, string saved, string name, bool fromArchive,
        Action<string, int?> report, CancellationToken token)
    {
        Recover(saved);
        var folder = SaveFolder(profile);
        var map = WorldName(profile);
        var mapName = map + ".ark";
        var destination = Storage.SafePath(Path.Combine(saved, folder, mapName));
        if (!fromArchive)
        {
            if (!WorldSnapshots(profile, saved).Any(snapshot => snapshot.Name == name))
                throw new ManagerException("The selected world snapshot was not found.");
            await using var source = File.OpenRead(Storage.SafePath(Path.Combine(saved, folder, name)));
            await ReplaceWorldAsync(source, destination, map, report, token);
            return;
        }

        if (!List(profile.Id).Any(backup => backup.Name == name))
            throw new ManagerException("The selected backup was not found.");
        using var zip = ZipFile.OpenRead(Storage.SafePath(Path.Combine(storage.Backups(profile.Id), name)));
        var entry = FindWorldEntry(zip, folder + "/" + mapName) ?? FindWorldEntry(zip, mapName)
            ?? throw new ManagerException("The archive does not contain the selected map's world save.");
        await using var stream = entry.Open();
        await ReplaceWorldAsync(stream, destination, map, report, token);
    }

    private static ZipArchiveEntry? FindWorldEntry(ZipArchive archive, string path)
    {
        var matches = archive.Entries.Where(entry =>
            entry.FullName.Replace('\\', '/').Equals(path, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length > 1
            ? throw new ManagerException("The archive has multiple entries for the selected map.")
            : matches.FirstOrDefault();
    }

    private static async Task ReplaceWorldAsync(Stream source, string target, string map,
        Action<string, int?> report, CancellationToken token)
    {
        var directory = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(directory);
        var temporary = target + "." + Guid.NewGuid().ToString("N") + ".partial";
        var previous = Path.Combine(directory, map + "_before-restore-" + Guid.NewGuid().ToString("N") + ".ark");
        try
        {
            await using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                await source.CopyToAsync(output, token);
                if (output.Length == 0)
                    throw new ManagerException("The selected world file is empty.");
                await output.FlushAsync(token);
            }
            token.ThrowIfCancellationRequested();
            var hadOriginal = File.Exists(target);
            if (hadOriginal)
                File.Replace(temporary, target, previous);
            else
                File.Move(temporary, target);
            if (hadOriginal)
                report("Previous world retained as " + Path.GetFileName(previous), null);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    internal static string SaveFolder(ServerProfile profile)
    {
        var folder = profile.SaveDirectoryName.Length == 0 ? "SavedArks" : profile.SaveDirectoryName;
        return profile.ProceduralMapName.Length == 0 ? folder : folder + "/PGArks/" + profile.ProceduralMapName;
    }

    internal static string WorldName(ServerProfile profile) =>
        profile.ProceduralMapName.Length == 0 ? profile.Map : profile.ProceduralMapName + "_V2";

    private static bool IsCharacterData(string filename) =>
        Path.GetExtension(filename).ToLowerInvariant() is ".arkprofile" or ".arktribe" or ".arktributetribe";

    public static void Recover(string saved)
    {
        var journal = Storage.SafePath(saved + ".restore.json");
        var state = Storage.Read<RestoreJournal>(journal);
        if (state is null)
            return;
        var parent = Path.GetDirectoryName(saved)!;
        var stage = Resolve(state.Stage, "Saved.restore-");
        var previous = Resolve(state.Previous, "Saved.previous-");
        if (!Directory.Exists(saved) && Directory.Exists(previous))
            Directory.Move(previous, saved);
        if (Directory.Exists(stage))
        {
            Walk(stage).ToArray();
            Directory.Delete(stage, recursive: true);
        }
        File.Delete(journal);

        string Resolve(string name, string prefix)
        {
            if (name is null || !name.StartsWith(prefix, StringComparison.Ordinal) ||
                !Guid.TryParseExact(name[prefix.Length..], "N", out _))
                throw new ManagerException("The restore journal is invalid. Inspect it before operating on this server.");
            return Storage.SafePath(Path.Combine(parent, name));
        }
    }

    private sealed record RestoreJournal(string Stage, string Previous);

    internal static IEnumerable<string> Walk(string path)
    {
        foreach (var entry in Directory.EnumerateFileSystemEntries(Storage.SafePath(path)))
        {
            Storage.SafePath(entry);
            yield return entry;
            if (Directory.Exists(entry))
                foreach (var child in Walk(entry))
                    yield return child;
        }
    }
}



