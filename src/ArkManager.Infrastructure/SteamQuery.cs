using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace ArkManager.Infrastructure;

public sealed record ServerQuery(string Name, string Map, int Players, int Slots);

public sealed class SteamQuery
{
    private static readonly byte[] Request = [255, 255, 255, 255, 0x54, .. "Source Engine Query\0"u8.ToArray()];

    public Task<ServerQuery?> ReadAsync(int port, CancellationToken token) => ReadAsync(IPAddress.Loopback, port, token);

    public async Task<ServerQuery?> ReadAsync(IPAddress address, int port, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(1.5));
        using var client = new UdpClient();
        client.Connect(address, port);
        try
        {
            await client.SendAsync(Request.AsMemory(), timeout.Token);
            var reply = (await client.ReceiveAsync(timeout.Token)).Buffer;
            if (reply.Length == 9 && Header(reply) && reply[4] == 0x41)
            {
                byte[] challenged = [.. Request, .. reply[5..]];
                await client.SendAsync(challenged.AsMemory(), timeout.Token);
                reply = (await client.ReceiveAsync(timeout.Token)).Buffer;
            }
            return Parse(reply);
        }
        catch (SocketException) { return null; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }

    public async Task<int?> ReadPlayerCountAsync(IPAddress address, int port, CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMilliseconds(750));
        using var client = new UdpClient();
        client.Connect(address, port);
        byte[] request = [255, 255, 255, 255, 0x55, 255, 255, 255, 255];
        try
        {
            await client.SendAsync(request.AsMemory(), timeout.Token);
            var reply = (await client.ReceiveAsync(timeout.Token)).Buffer;
            if (reply.Length == 9 && Header(reply) && reply[4] == 0x41)
            {
                reply.AsSpan(5).CopyTo(request.AsSpan(5));
                await client.SendAsync(request.AsMemory(), timeout.Token);
                reply = (await client.ReceiveAsync(timeout.Token)).Buffer;
            }
            return Header(reply) && reply.Length >= 6 && reply[4] == 0x44 ? reply[5] : null;
        }
        catch (SocketException) { return null; }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
    }

    private static bool Header(ReadOnlySpan<byte> data) => data.Length >= 5 &&
        BinaryPrimitives.ReadInt32LittleEndian(data) == -1;

    internal static ServerQuery? Parse(ReadOnlySpan<byte> data)
    {
        if (!Header(data) || data.Length < 6 || data[4] != 0x49)
            return null;
        var payload = data[6..];
        if (!TryReadText(ref payload, out var name) || !TryReadText(ref payload, out var map) ||
            !TryReadText(ref payload, out _) || !TryReadText(ref payload, out _) || payload.Length < 4)
            return null;
        return new(name, map, payload[2], payload[3]);
    }

    private static bool TryReadText(ref ReadOnlySpan<byte> payload, out string text)
    {
        var end = payload.IndexOf((byte)0);
        text = end < 0 ? "" : Encoding.UTF8.GetString(payload[..end]);
        if (end < 0)
            return false;
        payload = payload[(end + 1)..];
        return true;
    }
}



