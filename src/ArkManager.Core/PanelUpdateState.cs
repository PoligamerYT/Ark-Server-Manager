namespace ArkManager.Core;

public sealed record PanelUpdateState(string Phase, string Version, DateTimeOffset At, string? Detail = null,
    DateTimeOffset? StartedAt = null);
