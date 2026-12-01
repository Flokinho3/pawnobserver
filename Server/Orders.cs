using System.Text.RegularExpressions;

namespace PawnObserverServer;

// Hands viewer orders to the mod, one file per order. The server only checks the shape of the request;
// whether the colonist may actually do the task is decided by the mod, with the game's rules.
public sealed partial class OrderQueue
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromSeconds(1); // per colonist

    private readonly object _lock = new();
    private readonly Dictionary<string, DateTime> _lastOrder = new();

    // Work: "<work giver>|t|<thing id>" or "<work giver>|c|<x>,<z>".
    // Personal: "need|food", "need|rest" or "joy|<recreation giver>".
    [GeneratedRegex(@"^([A-Za-z0-9_.\-]{1,100}\|(t\|[A-Za-z0-9_.\-]{1,100}|c\|\d{1,4},\d{1,4})|need\|(food|rest)|joy\|[A-Za-z0-9_.\-]{1,100})\z")]
    private static partial Regex TaskKey();

    public static bool IsValidTask(string task) => TaskKey().IsMatch(task);

    // Returns the order id, or null if this colonist received an order less than a second ago.
    public string? Add(string pawnId, string task)
    {
        lock (_lock)
        {
            DateTime now = DateTime.UtcNow;
            if (_lastOrder.TryGetValue(pawnId, out DateTime last) && now - last < MinimumInterval)
                return null;
            _lastOrder[pawnId] = now;

            string orderId = Guid.NewGuid().ToString("N");
            string path = Path.Combine(SaveFolderWatcher.SaveFolder, $"pawnobserver_order_{orderId}.txt");
            // Written aside and renamed, so the mod never reads half an order.
            File.WriteAllText(path + ".tmp", string.Join('\n', orderId, pawnId, task));
            File.Move(path + ".tmp", path);
            return orderId;
        }
    }
}
