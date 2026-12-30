using System;
using SE.Core.World;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// fb/tidemass (2026-12-29; the user: "the tide isn't physical enough, it doesn't feel like it's really in the world and it
    /// jolts between hexes more like a liquid than a mass of creatures and clips through everything"): the Black Tide drawn as a
    /// crowd of persistent creatures instead of bodies invented per hex. The server stays the authority on how many creatures
    /// stand in each hex (MireField); this keeps a pool of agents, each a body with its own position, velocity, heading and
    /// gait, that walks continuously over the ground to keep the hexes' counts:
    ///
    ///   Reconcile  (one Burst job) each hex's target (its creatures / <see cref="Repr"/>, the creatures one agent stands for:
    ///              1 until the field outgrows <see cref="MaxAgents"/>) against the agents in it or bound for it. An agent in
    ///              a hex over its count walks to the neighbour (or the one beyond) most short of its count, preferring the
    ///              flow's direction and the side of the hex it already stands on, so the front ranks step forward and the mass
    ///              advances body by body; with nowhere to go it dies (slumps on the spot and sinks). A hex short of its count
    ///              after that (fresh mass: a pour, a hive, a glob) raises new bodies out of the corrupted ground.
    ///   Steer      (Burst, all cores) each agent's wanted velocity: to its goal, or along the hex's flow at a speed throttled by
    ///              how full the hex ahead is (a front that presses but never outruns the server's mass), toward a unit it can
    ///              reach, away from fire; local separation from its neighbours (a spatial hash), the strains and the players'
    ///              units; the obstacle field round the view (MireObstacles: walls, gates, buildings, trees): it slides along a
    ///              face, or climbs it when the press behind is strong, the server says the mass is on the structure or the
    ///              work is low, goes over the top and drops down the far side; craters and machine-gun lanes shove it out; a
    ///              blast throws it. Height from the terrain (TerrainView, the one ground function) plus the stack: where the
    ///              press is high the bodies climb over each other into a mound. Smoothed velocity, heading and gait phase.
    ///   Write      (Burst) the instances (SE/MireCreature through MireBodies' batches), level by on-screen size within budgets.
    ///
    /// Nothing per agent outside native arrays; no per-frame allocation. PerfFlags.OffTideCrowd: not used (the old heap and
    /// per-hex bodies); OffTideCollide: no separation and no obstacles (a cost check); OffTideDust: no kicked-up dirt.
    /// </summary>
    public sealed class MireCrowd : MireCrowdBase
    {
        public const float M = 1f / 25f;
        public const int Capacity = 24000;
        public static float MinBodyPixels = 1f;

        const int Buckets = 1 << 16;
        const float Cell = .05f;          // the spatial hash's cell (world units, ~1.25 m): the separation radius
        const float DieTime = 1.25f;      // seconds a dying body takes to slump and sink

        public struct Agent
        {
            public float2 P, V;           // map position and velocity (world units, a second)
            public float Gy, Y, Air, Vy;  // ground height (world units), stack / climb height (metres), thrown height (world units), its vertical speed
            public float Yaw, Pitch, Roll, Phase, Rate;
            public float Seed, Pace, Press, Climb;
            public float Born, Dying, AirAt, Heat;
            public float2 Wall;           // the face it presses (unit, map; zero: none)
            public int Cur, Goal, Mode;   // hex it stands in; hex it walks to (-1 none); 0 run, 1 climb, 2 bite, 3 hold, 4 crawl
            public int Vis;
        }

        NativeArray<Agent> agents, next;
        NativeArray<int> alloc, target, stamp, touched, nb, cellCount, cellStart, sorted, state;
        NativeArray<float> fill, hitAt;
        NativeArray<byte> meta;
        NativeArray<int> active;
        NativeArray<float4> discs, blasts, dust, planes;
        NativeArray<float3> bounds;
        int frame, n, fieldRev = -1, discCount, blastCount, w, h;
        float period;
        bool wrap, ok;
        uint rng = 0x9E3779B9u;

        public int DiscCapacity => discs.Length;

        public MireCrowd()
        {
            agents = new NativeArray<Agent>(Capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            next = new NativeArray<Agent>(Capacity, Allocator.Persistent, NativeArrayOptions.ClearMemory);
            cellCount = new NativeArray<int>(Buckets, Allocator.Persistent);
            cellStart = new NativeArray<int>(Buckets, Allocator.Persistent);
            sorted = new NativeArray<int>(Capacity, Allocator.Persistent);
            state = new NativeArray<int>(8, Allocator.Persistent);
            discs = new NativeArray<float4>(512, Allocator.Persistent);
            blasts = new NativeArray<float4>(24, Allocator.Persistent);
            dust = new NativeArray<float4>(16, Allocator.Persistent);
            planes = new NativeArray<float4>(6, Allocator.Persistent);
            bounds = new NativeArray<float3>(6, Allocator.Persistent);
            ok = true;
        }

        void Ensure(MireField f, HexGrid g)
        {
            if (alloc.IsCreated && f.N == alloc.Length && f.W == w) return;
            DisposeGrid();
            int N = f.N;
            w = f.W; h = f.H; period = f.Period; wrap = f.Wrap;
            alloc = new NativeArray<int>(N, Allocator.Persistent); target = new NativeArray<int>(N, Allocator.Persistent);
            stamp = new NativeArray<int>(N, Allocator.Persistent); touched = new NativeArray<int>(N, Allocator.Persistent);
            fill = new NativeArray<float>(N, Allocator.Persistent); hitAt = new NativeArray<float>(N, Allocator.Persistent);
            meta = new NativeArray<byte>(N, Allocator.Persistent); active = new NativeArray<int>(N, Allocator.Persistent);
            nb = new NativeArray<int>(N * 6, Allocator.Persistent);
            for (int i = 0; i < N; i++) hitAt[i] = -100f;
            if (g != null && g.Nb.Length == N * 6) nb.CopyFrom(g.Nb);
            else for (int i = 0; i < N * 6; i++) nb[i] = -1;
            n = 0; fieldRev = -1; frame = 0;
        }

        void DisposeGrid()
        {
            if (alloc.IsCreated) alloc.Dispose(); if (target.IsCreated) target.Dispose(); if (stamp.IsCreated) stamp.Dispose();
            if (touched.IsCreated) touched.Dispose(); if (fill.IsCreated) fill.Dispose(); if (hitAt.IsCreated) hitAt.Dispose();
            if (meta.IsCreated) meta.Dispose(); if (active.IsCreated) active.Dispose(); if (nb.IsCreated) nb.Dispose();
        }

        public override void Clear() { n = 0; Count = 0; blastCount = 0; discCount = 0; fieldRev = -1; if (hitAt.IsCreated) for (int i = 0; i < hitAt.Length; i++) hitAt[i] = -100f; }

        /// <summary>A hit landed on hex t's knot: the bodies there flinch.</summary>
        public override void NoteHit(int t, float time) { if (hitAt.IsCreated && (uint)t < (uint)hitAt.Length) hitAt[t] = time; }

        /// <summary>A shell landed in the mass at map (x, z): the bodies within the radius are thrown (once, this frame).</summary>
        public override void NoteBlast(float x, float z, float radius, float time)
        {
            if (blastCount < blasts.Length) blasts[blastCount++] = new float4(x, z, math.max(.25f, radius), time);
        }

        /// <summary>Begin this frame's moving obstacles: the strains and the players' units the bodies part round (map x, z, radius).</summary>
        public override void ClearDiscs() => discCount = 0;
        public override void AddDisc(float x, float z, float r, float kind) { if (discCount < discs.Length) discs[discCount++] = new float4(x, z, r, kind); }

        /// <summary>
        /// Per frame: reconcile the agents with the field, steer them, write the instances into the three levels' outputs
        /// from offset 0 (c0..c2 return the counts, lo/hi the bounds per level). Dust points come back through <paramref name="dustOut"/>.
        /// </summary>
        public void Step(MireField f, MireHeap heap, WorldModel world, Camera cam, Plane[] frustum, Vector3 eye, float camX, float time, float dt,
            NativeArray<HordeInstance> out0, NativeArray<HordeInstance> out1, NativeArray<HordeInstance> out2,
            out int c0, out int c1, out int c2, Vector3[] lo, Vector3[] hi, Action<float3, float3, bool> dustOut)
        {
            c0 = c1 = c2 = 0;
            if (!ok || f == null || f.Q == null || world == null || !world.Ready || !heap.Tiles.IsCreated) { n = 0; Count = 0; return; }
            Ensure(f, world.Grid);
            frame++;
            dt = math.clamp(dt, 0f, .1f);
            // the field's meta and active list (only when a message landed)
            if (fieldRev != f.Revision)
            {
                fieldRev = f.Revision;
                meta.CopyFrom(f.Meta);
                NativeArray<int>.Copy(f.Active, active, f.ActiveCount);
            }
            // creatures an agent stands for, with hysteresis (a jump re-sizes every hex at once)
            float want = math.max(1f, f.Total / math.max(1f, MaxAgents * .92f));
            if (want > Repr * 1.1f || want < Repr / 1.25f) Repr = want;
            for (int i = 0; i < 6; i++) planes[i] = new float4(frustum[i].normal, frustum[i].distance);
            float pixK = cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            float orthoPx = cam.orthographic ? cam.pixelHeight / (2f * Mathf.Max(.01f, cam.orthographicSize)) : 0f;
            rng = rng * 1664525u + 1013904223u;

            var rec = new ReconcileJob
            {
                Agents = agents, Count = n, Max = math.min(MaxAgents, Capacity), Tiles = heap.Tiles, Active = active, ActiveCount = f.ActiveCount,
                Nb = nb, Meta = meta, Alloc = alloc, Target = target, Stamp = stamp, Touched = touched, Fill = fill, HitAt = hitAt, State = state,
                W = w, H = h, Period = period, Wrap = wrap, Repr = Repr, Time = time, Frame = frame, Seed = rng,
            };
            rec.Run();
            n = state[0]; Spawned = state[1]; Died = state[2]; Assigned = state[3];
            Count = n;
            if (n == 0) { blastCount = 0; return; }

            var hash = new HashJob { Agents = agents, Count = n, CellCount = cellCount, CellStart = cellStart, Sorted = sorted };
            hash.Run();

            var steer = new SteerJob
            {
                In = agents, Out = next, CellCount = cellCount, CellStart = cellStart, Sorted = sorted, Tiles = heap.Tiles, Meta = meta, Nb = nb,
                Fill = fill, FillStamp = stamp, Frame = frame, HitAt = hitAt, Discs = discs, DiscCount = discCount, Blasts = blasts, BlastCount = blastCount,
                Obst = heap.ObstCells, OP = heap.Obst, Wounds = heap.Wounds, Planes = planes, CamX = camX,
                W = w, H = h, Period = period, Wrap = wrap, Time = time, Dt = dt, Collide = Collide && !SE.Runtime.PerfFlags.OffTideCollide,
            };
            unsafe
            {
                var tv = world.View;
                steer.THeight = tv.Height; steer.TWater = tv.Water; steer.TImpacts = tv.Impacts; steer.TTrenches = tv.Trenches; steer.TPads = tv.Pads; steer.TRocks = tv.Rocks;
                steer.TKnown = tv.Known; steer.TGeo = tv.GeoFlags; steer.TBiome = tv.Biome; steer.TImpactCounts = tv.ImpactCounts; steer.TNb = tv.Nb;
                steer.TW = tv.W; steer.TH = tv.H; steer.TWrap = tv.Wrap; steer.TServerRocks = tv.ServerRocks; steer.TPeriod = tv.Period;
            }
            steer.Schedule(n, 64).Complete();
            (agents, next) = (next, agents);
            blastCount = 0;

            var write = new WriteJob
            {
                Agents = agents, Count = n, Out0 = out0, Out1 = out1, Out2 = out2, B0 = Math.Min(Budget0, out0.Length), B1 = Math.Min(Budget1, out1.Length), B2 = Math.Min(BudgetImpostor, out2.Length),
                Eye = eye, PixK = pixK, OrthoPx = orthoPx, MinPx = MinBodyPixels, CamX = camX, Period = period, Wrap = wrap, Time = time, Frame = frame,
                Bounds = bounds, State = state, Dust = dust, DustOn = Dust && dustOut != null && !SE.Runtime.PerfFlags.OffTideDust, Tiles = heap.Tiles, Fuse = f.Fuse,
            };
            write.Run();
            c0 = state[4]; c1 = state[5]; c2 = state[6]; Visible = c0 + c1 + c2;
            for (int l = 0; l < 3; l++) { lo[l] = bounds[l * 2]; hi[l] = bounds[l * 2 + 1]; }
            int dn = state[7];
            for (int i = 0; i < dn; i++) { var d = dust[i]; bool wet = d.w > 100f; float ang = wet ? d.w - 1000f : d.w; dustOut(new float3(d.x, d.y, d.z), new float3(math.cos(ang), 0, math.sin(ang)), wet); }
        }

        public override void Dispose()
        {
            DisposeGrid();
            if (agents.IsCreated) agents.Dispose(); if (next.IsCreated) next.Dispose();
            if (cellCount.IsCreated) cellCount.Dispose(); if (cellStart.IsCreated) cellStart.Dispose(); if (sorted.IsCreated) sorted.Dispose();
            if (state.IsCreated) state.Dispose(); if (discs.IsCreated) discs.Dispose(); if (blasts.IsCreated) blasts.Dispose();
            if (dust.IsCreated) dust.Dispose(); if (planes.IsCreated) planes.Dispose(); if (bounds.IsCreated) bounds.Dispose();
            ok = false;
        }

        // ------------------------------------------------------------------ shared helpers (Burst-safe)

        static uint Hash(uint v)
        {
            uint s = v * 747796405u + 2891336453u;
            uint word = ((s >> (int)((s >> 28) + 4u)) ^ s) * 277803737u;
            return (word >> 22) ^ word;
        }
        static float U(uint v) => Hash(v) * (1f / 4294967296f);

        static float2 DirVec(int d)
        {
            switch (d)
            {
                case 0: return new float2(1f, 0f);
                case 1: return new float2(.5f, -.8660254f);
                case 2: return new float2(-.5f, -.8660254f);
                case 3: return new float2(-1f, 0f);
                case 4: return new float2(-.5f, .8660254f);
                case 5: return new float2(.5f, .8660254f);
                default: return float2.zero;
            }
        }

        static float2 Centre(int t, int w) => new float2(HexMath.CenterX(t, w), HexMath.CenterZ(t, w));
        static float Dx(float a, float b, float period, bool wrap) => HexMath.DxWrap(a, b, period, wrap);

        /// <summary>An agent's own spot in a hex (its offset from the centre, within ~.8 of the radius), from its seed.</summary>
        // its spot in a hex: fb/tidemass (2026-12-29; the user: the black ground "takes away the horde aspect"), the creatures,
        // not a stain, must carry the mass: each hex's bodies gather in three packs (slowly wheeling round the hex) instead of
        // a uniform sprinkle, packed shoulder to shoulder at the core and thinning at the edge, bare ground between the packs
        // fb/tidemass (2026-12-29; "the tide seems to group on hexes"): a wide gaussian round the centre (sigma .72, out to
        // 1.9, reaching into every neighbour) instead of packs inside the hex, so the hexes' bodies overlap into one sheet
        // (as MireCrowd.compute's Spot, which also warps it in world space)
        static float2 Spot(float seed, int hex, float time)
        {
            uint s = (uint)(seed * 16777216f), h = (uint)hex * 2654435761u;
            uint k = s ^ h;
            float r = math.min(.72f * math.sqrt(-2f * math.log(math.max(U(k + 17u), 1e-4f))), 1.9f);
            float a = U(k) * 6.2832f + time * (.02f + .05f * U(k + 29u)) * (U(k + 41u) < .5f ? -1f : 1f);
            return new float2(math.cos(a), math.sin(a)) * r;
        }

        // ------------------------------------------------------------------ reconcile

        [BurstCompile]
        struct ReconcileJob : IJob
        {
            public NativeArray<Agent> Agents;
            public int Count, Max;
            [ReadOnly] public NativeArray<float4> Tiles;
            [ReadOnly] public NativeArray<int> Active, Nb;
            [ReadOnly] public NativeArray<byte> Meta;
            [ReadOnly] public NativeArray<float> HitAt;
            public int ActiveCount;
            public NativeArray<int> Alloc, Target, Stamp, Touched, State;
            public NativeArray<float> Fill;
            public int W, H, Frame;
            public float Period, Repr, Time;
            public bool Wrap;
            public uint Seed;
            int nt;

            void Touch(int t)
            {
                if (Stamp[t] == Frame) return;
                Stamp[t] = Frame; Alloc[t] = 0;
                float m = Tiles[t].x;
                Target[t] = m < .3f ? 0 : (int)math.floor(m / Repr + .5f);
                Touched[nt++] = t;
            }

            int Margin(int t) => (int)(Target[t] * .05f);

            public void Execute()
            {
                nt = 0;
                int n = Count, died = 0, spawned = 0, assigned = 0;
                // 1. the dead that have sunk and the lost
                for (int i = 0; i < n;)
                {
                    var a = Agents[i];
                    if ((a.Dying >= 0f && Time - a.Dying > DieTime) || a.Cur < 0) { Agents[i] = Agents[n - 1]; n--; continue; }
                    i++;
                }
                // 2. the field's hexes, then every agent's (its goal, or where it stands)
                for (int i = 0; i < ActiveCount; i++) Touch(Active[i]);
                for (int i = 0; i < n; i++)
                {
                    var a = Agents[i];
                    if (a.Dying >= 0f) continue;
                    int t = a.Goal >= 0 ? a.Goal : a.Cur;
                    Touch(t);
                    Alloc[t]++;
                }
                // 3. over: walk to the neighbour most short (ring 1, then straight out), else die
                int start = n > 0 ? (int)(Seed % (uint)n) : 0;
                for (int k = 0; k < n; k++)
                {
                    int i = (start + k) % n;
                    var a = Agents[i];
                    if (a.Dying >= 0f) continue;
                    if (a.Goal >= 0)
                    {
                        // bound for a hex that no longer wants it: free again (counted where it stands)
                        if (Alloc[a.Goal] <= Target[a.Goal]) continue;
                        Alloc[a.Goal]--; a.Goal = -1; Touch(a.Cur); Alloc[a.Cur]++;
                    }
                    int t = a.Cur;
                    if (Alloc[t] <= Target[t]) { Agents[i] = a; continue; }
                    int m = Meta[t] & 7;
                    float2 flow = m < 6 ? DirVec(m) : float2.zero;
                    float2 c = Centre(t, W);
                    float2 off = new float2(Dx(c.x, a.P.x, Period, Wrap), a.P.y - c.y);
                    float ol = math.length(off);
                    float2 offN = ol > 1e-3f ? off / ol : float2.zero;
                    int best = -1; float bestS = 0f;
                    for (int d = 0; d < 6; d++)
                    {
                        int n1 = Nb[t * 6 + d];
                        if (n1 < 0) continue;
                        float2 dv = DirVec(d);
                        float face = 1.3f + .6f * math.dot(dv, flow) + .9f * math.dot(offN, dv) * math.saturate(ol * 2f);
                        if (face <= 0f) continue;
                        Touch(n1);
                        int def = Target[n1] - Alloc[n1];
                        if (def > 0)
                        {
                            float s = (.6f + .4f * math.saturate(def / math.max(1f, Target[n1]))) * face;
                            if (s > bestS) { bestS = s; best = n1; }
                        }
                        int n2 = Nb[n1 * 6 + d];
                        if (n2 < 0) continue;
                        Touch(n2);
                        int def2 = Target[n2] - Alloc[n2];
                        if (def2 > 0)
                        {
                            float s = (.6f + .4f * math.saturate(def2 / math.max(1f, Target[n2]))) * face * .5f;
                            if (s > bestS) { bestS = s; best = n2; }
                        }
                    }
                    if (best >= 0)
                    {
                        a.Goal = best; Alloc[t]--; Alloc[best]++; assigned++;
                    }
                    else if (Alloc[t] > Target[t] + Margin(t))
                    {
                        a.Dying = Time; Alloc[t]--; died++;
                    }
                    Agents[i] = a;
                }
                // 4. short: new bodies rise out of the ground (a share of the gap a frame, so a pour swells instead of popping)
                int budget = math.max(200, Max / 30);
                for (int j = 0; j < nt && n < Max && spawned < budget; j++)
                {
                    int t = Touched[j];
                    int gap = Target[t] - Alloc[t] - Margin(t);
                    if (gap <= 0) continue;
                    float2 c = Centre(t, W);
                    int m = Meta[t] & 7;
                    float2 flow = m < 6 ? DirVec(m) : float2.zero;
                    int k = math.min(gap, math.max(4, gap / 3));
                    for (int s = 0; s < k && n < Max && spawned < budget; s++)
                    {
                        uint id = Seed ^ (uint)(t * 9781 + s * 6271 + Frame * 131);
                        float seed = U(id);
                        float2 o = Spot(seed, t, Time) * 1.1f - flow * .15f;
                        var a = new Agent
                        {
                            P = new float2(c.x + o.x, c.y + o.y), V = flow * .3f, Gy = float.NaN, Y = 0f, Air = 0f, Vy = 0f,
                            Yaw = math.atan2(flow.x, -flow.y) + (U(id + 3u) - .5f) * 2f, Seed = seed, Pace = .8f + .45f * U(id + 5u),
                            Phase = U(id + 7u) * 3f, Rate = 1f, Born = Time - U(id + 9u) * .3f, Dying = -1f, AirAt = -100f, Cur = t, Goal = -1,
                        };
                        if (Wrap) a.P.x = HexMath.FPosMod(a.P.x, Period);
                        Agents[n++] = a; Alloc[t]++; spawned++;
                    }
                }
                // 5. how full each hex is (the steer's throttle along the flow)
                for (int j = 0; j < nt; j++)
                {
                    int t = Touched[j];
                    Fill[t] = Target[t] > 0 ? Alloc[t] / (float)Target[t] : 9f;
                }
                State[0] = n; State[1] = spawned; State[2] = died; State[3] = assigned;
            }
        }

        // ------------------------------------------------------------------ the spatial hash

        static int Key(float2 p) { int cx = (int)math.floor(p.x / Cell), cz = (int)math.floor(p.y / Cell); return (int)(((uint)cx * 73856093u ^ (uint)cz * 19349663u) & (Buckets - 1)); }

        [BurstCompile]
        struct HashJob : IJob
        {
            [ReadOnly] public NativeArray<Agent> Agents;
            public int Count;
            public NativeArray<int> CellCount, CellStart, Sorted;
            public void Execute()
            {
                for (int i = 0; i < Buckets; i++) CellCount[i] = 0;
                for (int i = 0; i < Count; i++) CellCount[Key(Agents[i].P)]++;
                int s = 0;
                for (int i = 0; i < Buckets; i++) { CellStart[i] = s; s += CellCount[i]; CellCount[i] = 0; }
                for (int i = 0; i < Count; i++) { int k = Key(Agents[i].P); Sorted[CellStart[k] + CellCount[k]++] = i; }
            }
        }

        // ------------------------------------------------------------------ steer

        [BurstCompile]
        unsafe struct SteerJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Agent> In;
            [WriteOnly] public NativeArray<Agent> Out;
            [ReadOnly] public NativeArray<int> CellCount, CellStart, Sorted, Nb, FillStamp;
            [ReadOnly] public NativeArray<float4> Tiles, Discs, Blasts, Planes;
            [ReadOnly] public NativeArray<byte> Meta;
            [ReadOnly] public NativeArray<float> Fill, HitAt;
            [ReadOnly] public NativeArray<float2> Obst;
            public MireObstParams OP;
            public MireWoundSet Wounds;
            // the terrain (TerrainView without its main-thread ridge cache: jobs compute the ridge noise directly)
            [NativeDisableUnsafePtrRestriction] public float* THeight, TWater, TImpacts, TTrenches, TPads, TRocks;
            [NativeDisableUnsafePtrRestriction] public byte* TKnown, TGeo, TBiome, TImpactCounts;
            [NativeDisableUnsafePtrRestriction] public int* TNb;
            public int TW, TH, TWrap, TServerRocks;
            public float TPeriod;
            TerrainView View => new TerrainView
            {
                W = TW, H = TH, Wrap = TWrap, Period = TPeriod, Height = THeight, Water = TWater, Known = TKnown, GeoFlags = TGeo, Biome = TBiome,
                Nb = TNb, Impacts = TImpacts, ImpactCounts = TImpactCounts, Trenches = TTrenches, Pads = TPads, Rocks = TRocks, ServerRocks = TServerRocks,
            };
            public int DiscCount, BlastCount, W, H, Frame;
            public float Period, Time, Dt, CamX;
            public bool Wrap, Collide;

            float FillOf(int t) => t < 0 ? 9f : FillStamp[t] == Frame ? Fill[t] : 9f;

            bool Visible(float3 p)
            {
                for (int k = 0; k < 6; k++) { float4 pl = Planes[k]; if (math.dot(pl.xyz, p) + pl.w < -.15f) return false; }
                return true;
            }

            float Ground(float2 m) { var v = View; return v.GroundHeight(m.x, m.y); }

            public void Execute(int i)
            {
                var a = In[i];
                float dt = Dt;
                uint id = (uint)(a.Seed * 16777216f);
                float r1 = U(id + 1u), r2 = U(id + 2u), r3 = U(id + 3u), r4 = U(id + 4u);
                // ---- visible (the last ground height is close enough for the test)
                float drawX = HexMath.NearX(a.P.x, CamX, Period, Wrap);
                float gy0 = float.IsNaN(a.Gy) ? 0f : a.Gy;
                a.Vis = Visible(new float3(drawX, gy0 + a.Air + a.Y * M, -a.P.y)) ? 1 : 0;
                if (a.Dying >= 0f)
                {
                    // slumping where it fell, then sinking
                    a.V *= math.exp(-dt * 6f);
                    a.P += a.V * dt;
                    if (float.IsNaN(a.Gy) || a.Vis != 0) a.Gy = Ground(a.P);
                    a.Y = math.max(0f, a.Y - dt * 3f);
                    a.Air = math.max(0f, a.Air - dt * .5f);
                    Out[i] = a;
                    return;
                }
                int cur = a.Cur;
                float4 tile = (uint)cur < (uint)Tiles.Length ? Tiles[cur] : float4.zero;
                byte meta = (uint)cur < (uint)Meta.Length ? Meta[cur] : (byte)6;
                int dir = meta & 7;
                bool burning = tile.z > .5f, climbing = (meta & 16) != 0;
                float2 flow = dir < 6 ? DirVec(dir) : float2.zero;
                float speed = 1.1f * a.Pace;
                float2 want;
                int mode = 0;
                // ---- where it wants to go
                if (a.Goal >= 0)
                {
                    float2 c = Centre(a.Goal, W) + Spot(a.Seed, a.Goal, Time);
                    float2 d = new float2(Dx(a.P.x, c.x, Period, Wrap), c.y - a.P.y);
                    float dl = math.length(d);
                    if (dl < .35f && TileOf(a.P) == a.Goal) { a.Goal = -1; want = d * 1.5f; }
                    else want = d / math.max(dl, 1e-4f) * speed * math.saturate(.45f + dl * 1.6f);
                }
                else if (dir < 6)
                {
                    // along the flow, throttled by how full the hex ahead is: the front presses at the edge of the mass
                    int ahead = cur >= 0 ? Nb[cur * 6 + dir] : -1;
                    float fa = FillOf(ahead), fh = FillOf(cur);
                    float k = math.saturate(1.35f - fa) * math.saturate(.4f + fh * .6f);
                    float2 side = new float2(-flow.y, flow.x);
                    want = flow * speed * .85f * k + side * math.sin(Time * (.5f + .6f * r2) + r3 * 30f) * .12f * speed;
                    // where it may not go on, it spreads over its own hex
                    float2 c = Centre(cur, W) + Spot(a.Seed, cur, Time) + flow * .3f;
                    float2 d = new float2(Dx(a.P.x, c.x, Period, Wrap), c.y - a.P.y);
                    want += d * (1f - k) * .9f;
                    if (math.lengthsq(want) < .01f) mode = 3;
                }
                else
                {
                    // holding: milling about its spot, turning, shoving
                    float2 c = Centre(math.max(cur, 0), W) + Spot(a.Seed, math.max(cur, 0), Time);
                    float2 d = new float2(Dx(a.P.x, c.x, Period, Wrap), c.y - a.P.y);
                    float ang = Time * (.4f + .7f * r1) + r2 * 6.2832f;
                    want = d * .9f + new float2(math.cos(ang), math.sin(ang)) * .1f * speed;
                    mode = 3;
                }
                if (burning)
                {
                    // on fire: bolting in its own direction, fast
                    float ang = r4 * 6.2832f + math.floor(Time * .7f + r1) * 2.1f;
                    want = new float2(math.cos(ang), math.sin(ang)) * speed * 1.6f;
                    a.Heat = math.min(1f, a.Heat + dt * 3f);
                }
                else a.Heat = math.max(0f, a.Heat - dt * .7f);
                if (a.Pace < .9f && mode == 0 && r4 < .25f) mode = 4;   // a quarter of the slow ones crawl low

                // ---- the players' units (prey) and the strains: go for the one in reach, part round the rest
                float2 push = float2.zero;
                float press = 0f;
                bool bite = false;
                if (Collide)
                {
                    float bestD = 9f; float2 bestTo = float2.zero; float bestR = 0f;
                    for (int k = 0; k < DiscCount; k++)
                    {
                        float4 dc = Discs[k];
                        float2 d = new float2(Dx(dc.x, a.P.x, Period, Wrap), a.P.y - dc.y);
                        float dl = math.length(d);
                        float rr = dc.z + .03f;
                        if (dl < rr && dl > 1e-4f) { push += d / dl * (rr - dl) * 14f; press += (rr - dl) / rr; }
                        if (dc.w < .5f && dl < bestD) { bestD = dl; bestTo = -d; bestR = dc.z; }   // kind 0: a unit the tide can bite
                    }
                    if (bestD < .75f && !burning && r1 > .15f)
                    {
                        float dl = math.max(bestD, 1e-4f);
                        float stand = bestR + .035f;
                        want = bestTo / dl * speed * 1.2f * math.saturate((dl - stand) * 6f);
                        if (dl < stand + .06f) bite = true;
                    }
                }

                // ---- separation from the bodies round it (3x3 cells), its press
                float2 avgV = float2.zero; int nbrs = 0;
                if (Collide && a.Vis != 0)
                {
                    int cx = (int)math.floor(a.P.x / Cell), cz = (int)math.floor(a.P.y / Cell);
                    int seen = 0;
                    for (int oz = -1; oz <= 1 && seen < 28; oz++)
                        for (int ox = -1; ox <= 1 && seen < 28; ox++)
                        {
                            int key = (int)(((uint)(cx + ox) * 73856093u ^ (uint)(cz + oz) * 19349663u) & (Buckets - 1));
                            int s0 = CellStart[key], sn = CellCount[key];
                            for (int s = 0; s < sn && seen < 28; s++)
                            {
                                int j = Sorted[s0 + s];
                                if (j == i) continue;
                                var b = In[j];
                                float2 d = a.P - b.P;
                                float dd = math.lengthsq(d);
                                if (dd >= Cell * Cell) continue;
                                seen++;
                                float dl = math.sqrt(dd);
                                float k = (Cell - dl) / Cell;
                                push += (dl > 1e-5f ? d / dl : new float2(r1 - .5f, r2 - .5f)) * k * 1.4f;
                                press += k * (b.Y > a.Y + .2f ? .5f : 1f);
                                avgV += b.V; nbrs++;
                            }
                        }
                    if (nbrs > 0) want = math.lerp(want, avgV / nbrs, .18f);
                }
                a.Press = math.lerp(a.Press, press, 1f - math.exp(-dt * 5f));

                // ---- blasts: thrown clear (once)
                for (int k = 0; k < BlastCount; k++)
                {
                    float4 bl = Blasts[k];
                    float2 d = new float2(Dx(bl.x, a.P.x, Period, Wrap), a.P.y - bl.y);
                    float dl = math.length(d);
                    if (dl > bl.z * 1.25f || a.Air > 0f) continue;
                    float k2 = 1f - dl / (bl.z * 1.25f);
                    float2 o = dl > 1e-4f ? d / dl : new float2(r1 - .5f, r2 - .5f);
                    a.V = o * (.6f + 1.4f * k2) * (.7f + .6f * r3);
                    a.Vy = (.5f + 1.3f * k2) * (.6f + .8f * r4);
                    a.Air = .001f; a.AirAt = Time;
                }

                // ---- integrate
                if (a.Air > 0f)
                {
                    a.Vy -= 3.2f * dt;
                    a.Air += a.Vy * dt;
                    a.P += a.V * dt;
                    a.V *= math.exp(-dt * .4f);
                    if (a.Air <= 0f) { a.Air = 0f; a.Vy = 0f; a.V *= .3f; }
                }
                else
                {
                    float2 v = want + push;
                    a.V = math.lerp(a.V, v, 1f - math.exp(-dt * 5.5f));
                    float sp = math.length(a.V);
                    if (sp > 2f) a.V *= 2f / sp;
                    a.P += a.V * dt + push * (.0015f);
                }
                // craters and lanes shove it out onto their rims
                if (Wounds.N > 0)
                {
                    float2 pv = Wounds.Push(a.P, out float edge);
                    a.P += pv * math.saturate(dt * 6f);
                }

                // ---- the obstacle field: slide along a face, or climb it, over the top and down the far side
                float climbTarget = 0f;
                a.Wall = float2.zero;
                if (Collide && OP.N > 0 && a.Air <= 0f)
                {
                    float2 ob = MireObstacles.Sample(Obst, OP, a.P, out float fade);
                    const float clear = .9f;   // metres from the face to the body's middle
                    if (fade > 0f && ob.x < clear + 1.5f)
                    {
                        const float e = .04f;
                        float gx = MireObstacles.Sample(Obst, OP, a.P + new float2(e, 0f), out _).x - MireObstacles.Sample(Obst, OP, a.P - new float2(e, 0f), out _).x;
                        float gz = MireObstacles.Sample(Obst, OP, a.P + new float2(0f, e), out _).x - MireObstacles.Sample(Obst, OP, a.P - new float2(0f, e), out _).x;
                        float2 g = new float2(gx, gz);
                        float gl = math.length(g);
                        float2 outN = gl > 1e-4f ? g / gl : float2.zero;
                        float into = -math.dot(want, outN);
                        float height = ob.y;
                        bool over = a.Climb >= height - .35f && height > 0f;
                        bool canClimb = height > 0f && (height < 1.4f || climbing || a.Press > 2.6f || (height < 4f && a.Press > 1.6f));
                        if (ob.x < clear && !over)
                        {
                            if (into > .02f && canClimb)
                            {
                                // climbing the face: nose up, clinging, hauling up to the top
                                climbTarget = height;
                                a.Climb = math.min(height, a.Climb + dt * (1.6f + 1.4f * r2) * (1f + .3f * math.min(a.Press, 3f)));
                                mode = 1;
                                a.Wall = -outN;
                            }
                            // never through it: pushed back out, the velocity into the face removed (it slides)
                            float pen = (clear - ob.x) * M * fade;
                            a.P += outN * pen;
                            float vin = math.dot(a.V, outN);
                            if (vin < 0f) a.V -= outN * vin;
                        }
                        else if (over && ob.x < .4f) { climbTarget = height; a.Climb = math.max(a.Climb, height); }   // on its top
                    }
                }
                if (climbTarget <= 0f) a.Climb = math.max(0f, a.Climb - dt * 6f);   // off the face: it drops
                if (Wrap) a.P.x = HexMath.FPosMod(a.P.x, Period);
                int t2 = TileOf(a.P);
                if (t2 >= 0) a.Cur = t2;

                // ---- height: the ground, the stack (where the press is high the bodies climb over each other), the climb
                bool fresh = a.Vis != 0 || ((i + Frame) & 7) == 0 || float.IsNaN(a.Gy);
                float slopeF = 0f;
                float2 fwd = new float2(math.sin(a.Yaw), -math.cos(a.Yaw));
                if (fresh)
                {
                    a.Gy = Ground(a.P);
                    if (a.Vis != 0) slopeF = (Ground(a.P + fwd * .03f) - a.Gy) / .03f;
                }
                float stack = math.clamp((a.Press - 2.1f) * .55f, 0f, 2.6f) * (.6f + .8f * r3);
                float yT = math.max(stack, a.Climb);
                a.Y = math.lerp(a.Y, yT, 1f - math.exp(-dt * (yT > a.Y ? 5f : 3f)));

                // ---- heading and gait
                float sp2 = math.length(a.V);
                float turn = 0f;
                if (mode == 1 && math.lengthsq(a.Wall) > .1f) turn = math.atan2(a.Wall.x, -a.Wall.y);
                else if (bite && Collide) turn = math.atan2(want.x + a.V.x * .1f, -(want.y + a.V.y * .1f));
                else if (sp2 > .06f) turn = math.atan2(a.V.x, -a.V.y);
                else turn = a.Yaw + math.sin(Time * (.8f + r2) + r1 * 20f) * dt * 1.5f;
                float dy = turn - a.Yaw;
                dy -= 6.2832f * math.round(dy / 6.2832f);
                a.Yaw += math.clamp(dy, -dt * 7f, dt * 7f);
                if (bite) mode = 2;
                // gait: a stride per ~2.4 m at a run; a climb hauls at its own pace; a bite is fast
                float rate = mode == 1 ? 1.8f + .6f * r1 : mode == 2 ? 3f + 1.2f * r1 : math.clamp(.35f + sp2 * 2.6f, .35f, 4f);
                if (mode == 4) rate *= .7f;
                a.Rate = math.lerp(a.Rate, rate, 1f - math.exp(-dt * 4f));
                a.Phase += dt * a.Rate;
                a.Mode = mode;
                // pitch: the slope along the heading, nose up on a face, a bite's rear; roll: a little body sway
                float pT = mode == 1 ? 1.25f + (r3 - .5f) * .3f : math.atan(slopeF) + (mode == 2 ? .35f * math.sin(Time * 9f + r1 * 9f) : 0f);
                if (a.Air > 0f) pT = 0f;
                // flinch: a hit on its hex
                float since = (uint)cur < (uint)HitAt.Length ? Time - HitAt[cur] : 99f;
                if (since >= 0f && since < .35f && r2 < .45f) pT += .7f * math.exp(-since * 8f);
                a.Pitch = math.lerp(a.Pitch, pT, 1f - math.exp(-dt * 10f));
                a.Roll = math.sin(a.Phase * 3.1416f + r4 * 6f) * .08f * math.saturate(sp2 * 2f);
                Out[i] = a;
            }

            int TileOf(float2 p) => HexMath.TileAt(p.x, p.y, W, H, Wrap);
        }

        // ------------------------------------------------------------------ write

        [BurstCompile]
        struct WriteJob : IJob
        {
            [ReadOnly] public NativeArray<Agent> Agents;
            [ReadOnly] public NativeArray<float4> Tiles;
            public int Count, B0, B1, B2, Frame;
            [NativeDisableParallelForRestriction] public NativeArray<HordeInstance> Out0, Out1, Out2;
            public NativeArray<float3> Bounds;
            public NativeArray<int> State;
            public NativeArray<float4> Dust;
            public float3 Eye;
            public float PixK, OrthoPx, MinPx, CamX, Period, Time, Fuse;
            public bool Wrap, DustOn;

            public void Execute()
            {
                int c0 = 0, c1 = 0, c2 = 0, dn = 0;
                float3 lo = new float3(float.MaxValue), hi = new float3(float.MinValue);
                float3 lo0 = lo, hi0 = hi, lo1 = lo, hi1 = hi, lo2 = lo, hi2 = hi;
                for (int i = 0; i < Count; i++)
                {
                    var a = Agents[i];
                    if (a.Vis == 0 || float.IsNaN(a.Gy)) continue;
                    float x = HexMath.NearX(a.P.x, CamX, Period, Wrap);
                    float3 p = new float3(x, a.Gy + a.Y * M + a.Air, -a.P.y);
                    float dist = math.max(.01f, math.distance(Eye, p));
                    float px = OrthoPx > 0f ? M * OrthoPx : M * PixK / dist;
                    if (px * 1.4f < MinPx) continue;
                    uint id = (uint)(a.Seed * 16777216f);
                    float r5 = U(id + 5u), r6 = U(id + 6u), r7 = U(id + 7u);
                    float scale = M * (.82f + .36f * r7);
                    // rising out of the ground (grows as it climbs out), slumping and sinking as it dies
                    float bornAge = Time - a.Born;
                    float clip, start, rate = 1f, extraX = 0f, extraY = 0f, husk = 0f;
                    if (a.Dying >= 0f)
                    {
                        float age = Time - a.Dying;
                        clip = 4; start = a.Dying; rate = 1.2f;
                        p.y -= math.smoothstep(.55f, DieTime, age) * scale * .6f;
                        scale *= 1f - math.smoothstep(.8f, DieTime, age) * .7f;
                        husk = .35f;
                    }
                    else if (a.Air > 0f) { clip = 5; start = a.AirAt; rate = 1.6f; extraX = (r5 - .5f) * 14f; extraY = a.AirAt; }
                    else if (bornAge < .9f) { clip = 3; start = a.Born; rate = 1.4f; scale *= math.saturate(.25f + bornAge * 1.6f); }
                    else
                    {
                        clip = a.Mode == 1 || a.Mode == 4 ? 2 : 0;
                        start = Time - a.Phase; rate = 1f;
                    }
                    if (scale < .002f) continue;
                    int lod = px >= 28f ? 0 : px >= 7f ? 1 : 2;
                    if (lod == 0 && c0 >= B0) lod = 1;
                    if (lod == 1 && c1 >= B1) lod = 2;
                    if (lod == 2 && c2 >= B2) continue;
                    float sp = math.length(a.V);
                    float agit = math.saturate(.2f + a.Press * .18f + (a.Mode == 2 ? .4f : 0f));
                    float far = math.clamp(14f / math.max(.01f, px * 1.4f), 1f, 3.5f);
                    float glow = (.26f + .14f * r6) * math.saturate(1.6f / far - .1f) + a.Heat * .8f;
                    var inst = new HordeInstance
                    {
                        PosYaw = new float4(p, a.Yaw),
                        Motion = new float4(scale, clip, start, r6 * 10f),
                        Events = new float4(rate, glow, a.Pitch, a.Roll),
                        Extra = new float4(extraX, extraY, agit, husk > 0f ? -husk : a.Heat > .05f ? a.Heat : 0f),
                    };
                    float r = scale * 1.6f;
                    if (lod == 0) { Out0[c0++] = inst; lo0 = math.min(lo0, p - r); hi0 = math.max(hi0, p + r); }
                    else if (lod == 1) { Out1[c1++] = inst; lo1 = math.min(lo1, p - r); hi1 = math.max(hi1, p + r); }
                    else { Out2[c2++] = inst; lo2 = math.min(lo2, p - r); hi2 = math.max(hi2, p + r); }
                    // dust: a few running bodies near the lens a frame kick up dirt (wet on the corrupted film)
                    if (DustOn && dn < Dust.Length && px > 9f && sp > .45f && a.Air <= 0f && a.Y < .4f && a.Dying < 0f
                        && ((uint)(i * 2654435761u) ^ (uint)Frame * 40503u) % 97u < 3u)
                    {
                        bool wet = (uint)a.Cur < (uint)Tiles.Length && Tiles[a.Cur].x >= Fuse;
                        Dust[dn++] = new float4(x, a.Gy, a.P.y, math.atan2(a.V.y, a.V.x) + (wet ? 1000f : 0f));
                    }
                }
                Bounds[0] = lo0; Bounds[1] = hi0; Bounds[2] = lo1; Bounds[3] = hi1; Bounds[4] = lo2; Bounds[5] = hi2;
                State[4] = c0; State[5] = c1; State[6] = c2; State[7] = dn;
            }
        }
    }
}
