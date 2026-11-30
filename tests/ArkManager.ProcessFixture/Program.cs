using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

if (args.Contains("+app_info_print"))
{
    Console.WriteLine("""
        "branches"
        {
            "public"
            {
                "buildid" "1234"
            }
            "preaquatica"
            {
                "buildid" "567"
            }
        }
        """);
    return;
}

var saved = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "Saved"));
var platform = OperatingSystem.IsWindows() ? "WindowsServer" : "LinuxServer";
var ini = File.ReadAllLines(Path.Combine(saved, "Config", platform, "GameUserSettings.ini"));
var port = int.Parse(ini.Single(line => line.StartsWith("RCONPort=", StringComparison.Ordinal)).Split('=')[1]);
var password = ini.Single(line => line.StartsWith("ServerAdminPassword=", StringComparison.Ordinal)).Split('=')[1];
var logs = Path.Combine(saved, "Logs");
Directory.CreateDirectory(logs);
var bufferedLogs = args.Contains("-FixtureBufferedLogs");
var engineLog = Path.Combine(logs, "ShooterGame.log");
var gameLog = Path.Combine(logs, $"ServerGame.{Environment.ProcessId}.2026.11.29_13.46.06.log");
using var listener = new TcpListener(IPAddress.Loopback, port);
listener.Start();
File.WriteAllText(engineLog, bufferedLogs ? "" : "Dedicated test fixture is ready.");
using var lockedEngineLog = bufferedLogs && OperatingSystem.IsLinux() ? OpenLockedLog(engineLog) : null;
using var lockedGameLog = bufferedLogs && OperatingSystem.IsLinux() ? OpenLockedLog(gameLog) : null;
Console.WriteLine("Dedicated server live output fixture is ready.");
Console.WriteLine("Server: \"Fixture\" has successfully started!");
var running = false;

while (true)
{
    using var client = await listener.AcceptTcpClientAsync();
    await using var stream = client.GetStream();
    var (authId, authType, auth) = await Read(stream);
    if (authType != 3 || auth != password)
    {
        await Write(stream, -1, 2, "");
        continue;
    }
    await Write(stream, authId, 2, "");
    var (id, type, command) = await Read(stream);
    if (type != 2)
        continue;

    if (command == "SaveWorld")
        File.WriteAllText(Path.Combine(saved, "TheIsland.ark"), "Saved by the dedicated test fixture.");
    if (command == "FixtureCompleteStartup")
    {
        running = true;
        Console.WriteLine("[2026.11.29-13.46.06:362][  0]Full Startup: 964.07 seconds (BP compile: 0.00 seconds)");
    }
    if (command == "FixtureReadyWithBufferedLogs")
    {
        var worlds = Path.Combine(saved, "SavedArks");
        Directory.CreateDirectory(worlds);
        File.WriteAllText(Path.Combine(worlds, "TheIsland.ark"), "New world save while the engine log is buffered.");
        running = true;
    }
    if (command == "FixtureWriteGameLog")
        WriteLog(gameLog, lockedGameLog, "A new entry in the dated ARK game log.");
    if (command == "FixtureFlushEngineLog")
        WriteLog(engineLog, lockedEngineLog, "A live entry in the main ARK engine log.");
    if (command == "FixtureReleaseLogLocks")
    {
        lockedEngineLog?.Dispose();
        lockedGameLog?.Dispose();
    }
    var reply = command switch
    {
        "ListPlayers" => running ? "0. First, 76561198000000001\n1. Crossplay, crossplay-id" : "Loading game",
        "GetGameLog" when running => "Fixture survivor joined the game.",
        _ => ""
    };
    await Write(stream, id, 0, reply);
    if (command == "DoExit")
    {
        if (bufferedLogs)
        {
            lockedEngineLog?.Dispose();
            File.AppendAllText(engineLog, "Engine log flushed at exit." + Environment.NewLine);
        }
        return;
    }
}

static StreamWriter OpenLockedLog(string path) =>
    new(new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None)) { AutoFlush = true };

static void WriteLog(string path, StreamWriter? writer, string message)
{
    if (writer is null)
        File.AppendAllText(path, message + Environment.NewLine);
    else
        writer.WriteLine(message);
}

static async Task<(int Id, int Type, string Text)> Read(Stream stream)
{
    var header = new byte[4];
    await stream.ReadExactlyAsync(header);
    var length = BinaryPrimitives.ReadInt32LittleEndian(header);
    if (length is < 10 or > 8192)
        throw new InvalidDataException("Invalid RCON size.");
    var payload = new byte[length];
    await stream.ReadExactlyAsync(payload);
    return (BinaryPrimitives.ReadInt32LittleEndian(payload),
        BinaryPrimitives.ReadInt32LittleEndian(payload.AsSpan(4)),
        Encoding.UTF8.GetString(payload, 8, length - 10));
}

static async Task Write(Stream stream, int id, int type, string text)
{
    var body = Encoding.UTF8.GetBytes(text);
    var packet = new byte[body.Length + 14];
    BinaryPrimitives.WriteInt32LittleEndian(packet, body.Length + 10);
    BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(4), id);
    BinaryPrimitives.WriteInt32LittleEndian(packet.AsSpan(8), type);
    body.CopyTo(packet, 12);
    await stream.WriteAsync(packet);
}

