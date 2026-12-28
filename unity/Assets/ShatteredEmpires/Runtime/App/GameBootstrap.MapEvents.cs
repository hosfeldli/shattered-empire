using SE.Runtime.Session;
using SE.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.App
{
    /// <summary>
    /// Map events (Round 4, 2026-12-22; server mapEvents.js, econ <c>mev</c> → <see cref="ClientSession.MapEvents"/>):
    /// the storm, the one event left (the flood and the supply drop were removed 2026-12-28). On the minimap, a storm's
    /// area (or a ring round the whole disc) with its warning countdown as a sweeping arc, through
    /// <see cref="Minimap.EventsOverlay"/>. The storm itself needs nothing more: the server stamps its cloud, rain and
    /// storm into the regional weather, so the weather presentation and the atmosphere darken and rain under it.
    /// The warning banner and its countdown are Hud.Shell (UpdateDominance). Nothing runs while no event is on.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        Minimap mevMap;
        System.Func<Painter2D, float, bool> mevDraw;

        void UpdateMapEvents(float dt)
        {
            if (session == null) return;
            var list = session.MapEvents;
            var map = hud?.Map;
            if (map != mevMap)
            {
                if (mevMap != null && mevMap.EventsOverlay == mevDraw) mevMap.EventsOverlay = null;
                mevMap = map;
            }
            mevDraw ??= DrawMapEvents;
            if (map != null) map.EventsOverlay = list.Count > 0 ? mevDraw : null;
        }

        static readonly Color MevStorm = new Color(.52f, .66f, .92f, 1f);

        /// <summary>A countdown arc: the share of <paramref name="frac"/> (1 full, 0 gone) of a circle, clockwise from the top.</summary>
        static void MevArc(Painter2D p, Vector2 c, float r, float frac, Color col, float width)
        {
            frac = Mathf.Clamp01(frac);
            if (frac <= .01f || !PainterGuard.Ok(c, r)) return;
            p.strokeColor = col; p.lineWidth = width; p.lineCap = LineCap.Round;
            p.BeginPath(); p.Arc(c, r, -90f, -90f + 360f * frac); p.Stroke();
        }

        bool DrawMapEvents(Painter2D p, float now)
        {
            var m = mevMap;
            if (m == null || session == null || session.MapEvents.Count == 0) return false;
            float t = Time.time, pulse = .5f + .5f * Mathf.Sin(now * 4.5f);
            foreach (var e in session.MapEvents)
            {
                float left = e.LeftAt(t, session.MapEventsAt);
                bool warn = e.Phase == MapEventRecord.Warning;
                if (e.Kind == MapEventRecord.Storm)
                {
                    float warnFrac = left / 45f, liveFrac = left / 120f;
                    if (e.Radius <= 0f)
                    {
                        // the whole map: a band round the disc
                        var c = Minimap.DiscCentre; float r = Minimap.DiscRadius - 3f;
                        p.strokeColor = new Color(MevStorm.r, MevStorm.g, MevStorm.b, warn ? .25f + .35f * pulse : .55f); p.lineWidth = warn ? 3f : 5f;
                        PainterGuard.Ring(p, c, r);
                        MevArc(p, c, r - 5f, warn ? warnFrac : liveFrac, new Color(1f, 1f, 1f, .85f), 2f);
                        continue;
                    }
                    if (!m.MapToPanel(e.X, e.Z, 2f, out var sc)) continue;
                    float rr = Mathf.Clamp(e.Radius * m.MapScale, 4f, Minimap.DiscRadius * .9f);
                    p.fillColor = new Color(.16f, .2f, .3f, warn ? .14f + .08f * pulse : .3f);
                    if (PainterGuard.Ok(sc, rr)) { p.BeginPath(); p.Arc(sc, rr, 0f, 360f); p.ClosePath(); p.Fill(); }
                    p.strokeColor = new Color(MevStorm.r, MevStorm.g, MevStorm.b, warn ? .45f + .4f * pulse : .85f); p.lineWidth = 1.6f;
                    PainterGuard.Ring(p, sc, rr);
                    MevArc(p, sc, rr + 3f, warn ? warnFrac : liveFrac, new Color(1f, 1f, 1f, .9f), 2f);
                    // no-fly mark: a struck-through ring at the centre
                    p.strokeColor = new Color(1f, 1f, 1f, .85f); p.lineWidth = 1.3f;
                    PainterGuard.Ring(p, sc, 3.2f);
                    p.BeginPath(); p.MoveTo(sc + new Vector2(-2.3f, 2.3f)); p.LineTo(sc + new Vector2(2.3f, -2.3f)); p.Stroke();
                }
            }
            return true;
        }
    }
}
