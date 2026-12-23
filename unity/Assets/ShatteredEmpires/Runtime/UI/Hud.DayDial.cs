using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    public sealed partial class Hud
    {
        DayDial dayDial;

        /// <summary>daynight (2026-12-23): the time of day beside the match clock. <paramref name="c"/> is seconds into the
        /// cycle (0 sunrise), or -1 with the cycle off (the dial hides).</summary>
        public void SetDayTime(float c, float period, float day) => dayDial?.Set(c, period, day);

        /// <summary>Captures (the daynight HUD check): whether the dial is showing.</summary>
        public bool DevDayDialShown => dayDial != null && dayDial.style.display == DisplayStyle.Flex;

        /// <summary>Captures (the daynight HUD check): the pause menu open on its Settings page (Graphics, where the
        /// "Day-night cycle" switch is), or closed.</summary>
        public void DevSettingsPage(bool open)
        {
            if (!open) { ClosePauseMenu(true); return; }
            OpenPauseMenu();
            pausePages?.Push("settings", PauseSettings, true);
        }

        /// <summary>
        /// A small sky arc over a horizon line: the sun crosses it by day (warm, low and amber at dawn and dusk), the moon by
        /// night (pale blue). Repainted only when the body moves a visible step (about 120 steps an arc), not per frame.
        /// </summary>
        sealed class DayDial : VisualElement
        {
            float u = -1f; bool night; int shownStep = int.MinValue;

            public DayDial()
            {
                pickingMode = PickingMode.Ignore;
                AddToClassList("se-clock-day");
                style.display = DisplayStyle.None;
                generateVisualContent += Paint;
            }

            public void Set(float c, float period, float day)
            {
                bool on = c >= 0f && period > 0f;
                style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
                if (!on) { shownStep = int.MinValue; return; }
                night = c >= day;
                u = night ? (c - day) / Mathf.Max(1f, period - day) : c / Mathf.Max(1f, day);
                int step = Mathf.RoundToInt(u * 120f) + (night ? 1000 : 0);
                if (step == shownStep) return;
                shownStep = step;
                MarkDirtyRepaint();
            }

            void Paint(MeshGenerationContext ctx)
            {
                var r = contentRect;
                if (u < 0f || r.width < 4 || r.height < 4 || !PainterGuard.Usable(r)) return;
                var p = ctx.painter2D;
                float rad = Mathf.Min(r.width * .5f, r.height) - 2f;
                var o = new Vector2(r.center.x, r.yMax - 1.5f);
                p.lineCap = LineCap.Round;
                p.lineWidth = 1.2f; p.strokeColor = new Color(.93f, .89f, .80f, .35f);
                p.BeginPath(); p.Arc(o, rad, 180f, 360f); p.Stroke();
                p.lineWidth = 1.4f; p.strokeColor = new Color(.93f, .89f, .80f, .7f);
                p.BeginPath(); p.MoveTo(o + new Vector2(-rad - 2f, 0f)); p.LineTo(o + new Vector2(rad + 2f, 0f)); p.Stroke();
                float a = Mathf.PI * (1f + u);
                var b = o + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rad;
                float low = 1f - Mathf.Sin(Mathf.PI * u);   // near the horizon at the ends of the arc
                p.fillColor = night ? new Color(.74f, .82f, 1f) : Color.Lerp(new Color(1f, .86f, .42f), new Color(1f, .58f, .3f), low * low);
                p.BeginPath(); p.Arc(b, night ? 2.6f : 3.1f, 0f, 360f); p.ClosePath(); p.Fill();
                if (night)
                {
                    // a crescent: the moon's disc with a bite of the panel's colour out of it
                    p.fillColor = new Color(.03f, .05f, .055f, .95f);
                    p.BeginPath(); p.Arc(b + new Vector2(1.3f, -.9f), 2.1f, 0f, 360f); p.ClosePath(); p.Fill();
                }
            }
        }
    }
}
