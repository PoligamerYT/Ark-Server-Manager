namespace ArkManager.Infrastructure;

internal sealed class ServerConsoleEvents
{
    private readonly object gate = new();
    private readonly Queue<string> history = new();
    private readonly HashSet<string> recentGameLines = new(StringComparer.Ordinal);
    private DateTime lastPoll, lastWorldSave;
    private bool polling;
    private string? rconNotice;

    public bool TryStart()
    {
        lock (gate)
        {
            var now = DateTime.UtcNow;
            if (polling || now - lastPoll < TimeSpan.FromSeconds(5)) return false;
            polling = true;
            lastPoll = now;
            return true;
        }
    }

    public void Complete(DateTime? save, string? gameLog, string? notice)
    {
        lock (gate)
        {
            rconNotice = notice;
            if (save is { } saved && saved > lastWorldSave)
            {
                Append($"[Manager] World save file updated at {saved:yyyy-MM-dd HH:mm:ss} UTC.");
                lastWorldSave = saved;
            }
            if (!string.IsNullOrWhiteSpace(gameLog))
            {
                var lines = gameLog.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(line => !line.StartsWith("Server received, But no response", StringComparison.OrdinalIgnoreCase) &&
                        !line.StartsWith("Unknown command", StringComparison.OrdinalIgnoreCase) &&
                        !line.Equals("No game log entries", StringComparison.OrdinalIgnoreCase))
                    .TakeLast(100).Select(line => ServerConsoleLog.Redact(line[..Math.Min(line.Length, 800)])).ToArray();
                foreach (var line in lines.Where(line => recentGameLines.Add(line)))
                    Append("[RCON] " + line);
                // Retain one response window so repeated snapshots do not flood the console.
                if (lines.Length > 0)
                    recentGameLines.IntersectWith(lines);
            }
            polling = false;
        }
    }

    public string Read(bool showRconNotice)
    {
        lock (gate)
            return string.Join(Environment.NewLine, showRconNotice && rconNotice is not null
                ? history.Append("[Manager] " + rconNotice) : history);
    }

    private void Append(string line)
    {
        history.Enqueue(line);
        if (history.Count > 100) history.Dequeue();
    }
}
