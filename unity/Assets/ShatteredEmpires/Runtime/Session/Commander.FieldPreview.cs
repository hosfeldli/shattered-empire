using System.Collections.Generic;
using UnityEngine;

namespace SE.Runtime.Session
{
    /// <summary>
    /// World-space (map x, ground height, map z) shapes of the drag previews for a battle line and a trench, rebuilt each
    /// frame by <see cref="Commander.BuildFieldPreview"/> and painted by the HUD overlay in one vector pass (fieldcraft,
    /// 2026-12-14; user: "make the facing clear when dragging a line", "show which way a trench will go").
    /// Bounded: at most <see cref="MaxPoints"/> points and <see cref="MaxMarks"/> marks; no allocation after warm-up.
    /// </summary>
    public sealed class FieldPreviewShapes
    {
        public const int MaxPoints = 900, MaxMarks = 160;
        public enum MarkKind : byte
        {
            Chevron,      // a soft "V" pointing along Dir (the front)
            Chevron2,     // two stacked chevrons: the main facing arrow at the middle of the line
            Slot,         // where a group stands: a small ring with a facing pip along Dir
            Cap,          // a short bar across a line's end, along Dir
            Start,        // a hollow ring (where a trench begins)
            End,          // a filled dot in a ring (where it ends)
            Refused,      // a small cross: a position the server refused (skipped trench hex, unreachable slot)
        }
        /// <summary>A polyline (Fill false), or a closed polygon filled with Color (Fill true: a soft band on the front).</summary>
        public struct Stroke { public int Start, Count; public Color Color; public float Width; public bool Fill; }
        public struct Mark { public Vector3 At; public Vector2 Dir; public float Size; public Color Color; public MarkKind Kind; }
        public readonly List<Vector3> Points = new List<Vector3>(MaxPoints);
        public readonly List<Stroke> Strokes = new List<Stroke>(8);
        public readonly List<Mark> Marks = new List<Mark>(MaxMarks);

        public void Clear() { Points.Clear(); Strokes.Clear(); Marks.Clear(); }
        public bool Empty => Strokes.Count == 0 && Marks.Count == 0;

        public void BeginStroke(Color color, float width, bool fill = false) => Strokes.Add(new Stroke { Start = Points.Count, Count = 0, Color = color, Width = width, Fill = fill });
        public void Add(Vector3 p)
        {
            if (Points.Count >= MaxPoints || Strokes.Count == 0) return;
            Points.Add(p);
            var s = Strokes[Strokes.Count - 1]; s.Count++; Strokes[Strokes.Count - 1] = s;
        }
        public void AddMark(MarkKind kind, Vector3 at, Vector2 dir, float size, Color color)
        {
            if (Marks.Count >= MaxMarks) return;
            Marks.Add(new Mark { At = at, Dir = dir, Size = size, Color = color, Kind = kind });
        }
    }

    public sealed partial class Commander
    {
        bool trenchReverse;
        readonly FieldPreviewShapes fieldPreview = new FieldPreviewShapes();

        // Preview palette: soft, light, team-tinted; amber for "moved to the nearest free spot", red for refused.
        static readonly Color PreviewAmber = new Color(1f, .78f, .36f, .95f), PreviewRed = new Color(1f, .38f, .30f, .95f);

        /// <summary>
        /// The battle-line or trench drag preview for this frame, or null when neither is being drawn. Facing follows the
        /// server exactly: a battle line's front (actionOrders.frontPoint) and a trench's fire side (actionBases.trenchLine)
        /// are the left normal (-dz, dx) of each drawn segment, turned round by F (reverse). Once the server's dry run
        /// answers, slots and trench sections use the facing it returned.
        /// </summary>
        public FieldPreviewShapes BuildFieldPreview()
        {
            var s = fieldPreview;
            s.Clear();
            if (!session.ActionRts) return null;
            var c = session.CivColor(session.CivId);
            var team = new Color(c.x, c.y, c.z).gamma;
            // light and soft: the team colour lifted towards white so it reads on grass, sand and snow alike
            var tint = Color.Lerp(team, Color.white, .45f); tint.a = .92f;
            var chevron = Color.Lerp(team, Color.white, .5f); chevron.a = .9f;
            if (lineDrag && worldLine.Count >= 2) { BattleLinePreview(s, team, tint, chevron); return s; }
            if (Current == Mode.Trench && dragging && worldStroke.Count >= 2) { TrenchPreview(s, team, tint, chevron); return s; }
            return null;
        }

        Vector3 Ground(float x, float z) => new Vector3(x, session.World.GroundHeight(x, z) + .03f, z);

        /// <summary>Unit left normal (-dz, dx) of segment k (1-based) of a polyline, turned round when reversed.</summary>
        Vector2 SegmentFront(List<Vector3> line, int k, bool reverse)
        {
            float dx = session.World.Grid.DxWrap(line[k - 1].x, line[k].x), dz = line[k].z - line[k - 1].z;
            float len = Mathf.Sqrt(dx * dx + dz * dz);
            if (len < 1e-4f) return Vector2.zero;
            var n = new Vector2(-dz / len, dx / len);
            return reverse ? -n : n;
        }

        /// <summary>The front at vertex i: the mean of the fronts of the segments either side (for offsets and caps).</summary>
        Vector2 VertexFront(List<Vector3> line, int i, bool reverse)
        {
            var n = Vector2.zero;
            if (i > 0) n += SegmentFront(line, i, reverse);
            if (i < line.Count - 1) n += SegmentFront(line, i + 1, reverse);
            return n.sqrMagnitude > 1e-6f ? n.normalized : Vector2.zero;
        }

        /// <summary>
        /// The soft front band: three translucent strips from the line out to `depth` on its front side, fading outwards, so the
        /// side the troops face (or the trench fires to) is shaded at a glance.
        /// </summary>
        void FrontBand(FieldPreviewShapes s, List<Vector3> line, bool reverse, float start, float depth, Color team)
        {
            for (int band = 0; band < 3; band++)
            {
                float a = start + depth * band / 3f, b = start + depth * (band + 1) / 3f;
                var c = team; c.a = band == 0 ? .17f : band == 1 ? .10f : .05f;
                s.BeginStroke(c, 0f, true);
                for (int k = 0; k < line.Count; k++) { var f = VertexFront(line, k, reverse); s.Add(Ground(line[k].x + f.x * a, line[k].z + f.y * a)); }
                for (int k = line.Count - 1; k >= 0; k--) { var f = VertexFront(line, k, reverse); s.Add(Ground(line[k].x + f.x * b, line[k].z + f.y * b)); }
            }
        }

        float PolylineLength(List<Vector3> line)
        {
            float total = 0;
            for (int k = 1; k < line.Count; k++)
            {
                float dx = session.World.Grid.DxWrap(line[k - 1].x, line[k].x), dz = line[k].z - line[k - 1].z;
                total += Mathf.Sqrt(dx * dx + dz * dz);
            }
            return total;
        }

        /// <summary>Point and segment front at distance `at` along the polyline (wrap-aware).</summary>
        bool PointAlong(List<Vector3> line, float at, bool reverse, out float x, out float z, out Vector2 front)
        {
            float run = 0; x = z = 0; front = Vector2.zero;
            for (int k = 1; k < line.Count; k++)
            {
                var a = line[k - 1]; var b = line[k];
                float dx = session.World.Grid.DxWrap(a.x, b.x), dz = b.z - a.z, len = Mathf.Sqrt(dx * dx + dz * dz);
                if (len < 1e-4f) continue;
                if (at <= run + len || k == line.Count - 1)
                {
                    float f = Mathf.Clamp01((at - run) / len);
                    x = a.x + dx * f; z = a.z + dz * f;
                    front = SegmentFront(line, k, reverse);
                    return true;
                }
                run += len;
            }
            return false;
        }

        /// <summary>Chevrons along the front of a polyline, `offset` ahead of it, about every `spacing`; the middle one doubled.</summary>
        void FrontChevrons(FieldPreviewShapes s, List<Vector3> line, bool reverse, float offset, float spacing, Color color, bool middle)
        {
            float total = PolylineLength(line);
            if (total < .05f) return;
            int n = Mathf.Clamp(Mathf.RoundToInt(total / spacing), 1, 24);
            for (int i = 0; i < n; i++)
            {
                float at = (i + .5f) / n * total;
                if (!PointAlong(line, at, reverse, out float x, out float z, out var f) || f == Vector2.zero) continue;
                bool main = middle && (n % 2 == 1 ? i == n / 2 : false);
                if (main) continue;
                s.AddMark(FieldPreviewShapes.MarkKind.Chevron, Ground(x + f.x * offset, z + f.y * offset), f, .3f, color);
            }
            if (middle && PointAlong(line, total * .5f, reverse, out float mx, out float mz, out var mf) && mf != Vector2.zero)
            {
                var strong = color; strong.a = Mathf.Min(1f, color.a + .12f);
                s.AddMark(FieldPreviewShapes.MarkKind.Chevron2, Ground(mx + mf.x * (offset + .12f), mz + mf.y * (offset + .12f)), mf, .34f, strong);
            }
        }

        void BattleLinePreview(FieldPreviewShapes s, Color team, Color tint, Color chevron)
        {
            // the front: a soft team-tinted band on the side the troops will face, then the drawn line over it
            FrontBand(s, worldLine, lineReverse, 0f, .9f, team);
            s.BeginStroke(tint, 2f);
            for (int k = 0; k < worldLine.Count; k++) s.Add(Ground(worldLine[k].x, worldLine[k].z));
            // end caps: short bars across the line at both ends (they also show its front-back axis)
            var f0 = VertexFront(worldLine, 0, lineReverse); var f1 = VertexFront(worldLine, worldLine.Count - 1, lineReverse);
            s.AddMark(FieldPreviewShapes.MarkKind.Cap, Ground(worldLine[0].x, worldLine[0].z), f0, .16f, tint);
            s.AddMark(FieldPreviewShapes.MarkKind.Cap, Ground(worldLine[worldLine.Count - 1].x, worldLine[worldLine.Count - 1].z), f1, .16f, tint);
            // which way the troops will face: soft chevrons just in front of the line, the middle one larger
            FrontChevrons(s, worldLine, lineReverse, .62f, 1.15f, chevron, true);
            // where each group will stand, and its facing (the server's dry run; placeholders until it answers)
            if (linePreview != null && lineSlotCount > 0)
            {
                for (int i = 0; i < lineSlotCount; i++)
                {
                    ref var p = ref lineSlots[i];
                    var dir = new Vector2(Mathf.Sin(p.Face), Mathf.Cos(p.Face));
                    if (p.State == 0) { s.AddMark(FieldPreviewShapes.MarkKind.Refused, Ground(p.X, p.Z), dir, .11f, PreviewRed); continue; }
                    s.AddMark(FieldPreviewShapes.MarkKind.Slot, Ground(p.X, p.Z), dir, .14f, p.State == 2 ? PreviewAmber : tint);
                }
            }
            else
            {
                int n = Mathf.Min(units.Selected.Count, 64);
                float total = PolylineLength(worldLine);
                var dim = tint; dim.a = .45f;
                for (int i = 0; i < n && total > .01f; i++)
                    if (PointAlong(worldLine, (i + .5f) / n * total, lineReverse, out float x, out float z, out var f))
                        s.AddMark(FieldPreviewShapes.MarkKind.Slot, Ground(x, z), f, .12f, dim);
            }
        }

        void TrenchPreview(FieldPreviewShapes s, Color team, Color tint, Color chevron)
        {
            var line = worldStroke;
            int last = line.Count - 1;
            // the fire side, shaded beyond the parapet
            FrontBand(s, line, trenchReverse, .12f, .8f, team);
            // the trench path (its centre line), thin
            var path = tint; path.a = .70f;
            s.BeginStroke(path, 1.5f);
            for (int k = 0; k < line.Count; k++) s.Add(Ground(line[k].x, line[k].z));
            // the parapet: the fire side's raised edge, a bolder line just in front of the path
            s.BeginStroke(tint, 3f);
            for (int k = 0; k < line.Count; k++)
            {
                var f = VertexFront(line, k, trenchReverse);
                s.Add(Ground(line[k].x + f.x * .12f, line[k].z + f.y * .12f));
            }
            // the fire direction: a chevron out from the parapet at each section the server will dig (its own facing), else
            // along the stroke until the dry run answers; refused sections are crossed out
            bool served = actionTrenchPreview != null && strokePartCount > 0;
            if (served)
            {
                int shown = 0;
                for (int i = 0; i < strokePartCount; i++)
                {
                    ref var p = ref strokeParts[i];
                    if (!p.Ok) { s.AddMark(FieldPreviewShapes.MarkKind.Refused, Ground(p.Ax, p.Az), Vector2.up, .14f, PreviewRed); continue; }
                    if (WireStroke && i % 3 != 1) { shown++; continue; }   // R22: wire posts are .6 apart; a chevron every third
                    var dir = new Vector2(Mathf.Sin(p.Face), Mathf.Cos(p.Face));
                    s.AddMark(FieldPreviewShapes.MarkKind.Chevron, Ground(p.Ax + dir.x * .55f, p.Az + dir.y * .55f), dir, .3f, chevron);
                    shown++;
                }
                if (shown > 0) FrontChevrons(s, line, trenchReverse, .95f, 1e6f, chevron, true);   // one main arrow mid-line
            }
            else FrontChevrons(s, line, trenchReverse, .55f, 1.6f, new Color(chevron.r, chevron.g, chevron.b, chevron.a * .6f), true);
            // start and end
            var a = VertexFront(line, 0, trenchReverse); var b = VertexFront(line, last, trenchReverse);
            s.AddMark(FieldPreviewShapes.MarkKind.Start, Ground(line[0].x, line[0].z), a, .13f, tint);
            s.AddMark(FieldPreviewShapes.MarkKind.End, Ground(line[last].x, line[last].z), b, .13f, tint);
        }
    }
}
