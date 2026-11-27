namespace ArkManager.Infrastructure;

public sealed record MetricSample(DateTimeOffset At, double CpuPercent, long MemoryBytes);

public sealed class MetricsHistory(Storage storage)
{
    private readonly object gate = new();
    private static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    public IReadOnlyList<MetricSample> Read(Guid id)
    {
        lock (gate)
            return Recent(id, DateTimeOffset.UtcNow);
    }

    public void Add(Guid id, MetricSample sample)
    {
        lock (gate)
        {
            var recent = Recent(id, sample.At);
            if (recent.Count > 0 && sample.At - recent[^1].At < TimeSpan.FromSeconds(55))
                return;
            recent.Add(sample);
            Storage.Save(FilePath(id), recent.TakeLast(1440).ToArray());
        }
    }

    public void Remove(Guid id)
    {
        lock (gate)
            File.Delete(FilePath(id));
    }

    private List<MetricSample> Recent(Guid id, DateTimeOffset at) =>
        (Storage.Read<MetricSample[]>(FilePath(id)) ?? [])
            .Where(sample => sample.At >= at - Retention).ToList();

    private string FilePath(Guid id) =>
        Storage.SafePath(Path.Combine(storage.Data, "metrics", id.ToString("N") + ".json"));
}
