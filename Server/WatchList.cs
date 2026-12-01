namespace PawnObserverServer;

// The colonists being watched right now, by any number of viewers. Each viewer repeats its request
// while watching; an entry that is not repeated expires. The mod reads the list from
// pawnobserver_focus.txt (one id per line) and renders those colonists in turns.
public sealed class WatchList
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(3);
    private const int MaxColonists = 20;

    private readonly object _lock = new();
    private readonly Dictionary<string, DateTime> _lastSeen = new();

    // Ids end up in file names, so only plain letters, digits and underscore are accepted.
    public static bool IsValidId(string id) =>
        id.Length is > 0 and <= 40 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_');

    // Marks a colonist as watched and rewrites the file. Returns false if the list is full.
    public bool Watch(string id)
    {
        lock (_lock)
        {
            Expire();
            if (!_lastSeen.ContainsKey(id) && _lastSeen.Count >= MaxColonists)
                return false;
            _lastSeen[id] = DateTime.UtcNow;
            // Writing under the lock keeps two viewers from writing at the same time.
            File.WriteAllText(Path.Combine(SaveFolderWatcher.SaveFolder, "pawnobserver_focus.txt"),
                string.Join('\n', _lastSeen.Keys.Order()));
            return true;
        }
    }

    public string[] Current()
    {
        lock (_lock)
        {
            Expire();
            return _lastSeen.Keys.Order().ToArray();
        }
    }

    private void Expire()
    {
        DateTime limit = DateTime.UtcNow - Lifetime;
        foreach (string id in _lastSeen.Where(e => e.Value < limit).Select(e => e.Key).ToList())
            _lastSeen.Remove(id);
    }
}
