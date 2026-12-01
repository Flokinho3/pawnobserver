using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using Verse.AI;

namespace PawnObserver
{
    // Things a colonist can be told to do for themselves: eat, sleep and recreation.
    // Each job comes from the same game code that chooses it when the colonist decides alone.
    //
    // Keys: "need|food", "need|rest" and "joy|<recreation giver>".
    public static class PersonalTasks
    {
        public sealed class Option
        {
            public Job Job;
            public string Key;
            public string Group; // heading shown to the viewer
            public string Label;
            public float? Level; // current level of the need, 0 to 1
        }

        // One step per possible task, so a list can be built a little each frame.
        public static IEnumerable<string> Keys(Pawn pawn)
        {
            if (pawn.needs == null)
                yield break;
            if (pawn.needs.food != null)
                yield return "need|food";
            if (pawn.needs.rest != null)
                yield return "need|rest";
            if (pawn.needs.joy != null)
            {
                foreach (JoyGiverDef giver in DefDatabase<JoyGiverDef>.AllDefsListForReading)
                    yield return "joy|" + giver.defName;
            }
        }

        // The job for a key, or null if the game would not give it to this colonist now.
        public static Option Find(Pawn pawn, string key)
        {
            try
            {
                if (pawn.needs == null)
                    return null;

                if (key == "need|food" && pawn.needs.food != null)
                {
                    return FromGiver(pawn, new JobGiver_GetFood(), key, "Alimentação", "Comer",
                        pawn.needs.food.CurLevelPercentage);
                }
                if (key == "need|rest" && pawn.needs.rest != null)
                {
                    return FromGiver(pawn, new JobGiver_GetRest(), key, "Descanso", "Dormir",
                        pawn.needs.rest.CurLevelPercentage);
                }
                if (key.StartsWith("joy|") && pawn.needs.joy != null)
                    return Recreation(pawn, key);
            }
            catch (Exception e)
            {
                // Recreation from other mods may fail outside the game's own decision process.
                Log.WarningOnce("[PawnObserver] Task " + key + " could not be examined: " + e, key.GetHashCode());
            }
            return null;
        }

        private static Option FromGiver(Pawn pawn, ThinkNode_JobGiver giver, string key,
            string group, string fallback, float level)
        {
            Job job = giver.TryIssueJobPackage(pawn, default(JobIssueParams)).Job;
            if (job == null || IsCurrent(pawn, job))
                return null;
            return new Option { Job = job, Key = key, Group = group, Label = Describe(pawn, job, fallback), Level = level };
        }

        private static Option Recreation(Pawn pawn, string key)
        {
            JoyGiverDef def = DefDatabase<JoyGiverDef>.GetNamedSilentFail(key.Substring(4));
            if (def == null || def.joyKind == null || !def.Worker.CanBeGivenTo(pawn))
                return null;
            if (pawn.needs.joy.tolerances.BoredOf(def.joyKind))
                return null;
            Job job = def.Worker.TryGiveJob(pawn);
            if (job == null || IsCurrent(pawn, job))
                return null;
            return new Option
            {
                Job = job,
                Key = key,
                Group = "Recreação",
                Label = Describe(pawn, job, def.joyKind.label),
                Level = pawn.needs.joy.CurLevelPercentage,
            };
        }

        private static bool IsCurrent(Pawn pawn, Job job)
        {
            return pawn.CurJob != null && pawn.CurJob.JobIsSameAs(pawn, job);
        }

        // The game's own sentence for the job ("Jogando xadrez."), in the game's language.
        private static string Describe(Pawn pawn, Job job, string fallback)
        {
            try
            {
                string report = job.MakeDriver(pawn).GetReport();
                if (!string.IsNullOrEmpty(report))
                    return report.TrimEnd('.').CapitalizeFirst();
            }
            catch (Exception)
            {
                // Some jobs can only describe themselves once started.
            }
            return fallback.CapitalizeFirst();
        }
    }
}
