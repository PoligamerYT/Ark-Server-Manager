using ArkManager.Infrastructure;

namespace ArkManager.Web;

public sealed class DataLease : IDisposable
{
    private readonly FileStream file;

    public DataLease(Storage storage)
    {
        var path = Storage.SafePath(Path.Combine(storage.Data, "manager.lock"));
        try
        {
            file = new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        }
        catch (IOException ex)
        {
            throw new InvalidOperationException("The manager could not acquire its data directory lock. Use a separate data directory for each host process.", ex);
        }
    }

    public void Dispose() => file.Dispose();
}

