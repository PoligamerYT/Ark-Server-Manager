using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using ArkManager.Core;
using Microsoft.Win32.SafeHandles;

namespace ArkManager.Infrastructure;

internal static class ServerConsoleLog
{
    private const int TailBytes = 48_000;
    private const int CaptureLimit = 2_000_000;
    private const int OpenNonBlocking = 0x800;
    private const int OpenCloseOnExec = 0x80000;

    [DllImport("libc", EntryPoint = "open")]
    private static extern int OpenReadOnly([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    public static async Task CaptureAsync(Process process, string path, Action onReady)
    {
        StreamWriter? writer = null;
        var gate = new object();
        try
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                writer = new StreamWriter(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete))
                { AutoFlush = true };
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }

            await Task.WhenAll(DrainAsync(process.StandardOutput), DrainAsync(process.StandardError));
        }
        catch (InvalidOperationException) { }
        finally { CloseWriter(); }

        async Task DrainAsync(StreamReader reader)
        {
            try
            {
                while (await reader.ReadLineAsync() is { } line)
                {
                    if (StartupComplete(line)) onReady();
                    lock (gate)
                    {
                        if (writer is null) continue;
                        try
                        {
                            if (writer.BaseStream.Length >= CaptureLimit)
                            {
                                writer.BaseStream.SetLength(0);
                                writer.BaseStream.Position = 0;
                            }
                            writer.WriteLine(Redact(line));
                        }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { CloseWriter(); }
                    }
                }
            }
            catch (Exception error) when (error is IOException or InvalidOperationException) { }
        }

        void CloseWriter()
        {
            try { writer?.Dispose(); }
            catch (IOException) { }
            finally { writer = null; }
        }
    }

    public static async Task<string> ReadAsync(string captured, string native, DateTime? started, CancellationToken token)
    {
        var nativeUpdated = File.GetLastWriteTimeUtc(native);
        var capturedUpdated = File.GetLastWriteTimeUtc(captured);
        var nativeTail = await ReadTailAsync(native, token);
        var capturedTail = await ReadTailAsync(captured, token);
        if (started is not { } start)
        {
            var newest = nativeUpdated >= capturedUpdated ? nativeTail : capturedTail;
            var other = nativeUpdated >= capturedUpdated ? capturedTail : nativeTail;
            return Redacted(newest.Length > 0 ? newest : other);
        }
        if (nativeUpdated < start && !nativeTail.Split('\n').Any(line => IsFromRun(line, start)))
            nativeTail = "";
        if (nativeTail.Length == 0) return Redacted(capturedTail);
        if (capturedTail.Length == 0) return Redacted(nativeTail);

        var nativeLines = nativeTail.Split('\n').Select(line => line.TrimEnd('\r')).ToHashSet(StringComparer.Ordinal);
        var extra = capturedTail.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length > 0 && !nativeLines.Contains(line));
        return string.Join('\n', extra.Select(Redact).Append(Redacted(nativeTail)));
    }

    public static async Task<bool> StartupCompleteAsync(string path, DateTime started)
    {
        var tail = await ReadTailAsync(path, CancellationToken.None);
        return tail.Split('\n').Any(line => StartupComplete(line) && IsFromRun(line, started));
    }

    public static async Task<string> ReadGameLogAsync(string directory, int pid, DateTime started, CancellationToken token)
    {
        try
        {
            var pattern = FormattableString.Invariant($"ServerGame.{pid}.*.log");
            var recent = new DirectoryInfo(directory).EnumerateFiles(pattern)
                .Where(file => (file.Attributes & FileAttributes.ReparsePoint) == 0 && file.LastWriteTimeUtc >= started)
                .OrderByDescending(file => file.LastWriteTimeUtc).FirstOrDefault();
            return recent is null ? "" : Redacted(await ReadTailAsync(Storage.SafePath(recent.FullName), token));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ManagerException) { return ""; }
    }

    private static bool IsFromRun(string line, DateTime started) => line.Length > 25 && line[0] == '[' && line[24] == ']' &&
        DateTime.TryParseExact(line.AsSpan(1, 23), "yyyy.MM.dd-HH.mm.ss:fff", CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var timestamp) && timestamp >= started;

    private static string Redacted(string value) => string.Join('\n', value.Split('\n').Select(Redact));

    private static bool StartupComplete(string line)
    {
        const string marker = "Full Startup:";
        var message = line.AsSpan().TrimStart();
        var frame = message.LastIndexOf(']');
        if (frame >= 0) message = message[(frame + 1)..].TrimStart();
        return message.StartsWith(marker, StringComparison.Ordinal) && message.Contains("seconds", StringComparison.Ordinal);
    }

    private static async Task<string> ReadTailAsync(string path, CancellationToken token)
    {
        try
        {
            // Unreal can hold an exclusive flock on live logs. A read-only Linux descriptor
            // can read the bytes on disk without taking .NET's conflicting shared flock.
            using var handle = OperatingSystem.IsLinux()
                ? new SafeFileHandle((nint)OpenReadOnly(path, OpenNonBlocking | OpenCloseOnExec), ownsHandle: true)
                : File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (handle.IsInvalid)
                return "";
            await using var stream = new FileStream(handle, FileAccess.Read);
            stream.Seek(Math.Max(0, stream.Length - TailBytes), SeekOrigin.Begin);
            var truncated = stream.Position != 0;
            using var reader = new StreamReader(stream);
            if (truncated) await reader.ReadLineAsync(token);
            var buffer = new char[TailBytes];
            var read = await reader.ReadBlockAsync(buffer.AsMemory(), token);
            return new string(buffer, 0, read);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return ""; }
    }

    internal static string Redact(string line) => line.Contains("Password=", StringComparison.OrdinalIgnoreCase)
        ? "[Log line omitted because it contains a password.]" : line;
}
