using RimWorld;
using UnityEngine;
using Verse;

namespace PawnObserver
{
    // Small floating window with one button. Clicking it saves a snapshot of the current map.
    public sealed class PawnObserverCaptureWindow : Window
    {
        public PawnObserverCaptureWindow()
        {
            doCloseX = false;
            doCloseButton = false;
            closeOnCancel = false;
            closeOnClickedOutside = false;
            absorbInputAroundWindow = false;
            preventCameraMotion = false;
            draggable = true;
        }

        public override Vector2 InitialSize
        {
            // Includes the window margin (18 on each side) around two buttons.
            get { return new Vector2(240f, 120f); }
        }

        public override void DoWindowContents(Rect inRect)
        {
            Rect orders = new Rect(inRect.x, inRect.y + 44f, inRect.width, 36f);
            string state = ViewerOrders.Enabled ? "Comandos: ligados" : "Comandos: desligados";
            if (Widgets.ButtonText(orders, state))
                ViewerOrders.Enabled = !ViewerOrders.Enabled;

            Rect button = new Rect(inRect.x, inRect.y, inRect.width, 36f);
            if (Widgets.ButtonText(button, "Capturar momento"))
            {
                Map map = Find.CurrentMap;
                if (map == null)
                    return;

                try
                {
                    string file = PawnSnapshot.CaptureNow(map);
                    Messages.Message("Snapshot salvo: " + file, MessageTypeDefOf.NeutralEvent, false);
                }
                catch (System.Exception e)
                {
                    Log.Warning("[PawnObserver] Capture failed: " + e);
                }
            }
        }
    }
}
