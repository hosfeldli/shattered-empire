using System;
using System.Collections.Generic;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/unitexit (2026-12-28, user: "have gates open and close as vehicles go through them, this will be mostly visual"):
    /// the steel leaves of the city wall gates (server city_gate, cityWalls.js) slide open when a friendly ground unit comes
    /// up to the gate and roll shut behind it. Before, both leaves were composed into the cell standing open against the
    /// wall for good. Now each gate's two leaves are drawn here every frame: shut across the mouth, they slide along the
    /// inside of the wall behind its piers while the gate's owner or an ally is within reach of the mouth, and close
    /// about a second after the last one has gone. A hostile unit never opens it, as the server refuses it the gate
    /// (gateRefusal, unitMotion). Remembered (fogged) gates are drawn shut.
    /// Cost: the gate list is rescanned once a second (marking the hexes round each mouth in a per-hex index); each frame
    /// one pass over the unit records reads that index for the unit's hex and measures only the units on a gate hex; ~20
    /// box instances per gate in one batch. No allocation per frame.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        struct GateState
        {
            public int Id, Owner, Level;
            public float2 Origin, Mouth;
            public float R, Mid, Half, Reach, Memory;
            public float Open, FriendAt;
        }

        readonly List<GateState> gates = new List<GateState>();
        readonly List<int> gateMarked = new List<int>();
        int[] gateAt = new int[0];   // per hex: 1 + the index of a gate whose mouth is within reach of it, 0 none
        float gateScanAt = -1f;
        InstanceBatch gateLeaves;

        /// <summary>The unit records the gates watch (set once by the bootstrap).</summary>
        public UnitStore GateUnits;
        /// <summary>Whether owners a and b are on one side (same owner or allies); set once by the bootstrap.</summary>
        public Func<int, int, bool> GateFriends;

        void ScanGates()
        {
            int n = world.Grid.N;
            if (gateAt.Length != n) { gateAt = new int[n]; gateMarked.Clear(); }
            foreach (int t in gateMarked) gateAt[t] = 0;
            gateMarked.Clear();
            // keep each gate's open state across the rescan
            for (int i = 0; i < gates.Count; i++) gateKeep[gates[i].Id] = (gates[i].Open, gates[i].FriendAt);
            gates.Clear();
            foreach (var b in structures.Buildings.Values)
            {
                if (b.Type != "city_gate" || !b.Done || b.WallRadius <= 0f || b.WallHalf <= 0f) continue;
                var origin = new float2(world.Grid.NearX(b.WallCx, b.X), b.WallCz);
                var mouth = origin + Polar(b.WallAngle) * b.WallRadius;
                var g = new GateState
                {
                    Id = b.Id, Owner = b.Owner, Level = Mathf.Clamp(b.Level, 1, 3), Origin = origin, Mouth = mouth,
                    R = b.WallRadius, Mid = b.WallAngle, Half = b.WallHalf, Reach = b.WallHalf * b.WallRadius + .5f, Memory = b.Memory ? .6f : 1f,
                };
                if (gateKeep.TryGetValue(b.Id, out var kept)) { g.Open = kept.open; g.FriendAt = kept.at; }
                else g.FriendAt = -100f;
                gates.Add(g);
                if (b.Memory || gates.Count >= 4000) continue;
                int idx = gates.Count;
                int centre = world.Grid.TileAt(mouth.x, mouth.y);
                if (centre < 0) continue;
                MarkGateTile(centre, idx);
                for (int d = 0; d < 6; d++)
                {
                    int t1 = world.Grid.Nb[centre * 6 + d];
                    if (t1 < 0) continue;
                    MarkGateTile(t1, idx);
                    for (int d2 = 0; d2 < 6; d2++) { int t2 = world.Grid.Nb[t1 * 6 + d2]; if (t2 >= 0) MarkGateTile(t2, idx); }
                }
            }
            gateKeep.Clear();
        }

        readonly Dictionary<int, (float open, float at)> gateKeep = new Dictionary<int, (float, float)>();

        void MarkGateTile(int t, int idx)
        {
            if (t >= gateAt.Length || gateAt[t] != 0) return;
            gateAt[t] = idx;
            gateMarked.Add(t);
        }

        /// <summary>fb/unitexit: when set (the capture's cost probe), the time spent animating gates accumulates in GateTicks.</summary>
        public static bool CostProbe;
        public static long GateTicks;

        void AnimateGates(float time)
        {
            if (!CostProbe) { AnimateGatesCore(time); return; }
            long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            AnimateGatesCore(time);
            GateTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
        }

        void AnimateGatesCore(float time)
        {
            if (gateLeaves == null)
                gateLeaves = new InstanceBatch(MeshKit.Box, RenderResources.Instanced, 256) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
            gateLeaves.Clear();
            if (PerfFlags.OffGates) return;   // the leaves stay composed open in the cells (CityRenderer.Walls.cs WallGate)
            float now = Time.time;
            if (now >= gateScanAt || now < gateScanAt - 2f) { gateScanAt = now + 1f; ScanGates(); }
            if (gates.Count == 0) return;
            // who is at a gate: one pass over the units, a hex lookup each, a distance only on a gate's hexes; every third frame
            // (a gate holds open 1.1 s after the last friend, so a 50 ms look is plenty and the pass costs a third)
            var store = GateUnits;
            if (store != null && gateMarked.Count > 0 && Time.frameCount % 3 == 0)
            {
                var recs = store.Records;
                int slots = store.SlotCount, n = gateAt.Length;
                for (int s = 0; s < slots; s++)
                {
                    ref var u = ref recs[s];
                    if (!u.InUse || u.Tile < 0 || u.Tile >= n || u.AirState >= 0 || (u.Flags & 16384) != 0) continue;   // aircraft; garrisoned
                    int gi = gateAt[u.Tile] - 1;
                    if (gi < 0 || gi >= gates.Count) continue;
                    var g = gates[gi];
                    if (now - g.FriendAt < .25f) continue;   // already held open this frame or just now
                    float ux = u.Motion.Present ? u.Motion.X : world.Grid.CenterX(u.Tile), uz = u.Motion.Present ? u.Motion.Z : world.Grid.CenterZ(u.Tile);
                    float dx = world.Grid.DxWrap(g.Mouth.x, ux), dz = uz - g.Mouth.y;
                    if (dx * dx + dz * dz > g.Reach * g.Reach) continue;
                    if (u.Owner != g.Owner && (GateFriends == null || !GateFriends(u.Owner, g.Owner))) continue;   // hostiles never open it
                    g.FriendAt = now;
                    gates[gi] = g;
                }
            }
            float dt = Mathf.Clamp(Time.deltaTime, 0f, .1f);
            for (int i = 0; i < gates.Count; i++)
            {
                var g = gates[i];
                bool want = g.Memory >= 1f && now - g.FriendAt < 1.1f;
                g.Open = Mathf.MoveTowards(g.Open, want ? 1f : 0f, dt / (want ? .9f : 1.2f));
                gates[i] = g;
                GateLeaves(g);
            }
        }

        /// <summary>A gate's two steel leaves at its open state: framed rails and bars, each sliding from across its half of
        /// the mouth to behind its pier along the inside of the wall (the shape WallGate used to compose, open).</summary>
        void GateLeaves(in GateState g)
        {
            int li = g.Level - 1;
            float pierH = GatePierH(li), pierW = GatePierW(li);   // fb/defpass2: the gate towers' size (CityRenderer.Walls2.cs)
            float lh = pierH * (li == 0 ? .62f : .72f);
            float leaf = g.Half * g.R - pierW * .5f + .006f;   // each covers its half of the mouth, overlapping at the middle
            float inner = g.R - math.max(pierW, WallThick(li)) * .5f - .01f;   // clear of the piers as it slides behind them
            float slide = math.smoothstep(0f, 1f, g.Open);
            var gs = GateSteel * g.Memory;
            for (int e = -1; e <= 1; e += 2)
            {
                float pier = g.Mid + e * g.Half;
                float off = (pierW * .5f + leaf * .5f) / g.R;
                float a = math.lerp(pier - e * off, pier + e * off, slide);
                var along = g.Origin + Polar(a) * inner;
                if (OverWater(along)) continue;
                float gy = Ground(along.x, along.y) - .006f;
                float yaw = MapSpace.Yaw(a);
                gateLeaves.Add(InstanceData.TRS(MapSpace.W(new float3(along.x, gy + .008f, along.y)), yaw, new float3(leaf, .012f, .01f), new float4(gs, 0)));
                gateLeaves.Add(InstanceData.TRS(MapSpace.W(new float3(along.x, gy + lh - .012f, along.y)), yaw, new float3(leaf, .012f, .01f), new float4(gs, 0)));
                gateLeaves.Add(InstanceData.TRS(MapSpace.W(new float3(along.x, gy + lh * .5f, along.y)), yaw, new float3(leaf, .007f, .008f), new float4(gs * .9f, 0)));
                // fb/defpass2: a steel plate behind the bars and a hazard band across it, so a shut gate reads as shut
                if (Walls2)
                {
                    gateLeaves.Add(InstanceData.TRS(MapSpace.W(new float3(along.x, gy + .012f, along.y)), yaw, new float3(leaf * .98f, lh - .02f, .004f), new float4(gs * .62f, 0)));
                    gateLeaves.Add(InstanceData.TRS(MapSpace.W(new float3(along.x, gy + lh * .3f, along.y)), yaw, new float3(leaf * .99f, .014f, .012f), new float4(HazardYellow * g.Memory, .1f)));
                }
                int bars = math.max(4, (int)(leaf / .045f));
                var tan = Tan(a);
                for (int bar = 0; bar <= bars; bar++)
                {
                    float bx = ((float)bar / bars - .5f) * (leaf - .01f);
                    var bp = along + tan * bx;
                    bool stile = bar == 0 || bar == bars;
                    gateLeaves.Add(InstanceData.TRS(MapSpace.W(new float3(bp.x, gy + .008f, bp.y)), yaw,
                        new float3(stile ? .012f : .005f, lh - .008f, stile ? .01f : .006f), new float4(gs * (stile ? 1f : .85f), 0)));
                }
            }
        }

        void DrawGates(WrapImages images) => gateLeaves?.DrawImages(images);
        void DisposeGates() => gateLeaves?.Dispose();
    }
}
