using System.Text.Json;
using System.Text;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed class Storage
{
    private readonly string[] roots;
    private readonly string backupRoot;
    private readonly string clusterRoot;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    public Storage(ManagerOptions options)
    {
        Data = SafePath(options.DataPath);
        LinuxFirewallZone = options.LinuxFirewallZone;
        LiveBackupSaveDelay = TimeSpan.FromSeconds(Math.Clamp(options.LiveBackupSaveDelaySeconds, 0, 600));
        ShutdownNotice = TimeSpan.FromSeconds(Math.Clamp(options.ShutdownNoticeSeconds, 0, 3600));
        ShutdownSaveDelay = TimeSpan.FromSeconds(Math.Clamp(options.ShutdownSaveDelaySeconds, 0, 600));
        AllowedServerExecutables = options.AllowedServerExecutables.Select(NormalizeExecutable).Distinct(PathComparer).ToArray();
        roots = options.ServerRoots.Length == 0
            ? [Path.Combine(Data, "servers")]
            : options.ServerRoots.Select(Path.GetFullPath).ToArray();
        backupRoot = Path.GetFullPath(options.BackupPath ?? Path.Combine(Data, "backups"));
        clusterRoot = Path.GetFullPath(options.ClusterPath ?? Path.Combine(Data, "clusters"));
        if (roots.Any(root => Within(backupRoot, root) || Within(clusterRoot, root) ||
            Within(root, backupRoot) || Within(root, clusterRoot) || Within(Data, root)))
            throw new InvalidOperationException("Server roots, backup storage and cluster storage must use separate directories.");
        if (OperatingSystem.IsWindows())
            Directory.CreateDirectory(Data);
        else
            Directory.CreateDirectory(Data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public string Data { get; }
    internal string? LinuxFirewallZone { get; }
    internal TimeSpan LiveBackupSaveDelay { get; }
    internal TimeSpan ShutdownNotice { get; }
    internal TimeSpan ShutdownSaveDelay { get; }
    public IReadOnlyList<string> AllowedServerExecutables { get; }
    private static StringComparer PathComparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public string ApproveExecutable(string? value)
    {
        if (string.IsNullOrEmpty(value))
            return "";
        var name = NormalizeExecutable(value);
        return AllowedServerExecutables.FirstOrDefault(entry => PathComparer.Equals(name, entry))
            ?? throw new ManagerException("Select a server executable allowed by the host.");
    }

    public static string ResolveExecutable(string root, string relative)
    {
        var path = SafePath(Path.Combine(root, NormalizeExecutable(relative)));
        if (!Within(path, root) || SamePath(path, root))
            throw new ManagerException("The executable must be inside the installation directory.");
        return path;
    }

    private static string NormalizeExecutable(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 512 || value.Any(char.IsControl))
            throw new ManagerException("Enter a valid executable path relative to the installation.");
        var relative = value.Replace('\\', '/');
        var components = relative.Split('/');
        if (components.Any(part => part is "" or "." or ".." || part.IndexOfAny([':', '*', '?', '<', '>', '|', '"']) >= 0 ||
            part.Trim() != part || part.EndsWith('.')))
            throw new ManagerException("Enter a valid executable path relative to the installation.");
        if (OperatingSystem.IsWindows() && !relative.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ManagerException("Select a Windows .exe server binary.");
        return relative;
    }
    public string DefaultDirectory(Guid id) => Path.Combine(roots[0], id.ToString("N"));
    public string Backups(Guid id) => SafePath(Path.Combine(backupRoot, id.ToString("N")));
    public string Cluster(string id) => SafePath(Path.Combine(clusterRoot, id));

    public string ServerDirectory(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathFullyQualified(value))
            throw new ManagerException("Enter an absolute installation directory.");
        var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
        if (!roots.Any(root => Within(full, root) && !SamePath(full, root)))
            throw new ManagerException("Choose a directory inside a configured server root.");
        return SafePath(full);
    }

    public static bool Within(string path, string root)
    {
        var relative = Path.GetRelativePath(root, path);
        return relative != ".." && !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal) &&
            !Path.IsPathRooted(relative);
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    public static string SafePath(string path)
    {
        var full = Path.GetFullPath(path);
        for (string? current = full; current != null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    throw new ManagerException("Symbolic links and junctions are unsupported in managed paths.");
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
        return full;
    }

    public static T? Read<T>(string path) where T : class =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json) : null;

    public static void Save<T>(string path, T value) => Write(path, JsonSerializer.Serialize(value, Json));

    public static void Write(string path, string value, Encoding? encoding = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var streamOptions = new FileStreamOptions
            {
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Options = FileOptions.WriteThrough
            };
            if (!OperatingSystem.IsWindows())
                streamOptions.UnixCreateMode = File.Exists(path) ? File.GetUnixFileMode(path) :
                    UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var stream = new FileStream(temp, streamOptions))
            using (var writer = new StreamWriter(stream, encoding ?? new UTF8Encoding(false)))
                writer.Write(value);
            if (OperatingSystem.IsWindows() && File.Exists(path))
                File.Replace(temp, path, null);
            else
                File.Move(temp, path, true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}



