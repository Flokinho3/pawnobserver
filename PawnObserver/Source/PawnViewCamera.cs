using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using RimWorld.Planet;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Verse;

namespace PawnObserver
{
    // Renders the surroundings of watched colonists with a second camera, even when they are outside
    // the player's screen. It only draws; it never changes the game state.
    //
    // The watched colonists are listed in pawnobserver_focus.txt, one id per line (the server writes it).
    // They are rendered in turns, one picture per game frame at most. Each one gets its own files:
    // pawnobserver_view_<id>.jpg, with timings in pawnobserver_view_<id>.json.
    //
    // How it works: RimWorld draws only what is inside CameraDriver.CurrentViewRect, which is cached
    // per frame in two private fields. At the end of the frame (after the player's camera has already
    // rendered) we point that cache at the colonist, ask the map to draw, and render our own camera.
    public static class PawnViewCamera
    {
        private const int Width = 800;
        private const int Height = 450;
        private const float HalfRows = 9f; // 18 map cells from top to bottom
        private const float PicturesPerColonist = 10f; // per second, while few colonists are watched
        private const float MaxPicturesPerSecond = 20f; // total budget, shared by all watched colonists
        private const int MaxPicturesInFlight = 3; // being read back or compressed
        private const double FocusTimeoutSeconds = 3; // stop rendering when nobody is watching
        private const int JpegQuality = 75;

        private const BindingFlags Hidden = BindingFlags.Static | BindingFlags.NonPublic;
        private static readonly FieldInfo ViewRectField = typeof(CameraDriver).GetField("lastViewRect", Hidden);
        private static readonly FieldInfo ViewRectFrameField = typeof(CameraDriver).GetField("lastViewRectGetFrame", Hidden);
        private static readonly FieldInfo ShadowFrameField = FindShadowFrameField();
        private static readonly FieldInfo SectionsField =
            typeof(MapDrawer).GetField("sections", BindingFlags.Instance | BindingFlags.NonPublic);

        // SectionLayer_SunShadows is internal to the game, so it is looked up by name.
        private static FieldInfo FindShadowFrameField()
        {
            foreach (Type type in typeof(CameraDriver).Assembly.GetTypes())
            {
                if (type.Name == "SectionLayer_SunShadows")
                    return type.GetField("frame", Hidden);
            }
            return null; // only shadows far from the player's screen would be affected
        }

        private static Camera _camera;
        private static RenderTexture _target;
        private static Texture2D _picture; // only used when the GPU cannot read back asynchronously
        private static float _nextRender;
        private static float _lastStart;
        private static bool _scheduled; // a render is waiting for the end of this frame
        private static int _inFlight;
        private static int _turn;
        private static volatile string _backgroundError;
        private static bool _disabled;
        private static int _frames;

        // Everything about one picture that has to be read on the main thread.
        private sealed class Shot
        {
            public string Id;
            public double DrawMs;
            public float GameFps;
            public bool OutsidePlayerView;
            public int Watched;
        }

        // Called every game frame.
        public static void Update(Map map)
        {
            if (_backgroundError != null)
            {
                Log.Warning("[PawnObserver] Own camera picture failed: " + _backgroundError);
                _backgroundError = null;
                _disabled = true;
            }

            float now = Time.realtimeSinceStartup;
            // A read-back that never returns must not block the camera forever.
            if (_inFlight >= MaxPicturesInFlight && now - _lastStart > 2f)
                Interlocked.Exchange(ref _inFlight, 0);
            if (_disabled || _scheduled || _inFlight >= MaxPicturesInFlight || now < _nextRender)
                return;

            List<string> watched = ReadWatched();
            if (watched.Count == 0)
            {
                _nextRender = now + 0.25f;
                return;
            }

            if (ViewRectField == null || ViewRectFrameField == null || SectionsField == null)
            {
                _disabled = true;
                Log.Warning("[PawnObserver] Own camera unavailable: this RimWorld version stores the view area differently.");
                return;
            }

            // More watched colonists share a limited number of pictures, so the cost to the game is capped.
            float rate = Mathf.Min(MaxPicturesPerSecond, PicturesPerColonist * watched.Count);
            _nextRender = Mathf.Max(_nextRender + 1f / rate, now);

            _turn = (_turn + 1) % watched.Count;
            _scheduled = true;
            _lastStart = now;
            Find.CameraDriver.StartCoroutine(RenderAtEndOfFrame(map, watched[_turn], watched.Count));
        }

        private static IEnumerator RenderAtEndOfFrame(Map map, string id, int watched)
        {
            yield return new WaitForEndOfFrame();
            try
            {
                Render(map, id, watched);
            }
            catch (Exception e)
            {
                // Stop at the first real failure instead of repeating it many times per second.
                _disabled = true;
                Log.Warning("[PawnObserver] Own camera stopped after an error: " + e);
            }
            finally
            {
                _scheduled = false;
            }
        }

        internal static List<string> ReadWatched()
        {
            var ids = new List<string>();
            try
            {
                string path = Path.Combine(GenFilePaths.SaveDataFolderPath, "pawnobserver_focus.txt");
                if (!File.Exists(path))
                    return ids;
                if ((DateTime.UtcNow - File.GetLastWriteTimeUtc(path)).TotalSeconds > FocusTimeoutSeconds)
                    return ids;
                foreach (string line in File.ReadAllLines(path))
                {
                    string id = line.Trim();
                    if (id.Length > 0)
                        ids.Add(id);
                }
            }
            catch (IOException)
            {
                // The server is writing the list; try again next time.
            }
            return ids;
        }

        private static void Render(Map map, string id, int watched)
        {
            // Nothing is drawn while the player looks at another map or at the world map.
            if (map != Find.CurrentMap || !WorldRendererUtility.DrawingMap)
                return;

            // Only real colonists are accepted, so the id is also safe to use in file names.
            Pawn pawn = null;
            foreach (Pawn candidate in map.mapPawns.FreeColonists)
            {
                if (candidate.ThingID == id)
                {
                    pawn = candidate;
                    break;
                }
            }
            if (pawn == null)
                return;

            Vector3 center = pawn.Spawned ? pawn.DrawPos : pawn.PositionHeld.ToVector3Shifted();
            CameraDriver driver = Find.CameraDriver;
            bool outsidePlayerView = !driver.CurrentViewRect.Contains(pawn.PositionHeld);

            EnsureCamera();
            float halfColumns = HalfRows * Width / Height;
            CellRect area = CellRect.FromLimits(
                Mathf.FloorToInt(center.x - halfColumns) - 1,
                Mathf.FloorToInt(center.z - HalfRows) - 1,
                Mathf.CeilToInt(center.x + halfColumns) + 1,
                Mathf.CeilToInt(center.z + HalfRows) + 1).ClipInsideMap(map);

            // What the game already asked to be drawn this frame, for the player's screen. Those draws
            // also reach our camera, so asking again would paint terrain and darkness twice.
            CellRect playerArea = driver.CurrentViewRect.ExpandedBy(1).ClipInsideMap(map);

            var timer = Stopwatch.StartNew();
            ViewRectField.SetValue(null, area);
            ViewRectFrameField.SetValue(null, Time.frameCount);
            InvalidateShadowArea();
            try
            {
                map.mapDrawer.MapMeshDrawerUpdate_First();
                DrawMissingSections(map, area, playerArea);
                // Pawns and other moving things are needed only if part of the area is off the screen.
                if (!Covers(playerArea, area))
                    map.dynamicDrawManager.DrawDynamicThings();

                Camera main = Find.Camera;
                _camera.transform.position = new Vector3(center.x, main.transform.position.y, center.z);
                _camera.transform.rotation = main.transform.rotation;
                _camera.nearClipPlane = main.nearClipPlane;
                _camera.farClipPlane = main.farClipPlane;
                _camera.orthographicSize = HalfRows;
                _camera.Render();
            }
            finally
            {
                // Forces the game to compute its own view area again.
                ViewRectFrameField.SetValue(null, -1);
                InvalidateShadowArea();
            }

            var shot = new Shot
            {
                Id = pawn.ThingID,
                DrawMs = timer.Elapsed.TotalMilliseconds,
                GameFps = 1f / Mathf.Max(Time.smoothDeltaTime, 0.0001f),
                OutsidePlayerView = outsidePlayerView,
                Watched = watched,
            };
            ReadBack(shot);
        }

        // Draws the map blocks of our area that the player's screen did not draw. The map-wide layers
        // are not drawn here: the game already drew them this frame.
        private static void DrawMissingSections(Map map, CellRect area, CellRect playerArea)
        {
            var sections = (Section[,])SectionsField.GetValue(map.mapDrawer);
            if (sections == null)
                return;
            foreach (Section section in sections)
            {
                CellRect bounds = section.Bounds;
                if (bounds.Overlaps(area) && !bounds.Overlaps(playerArea))
                    section.DrawSection();
            }
        }

        private static bool Covers(CellRect outer, CellRect inner)
        {
            return inner.minX >= outer.minX && inner.maxX <= outer.maxX
                && inner.minZ >= outer.minZ && inner.maxZ <= outer.maxZ;
        }

        // Brings the pixels from the GPU. The asynchronous path does not make the game wait for the
        // graphics card; the pixels arrive a few frames later. The request captures the picture as it
        // is now, so the texture can be reused for the next colonist right away.
        private static void ReadBack(Shot shot)
        {
            Interlocked.Increment(ref _inFlight);
            if (SystemInfo.supportsAsyncGPUReadback)
            {
                AsyncGPUReadback.Request(_target, 0, TextureFormat.RGBA32, request =>
                {
                    if (request.hasError)
                    {
                        Release();
                        return;
                    }
                    EncodeInBackground(request.GetData<byte>().ToArray(), shot);
                });
                return;
            }

            if (_picture == null)
                _picture = new Texture2D(Width, Height, TextureFormat.RGBA32, false);
            RenderTexture previous = RenderTexture.active;
            RenderTexture.active = _target;
            _picture.ReadPixels(new Rect(0, 0, Width, Height), 0, 0, false);
            RenderTexture.active = previous;
            EncodeInBackground(_picture.GetRawTextureData(), shot);
        }

        private static void Release()
        {
            if (Interlocked.Decrement(ref _inFlight) < 0)
                Interlocked.Exchange(ref _inFlight, 0);
        }

        // JPEG compression and disk writes run outside the game's main thread.
        private static void EncodeInBackground(byte[] pixels, Shot shot)
        {
            string dir = GenFilePaths.SaveDataFolderPath;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try
                {
                    var timer = Stopwatch.StartNew();
                    byte[] jpg = ImageConversion.EncodeArrayToJPG(
                        pixels, GraphicsFormat.R8G8B8A8_UNorm, Width, Height, 0, JpegQuality);
                    Save(dir, jpg, shot, timer.Elapsed.TotalMilliseconds);
                }
                catch (IOException)
                {
                    // The picture file is busy; the next one replaces it.
                }
                catch (Exception e)
                {
                    _backgroundError = e.ToString();
                }
                finally
                {
                    Release();
                }
            });
        }

        private static void InvalidateShadowArea()
        {
            if (ShadowFrameField != null)
                ShadowFrameField.SetValue(null, -1);
        }

        private static void EnsureCamera()
        {
            if (_camera != null)
                return;

            var holder = new GameObject("PawnObserverCamera");
            UnityEngine.Object.DontDestroyOnLoad(holder);
            _camera = holder.AddComponent<Camera>();
            _camera.CopyFrom(Find.Camera);
            _camera.enabled = false; // rendered only on demand

            _target = new RenderTexture(Width, Height, 24);
            _camera.targetTexture = _target;
            _camera.aspect = (float)Width / Height;
        }

        // renderMs is the time taken from the game; encodeMs runs in the background.
        private static void Save(string dir, byte[] jpg, Shot shot, double encodeMs)
        {
            int frame = Interlocked.Increment(ref _frames);
            var c = CultureInfo.InvariantCulture;
            string path = Path.Combine(dir, "pawnobserver_view_" + shot.Id + ".jpg");
            string temporary = path + "." + frame.ToString(c) + ".tmp";

            // Write aside and swap, so a reader never sees half a picture.
            File.WriteAllBytes(temporary, jpg);
            try
            {
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
            }
            finally
            {
                if (File.Exists(temporary))
                    File.Delete(temporary);
            }

            string stats = "{\"frame\": " + frame.ToString(c)
                + ", \"id\": \"" + shot.Id + "\""
                + ", \"renderMs\": " + shot.DrawMs.ToString("F1", c)
                + ", \"encodeMs\": " + encodeMs.ToString("F1", c)
                + ", \"gameFps\": " + shot.GameFps.ToString("F0", c)
                + ", \"watched\": " + shot.Watched.ToString(c)
                + ", \"outsidePlayerView\": " + (shot.OutsidePlayerView ? "true" : "false") + "}";
            File.WriteAllText(Path.Combine(dir, "pawnobserver_view_" + shot.Id + ".json"), stats, new UTF8Encoding(false));
        }
    }
}
