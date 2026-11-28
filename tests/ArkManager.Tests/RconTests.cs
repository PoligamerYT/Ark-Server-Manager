using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;
using ArkManager.Infrastructure;

namespace ArkManager.Tests;

public sealed class RconTests
{
    [Fact]
    public async Task ClientAuthenticatesAndSendsAnArkCommand()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var server = Serve();
        var response = await new RconClient().SendAsync(port, "test-password", "ListPlayers", token);
        Assert.Equal("1. Test Player, 76561198000000000\n2. José, 76561198000000001", response);
        await server;

        async Task Serve()
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            await using var stream = client.GetStream();
            Assert.Equal((1, 3, "test-password"), await Read(stream, token));
            await Write(stream, 1, 0, "", token);
            await Write(stream, 1, 2, "", token);
            Assert.Equal((2, 2, "ListPlayers"), await Read(stream, token));
            await Write(stream, 2, 0, "1. Test Player, 76561198000000000", token);
            await Task.Delay(400, token);
            var ending = Encoding.UTF8.GetBytes("\n2. José, 76561198000000001");
            var split = System.Array.IndexOf(ending, (byte)0xc3) + 1;
            await WriteBytes(stream, 2, 0, ending[..split], token);
            await WriteBytes(stream, 2, 0, ending[split..], token);
        }
    }

    private static async Task<(int, int, string)> Read(Stream stream, CancellationToken token)
    {
        var prefix = new byte[4];
        await stream.ReadExactlyAsync(prefix, token);
        var packet = new byte[BinaryPrimitives.ReadInt32LittleEndian(prefix)];
        await stream.ReadExactlyAsync(packet, token);
        return (BinaryPrimitives.ReadInt32LittleEndian(packet), BinaryPrimitives.ReadInt32LittleEndian(packet.AsSpan(4)),
            Encoding.UTF8.GetString(packet, 8, packet.Length - 10));
    }

    private static Task Write(Stream stream, int id, int type, string message, CancellationToken token) => WriteBytes(stream, id, type, Encoding.UTF8.GetBytes(message), token);

    private static async Task WriteBytes(Stream stream, int id, int type, byte[] bytes, CancellationToken token)
    {
        var packet = new byte[14 + bytes.Length];
        BinaryPrimitives.WriteInt32LittleEndian(packet, bytes.Length + 10);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), id);
        BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8), type);
        bytes.CopyTo(packet, 12);
        await stream.WriteAsync(packet, token);
    }
}


