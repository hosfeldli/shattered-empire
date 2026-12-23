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
    /// falling away at its end: one small dynamic mesh (a 13-vertex fan per hex) drawn with the in-game water surface
    /// (RenderResources.WaterSurface; its vertex colour carries the depth, so the edges thin out over the banks);</item>
    /// <item>the supply drop: an orange signal smoke over the landing point through the warning and over the crate while it
    /// waits (the crate itself is an ordinary pickup, CityRenderer);</item>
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
        int mevFloodId = -1;
        float mevLevel, mevMeshAt, mevBuiltLevel = -1f, mevBuiltFocus, mevSmokeAt, mevChurnAt;
        const float FloodWarn = 40f;   // server MAP_EVENTS.flood.warn
        const int FanSides = 12;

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
                else if (e.Kind == MapEventRecord.Drop && fx != null && now >= mevSmokeAt)
                {
                    var p = new float3(e.X, 0f, e.Z);
                    p.x = session.World.Grid.NearX(p.x, rts.Focus.x);
                    if (Near(p, Mathf.Max(30f, rts.Distance * 2f))) fx.SignalSmoke(p, e.Phase == MapEventRecord.Warning ? .8f : 1f);
                }
            }
            if (now >= mevSmokeAt) mevSmokeAt = now + .25f;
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
            var rp = new RenderParams(RenderResources.WaterSurface) { worldBounds = mevMesh.bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true };
            Graphics.RenderMesh(rp, mevMesh, 0, Matrix4x4.identity);
            // the rising water's churn at the banks, close in only
            if (fx != null && e.Phase == MapEventRecord.Live && mevLevel < .98f && now >= mevChurnAt && rts.Distance < 30f)
            {
                mevChurnAt = now + .3f;
                int t = e.Tiles[(int)(now * 7f) % e.TileCount];
                float x = g.NearX(g.CenterX(t), rts.Focus.x), z = g.CenterZ(t);
                fx.FloodChurn(new float3(x, mevHexLevel(t, mevLevel), z), .8f);
            }
        }

        // a flooded hex's water height at level k (0..1): from its bed up to a little over its banks
        float mevHexLevel(int t, float k)
        {
            var world = session.World; var g = world.Grid;
            float cx = g.CenterX(t), cz = g.CenterZ(t), bed = world.GroundHeight(cx, cz), bank = 0f;
            for (int s = 0; s < 6; s++) { float a = s * Mathf.PI / 3f; bank += world.GroundHeight(cx + Mathf.Sin(a) * .95f, cz + Mathf.Cos(a) * .95f); }
            bank /= 6f;
            float full = Mathf.Max(bed + .08f, bank + .05f);
            return bed + .01f + (full - bed) * k;
        }

        void BuildFloodMesh(MapEventRecord e, float k)
        {
            var world = session.World; var g = world.Grid;
            mevVerts.Clear(); mevNormals.Clear(); mevColors.Clear(); mevTris.Clear();
            for (int i = 0; i < e.TileCount; i++)
            {
                int t = e.Tiles[i];
                if (t < 0 || t >= g.N) continue;
                float cx = g.CenterX(t), cz = g.CenterZ(t), level = mevHexLevel(t, k);
                float ux = g.NearX(cx, rts.Focus.x);
                int c0 = mevVerts.Count;
                for (int v = -1; v < FanSides; v++)
                {
                    float x = cx, z = cz;
                    if (v >= 0) { float a = v * Mathf.PI * 2f / FanSides; x += Mathf.Sin(a) * 1.25f; z += Mathf.Cos(a) * 1.25f; }
                    float depth = level - world.GroundHeight(x, z);
                    var w = MapSpace.W(ux + (x - cx), level, z);
                    mevVerts.Add(new Vector3(w.x, w.y, w.z));
                    mevNormals.Add(Vector3.up);   // standing water (WaterSurface.shader: xz would carry a river's flow)
                    mevColors.Add(new Color(0f, 0f, 0f, Mathf.Clamp01(depth / .9f)));
                }
                for (int v = 0; v < FanSides; v++)
                {
                    int a = c0 + 1 + v, b = c0 + 1 + (v + 1) % FanSides;
                    // map z is Unity -z: (centre, b, a) faces up
                    mevTris.Add(c0); mevTris.Add(b); mevTris.Add(a);
                }
            }
            if (mevMesh == null) { mevMesh = new Mesh { name = "SE flood water" }; mevMesh.MarkDynamic(); }
            mevMesh.Clear();
            mevMesh.SetVertices(mevVerts); mevMesh.SetNormals(mevNormals); mevMesh.SetColors(mevColors);
            mevMesh.SetTriangles(mevTris, 0);
            mevMesh.RecalculateBounds();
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
