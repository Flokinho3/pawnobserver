using System;
using System.IO;
using RimWorld;
using UnityEngine;
using Verse;
using Verse.AI;

namespace PawnObserver
{
    // Orders from viewers. The browser only sends an intention (colonist + task key); the mod decides.
    // Every order is checked again with the game's own rules before the colonist receives it.
    //
    // The server writes one pawnobserver_order_*.txt file per order, with four lines:
    // order id, colonist id, task key. The result goes to pawnobserver_orderresult_<colonist>.json.
    public static class ViewerOrders
    {
        private const float CheckSeconds = 0.25f;
        private const double MaxAgeSeconds = 10; // older orders (e.g. sent while the game was closed) are dropped

        // The player can switch viewer control off in the PawnObserver window.
        public static bool Enabled = true;

        private static float _nextCheck;

        public static void Update(Map map)
        {
            if (Time.realtimeSinceStartup < _nextCheck)
                return;
            _nextCheck = Time.realtimeSinceStartup + CheckSeconds;

            try
            {
                foreach (string file in Directory.GetFiles(GenFilePaths.SaveDataFolderPath, "pawnobserver_order_*.txt"))
                {
                    double age = (DateTime.UtcNow - File.GetLastWriteTimeUtc(file)).TotalSeconds;
                    string[] lines = File.ReadAllLines(file);
                    File.Delete(file); // each order is handled once
                    if (age <= MaxAgeSeconds && lines.Length >= 3)
                        Handle(map, lines[0], lines[1], lines[2]);
                }
            }
            catch (IOException)
            {
                // A file is still being written; it is picked up on the next check.
            }
            catch (Exception e)
            {
                Log.Warning("[PawnObserver] Viewer order failed: " + e);
            }
        }

        private static void Handle(Map map, string orderId, string pawnId, string key)
        {
            Pawn pawn = WorkTasks.FindColonist(map, pawnId);
            if (pawn == null)
                return; // only colonists of this map; also keeps the id safe for the file name

            string message;
            bool ok = false;
            try
            {
                ok = TryOrder(pawn, key, out message);
            }
            catch (Exception e)
            {
                message = "O jogo não conseguiu executar a tarefa.";
                Log.Warning("[PawnObserver] Viewer order " + key + " failed: " + e);
            }

            string json = "{ \"order\": " + WorkTasks.Str(orderId) + ", \"ok\": " + (ok ? "true" : "false")
                + ", \"message\": " + WorkTasks.Str(message) + " }";
            PawnSnapshot.WriteToFile(json, "pawnobserver_orderresult_" + pawn.ThingID + ".json");
            WorkTasks.Refresh(pawn.ThingID);
        }

        private static bool TryOrder(Pawn pawn, string key, out string message)
        {
            if (!Enabled)
            {
                message = "O jogador desligou os comandos.";
                return false;
            }
            string blocked = WorkTasks.BlockedReason(pawn);
            if (blocked != null)
            {
                message = "Agora não é possível: " + blocked + ".";
                return false;
            }

            if (key.StartsWith("need|") || key.StartsWith("joy|"))
                return TryPersonalOrder(pawn, key, out message);

            string[] parts = key.Split('|');
            WorkGiverDef giver = parts.Length == 3 ? DefDatabase<WorkGiverDef>.GetNamedSilentFail(parts[0]) : null;
            var scanner = giver != null ? giver.Worker as WorkGiver_Scanner : null;
            if (scanner == null || !WorkTasks.IsStillAllowed(pawn, scanner))
            {
                message = "Este colono não pode fazer essa tarefa agora.";
                return false;
            }

            WorkTasks.Option option = null;
            if (parts[1] == "t")
            {
                foreach (Thing thing in pawn.Map.listerThings.AllThings)
                {
                    if (thing.ThingID == parts[2])
                    {
                        option = WorkTasks.ForThing(pawn, scanner, thing);
                        break;
                    }
                }
            }
            else if (parts[1] == "c")
            {
                string[] xz = parts[2].Split(',');
                int x, z;
                if (xz.Length == 2 && int.TryParse(xz[0], out x) && int.TryParse(xz[1], out z))
                    option = WorkTasks.ForCell(pawn, scanner, new IntVec3(x, 0, z));
            }

            if (option == null)
            {
                message = "A tarefa não está mais disponível.";
                return false;
            }

            // The same call the game makes when the player picks "prioritize" in the right-click menu.
            option.Job.workGiverDef = scanner.def;
            if (!pawn.jobs.TryTakeOrderedJobPrioritizedWork(option.Job, scanner, option.Cell))
            {
                message = "O jogo recusou a tarefa.";
                return false;
            }

            message = pawn.LabelShort + ": " + option.Label;
            Announce(message, pawn, key);
            return true;
        }

        // Eating, sleeping and recreation: the job is built again by the game before being given.
        private static bool TryPersonalOrder(Pawn pawn, string key, out string message)
        {
            PersonalTasks.Option option = PersonalTasks.Find(pawn, key);
            if (option == null)
            {
                message = "A tarefa não está mais disponível.";
                return false;
            }
            if (!pawn.jobs.TryTakeOrderedJob(option.Job, JobTag.Misc))
            {
                message = "O jogo recusou a tarefa.";
                return false;
            }
            message = pawn.LabelShort + ": " + option.Label;
            Announce(message, pawn, key);
            return true;
        }

        private static void Announce(string message, Pawn pawn, string key)
        {
            Messages.Message("Espectador → " + message, pawn, MessageTypeDefOf.SilentInput, false);
            Log.Message("[PawnObserver] Viewer order accepted: " + message + " (" + key + ")");
        }
    }
}
