using System;
using System.Globalization;
using System.IO;
using System.Text;
using RimWorld;
using Verse;
using Verse.AI;

namespace PawnObserver
{
    // Builds the first data contract (world + pawns) as JSON text. Read-only.
    public static class PawnSnapshot
    {
        public static string Build(Map map, int tick)
        {
            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"world\": {\n");
            sb.Append("    \"name\": ").Append(Str(map.Parent != null ? map.Parent.Label : "unknown")).Append(",\n");
            sb.Append("    \"tick\": ").Append(tick).Append(",\n");
            sb.Append("    \"map\": { \"width\": ").Append(map.Size.x)
              .Append(", \"height\": ").Append(map.Size.z).Append(" }\n");
            sb.Append("  },\n");
            sb.Append("  \"pawns\": [\n");

            bool first = true;
            foreach (Pawn pawn in map.mapPawns.FreeColonists)
            {
                if (!first) sb.Append(",\n");
                first = false;
                AppendPawn(sb, pawn);
            }

            sb.Append("\n  ]\n}\n");
            return sb.ToString();
        }

        // Writes the snapshot now, under a tick-stamped name so manual captures are kept separate.
        public static string CaptureNow(Map map)
        {
            int tick = Find.TickManager.TicksGame;
            string fileName = "pawnobserver_capture_" + tick + ".json";
            WriteToFile(Build(map, tick), fileName);
            return fileName;
        }

        // Terrain grid for the map background. Each cell is one character, an index into "palette".
        // Cells are ordered row by row: index = z * width + x. Written once per map, not per snapshot.
        private const string TerrainChars = "0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ";

        public static void WriteTerrain(Map map)
        {
            int w = map.Size.x;
            int h = map.Size.z;
            var palette = new System.Collections.Generic.List<string>();
            var index = new System.Collections.Generic.Dictionary<string, int>();
            var cells = new StringBuilder(w * h);

            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                {
                    string def = map.terrainGrid.TerrainAt(new IntVec3(x, 0, z)).defName;
                    int i;
                    if (!index.TryGetValue(def, out i))
                    {
                        i = palette.Count;
                        index[def] = i;
                        palette.Add(def);
                    }
                    cells.Append(i < TerrainChars.Length ? TerrainChars[i] : '?');
                }
            }

            var sb = new StringBuilder();
            sb.Append("{\n");
            sb.Append("  \"width\": ").Append(w).Append(",\n");
            sb.Append("  \"height\": ").Append(h).Append(",\n");
            sb.Append("  \"palette\": [");
            for (int i = 0; i < palette.Count; i++)
            {
                if (i > 0) sb.Append(", ");
                sb.Append(Str(palette[i]));
            }
            sb.Append("],\n");
            sb.Append("  \"cells\": ").Append(Str(cells.ToString())).Append("\n");
            sb.Append("}\n");

            WriteToFile(sb.ToString(), "pawnobserver_terrain.json");
        }

        // Structures standing on the map, one character per cell (index = z * width + x).
        // The categories belong to this contract, so readers do not need RimWorld class names:
        // '.' nothing, 'r' rock, 'w' wall, 'd' door, 'f' under construction, 'o' other building.
        public static void WriteStructures(Map map)
        {
            int w = map.Size.x;
            int h = map.Size.z;
            var cells = new StringBuilder(w * h);

            for (int z = 0; z < h; z++)
            {
                for (int x = 0; x < w; x++)
                    cells.Append(StructureChar(map.edificeGrid[new IntVec3(x, 0, z)]));
            }

            string json = "{\n  \"width\": " + w + ",\n  \"height\": " + h
                          + ",\n  \"cells\": " + Str(cells.ToString()) + "\n}\n";
            WriteToFile(json, "pawnobserver_structures.json");
        }

        private static char StructureChar(Building b)
        {
            if (b == null) return '.';
            if (b.def.mineable) return 'r';
            if (b is Building_Door) return 'd';
            if (b is Frame) return 'f';
            if (b.def.passability == Traversability.Impassable && b.def.holdsRoof) return 'w';
            return 'o';
        }

        // Small, frequent export used to follow colonists on the live video: the game camera
        // (center and half size, in cells) and the smooth on-screen position of each colonist.
        public static void WriteLive(Map map)
        {
            UnityEngine.Camera camera = Find.Camera;
            if (camera == null) return;

            float halfHeight = camera.orthographicSize;
            UnityEngine.Vector3 center = camera.transform.position;

            var sb = new StringBuilder();
            sb.Append("{\"tick\": ").Append(Find.TickManager.TicksGame);
            sb.Append(", \"camera\": {\"x\": ").Append(Num(center.x))
              .Append(", \"z\": ").Append(Num(center.z))
              .Append(", \"halfWidth\": ").Append(Num(halfHeight * camera.aspect))
              .Append(", \"halfHeight\": ").Append(Num(halfHeight)).Append("}");
            sb.Append(", \"pawns\": [");

            bool first = true;
            foreach (Pawn pawn in map.mapPawns.FreeColonists)
            {
                // A carried pawn is not drawn on its own, so use the cell of whoever holds it.
                float x = pawn.Spawned ? pawn.DrawPos.x : pawn.PositionHeld.x + 0.5f;
                float z = pawn.Spawned ? pawn.DrawPos.z : pawn.PositionHeld.z + 0.5f;

                if (!first) sb.Append(", ");
                first = false;
                sb.Append("{\"id\": ").Append(Str(pawn.ThingID))
                  .Append(", \"name\": ").Append(Str(pawn.LabelShort))
                  .Append(", \"x\": ").Append(Num(x))
                  .Append(", \"z\": ").Append(Num(z)).Append("}");
            }
            sb.Append("]}");

            WriteToFile(sb.ToString(), "pawnobserver_live.json");
        }

        public static void WriteToFile(string json, string fileName = "pawnobserver.json")
        {
            string dir = GenFilePaths.SaveDataFolderPath;
            Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, fileName);
            // UTF8Encoding(false): no byte-order mark, which JSON parsers (including JSON.parse) reject.
            File.WriteAllText(path, json, new UTF8Encoding(false));
        }

        private static void AppendPawn(StringBuilder sb, Pawn pawn)
        {
            sb.Append("    {\n");
            sb.Append("      \"id\": ").Append(Str(pawn.ThingID)).Append(",\n");
            sb.Append("      \"name\": ").Append(Str(pawn.LabelShort)).Append(",\n");
            sb.Append("      \"position\": { \"x\": ").Append(pawn.Position.x)
              .Append(", \"z\": ").Append(pawn.Position.z).Append(" },\n");
            sb.Append("      \"health\": { \"alive\": ").Append(Bool(!pawn.Dead))
              .Append(", \"downed\": ").Append(Bool(pawn.Downed))
              .Append(", \"pain\": ").Append(Num(Pain(pawn)))
              .Append(", \"bleeding\": ").Append(Num(Bleeding(pawn)))
              .Append(", \"capacities\": ").Append(CapacitiesJson(pawn))
              .Append(", \"hediffs\": ").Append(HediffsJson(pawn)).Append(" },\n");
            sb.Append("      \"needs\": { \"food\": ").Append(Num(Level(pawn.needs, n => n.food)))
              .Append(", \"rest\": ").Append(Num(Level(pawn.needs, n => n.rest)))
              .Append(", \"mood\": ").Append(Num(Level(pawn.needs, n => n.mood))).Append(" },\n");
            // Activity (what the pawn is doing) is kept apart from movement (where it is walking).
            sb.Append("      \"activity\": { \"job\": ").Append(Str(pawn.CurJob != null ? pawn.CurJob.def.defName : null))
              .Append(", \"target\": ").Append(TargetJson(pawn.CurJob))
              .Append(" },\n");
            sb.Append("      \"movement\": { \"moving\": ").Append(Bool(pawn.pather != null && pawn.pather.Moving))
              .Append(", \"destination\": ").Append(DestinationJson(pawn))
              .Append(" },\n");
            // "equipment" = weapons the pawn has equipped (pawn.equipment). Clothing is listed separately.
            sb.Append("      \"equipment\": ").Append(EquipmentJson(pawn)).Append(",\n");
            sb.Append("      \"apparel\": ").Append(ApparelJson(pawn)).Append(",\n");
            sb.Append("      \"inventory\": ").Append(InventoryJson(pawn)).Append(",\n");
            sb.Append("      \"carrying\": ").Append(CarryingJson(pawn)).Append(",\n");
            sb.Append("      \"skills\": ").Append(SkillsJson(pawn)).Append(",\n");
            sb.Append("      \"traits\": ").Append(TraitsJson(pawn)).Append('\n');
            sb.Append("    }");
        }

        private static float? Level(Pawn_NeedsTracker needs, Func<Pawn_NeedsTracker, Need> pick)
        {
            if (needs == null) return null;
            Need need = pick(needs);
            return need == null ? (float?)null : need.CurLevelPercentage;
        }

        private static float? Pain(Pawn pawn)
        {
            return pawn.health == null || pawn.health.hediffSet == null ? (float?)null : pawn.health.hediffSet.PainTotal;
        }

        private static float? Bleeding(Pawn pawn)
        {
            return pawn.health == null || pawn.health.hediffSet == null ? (float?)null : pawn.health.hediffSet.BleedRateTotal;
        }

        private static float? Cap(Pawn pawn, PawnCapacityDef def)
        {
            return pawn.health == null || pawn.health.capacities == null ? (float?)null : pawn.health.capacities.GetLevel(def);
        }

        // Capacity levels from 0 to 1 (consciousness, moving, manipulation, sight, breathing, blood pumping).
        private static string CapacitiesJson(Pawn pawn)
        {
            return "{ \"consciousness\": " + Num(Cap(pawn, PawnCapacityDefOf.Consciousness))
                 + ", \"moving\": " + Num(Cap(pawn, PawnCapacityDefOf.Moving))
                 + ", \"manipulation\": " + Num(Cap(pawn, PawnCapacityDefOf.Manipulation))
                 + ", \"sight\": " + Num(Cap(pawn, PawnCapacityDefOf.Sight))
                 + ", \"breathing\": " + Num(Cap(pawn, PawnCapacityDefOf.Breathing))
                 + ", \"bloodPumping\": " + Num(Cap(pawn, PawnCapacityDefOf.BloodPumping)) + " }";
        }

        // Worn clothing and armor (separate from equipped weapons).
        private static string ApparelJson(Pawn pawn)
        {
            if (pawn.apparel == null) return "[]";
            var parts = new System.Collections.Generic.List<string>();
            foreach (Apparel a in pawn.apparel.WornApparel)
                parts.Add(Str(a.def.defName));
            return "[" + string.Join(", ", parts.ToArray()) + "]";
        }

        // Items in the pawn's own inventory.
        private static string InventoryJson(Pawn pawn)
        {
            if (pawn.inventory == null) return "[]";
            var parts = new System.Collections.Generic.List<string>();
            foreach (Thing t in pawn.inventory.innerContainer)
                parts.Add(ThingJson(t));
            return "[" + string.Join(", ", parts.ToArray()) + "]";
        }

        // Item the pawn is physically carrying right now, or null.
        private static string CarryingJson(Pawn pawn)
        {
            if (pawn.carryTracker == null || pawn.carryTracker.CarriedThing == null) return "null";
            return ThingJson(pawn.carryTracker.CarriedThing);
        }

        private static string ThingJson(Thing t)
        {
            return "{ \"def\": " + Str(t.def.defName) + ", \"count\": " + t.stackCount + " }";
        }

        private static string EquipmentJson(Pawn pawn)
        {
            if (pawn.equipment == null) return "[]";
            var parts = new System.Collections.Generic.List<string>();
            foreach (ThingWithComps eq in pawn.equipment.AllEquipmentListForReading)
                parts.Add(Str(eq.def.defName));
            return "[" + string.Join(", ", parts.ToArray()) + "]";
        }

        private static string SkillsJson(Pawn pawn)
        {
            if (pawn.skills == null) return "{}";
            var parts = new System.Collections.Generic.List<string>();
            foreach (SkillRecord s in pawn.skills.skills)
                parts.Add(Str(s.def.defName) + ": " + s.Level.ToString(CultureInfo.InvariantCulture));
            return "{ " + string.Join(", ", parts.ToArray()) + " }";
        }

        private static string TraitsJson(Pawn pawn)
        {
            if (pawn.story == null || pawn.story.traits == null) return "[]";
            var parts = new System.Collections.Generic.List<string>();
            foreach (Trait t in pawn.story.traits.allTraits)
                parts.Add(Str(t.def.defName));
            return "[" + string.Join(", ", parts.ToArray()) + "]";
        }

        // Injuries and diseases currently on the pawn.
        private static string HediffsJson(Pawn pawn)
        {
            if (pawn.health == null || pawn.health.hediffSet == null) return "[]";
            var parts = new System.Collections.Generic.List<string>();
            foreach (Hediff h in pawn.health.hediffSet.hediffs)
            {
                // "part" is the readable label (e.g. "left arm"), so both arms are distinguishable.
                string part = h.Part != null ? Str(h.Part.Label) : "null";
                parts.Add("{ \"def\": " + Str(h.def.defName) + ", \"part\": " + part
                          + ", \"severity\": " + Num(h.Severity) + " }");
            }
            return "[" + string.Join(", ", parts.ToArray()) + "]";
        }

        // Where the current job points: a thing (e.g. a construction frame) or a cell.
        // Things held or inside containers use PositionHeld, so they never report the invalid (-1000) cell.
        private static string TargetJson(Job job)
        {
            if (job == null) return "null";
            LocalTargetInfo t = job.targetA;
            if (t.Thing != null)
                return "{ \"def\": " + Str(t.Thing.def.defName) + ", \"cell\": " + CellJson(t.Thing.PositionHeld) + " }";
            if (t.IsValid)
                return "{ \"def\": null, \"cell\": " + CellJson(t.Cell) + " }";
            return "null";
        }

        private static string DestinationJson(Pawn pawn)
        {
            if (pawn.pather == null || !pawn.pather.Moving) return "null";
            LocalTargetInfo d = pawn.pather.Destination;
            return d.IsValid ? CellJson(d.Cell) : "null";
        }

        // Standard cell format: { "x", "z" }, or null when the cell is not valid on the map.
        private static string CellJson(IntVec3 c)
        {
            if (!c.IsValid) return "null";
            return "{ \"x\": " + c.x + ", \"z\": " + c.z + " }";
        }

        private static string Bool(bool b) { return b ? "true" : "false"; }

        private static string Num(float? v)
        {
            return v.HasValue ? v.Value.ToString("F3", CultureInfo.InvariantCulture) : "null";
        }

        private static string Str(string s)
        {
            if (s == null) return "null";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }
    }
}
