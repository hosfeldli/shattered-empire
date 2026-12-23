using SE.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;
using G = SE.Runtime.Horde.HordeGlyphs;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Blight on the minimap (blight-ui 2026-12-13), drawn through <see cref="Minimap.Overlay"/>:
    /// <list type="bullet">
    /// <item>lane maps: each open gate's approach as a line into the gate with an arrowhead; the gate the next wave comes
    /// through pulses amber between waves, the gate in use is red during a wave, other open gates are faint;</item>
    /// <item>during a wave, the largest creature masses as soft red blots sized by their count (a darker core for heavies);</item>
    /// <item>tunnelling warnings as small pulsing triangles; Purge's Heart as a ring (shielded) or a red pulsing ring (exposed).</item>
    /// </list>
    /// A few paths per frame while it shows; nothing is allocated.
    /// </summary>
    public sealed class HordeMinimap
    {
        readonly HordeState state;
        Minimap map;
        public readonly System.Func<Painter2D, float, bool> Draw;

        public HordeMinimap(HordeState s)
        {
            state = s;
            Draw = Paint;
        }

        /// <summary>Hooks onto (or off) the minimap; idempotent.</summary>
        public void Attach(Minimap m, bool on)
        {
            if (on)
            {
                if (map != m && map != null && map.Overlay == Draw) map.Overlay = null;
                map = m;
                if (m != null && m.Overlay != Draw) m.Overlay = Draw;
            }
            else if (map != null)
            {
                if (map.Overlay == Draw) map.Overlay = null;
                map = null;
            }
        }

        /// <summary>
        /// blightatmo: an arc on the minimap's rim facing map (x, z), as seen from the disc's centre: a soft wide band under a
        /// bright one, both pulsing (beat 0..1), wider and stronger as the wave nears (hurry 0..1).
        /// </summary>
        static bool RimEdge(Painter2D p, Minimap m, float x, float z, Color col, float beat, float hurry)
        {
            if (!m.MapToPanelFree(x, z, out var at)) return false;
            var c = Minimap.DiscCentre;
            var d = at - c;
            if (d.sqrMagnitude < 1f) return false;
            float a = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg, half = 16f + 10f * hurry, r = Minimap.DiscRadius - 3f;
            p.lineCap = LineCap.Round;
            p.strokeColor = new Color(col.r, col.g, col.b, (.12f + .18f * beat) * (.6f + .4f * hurry)); p.lineWidth = 9f;
            p.BeginPath(); p.Arc(c, r, a - half - 6f, a + half + 6f); p.Stroke();
            p.strokeColor = new Color(col.r, col.g, col.b, .45f + .5f * beat); p.lineWidth = 2.5f + 2f * beat * hurry;
            p.BeginPath(); p.Arc(c, r, a - half, a + half); p.Stroke();
            return true;
        }

        bool Paint(Painter2D p, float now)
        {
            var s = state;
            var m = map;
            if (m == null || !s.Active) return false;
            bool anim = false;
            float pulse = .5f + .5f * Mathf.Sin(now * 5f);
            bool between = s.Phase == HordeState.Prep || s.Phase == HordeState.Breather;

            // gates and their approaches
            foreach (var l in s.Lanes)
            {
                if (l.State == HordeState.LaneClosed) continue;
                bool next = l.State == HordeState.LaneNext && between, active = l.State == HordeState.LaneActive;
                if (!m.MapToPanel(l.X, l.Z, 6f, out var gate)) continue;
                Color col = active ? G.Danger : next ? G.Amber : new Color(G.RotDim.r, G.RotDim.g, G.RotDim.b, .55f);
                bool hasFrom = m.MapToPanel(l.AX, l.AZ, 40f, out var from);
                var dir = hasFrom ? gate - from : Vector2.down;
                float len = dir.magnitude;
                dir = len > .5f ? dir / len : Vector2.down;
                if (hasFrom && len > 4f)
                {
                    p.strokeColor = new Color(col.r, col.g, col.b, (next || active ? .85f : .45f) * col.a); p.lineWidth = next || active ? 2f : 1.2f; p.lineCap = LineCap.Round;
                    p.BeginPath(); p.MoveTo(from); p.LineTo(gate - dir * 4f); p.Stroke();
                }
                if (next || active)
                {
                    G.Arrow(p, gate, dir, 7f, new Color(col.r, col.g, col.b, 1f));
                    p.strokeColor = new Color(col.r, col.g, col.b, .35f + .55f * pulse); p.lineWidth = 1.5f;
                    p.BeginPath(); p.Arc(gate, 8f + 3f * pulse, 0f, 360f); p.ClosePath(); p.Stroke();
                    anim = true;
                }
                else G.Arrow(p, gate, dir, 5f, col);
            }

            // blightatmo (2026-12-22): a pulsing edge on the rim toward where the next wave will arrive (the next lanes' gates,
            // else the living hives), amber through the breather and quickening over its last 20 s, red for the first 10 s
            // of the wave as it pours in
            bool arriving = s.Phase == HordeState.Wave && s.Countdown <= 10;
            if ((between || arriving) && !s.IsOutbreak)
            {
                float hurry = between ? 1f - Mathf.Clamp01(s.Countdown / 20f) : 1f;
                float beat = .5f + .5f * Mathf.Sin(now * (3f + 5f * hurry));
                var rim = arriving ? G.Danger : G.Amber;
                int drawn = 0;
                bool lanes = s.Lanes.Count > 0;
                if (lanes)
                    foreach (var l in s.Lanes)
                    {
                        if (drawn >= 4) break;
                        if (l.State == (arriving ? HordeState.LaneActive : HordeState.LaneNext) && RimEdge(p, m, l.X, l.Z, rim, beat, hurry)) drawn++;
                    }
                else
                    foreach (var h in s.Hives)
                    {
                        if (drawn >= 4) break;
                        if (h.Flag == 0 && h.Hp > 0 && RimEdge(p, m, h.X, h.Z, rim, beat, hurry)) drawn++;
                    }
                anim |= drawn > 0;
            }

            // the creature masses during a wave
            if (s.Phase == HordeState.Wave)
            {
                int n = 0;
                foreach (var t in s.Threats)
                {
                    if (n++ >= 8) break;
                    if (t.Count < 3 && t.Heavy == 0) continue;
                    if (!m.MapToPanel(t.X, t.Z, 4f, out var c)) continue;
                    float r = Mathf.Clamp(2.5f + Mathf.Sqrt(Mathf.Max(0, t.Count)) * .8f, 3f, 11f);
                    G.Disc(p, c, r, new Color(G.Danger.r, G.Danger.g, G.Danger.b, .28f));
                    p.strokeColor = new Color(G.Danger.r, G.Danger.g, G.Danger.b, .8f); p.lineWidth = 1.2f;
                    PainterGuard.Ring(p, c, r);
                    if (t.Heavy > 0) G.Disc(p, c, Mathf.Min(3.5f, r * .45f), new Color(.5f, .08f, .05f, .95f));
                }
            }

            // tunnels about to open
            foreach (var b in s.Burrows)
            {
                if (!m.MapToPanel(b.x, b.y, 4f, out var c)) continue;
                G.Draw(p, G.Kind.Warn, c, 5f + pulse, new Color(G.Ember.r, G.Ember.g, G.Ember.b, .7f + .3f * pulse));
                anim = true;
            }

            // Spore Spires (the Mire's anti-air, server mireSpires.js): a dark spike with an ember edge; burning ones flicker
            foreach (var sp in s.Spires)
            {
                if (!m.MapToPanel(sp.X, sp.Z, 4f, out var c) || !SE.Runtime.UI.PainterGuard.Ok(c, 6f)) continue;
                float hgt = 4f + 3f * Mathf.Clamp01(sp.Grown);
                p.fillColor = G.Ink;
                p.strokeColor = sp.State == 2 ? new Color(G.Danger.r, G.Danger.g, G.Danger.b, .5f + .5f * pulse) : G.Ember;
                p.lineWidth = 1.2f;
                p.BeginPath(); p.MoveTo(c + new Vector2(0f, -hgt)); p.LineTo(c + new Vector2(2.4f, 2.5f)); p.LineTo(c + new Vector2(-2.4f, 2.5f)); p.ClosePath();
                p.Fill(); p.Stroke();
                anim |= sp.State == 2;
            }

            // the Mire's moves (miremoves, server mireMoves.js): an arrow from where it gathers to where it strikes and a
            // pulsing ring there; amber while told, red once it acts
            foreach (var mv in s.Moves)
            {
                if (!m.MapToPanel(mv.X, mv.Z, 6f, out var tgt) || !SE.Runtime.UI.PainterGuard.Ok(tgt, 8f)) continue;
                var col = mv.Phase == MireMoves.Tell ? G.Amber : G.Danger;
                if (m.MapToPanel(mv.SX, mv.SZ, 20f, out var src))
                {
                    var dir = tgt - src;
                    float len = dir.magnitude;
                    if (len > 3f)
                    {
                        dir /= len;
                        p.strokeColor = new Color(col.r, col.g, col.b, .85f); p.lineWidth = 1.8f; p.lineCap = LineCap.Round;
                        p.BeginPath(); p.MoveTo(src); p.LineTo(tgt - dir * 4f); p.Stroke();
                        G.Arrow(p, tgt, dir, 6f, col);
                    }
                }
                p.strokeColor = new Color(col.r, col.g, col.b, .4f + .6f * pulse); p.lineWidth = 1.6f;
                p.BeginPath(); p.Arc(tgt, 6f + 3f * pulse, 0f, 360f); p.ClosePath(); p.Stroke();
                anim = true;
            }

            // Purge: the Heart
            foreach (var h in s.Hives)
            {
                if (h.Flag != 1 || !m.MapToPanel(h.X, h.Z, 6f, out var c)) continue;
                bool exposed = s.HivesLeft == 0;
                var col = exposed ? G.Danger : G.Rot;
                p.strokeColor = new Color(col.r, col.g, col.b, exposed ? .5f + .5f * pulse : .85f); p.lineWidth = 2f;
                p.BeginPath(); p.Arc(c, exposed ? 6f + 2f * pulse : 6f, 0f, 360f); p.ClosePath(); p.Stroke();
                G.Disc(p, c, 2.4f, col);
                anim |= exposed;
            }
            return anim;
        }
    }
}
