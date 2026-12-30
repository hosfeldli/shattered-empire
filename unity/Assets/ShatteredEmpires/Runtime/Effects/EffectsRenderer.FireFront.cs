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
    ///   * the FIELD WINDOW (<see cref="FieldRes"/>² texels round the view, ~15 Hz): r f in seconds (ahead the
    ///     seconds until the front arrives, behind minus the seconds since it passed), g the front's heat. Terrain.shader paints the
    ///     glowing edge at the flames' foot, the char right behind it and the ash ageing from it; GrassField.compute burns the
    ///     blades from it; the crowns torch as the front passes their trees. Its texels 2, 4 or 8 cells apart from higher up, so the
    ///     ground follows the same front at every zoom (no hex outlines from the strategic zoom either).
    /// -perf-off firefield: the fronts on the burning hexes' edges as before and the ground's burn per hex.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        readonly FireField field = new FireField();
        const int FieldRes = 256;

        /// <summary>The fire is drawn from the arrival field (needs the front bodies).</summary>
        bool FieldOn => !PerfFlags.OffFireField && SheetsOn;

        readonly FireMarkers fronts = new FireMarkers();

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

        void ResetFireField() { field.Reset(null); fronts.Clear(); }

        /// <summary>Every frame (after the game clock moves): the field marches, the markers ride it, the window goes up.</summary>
        static readonly Unity.Profiling.ProfilerMarker PmField = new Unity.Profiling.ProfilerMarker("SE.Fire.Field");
        void TickFireField(float dt)
        {
            using var pm = PmField.Auto();
            if (!FieldOn || field.Grid == null) { if (frontMapLive) { frontMapLive = false; Shader.SetGlobalVector(FrontRectId, Vector4.zero); } fronts.Clear(); return; }
            field.Wind = new float2(Wind.x, Wind.z);
            var cam = Camera.main;
            if (cam != null) { var r = cam.transform.right; crownTan = math.normalizesafe(new float2(r.x, -r.z), new float2(1, 0)); }   // map xz
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            field.Tick(markClock);
            if (!field.Any) { fronts.Clear(); UpdateFrontMap(); return; }
            UpdateMarkers(dt);
            UpdateFrontMap();
            float ms = (float)((System.Diagnostics.Stopwatch.GetTimestamp() - t0) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
            FieldCpuMs += (ms - FieldCpuMs) * .02f; if (ms > FieldCpuPeak) FieldCpuPeak = ms;
        }

        /// <summary>The field's main-thread cost per frame (march, markers, window; a running mean and the worst frame), for the
        /// hand-back's cost check.</summary>
        public float FieldCpuMs, FieldCpuPeak;

        void UpdateMarkers(float dt)
        {
            float t = markClock;
            // the spacing along the front: .55 close in, wider from higher up (the same flames drawn bigger, so a long front stays
            // one line inside the bodies' budget); and wider again while the markers crowd the budget
            float zoomGap = ViewDistance < 14f ? 1f : ViewDistance < 26f ? 1.5f : ViewDistance < 50f ? 2.5f : 4f;
            if (fronts.Count > 280) markerCrowd = math.min(3f, markerCrowd * (1f + dt * .5f));
            else if (fronts.Count < 180) markerCrowd = math.max(1f, markerCrowd * (1f - dt * .2f));
            fronts.Gap = .55f * zoomGap * markerCrowd;
            fronts.Update(field, t, dt, new float2(ViewFocus.x, ViewFocus.z), ViewDistance * 1.25f + 3f, viewPeriod);
            for (int m = 0; m < fronts.Count; m++) KeepMarker(fronts.M[m], t);
        }

        float markerCrowd = 1f;
        /// <summary>The camera's right in map xz: the crowns' strips stand across the view (FireBodies.cs).</summary>
        float2 crownTan = new float2(1, 0);

        /// <summary>A marker's front body this frame: its strip's ends laid on the contour, its flames from the field's heat.</summary>
        void KeepMarker(in FireMarkers.Marker mk, float t)
        {
            float level = mk.Heat * mk.Fade;
            if (level < .01f && !bodyIndex.ContainsKey(MarkerKey(mk.Id))) return;
            float2 o = math.normalizesafe(mk.Grad, new float2(1, 0));   // toward the ground still to burn
            float2 tan = new float2(-o.y, o.x);
            // (the coordinator, wrap-up: "the flames stand as an even row of same-height spikes; vary height and spacing and
            // leave gaps"): each strip its own width (so they overlap unevenly), its own height, and quiet stretches of low
            // flame and embers where world noise says so; all fixed by the marker's seed or the ground, so nothing pops
            float h1 = math.frac(mk.Seed * .6180339f), h2 = math.frac(mk.Seed * .7548777f + .31f), h3 = math.frac(mk.Seed * .5698403f + .67f);
            float half = fronts.Len * .5f * (.72f + .56f * h2);
            // on the line: the ends walked along it; off it (fading where two fronts met): where they were (laid out straight by
            // the gradient off the line, an end crept out over the green), and straight if it never was on it
            float2 a, b;
            if (mk.Seen) { a = FireMarkers.Walk(field, mk.P, mk.Grad, -half, t); b = FireMarkers.Walk(field, mk.P, mk.Grad, half, t); }
            else if (bodyIndex.TryGetValue(MarkerKey(mk.Id), out int was) && bodies[was].Ends)
            {
                float2 mv = MapDelta(bodies[was].Pos, new float3(mk.P.x, 0, mk.P.y)).xz;
                a = bodies[was].EndA.xz + mv; b = bodies[was].EndB.xz + mv;
            }
            else { a = mk.P - tan * half; b = mk.P + tan * half; }
            var root = new float3(mk.P.x, 0, mk.P.y); root.y = GroundOr(root);
            var ea = new float3(a.x, 0, a.y); ea.y = GroundOr(ea);
            var eb = new float3(b.x, 0, b.y); eb.y = GroundOr(eb);
            // uneven heights along the front (world noise where it stands), a slow surge of its own, now and then a flare
            float hn = math.smoothstep(.1f, .9f, noise.snoise(mk.P * 1.3f + 3.3f) * .5f + .5f), hf = noise.snoise(mk.P * .45f - 8.1f) * .5f + .5f;
            float quiet = math.smoothstep(.3f, .17f, noise.snoise(mk.P * .7f + 11.7f) * .5f + .5f);
            float surge = .5f + .5f * math.sin(t * (.25f + .35f * h1) + mk.Seed * 40f);
            float flare = 1f + .6f * math.smoothstep(.72f, .9f, hf);
            float h = (.2f + .55f * hn) * (.6f + .8f * surge) * flare * (.7f + .3f * mk.Heat) * (.6f + .8f * h3) * math.lerp(1f, .22f, quiet);
            level *= math.lerp(1f, .55f, quiet);
            h = math.max(h, .3f * .6f * .2f);   // a low stretch is low flame and embers, never nothing
            h *= 1f + .4f * math.saturate((ViewDistance - FarFireDistance) / 60f);   // far out a little taller, as the far flames were
            KeepFront(MarkerKey(mk.Id), root, new float3(tan.x, 0, tan.y), half / 1.2f, h, math.saturate(level), ea.y, eb.y);
            if (bodyIndex.TryGetValue(MarkerKey(mk.Id), out int bi)) { bodies[bi].EndA = ea; bodies[bi].EndB = eb; bodies[bi].Ends = true; }
        }

        /// <summary>The fire lights (chosen by burning hex) moved onto the flames: each to the heat-weighted middle of the front
        /// markers in its hex, as bright as they burn; a hex with no front left (burnt out behind the line) keeps a dim glow at
        /// its heart. So the ground and the trees are lit at the flames' foot, never in a pool round a hex's centre.</summary>
        void PlaceFireLightsOnFront()
        {
            if (!FieldOn || !field.Any) return;
            for (int l = 0; l < fireLightCount; l++)
            {
                var a = fireLightAt[l];
                float sx = 0f, sz = 0f, sw = 0f;
                for (int m = 0; m < fronts.Count; m++)
                {
                    ref var mk = ref fronts.M[m];
                    float dx = mk.P.x - a.x, dz = mk.P.y - a.z;
                    if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                    float d2 = dx * dx + dz * dz;
                    if (d2 > 1f) continue;
                    float w = mk.Heat * mk.Fade * (1f - d2);
                    sx += dx * w; sz += dz * w; sw += w;
                }
                if (sw > 1e-3f)
                {
                    var p = new float3(a.x + sx / sw, 0, a.z + sz / sw);
                    fireLightAt[l] = new float4(p.x, GroundOr(p), p.z, a.w * math.saturate(.35f + sw * .5f));
                }
                else fireLightAt[l] = new float4(a.x, a.y, a.z, a.w * .3f);
            }
        }

        /// <summary>The burning front's points near the view, for the captures (GameBootstrap.FireFrontShots.cs): map x, z, heat and the
        /// angle its line runs at (radians, map xz).</summary>
        public void FrontPoints(System.Collections.Generic.List<float4> into)
        {
            into.Clear();
            for (int m = 0; m < fronts.Count; m++)
            {
                ref var mk = ref fronts.M[m];
                if (!mk.Dying && mk.Seen) into.Add(new float4(mk.P, mk.Heat * mk.Fade, math.atan2(mk.Grad.x, -mk.Grad.y)));
            }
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
            bool want = FieldOn && field.Any;
            if (!want)
            {
                if (frontMapLive) { frontMapLive = false; Shader.SetGlobalVector(FrontRectId, Vector4.zero); }
                return;
            }
            // the window's texels a cell apart close in, 2, 4 or 8 cells from higher up (so it covers the view at every zoom:
            // 32 units across close in, 256 at the strategic zoom), with a margin so a zoom held near a step does not flip it
            float want1 = ViewDistance / 8f;
            if (want1 > frontStep * 1.15f && frontStep < 8) frontStep *= 2;
            else if (want1 < frontStep * .5f / 1.15f && frontStep > 1) frontStep /= 2;
            // the strategic zoom moves the front a pixel in seconds: 5 refills a second there
            float every = frontStep >= 8 ? .2f : frontStep >= 4 ? 1f / 7.5f : 1f / 15f;
            if (frontMapLive && fxClock - frontMapAt < every && fxClock >= frontMapAt) return;
            // nothing moved (the game paused, the view still): the window stands
            int fi = field.ColumnOf(ViewFocus.x), fj = field.RowOf(ViewFocus.z);
            if (frontMapLive && markClock == frontMapClock && fi == frontMapI && fj == frontMapJ && frontStep == frontMapStep) return;
            frontMapClock = markClock; frontMapI = fi; frontMapJ = fj; frontMapStep = frontStep;
            frontMapAt = fxClock;
            if (frontMap == null)
            {
                frontMap = new Texture2D(FieldRes, FieldRes, TextureFormat.RGBAHalf, false, true) { name = "SE fire field window", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
                frontPx = new ushort[FieldRes * FieldRes * 4];
                Shader.SetGlobalTexture(FrontTexId, frontMap);
            }
            int st = frontStep;
            int i0 = field.ColumnOf(ViewFocus.x) - FieldRes / 2 * st, jTop = field.RowOf(ViewFocus.z) + FieldRes / 2 * st;
            // on whole steps, so a pan reads the same cells every time (every other cell, now the odd, now the even, moved the burn's edge)
            i0 &= -st; jTop &= -st;
            field.FillWindow(frontPx, i0, jTop, FieldRes, FieldRes, st, markClock);
            long ts = EffectsRenderer.StripStats ? System.Diagnostics.Stopwatch.GetTimestamp() : 0;
            SplatFlames(i0, jTop, st);
            if (EffectsRenderer.StripStats) { statSplatTicks += System.Diagnostics.Stopwatch.GetTimestamp() - ts; StatSplats++; }
            frontMap.SetPixelData(frontPx, 0);
            frontMap.Apply(false, false);
            frontMapLive = true;
            // world: x as map x (the cells' own image near the view), z = -map z (row 0 the window's lowest world z); texel
            // (c, r) sits on cell (i0 + c st, jTop - r st)
            float cx = field.CellX, cz = field.CellZ;
            float minX = field.OriginX + (i0 + .5f) * cx - .5f * st * cx, minZw = -(field.OriginZ + (jTop + .5f) * cz) - .5f * st * cz;
            Shader.SetGlobalVector(FrontRectId, new Vector4(minX, minZw, 1f / (cx * st), 1f / (cz * st)));
            Shader.SetGlobalVector(FrontInfoId, new Vector4(FieldRes, FieldRes, st, 1f));
        }

        /// <summary>Into the window's a (FillWindow leaves it 0): how much flame stands at each texel, 0..1, from the markers'
        /// strips (about .12 unit either side of each, tapering over the third at each end, where the bake's flames
        /// stop short of the card's ends: splatted end to end, the gaps between flames glowed too; by its heat and its height:
        /// a quiet stretch's low flames give little), for the terrain's glowing line under the flames (Terrain.shader, _SE_FrontInfo.w 1: the glow only where
        /// flames stand, embers where they are low; 2026-12-30, the coordinator: at night "a broad flat ribbon where no flame
        /// stands"). The ends are the strips' own (glided), so the glow keeps under them; and a texel's share rises at most 1.5
        /// and falls at most 1 a second (carried over from refill to refill, scrolled with the window), so no patch of ground
        /// lights up or goes dark in a frame as a strip slides over it (2026-12-30, the user: "flashing").</summary>
        void SplatFlames(int i0, int jTop, int st)
        {
            float cx = field.CellX * st, cz = field.CellZ * st;
            float ox = field.OriginX + (i0 + .5f) * field.CellX, oz = field.OriginZ + (jTop + .5f) * field.CellZ;   // texel (0, 0) in map
            float r = math.max(.12f, cx * .75f);
            System.Array.Clear(flameT, 0, flameT.Length); System.Array.Clear(flameRowT, 0, FieldRes);
            // every marker's body, also those still dying after their marker has gone (their glow went out in a frame), as far as each
            // has flared up (Vis: with the heat alone the glow came up within a refill or two)
            for (int bi = 0; bi < bodyCount; bi++)
            {
                ref var b = ref bodies[bi];
                if ((uint)b.Key < 0x60000000u || (uint)b.Key >= 0x70000000u) continue;
                float hB = b.StripOn ? b.CardH / (StripAspect * StripFrameM / StripFlameM) : b.Height;   // the flames' eased height
                float v = math.saturate(b.Heat * 1.4f) * (b.StripOn ? b.Vis : 1f) * math.smoothstep(.05f, .25f, hB);
                if (v < .02f) continue;
                float3 ea = b.StripOn ? b.GA : b.EndA, eb = b.StripOn ? b.GB : b.EndB;
                if (!b.StripOn && !b.Ends) { var ax = new float3(b.Axis.x, 0, b.Axis.y) * b.Length; ea = b.Pos - ax; eb = b.Pos + ax; }
                if (viewPeriod > 0f) { float sh = viewPeriod * math.round((b.Pos.x - ViewFocus.x) / viewPeriod); ea.x -= sh; eb.x -= sh; }
                float2 a2 = ea.xz, ab = eb.xz - ea.xz;
                float kp = b.StripOn ? math.saturate(b.K) : 0f;   // drawn as its three pieces: the glow under each, none in the gaps between
                float l2 = math.max(math.lengthsq(ab), 1e-6f);
                int c0 = math.max(0, (int)math.floor((math.min(ea.x, eb.x) - r - ox) / cx)), c1 = math.min(FieldRes - 1, (int)math.ceil((math.max(ea.x, eb.x) + r - ox) / cx));
                int r0 = math.max(0, (int)math.floor((oz - math.max(ea.z, eb.z) - r) / cz)), r1 = math.min(FieldRes - 1, (int)math.ceil((oz - math.min(ea.z, eb.z) + r) / cz));
                for (int row = r0; row <= r1; row++)
                {
                    flameRowT[row] = true;
                    for (int col = c0; col <= c1; col++)
                    {
                        float2 q = new float2(ox + col * cx, oz - row * cz) - a2;
                        float u = math.saturate(math.dot(q, ab) / l2);
                        float d = math.length(q - ab * u);
                        if (d >= r) continue;
                        float w = v * (1f - math.smoothstep(r * .45f, r, d)) * math.smoothstep(0f, .33f, u) * math.smoothstep(1f, .67f, u);
                        if (kp > .02f) { float um = math.abs(u - .5f); w *= math.lerp(1f, 1f - math.smoothstep(PieceW * .25f, PieceW * .55f, math.min(um, math.abs(um - PieceAt * .5f))), kp); }
                        int o = row * FieldRes + col;
                        if (w > flameT[o]) flameT[o] = w;
                    }
                }
            }
            // from the last refill's share, the window's scroll taken off
            int di = i0 - flameI0, dj = flameJ0 - jTop;
            if (field.Wraps) di -= field.Columns * (int)math.round((float)di / field.Columns);
            float dt = fxClock - flameAt;
            bool carry = flameStep == st && dt >= 0f && dt < .5f;
            di /= st; dj /= st;
            float up = 1.5f * dt, down = dt;
            for (int row = 0; row < FieldRes; row++)
            {
                int was = row + dj;
                bool had = carry && was >= 0 && was < FieldRes, any = false;
                if (flameRowT[row] || (had && flameRowA[was]) || !had)
                    for (int col = 0; col < FieldRes; col++)
                    {
                        int o = row * FieldRes + col, cw = col + di;
                        float v = flameT[o];
                        if (had && cw >= 0 && cw < FieldRes) { float a = flameA[was * FieldRes + cw]; v = math.clamp(v, a - down, a + up); }
                        flameT[o] = v;
                        if (v > .002f) { any = true; frontPx[o * 4 + 3] = (ushort)math.f32tof16(v); }
                    }
                flameRowT[row] = any;
            }
            (flameA, flameT) = (flameT, flameA); (flameRowA, flameRowT) = (flameRowT, flameRowA);
            flameI0 = i0; flameJ0 = jTop; flameStep = st; flameAt = fxClock;
        }

        float[] flameA = new float[FieldRes * FieldRes], flameT = new float[FieldRes * FieldRes];   // the texels' share of flame: the last refill's, this one's
        bool[] flameRowA = new bool[FieldRes], flameRowT = new bool[FieldRes];
        int flameI0, flameJ0, flameStep;
        float flameAt = -1f;

        int frontStep = 1, frontMapI, frontMapJ, frontMapStep;
        float frontMapClock = -1f;
    }
}
