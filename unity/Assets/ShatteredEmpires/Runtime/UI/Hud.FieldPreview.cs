using System;
using System.Collections.Generic;
using SE.Runtime.Session;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// The battle-line and trench drag previews (fieldcraft, 2026-12-14), painted by the battle overlay: the commander builds
    /// the shapes in world space (<see cref="Commander.BuildFieldPreview"/>), they are projected here once per frame and
    /// painted in the overlay's single vector pass. Thin lines with a soft dark under-stroke, team-tinted chevrons for the
    /// front, a small ring with a facing pip for each group's slot, the trench's parapet, start and end.
    /// Crash guards (PainterGuard): every projected point is checked, every segment is clipped to the visible panel, and
    /// the counts are capped (<see cref="FieldPreviewShapes.MaxPoints"/>, <see cref="FieldPreviewShapes.MaxMarks"/>).
    /// </summary>
    public sealed partial class Hud
    {
        sealed class FieldPreviewPaint
        {
            public struct Run { public int Start, Count; public Color Color; public float Width; public bool Fill; }
            public struct Glyph { public Vector2 P, Dir; public float Size; public Color Color; public FieldPreviewShapes.MarkKind Kind; }
            public readonly List<Vector2> Points = new List<Vector2>(FieldPreviewShapes.MaxPoints);
            /// <summary>Point i is usable (in front of the camera and within the sane range).</summary>
            public readonly List<bool> Valid = new List<bool>(FieldPreviewShapes.MaxPoints);
            public readonly List<Run> Runs = new List<Run>(8);
            public readonly List<Glyph> Glyphs = new List<Glyph>(FieldPreviewShapes.MaxMarks);

            public void Clear() { Points.Clear(); Valid.Clear(); Runs.Clear(); Glyphs.Clear(); }

            public int Hash(int h)
            {
                h = h * 17 + Points.Count * 3 + Glyphs.Count * 7;
                for (int i = 0; i < Points.Count; i++) h = Mix(Mix(h, Points[i].x), Points[i].y);
                foreach (var g in Glyphs) h = Mix(Mix(Mix(Mix(h, g.P.x), g.P.y), g.Dir.x * 64f), g.Dir.y * 64f) * 31 + g.Color.GetHashCode() + (int)g.Kind;
                foreach (var r in Runs) h = h * 31 + r.Color.GetHashCode();
                return h;
            }
            static int Mix(int h, float v) => unchecked(h * 31 + (int)Mathf.Round(PainterGuard.Ok(v) ? v * 4f : 0f));

            static readonly Color Shadow = new Color(0f, 0f, 0f, .38f);

            public void Paint(Painter2D p2, Rect clip)
            {
                p2.lineCap = LineCap.Round; p2.lineJoin = LineJoin.Round;
                // soft bands first (filled polygons; every corner must be usable, and is clamped into the clip box)
                foreach (var r in Runs)
                {
                    if (!r.Fill || r.Count < 3) continue;
                    bool ok = true;
                    for (int i = r.Start; i < r.Start + r.Count && ok; i++) ok = Valid[i];
                    if (!ok) continue;
                    p2.fillColor = r.Color;
                    p2.BeginPath();
                    for (int i = r.Start; i < r.Start + r.Count; i++)
                    {
                        var q = Points[i];
                        q = new Vector2(Mathf.Clamp(q.x, clip.xMin, clip.xMax), Mathf.Clamp(q.y, clip.yMin, clip.yMax));
                        if (i == r.Start) p2.MoveTo(q); else p2.LineTo(q);
                    }
                    p2.ClosePath(); p2.Fill();
                }
                // lines: a soft dark under-stroke first (reads on snow and sand), then the line itself
                for (int pass = 0; pass < 2; pass++)
                    foreach (var r in Runs)
                    {
                        if (r.Fill) continue;
                        p2.strokeColor = pass == 0 ? new Color(0f, 0f, 0f, Shadow.a * r.Color.a) : r.Color;
                        p2.lineWidth = PainterGuard.Width(pass == 0 ? r.Width + 2.2f : r.Width);
                        StrokeRun(p2, r, clip);
                    }
                foreach (var g in Glyphs)
                {
                    if (!PainterGuard.Ok(g.P) || !clip.Contains(g.P) || !PainterGuard.OkDir(g.Dir)) continue;
                    float s = Mathf.Clamp(g.Size, 2f, 40f);
                    var d = g.Dir; var n = new Vector2(-d.y, d.x);
                    switch (g.Kind)
                    {
                        case FieldPreviewShapes.MarkKind.Chevron: Chevron(p2, g.P, d, n, s, g.Color, 2f); break;
                        case FieldPreviewShapes.MarkKind.Chevron2:
                            Chevron(p2, g.P - d * s * .42f, d, n, s, g.Color, 2.6f);
                            Chevron(p2, g.P + d * s * .42f, d, n, s, g.Color, 2.6f);
                            break;
                        case FieldPreviewShapes.MarkKind.Slot:
                            // a disc with a ring, and a pip just outside it in the facing direction
                            // a small ring (where it stands) and a detached arrowhead just beyond it (which way it faces)
                            p2.fillColor = new Color(g.Color.r, g.Color.g, g.Color.b, g.Color.a * .18f);
                            p2.BeginPath(); p2.Arc(g.P, s, 0f, 360f); p2.ClosePath(); p2.Fill();
                            p2.strokeColor = Shadow; p2.lineWidth = 3f; PainterGuard.Ring(p2, g.P, s);
                            p2.strokeColor = g.Color; p2.lineWidth = 1.4f; PainterGuard.Ring(p2, g.P, s);
                            Arrowhead(p2, g.P + d * (s + 2.5f + s * .35f), d, n, s * .7f, g.Color);
                            break;
                        case FieldPreviewShapes.MarkKind.Cap:
                            Segment(p2, g.P - d * s, g.P + d * s, g.Color, 2f);
                            break;
                        case FieldPreviewShapes.MarkKind.Start:
                            p2.strokeColor = Shadow; p2.lineWidth = 4f; PainterGuard.Ring(p2, g.P, s);
                            p2.strokeColor = g.Color; p2.lineWidth = 2f; PainterGuard.Ring(p2, g.P, s);
                            break;
                        case FieldPreviewShapes.MarkKind.End:
                            p2.strokeColor = Shadow; p2.lineWidth = 4f; PainterGuard.Ring(p2, g.P, s);
                            p2.strokeColor = g.Color; p2.lineWidth = 2f; PainterGuard.Ring(p2, g.P, s);
                            p2.fillColor = g.Color;
                            p2.BeginPath(); p2.Arc(g.P, s * .5f, 0f, 360f); p2.ClosePath(); p2.Fill();
                            break;
                        case FieldPreviewShapes.MarkKind.Refused:
                            float k = s * .7f;
                            Segment(p2, g.P + new Vector2(-k, -k), g.P + new Vector2(k, k), g.Color, 2f);
                            Segment(p2, g.P + new Vector2(-k, k), g.P + new Vector2(k, -k), g.Color, 2f);
                            break;
                    }
                }
            }

            /// <summary>A solid chevron whose point leads along d (a notched arrowhead), with a soft dark rim.</summary>
            static void Chevron(Painter2D p2, Vector2 c, Vector2 d, Vector2 n, float s, Color color, float width)
            {
                float t = Mathf.Clamp(width * .13f, .26f, .4f);   // arm thickness as a share of the size
                var tip = c + d * s * .5f; var l = c - d * s * .4f + n * s * .8f; var r = c - d * s * .4f - n * s * .8f;
                var notch = tip - d * s * t * 1.25f; var l2 = l + d * s * t; var r2 = r + d * s * t;
                p2.lineJoin = LineJoin.Round;
                p2.strokeColor = new Color(0f, 0f, 0f, Shadow.a * color.a); p2.lineWidth = 2f;
                p2.fillColor = color;
                p2.BeginPath(); p2.MoveTo(tip); p2.LineTo(l); p2.LineTo(l2); p2.LineTo(notch); p2.LineTo(r2); p2.LineTo(r); p2.ClosePath();
                p2.Stroke(); p2.Fill();
            }

            /// <summary>A small solid triangle pointing along d.</summary>
            static void Arrowhead(Painter2D p2, Vector2 c, Vector2 d, Vector2 n, float s, Color color)
            {
                p2.strokeColor = new Color(0f, 0f, 0f, Shadow.a * color.a); p2.lineWidth = 1.6f; p2.fillColor = color;
                p2.BeginPath(); p2.MoveTo(c + d * s * .8f); p2.LineTo(c - d * s * .5f + n * s * .75f); p2.LineTo(c - d * s * .5f - n * s * .75f); p2.ClosePath();
                p2.Stroke(); p2.Fill();
            }

            static void Segment(Painter2D p2, Vector2 a, Vector2 b, Color color, float width)
            {
                for (int pass = 0; pass < 2; pass++)
                {
                    p2.strokeColor = pass == 0 ? new Color(0f, 0f, 0f, Shadow.a * color.a) : color;
                    p2.lineWidth = pass == 0 ? width + 2f : width;
                    p2.BeginPath(); p2.MoveTo(a); p2.LineTo(b); p2.Stroke();
                }
            }

            /// <summary>One polyline, clipped segment by segment to the visible panel (a new sub-path wherever it leaves it).</summary>
            void StrokeRun(Painter2D p2, Run r, Rect clip)
            {
                p2.BeginPath();
                bool open = false; Vector2 last = default;
                for (int i = r.Start + 1; i < r.Start + r.Count; i++)
                {
                    if (!Valid[i - 1] || !Valid[i]) { open = false; continue; }
                    Vector2 a = Points[i - 1], b = Points[i];
                    if (!PainterGuard.ClipSegment(ref a, ref b, clip)) { open = false; continue; }
                    if (!open || (a - last).sqrMagnitude > .01f) p2.MoveTo(a);
                    p2.LineTo(b);
                    last = b; open = true;
                }
                p2.Stroke();
            }
        }

        /// <summary>
        /// Projects the commander's drag preview into the overlay (or clears it). toScreen: map point with height → screen
        /// pixels (z &lt;= 0 behind the camera). Glyph sizes follow the zoom (a world size projected), within readable bounds.
        /// </summary>
        void ProjectFieldPreview(FieldPreviewPaint paint, Func<Vector3, Vector3> toScreen)
        {
            paint.Clear();
            var shapes = commander.BuildFieldPreview();
            if (shapes == null || shapes.Empty) return;
            foreach (var p in shapes.Points)
            {
                var sp = toScreen(p);
                bool ok = sp.z > 0f && PainterGuard.Finite(sp) && PainterGuard.Ok(new Vector2(sp.x, sp.y));
                paint.Points.Add(ok ? ToPanel(sp) : Vector2.zero);
                paint.Valid.Add(ok);
            }
            foreach (var s in shapes.Strokes) paint.Runs.Add(new FieldPreviewPaint.Run { Start = s.Start, Count = s.Count, Color = s.Color, Width = s.Width, Fill = s.Fill });
            foreach (var m in shapes.Marks)
            {
                var sp = toScreen(m.At);
                if (sp.z <= 0f || !PainterGuard.Finite(sp) || !PainterGuard.Ok(new Vector2(sp.x, sp.y))) continue;
                var at = ToPanel(sp);
                // the direction and size on screen: project a point Size ahead along the map direction
                var ahead = toScreen(m.At + new Vector3(m.Dir.x * m.Size, 0f, m.Dir.y * m.Size));
                if (ahead.z <= 0f || !PainterGuard.Finite(ahead)) continue;
                var delta = ToPanel(ahead) - at;
                float len = delta.magnitude;
                var dir = len > 1e-3f ? delta / len : Vector2.up;
                float size = Mathf.Clamp(len, MinGlyph(m.Kind), MaxGlyph(m.Kind));
                paint.Glyphs.Add(new FieldPreviewPaint.Glyph { P = at, Dir = dir, Size = size, Color = m.Color, Kind = m.Kind });
            }
        }

        static float MinGlyph(FieldPreviewShapes.MarkKind k) => k == FieldPreviewShapes.MarkKind.Chevron2 ? 9f : k == FieldPreviewShapes.MarkKind.Chevron ? 8f : 4f;
        static float MaxGlyph(FieldPreviewShapes.MarkKind k) => k == FieldPreviewShapes.MarkKind.Chevron2 ? 22f : k == FieldPreviewShapes.MarkKind.Chevron ? 18f : 11f;
    }
}
