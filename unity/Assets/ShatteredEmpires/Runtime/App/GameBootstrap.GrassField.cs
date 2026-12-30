using SE.Core.World;
using SE.Runtime.Rendering;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/grassgpu (2026-12-29): drives the GPU grass field (Rendering/GrassField.cs) once a frame, after the terrain: the
    /// view, the grass map when the ground under it changed (terrain chunks, rivers, the city's streets and yards, the worn
    /// lanes of fb/forestdrive), the trample stamps the units left (UnitRenderer.GrassTrample.cs), the hull pushers, then the
    /// blades and their draws. Graphics setting: Grass density (GameSettings.GrassDensity; -grass-density for benchmarks).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        GrassField grassField;
        float grassDensity = 1f;
        /// <summary>Diagnostics (the feedback shots): main-thread ms DrawGrassField takes (smoothed), the last map redraw's ms.</summary>
        float grassCpuMs, grassMapMs;
        static readonly int GrassPusherCountId = Shader.PropertyToID("_SE_PusherCount");

        void ApplyGrassQuality()
        {
            grassDensity = opts.Has("grass-density") ? Mathf.Clamp(opts.Float("grass-density", 1f), .25f, 1.5f) : GameSettings.GrassDensity;
        }

        void DrawGrassField(float dt)
        {
            long tick = System.Diagnostics.Stopwatch.GetTimestamp();
            DrawGrassFieldNow(dt);
            grassCpuMs = Mathf.Lerp(grassCpuMs, GrassMs(tick), .05f);
        }

        static float GrassMs(long since) => (float)((System.Diagnostics.Stopwatch.GetTimestamp() - since) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);

        void DrawGrassFieldNow(float dt)
        {
            if (!GrassField.Supported || terrain == null || rts == null || rts.Cam == null || session == null) return;
            var world = session.World;
            if (!world.Ready) return;
            grassField ??= new GrassField { DebugTrample = opts.Has("grass-debug"), DebugSnow = opts.Has("grass-debug-snow") };
            var g = grassField;
            if (sun != null) g.SunDir = -sun.transform.forward;
            g.Density = grassDensity;
            g.Season = terrain.Season; g.Look = terrain.Look;
            float period = world.Grid.Period;
            bool wrap = world.Grid.Wrap;
            var focus = MapSpace.ToUnity(rts.Focus);
            if (!g.Begin(rts.Cam, ViewLod.EyeOffset, rts.Distance, focus.y, period, wrap))
            {
                units.GrassRect = Vector4.zero; units.GrassStampCount = 0;
                return;
            }
            // the chunks under the square (rebuilt for craters, worn tracks, felled woods) and the city's streets and yards
            int version = terrain.GrassMapVersion(g, period, wrap) * 17 + (city != null ? city.GrassMaskVersion * 13 : 0) + (fx != null ? fx.FoxholeGrassVersion() * 7 : 0) + (warzone?.Worn != null ? warzone.Worn.LaneVersion * 19 : 0);
            if (g.MapNeeded(version, dt))
            {
                long mapTick = System.Diagnostics.Stopwatch.GetTimestamp();
                if (!terrain.GrassMapHeights(g, period, wrap, out float lo, out float hi)) { lo = focus.y - 2f; hi = focus.y + 2f; }
                g.BeginMap(version, lo, hi);
                terrain.DrawGrassMap(g, period, wrap);
                g.BeginMask();
                terrain.DrawGrassWater(g, period, wrap);
                city?.DrawGrassMask(g, period, wrap);
                if (!SE.Runtime.PerfFlags.OffWornTracks) GrassLanes(g, world.Grid);
                fx?.DrawFoxholeGrass(g, period, wrap);   // fb/infantryanim: no grass through the foxholes
                g.EndMap();
                grassMapMs = GrassMs(mapTick);
            }
            float rate = phase == Phase.Playing ? session.Paused ? 0f : session.PlayRate : 1f;
            g.SetStamps(units.GrassStampA, units.GrassStampB, units.GrassStampCount);
            units.GrassStampCount = 0;
            units.GrassRect = g.Rect;
            units.GrassPeriod = wrap ? period : 0f;
            g.Generate(Time.timeSinceLevelLoad, dt * rate, pusherVectors, (int)Shader.GetGlobalFloat(GrassPusherCountId));
            g.Draw(rts.Cam);
        }

        /// <summary>The worn tracks in the grass: along the ribbons as drawn (WornTracks.Lanes; fb/trackgrass 2026-12-30: the straight
        /// per-hex band was wider than the ruts, and in the rain its bare ground showed as an angular mud slab). Without the ribbons
        /// (-perf-off trackline) the server's worn hex edges (TerrainRenderer.Tracks) as ChunkMeshJob.OnLane cuts them: a hex a
        /// track passes through along the chord between its two worn edges, any other from its centre to each worn edge.</summary>
        void GrassLanes(GrassField g, HexGrid grid)
        {
            var tracks = terrain.Tracks;
            if (tracks == null || tracks.Length != grid.N) return;
            float p = grid.Period;
            bool wrap = grid.Wrap;
            float midX = (g.MapMinX + g.MapMaxX) * .5f;
            if (!SE.Runtime.PerfFlags.OffTrackLine && warzone?.Worn != null)
            {
                foreach (var lane in warzone.Worn.Lanes)
                {
                    float ax = HexMath.NearX(lane.A.x, midX, p, wrap), az = -lane.A.y;
                    if (ax < g.MapMinX - 1f || ax > g.MapMaxX + 1f || az < g.MapMinZ - 1f || az > g.MapMaxZ + 1f) continue;
                    float worn = Mathf.Clamp01(lane.Level - 1f);   // a trail only flattens, a track wears its ruts bare, a dirt road its whole width
                    g.MapTrack(new Vector2(ax, az), new Vector2(ax + lane.B.x - lane.A.x, -lane.B.y), SE.Runtime.Battlefields.WornTracks.WidthAt(lane.Level),
                        worn * lane.Fade, Mathf.Lerp(.6f, .9f, worn) * lane.Fade, lane.Level);
                }
                return;
            }
            for (int t = 0; t < tracks.Length; t++)
            {
                int mask = tracks[t];
                if (mask == 0) continue;
                float hx = HexMath.NearX(grid.CenterX(t), midX, p, wrap), hz = grid.CenterZ(t);
                if (hx < g.MapMinX - 2f || hx > g.MapMaxX + 2f || -hz < g.MapMinZ - 2f || -hz > g.MapMaxZ + 2f) continue;
                int e1 = -1, e2 = -1, count = 0;
                for (int d = 0; d < 6; d++) if (((mask >> (d * 2)) & 3) != 0) { count++; if (e1 < 0) e1 = d; else e2 = d; }
                var c = new Vector2(hx, -hz);
                if (count == 2 && Mathf.Abs(e1 - e2) != 1 && Mathf.Abs(e1 - e2) != 5)
                {
                    int l = Mathf.Min((mask >> (e1 * 2)) & 3, (mask >> (e2 * 2)) & 3);
                    if (GrassEdgeMid(grid, t, e1, hx, hz, out var m1) && GrassEdgeMid(grid, t, e2, hx, hz, out var m2)) GrassLane(g, m1, m2, l);
                    continue;
                }
                if (count == 2 && GrassEdgeMid(grid, t, e1, hx, hz, out var c1) && GrassEdgeMid(grid, t, e2, hx, hz, out var c2))
                    c += (Vector2)SE.Runtime.Battlefields.WornTracks.Corner(c1 - c, c2 - c);   // side by side: round their corner
                for (int d = 0; d < 6; d++)
                {
                    int l = (mask >> (d * 2)) & 3;
                    if (l != 0 && GrassEdgeMid(grid, t, d, hx, hz, out var m)) GrassLane(g, c, m, l);
                }
            }
        }

        static bool GrassEdgeMid(HexGrid grid, int t, int d, float hx, float hz, out Vector2 mid)
        {
            mid = default;
            int n = grid.Neighbor(t, d);
            if (n < 0) return false;
            float nx = hx + HexMath.DxWrap(hx, grid.CenterX(n), grid.Period, grid.Wrap), nz = grid.CenterZ(n);
            mid = new Vector2((hx + nx) * .5f, -(hz + nz) * .5f);
            return true;
        }

        static void GrassLane(GrassField g, Vector2 a, Vector2 b, int level)
        {
            // ChunkMeshJob.LaneHalf x .8 (the old cards' trodden band): a trail only flattens, a track and a dirt road wear it away
            float half = (level >= 3 ? .42f : level == 2 ? .32f : .24f) * .8f;
            g.MapLane(a, b, half, level >= 2, level == 1 ? .6f : .9f);
        }
    }
}
