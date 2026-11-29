using System.Net;
using System.Net.Sockets;
using ArkManager.Infrastructure;

namespace ArkManager.Tests;

public sealed class QueryTests
{
    [Fact]
    public async Task ClientFollowsTheChallengeAndReadsGameAndPlayerCounts()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var game = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var reply = Respond();
        var endpoint = (IPEndPoint)game.Client.LocalEndPoint!;
        var query = await new SteamQuery().ReadAsync(endpoint.Port, timeout.Token);
        Assert.Equal(new ServerQuery("Test node", "TheIsland", 3, 70), query);
        await reply;

        async Task Respond()
        {
            var request = await game.ReceiveAsync(timeout.Token);
            Assert.Equal(0x54, request.Buffer[4]);
            byte[] challenge = [255, 255, 255, 255, 0x41, 1, 2, 3, 4];
            await game.SendAsync(challenge, request.RemoteEndPoint, timeout.Token);
            var response = await game.ReceiveAsync(timeout.Token);
            Assert.Equal(challenge[5..], response.Buffer[^4..]);
            byte[] data = [255, 255, 255, 255, 0x49, 17,
                .. "Test node\0TheIsland\0ark\0Survival Evolved\0"u8.ToArray(), 0, 0, 3, 70];
            await game.SendAsync(data, response.RemoteEndPoint, timeout.Token);
        }
    }

    [Fact]
    public async Task ClientQueriesThePlayerRosterAfterAChallenge()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var game = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var endpoint = (IPEndPoint)game.Client.LocalEndPoint!;
        var count = new SteamQuery().ReadPlayerCountAsync(endpoint.Address, endpoint.Port, timeout.Token);
        var request = await game.ReceiveAsync(timeout.Token);
        Assert.Equal(0x55, request.Buffer[4]);
        byte[] challenge = [255, 255, 255, 255, 0x41, 1, 2, 3, 4];
        await game.SendAsync(challenge, request.RemoteEndPoint, timeout.Token);
        var response = await game.ReceiveAsync(timeout.Token);
        Assert.Equal(challenge[5..], response.Buffer[^4..]);
        byte[] roster = [255, 255, 255, 255, 0x44, 2];
        await game.SendAsync(roster, response.RemoteEndPoint, timeout.Token);
        Assert.Equal(2, await count);
    }
}

