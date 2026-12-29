using System.Collections.Generic;
using SE.Core.Protocol;
using Unity.Collections;
using Unity.Mathematics;

namespace SE.Runtime.Landscape
{
    /// <summary>The per-job arrays of fb/forestdrive (TerrainRenderer.Pending.ForestDrive).</summary>
    public sealed class ForestDriveArrays
    {
        public NativeArray<ushort> Tracks;
        public NativeArray<byte> Fresh;
        public NativeArray<float4> Fells, FallA, FallB;
        public NativeArray<int> FallCount;
        public void Dispose() { Tracks.Dispose(); Fresh.Dispose(); Fells.Dispose(); FallA.Dispose(); FallB.Dispose(); FallCount.Dispose(); }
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
        /// <summary>A tree fell (map point at its foot, fall angle from +x toward +z, scale, conifer, colour).</summary>
        public System.Action<float3, float, float, bool, float4> OnFall;
        /// <summary>Diagnostics: lanes worn on the map (tiles), trees toppled so far.</summary>
        public int TrackTiles, TreesFelled;

        void EnsureTracks()
        {
            int n = world.Grid.N;
            if (Tracks.Length == n && tracksEpoch == world.Epoch) return;
            Tracks = new ushort[n]; trackFresh = new byte[n];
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
                if (gained && tracksSeeded) trackFresh[t] = 1;
                // worn away: the lane grows back over, the trees a hull felled there too
                if (now == 0 && t < TreeScars.Length) TreeScars[t] = 0;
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

        void ForestDriveSchedule(Pending p, ref ChunkMeshJob job, int cx, int cy, int cs)
        {
            EnsureTracks();
            var a = new ForestDriveArrays
            {
                Tracks = new NativeArray<ushort>(cs * cs, Allocator.Persistent),
                Fresh = new NativeArray<byte>(cs * cs, Allocator.Persistent),
                FallA = new NativeArray<float4>(MaxFallsPerJob, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                FallB = new NativeArray<float4>(MaxFallsPerJob, Allocator.Persistent, NativeArrayOptions.UninitializedMemory),
                FallCount = new NativeArray<int>(1, Allocator.Persistent),
            };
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
            job.FallA = a.FallA; job.FallB = a.FallB; job.FallCount = a.FallCount;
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
                    float4 fa = a.FallA[k], fb = a.FallB[k];
                    OnFall(fa.xyz, fa.w, math.abs(fb.w), fb.w < 0, new float4(fb.xyz, 0));
                }
                TreesFelled += n;
            }
            a.Dispose();
            p.ForestDrive = null;
        }
    }
}
