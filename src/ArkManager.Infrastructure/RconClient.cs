using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using ArkManager.Core;

namespace ArkManager.Infrastructure;

public sealed record RconPlayer(string Name, string SteamId);

public sealed class RconClient
{
    public static RconPlayer[] ParsePlayers(string reply) =>
        Regex.Matches(reply, @"(?m)^\s*\d+\.\s*(.*),\s*(\d{17})\s*$", RegexOptions.NonBacktracking)
            .Select(match => new RconPlayer(match.Groups[1].Value.Trim(), match.Groups[2].Value)).ToArray();

    internal static int? CountPlayers(string reply)
    {
        if (reply.Trim().TrimEnd('.').Equals("No Players Connected", StringComparison.OrdinalIgnoreCase)) return 0;
        var count = Regex.Count(reply, @"(?m)^[ \t]*\d+\.[ \t]*[^\r\n]+,[ \t]*[^\s,]+[ \t\r]*$", RegexOptions.NonBacktracking);
        return count > 0 ? count : null;
    }

    public Task<string> SendAsync(int port, string password, string command, CancellationToken cancellationToken) =>
        SendAsync(IPAddress.Loopback, port, password, command, cancellationToken);

    public async Task<string> SendAsync(IPAddress address, int port, string password, string command, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(password) || string.IsNullOrWhiteSpace(command) ||
            command.Length > 4096 || command.Any(char.IsControl))
            throw new ManagerException("Configure an administrator password and enter a single RCON command.");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        var token = timeout.Token;
        using var client = new TcpClient();
        await client.ConnectAsync(address, port, token);
        await using var stream = client.GetStream();
        await SendPacket(stream, 1, 3, password, token);
        var auth = await ReadPacket(stream, token);
        if (auth.Type == 0 && auth.Id == 1)
            auth = await ReadPacket(stream, token);
        if (auth.Id != 1 || auth.Type != 2)
            throw new ManagerException("The server rejected RCON authentication.");

        await SendPacket(stream, 2, 2, command, token);
        using var response = new MemoryStream();
        await AppendReply(await ReadPacket(stream, token));
        while (await ReadContinuation(stream, token) is { } next)
            await AppendReply(next);
        return Encoding.UTF8.GetString(response.GetBuffer(), 0, checked((int)response.Length));

        ValueTask AppendReply(Packet reply)
        {
            if (reply.Id != 2 || reply.Type != 0)
                throw new ManagerException("The server returned an unexpected RCON response.");
            if (response.Length + reply.Body.Length > 1_048_576)
                throw new ManagerException("The RCON response exceeds one MiB.");
            return response.WriteAsync(reply.Body, token);
        }
    }

    private static async Task<Packet?> ReadContinuation(Stream stream, CancellationToken token)
    {
        using var idle = CancellationTokenSource.CreateLinkedTokenSource(token);
        idle.CancelAfter(TimeSpan.FromSeconds(1));
        var prefix = new byte[4];
        int read;
        try { read = await stream.ReadAsync(prefix.AsMemory(0, 1), idle.Token); }
        catch (OperationCanceledException) when (idle.IsCancellationRequested && !token.IsCancellationRequested) { return null; }
        if (read == 0)
            return null;
        await stream.ReadExactlyAsync(prefix.AsMemory(1), token);
        return await ReadBody(stream, prefix, token);
    }


    private static async Task SendPacket(Stream stream, int id, int type, string text, CancellationToken token)
    {
        var body = Encoding.UTF8.GetBytes(text);
        var packet = new byte[14 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(packet, body.Length + 10);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), id);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8), type);
        body.CopyTo(packet, 12);
        await stream.WriteAsync(packet, token);
    }

    private static async Task<Packet> ReadPacket(Stream stream, CancellationToken token)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        return await ReadBody(stream, header, token);
    }

    private static async Task<Packet> ReadBody(Stream stream, byte[] header, CancellationToken token)
    {
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 10 or > 65536)
            throw new ManagerException("The server returned an invalid RCON packet size.");
        var packet = new byte[length];
        await stream.ReadExactlyAsync(packet, token);
        if (packet[^1] != 0 || packet[^2] != 0)
            throw new ManagerException("The server did not terminate its RCON packet.");
        return new(BinaryPrimitives.ReadInt32LittleEndian(packet), BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(4)),
            packet.AsMemory(8, length - 10));
    }

    private sealed record Packet(int Id, int Type, ReadOnlyMemory<byte> Body);
}
