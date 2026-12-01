using System.Text.Json;

namespace PawnObserverServer;

// Holds the most recent snapshot. Only the latest state is kept; the browser always reads this.
public sealed class SnapshotStore
{
    private readonly object _lock = new();

    public string? Json { get; private set; }
    public DateTime? ReceivedAtUtc { get; private set; }

    // Accepts a snapshot only if it is valid JSON. Returns false otherwise and keeps the previous state.
    public bool TrySet(string json)
    {
        try
        {
            using var _ = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return false;
        }

        lock (_lock)
        {
            Json = json;
            ReceivedAtUtc = DateTime.UtcNow;
        }
        return true;
    }
}

// Reads pawnobserver.json from the RimWorld save folder once per second and feeds the store.
// The mod is not changed by this: it keeps writing the file, and the server only reads it.
public sealed class SaveFolderWatcher : BackgroundService
{
    private readonly SnapshotStore _store;
    private readonly string _file;
    private DateTime _lastWriteUtc = DateTime.MinValue;

    public SaveFolderWatcher(SnapshotStore store)
    {
        _store = store;
        _file = Path.Combine(SaveFolder, "pawnobserver.json");
    }

    // PAWNOBSERVER_DIR overrides the default RimWorld save folder.
    public static string SaveFolder =>
        Environment.GetEnvironmentVariable("PAWNOBSERVER_DIR")
        ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            "AppData", "LocalLow", "Ludeon Studios", "RimWorld by Ludeon Studios");

    public string FilePath => _file;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var info = new FileInfo(_file);
                if (info.Exists && info.LastWriteTimeUtc != _lastWriteUtc)
                {
                    string json = await File.ReadAllTextAsync(_file, stoppingToken);
                    if (_store.TrySet(json))
                        _lastWriteUtc = info.LastWriteTimeUtc;
                }
            }
            catch (IOException)
            {
                // The game may still be writing the file. Try again on the next tick.
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }
}
