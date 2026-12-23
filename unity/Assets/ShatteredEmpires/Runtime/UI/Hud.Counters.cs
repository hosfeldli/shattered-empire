using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Counters you can see (fb/matchreport, 2026-12-22; Round 4 of the fun and visuals plan).
    /// <para>Battle markers: the server sends a compact 'cx' event when a hit's weapon-class multiplier is strong either way
    /// (matchReport.counterMark: at most one per target every 2 s, 30 a second per match). Each becomes a short floating word
    /// over the struck unit, EFFECTIVE (amber) or RESISTED (steel), that rises and fades in 1.4 s. Low clutter by design: a
    /// pool of <see cref="CounterPool"/> labels (no per-event allocation), the client's own once-per-target limit, nearby
    /// markers of the same kind fold into one ("EFFECTIVE ×3"), only on screen and only from tactical to operational zoom.</para>
    /// <para>Adaptation notices: the server's 'adapt' notes (the AI's composition response told you it is answering your
    /// army) show for 7 s as a small intel strip under the top bar ("ENEMY ADAPTING · Red Pact is massing anti-armor squads
    /// and field guns against your armour."); the line also stays in the event log.</para>
    /// Cost: per frame, one projection per live marker (at most 16) and style writes only when a value changes.
    /// </summary>
    public sealed partial class Hud
    {
        const int CounterPool = 16;
        const float CounterLife = 1.4f, CounterPer = 1.8f, CounterMaxZoom = 72f, CounterMerge = 46f;

        struct CounterMark
        {
            public int Id, Fold;
            public bool Effective, Live, Shown, Visited;
            public float At, Opacity;
            public Vector3 Last;
            public bool HasLast;
            public Label Label;
            public VisualElement Box;   // fb/readable: what moves and shows (a centring slot round the plated label; the label itself with -perf-off readable)
            public Vector2 Panel;
        }

        readonly CounterMark[] counterMarks = new CounterMark[CounterPool];
        readonly Dictionary<int, float> counterSeen = new Dictionary<int, float>(64);
        readonly List<int> counterScratch = new List<int>(64);
        VisualElement counterLayer;
        bool counterLogged, counterShownLogged;   // one log line each per session (the first marker received, the first shown)
        static readonly string[] EffectiveText = { "EFFECTIVE", "EFFECTIVE", "EFFECTIVE ×2", "EFFECTIVE ×3", "EFFECTIVE ×4", "EFFECTIVE ×5", "EFFECTIVE ×6", "EFFECTIVE ×7", "EFFECTIVE ×8", "EFFECTIVE ×9+" };
        static readonly string[] ResistedText = { "RESISTED", "RESISTED", "RESISTED ×2", "RESISTED ×3", "RESISTED ×4", "RESISTED ×5", "RESISTED ×6", "RESISTED ×7", "RESISTED ×8", "RESISTED ×9+" };

        /// <summary>From GameBootstrap.PresentEvents: a 'cx' event (effective: d = 1; resisted: d = -1).</summary>
        public void NoteCounter(int targetId, bool effective, float time)
        {
            if (!session.ActionRts || targetId < 0 || SE.Runtime.PerfFlags.OffCounters) return;
            if (counterSeen.TryGetValue(targetId, out float last) && time - last < CounterPer && time >= last) return;
            if (counterSeen.Count >= 128)
            {
                counterScratch.Clear();
                foreach (var kv in counterSeen) if (time - kv.Value >= CounterPer || time < kv.Value) counterScratch.Add(kv.Key);
                foreach (int id in counterScratch) counterSeen.Remove(id);
            }
            counterSeen[targetId] = time;
            if (!counterLogged) { counterLogged = true; Debug.Log("HUD counters: first marker " + (effective ? "effective" : "resisted") + " on unit " + targetId + " at " + time.ToString("0.0")); }
            // a free slot, else the oldest
            int slot = -1; float oldest = float.MaxValue;
            for (int i = 0; i < CounterPool; i++)
            {
                if (!counterMarks[i].Live) { slot = i; break; }
                if (counterMarks[i].At < oldest) { oldest = counterMarks[i].At; slot = i; }
            }
            ref var m = ref counterMarks[slot];
            m.Id = targetId; m.Effective = effective; m.At = time; m.Live = true; m.HasLast = false; m.Fold = 1; m.Opacity = -1f;
        }

        void EnsureCounterLayer()
        {
            if (counterLayer != null) return;
            counterLayer = El("se-cx-layer", null);
            counterLayer.pickingMode = PickingMode.Ignore;
            root.Insert(Mathf.Min(1, root.childCount), counterLayer);
            for (int i = 0; i < CounterPool; i++)
            {
                // fb/readable (2026-12-23): a light word on a dark plate with a coloured edge, centred in a fixed-width slot, so it
                // reads over smoke, fire and snow alike; -perf-off readable keeps the old bare words (before shots)
                bool plate = !SE.Runtime.PerfFlags.OffReadable;
                VisualElement box = plate ? El("se-cx-slot", counterLayer) : null;
                var l = L("", plate ? "se-cx se-cx--plate" : "se-cx", plate ? box : counterLayer);
                l.pickingMode = PickingMode.Ignore;
                if (box != null) box.pickingMode = PickingMode.Ignore;
                (box ?? l).style.display = DisplayStyle.None;
                counterMarks[i].Label = l;
                counterMarks[i].Box = box ?? l;
            }
        }

        /// <summary>Hides every marker (the overlay is off: menu, hidden interface, legacy ruleset).</summary>
        void HideCounterMarks()
        {
            if (counterLayer == null) return;
            for (int i = 0; i < CounterPool; i++) { ref var m = ref counterMarks[i]; m.Live = false; SetMarkShown(ref m, false); }
        }

        static void SetMarkShown(ref CounterMark m, bool on)
        {
            if (m.Shown == on || m.Box == null) return;
            m.Shown = on;
            m.Box.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Per frame from <see cref="DrawBattleOverlay"/> (which has the projection).</summary>
        void UpdateCounterMarks(Func<Vector3, Vector3> toScreen, Func<int, Vector3?> unitAt, float time, float zoom)
        {
            EnsureCounterLayer();
            bool far = zoom > CounterMaxZoom;
            for (int k = 0; k < CounterPool; k++) { counterMarks[k].Visited = false; counterMarks[k].Fold = 1; }
            // newest first, so a fresh marker is the one that stays when two fold together
            for (int pass = 0; pass < CounterPool; pass++)
            {
                int i = -1; float newest = float.MinValue;
                for (int k = 0; k < CounterPool; k++)
                {
                    ref var c = ref counterMarks[k];
                    if (c.Live && !c.Visited && c.At > newest) { newest = c.At; i = k; }
                }
                if (i < 0) break;
                ref var m = ref counterMarks[i];
                m.Visited = true;
                float age = time - m.At;
                if (age > CounterLife || age < -1f) { m.Live = false; SetMarkShown(ref m, false); continue; }
                if (far) { SetMarkShown(ref m, false); continue; }
                var at = unitAt(m.Id);
                if (at.HasValue) { m.Last = at.Value; m.HasLast = true; }
                if (!m.HasLast) { SetMarkShown(ref m, false); continue; }
                var sp = toScreen(m.Last + new Vector3(0, .42f, 0));
                if (sp.z <= 0 || sp.x < 0 || sp.y < 0 || sp.x > Screen.width || sp.y > Screen.height) { SetMarkShown(ref m, false); continue; }
                var panel = ToPanel(sp);
                // fold into a newer marker of the same kind close by (placed earlier this frame)
                int into = -1;
                for (int k = 0; k < CounterPool; k++)
                {
                    if (k == i) continue;
                    ref var o = ref counterMarks[k];
                    if (!o.Live || !o.Visited || !o.Shown || o.Effective != m.Effective) continue;
                    if ((o.Panel - panel).sqrMagnitude < CounterMerge * CounterMerge) { into = k; break; }
                }
                if (into >= 0)
                {
                    ref var o = ref counterMarks[into];
                    o.Fold++;
                    SetCounterText(ref o);
                    SetMarkShown(ref m, false);
                    continue;
                }
                m.Panel = panel;
                if (!counterShownLogged) { counterShownLogged = true; Debug.Log("HUD counters: first marker shown at panel " + panel + " (zoom " + zoom.ToString("0.0") + ")"); }
                SetMarkShown(ref m, true);
                SetCounterText(ref m);
                // rise 22 px over its life; in over .12 s, out over the last .45 s
                float rise = Mathf.SmoothStep(0f, 22f, age / CounterLife);
                float opacity = Mathf.Clamp01(age / .12f) * Mathf.Clamp01((CounterLife - age) / .45f);
                float half = m.Box == m.Label ? 60f : 110f;   // the slot's half width (se-cx-slot 220 px; the bare word 120)
                m.Box.style.translate = new Translate(panel.x - half, panel.y - (m.Box == m.Label ? 18f : 24f) - rise);
                if (Mathf.Abs(opacity - m.Opacity) > .02f) { m.Opacity = opacity; m.Box.style.opacity = opacity; }
            }
        }

        static void SetCounterText(ref CounterMark m)
        {
            int n = Mathf.Clamp(m.Fold, 1, 9);
            string text = m.Effective ? EffectiveText[n] : ResistedText[n];
            if (m.Label.text != text) m.Label.text = text;
            m.Label.EnableInClassList("se-cx--eff", m.Effective);
            m.Label.EnableInClassList("se-cx--res", !m.Effective);
        }

        // ------------------------------------------------------------------ the AI adapts to your army
        VisualElement adaptStrip;
        Label adaptText;
        IVisualElementScheduledItem adaptHide;

        /// <summary>From Notes: a server 'adapt' note (matchReport.pollAI): the enemy has changed its production against you.</summary>
        void AdaptNotice(string text)
        {
            if (SE.Runtime.PerfFlags.OffCounters) return;
            if (adaptStrip == null)
            {
                adaptStrip = UiKit.Fx(El("se-adapt glass", root), "se-fx--down");
                adaptStrip.pickingMode = PickingMode.Ignore;
                L("ENEMY ADAPTING", "se-adapt-title", adaptStrip).pickingMode = PickingMode.Ignore;
                adaptText = L("", "se-adapt-text", adaptStrip);
                adaptText.pickingMode = PickingMode.Ignore;
            }
            adaptText.text = text;
            UiKit.Show(adaptStrip);
            if (adaptHide == null) adaptHide = adaptStrip.schedule.Execute(() => UiKit.Hide(adaptStrip)).StartingIn(7000);
            else adaptHide.ExecuteLater(7000);
        }
    }
}
