using Verse;

namespace PawnObserver
{
    // Exports snapshots while the game runs and drives the own camera.
    // The game state changes only through viewer orders, handled by ViewerOrders.
    public sealed class PawnObserverComponent : GameComponent
    {
        public PawnObserverComponent(Game game)
        {
        }

        // Keeps the capture button on screen; it reopens after loading a save or changing scenes.
        private static void EnsureCaptureWindow()
        {
            foreach (Window w in Find.WindowStack.Windows)
            {
                if (w is PawnObserverCaptureWindow)
                    return;
            }
            Find.WindowStack.Add(new PawnObserverCaptureWindow());
        }

        public override void GameComponentTick()
        {
            base.GameComponentTick();

            Map map = Find.CurrentMap;
            if (map == null)
                return;

            EnsureCaptureWindow();

            // Intervals are in real time, so the cost does not grow with the game speed.
            float now = UnityEngine.Time.realtimeSinceStartup;
            try
            {
                if (now >= _nextSnapshot)
                {
                    _nextSnapshot = now + SnapshotIntervalSeconds;
                    PawnSnapshot.WriteToFile(PawnSnapshot.Build(map, Find.TickManager.TicksGame));
                }
            }
            catch (System.Exception e)
            {
                // Never let an observation error break the game loop.
                if (!_exportFailureLogged)
                    Log.Warning("[PawnObserver] Snapshot failed: " + e);
                _exportFailureLogged = true;
            }
        }

        private const float SnapshotIntervalSeconds = 2f;
        private float _nextSnapshot;
        private bool _exportFailureLogged;

        // Runs every rendered frame (also while paused), limited by real time to LiveIntervalSeconds.
        public override void GameComponentUpdate()
        {
            base.GameComponentUpdate();

            // The own camera keeps its own pace, so it is called on every frame.
            if (Find.CurrentMap != null)
            {
                PawnViewCamera.Update(Find.CurrentMap);
                UpdateWork(Find.CurrentMap);
            }

            float now = UnityEngine.Time.realtimeSinceStartup;
            if (now < _nextLiveExport)
                return;
            _nextLiveExport = now + LiveIntervalSeconds;

            Map map = Find.CurrentMap;
            if (map == null)
                return;

            try
            {
                PawnSnapshot.WriteLive(map);
            }
            catch (System.IO.IOException)
            {
                // The file is busy for a moment; the next export replaces it anyway.
            }
            catch (System.Exception e)
            {
                if (!_liveFailureLogged)
                    Log.Warning("[PawnObserver] Live export failed: " + e);
                _liveFailureLogged = true;
            }
        }

        // Task lists for the watched colonists, and the orders viewers send for them.
        private void UpdateWork(Map map)
        {
            try
            {
                ViewerOrders.Update(map);

                float now = UnityEngine.Time.realtimeSinceStartup;
                if (now >= _nextWatchedRead)
                {
                    _nextWatchedRead = now + 0.5f;
                    _watched = PawnViewCamera.ReadWatched();
                }
                WorkTasks.Update(map, _watched);
            }
            catch (System.Exception e)
            {
                if (!_workFailureLogged)
                    Log.Warning("[PawnObserver] Work list failed: " + e);
                _workFailureLogged = true;
            }
        }

        private System.Collections.Generic.List<string> _watched = new System.Collections.Generic.List<string>();
        private float _nextWatchedRead;
        private bool _workFailureLogged;

        // Only the (disabled) OBS video needs this more often than once per second.
        private const float LiveIntervalSeconds = 1f;
        private float _nextLiveExport;
        private bool _liveFailureLogged;
    }
}
