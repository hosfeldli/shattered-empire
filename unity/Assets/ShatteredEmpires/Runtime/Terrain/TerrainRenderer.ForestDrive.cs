using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Landscape
{
    /// <summary>The per-job arrays of fb/forestdrive (TerrainRenderer.Pending.ForestDrive).</summary>
    public sealed class ForestDriveArrays
    {
        public NativeArray<ushort> Tracks;
        public NativeArray<byte> Fresh;
        public NativeArray<float4> Fells, FallA;
        public NativeArray<InstanceData> FallInst;   // fb/treepass
        public NativeArray<int> FallCount, FallSpecies, BurntAt;
        public NativeArray<byte> WoodMem;
        public NativeArray<ulong> Crushed;
        public void Dispose() { Tracks.Dispose(); Fresh.Dispose(); Fells.Dispose(); FallA.Dispose(); FallInst.Dispose(); FallCount.Dispose(); FallSpecies.Dispose(); WoodMem.Dispose(); Crushed.Dispose(); BurntAt.Dispose(); }
    }

    /// <summary>
    /// fb/forestdrive (2026-12-29, user: "trees should fall over if they are directly in front of a large vehicle, this should
    /// create paths for infantry and other vehicles"): the woods' side of the heavy hulls (ChunkMeshJob.ForestDrive.cs).
    /// <see cref="SetTracks"/> takes the server's worn edges (battlefield 'tk') and rebuilds the chunks whose lanes changed; a
    /// newly worn lane's trees topple (once: TrackFresh), a lane that wore away regrows (its tiles' scars are cleared).
    /// <see cref="Fell"/> takes a disc just ahead of a hull: the trees in it fall for good. Fallen trees reach
    /// <see cref="OnFall"/> (the effects' falling proxies). Bounded: at most MaxFellsPerJob discs and MaxFallsPerJob proxies a chunk.
    /// </summary>
    public sealed unsafe partial class TerrainRenderer
    {
        const int MaxFellsPerJob = 64, MaxFallsPerJob = 96;
        /// <summary>Per tile, the six 2-bit worn-edge levels the server reports (0 none).</summary>
        public ushort[] Tracks = new ushort[0];
        byte[] trackFresh = new byte[0];
        bool tracksSeeded;
        int tracksEpoch = -1;
        readonly List<float4> fellDiscs = new List<float4>();
        readonly List<int> fellTiles = new List<int>();
        readonly List<float4> fellScratch = new List<float4>();
        /// <summary>A tree fell: the instance that stood there, its batch (0 broadleaf or birch, 1 conifer, 2 oak, 3 poplar), the map point at its foot, the fall angle from +x toward +z (past 100, less 100: a charred trunk that comes down in its own time).</summary>
        public System.Action<InstanceData, int, float3, float> OnFall;
        /// <summary>Diagnostics: lanes worn on the map (tiles), trees toppled so far.</summary>
        public int TrackTiles, TreesFelled;

        void EnsureTracks()
        {
            int n = world.Grid.N;
            if (Tracks.Length == n && tracksEpoch == world.Epoch) return;
            Tracks = new ushort[n]; trackFresh = new byte[n];
            crushed = new ulong[n]; woodMem = new byte[n]; burntAt = new int[n]; lateTiles.Clear(); woodSeeded = false; woodKept = 0;   // fb/treepass
            tracksSeeded = false; tracksEpoch = world.Epoch;
            fellDiscs.Clear(); fellTiles.Clear();
        }

        /// <summary>Apply the battlefield's worn-edge rows; rebuilds only the chunks whose tiles changed.</summary>
        public void SetTracks(TileValue[] rows)
        {
            if (!world.Ready) return;
            EnsureLayout();
            EnsureTracks();
            int n = Tracks.Length;
            if (trackNext == null || trackNext.Length != n) trackNext = new ushort[n];
            System.Array.Clear(trackNext, 0, n);
            if (rows != null) foreach (var r in rows) if (r.Tile >= 0 && r.Tile < n) trackNext[r.Tile] = (ushort)r.Value;
            int count = 0;
            for (int t = 0; t < n; t++)
            {
                ushort was = Tracks[t], now = trackNext[t];
                if (now != 0) count++;
                if (was == now) continue;
                Tracks[t] = now;
                // a lane gained (a level up on any edge): its trees topple as the chunk rebuilds (not on the first rows: a join)
                bool gained = false;
                for (int d = 0; d < 6; d++) if (((now >> (d * 2)) & 3) > ((was >> (d * 2)) & 3)) gained = true;
                if (gained && tracksSeeded) trackFresh[t] |= 1;
                // worn away: the lane grows back over, the trees a hull felled there too
                if (now == 0 && t < TreeScars.Length) TreeScars[t] = 0;
                if (now == 0) crushed[t] = 0;   // fb/treepass: and the bushes
                chunks[world.ChunkOf(t)].Dirty = true;
            }
            TrackTiles = count;
            tracksSeeded = true;
        }
        ushort[] trackNext;

        /// <summary>Fell the trees inside a disc (map x, z, radius) ahead of a hull heading at map angle `angle` (from +x toward +z).</summary>
        public void Fell(float x, float z, float radius, float angle)
        {
            if (!world.Ready || SE.Runtime.PerfFlags.OffTreeFell) return;
            EnsureLayout();
            EnsureTracks();
            int t = world.Grid.TileAt(x, z);
            if (t < 0 || t >= world.Grid.N) return;
            if (fellDiscs.Count > 4096) { fellDiscs.RemoveRange(0, 1024); fellTiles.RemoveRange(0, 1024); }
            // a disc can reach into the hexes beside its own: listed under each, so every chunk it touches sees it
            for (int k = -1; k < 6; k++)
            {
                int h = k < 0 ? t : world.Grid.Neighbor(t, k);
                if (h < 0) continue;
                if (k >= 0)
                {
                    float dx = world.Grid.DxWrap(x, world.Grid.CenterX(h)), dz = world.Grid.CenterZ(h) - z;
                    if (dx * dx + dz * dz > (1f + radius) * (1f + radius)) continue;
                }
                fellDiscs.Add(new float4(x, z, radius, angle)); fellTiles.Add(h);
                chunks[world.ChunkOf(h)].Dirty = true;
            }
        }

        // ---------------------------------------------------------------- fb/treepass (2026-12-30): burnt woods, crushed bushes, falling trees
        // woodMem: bit 0 the hex is (or was, before the fire that took it) a wood, bit 1 a dense one, bit 2 it burnt at the last snapshot
        byte[] woodMem = new byte[0];
        ulong[] crushed = new ulong[0];
        int[] burntAt = new int[0];   // when a hex burnt out (Time.time, whole seconds; 0 unset, -1000 before this client looked)
        bool woodSeeded;
        int woodKept;

        // the hexes burnt out under a minute ago: what the front had not reached in them burns now (LateTrees)
        readonly List<int> lateTiles = new List<int>();
        int lateCursor;
        void BurnsOut(int t) { burntAt[t] = math.max(1, (int)Time.time); lateTiles.Add(t); }

        /// <summary>The trees of a few hexes (the next in turn, at most four a call) that burnt out under a minute ago within reach of map (x, z): dst as
        /// <see cref="TreeCrowns(float, float, float, float4[])"/>, born the second each one catches (Time.time).</summary>
        public int LateTrees(float x, float z, float reach, float4[] dst, float[] born)
        {
            int n = 0;
            for (int k = lateTiles.Count, hexes = 0; k > 0 && hexes < 4 && n < dst.Length; k--)
            {
                if (lateTiles.Count == 0) break;
                int q = lateCursor++ % lateTiles.Count, t = lateTiles[q];
                if (t >= burntAt.Length || burntAt[t] <= 0 || Time.time - burntAt[t] > 60f) { lateTiles[q] = lateTiles[lateTiles.Count - 1]; lateTiles.RemoveAt(lateTiles.Count - 1); continue; }
                float cx = world.Grid.CenterX(t), cz = world.Grid.CenterZ(t), dx = world.Grid.DxWrap(x, cx), dz = cz - z;
                if (dx * dx + dz * dz > reach * reach) continue;
                n = TreeCrowns(cx, cz, 1.05f, dst, n, born, t);
                hexes++;
            }
            return n;
        }

        /// <summary>Diagnostics (captures): every standing tree (kind 0-3, its batch) and bush (4) within r of map (x, z): map x, z, height scale and instance alpha.</summary>
        public int Plants(float x, float z, float r, List<(int kind, float x, float z, float tall, float alpha)> into)
        {
            into.Clear();
            var g = world.Grid;
            foreach (var ch in chunks)
            {
                if (ch == null || !ch.HasMesh) continue;
                for (int kind = 0; kind < 5; kind++)
                {
                    var b = kind == 0 ? ch.TreesA : kind == 1 ? ch.TreesB : kind == 2 ? ch.TreesC : kind == 3 ? ch.TreesD : ch.Understory;
                    for (int i = 0; b != null && i < b.Count; i++)
                    {
                        var d = b.Data[i];
                        float dx = g.DxWrap(x, d.Row0.w), dz = -d.Row2.w - z;
                        if (dx * dx + dz * dz <= r * r) into.Add((kind, d.Row0.w, -d.Row2.w, d.Row1.y, d.Color.w));
                    }
                }
            }
            return into.Count;
        }

        /// <summary>The hex is no forest any more on the map but its trees still stand, charred (the job keeps drawing them).</summary>
        bool WoodBurnt(int t)
        {
            if ((woodMem[t] & 1) == 0) return false;
            int g = Growth[t];
            return (g & 3) == 1 || (g & 3) == 2 || g == 0 && world.Terrain[t] != 4;
        }
        /// <summary>A wood that burnt down this moment: its forest is gone from the map, its burnt-ground row not here yet.</summary>
        bool JustBurnt(int t) => t < woodMem.Length && (woodMem[t] & 5) == 5 && world.Terrain[t] != 4;
        /// <summary>A hex of charred trees still standing (GameBootstrap.ForestDrive: a hull fells them as it does green ones).</summary>
        public bool BurntStanding(int t) => t >= 0 && t < Growth.Length && t < woodMem.Length && (woodMem[t] & 1) != 0 && (Growth[t] == 5 || Growth[t] == 6);

        /// <summary>Note which hexes are woods before a fire takes them (from SetGrowth: growthNext is the new state, Growth the old).</summary>
        void RememberWoods(TileValue[] burning)
        {
            EnsureTracks();
            int n = woodMem.Length;
            if (growthNext == null || growthNext.Length != n) return;
            for (int t = 0; t < n; t++)
            {
                int stage = growthNext[t] & 3, m = woodMem[t];
                if (stage == 0) { if (Growth[t] != 0) burntAt[t] = 0; }
                else if (burntAt[t] == 0) { if (woodSeeded && stage == 1) BurnsOut(t); else burntAt[t] = -1000; }
                if (world.Terrain[t] == 4) m = 1 | (t < world.Dense.Length && world.Dense[t] != 0 ? 2 : stage == 0 ? 0 : m & 2);
                else if (stage == 0 && (m & 1) != 0)
                {
                    // cleared, not burnt (or the ground has recovered); a hex that burnt at the last snapshot keeps its trees one more
                    if ((m & 4) != 0) m &= ~4; else { m = 0; chunks[world.ChunkOf(t)].Dirty = true; }
                }
                else if (stage != 0 && !woodSeeded && (growthNext[t] & 4) != 0) m |= 1;   // joined after the fire: taken for a wood
                woodMem[t] = (byte)m;
            }
            if (burning != null) foreach (var b in burning) if (b.Tile >= 0 && b.Tile < n && (woodMem[b.Tile] & 1) != 0) woodMem[b.Tile] |= 4;
            woodSeeded = true;
            woodKept = 0;
            for (int t = 0; t < n; t++) if ((woodMem[t] & 1) != 0 && world.Terrain[t] != 4) woodKept++;
        }

        /// <summary>
        /// A heavy hull at map (x, z) drives over what grows there: the bushes within r are pressed flat for good, at once in the
        /// built batches and in every rebuild after (the crushed cells). Cheap when nothing new is under it.
        /// </summary>
        public void CrushShrubs(float x, float z, float r)
        {
            if (!world.Ready || !FoliageSprays.On || PerfFlags.OffTreeFell) return;
            EnsureLayout();
            EnsureTracks();
            var g = world.Grid;
            int t = g.TileAt(x, z);
            if (t < 0 || t >= g.N) return;
            bool fresh = false;
            float reach = r + .09f;   // a cell counts by its centre
            for (int k = -1; k < 6; k++)
            {
                int h = k < 0 ? t : g.Neighbor(t, k);
                if (h < 0) continue;
                float dx = g.DxWrap(g.CenterX(h), x), dz = z - g.CenterZ(h);
                if (math.abs(dx) > 1f + reach || math.abs(dz) > 1f + reach) continue;
                ulong bits = 0;
                for (int c = 0; c < 64; c++)
                {
                    float ex = ((c & 7) + .5f) * .25f - 1f - dx, ez = ((c >> 3) + .5f) * .25f - 1f - dz;
                    if (ex * ex + ez * ez < reach * reach) bits |= 1ul << c;
                }
                if ((crushed[h] | bits) != crushed[h]) { crushed[h] |= bits; fresh = true; }
            }
            if (!fresh) return;
            foreach (var ch in chunks)
            {
                var b = ch?.Understory;
                if (b == null || b.Count == 0 || !ch.HasMesh) continue;
                float cdx = math.abs(g.DxWrap(x, ch.Bounds.center.x)) - ch.Bounds.extents.x, cdz = math.abs(-z - ch.Bounds.center.z) - ch.Bounds.extents.z;
                if (cdx > r || cdz > r) continue;
                var data = b.Data;
                bool any = false;
                for (int i = 0; i < b.Count; i++)
                {
                    var d = data[i];
                    float dx = g.DxWrap(x, d.Row0.w), dz = -d.Row2.w - z;
                    if (dx * dx + dz * dz > r * r || !ChunkMeshJob.Flatten(ref d)) continue;
                    data[i] = d; any = true;
                }
                if (any) b.MarkDirty();
            }
        }

        /// <summary>The models of a tree batch (0 broadleaf, or birch on a boreal map, 1 conifer, 2 oak, 3 poplar), for the falling trees.</summary>
        public void TreeModel(int species, out Mesh hi, out Mesh lo)
        {
            SpeciesMask();
            bool north = Look == BiomeLook.Boreal && birch != null;
            hi = species == 1 ? MeshKit.Conifer : species == 2 && oak != null ? oak : species == 3 && poplar != null ? poplar : north ? birch : MeshKit.Deciduous;
            lo = species == 1 ? MeshKit.ConiferLo : species == 2 && oak != null ? oakLo : species == 3 && poplar != null ? poplarLo : north ? birchLo : MeshKit.DeciduousLo;
        }

        /// <summary>Diagnostics (captures): the bush nearest map (x, z), within 25, with the most bushes round it (.6) and no tree close by; the count, 0 when there is none.</summary>
        public int BushNear(float x, float z, out InstanceData found)
        {
            found = default;
            float best = 0f; int most = 0;
            foreach (var ch in chunks)
            {
                var b = ch?.Understory;
                if (b == null || !ch.HasMesh) continue;
                for (int i = 0; i < b.Count; i++)
                {
                    var d = b.Data[i];
                    float dx = world.Grid.DxWrap(x, d.Row0.w), dz = -d.Row2.w - z, away = math.sqrt(dx * dx + dz * dz);
                    if (away > 25f) continue;
                    int c = 0;
                    for (int k = 0; k < b.Count; k++) { float ex = b.Data[k].Row0.w - d.Row0.w, ez = b.Data[k].Row2.w - d.Row2.w; if (ex * ex + ez * ez < .36f) c++; }
                    float score = c - away * .05f;
                    if (score <= best) continue;
                    bool clear = true;
                    foreach (var o in new[] { ch.TreesA, ch.TreesB, ch.TreesC, ch.TreesD })
                        for (int k = 0; o != null && clear && k < o.Count; k++) { float ex = o.Data[k].Row0.w - d.Row0.w, ez = o.Data[k].Row2.w - d.Row2.w; if (ex * ex + ez * ez < .2f) clear = false; }
                    if (!clear) continue;
                    best = score; most = c; found = d;
                }
            }
            return most;
        }

        /// <summary>Diagnostics (captures): the standing tree of a batch nearest map (x, z) with at least `near` trees of any kind within 1.2 of it and
        /// taller than `tall`; -1 distance when there is none. bushes: count the bushes round it too.</summary>
        public float TreeNear(int species, float x, float z, float tall, int near, out InstanceData found)
        {
            found = default;
            float best = float.MaxValue;
            var g = world.Grid;
            foreach (var ch in chunks)
            {
                var b = ch == null || !ch.HasMesh ? null : species == 0 ? ch.TreesA : species == 1 ? ch.TreesB : species == 2 ? ch.TreesC : ch.TreesD;
                if (b == null) continue;
                for (int i = 0; i < b.Count; i++)
                {
                    var d = b.Data[i];
                    float dx = g.DxWrap(x, d.Row0.w), dz = -d.Row2.w - z, dd = dx * dx + dz * dz;
                    if (dd >= best || d.Row1.y < tall || math.abs(d.Color.w) > 50f) continue;
                    int c = 0;
                    foreach (var o in new[] { ch.TreesA, ch.TreesB, ch.TreesC, ch.TreesD })
                        for (int k = 0; o != null && k < o.Count; k++) { float ex = o.Data[k].Row0.w - d.Row0.w, ez = o.Data[k].Row2.w - d.Row2.w; if (ex * ex + ez * ez < 1.44f) c++; }
                    if (c < near) continue;
                    best = dd; found = d;
                }
            }
            return best < float.MaxValue ? math.sqrt(best) : -1f;
        }

        void ForestDriveSchedule(Pending p, ref ChunkMeshJob job, int cx, int cy, int cs)
        {
            EnsureTracks();
            var a = new ForestDriveArrays
            {
                Tracks = new NativeArray<ushort>(cs * cs, Allocator.Persistent),
                Fresh = new NativeArray<byte>(cs * cs, Allocator.Persistent),
                FallA = new NativeArray<float4>(MaxFallsPerJob, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                FallInst = new NativeArray<InstanceData>(MaxFallsPerJob, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                FallSpecies = new NativeArray<int>(MaxFallsPerJob, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                FallCount = new NativeArray<int>(1, Allocator.Persistent),
                // fb/treepass: the woods a fire took (a copy of the whole map, a few KB, only while there are any), the crushed cells
                WoodMem = woodKept > 0 ? new NativeArray<byte>(woodMem, Allocator.Persistent) : new NativeArray<byte>(1, Allocator.Persistent),
                Crushed = new NativeArray<ulong>(cs * cs, Allocator.Persistent),
                BurntAt = new NativeArray<int>(cs * cs, Allocator.Persistent),
            };
            if (woodKept > 0) for (int t = 0; t < woodMem.Length; t++) if (!WoodBurnt(t)) a.WoodMem[t] = 0;
            for (int lr = 0; lr < cs; lr++)
                for (int lq = 0; lq < cs; lq++)
                {
                    int q = cx * cs + lq, r = cy * cs + lr;
                    if (q >= world.Grid.W || r >= world.Grid.H) continue;
                    int t = r * world.Grid.W + q;
                    if (t >= Tracks.Length) continue;
                    a.Tracks[lr * cs + lq] = Tracks[t];
                    a.Fresh[lr * cs + lq] = trackFresh[t];
                    trackFresh[t] = 0;   // a lane topples once
                    a.Crushed[lr * cs + lq] = crushed[t];
                    if (burntAt[t] == 0 && Growth[t] == 0 && JustBurnt(t)) BurnsOut(t);
                    a.BurntAt[lr * cs + lq] = burntAt[t];
                }
            // this chunk's fell discs move into the job (each disc is listed once per hex it reaches)
            var mine = fellScratch; mine.Clear();
            for (int k = fellTiles.Count - 1; k >= 0; k--)
            {
                int t = fellTiles[k];
                if (world.ChunkOf(t) != p.Chunk) continue;
                if (mine.Count < MaxFellsPerJob && !mine.Contains(fellDiscs[k])) mine.Add(fellDiscs[k]);
                fellTiles.RemoveAt(k); fellDiscs.RemoveAt(k);
            }
            a.Fells = new NativeArray<float4>(System.Math.Max(1, mine.Count), Allocator.Persistent);
            for (int k = 0; k < mine.Count; k++) a.Fells[k] = mine[k];
            p.ForestDrive = a;
            job.Tracks = a.Tracks; job.TrackFresh = a.Fresh; job.Fells = a.Fells; job.FellCount = mine.Count;
            job.FallA = a.FallA; job.FallInst = a.FallInst; job.FallSpecies = a.FallSpecies; job.FallCount = a.FallCount;
            job.WoodMem = a.WoodMem; job.Crushed = a.Crushed; job.BurntAt = a.BurntAt;
            job.LaneTrees = SE.Runtime.PerfFlags.OffTreeFell ? 0 : 1;
        }

        void ForestDriveFinish(Pending p)
        {
            var a = p.ForestDrive;
            if (a == null) return;
            if (epoch == world.Epoch && OnFall != null)
            {
                int n = math.min(a.FallCount[0], a.FallA.Length);
                for (int k = 0; k < n; k++)
                {
                    float4 fa = a.FallA[k];
                    OnFall(a.FallInst[k], a.FallSpecies[k], fa.xyz, fa.w);
                }
                TreesFelled += n;
            }
            a.Dispose();
            p.ForestDrive = null;
        }
    }
}
