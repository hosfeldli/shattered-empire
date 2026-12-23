using SE.Runtime.CameraControl;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Body cam overlay (2026-12-23): while a unit's point of view is shown the interface steps aside (as with the
    /// hide-interface key) and the frame carries the camera's own burn-in: a recording dot, the unit's call sign and
    /// type, a running timestamp, a short key hint, an eye button to leave, and SIGNAL LOST when the unit falls.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Set by GameBootstrap: open the unit's point of view (or leave it when it is the one shown).
        /// Null when the body cam is off (-perf-off bodycam).</summary>
        public static System.Action<int> BodyCamToggle;
        /// <summary>The unit whose point of view is shown, or -1.</summary>
        public static System.Func<int> BodyCamUnit;

        VisualElement bcLayer, bcDot;
        Label bcId, bcClock, bcHint, bcLost, bcAlert;
        bool bcCanDrive;
        bool bcShown;
        int bcChildren = -1, bcClockSecond = -1, bcUnit = -1;
        float bcOpenedAt;

        /// <summary>The eye on a single selected unit's card (Hud.Selection.cs).</summary>
        void BodyCamEye(VisualElement head, int id)
        {
            if (BodyCamToggle == null) return;
            var b = UiKit.IconButton("eye", () => BodyCamToggle?.Invoke(id), "Body cam: see through this unit's eyes (" + HudKey("bodycam", "V") + ")", head, 30);
            b.AddToClassList("se-sel-eye");
        }

        /// <summary>Per frame from GameBootstrap (Present).</summary>
        public void DrawBodyCam(BodyCam cam)
        {
            bool on = cam != null && cam.Viewing && !MenuVisible;
            if (!on)
            {
                if (bcShown)
                {
                    bcShown = false;
                    for (int i = 0; i < root.childCount; i++) { var c = root[i]; if (c != bcLayer) c.style.visibility = StyleKeyword.Null; }
                    if (bcLayer != null) bcLayer.style.display = DisplayStyle.None;
                    if (hudHidden) { hudHiddenChildren = -1; ApplyHudHidden(); }
                }
                return;
            }
            if (bcLayer == null) BuildBodyCam();
            if (bcLayer.parent == null) root.Add(bcLayer);
            if (!bcShown || root.childCount != bcChildren)
            {
                // the interface steps aside (lazily built elements too), the burn-in stays on top
                bcChildren = root.childCount;
                for (int i = 0; i < root.childCount; i++) { var c = root[i]; if (c != bcLayer && c != mainMenu) c.style.visibility = Visibility.Hidden; }
                bcLayer.style.display = DisplayStyle.Flex;
                bcLayer.BringToFront();
                if (!bcShown) bcOpenedAt = Time.unscaledTime;
                bcShown = true;
            }
            if (bcUnit != cam.UnitId)
            {
                bcUnit = cam.UnitId;
                bcId.text = $"UNIT {cam.UnitId % 10000:0000}  ·  {NameOf("UNITS", cam.UnitType).ToUpperInvariant()}";
                bcOpenedAt = Time.unscaledTime;
            }
            if (cam.CanDrive != bcCanDrive || bcHint.text.Length == 0)
            {
                // bodycam2: the controls (driving only one's own ground units; otherwise the view can only be looked around)
                bcCanDrive = cam.CanDrive;
                bcHint.text = (bcCanDrive ? "Mouse: look  ·  W A S D: move  ·  " : "Mouse: look  ·  ") + "Left Alt: free the cursor  ·  "
                    + HudKey("bodycam", "V") + ", Escape or right click: back to command";
            }
            // bodycam2: critical notices stay, small: an attack on your forces as one line under the timestamp
            bool alert = attackUntil > 0 && attackText != null;
            bcAlert.style.display = alert ? DisplayStyle.Flex : DisplayStyle.None;
            if (alert && bcAlert.text != attackText.text) bcAlert.text = attackText.text;
            var now = System.DateTime.Now;
            int sec = now.Hour * 3600 + now.Minute * 60 + now.Second;
            if (sec != bcClockSecond) { bcClockSecond = sec; bcClock.text = now.ToString("yyyy-MM-dd  HH:mm:ss"); }
            float age = Time.unscaledTime - bcOpenedAt;
            bcHint.style.opacity = Mathf.Clamp01(1f - (age - 3.5f) / .8f);
            bcDot.style.opacity = (Time.unscaledTime % 1.2f) < .7f ? 1f : .15f;
            bool lost = cam.Mode == BodyCam.State.Lost && cam.LostTime > .3f;
            bcLost.style.display = lost ? DisplayStyle.Flex : DisplayStyle.None;
        }

        void BuildBodyCam()
        {
            bcLayer = El("se-bc", root);
            bcLayer.pickingMode = PickingMode.Ignore;
            var top = El("se-bc-top", bcLayer); top.pickingMode = PickingMode.Ignore;
            var rec = El("se-bc-rec", top); rec.pickingMode = PickingMode.Ignore;
            bcDot = El("se-bc-dot", rec); bcDot.pickingMode = PickingMode.Ignore;
            L("REC", "se-bc-text", rec).pickingMode = PickingMode.Ignore;
            bcClock = L("", "se-bc-text", top); bcClock.pickingMode = PickingMode.Ignore;
            bcId = L("", "se-bc-text se-bc-id", bcLayer); bcId.pickingMode = PickingMode.Ignore;
            bcHint = L("", "se-bc-hint", bcLayer); bcHint.pickingMode = PickingMode.Ignore;
            bcAlert = L("", "se-bc-text se-bc-alert", bcLayer); bcAlert.pickingMode = PickingMode.Ignore;
            bcAlert.style.display = DisplayStyle.None;
            bcLost = L("SIGNAL LOST", "se-bc-lost", bcLayer); bcLost.pickingMode = PickingMode.Ignore;
            bcLost.style.display = DisplayStyle.None;
            var exit = UiKit.IconButton("eye", () => BodyCamToggle?.Invoke(-1), "Back to the command view", bcLayer, 34);
            exit.AddToClassList("se-bc-exit");
        }
    }
}
