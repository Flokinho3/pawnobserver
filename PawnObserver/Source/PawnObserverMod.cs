using Verse;

namespace PawnObserver
{
    // Exports colonist data and pictures, and carries out viewer orders (see ViewerOrders).
    public sealed class PawnObserverMod : Mod
    {
        public PawnObserverMod(ModContentPack content) : base(content)
        {
            Log.Message("[PawnObserver] Loaded. Viewer orders can change the game; "
                        + "switch them off in the PawnObserver window.");
        }
    }
}
