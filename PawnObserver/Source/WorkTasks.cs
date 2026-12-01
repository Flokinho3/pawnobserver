using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using RimWorld;
using Verse;
using Verse.AI;

namespace PawnObserver
{
    // Which work a colonist could be told to do right now. It follows the same filters the game uses
    // for the right-click "prioritize" menu: the general list of work givers, minus what this colonist
    // cannot do, has switched off, may not touch or cannot reach.
    public static class WorkTasks
    {
        private const double BudgetMs = 1.5; // time spent per game frame while a list is being built
        private const float RefreshSeconds = 6f;
        private const int MaxCandidates = 60; // nearest targets examined for each kind of work

        public sealed class Option
        {
            public WorkGiver_Scanner Scanner;
            public Job Job;
            public IntVec3 Cell;
            public string Key;
            public string Label;
        }

        // A list being built over several frames. Each step examines one possible task.
        private sealed class Scan
        {
            public Pawn Pawn;
            public Queue<Func<string>> Remaining = new Queue<Func<string>>();
            public List<string> Entries = new List<string>();
            public HashSet<string> Labels = new HashSet<string>();
        }

        // The three groups shown to viewers. Work types not listed here belong to the colony.
        private static readonly HashSet<string> ProductionWork = new HashSet<string>
        {
            "Growing", "PlantCutting", "Cooking", "Hunting", "Fishing", "Mining", "Smithing",
            "Tailoring", "Crafting", "Art", "Handling", "Research",
        };
        private static readonly HashSet<string> SelfCareWork = new HashSet<string> { "Patient", "PatientBedRest" };

        private static string Category(WorkTypeDef type)
        {
            if (SelfCareWork.Contains(type.defName)) return "self";
            return ProductionWork.Contains(type.defName) ? "work" : "colony";
        }

        private static Scan _scan;
        private static readonly Dictionary<string, float> _nextRefresh = new Dictionary<string, float>();

        // Why this colonist cannot receive orders at the moment, or null if they can.
        public static string BlockedReason(Pawn pawn)
        {
            if (pawn.Dead) return "Morto";
            if (!pawn.Spawned) return "Fora do mapa ou sendo carregado";
            if (pawn.Downed) return "Caído";
            if (pawn.InMentalState) return "Em crise mental";
            if (pawn.Drafted) return "Recrutado para combate";
            return null;
        }

        public static bool Works(Pawn pawn)
        {
            return pawn.workSettings != null && pawn.workSettings.EverWork;
        }

        public static void Refresh(string pawnId)
        {
            _nextRefresh.Remove(pawnId);
            if (_scan != null && _scan.Pawn.ThingID == pawnId)
                _scan = null;
        }

        // Called every frame with the colonists being watched.
        public static void Update(Map map, List<string> watched)
        {
            if (_scan != null && (_scan.Pawn.Map != map || !watched.Contains(_scan.Pawn.ThingID)))
                _scan = null;

            if (_scan == null)
            {
                float now = UnityEngine.Time.realtimeSinceStartup;
                foreach (string id in watched)
                {
                    float due;
                    if (_nextRefresh.TryGetValue(id, out due) && now < due)
                        continue;
                    Pawn pawn = FindColonist(map, id);
                    if (pawn == null)
                        continue;
                    _nextRefresh[id] = now + RefreshSeconds;
                    _scan = NewScan(pawn);
                    break;
                }
            }
            if (_scan == null)
                return;

            var timer = Stopwatch.StartNew();
            while (_scan.Remaining.Count > 0 && timer.Elapsed.TotalMilliseconds < BudgetMs)
            {
                Func<string> step = _scan.Remaining.Dequeue();
                // A colonist may have been downed or drafted since the scan started.
                if (BlockedReason(_scan.Pawn) != null)
                {
                    _scan.Remaining.Clear();
                    _scan.Entries.Clear();
                    break;
                }
                string entry = step();
                if (entry != null)
                    _scan.Entries.Add(entry);
            }

            if (_scan.Remaining.Count == 0)
            {
                Write(_scan.Pawn, _scan.Entries);
                _scan = null;
            }
        }

        // Personal tasks first, then the work in the colonist's order of priority.
        private static Scan NewScan(Pawn pawn)
        {
            var scan = new Scan { Pawn = pawn };
            if (BlockedReason(pawn) != null)
                return scan;

            foreach (string key in PersonalTasks.Keys(pawn))
            {
                string wanted = key;
                scan.Remaining.Enqueue(() =>
                {
                    PersonalTasks.Option option = PersonalTasks.Find(pawn, wanted);
                    // Several recreation givers can describe the same activity.
                    return option != null && scan.Labels.Add(option.Label) ? PersonalJson(pawn, option) : null;
                });
            }
            if (Works(pawn))
            {
                foreach (WorkGiverDef giver in OrderedGivers(pawn))
                {
                    WorkGiverDef wanted = giver;
                    scan.Remaining.Enqueue(() =>
                    {
                        Option option = FindOption(pawn, wanted);
                        return option != null ? EntryJson(pawn, wanted, option) : null;
                    });
                }
            }
            return scan;
        }

        public static Pawn FindColonist(Map map, string id)
        {
            foreach (Pawn pawn in map.mapPawns.FreeColonists)
            {
                if (pawn.ThingID == id)
                    return pawn;
            }
            return null;
        }

        // Work givers of the work types this colonist has switched on, best priority first.
        private static List<WorkGiverDef> OrderedGivers(Pawn pawn)
        {
            return DefDatabase<WorkTypeDef>.AllDefsListForReading
                .Where(type => !pawn.WorkTypeIsDisabled(type) && pawn.workSettings.GetPriority(type) > 0)
                .OrderBy(type => pawn.workSettings.GetPriority(type))
                .ThenByDescending(type => type.naturalPriority)
                .SelectMany(type => type.workGiversByPriority)
                .ToList();
        }

        // The nearest valid target for one kind of work, or null.
        private static Option FindOption(Pawn pawn, WorkGiverDef giver)
        {
            try
            {
                var scanner = giver.Worker as WorkGiver_Scanner;
                if (scanner == null || !Allowed(pawn, scanner))
                    return null;

                foreach (Thing thing in CandidateThings(pawn, scanner))
                {
                    Option option = ForThing(pawn, scanner, thing, false);
                    if (option != null)
                        return option;
                }

                if (giver.scanCells)
                {
                    IEnumerable<IntVec3> cells = scanner.PotentialWorkCellsGlobal(pawn);
                    if (cells != null)
                    {
                        foreach (IntVec3 cell in cells.OrderBy(c => c.DistanceToSquared(pawn.Position))
                                     .Take(MaxCandidates).ToList())
                        {
                            Option option = ForCell(pawn, scanner, cell);
                            if (option != null)
                                return option;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                // One broken work giver (often from another mod) must not hide all the others.
                Log.WarningOnce("[PawnObserver] Work " + giver.defName + " could not be examined: " + e,
                    giver.defName.GetHashCode());
            }
            return null;
        }

        private static bool Allowed(Pawn pawn, WorkGiver_Scanner scanner)
        {
            WorkGiverDef def = scanner.def;
            if (!Works(pawn)) return false;
            if (!def.directOrderable) return false;
            if (def.workType == null || pawn.WorkTypeIsDisabled(def.workType)) return false;
            if (pawn.workSettings.GetPriority(def.workType) == 0) return false;
            if (pawn.WorkTagIsDisabled(def.workTags)) return false;
            if (scanner.MissingRequiredCapacity(pawn) != null) return false;
            return !scanner.ShouldSkip(pawn, true);
        }

        private static IEnumerable<Thing> CandidateThings(Pawn pawn, WorkGiver_Scanner scanner)
        {
            IEnumerable<Thing> things = scanner.PotentialWorkThingsGlobal(pawn);
            if (things == null)
            {
                ThingRequest request = scanner.PotentialWorkThingRequest;
                if (request.IsUndefined)
                    return Enumerable.Empty<Thing>();
                things = pawn.Map.listerThings.ThingsMatching(request);
            }
            return things.Where(t => t.Spawned)
                .OrderBy(t => t.Position.DistanceToSquared(pawn.Position))
                .Take(MaxCandidates)
                .ToList();
        }

        // Returns the order for this exact target if the colonist may be told to do it now.
        // verifyListed also checks that this kind of work really considers the thing; it is skipped
        // while listing, because those candidates come from that very list.
        public static Option ForThing(Pawn pawn, WorkGiver_Scanner scanner, Thing thing, bool verifyListed = true)
        {
            if (thing.IsForbidden(pawn) || !thing.Position.InAllowedArea(pawn))
                return null;
            if (verifyListed)
            {
                ThingRequest request = scanner.PotentialWorkThingRequest;
                IEnumerable<Thing> global = scanner.PotentialWorkThingsGlobal(pawn);
                bool listed = global != null ? global.Contains(thing) : !request.IsUndefined && request.Accepts(thing);
                if (!listed)
                    return null;
            }

            JobFailReason.Clear();
            if (!scanner.HasJobOnThing(pawn, thing, true))
                return null;
            Job job = scanner.JobOnThing(pawn, thing, true);
            if (job == null || IsCurrent(pawn, job) || !pawn.CanReach(thing, scanner.PathEndMode, Danger.Deadly))
                return null;

            return new Option
            {
                Scanner = scanner,
                Job = job,
                Cell = thing.Position,
                Key = scanner.def.defName + "|t|" + thing.ThingID,
                Label = (scanner.def.gerund + " " + thing.LabelShort).CapitalizeFirst(),
            };
        }

        public static Option ForCell(Pawn pawn, WorkGiver_Scanner scanner, IntVec3 cell)
        {
            if (!cell.InBounds(pawn.Map) || cell.IsForbidden(pawn) || !cell.InAllowedArea(pawn))
                return null;

            JobFailReason.Clear();
            if (!scanner.HasJobOnCell(pawn, cell, true))
                return null;
            Job job = scanner.JobOnCell(pawn, cell, true);
            if (job == null || IsCurrent(pawn, job) || !pawn.CanReach(cell, scanner.PathEndMode, Danger.Deadly))
                return null;

            return new Option
            {
                Scanner = scanner,
                Job = job,
                Cell = cell,
                Key = scanner.def.defName + "|c|" + cell.x + "," + cell.z,
                Label = scanner.def.gerund.CapitalizeFirst(),
            };
        }

        // The same checks used while listing, applied again when an order arrives.
        public static bool IsStillAllowed(Pawn pawn, WorkGiver_Scanner scanner)
        {
            return Allowed(pawn, scanner);
        }

        private static bool IsCurrent(Pawn pawn, Job job)
        {
            return pawn.CurJob != null && pawn.CurJob.JobIsSameAs(pawn, job);
        }

        private static string EntryJson(Pawn pawn, WorkGiverDef giver, Option option)
        {
            WorkTypeDef type = giver.workType;
            string passion = "None";
            string skill = "null";
            if (pawn.skills != null && type.relevantSkills.Count > 0)
            {
                passion = pawn.skills.MaxPassionOfRelevantSkillsFor(type).ToString();
                skill = ((int)Math.Round(pawn.skills.AverageOfRelevantSkillsFor(type))).ToString();
            }
            return "{ \"key\": " + Str(option.Key)
                + ", \"category\": " + Str(Category(type))
                + ", \"work\": " + Str(type.labelShort.CapitalizeFirst())
                + ", \"priority\": " + pawn.workSettings.GetPriority(type)
                + ", \"passion\": " + Str(passion)
                + ", \"skill\": " + skill
                + ", \"level\": null"
                + ", \"label\": " + Str(option.Label)
                + ", \"distance\": " + (int)Math.Round(option.Cell.DistanceTo(pawn.Position)) + " }";
        }

        private static string PersonalJson(Pawn pawn, PersonalTasks.Option option)
        {
            LocalTargetInfo target = option.Job.targetA;
            string distance = target.IsValid && (target.Thing == null || target.Thing.Spawned)
                ? ((int)Math.Round(target.Cell.DistanceTo(pawn.Position))).ToString()
                : "null";
            string level = option.Level.HasValue
                ? option.Level.Value.ToString("F3", System.Globalization.CultureInfo.InvariantCulture)
                : "null";
            return "{ \"key\": " + Str(option.Key)
                + ", \"category\": \"self\""
                + ", \"work\": " + Str(option.Group)
                + ", \"priority\": null, \"passion\": \"None\", \"skill\": null"
                + ", \"level\": " + level
                + ", \"label\": " + Str(option.Label)
                + ", \"distance\": " + distance + " }";
        }

        private static void Write(Pawn pawn, List<string> entries)
        {
            var incapable = new List<string>();
            var switchedOff = new List<string>();
            if (pawn.workSettings != null && pawn.workSettings.EverWork)
            {
                foreach (WorkTypeDef type in DefDatabase<WorkTypeDef>.AllDefsListForReading)
                {
                    if (!type.visible)
                        continue;
                    if (pawn.WorkTypeIsDisabled(type))
                        incapable.Add(Str(type.labelShort.CapitalizeFirst()));
                    else if (pawn.workSettings.GetPriority(type) == 0)
                        switchedOff.Add(Str(type.labelShort.CapitalizeFirst()));
                }
            }

            string current = pawn.jobs != null && pawn.jobs.curDriver != null
                ? pawn.jobs.curDriver.GetReport().CapitalizeFirst()
                : null;
            string json = "{\n  \"id\": " + Str(pawn.ThingID)
                + ",\n  \"tick\": " + Find.TickManager.TicksGame
                + ",\n  \"blocked\": " + Str(BlockedReason(pawn))
                + ",\n  \"current\": " + Str(current)
                + ",\n  \"tasks\": [" + string.Join(",\n    ", entries.ToArray()) + "]"
                + ",\n  \"incapable\": [" + string.Join(", ", incapable.ToArray()) + "]"
                + ",\n  \"switchedOff\": [" + string.Join(", ", switchedOff.ToArray()) + "]\n}\n";
            try
            {
                PawnSnapshot.WriteToFile(json, "pawnobserver_tasks_" + pawn.ThingID + ".json");
            }
            catch (IOException)
            {
                // The server is reading it; the next refresh replaces it.
            }
        }

        public static string Str(string s)
        {
            if (s == null) return "null";
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                if (c == '"' || c == '\\') sb.Append('\\').Append(c);
                else if (c < ' ') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.Append('"').ToString();
        }
    }
}
