using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook checkpoint 2b (2026-12-30; the user: the fire "jolts between hexes and clearly is just the outline of the hex"):
    /// the forest fire drawn from its ARRIVAL FIELD (<see cref="FireField"/>) instead of the burning hexes' edges.
    ///   * the FRONT MARKERS: points riding the field's zero contour, each its own strip (or, from the operational zoom, its own
    ///     volume front) with a persistent identity: every frame a marker steps onto the contour along the field's gradient, so it
    ///     moves with the front and never slides along it; where the front stretches a new one fades in (~1 s) in the gap, where it
    ///     shrinks or two fronts meet one fades out; a marker keeps its seed and frame offset for its life. Its strip's two ends are
    ///     laid on the contour too, so the strips bend with the line and overlap their neighbours by about a third;
    ///   * the strip's flames: the heat of the field at its foot (the blaze of the hex burning behind, lower while the front waits,
    ///     dying over a few seconds where nothing is left to burn), its height world noise along the front and a slow surge;
    ///   * the FIELD WINDOW (<see cref="FieldRes"/>² cells, 1/8 unit each, round the view, ~15 Hz): r f in seconds (ahead the
    ///     seconds until the front arrives, behind minus the seconds since it passed), g the front's heat. Terrain.shader paints the
    ///     glowing edge at the flames' foot, the char right behind it and the ash ageing from it; GrassField.compute burns the
    ///     blades from it; the crowns torch as the front passes their trees. Off at the strategic zoom (the per-hex ground there).
    /// -perf-off firefield: the fronts on the burning hexes' edges as before and the ground's burn per hex.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        readonly FireField field = new FireField();
        const int FieldRes = 384, MaxMarkers = 400;
        const float FieldViewMax = 16f, MarkerGap = .55f, MarkerLen = .85f;

        /// <summary>The fire is drawn from the arrival field (needs the front bodies).</summary>
        bool FieldOn => !PerfFlags.OffFireField && SheetsOn;

        struct FrontMarker { public float2 P; public float Seed, Fade, Bad, Heat; public int Id; public bool Dying; }
        readonly FrontMarker[] markers = new FrontMarker[MaxMarkers];
        int markerCount, markerNextId = 1;
        float markerTick = -1f;

        /// <summary>Hand the field the server's burning hexes (from SetWildfire, when they change).</summary>
        void ObserveFireField(HexGrid grid)
        {
            if (grid == null || PerfFlags.OffFireField) return;
            if (field.Grid != grid) field.Reset(grid);
            if (field.HexTrees == null) field.HexTrees = HexHasTrees;
            field.Observe(fireTile, fireLevel, fireCount, HexAsh, markClock);
        }

        bool HexHasTrees(int tile)
        {
            var g = field.Grid;
            return TreesNear == null || g == null || TreesNear(g.CenterX(tile), g.CenterZ(tile), .9f, treeBuf) > 0;
        }

        void ResetFireField() { field.Reset(null); markerCount = 0; }

        /// <summary>Every frame (after the game clock moves): the field marches, the markers ride it, the window goes up.</summary>
        void TickFireField(float dt)
        {
            if (!FieldOn || field.Grid == null) { if (frontMapLive) { frontMapLive = false; Shader.SetGlobalVector(FrontRectId, Vector4.zero); } markerCount = 0; return; }
            field.Wind = new float2(Wind.x, Wind.z);
            field.Tick(markClock);
            if (!field.Any) { markerCount = 0; UpdateFrontMap(); return; }
            UpdateMarkers(dt);
            UpdateFrontMap();
        }

        /// <summary>One Newton step of a point onto the field's zero contour (along its gradient, at most .06 a step).</summary>
        bool OntoFront(ref float2 p, float t, out float2 grad, out float heat)
        {
            bool ok = field.Sample(p.x, p.y, t, out float f, out grad, out heat, out bool straddles);
            float g2 = math.lengthsq(grad);
            if (!ok || g2 < 1e-6f) return false;
            float2 step = -f * grad / g2;
            float l = math.length(step);
            if (l > .06f) step *= .06f / l;
            p += step;
            return straddles || math.abs(f) < .5f;
        }

        void UpdateMarkers(float dt)
        {
            float t = markClock;
            float reach = ViewDistance * 1.25f + 3f, reach2 = reach * reach;
            // ride the contour
            for (int m = 0; m < markerCount; m++)
            {
                ref var mk = ref markers[m];
                bool on = OntoFront(ref mk.P, t, out var grad, out float heat);
                on &= OntoFront(ref mk.P, t, out grad, out heat);
                mk.Bad = on ? 0f : mk.Bad + dt;
                if (mk.Bad > .3f) mk.Dying = true;
                mk.Heat = heat;
                mk.Fade = math.saturate(mk.Fade + (mk.Dying ? -dt : dt));
                float dx = mk.P.x - ViewFocus.x, dz = mk.P.y - ViewFocus.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                if ((mk.Dying && mk.Fade <= 0f) || dx * dx + dz * dz > reach2 * 1.3f) { markers[m] = markers[--markerCount]; m--; continue; }
                KeepMarker(mk, grad, t);
            }
            // ten times a second: thin the crowded and fill the gaps
            if (markTickDue(t)) { ThinMarkers(); SpawnMarkers(t, reach2); }
        }

        bool markTickDue(float t)
        {
            if (t >= markerTick && t - markerTick < .1f) return false;
            markerTick = t;
            return true;
        }

        void ThinMarkers()
        {
            float near2 = MarkerGap * .55f * MarkerGap * .55f;
            for (int a = 0; a < markerCount; a++)
            {
                if (markers[a].Dying) continue;
                for (int b = a + 1; b < markerCount; b++)
                {
                    if (markers[b].Dying) continue;
                    float2 d = markers[b].P - markers[a].P;
                    if (viewPeriod > 0f) d.x -= viewPeriod * math.round(d.x / viewPeriod);
                    if (math.lengthsq(d) >= near2) continue;
                    // the younger gives way
                    if (markers[a].Id > markers[b].Id) { markers[a].Dying = true; break; }
                    markers[b].Dying = true;
                }
            }
        }

        void SpawnMarkers(float t, float reach2)
        {
            var list = field.Front;
            int nx = field.Columns;
            float gap2 = MarkerGap * .8f * MarkerGap * .8f;
            for (int q = 0; q < list.Count && markerCount < MaxMarkers; q++)
            {
                int id = list[q], i = id % nx, j = id / nx;
                float x = field.CellCenterX(i), z = field.CellCenterZ(j);
                float dx = x - ViewFocus.x, dz = z - ViewFocus.z;
                if (viewPeriod > 0f) { float k = viewPeriod * math.round(dx / viewPeriod); dx -= k; x -= k; i -= (int)math.round(k / field.CellX); }
                if (dx * dx + dz * dz > reach2) continue;
                float fc = field.FAt(i, j, t);
                if (fc >= FireField.FMax || fc < 0f) continue;
                // the contour between this cell and a burnt neighbour
                float bestF = 0f; int bi = 0, bj = 0;
                for (int n = 0; n < 4; n++)
                {
                    int di = n == 0 ? 1 : n == 1 ? -1 : 0, dj = n == 2 ? 1 : n == 3 ? -1 : 0;
                    float fb = field.FAt(i + di, j + dj, t);
                    if (fb < bestF) { bestF = fb; bi = di; bj = dj; }
                }
                if (bestF >= 0f) continue;
                float s = fc / (fc - bestF);
                var p = new float2(x + bi * field.CellX * s, z + bj * field.CellZ * s);
                bool taken = false;
                for (int m = 0; m < markerCount && !taken; m++)
                {
                    float2 d = markers[m].P - p;
                    if (viewPeriod > 0f) d.x -= viewPeriod * math.round(d.x / viewPeriod);
                    taken = math.lengthsq(d) < gap2;
                }
                if (taken) continue;
                // no strip where the front is dead (nothing to burn): it has no flames to show
                field.Sample(p.x, p.y, t, out _, out _, out float heat, out _);
                if (heat < .05f) continue;
                int mid = markerNextId++;
                markers[markerCount++] = new FrontMarker { P = p, Id = mid, Seed = math.frac(math.sin(mid * 12.9898f) * 43758.5453f) * 97f, Fade = 0f, Heat = heat };
            }
        }

        /// <summary>A marker's front body this frame: its strip's ends laid on the contour, its flames from the field's heat.</summary>
        void KeepMarker(in FrontMarker mk, float2 grad, float t)
        {
            float level = mk.Heat * mk.Fade;
            if (level < .01f && !bodyIndex.ContainsKey(MarkerKey(mk.Id))) return;
            float2 o = math.normalizesafe(grad, new float2(1, 0));   // toward the ground still to burn
            float2 tan = new float2(-o.y, o.x);
            float half = MarkerLen * .5f;
            float2 a = mk.P - tan * half, b = mk.P + tan * half;
            for (int k = 0; k < 2; k++) { OntoFront(ref a, t, out _, out _); OntoFront(ref b, t, out _, out _); }
            var root = new float3(mk.P.x, 0, mk.P.y); root.y = GroundOr(root);
            var ea = new float3(a.x, 0, a.y); ea.y = GroundOr(ea);
            var eb = new float3(b.x, 0, b.y); eb.y = GroundOr(eb);
            // uneven heights along the front (world noise where it stands), a slow surge of its own, now and then a flare
            float hn = noise.snoise(mk.P * 1.3f + 3.3f) * .5f + .5f, hf = noise.snoise(mk.P * .45f - 8.1f) * .5f + .5f;
            float h1 = math.frac(mk.Seed * .6180339f);
            float surge = .5f + .5f * math.sin(t * (.25f + .35f * h1) + mk.Seed * 40f);
            float flare = 1f + .6f * math.smoothstep(.72f, .9f, hf);
            float h = (.3f + .4f * hn) * (.6f + .8f * surge) * flare * (.7f + .3f * mk.Heat);
            h = math.max(h, .3f * .6f * .2f);   // a low stretch is low flame and embers, never nothing
            KeepFront(MarkerKey(mk.Id), root, new float3(tan.x, 0, tan.y), half / 1.2f, h, math.saturate(level), ea.y, eb.y);
            if (bodyIndex.TryGetValue(MarkerKey(mk.Id), out int bi)) { bodies[bi].EndA = ea; bodies[bi].EndB = eb; bodies[bi].Ends = true; }
        }

        static int MarkerKey(int id) => unchecked((int)0x60000000 + (id & 0x0FFFFFFF));

        /// <summary>The field's age at a map point (seconds since the front passed; negative ahead of it; NaN where the field
        /// knows nothing): the crowns torch by it.</summary>
        float FieldAge(float x, float z)
        {
            if (!FieldOn || !field.Any) return float.NaN;
            if (!field.Sample(x, z, markClock, out float f, out _, out _, out _)) return float.NaN;
            return -f;
        }

        // ---- the field window (the ground and the grass read it) ----
        static readonly int FrontInfoId = Shader.PropertyToID("_SE_FrontInfo");
        Texture2D frontMap;
        ushort[] frontPx;
        float frontMapAt = -1f;
        bool frontMapLive;

        void UpdateFrontMap()
        {
            bool want = FieldOn && field.Any && ViewDistance < FieldViewMax;
            if (!want)
            {
                if (frontMapLive) { frontMapLive = false; Shader.SetGlobalVector(FrontRectId, Vector4.zero); }
                return;
            }
            if (frontMapLive && fxClock - frontMapAt < 1f / 15f && fxClock >= frontMapAt) return;
            frontMapAt = fxClock;
            if (frontMap == null)
            {
                frontMap = new Texture2D(FieldRes, FieldRes, TextureFormat.RGHalf, false, true) { name = "SE fire field window", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
                frontPx = new ushort[FieldRes * FieldRes * 2];
                Shader.SetGlobalTexture(FrontTexId, frontMap);
            }
            int i0 = field.ColumnOf(ViewFocus.x) - FieldRes / 2, j0 = field.RowOf(ViewFocus.z) - FieldRes / 2, jTop = j0 + FieldRes - 1;
            field.FillWindow(frontPx, i0, jTop, FieldRes, FieldRes, markClock, Mathf.FloatToHalf(FireField.FMax), Mathf.FloatToHalf(0f));
            frontMap.SetPixelData(frontPx, 0);
            frontMap.Apply(false, false);
            frontMapLive = true;
            // world: x as map x (the cells' own image near the view), z = -map z (row 0 the window's lowest world z)
            float minX = field.OriginX + i0 * field.CellX, minZw = -(field.OriginZ + (jTop + 1) * field.CellZ);
            Shader.SetGlobalVector(FrontRectId, new Vector4(minX, minZw, 1f / field.CellX, 1f / field.CellZ));
            Shader.SetGlobalVector(FrontInfoId, new Vector4(FieldRes, FieldRes, 0f, 0f));
        }
    }
}
