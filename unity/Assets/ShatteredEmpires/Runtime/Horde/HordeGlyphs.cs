using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Blight's vector glyphs (blight-ui 2026-12-13): drawn with Painter2D so they never depend on a font having
    /// ➤ ☠ ⚠. Shared by the wave panel, the screen-edge threat markers and the minimap overlay. Every glyph is drawn
    /// centred on <c>c</c> inside a circle of radius <c>r</c>, on a 1:1 grid, one weight per size (DESIGN_SYSTEM.md Icons).
    /// </summary>
    public static class HordeGlyphs
    {
        public enum Kind : byte { Sigil, Hive, Heart, Gate, Skull, Warn, Mass, Clock, Trophy }

        /// <summary>The Blight palette: restrained, sickly; red only for danger (DESIGN_SYSTEM.md colour rules).</summary>
        public static readonly Color Rot = new Color(.66f, .78f, .36f), RotDim = new Color(.47f, .56f, .27f), Danger = new Color(.93f, .38f, .29f),
            Ember = new Color(.95f, .6f, .32f), Amber = new Color(.94f, .74f, .34f), Ink = new Color(.03f, .04f, .03f, .9f), Bone = new Color(.91f, .88f, .8f);

        public static void Draw(Painter2D p, Kind kind, Vector2 c, float r, Color col)
        {
            if (!SE.Runtime.UI.PainterGuard.Ok(c, r) || r > 256f) return;   // 0.8.1 crash guard: no NaN or runaway sizes
            var ink = new Color(Ink.r, Ink.g, Ink.b, Ink.a * col.a);
            switch (kind)
            {
                case Kind.Sigil:
                {
                    // a spore: a ring with six barbs and a seed in the middle
                    p.strokeColor = col; p.lineWidth = Mathf.Max(1.2f, r * .16f); p.lineCap = LineCap.Round;
                    p.BeginPath(); p.Arc(c, r * .5f, 0f, 360f); p.ClosePath(); p.Stroke();
                    for (int k = 0; k < 6; k++)
                    {
                        float a = (k * 60f + 30f) * Mathf.Deg2Rad;
                        var d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                        p.BeginPath(); p.MoveTo(c + d * r * .68f); p.LineTo(c + d * r * .98f); p.Stroke();
                    }
                    Disc(p, c, r * .2f, col);
                    break;
                }
                case Kind.Hive:
                {
                    // a swollen mound with dark vents
                    p.fillColor = col;
                    p.BeginPath();
                    p.Arc(c + new Vector2(0, r * .62f), r * .95f, 180f, 360f);
                    p.ClosePath(); p.Fill();
                    Disc(p, c + new Vector2(-r * .32f, r * .2f), r * .15f, ink);
                    Disc(p, c + new Vector2(r * .3f, r * .28f), r * .13f, ink);
                    Disc(p, c + new Vector2(0, -r * .32f), r * .14f, ink);
                    break;
                }
                case Kind.Heart:
                {
                    // the Heart: a core inside a ribbed cage
                    Disc(p, c, r * .46f, col);
                    p.strokeColor = col; p.lineWidth = Mathf.Max(1.2f, r * .14f); p.lineCap = LineCap.Round;
                    p.BeginPath(); p.Arc(c, r * .84f, 200f, 340f); p.Stroke();
                    p.BeginPath(); p.Arc(c, r * .84f, 20f, 160f); p.Stroke();
                    Disc(p, c, r * .16f, ink);
                    break;
                }
                case Kind.Gate:
                {
                    // an arch: two posts and a lintel arc
                    p.strokeColor = col; p.lineWidth = Mathf.Max(1.4f, r * .2f); p.lineCap = LineCap.Butt; p.lineJoin = LineJoin.Round;
                    p.BeginPath();
                    p.MoveTo(c + new Vector2(-r * .62f, r * .9f)); p.LineTo(c + new Vector2(-r * .62f, -r * .1f));
                    p.Arc(c + new Vector2(0, -r * .1f), r * .62f, 180f, 360f);
                    p.LineTo(c + new Vector2(r * .62f, r * .9f));
                    p.Stroke();
                    p.BeginPath(); p.MoveTo(c + new Vector2(-r * .95f, r * .9f)); p.LineTo(c + new Vector2(r * .95f, r * .9f)); p.Stroke();
                    break;
                }
                case Kind.Skull:
                {
                    Disc(p, c + new Vector2(0, -r * .12f), r * .72f, col);
                    p.fillColor = col;
                    p.BeginPath();
                    p.MoveTo(c + new Vector2(-r * .4f, r * .3f)); p.LineTo(c + new Vector2(r * .4f, r * .3f));
                    p.LineTo(c + new Vector2(r * .34f, r * .9f)); p.LineTo(c + new Vector2(-r * .34f, r * .9f));
                    p.ClosePath(); p.Fill();
                    Disc(p, c + new Vector2(-r * .28f, -r * .1f), r * .19f, ink);
                    Disc(p, c + new Vector2(r * .28f, -r * .1f), r * .19f, ink);
                    p.fillColor = ink;
                    p.BeginPath(); p.MoveTo(c + new Vector2(0, r * .16f)); p.LineTo(c + new Vector2(r * .1f, r * .34f)); p.LineTo(c + new Vector2(-r * .1f, r * .34f)); p.ClosePath(); p.Fill();
                    break;
                }
                case Kind.Warn:
                {
                    p.fillColor = col; p.lineJoin = LineJoin.Round;
                    p.BeginPath();
                    p.MoveTo(c + new Vector2(0, -r * .92f)); p.LineTo(c + new Vector2(r * .96f, r * .78f)); p.LineTo(c + new Vector2(-r * .96f, r * .78f));
                    p.ClosePath(); p.Fill();
                    p.fillColor = ink;
                    p.BeginPath();
                    p.MoveTo(c + new Vector2(-r * .1f, -r * .36f)); p.LineTo(c + new Vector2(r * .1f, -r * .36f));
                    p.LineTo(c + new Vector2(r * .06f, r * .26f)); p.LineTo(c + new Vector2(-r * .06f, r * .26f)); p.ClosePath(); p.Fill();
                    Disc(p, c + new Vector2(0, r * .5f), r * .1f, ink);
                    break;
                }
                case Kind.Mass:
                {
                    // claw marks: three raking strokes
                    p.strokeColor = col; p.lineWidth = Mathf.Max(1.4f, r * .2f); p.lineCap = LineCap.Round;
                    for (int k = -1; k <= 1; k++)
                    {
                        var o = new Vector2(k * r * .42f, 0);
                        p.BeginPath(); p.MoveTo(c + o + new Vector2(r * .22f, -r * .78f));
                        p.QuadraticCurveTo(c + o + new Vector2(r * .12f, 0), c + o + new Vector2(-r * .22f, r * .78f)); p.Stroke();
                    }
                    break;
                }
                case Kind.Clock:
                {
                    p.strokeColor = col; p.lineWidth = Mathf.Max(1.2f, r * .16f); p.lineCap = LineCap.Round;
                    p.BeginPath(); p.Arc(c, r * .82f, 0f, 360f); p.ClosePath(); p.Stroke();
                    p.BeginPath(); p.MoveTo(c + new Vector2(0, -r * .5f)); p.LineTo(c); p.LineTo(c + new Vector2(r * .38f, r * .2f)); p.Stroke();
                    break;
                }
                case Kind.Trophy:
                {
                    p.fillColor = col;
                    p.BeginPath();
                    p.MoveTo(c + new Vector2(-r * .62f, -r * .8f)); p.LineTo(c + new Vector2(r * .62f, -r * .8f));
                    p.BezierCurveTo(c + new Vector2(r * .62f, r * .05f), c + new Vector2(r * .3f, r * .25f), c + new Vector2(0, r * .25f));
                    p.BezierCurveTo(c + new Vector2(-r * .3f, r * .25f), c + new Vector2(-r * .62f, r * .05f), c + new Vector2(-r * .62f, -r * .8f));
                    p.ClosePath(); p.Fill();
                    p.BeginPath(); p.MoveTo(c + new Vector2(-r * .1f, r * .2f)); p.LineTo(c + new Vector2(r * .1f, r * .2f)); p.LineTo(c + new Vector2(r * .14f, r * .62f)); p.LineTo(c + new Vector2(-r * .14f, r * .62f)); p.ClosePath(); p.Fill();
                    p.BeginPath(); p.MoveTo(c + new Vector2(-r * .46f, r * .62f)); p.LineTo(c + new Vector2(r * .46f, r * .62f)); p.LineTo(c + new Vector2(r * .46f, r * .86f)); p.LineTo(c + new Vector2(-r * .46f, r * .86f)); p.ClosePath(); p.Fill();
                    break;
                }
            }
        }

        public static void Disc(Painter2D p, Vector2 c, float r, Color col)
        {
            if (!SE.Runtime.UI.PainterGuard.Ok(c, r)) return;
            p.fillColor = col;
            p.BeginPath(); p.Arc(c, r, 0f, 360f); p.ClosePath(); p.Fill();
        }

        /// <summary>
        /// An arrowhead pointing along <paramref name="dir"/> (unit vector) with its tip at <paramref name="tip"/>: a notched
        /// chevron with a dark keyline, so it reads on bright ground and dark ground alike.
        /// </summary>
        public static void Arrow(Painter2D p, Vector2 tip, Vector2 dir, float size, Color col)
        {
            if (!SE.Runtime.UI.PainterGuard.Ok(tip) || !SE.Runtime.UI.PainterGuard.OkDir(dir) || !(size > 0f && size < 256f)) return;
            var side = new Vector2(-dir.y, dir.x);
            var back = tip - dir * size;
            var notch = tip - dir * size * .62f;
            p.fillColor = col; p.strokeColor = new Color(Ink.r, Ink.g, Ink.b, .75f * col.a); p.lineWidth = 1.2f; p.lineJoin = LineJoin.Miter;
            p.BeginPath();
            p.MoveTo(tip); p.LineTo(back + side * size * .62f); p.LineTo(notch); p.LineTo(back - side * size * .62f);
            p.ClosePath(); p.Fill(); p.Stroke();
        }
    }

    /// <summary>A small element that draws one <see cref="HordeGlyphs"/> glyph; repaints only when its look changes.</summary>
    public sealed class HordeGlyph : VisualElement
    {
        HordeGlyphs.Kind kind;
        Color color;

        public HordeGlyph(HordeGlyphs.Kind kind, Color color, string cls = null)
        {
            this.kind = kind; this.color = color;
            pickingMode = PickingMode.Ignore;
            if (!string.IsNullOrEmpty(cls)) AddToClassList(cls);
            generateVisualContent += ctx =>
            {
                var r = contentRect;
                if (r.width < 2 || r.height < 2) return;
                HordeGlyphs.Draw(ctx.painter2D, this.kind, r.center, Mathf.Min(r.width, r.height) * .5f, this.color);
            };
        }

        public void Set(HordeGlyphs.Kind k, Color c)
        {
            if (k == kind && c == color) return;
            kind = k; color = c;
            MarkDirtyRepaint();
        }
    }
}
