using System.Buffers.Binary;
using System.Text;

namespace ArkManager.Infrastructure;

public sealed record SavedPlayer(string AccountId, string? PlayerName, string? CharacterName, ulong? CharacterId,
    int? Level, int? TribeId, DateTimeOffset Updated);
public sealed record SavedTribe(string FilenameId, int? Id, string? Name, uint? OwnerId, DateTimeOffset Updated);
public sealed record SaveDirectoryIndex(IReadOnlyList<SavedPlayer> Players, IReadOnlyList<SavedTribe> Tribes, int Unreadable, bool Truncated);

internal static class SaveDirectoryReader
{
    private const int MaximumFileSize = 16 * 1024 * 1024;
    private const int MaximumFiles = 1000;

    public static async Task<SaveDirectoryIndex> ReadAsync(string directory, CancellationToken token)
    {
        if (!Directory.Exists(directory))
            return new([], [], 0, false);

        var files = new DirectoryInfo(directory).EnumerateFiles()
            .Where(file => file.Extension.Equals(".arkprofile", StringComparison.OrdinalIgnoreCase) ||
                file.Extension.Equals(".arktribe", StringComparison.OrdinalIgnoreCase))
            .Where(file => !file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .OrderByDescending(file => file.LastWriteTimeUtc).Take(MaximumFiles + 1).ToArray();
        var players = new List<SavedPlayer>();
        var tribes = new List<SavedTribe>();
        var unreadable = 0;
        foreach (var file in files.Take(MaximumFiles))
        {
            token.ThrowIfCancellationRequested();
            byte[] bytes;
            try
            {
                var path = Storage.SafePath(file.FullName);
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                    4096, FileOptions.Asynchronous | FileOptions.SequentialScan);
                if (stream.Length > MaximumFileSize)
                {
                    unreadable++;
                    continue;
                }
                bytes = new byte[checked((int)stream.Length)];
                await stream.ReadExactlyAsync(bytes, token);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                unreadable++;
                continue;
            }

            var id = Path.GetFileNameWithoutExtension(file.Name);
            var tribeId = Int32(bytes, "TribeId"u8) ?? Int32(bytes, "TribeID"u8);
            if (file.Extension.Equals(".arkprofile", StringComparison.OrdinalIgnoreCase))
            {
                var characterId = Field(bytes, "PlayerDataID"u8, "UInt64Property"u8);
                var level = Field(bytes, "CharacterStatusComponent_ExtraCharacterLevel"u8, "UInt16Property"u8);
                players.Add(new(id, String(bytes, "PlayerName"u8), String(bytes, "PlayerCharacterName"u8),
                    characterId.Length == 8 ? BinaryPrimitives.ReadUInt64LittleEndian(characterId) : null,
                    level.Length == 2 ? 1 + BinaryPrimitives.ReadUInt16LittleEndian(level) : null,
                    tribeId, file.LastWriteTimeUtc));
            }
            else
            {
                var owner = Field(bytes, "OwnerPlayerDataID"u8, "UInt32Property"u8);
                tribes.Add(new(id, tribeId, String(bytes, "TribeName"u8),
                    owner.Length == 4 ? BinaryPrimitives.ReadUInt32LittleEndian(owner) : null, file.LastWriteTimeUtc));
            }
        }
        return new(players, tribes, unreadable, files.Length > MaximumFiles);
    }

    private static int? Int32(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> name)
    {
        var value = Field(bytes, name, "IntProperty"u8);
        return value.Length == 4 ? BinaryPrimitives.ReadInt32LittleEndian(value) : null;
    }

    private static string? String(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> name)
    {
        var value = Field(bytes, name, "StrProperty"u8);
        if (value.Length < 5)
            return null;
        var units = BinaryPrimitives.ReadInt32LittleEndian(value);
        if (units is 0 or < -4096 or > 4096)
            return null;
        var unitSize = units < 0 ? 2 : 1;
        var size = Math.Abs(units) * unitSize;
        if (size > value.Length - 4)
            return null;
        var text = value.Slice(4, size);
        if (text[^1] != 0 || (unitSize == 2 && text[^2] != 0))
            return null;
        return (unitSize == 2 ? Encoding.Unicode : Encoding.UTF8).GetString(text[..^unitSize]);
    }

    private static ReadOnlySpan<byte> Field(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> name, ReadOnlySpan<byte> type)
    {
        var offset = 0;
        while (offset < bytes.Length)
        {
            var hit = bytes[offset..].IndexOf(name);
            if (hit < 0)
                break;
            var index = offset + hit;
            offset = index + name.Length;
            var typeStart = offset + 5;
            var sizeStart = typeStart + type.Length + 1;
            if (index < 4 || sizeStart > bytes.Length - 8 ||
                BinaryPrimitives.ReadInt32LittleEndian(bytes[(index - 4)..]) != name.Length + 1 ||
                bytes[offset] != 0 || BinaryPrimitives.ReadInt32LittleEndian(bytes[(offset + 1)..]) != type.Length + 1 ||
                !bytes.Slice(typeStart, type.Length).SequenceEqual(type) || bytes[sizeStart - 1] != 0)
                continue;
            var size = BinaryPrimitives.ReadInt32LittleEndian(bytes[sizeStart..]);
            var payload = sizeStart + 8;
            if (size >= 0 && size <= bytes.Length - payload)
                return bytes.Slice(payload, size);
        }
        return [];
    }
}
