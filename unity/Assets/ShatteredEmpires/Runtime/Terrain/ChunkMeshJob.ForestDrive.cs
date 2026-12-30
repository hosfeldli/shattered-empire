using SE.Core.World;
using Unity.Collections;
using Unity.Mathematics;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// fb/forestdrive (2026-12-29): the woods a heavy hull drove through.
    /// - Lanes: the server's worn hex edges (TerrainRenderer.Tracks, battlefield 'tk': six 2-bit levels per hex) cut a lane of
    ///   trees from the hex centre to each worn edge's midpoint, wider with the level (a felled lane, a track, a dirt road), and
    ///   at level 2 and up the grass along it is trodden away. A lane that wears away regrows (TerrainRenderer.SetTracks).
    /// - Fells: discs just ahead of each heavy hull near the view (GameBootstrap.ForestDrive, TerrainRenderer.Fell): the trees
    ///   inside go down for good (sticky TreeScars), toppling away from the hull.
    /// Trees a fresh lane or a fell takes are written to FallA / FallB, and the main thread stands a falling proxy for each
    /// (EffectsRenderer.FallTree). Off: -perf-off treefell (LaneTrees 0).
    /// </summary>
    public unsafe partial struct ChunkMeshJob
    {
        [ReadOnly] public NativeArray<ushort> Tracks;      // chunk-local worn-edge levels
        [ReadOnly] public NativeArray<byte> TrackFresh;    // chunk-local: 1 where a lane was just worn (its trees fall, not vanish)
        [ReadOnly] public NativeArray<float4> Fells;       // discs: map x, z, radius, fall angle (map radians, +x toward +z)
        public int FellCount, LaneTrees;
        public NativeArray<float4> FallA, FallB;           // out: x, y, z, fall angle; r, g, b, scale (negative: conifer)
        public NativeArray<int> FallCount;                 // out: [0] proxies written

        static float LaneHalf(int l) => l >= 3 ? .42f : l == 2 ? .32f : .24f;   // a felled lane: about a hull wide

        /// <summary>Is (x, z) in hex i on a worn lane of level minLevel or more (half width x widthScale)? side: the lane's normal toward the point.</summary>
        bool OnLane(int i, int local, float x, float z, float cx, float cz, float widthScale, int minLevel, out float2 side)
        {
            side = 0;
            int mask = Tracks.IsCreated ? Tracks[local] : 0;
            if (mask == 0) return false;
            var p = new float2(HexMath.DxWrap(cx, x, Period, WrapFlag != 0), z - cz);
            // a hex a track passes through (two worn edges, not side by side) is cut along the chord between the two edge
            // midpoints, as WornTracks draws it; two side by side round their corner (WornTracks.Corner); any other hex along
            // each worn edge from the centre
            int e1 = -1, e2 = -1, count = 0;
            for (int d = 0; d < 6; d++) if (((mask >> (d * 2)) & 3) != 0) { count++; if (e1 < 0) e1 = d; else e2 = d; }
            if (count == 2 && math.abs(e1 - e2) != 1 && math.abs(e1 - e2) != 5)
            {
                int l = math.min((mask >> (e1 * 2)) & 3, (mask >> (e2 * 2)) & 3);
                int n1 = Nb[i * 6 + e1], n2 = Nb[i * 6 + e2];
                if (l >= minLevel && n1 >= 0 && n2 >= 0)
                {
                    var m1 = new float2(HexMath.DxWrap(cx, HexMath.CenterX(n1, W), Period, WrapFlag != 0), HexMath.CenterZ(n1, W) - cz) * .5f;
                    var m2 = new float2(HexMath.DxWrap(cx, HexMath.CenterX(n2, W), Period, WrapFlag != 0), HexMath.CenterZ(n2, W) - cz) * .5f;
                    var ab = m2 - m1;
                    float k = math.saturate(math.dot(p - m1, ab) / math.max(1e-5f, math.dot(ab, ab)));
                    var off = p - (m1 + ab * k);
                    float half = LaneHalf(l) * widthScale;
                    if (math.dot(off, off) < half * half) { side = math.lengthsq(off) > 1e-6f ? math.normalize(off) : math.normalize(new float2(-ab.y, ab.x)); return true; }
                }
                return false;
            }
            float2 o = 0;
            if (count == 2 && Nb[i * 6 + e1] >= 0 && Nb[i * 6 + e2] >= 0)
            {
                int n1 = Nb[i * 6 + e1], n2 = Nb[i * 6 + e2];
                o = SE.Runtime.Battlefields.WornTracks.Corner(
                    new float2(HexMath.DxWrap(cx, HexMath.CenterX(n1, W), Period, WrapFlag != 0), HexMath.CenterZ(n1, W) - cz) * .5f,
                    new float2(HexMath.DxWrap(cx, HexMath.CenterX(n2, W), Period, WrapFlag != 0), HexMath.CenterZ(n2, W) - cz) * .5f);
            }
            for (int d = 0; d < 6; d++)
            {
                int l = (mask >> (d * 2)) & 3;
                if (l < minLevel || l == 0) continue;
                int n = Nb[i * 6 + d];
                if (n < 0) continue;
                var m = new float2(HexMath.DxWrap(cx, HexMath.CenterX(n, W), Period, WrapFlag != 0), HexMath.CenterZ(n, W) - cz) * .5f;
                var om = m - o;
                float k = math.saturate(math.dot(p - o, om) / math.max(1e-5f, math.dot(om, om)));
                var off = p - (o + om * k);
                float half = LaneHalf(l) * widthScale;
                if (math.dot(off, off) < half * half) { side = math.lengthsq(off) > 1e-6f ? math.normalize(off) : new float2(-om.y, om.x) / math.max(1e-5f, math.length(om)); return true; }
            }
            return false;
        }

        /// <summary>
        /// The tree at (x, z) in hex i: 0 stands; 1 is on a lane (gone while the lane lasts); 2 felled by a hull (gone for good).
        /// fall: whether it is drawn toppling (a fresh lane or a fell), angle its fall direction.
        /// </summary>
        int ForestCut(int i, int local, float x, float z, float cx, float cz, out bool fall, out float angle)
        {
            fall = false; angle = 0;
            if (LaneTrees == 0) return 0;
            for (int k = 0; k < FellCount; k++)
            {
                float4 f = Fells[k];
                float dx = HexMath.DxWrap(f.x, x, Period, WrapFlag != 0), dz = z - f.y;
                if (dx * dx + dz * dz >= f.z * f.z) continue;
                // pushed over ahead of the hull and outward: the heading, turned toward the side the tree stood on
                float hx = math.cos(f.w), hz = math.sin(f.w), sideSign = math.sign(hx * dz - hz * dx);
                angle = f.w + sideSign * (.35f + .4f * math.saturate(math.sqrt(dx * dx + dz * dz) / math.max(.01f, f.z)));
                fall = true;
                return 2;
            }
            if (!OnLane(i, local, x, z, cx, cz, 1f, 1, out var side)) return 0;   // only the trees in the lane itself
            fall = TrackFresh.IsCreated && TrackFresh[local] != 0;
            angle = math.atan2(side.y, side.x);
            return 1;
        }

        void EmitFall(float x, float y, float z, float angle, float scale, bool conifer, float4 color)
        {
            if (!FallCount.IsCreated) return;
            int n = FallCount[0];
            if (n >= FallA.Length) return;
            FallA[n] = new float4(x, y, z, angle);
            FallB[n] = new float4(color.xyz, conifer ? -scale : scale);
            FallCount[0] = n + 1;
        }
    }
}
