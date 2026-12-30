using System.Collections.Generic;
using SE.Core.World;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook checkpoint 2b (2026-12-30; the user: "the fire ... jolts between hexes and clearly is just the outline of the
    /// hex"): the wildfire's ARRIVAL FIELD on the client. The server spreads a fire a hex at a time; the client draws it as one
    /// front creeping continuously over a fine raster (<see cref="Cell"/> = 1/8 unit, 1.5 m), kept sparse in 32 x 32 chunks
    /// where fire has been:
    ///   * a cell the front has passed keeps the game time it burnt; a cell just ahead carries a SCHEDULE (an eikonal arrival
    ///     from its burnt neighbours at a static, world-anchored speed: two scales of noise for fingers and bays, a few islands
    ///     that never burn, faster downwind) and a CLOCK running at the cell's RATE, and burns when its clock passes its schedule.
    ///     The field f (schedule - clock ahead, burn time - now behind, in seconds) is continuous in time and space: its zero
    ///     contour is the front, which never jumps and never retreats;
    ///   * the rate holds the front back where the server has not lit the hex ahead (slowing to a crawl where a smooth blend of
    ///     the hexes' lit states, noise-warped, falls below a noisy level, so it waits, alive, on a ragged curve inside the lit
    ///     ground, never along a hex side or round its corner), and hurries it through a hex lit long ago, so it arrives at about
    ///     the moment the next hex ignites; its pace is a little under wildfire.js's (~30 s a hex in a calm, ~20 s downwind in a
    ///     moderate wind, ~12 s in a gale), so it seldom waits;
    ///   * a hex lit with no front near it (a new fire) starts a lobe of zero size at a jittered point in it; one already burning
    ///     when the client first sees it (joining mid-fire) gets plausible past times instead (no burst of animation);
    ///   * each front cell carries a heat: the blaze of the hex burning behind it, lower while the front waits, dying over a few
    ///     seconds where there is nothing left to burn (no trees ahead, the hex burnt out, rain).
    /// The game clock drives it (it pauses and runs at 2x with the game). EffectsRenderer.FireFront.cs draws from it: the
    /// view's window to the GPU (the ground's edge, char and ash, the burnt grass), the strips along its contour, the crowns.
    /// </summary>
    public sealed class FireField
    {
        public const float Cell = .125f, FMax = 8f;
        const int CS = 32, CS2 = CS * CS;
        /// <summary>The front's base speed (map units a second; hex centres are 1.73 apart).</summary>
        public static float V0 = .058f;
        const float HoldRate = .03f;
        const byte None = 0, Ahead = 1, Burnt = 2, Never = 3;

        sealed class Chunk
        {
            public readonly float[] Sched = new float[CS2], Clock = new float[CS2], Burn = new float[CS2], Rate = new float[CS2], Heat = new float[CS2], HeatT = new float[CS2];
            public readonly byte[] St = new byte[CS2];
            // a front cell's warped point and hold level: fixed by where it lies, so worked out once (their noise was most of
            // the march's cost)
            public readonly float[] Wx = new float[CS2], Wz = new float[CS2], Lo = new float[CS2];
            public readonly bool[] Fixed = new bool[CS2];
        }

        readonly Dictionary<int, Chunk> chunks = new Dictionary<int, Chunk>(64);
        readonly List<int> front = new List<int>(4096);
        readonly List<int> burningNow = new List<int>(256);
        HexGrid grid;
        int nx, nz, ncx;
        float hx, hz, x0, z0;
        bool wrap, seen;
        float[] litAt = new float[0], blaze = new float[0], fuelAt = new float[0];
        byte[] fuel = new byte[0];   // 0 not known, 1 no trees, 2 trees
        float lastTick;
        Chunk lastChunk; int lastKey = -1;

        /// <summary>The wind in map xz (its length the strength, ~0..1): the front runs faster downwind.</summary>
        public float2 Wind;
        /// <summary>Has the hex standing trees (the front waits alive for it to catch; with none it dies down)?</summary>
        public System.Func<int, bool> HexTrees;
        public bool Any => chunks.Count > 0;
        public HexGrid Grid => grid;
        public float CellX => hx;
        public float CellZ => hz;
        public float OriginX => x0;
        public float OriginZ => z0;
        public int Columns => nx;
        public bool Wraps => wrap;
        public int FrontCells => front.Count;
        public int Chunks => chunks.Count;

        public void Reset(HexGrid g)
        {
            grid = g;
            chunks.Clear(); front.Clear(); burningNow.Clear();
            lastChunk = null; lastKey = -1; seen = false;
            if (g == null) return;
            wrap = g.Wrap;
            if (wrap) { nx = math.max(8, (int)math.round(g.Period / Cell)); hx = g.Period / nx; x0 = 0f; }
            else { hx = Cell; x0 = -2f; nx = (int)math.ceil((g.W * HexMath.Sqrt3 + 4f) / hx); }
            hz = Cell; z0 = -2f; nz = (int)math.ceil((g.H * 1.5f + 4f) / hz);
            ncx = (nx + CS - 1) / CS;
            litAt = new float[g.N]; for (int i = 0; i < litAt.Length; i++) litAt[i] = -1f;
            blaze = new float[g.N]; fuel = new byte[g.N]; fuelAt = new float[g.N];
        }

        // ---- cells ----
        int WrapI(int i) => wrap ? ((i % nx) + nx) % nx : i;

        Chunk Get(int i, int j, bool make)
        {
            if (j < 0 || j >= nz || i < 0 || i >= nx) return null;
            int key = (j / CS) * ncx + i / CS;
            if (key == lastKey) return lastChunk;
            if (!chunks.TryGetValue(key, out var c))
            {
                if (!make) return null;
                c = new Chunk(); chunks[key] = c;
            }
            lastKey = key; lastChunk = c;
            return c;
        }

        static int K(int i, int j) => (j % CS) * CS + (i % CS);
        float CX(int i) => x0 + (i + .5f) * hx;
        float CZ(int j) => z0 + (j + .5f) * hz;

        float FOf(Chunk c, int k, float t)
        {
            switch (c.St[k])
            {
                case Burnt: return c.Burn[k] - t;
                case Ahead: return math.min(c.Sched[k] - (c.Clock[k] + c.Rate[k] * math.max(0f, t - lastTick)), FMax);
                default: return FMax;
            }
        }

        /// <summary>f at cell (i, j) (i any image): seconds until the front arrives (FMax where it is not on its way),
        /// minus the seconds since it passed.</summary>
        public float FAt(int i, int j, float t)
        {
            i = WrapI(i);
            var c = Get(i, j, false);
            return c == null ? FMax : FOf(c, K(i, j), t);
        }

        float HeatAt(int i, int j, float t)
        {
            i = WrapI(i);
            var c = Get(i, j, false);
            return c == null ? 0f : HeatOf(c, K(i, j), t);
        }

        /// <summary>A cell's heat: a front cell's own; a burnt cell's what the front beside it last gave it, fading over ~3 s once
        /// no front is beside it (a burnt-out seam or the rim of an island has no flames).</summary>
        static float HeatOf(Chunk c, int k, float t) => c.St[k] == Burnt ? c.Heat[k] * math.saturate(1f - (t - c.HeatT[k] - .5f) / 3f) : c.Heat[k];

        /// <summary>The field at a map point, bilinear over the four cells round it: f, its gradient (per map unit, pointing
        /// toward the ground still to burn), the front's heat there; false if no corner has been reached or scheduled.</summary>
        public bool Sample(float x, float z, float t, out float f, out float2 grad, out float heat, out bool straddles)
        {
            float u = (x - x0) / hx - .5f, v = (z - z0) / hz - .5f;
            int i = (int)math.floor(u), j = (int)math.floor(v);
            float fu = u - i, fv = v - j;
            float f00 = FAt(i, j, t), f10 = FAt(i + 1, j, t), f01 = FAt(i, j + 1, t), f11 = FAt(i + 1, j + 1, t);
            f = math.lerp(math.lerp(f00, f10, fu), math.lerp(f01, f11, fu), fv);
            grad = new float2(math.lerp(f10 - f00, f11 - f01, fv) / hx, math.lerp(f01 - f00, f11 - f10, fu) / hz);
            heat = math.lerp(math.lerp(HeatAt(i, j, t), HeatAt(i + 1, j, t), fu), math.lerp(HeatAt(i, j + 1, t), HeatAt(i + 1, j + 1, t), fu), fv);
            float lo = math.min(math.min(f00, f10), math.min(f01, f11)), hi = math.max(math.max(f00, f10), math.max(f01, f11));
            straddles = lo < 0f && hi > 0f;
            return lo < FMax;
        }

        // ---- speed and rate ----
        /// <summary>The front's own speed at a point running in direction dir (map units a second; 0 on an island).</summary>
        float Speed(float x, float z, float2 dir)
        {
            var p = new float2(x, z);
            float n1 = noise.snoise(p * .35f + 17.3f), n2 = noise.snoise(p * 1.15f - 4.7f), n3 = noise.snoise(p * 3.1f + 9.1f);
            if (n1 * .55f + n2 * .45f < -.56f) return 0f;   // an island the fire passes round
            float m = math.exp(.42f * n1 + .3f * n2 + .14f * n3);
            float ws = math.min(1f, math.length(Wind));
            float along = ws > 1e-3f ? math.dot(dir, Wind) / math.max(math.length(Wind), 1e-4f) : 0f;
            return V0 * m * math.max(.35f, 1f + 1.5f * ws * along);   // as wildfire.js: x (1 + wind * strength * cos), floored
        }

        float LitK(int tile, float t) => tile < 0 || litAt[tile] < 0f ? 0f : math.smoothstep(0f, 1.5f, t - litAt[tile]);

        /// <summary>The warp of the hexes' edges where the front waits for the server (map units): strong, at three scales, so a
        /// waiting front meanders across a hex side, fingers into the next hex in places and stops short in others; never a
        /// straight side or a 60-degree corner.</summary>
        static float2 Warp(float x, float z)
        {
            var p = new float2(x, z);
            return new float2(noise.snoise(p * .55f + 3.1f), noise.snoise(p * .55f - 7.7f)) * .48f
                 + new float2(noise.snoise(p * 1.4f + 1.3f), noise.snoise(p * 1.4f + 5.9f)) * .24f
                 + new float2(noise.snoise(p * 3.3f - 2.6f), noise.snoise(p * 3.3f + 8.4f)) * .09f;
        }
        /// <summary>How lit the ground round a (warped) point is, 0..1: the hexes' lit states blended over the point's hex and the
        /// six round it with a compact kernel (1 - d^2/4)^3, which reaches 2 units, so those seven are every hex that touches
        /// any point of the hex and the blend is continuous across hex edges. It is .5 on an edge between a lit and an unlit hex,
        /// 1/3 and 2/3 at the corners, ~.9 in the middle of a lone lit hex: its level lines are smooth curves, never a hex's
        /// straight side or its corner (which a warp of the hexes' own edges keeps, only bent).</summary>
        float SmoothLit(int tile, float xw, float zw, float t)
        {
            float sw = 0f, sl = 0f;
            for (int d = -1; d < 6; d++)
            {
                int h = d < 0 ? tile : grid.Neighbor(tile, d);
                if (h < 0) continue;
                float dx = grid.DxWrap(grid.CenterX(h), xw), dz = zw - grid.CenterZ(h);
                float q = 1f - (dx * dx + dz * dz) * .25f;
                if (q <= 0f) continue;
                float k = q * q * q;
                sw += k; sl += k * LitK(h, t);
            }
            return sw > 0f ? sl / sw : 0f;
        }

        /// <summary>The level of <see cref="SmoothLit"/> the front waits at, varied along the line by noise at two scales
        /// (.4-.66, about .35 unit of play, bumps every half unit or so), so it stops well short of an unlit hex in places and
        /// reaches its edge in others, and a long hex side never shows as a straight run.</summary>
        static float HoldLevel(float x, float z)
        {
            var p = new float2(x, z);
            return .4f + .15f * (noise.snoise(p * .8f + 4.4f) * .5f + .5f) + .11f * (noise.snoise(p * 2.3f - 1.9f) * .5f + .5f);
        }

        /// <summary>The clock's rate at a point: 1 in lit ground, slowing to a crawl where the smooth lit level falls below the
        /// noisy hold level (over ~.2 unit), so a waiting front is a smooth, ragged curve inside the lit ground, never a hex side
        /// or corner; up to 2.6 in a hex lit long ago that the front has not crossed yet. tile: the warped point's hex; lit how
        /// lit it is; heatHex the hex whose blaze feeds the front there; ahead the hex the front waits for. xw, zw: the cell's
        /// warped point, lo its hold level (fixed per cell, Chunk.Wx/Wz/Lo).</summary>
        float Rate(float xw, float zw, float lo, float t, out int tile, out float lit, out int heatHex, out int ahead)
        {
            tile = grid.TileAt(xw, zw);
            heatHex = tile; lit = 0f; ahead = -1;
            if (tile < 0) return HoldRate;
            float dx = grid.DxWrap(grid.CenterX(tile), xw), dz = zw - grid.CenterZ(tile);
            lit = LitK(tile, t);
            float toUnlit = 2f, best = -1f;
            int unlitNb = -1;
            for (int d = 0; d < 6; d++)
            {
                float e = .8660254f - (dx * HexMath.DirX[d] + dz * HexMath.DirZ[d]);   // to that side's edge
                int nb = grid.Neighbor(tile, d);
                float ln = nb >= 0 ? LitK(nb, t) : 0f;
                if (ln > .5f) { if (lit < .5f && blaze[nb] > best) { best = blaze[nb]; heatHex = nb; } }
                else if (e < toUnlit) { toUnlit = e; unlitNb = nb; }
            }
            float r = HoldRate + (1f - HoldRate) * math.smoothstep(lo, lo + .2f, SmoothLit(tile, xw, zw, t));
            ahead = lit < .5f ? tile : unlitNb;   // the hex the front waits for
            if (lit > 0f) r *= 1f + 1.6f * lit * math.smoothstep(6f, 22f, t - litAt[tile]);
            return r;
        }

        bool Trees(int tile, float t)
        {
            if (tile < 0) return false;
            if (fuel[tile] == 0 || t - fuelAt[tile] > 5f || t < fuelAt[tile]) { fuel[tile] = (byte)(HexTrees == null || HexTrees(tile) ? 2 : 1); fuelAt[tile] = t; }
            return fuel[tile] == 2;
        }

        // ---- the hexes the server burns ----
        /// <summary>The server's burning hexes (tile, blaze 0..1) and each hex's ash (GroundField.AshAt), when they change:
        /// a newly lit hex with no front near it starts a fire; at the first sight a fire already under way gets its past.</summary>
        public void Observe(IReadOnlyList<int> tiles, IReadOnlyList<float> levels, int count, System.Func<int, float> ash, float t)
        {
            if (grid == null) return;
            foreach (int b in burningNow) blaze[b] = 0f;
            burningNow.Clear();
            bool first = !seen;
            seen = true;
            for (int q = 0; q < count; q++)
            {
                int tile = tiles[q];
                if (tile < 0 || tile >= blaze.Length) continue;
                blaze[tile] = levels[q];
                burningNow.Add(tile);
            }
            if (first)
            {
                // a fire under way when the client first sees it: its hexes at full blaze and its ash have burnt a while
                pre.Clear();
                for (int tile = 0; tile < grid.N; tile++)
                {
                    bool old = blaze[tile] >= .5f || (ash != null && ash(tile) >= .5f);
                    if (old) { litAt[tile] = t - 60f; pre.Add(tile); }
                }
                if (pre.Count > 0) Preexisting(t);
            }
            foreach (int tile in burningNow)
            {
                if (litAt[tile] >= 0f) continue;
                litAt[tile] = t;
                if (!FrontNear(tile)) SeedIn(tile, t);
            }
        }

        readonly List<int> pre = new List<int>(64);
        int[] depth = new int[0];

        /// <summary>Is the front (burnt or scheduled cells) inside the hex or within .3 of its edge?</summary>
        bool FrontNear(int tile)
        {
            float cx = grid.CenterX(tile), cz = grid.CenterZ(tile);
            int i0 = (int)math.floor((cx - 1.2f - x0) / hx), i1 = (int)math.floor((cx + 1.2f - x0) / hx);
            int j0 = (int)math.floor((cz - 1.3f - z0) / hz), j1 = (int)math.floor((cz + 1.3f - z0) / hz);
            for (int j = j0; j <= j1; j++)
                for (int i = i0; i <= i1; i++)
                {
                    int iw = WrapI(i);
                    var c = Get(iw, j, false);
                    if (c == null) { if (iw >= 0 && iw < nx) i += CS - 1 - (iw % CS); continue; }   // the rest of this chunk's row is empty too
                    if (c.St[K(iw, j)] == None) continue;
                    if (HexNorm(CX(i) - cx, CZ(j) - cz) < 1.17f) return true;
                }
            return false;
        }

        static float HexNorm(float dx, float dz)
        {
            float m = 0f;
            for (int d = 0; d < 3; d++) m = math.max(m, math.abs(dx * HexMath.DirX[d] + dz * HexMath.DirZ[d]));
            return m;   // .866 on the hex's edge
        }

        /// <summary>A new fire in the hex: a lobe of zero size at a jittered point (never the exact centre).</summary>
        void SeedIn(int tile, float t)
        {
            float h0 = math.frac(math.sin(tile * 12.9898f + 1.7f) * 43758.5453f), h1 = math.frac(math.sin(tile * 78.233f + 4.1f) * 43758.5453f);
            float a = h0 * 6.2832f, r = .12f + .26f * h1;
            Seed(grid.CenterX(tile) + math.cos(a) * r, grid.CenterZ(tile) + math.sin(a) * r, t);
        }

        void Seed(float x, float z, float t)
        {
            int i = WrapI((int)math.floor((x - x0) / hx)), j = (int)math.floor((z - z0) / hz);
            var c = Get(i, j, true);
            if (c == null) return;
            int k = K(i, j);
            if (c.St[k] == Burnt) return;
            c.Sched[k] = t; c.Clock[k] = t; c.Rate[k] = 1f; c.Heat[k] = .6f;
            BurnCell(i, j, c, k, t);
        }

        /// <summary>The first sight of a fire under way: each of its hexes burnt by how far its cells lie inside its edges that
        /// face unlit ground (a noise-warped margin still to burn), the hexes deeper in the fire longer ago.</summary>
        void Preexisting(float t)
        {
            if (depth.Length != grid.N) depth = new int[grid.N];
            foreach (int tile in pre) depth[tile] = 99;
            foreach (int tile in pre)
                for (int d = 0; d < 6; d++) { int nb = grid.Neighbor(tile, d); if (nb < 0 || litAt[nb] < 0f) { depth[tile] = 0; break; } }
            for (int pass = 0; pass < 8; pass++)
                foreach (int tile in pre)
                    for (int d = 0; d < 6; d++) { int nb = grid.Neighbor(tile, d); if (nb >= 0 && litAt[nb] >= 0f) depth[tile] = math.min(depth[tile], depth[nb] + 1); }
            foreach (int tile in pre)
            {
                float cx = grid.CenterX(tile), cz = grid.CenterZ(tile);
                int i0 = (int)math.floor((cx - 1f - x0) / hx), i1 = (int)math.floor((cx + 1f - x0) / hx);
                int j0 = (int)math.floor((cz - 1.1f - z0) / hz), j1 = (int)math.floor((cz + 1.1f - z0) / hz);
                for (int j = j0; j <= j1; j++)
                    for (int i = i0; i <= i1; i++)
                    {
                        float x = CX(i), z = CZ(j);
                        if (grid.TileAt(x, z) != tile) continue;
                        int iw = WrapI(i);
                        var c = Get(iw, j, true);
                        if (c == null) continue;
                        int k = K(iw, j);
                        if (c.St[k] != None) continue;
                        float inside = DistToUnlit(x, z, t);
                        float margin = .16f + .24f * (noise.snoise(new float2(x, z) * .9f + 2.2f) * .5f + .5f);
                        if (inside > margin || depth[tile] > 0)
                        {
                            float back = (math.min(inside, 1f) - margin) / V0 + 30f * depth[tile] + 5f + (blaze[tile] < .02f ? 240f : 0f);   // burnt out: minutes ago
                            c.St[k] = Burnt; c.Burn[k] = t - back; c.Sched[k] = t - back; c.Clock[k] = t - back; c.Heat[k] = 0f;
                        }
                        else
                        {
                            c.St[k] = Ahead; c.Sched[k] = t + (margin - inside) / V0; c.Clock[k] = t; c.Rate[k] = 1f; c.Heat[k] = .7f;
                            front.Add(j * nx + iw);
                        }
                    }
            }
        }

        /// <summary>About how far a point lies inside lit ground from where a waiting front would stand (warped and levelled as
        /// the rate's hold, so a fire joined mid-way has the same smooth, ragged edge as one watched from the start).</summary>
        float DistToUnlit(float x, float z, float t)
        {
            float2 w = Warp(x, z);
            float xw = x + w.x, zw = z + w.y;
            int tile = grid.TileAt(xw, zw);
            if (tile < 0) return 0f;
            return (SmoothLit(tile, xw, zw, t) - HoldLevel(x, z) - .1f) / HoldSlope;
        }
        /// <summary>SmoothLit's rise per unit across a straight edge between lit and unlit hexes.</summary>
        const float HoldSlope = .75f;

        // ---- the front's march ----
        /// <summary>Advance the front to game time t (ten times a second; a longer gap in one step of at most 2 s).</summary>
        public void Tick(float t)
        {
            if (grid == null) return;
            float dt = t - lastTick;
            if (dt >= 0f && dt < .1f) return;
            lastTick = t;
            dt = math.clamp(dt, 0f, 2f);
            int n0 = front.Count;
            for (int q = n0 - 1; q >= 0; q--)
            {
                int id = front[q];
                int i = id % nx, j = id / nx;
                var c = Get(i, j, false);
                int k = K(i, j);
                if (c == null || c.St[k] != Ahead) { RemoveFront(q); continue; }
                if (!c.Fixed[k])
                {
                    float x = CX(i), z = CZ(j);
                    float2 w = Warp(x, z);
                    c.Wx[k] = x + w.x; c.Wz[k] = z + w.y; c.Lo[k] = HoldLevel(x, z); c.Fixed[k] = true;
                }
                float r = Rate(c.Wx[k], c.Wz[k], c.Lo[k], t, out int tile, out float lit, out int heatHex, out int ahead);
                c.Clock[k] += r * dt; c.Rate[k] = r;
                // the heat: the blaze of the hex burning behind; lower while it waits for trees ahead to catch, nothing where
                // there is nothing ahead to burn
                float bl = heatHex >= 0 ? blaze[heatHex] : 0f;
                float target = bl > .02f ? .55f + .45f * bl : 0f;
                if (r < .3f) target *= Trees(ahead, t) ? .72f : 0f;   // the hex it waits for: trees, or nothing to burn
                float hk = c.Heat[k];
                hk += (target - hk) * math.saturate(dt * (target > hk ? 1f : .3f));
                c.Heat[k] = hk;
                PushHeat(i + 1, j, hk, t); PushHeat(i - 1, j, hk, t); PushHeat(i, j + 1, hk, t); PushHeat(i, j - 1, hk, t);
                c = Get(i, j, false);
                if (c.Clock[k] >= c.Sched[k])
                {
                    float over = math.min((c.Clock[k] - c.Sched[k]) / math.max(r, .05f), dt);
                    BurnCell(i, j, c, k, t - over);
                    RemoveFront(q);
                }
            }
        }

        void RemoveFront(int q)
        {
            int last = front.Count - 1;
            front[q] = front[last];
            front.RemoveAt(last);
        }

        void PushHeat(int i, int j, float h, float t)
        {
            i = WrapI(i);
            var c = Get(i, j, false);
            if (c == null) return;
            int k = K(i, j);
            if (c.St[k] == Burnt) { c.Heat[k] = h; c.HeatT[k] = t; }
        }

        static readonly int[] DI = { 1, -1, 0, 0, 1, 1, -1, -1 }, DJ = { 0, 0, 1, -1, 1, -1, 1, -1 };

        /// <summary>Burn a cell at time tb and schedule its neighbours (8-connected, so every square the shader blends between a
        /// burnt corner and the rest has its other corners on the way).</summary>
        void BurnCell(int i, int j, Chunk c, int k, float tb)
        {
            c.St[k] = Burnt; c.Burn[k] = tb; c.HeatT[k] = tb;
            float clock = c.Clock[k], rate = c.Rate[k], heat = c.Heat[k];
            for (int n = 0; n < 8; n++)
            {
                int ni = WrapI(i + DI[n]), nj = j + DJ[n];
                var cn = Get(ni, nj, true);
                if (cn == null) continue;
                int kn = K(ni, nj);
                byte s = cn.St[kn];
                if (s == Burnt || s == Never) continue;
                float cand = Schedule(ni, nj, out float least);
                if (s == None)
                {
                    cn = Get(ni, nj, true);
                    if (float.IsPositiveInfinity(cand)) { cn.St[kn] = Never; cn.Heat[kn] = 0f; continue; }
                    cn.St[kn] = Ahead; cn.Clock[kn] = clock; cn.Rate[kn] = rate; cn.Heat[kn] = heat;
                    cn.Sched[kn] = math.max(cand, clock + least);
                    front.Add(nj * nx + ni);
                }
                else
                {
                    cn = Get(ni, nj, true);
                    // a better path: the cell's time to go shrinks, but by at most 15 % at once (no visible step)
                    if (cand < cn.Sched[kn]) cn.Sched[kn] = math.max(cand, cn.Clock[kn] + .85f * (cn.Sched[kn] - cn.Clock[kn]));
                }
            }
            lastKey = -1;
        }

        /// <summary>The eikonal arrival at cell (i, j) from its burnt neighbours (first order, both axes, and the diagonals);
        /// least: the shortest time to go a new cell may start with (two fifths of a step at its speed).</summary>
        float Schedule(int i, int j, out float least)
        {
            float a = float.PositiveInfinity, b = float.PositiveInfinity, dg = float.PositiveInfinity;
            float2 dir = float2.zero;
            for (int n = 0; n < 8; n++)
            {
                int ni = WrapI(i + DI[n]), nj = j + DJ[n];
                var c = Get(ni, nj, false);
                if (c == null) continue;
                int k = K(ni, nj);
                if (c.St[k] != Burnt) continue;
                float s = c.Sched[k];
                if (n < 2) a = math.min(a, s); else if (n < 4) b = math.min(b, s); else dg = math.min(dg, s);
                dir -= math.normalize(new float2(DI[n] * hx, DJ[n] * hz));
            }
            dir = math.normalizesafe(dir, new float2(1, 0));
            float F = Speed(CX(i), CZ(j), dir);
            least = .4f * math.min(hx, hz) / math.max(F, 1e-3f);
            if (F <= 0f) return float.PositiveInfinity;
            float inv = 1f / F, best = float.PositiveInfinity;
            if (!float.IsPositiveInfinity(a) && !float.IsPositiveInfinity(b))
            {
                float A = 1f / (hx * hx), B = 1f / (hz * hz);
                float p = A * a + B * b, disc = p * p - (A + B) * (A * a * a + B * b * b - inv * inv);
                if (disc >= 0f)
                {
                    float T = (p + math.sqrt(disc)) / (A + B);
                    if (T >= math.max(a, b)) best = T;
                }
            }
            best = math.min(best, math.min(a + hx * inv, b + hz * inv));
            best = math.min(best, dg + math.sqrt(hx * hx + hz * hz) * inv);
            return best;
        }

        // ---- reading it ----
        /// <summary>The front cells (packed j * Columns + i): for the strips' spawn points.</summary>
        public List<int> Front => front;

        /// <summary>The contour channel's clamp (seconds either side of the front): near the front the time to it, either side (5 s: about .3 unit),
        /// so the edge falls between the cells where the times say; farther off (a front held for minutes, an island, ground
        /// never reached) both sides read the same +-5, which the shader's smoothing turns into a curve, never the cells' steps.</summary>
        public const float ContourClamp = 5f;

        /// <summary>Fill a window of the field as half quads (contour: seconds to the front clamped to +-ContourClamp, burnt
        /// negative; heat; age: seconds since the front passed, negative ahead; 0): w x h texels, each <paramref name="step"/>
        /// cells apart (wider from higher up), from column i0 and from row jTop downward, row 0 the window's lowest world z (map z
        /// descends up the rows).</summary>
        public void FillWindow(ushort[] px, int i0, int jTop, int w, int h, int step, float t)
        {
            ushort aheadC = (ushort)math.f32tof16(ContourClamp), aheadA = (ushort)math.f32tof16(-FMax), zero = 0;
            for (int r = 0; r < h; r++)
            {
                int j = jTop - r * step, row = r * w * 4;
                for (int col = 0; col < w; col++)
                {
                    int iw = WrapI(i0 + col * step), o = row + col * 4;
                    var c = Get(iw, j, false);
                    if (c == null)
                    {
                        // the rest of this chunk's row (up to the window's edge) is empty
                        int run = step == 1 && iw >= 0 && iw < nx ? math.min(CS - (iw % CS), w - col) : 1;
                        for (int e = 0; e < run; e++, o += 4) { px[o] = aheadC; px[o + 1] = zero; px[o + 2] = aheadA; px[o + 3] = zero; }
                        col += run - 1;
                        continue;
                    }
                    int k = K(iw, j);
                    float f = FOf(c, k, t);
                    px[o] = (ushort)math.f32tof16(math.clamp(f, -ContourClamp, ContourClamp));
                    px[o + 1] = (ushort)math.f32tof16(HeatOf(c, k, t));
                    px[o + 2] = (ushort)math.f32tof16(math.min(-f, 60000f));
                    px[o + 3] = zero;
                }
            }
        }

        /// <summary>The cell column and row holding a map point (column in the point's own image, not wrapped).</summary>
        public int ColumnOf(float x) => (int)math.floor((x - x0) / hx);
        public int RowOf(float z) => (int)math.floor((z - z0) / hz);
        public float CellCenterX(int i) => CX(i);
        public float CellCenterZ(int j) => CZ(j);
    }
}
