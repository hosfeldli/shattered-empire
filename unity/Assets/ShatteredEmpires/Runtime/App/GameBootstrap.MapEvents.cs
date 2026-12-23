using System.Collections.Generic;
using SE.Runtime.Rendering;
using SE.Runtime.Session;
using SE.Runtime.UI;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace SE.Runtime.App
{
    /// <summary>
    /// Map events (Round 4, 2026-12-22; server mapEvents.js, econ <c>mev</c> → <see cref="ClientSession.MapEvents"/>):
    /// <list type="bullet">
    /// <item>minimap: a storm's area (or a ring round the whole disc) with its warning countdown as a sweeping arc, a flood's
    /// crossing, a supply drop's crate with its countdown (red and pulsing while two sides stand on it), through
    /// <see cref="Minimap.EventsOverlay"/>;</item>
    /// <item>the flood: the water rising over the flooded river hexes through the warning, standing high while it lasts and
    /// falling away at its end. Two small dynamic meshes fitted to the flooded hexes (SE/FloodWater; polish 2026-12-23):
    /// opaque, muddy water that hides the river ribbon and the bases of trees standing in it and fades to clear at a ragged
    /// margin, and a wet, darkened bank band just outside it;</item>
    /// <item>the supply drop: a thin orange signal-smoke column over the landing point through the warning and over the crate
    /// while it waits (the crate itself is an ordinary pickup, CityRenderer);</item>
    /// <item>the storm needs nothing here: the server stamps its cloud, rain and storm into the regional weather, so the
    /// weather presentation and the atmosphere darken and rain under it.</item>
    /// </list>
    /// The warning banner and its countdown are Hud.Shell (UpdateDominance). Nothing runs while no event is on.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        Minimap mevMap;
        System.Func<Painter2D, float, bool> mevDraw;
        Mesh mevMesh;
        readonly List<Vector3> mevVerts = new List<Vector3>(256);
        readonly List<Vector3> mevNormals = new List<Vector3>(256);
        readonly List<Color> mevColors = new List<Color>(256);
        readonly List<int> mevTris = new List<int>(768);
        Mesh mevBankMesh;
        Material mevWaterMat, mevBankMat;
        readonly List<Vector3> mevBankVerts = new List<Vector3>(256);
        readonly List<Color> mevBankColors = new List<Color>(256);
        readonly List<int> mevBankTris = new List<int>(768);
        readonly Dictionary<int, float> mevLevels = new Dictionary<int, float>(32);
        readonly int[] mevNb = new int[6];
        readonly bool[] mevWet = new bool[6];
        readonly float[] mevCorner = new float[6], mevCornerIn = new float[6];
        int mevFloodId = -1;
        float mevLevel, mevMeshAt, mevBuiltLevel = -1f, mevBuiltFocus, mevSmokeAt, mevChurnAt;
        const float FloodWarn = 40f;   // server MAP_EVENTS.flood.warn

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
            if (list.Count == 0 || !session.World.Ready) { mevFloodId = -1; mevLevel = 0f; return; }
            float now = Time.time;
            MapEventRecord flood = null;
            foreach (var e in list)
            {
                if (e.Kind == MapEventRecord.Flood && flood == null) flood = e;
                else if (e.Kind == MapEventRecord.Drop && fx != null)
                {
                    var p = new float3(e.X, 0f, e.Z);
                    p.x = session.World.Grid.NearX(p.x, rts.Focus.x);
                    if (now >= mevSmokeAt && Near(p, Mathf.Max(30f, rts.Distance * 2f))) fx.SignalSmoke(p, e.Phase == MapEventRecord.Warning ? .8f : 1f);
                }
            }
            if (now >= mevSmokeAt) mevSmokeAt = now + .12f;
            FloodWater(flood, now, dt);
        }

        /// <summary>The flood's water: eased up through the warning (to about half), up fully once it breaks, down over its last 12 s.</summary>
        void FloodWater(MapEventRecord e, float now, float dt)
        {
            if (e == null) { mevFloodId = -1; mevLevel = 0f; return; }
            if (e.Id != mevFloodId) { mevFloodId = e.Id; mevLevel = 0f; mevBuiltLevel = -1f; }
            float left = e.LeftAt(now, session.MapEventsAt);
            float target = e.Phase == MapEventRecord.Warning ? .5f * Mathf.Clamp01(1f - left / FloodWarn) : Mathf.Clamp01(left / 12f);
            mevLevel = Mathf.MoveTowards(mevLevel, target, dt * (e.Phase == MapEventRecord.Warning ? .05f : .12f));
            if (mevLevel <= .005f || e.TileCount == 0) return;
            var world = session.World;
            var g = world.Grid;
            // rebuilt ten times a second while the level moves, or when the view moves to another wrap copy
            float copy = g.NearX(g.CenterX(e.Tiles[0]), rts.Focus.x);
            if (mevMesh == null || (now >= mevMeshAt && Mathf.Abs(mevLevel - mevBuiltLevel) > .002f) || Mathf.Abs(copy - mevBuiltFocus) > 1f)
            {
                mevMeshAt = now + .1f; mevBuiltLevel = mevLevel; mevBuiltFocus = copy;
                BuildFloodMesh(e, mevLevel);
            }
            if (mevMesh == null || mevVerts.Count == 0) return;
            if (mevWaterMat == null) MevMaterials();
            var bounds = mevMesh.bounds; bounds.Expand(1.5f);
            if (mevBankMesh != null && mevBankVerts.Count > 0)
                Graphics.RenderMesh(new RenderParams(mevBankMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false }, mevBankMesh, 0, Matrix4x4.identity);
            Graphics.RenderMesh(new RenderParams(mevWaterMat) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true }, mevMesh, 0, Matrix4x4.identity);
            // the rising water's churn at the banks, close in only
            if (fx != null && e.Phase == MapEventRecord.Live && mevLevel < .98f && now >= mevChurnAt && rts.Distance < 30f)
            {
                mevChurnAt = now + .3f;
                int t = e.Tiles[(int)(now * 7f) % e.TileCount];
                float x = g.NearX(g.CenterX(t), rts.Focus.x), z = g.CenterZ(t);
                fx.FloodChurn(new float3(x, mevHexLevel(t, mevLevel), z), .6f);
            }
        }

        // two materials of SE/FloodWater: the muddy water, and the wet bank band that multiplies the ground darker
        void MevMaterials()
        {
            var shader = Resources.Load<Shader>("Shaders/FloodWater");
            if (shader == null) { Debug.LogError("Shattered Empires: missing shader Shaders/FloodWater"); shader = RenderResources.WaterSurface.shader; }
            var waves = RenderResources.WaterSurface != null && RenderResources.WaterSurface.HasTexture("_WaterTex") ? RenderResources.WaterSurface.GetTexture("_WaterTex") : null;
            mevWaterMat = new Material(shader) { name = "SE flood water", renderQueue = (int)RenderQueue.Transparent - 40 };
            mevWaterMat.SetFloat("_Bank", 0f); mevWaterMat.SetFloat("_Src", (float)BlendMode.SrcAlpha); mevWaterMat.SetFloat("_Dst", (float)BlendMode.OneMinusSrcAlpha);
            if (waves != null) mevWaterMat.SetTexture("_WaterTex", waves);
            mevBankMat = new Material(shader) { name = "SE flood bank", renderQueue = (int)RenderQueue.Transparent - 62 };
            mevBankMat.SetFloat("_Bank", 1f); mevBankMat.SetFloat("_Src", (float)BlendMode.DstColor); mevBankMat.SetFloat("_Dst", (float)BlendMode.Zero);
        }

        // a flooded hex's water height at level k (0..1): from its bed up to a little over its banks
        float mevHexLevel(int t, float k)
        {
            var world = session.World; var g = world.Grid;
            float cx = g.CenterX(t), cz = g.CenterZ(t), bed = world.GroundHeight(cx, cz), bank = 0f;
            for (int s = 0; s < 6; s++) { float a = s * Mathf.PI / 3f; bank += world.GroundHeight(cx + Mathf.Sin(a) * .95f, cz + Mathf.Cos(a) * .95f); }
            bank /= 6f;
            float full = Mathf.Max(bed + .3f, bank + .1f);
            return bed + .01f + (full - bed) * k;
        }

        bool MevFlooded(MapEventRecord e, int t)
        {
            if (t < 0) return false;
            for (int i = 0; i < e.TileCount; i++) if (e.Tiles[i] == t) return true;
            return false;
        }

        // the hex across edge d (between corners d and d + 1; corner k sits at angle 60k from map +z, radius 1)
        int MevAcross(int t, int d)
        {
            var g = session.World.Grid;
            float a = (d * 60f + 30f) * Mathf.Deg2Rad;
            return g.TileAt(g.CenterX(t) + Mathf.Sin(a) * 1.7320508f, g.CenterZ(t) + Mathf.Cos(a) * 1.7320508f);
        }

        /// <summary>
        /// The flood's two meshes, fitted to the flooded hexes (mapevents polish, 2026-12-23):
        /// <list type="bullet">
        /// <item>the water: per hex a fan over its true outline (6 corners and 6 edge midpoints, radius 1). Heights are shared
        /// at corners (the mean of the flooded hexes meeting there), so the surface is one continuous sheet. Vertex r is 1
        /// inside and 0 on the flood's outline, so the margin fades (SE/FloodWater breaks that edge with noise);</item>
        /// <item>the wet bank: a band along every outline edge, from a little inside the water out onto the ground, draped
        /// on the terrain (5 samples an edge).</item>
        /// </list>
        /// </summary>
        void BuildFloodMesh(MapEventRecord e, float k)
        {
            var world = session.World; var g = world.Grid;
            mevVerts.Clear(); mevNormals.Clear(); mevColors.Clear(); mevTris.Clear();
            mevBankVerts.Clear(); mevBankColors.Clear(); mevBankTris.Clear();
            mevLevels.Clear();
            for (int i = 0; i < e.TileCount; i++) { int t = e.Tiles[i]; if (t >= 0 && t < g.N && !mevLevels.ContainsKey(t)) mevLevels[t] = mevHexLevel(t, k); }
            float rise = Mathf.Clamp01(k);
            for (int i = 0; i < e.TileCount; i++)
            {
                int t = e.Tiles[i];
                if (t < 0 || t >= g.N) continue;
                float cx = g.CenterX(t), cz = g.CenterZ(t), own = mevLevels[t];
                float ux = g.NearX(cx, rts.Focus.x);
                for (int d = 0; d < 6; d++) { mevNb[d] = MevAcross(t, d); mevWet[d] = MevFlooded(e, mevNb[d]); }
                // corner levels: shared by the flooded hexes meeting there (corner c touches edges c - 1 and c)
                for (int c = 0; c < 6; c++)
                {
                    int dp = (c + 5) % 6;
                    float sum = own; int n = 1;
                    if (mevWet[dp] && mevLevels.TryGetValue(mevNb[dp], out var l1)) { sum += l1; n++; }
                    if (mevWet[c] && mevLevels.TryGetValue(mevNb[c], out var l2)) { sum += l2; n++; }
                    mevCorner[c] = sum / n;
                    mevCornerIn[c] = mevWet[dp] && mevWet[c] ? 1f : 0f;
                }
                int c0 = mevVerts.Count;
                AddWater(cx, cz, ux, cx, cz, own, 1f, rise);
                for (int s = 0; s < 12; s++)
                {
                    int c = s >> 1;
                    float x, z, level, inside;
                    if ((s & 1) == 0)
                    {
                        float a = c * 60f * Mathf.Deg2Rad;
                        x = cx + Mathf.Sin(a); z = cz + Mathf.Cos(a); level = mevCorner[c]; inside = mevCornerIn[c];
                    }
                    else
                    {   // the midpoint of edge c (corners c and c + 1)
                        float a = (c * 60f + 30f) * Mathf.Deg2Rad;
                        x = cx + Mathf.Sin(a) * .8660254f; z = cz + Mathf.Cos(a) * .8660254f;
                        level = (mevCorner[c] + mevCorner[(c + 1) % 6]) * .5f; inside = mevWet[c] ? 1f : 0f;
                    }
                    AddWater(x, z, ux, cx, cz, level, inside, rise);
                }
                for (int s = 0; s < 12; s++)
                {
                    int a = c0 + 1 + s, b = c0 + 1 + (s + 1) % 12;
                    // map z is Unity -z: (centre, b, a) faces up
                    mevTris.Add(c0); mevTris.Add(b); mevTris.Add(a);
                }
                // the wet bank along the outline edges
                for (int d = 0; d < 6; d++)
                {
                    if (mevWet[d]) continue;
                    float a0 = d * 60f * Mathf.Deg2Rad, a1 = (d + 1) * 60f * Mathf.Deg2Rad;
                    int b0 = mevBankVerts.Count;
                    const int Steps = 5;
                    for (int s = 0; s <= Steps; s++)
                    {
                        float f = s / (float)Steps;
                        float px = Mathf.Lerp(Mathf.Sin(a0), Mathf.Sin(a1), f), pz = Mathf.Lerp(Mathf.Cos(a0), Mathf.Cos(a1), f);
                        float len = Mathf.Sqrt(px * px + pz * pz);
                        float ox = px / len, oz = pz / len;   // outward, from the hex centre
                        AddBank(cx + px - ox * .35f, cz + pz - oz * .35f, ux, cx, cz, 1f, rise);
                        AddBank(cx + px + ox * .55f, cz + pz + oz * .55f, ux, cx, cz, 0f, rise);
                    }
                    for (int s = 0; s < Steps; s++)
                    {
                        int i0 = b0 + s * 2, o0 = i0 + 1, i1 = i0 + 2, o1 = i0 + 3;
                        mevBankTris.Add(i0); mevBankTris.Add(i1); mevBankTris.Add(o0);
                        mevBankTris.Add(o0); mevBankTris.Add(i1); mevBankTris.Add(o1);
                    }
                }
            }
            if (mevMesh == null) { mevMesh = new Mesh { name = "SE flood water" }; mevMesh.MarkDynamic(); }
            mevMesh.Clear();
            mevMesh.SetVertices(mevVerts); mevMesh.SetNormals(mevNormals); mevMesh.SetColors(mevColors);
            mevMesh.SetTriangles(mevTris, 0);
            mevMesh.RecalculateBounds();
            if (mevBankMesh == null) { mevBankMesh = new Mesh { name = "SE flood bank" }; mevBankMesh.MarkDynamic(); }
            mevBankMesh.Clear();
            mevBankMesh.SetVertices(mevBankVerts); mevBankMesh.SetColors(mevBankColors);
            mevBankMesh.SetTriangles(mevBankTris, 0);
            mevBankMesh.RecalculateBounds();
        }

        void AddWater(float x, float z, float ux, float cx, float cz, float level, float inside, float rise)
        {
            float depth = Mathf.Max(0f, level - session.World.GroundHeight(x, z));
            var w = MapSpace.W(ux + (x - cx), level, z);
            mevVerts.Add(new Vector3(w.x, w.y, w.z));
            mevNormals.Add(Vector3.up);
            mevColors.Add(new Color(inside, rise, 0f, Mathf.Clamp01(depth / 1.5f)));
        }

        void AddBank(float x, float z, float ux, float cx, float cz, float inside, float rise)
        {
            var w = MapSpace.W(ux + (x - cx), session.World.GroundHeight(x, z) + .015f, z);
            mevBankVerts.Add(new Vector3(w.x, w.y, w.z));
            mevBankColors.Add(new Color(inside, rise, 0f, 0f));
        }

        static readonly Color MevStorm = new Color(.52f, .66f, .92f, 1f), MevFlood = new Color(.36f, .72f, .95f, 1f),
            MevDrop = new Color(1f, .68f, .22f, 1f), MevContest = new Color(.95f, .26f, .2f, 1f), MevInk = new Color(.04f, .05f, .06f, .8f);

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
                else if (e.Kind == MapEventRecord.Flood)
                {
                    if (!m.MapToPanel(e.X, e.Z, 4f, out var fc)) continue;
                    float frac = warn ? left / FloodWarn : left / 180f;
                    G(p, fc, 5.5f, new Color(MevInk.r, MevInk.g, MevInk.b, .55f));
                    p.strokeColor = new Color(MevFlood.r, MevFlood.g, MevFlood.b, warn ? .55f + .45f * pulse : 1f); p.lineWidth = 1.6f; p.lineCap = LineCap.Round;
                    for (int k = -1; k <= 1; k += 2)
                    {   // two little waves
                        var o = fc + new Vector2(0f, k * 1.6f);
                        p.BeginPath(); p.MoveTo(o + new Vector2(-3.4f, 0f)); p.BezierCurveTo(o + new Vector2(-1.7f, -1.6f), o + new Vector2(-.3f, 1.6f), o + new Vector2(1.2f, 0f));
                        p.LineTo(o + new Vector2(3.4f, -.6f)); p.Stroke();
                    }
                    MevArc(p, fc, 8f, frac, new Color(MevFlood.r, MevFlood.g, MevFlood.b, .95f), 2f);
                }
                else if (e.Kind == MapEventRecord.Drop)
                {
                    if (!m.MapToPanel(e.X, e.Z, 4f, out var dc)) continue;
                    var col = e.Contested ? MevContest : MevDrop;
                    if (warn || e.Contested)
                    {
                        p.strokeColor = new Color(col.r, col.g, col.b, .3f + .5f * pulse); p.lineWidth = 1.4f;
                        PainterGuard.Ring(p, dc, 9f + 3f * pulse);
                    }
                    // the crate: a square with a keyline and a strap
                    p.fillColor = col; p.strokeColor = MevInk; p.lineWidth = 1.2f; p.lineJoin = LineJoin.Miter;
                    p.BeginPath(); p.MoveTo(dc + new Vector2(-3.6f, -3.6f)); p.LineTo(dc + new Vector2(3.6f, -3.6f)); p.LineTo(dc + new Vector2(3.6f, 3.6f)); p.LineTo(dc + new Vector2(-3.6f, 3.6f)); p.ClosePath(); p.Fill(); p.Stroke();
                    p.BeginPath(); p.MoveTo(dc + new Vector2(-3.6f, 0f)); p.LineTo(dc + new Vector2(3.6f, 0f)); p.Stroke();
                    MevArc(p, dc, 7f, warn ? left / 30f : left / 150f, new Color(1f, 1f, 1f, .9f), 2f);
                }
            }
            return true;
        }

        static void G(Painter2D p, Vector2 c, float r, Color col)
        {
            if (!PainterGuard.Ok(c, r)) return;
            p.fillColor = col; p.BeginPath(); p.Arc(c, r, 0f, 360f); p.ClosePath(); p.Fill();
        }
    }
}
