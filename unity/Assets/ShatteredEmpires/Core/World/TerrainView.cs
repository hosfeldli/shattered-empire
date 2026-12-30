using System;

namespace SE.Core.World
{
    /// <summary>
    /// The one terrain-height function of the client: an exact port of WorldState.gd's sector
    /// triangulation. Terrain meshes, roads, buildings, units, rivers and craters all sample this, so
    /// nothing floats above or sinks into the drawn ground.
    ///
    /// Blittable view over pinned world arrays, usable from managed code and Burst jobs alike. The
    /// arrays belong to <see cref="WorldModel"/>; jobs holding a view must finish before the model
    /// applies new geometry.
    ///
    /// Each hex sector (centre C toward corners k and k+1) is subdivided: the shared edge midpoint M
    /// carries the mean of the two hexes meeting there (adjacent mountains form one ridge), and an
    /// inner ring (a, m, b) bulges hills and peaks into rounded mass. Points are (u, v) toward corners
    /// A (k) and B (k+1): C, A, B, M, a, b, m.
    /// </summary>
    public unsafe struct TerrainView
    {
        public int W, H;
        public int Wrap;          // 1 when the world wraps east-west
        public float Period;
        public float* Height;     // per hex, world units
        public float* Water;      // per hex: sea 0, lake surface, or NoWater on land
        public byte* Known;       // 1 when the hex geometry has been received
        public byte* GeoFlags;    // geo byte 3: river | lake<<1 | soil<<2 | ruin<<3 | ...
        public byte* Biome;       // geo byte 1
        public int* Nb;           // neighbour table, 6 per hex
        public float* Impacts;    // six persistent [local x, local z, radius, depth] records per cell
        public byte* ImpactCounts;
        public float* Trenches;   // per cell: local x, local z, facing (+ link mask, see EncodeTrenchFacing), depth
        /// <summary>
        /// Building pads (2026-11-20, "a building placed on a slope should flatten the ground under it"): per cell
        /// <see cref="PadSlots"/> records [local x, local z, radius, height] (radius 0: none), written by
        /// WorldModel.ApplyPads into every cell a pad reaches. Inside the radius the ground is the pad's level, easing back
        /// to the natural ground over <see cref="PadBlend"/>, so a building on a slope stands on a level terrace and the
        /// hillside never covers part of it. Presentation only (the server's heights are untouched). Null: no pads.
        /// </summary>
        public float* Pads;
        public const int PadSlots = 3;
        /// <summary>
        /// fb/citywalls: the server's large rocks (welcome world.rocks; they block ground movement), per hex <see cref="RockSlots"/>
        /// records [x, z, size, kind * 256 + seed] (size 0: none; kind 1 outcrop, 2 boulder). <see cref="ServerRocks"/> 1 once the
        /// server sent its list: the terrain then draws these and no crags or big boulders of its own.
        /// </summary>
        public float* Rocks;
        public int ServerRocks;
        public const int RockSlots = 2;
        public const float PadBlend = .32f;
        /// <summary>
        /// fb/groundfix (2026-12-29, user: "near base walls when there is a crater tanks can sit in them and appear under the ground"):
        /// hard ground, where a compound's paving (its yard, ring road, plot roads and the approach roads out of its gates) is drawn
        /// and kept by the base compose cache whatever craters land on it (CityRenderer.BaseCache.cs). Per hex, <see cref="HardIndex"/>
        /// [start, count] into <see cref="HardData"/> records [ax, az, bx, bz, half] (a capsule from a to b, local to that hex's
        /// centre; a disc when a == b), written by WorldModel.ApplyHardGround into every hex a shape reaches. Crater bowls, rims and
        /// their drawn relief fade out over <see cref="HardBlend"/> as they reach hard ground, so the terrain, the units and the
        /// paving drawn over it agree: a tank on the yard stands on the yard, not down in a crater hidden under it. Null: none.
        /// </summary>
        public int* HardIndex;
        public float* HardData;
        public const int HardStride = 5;
        public const float HardBlend = .14f;

        public const float NoWater = -1e9f;
        public const float LakeDepth = 0.14f;
        /// <summary>
        /// A fresh crater's bowl depth per unit of its radius (WorldModel.ApplyImpacts). The stored depth is this
        /// times the radius times the server's heal level, so depth / (radius * this) recovers the heal level
        /// (1 fresh .. 0 filled in) for the crater's scorch and spoil colour without widening the impact record.
        /// </summary>
        public const float ImpactDepthPerRadius = 0.25f;

        // SECTOR_UV and SECTOR_TRIS from WorldState.gd
        public static readonly float[] SectorU = { 0f, 1f, 0f, 0.5f, 0.5f, 0f, 0.25f };
        public static readonly float[] SectorV = { 0f, 0f, 1f, 0.5f, 0f, 0.5f, 0.25f };
        public static readonly int[] SectorTris = { 0, 4, 6, 0, 6, 5, 4, 1, 3, 4, 3, 6, 5, 3, 2, 5, 6, 3 };

        public bool IsValid => Height != null;
        public bool IsLake(int i) => (GeoFlags[i] & 2) != 0;
        public bool IsRiver(int i) => (GeoFlags[i] & 1) != 0;
        public bool IsSea(int i) => Biome[i] <= 1 && (GeoFlags[i] & 2) == 0;
        public bool IsKnown(int i) => i >= 0 && Known[i] != 0;

        public float TileHeight(int i) => i >= 0 && Known[i] != 0 ? Height[i] : 0f;

        /// <summary>Height at corner k of hex i: the mean of the known hexes that share it.</summary>
        public float CornerHeight(int i, int k)
        {
            float s = Height[i];
            int c = 1;
            int lakeCount = IsLake(i) ? 1 : 0;
            int lakeTile = lakeCount == 1 ? i : -1;
            for (int j = 0; j < 2; j++)
            {
                int d = HexMath.CornerDirs[k * 2 + j];
                int nb = Nb[i * 6 + d];
                if (nb >= 0 && Known[nb] != 0)
                {
                    s += Height[nb];
                    c++;
                    if (IsLake(nb)) { lakeCount++; lakeTile = nb; }
                }
            }
            float result = s / c;
            // a land sample on the bank must not lift an internal lake edge through the surface
            if (lakeCount >= 2) result = Math.Min(result, Water[lakeTile] - 0.035f);
            return result;
        }

        /// <summary>Height at the midpoint of the edge between corners k and k+1.</summary>
        public float EdgeHeight(int i, int k)
        {
            int nb = Nb[i * 6 + HexMath.PosMod(1 - k, 6)];
            if (nb < 0 || Known[nb] == 0) return Height[i];
            float result = (Height[i] + Height[nb]) * 0.5f;
            if (IsLake(i) && IsLake(nb)) result = Math.Min(result, Water[i] - 0.035f);
            return result;
        }

        float Inner(int i, float c, float x)
        {
            if (c <= x || IsSea(i) || IsLake(i) || IsRiver(i)) return (c + x) * 0.5f;
            return x + (c - x) * 0.68f;
        }

        /// <summary>The seven base sector heights in SECTOR_UV order, written to out7 (no relief detail).</summary>
        public void BaseSectorHeights(int i, int k, float* out7)
        {
            float c = Height[i];
            float a = CornerHeight(i, k);
            float b = CornerHeight(i, (k + 1) % 6);
            float m = EdgeHeight(i, k);
            out7[0] = c; out7[1] = a; out7[2] = b; out7[3] = m;
            out7[4] = Inner(i, c, a); out7[5] = Inner(i, c, b); out7[6] = Inner(i, c, m);
        }

        // ------------------------------------------------------------------ mountain relief
        // Presentation-only relief on hills and mountains: ridged noise (crests, gullies, spurs) so
        // ranges read as real landforms instead of smooth cones. It is part of the one height function:
        // the mesh, GroundHeight and everything placed on the ground use the same vertex heights, and
        // its amplitude is blended between hexes exactly like the heights, so seams stay closed.

        /// <summary>Relief amplitude of hex i (0 for water and lowland).</summary>
        public float Relief(int i)
        {
            if (Known[i] == 0 || IsSea(i) || IsLake(i) || IsRiver(i)) return 0f;
            switch (Biome[i])
            {
                // peaks: the high interior of a massif (authored maps lift it with its distance from lower
                // ground) gets deeper crests and gullies, so a broad block of peaks is not a smooth snow table.
                // Only this hex's own height decides it, so revealing a neighbour never changes it.
                case 10: return 0.75f + Math.Min(1.1f, Math.Max(0f, Height[i] - 4.5f) * 1.0f);
                case 9: return 0.48f;    // mountains
                case 8: return 0.14f;    // hills
                default: return 0f;
            }
        }

        float CornerRelief(int i, int k)
        {
            float s = Relief(i); int c = 1;
            for (int j = 0; j < 2; j++)
            {
                int nb = Nb[i * 6 + HexMath.CornerDirs[k * 2 + j]];
                if (nb >= 0 && Known[nb] != 0) { s += Relief(nb); c++; }
            }
            return s / c;
        }

        float EdgeRelief(int i, int k)
        {
            int nb = Nb[i * 6 + HexMath.PosMod(1 - k, 6)];
            if (nb < 0 || Known[nb] == 0) return Relief(i);
            return (Relief(i) + Relief(nb)) * 0.5f;
        }

        static float Hash(int x, int y)
        {
            uint h = (uint)(x * 374761393 + y * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xffffff) / 16777216f;
        }

        /// <summary>Value noise on a lattice periodic in x (so it wraps with the world).</summary>
        public static float PeriodicNoise(float x, float z, int periodCells)
        {
            int x0 = (int)Math.Floor(x), z0 = (int)Math.Floor(z);
            float fx = x - x0, fz = z - z0;
            fx = fx * fx * (3f - 2f * fx); fz = fz * fz * (3f - 2f * fz);
            int xa = HexMath.PosMod(x0, periodCells), xb = HexMath.PosMod(x0 + 1, periodCells);
            float a = Hash(xa, z0), b = Hash(xb, z0), c = Hash(xa, z0 + 1), d = Hash(xb, z0 + 1);
            return a + (b - a) * fx + (c - a) * fz + (a - b - c + d) * fx * fz;
        }

        /// <summary>Ridged multi-octave noise in [0, 1], periodic with the world in x.</summary>
        public float Ridge(float x, float z)
        {
            float sum = 0f, amp = 0.55f, weight = 1f;
            int cells = Math.Max(4, (int)Math.Round(Period * 0.9f));
            float scale = cells / Period;
            for (int o = 0; o < 3; o++)
            {
                float n = PeriodicNoise(x * scale, z * scale, cells);
                float r = 1f - Math.Abs(2f * n - 1f);
                r *= r * weight;
                weight = Math.Min(1f, r * 1.8f);
                sum += r * amp;
                amp *= 0.5f; scale *= 2f; cells *= 2;
            }
            return sum;
        }

        /// <summary>
        /// Optional cache of the ridge noise at every sector vertex (42 per hex: 6 sectors × 7), filled on
        /// first use by main-thread callers. The noise depends only on position, so it never goes stale
        /// within a world. Jobs pass useCache false and compute it directly (Burst is fast enough).
        /// </summary>
        public float* RidgeCache;
        public byte* RidgeFilled;

        float RidgeAt(int i, int k, int p)
        {
            float cx = HexMath.CenterX(i, W), cz = HexMath.CenterZ(i, W);
            int k2 = (k + 1) % 6;
            float u = SectorU[p], v = SectorV[p];
            // world position of the vertex, in the base image (noise is periodic, so images agree)
            float x = HexMath.FPosMod(cx + u * HexMath.CornerX[k] + v * HexMath.CornerX[k2], Period);
            float z = cz + u * HexMath.CornerZ[k] + v * HexMath.CornerZ[k2];
            return Ridge(x, z);
        }

        /// <summary>The seven sector vertex heights including relief, in SECTOR_UV order.</summary>
        public void SectorHeights(int i, int k, float* out7, bool useCache = false)
        {
            BaseSectorHeights(i, k, out7);
            float rc = Relief(i), ra = CornerRelief(i, k), rb = CornerRelief(i, (k + 1) % 6);
            if (rc <= 0f && ra <= 0f && rb <= 0f) return;
            float rm = EdgeRelief(i, k);
            bool cached = useCache && RidgeCache != null;
            if (cached && RidgeFilled[i] == 0)
            {
                for (int kk = 0; kk < 6; kk++) for (int pp = 0; pp < 7; pp++) RidgeCache[(i * 6 + kk) * 7 + pp] = RidgeAt(i, kk, pp);
                RidgeFilled[i] = 1;
            }
            for (int p = 0; p < 7; p++)
            {
                // relief at this point, blended like the heights (centre, corner means, edge means)
                float r = p == 0 ? rc : p == 1 ? ra : p == 2 ? rb : p == 3 ? rm : p == 4 ? (rc + ra) * 0.5f : p == 5 ? (rc + rb) * 0.5f : (rc + rm) * 0.5f;
                if (r <= 0f) continue;
                float ridge = cached ? RidgeCache[(i * 6 + k) * 7 + p] : RidgeAt(i, k, p);
                out7[p] += r * (ridge - 0.25f);
            }
        }

        /// <summary>Interpolated height inside sector k at (u, v), given that sector's heights.</summary>
        public static float SectorPoint(float* h7, float u, float v)
        {
            int tri;
            if (u + v <= 0.5f) tri = u >= v ? 0 : 1;
            else if (u >= v) tri = u >= 0.5f ? 2 : 3;
            else tri = v >= 0.5f ? 4 : 5;
            int i0 = SectorTris[tri * 3], i1 = SectorTris[tri * 3 + 1], i2 = SectorTris[tri * 3 + 2];
            float p0u = SectorU[i0], p0v = SectorV[i0];
            float e1u = SectorU[i1] - p0u, e1v = SectorV[i1] - p0v;
            float e2u = SectorU[i2] - p0u, e2v = SectorV[i2] - p0v;
            float qu = u - p0u, qv = v - p0v;
            float d = e1u * e2v - e1v * e2u;
            if (Math.Abs(d) < 1e-9f) return h7[i0];
            float s = (qu * e2v - qv * e2u) / d;
            float r = (e1u * qv - e1v * qu) / d;
            return h7[i0] * (1f - s - r) + h7[i1] * s + h7[i2] * r;
        }

        /// <summary>Sector index and (u, v) of a local offset from a hex centre.</summary>
        public static void LocateSector(float dx, float dz, out int k, out float u, out float v)
        {
            double angle = Math.Atan2(dz, dx) * (180.0 / Math.PI);
            k = HexMath.PosMod((int)Math.Floor((angle + 90.0) / 60.0), 6);
            int k2 = (k + 1) % 6;
            float ax = HexMath.CornerX[k], az = HexMath.CornerZ[k];
            float bx = HexMath.CornerX[k2], bz = HexMath.CornerZ[k2];
            float det = ax * bz - az * bx;
            u = (dx * bz - dz * bx) / det;
            v = (ax * dz - az * dx) / det;
        }

        /// <summary>Ground height under (x, z) in any image.</summary>
        public float GroundHeight(float x, float z)
        {
            int t = HexMath.TileAt(x, z, W, H, Wrap != 0);
            if (t < 0 || Known[t] == 0) return 0f;
            float dx = HexMath.DxWrap(HexMath.CenterX(t, W), x, Period, Wrap != 0);
            float dz = z - HexMath.CenterZ(t, W);
            LocateSector(dx, dz, out int k, out float u, out float v);
            float* h7 = stackalloc float[7];
            SectorHeights(t, k, h7, true);
            float ground = SectorPoint(h7, u, v);
            // shoreline lane (2026-12-22): the drawn coast follows the smooth coast field (CoastField), not the hex outline
            if (HasShore(t)) ground = CoastGround(t, k, u, v, x, z, ground);
            return PadGround(t, dx, dz, ground) + DamageHeight(t, x, z);
        }

        // ------------------------------------------------------------------ smooth coastline (shoreline lane, 2026-12-22)
        // The hex data stays the gameplay truth (which hex is sea, lake or land); only the drawn surface is smoothed. Near
        // standing water the ground follows a signed coast field: land > 0, water < 0, the drawn waterline at 0. It is the
        // land/water membership of the hexes blurred over about two hex spacings (a compact kernel over the hex, its ring and
        // the ring beyond), sampled at a domain-warped point so the coast wanders like a real one, plus a fine ripple. A bump
        // round every hex centre keeps each hex's own side of the line, so a one-hex island or inlet survives as a rounded
        // patch and every unit standing near a hex centre stays on its own ground. The field is one continuous function of
        // the map position (no cell-local term), so neighbouring sectors, hexes and chunks agree everywhere. It acts only in
        // the coast zone: weight 1 at every sector point all of whose hexes are shore hexes (HasShore: a hex or neighbour
        // differs in standing water), 0 at any point a non-shore hex shares, interpolated like the heights, so the unrefined
        // meshes beyond the zone meet the refined shore meshes exactly. GroundHeight is the one height function: the mesh,
        // the water clip, units, roads, bridges, buildings, trees and trenches all sample it, so nothing floats or sinks.

        /// <summary>Support of the coast blur kernel (world units; the hex spacing is √3).</summary>
        public const float CoastRadius = 2.8f;
        // land holds a little more of each shared edge than water (land hexes are where units walk), so the line sits a
        // little out from the hex edge on average: land centres are protected out to 1.0, water centres to .8
        const float LandProtectRadius = 1f, WaterProtectRadius = .8f, CoastProtect = .9f, CoastBias = .06f;

        /// <summary>The hex t, its six neighbours and the twelve beyond them (at most 19; -1 where off the map).</summary>
        public void Ring2(int t, int* out19)
        {
            out19[0] = t;
            for (int d = 0; d < 6; d++)
            {
                int n = Nb[t * 6 + d];
                out19[1 + d] = n;
                out19[7 + d * 2] = n >= 0 ? Nb[n * 6 + d] : -1;              // straight out (2√3)
                out19[8 + d * 2] = n >= 0 ? Nb[n * 6 + (d + 1) % 6] : -1;    // between two straight ones (3)
            }
        }

        /// <summary>The coast field's domain warp at a map point (world units, about ±.6), periodic with the world.</summary>
        public void CoastWarp(float x, float z, out float wx, out float wz)
        {
            int cells = Math.Max(4, (int)Math.Round(Period * .35f));
            float scale = cells / Period;
            wx = (PeriodicNoise(x * scale + 3.1f, z * scale + 7.7f, cells) - .5f) * .8f;
            wz = (PeriodicNoise(x * scale + 11.4f, z * scale - 2.3f, cells) - .5f) * .8f;
            int cells2 = cells * 3; float scale2 = cells2 / Period;
            wx += (PeriodicNoise(x * scale2 + 5.3f, z * scale2 + 1.9f, cells2) - .5f) * .5f;
            wz += (PeriodicNoise(x * scale2 - 7.1f, z * scale2 + 4.4f, cells2) - .5f) * .5f;
        }

        /// <summary>
        /// The signed coast field at (x, z) in tile t (see above): about +1 well inland, -1 well out on the water, 0 on the
        /// drawn waterline. level: the standing water there (the kernel-weighted level of the water hexes near, NoWater when
        /// there is none); rise: how far the land near stands above it; depth: how deep the water near is.
        /// </summary>
        public float CoastField(int t, float x, float z, out float level, out float rise, out float depth)
        {
            int* ring = stackalloc int[19];
            Ring2(t, ring);
            CoastWarp(x, z, out float wx, out float wz);
            float qx = x + wx, qz = z + wz;
            const float invR2 = 1f / (CoastRadius * CoastRadius), invLand2 = 1f / (LandProtectRadius * LandProtectRadius), invWater2 = 1f / (WaterProtectRadius * WaterProtectRadius);
            float sw = 0, sum = 0, lw = 0, lsum = 0, dsum = 0, rw = 0, rsum = 0, protect = 0;
            bool wrap = Wrap != 0;
            for (int c = 0; c < 19; c++)
            {
                int h = ring[c];
                if (h < 0 || Known[h] == 0) continue;
                bool water = Water[h] > NoWater * .5f;
                float hx = HexMath.CenterX(h, W), hz = HexMath.CenterZ(h, W);
                float dx = HexMath.DxWrap(qx, hx, Period, wrap), dz = hz - qz;
                float r2 = (dx * dx + dz * dz) * invR2;
                if (r2 < 1f)
                {
                    float k = 1f - r2; k = k * k * k;
                    sw += k; sum += water ? -k : k;
                    if (water) { lw += k; lsum += k * Water[h]; dsum += k * Math.Max(0f, Water[h] - Height[h]); }
                    else { rw += k; rsum += k * Height[h]; }
                }
                float px = HexMath.DxWrap(x, hx, Period, wrap), pz = hz - z;
                float p2 = (px * px + pz * pz) * (water ? invWater2 : invLand2);
                if (p2 < 1f) { float b = 1f - p2; protect += (water ? -b : b) * b; }
            }
            if (lw <= 0f || sw <= 0f) { level = NoWater; rise = 0; depth = 0; return 1f; }
            level = lsum / lw;
            depth = dsum / lw;
            rise = rw > 0f ? Math.Max(0f, rsum / rw - level) : 0f;
            int cells = Math.Max(4, (int)Math.Round(Period * 1.3f));
            float scale = cells / Period;
            float ripple = (PeriodicNoise(x * scale + 19.3f, z * scale + 7.1f, cells) - .5f) * .14f;
            return sum / sw + protect * CoastProtect + ripple + CoastBias;
        }

        /// <summary>Whether every known hex sharing corner k of hex t is a shore hex.</summary>
        bool CornerShore(int t, int k)
        {
            for (int j = 0; j < 2; j++)
            {
                int nb = Nb[t * 6 + HexMath.CornerDirs[k * 2 + j]];
                if (nb < 0 || Known[nb] == 0 || !HasShore(nb)) return false;
            }
            return true;
        }

        /// <summary>The coast zone weight at (u, v) in sector k of shore hex t (see above), smoothed.</summary>
        public float CoastZone(int t, int k, float u, float v)
        {
            float* z7 = stackalloc float[7];
            z7[0] = 1f; z7[4] = 1f; z7[5] = 1f; z7[6] = 1f;
            z7[1] = CornerShore(t, k) ? 1f : 0f;
            z7[2] = CornerShore(t, (k + 1) % 6) ? 1f : 0f;
            int across = Nb[t * 6 + HexMath.PosMod(1 - k, 6)];
            z7[3] = across >= 0 && Known[across] != 0 && HasShore(across) ? 1f : 0f;
            float w = SectorPoint(z7, u, v);
            return w * w * (3f - 2f * w);
        }

        /// <summary>
        /// The drawn ground of shore hex t at (u, v) in sector k (map point x, z) from its plain sector ground: within the coast
        /// zone the height above the water follows the coast field (a beach profile, steeper where the land near rises high
        /// or the water near is deep), easing back to the hex heights away from the waterline; the field's sign always wins,
        /// so the drawn waterline is exactly its zero line.
        /// </summary>
        public float CoastGround(int t, int k, float u, float v, float x, float z, float ground)
        {
            float zone = SmoothCoastZone(t, x, z);
            if (zone <= 0f) return ground;
            float s = CoastField(t, x, z, out float level, out float rise, out float depth);
            if (level <= NoWater * .5f) return ground;
            float d0 = ground - level;
            float target = s > 0f ? s * (.10f + .55f * Math.Min(rise, 2f)) : s * (.12f + .5f * Math.Min(depth, 1.5f));
            // ground already above the water is only ever lowered toward the beach profile, never raised: raising it drew
            // an embankment along the coast zone's edge (a dark crease following the hex sectors)
            // beach lane (2026-12-23): continuous in d0. It was min(target, d0) for d0 > 0 only, so where the plain ground sat
            // at the water line the target jumped from the floor to the full beach profile: a step in the drawn ground at a
            // lake edge. Land the hex data leaves under the water is now raised only to the floor the clamp below keeps anyway.
            if (s > 0f) target = Math.Min(target, Math.Max(d0, s * .05f));
            float a = Math.Min(1f, Math.Max(0f, (Math.Abs(s) - .5f) / .55f));
            float near = 1f - a * a * (3f - 2f * a);
            float g = d0 + (target - d0) * near;
            g = s > 0f ? Math.Max(g, s * .05f) : Math.Min(g, s * .08f);
            return level + d0 + (g - d0) * zone;
        }

        /// <summary>
        /// worldart 2026-12-23: the coast zone weight for the drawn ground, smooth across the hex. <see cref="CoastZone"/>
        /// interpolates 0 / 1 over the sector triangles: the shaping peaked at every hex centre (a lattice of spots in the shelf
        /// water) and its slope changed at every triangle edge, so the lowered beach folded along straight segments (a dark
        /// sawtooth crease along its inland edge). This weight is the product, over the non-shore (and unknown) hexes within
        /// two rings, of a smoothstep of the distance to their centres from 1.0 to 1.9: exactly 0 on every edge and corner a
        /// non-shore hex shares (all within 1.0 of its centre), so the shore meshes still meet the coarse hexes beside them,
        /// and 0 wherever CoastZone is 0 (the coarse LOD's shared points), 1 well inside the shore.
        /// </summary>
        public float SmoothCoastZone(int t, float x, float z)
        {
            int* ring = stackalloc int[19];
            Ring2(t, ring);
            bool wrap = Wrap != 0;
            float w = 1f;
            for (int c = 0; c < 19; c++)
            {
                int h = ring[c];
                if (h < 0 || Known[h] != 0 && HasShore(h)) continue;
                float dx = HexMath.DxWrap(x, HexMath.CenterX(h, W), Period, wrap), dz = HexMath.CenterZ(h, W) - z;
                float d2 = dx * dx + dz * dz;
                if (d2 >= 1.9f * 1.9f) continue;
                float a = Math.Min(1f, Math.Max(0f, ((float)Math.Sqrt(d2) - 1f) / .9f));
                w *= a * a * (3f - 2f * a);
                if (w <= 0f) return 0f;
            }
            return w;
        }

        /// <summary>The coast field and its water level at a map point (no zone weighting): for shading the beach and the wet band.</summary>
        public float CoastAt(float x, float z, out float level)
        {
            int t = HexMath.TileAt(x, z, W, H, Wrap != 0);
            level = NoWater;
            if (t < 0 || Known[t] == 0) return 1f;
            return CoastField(t, x, z, out level, out _, out _);
        }

        /// <summary>True when cell t carries a building pad (its mesh is then refined so the terrace reads).</summary>
        public bool HasPad(int t) => Pads != null && t >= 0 && Pads[t * PadSlots * 4 + 2] > 0;

        /// <summary>The ground of cell t at (dx, dz) from its centre with its building pads applied (see <see cref="Pads"/>).</summary>
        public float PadGround(int t, float dx, float dz, float ground)
        {
            if (Pads == null) return ground;
            for (int s = 0; s < PadSlots; s++)
            {
                int o = (t * PadSlots + s) * 4;
                float r = Pads[o + 2];
                if (r <= 0) break;
                float ox = dx - Pads[o], oz = dz - Pads[o + 1], d = (float)Math.Sqrt(ox * ox + oz * oz);
                if (d >= r + PadBlend) continue;
                float w = d <= r ? 1f : 1f - (d - r) / PadBlend;
                w = w * w * (3f - 2f * w);
                ground += (Pads[o + 3] - ground) * w;
            }
            return ground;
        }

        public float NearWaterLevel(int tile)
        {
            float level = Water[tile];
            for (int d = 0; d < 6; d++)
            {
                int n = Nb[tile * 6 + d];
                if (n >= 0 && Known[n] != 0) level = Math.Max(level, Water[n]);
            }
            return level;
        }

        public bool HasShore(int tile)
        {
            bool water = Water[tile] > NoWater * .5f;
            for (int d = 0; d < 6; d++)
            {
                int n = Nb[tile * 6 + d];
                if (n >= 0 && Known[n] != 0 && (Water[n] > NoWater * .5f) != water) return true;
            }
            return false;
        }

        public bool HasDamage(int t)
        {
            if (ImpactCounts == null) return false;
            if (Trenches != null && Trenches[t * 4 + 3] > 0) return true;
            if (ImpactCounts[t] != 0) return true;
            for (int d = 0; d < 6; d++) { int n = Nb[t * 6 + d]; if (n >= 0 && (ImpactCounts[n] != 0 || Trenches != null && Trenches[n * 4 + 3] > 0)) return true; }
            return false;
        }

        /// <summary>
        /// A trench node's facing slot also carries which of its six neighbours it is joined to (WorldModel.ApplyTrenches
        /// computes the links by the rule WarzoneRenderer draws them): facing (wrapped to ±π) + 16 × mask.
        /// </summary>
        public static float EncodeTrenchFacing(float facing, int linkMask)
        {
            const float Tau = 6.2831853f;
            facing -= Tau * (float)Math.Floor((facing + 3.14159265f) / Tau);
            return facing + 16f * (linkMask & 63);
        }

        /// <summary>The facing (enemy side, radians) of the trench node in cell n.</summary>
        public float TrenchFacing(int n) { float v = Trenches[n * 4 + 2]; return v - 16f * (float)Math.Floor((v + 8f) / 16f); }

        /// <summary>The trench node in cell n's links to its neighbours (bit d: joined to Nb[n * 6 + d]).</summary>
        public int TrenchLinks(int n) => (int)Math.Floor((Trenches[n * 4 + 2] + 8f) / 16f) & 63;

        /// <summary>
        /// The nearest point of the dug trench line to (x, z) in tile t (searching t and its neighbours): each node
        /// owns the half of every link to a joined neighbour, so a line is continuous and ends at its last node; a
        /// node joined to none is a straight run of ±0.42 across its facing (as WarzoneRenderer draws it). Returns
        /// the distance (1e9 when there is no trench near), the point, the unit direction along the line there, and
        /// that node's facing and depth.
        /// </summary>
        public float TrenchNearest(int t, float x, float z, out float px, out float pz, out float dirX, out float dirZ, out float facing, out float depth)
        {
            px = x; pz = z; dirX = 1; dirZ = 0; facing = 0; depth = 0;
            float best = 1e9f;
            if (Trenches == null || t < 0) return best;
            bool wrap = Wrap != 0;
            for (int cell = -1; cell < 6; cell++)
            {
                int n = cell < 0 ? t : Nb[t * 6 + cell];
                if (n < 0 || Trenches[n * 4 + 3] <= 0) continue;
                int tr = n * 4;
                // the node, relative to (x, z)
                float nx = HexMath.DxWrap(x, HexMath.CenterX(n, W), Period, wrap) + Trenches[tr], nz = HexMath.CenterZ(n, W) + Trenches[tr + 1] - z;
                float a = TrenchFacing(n);
                int links = TrenchLinks(n), joined = 0;
                for (int d = 0; d < 6; d++)
                {
                    if ((links & (1 << d)) == 0) continue;
                    int m = Nb[n * 6 + d];
                    if (m < 0 || Trenches[m * 4 + 3] <= 0) continue;
                    joined++;
                    float mx = nx + HexMath.DxWrap(HexMath.CenterX(n, W), HexMath.CenterX(m, W), Period, wrap) + Trenches[m * 4] - Trenches[tr];
                    float mz = HexMath.CenterZ(m, W) + Trenches[m * 4 + 1] - z;
                    NearestOnRun(nx, nz, (nx + mx) * .5f, (nz + mz) * .5f, a, Trenches[tr + 3], x, z, ref best, ref px, ref pz, ref dirX, ref dirZ, ref facing, ref depth, n, m);
                }
                if (joined == 0)
                {
                    float ax = -(float)Math.Cos(a) * .42f, az = (float)Math.Sin(a) * .42f;
                    NearestOnRun(nx - ax, nz - az, nx + ax, nz + az, a, Trenches[tr + 3], x, z, ref best, ref px, ref pz, ref dirX, ref dirZ, ref facing, ref depth);
                }
            }
            return best;
        }

        /// <summary>How far either side of a dug trench line its works (cut, parapet, parados and spoil) reach.</summary>
        public const float TrenchWorksReach = .17f;

        /// <summary>Whether (x, z) in tile t lies on a dug trench's works (no trees or groundcover grow there).</summary>
        public bool OnTrenchWorks(int t, float x, float z)
            => Trenches != null && t >= 0 && TrenchNearest(t, x, z, out _, out _, out _, out _, out _, out _) < TrenchWorksReach + .02f;

        /// <summary>The run a → b (relative to the query point x, z): keeps it when nearer than the best so far.</summary>
        static void NearestOnRun(float ax, float az, float bx, float bz, float a, float d, float x, float z,
            ref float best, ref float px, ref float pz, ref float dirX, ref float dirZ, ref float facing, ref float depth,
            int fromTile = -1, int toTile = -1)
        {
            float ux = bx - ax, uz = bz - az, len2 = ux * ux + uz * uz;
            float s = len2 > 1e-8f ? Math.Max(0, Math.Min(1, -(ax * ux + az * uz) / len2)) : 0;
            float qx = ax + ux * s, qz = az + uz * s;
            if (fromTile >= 0 && len2 > 1e-8f)
            {
                // a link's half (node to midpoint): the line steps round its traverses (TrenchNetwork.Zig, as drawn)
                float half = (float)Math.Sqrt(len2);
                float u = fromTile < toTile ? s * .5f : 1f - s * .5f;
                float off = TrenchNetwork.Zig(u, half * 2f);
                if (off != 0f)
                {
                    TrenchNetwork.ZigNormal(fromTile, toTile, ux, uz, out float zx, out float zz);
                    qx += zx * off; qz += zz * off;
                }
            }
            float dist = (float)Math.Sqrt(qx * qx + qz * qz);
            if (dist >= best) return;
            best = dist; px = x + qx; pz = z + qz; facing = a; depth = d;
            if (len2 > 1e-8f) { float l = (float)Math.Sqrt(len2); dirX = ux / l; dirZ = uz / l; }
        }

        /// <summary>
        /// fb/groundfix: how much of a crater shows at (x, z) in tile t: 0 on hard ground (a compound's paving, see <see cref="HardIndex"/>),
        /// easing to 1 over <see cref="HardBlend"/> beyond it; 1 where no hard ground is near.
        /// </summary>
        public float HardMask(int t, float x, float z)
        {
            if (HardIndex == null || HardData == null || t < 0) return 1f;
            int count = HardIndex[t * 2 + 1];
            if (count == 0) return 1f;
            float px = HexMath.DxWrap(HexMath.CenterX(t, W), x, Period, Wrap != 0), pz = z - HexMath.CenterZ(t, W);
            float m = 1f;
            for (int k = 0, o = HardIndex[t * 2] * HardStride; k < count; k++, o += HardStride)
            {
                float ax = HardData[o], az = HardData[o + 1], ux = HardData[o + 2] - ax, uz = HardData[o + 3] - az;
                float len2 = ux * ux + uz * uz, qx = px - ax, qz = pz - az;
                float s = len2 > 1e-8f ? Math.Max(0f, Math.Min(1f, (qx * ux + qz * uz) / len2)) : 0f;
                qx -= ux * s; qz -= uz * s;
                float d = (float)Math.Sqrt(qx * qx + qz * qz) - HardData[o + 4];
                if (d <= 0f) return 0f;
                if (d >= HardBlend) continue;
                float a = d / HardBlend;
                m *= a * a * (3f - 2f * a);
            }
            return m;
        }

        /// <summary>Persistent irregular crater bowls and displaced rims, shared by meshes and actors (none on hard ground: <see cref="HardMask"/>).</summary>
        public float DamageHeight(int t, float x, float z)
        {
            if (ImpactCounts == null || Impacts == null) return 0;
            // 2026-11-18: trenches no longer cut the shared ground. The terrain mesh is far too coarse for a 1.5 m
            // slot (vertices ~.17 apart), so the cut showed as random dents with the works buried under the ground
            // beside them. The trench is now drawn as its own mesh standing on the terrain (TrenchRenderer: floor
            // at grade between revetted parapet and parados banks), and the ground here stays the floor troops
            // stand on. See docs/gameplay-overhaul/TRENCHES.md.
            float bowl = 0, rim = 0;
            for (int cell = -1; cell < 6; cell++)
            {
                int n = cell < 0 ? t : Nb[t * 6 + cell];
                if (n < 0) continue;
                float dx = HexMath.DxWrap(HexMath.CenterX(n, W), x, Period, Wrap != 0), dz = z - HexMath.CenterZ(n, W);
                for (int k = 0; k < ImpactCounts[n]; k++)
                {
                    int index = (n * 6 + k) * 4;
                    float ox = dx - Impacts[index], oz = dz - Impacts[index + 1], radius = Impacts[index + 2];
                    float rr = (float)Math.Sqrt(ox * ox + oz * oz) / radius;
                    if (rr >= 1.6f) continue;
                    float angle = index * 1.618034f, sn = (float)Math.Sin(angle), cs = (float)Math.Cos(angle);
                    float ex = (ox * cs + oz * sn) * 1.10f, ez = (-ox * sn + oz * cs) * .91f;
                    float theta = (float)Math.Atan2(ez, ex);
                    rr = (float)Math.Sqrt(ex * ex + ez * ez) / radius;
                    rr *= 1f + .075f * (float)Math.Sin(theta * 3 + angle) + .035f * (float)Math.Cos(theta * 7 - angle);
                    float inner = Math.Max(0, 1f - rr * rr);
                    bowl = Math.Min(bowl, -Impacts[index + 3] * inner * inner);
                    float edge = Math.Max(0, 1f - Math.Abs(rr - 1.02f) / .30f);
                    rim = Math.Max(rim, Impacts[index + 3] * .23f * edge * edge);
                }
            }
            // An older crater's rim is flattened inside a newer overlapping bowl.
            float height = bowl + rim * Math.Max(0, 1 + bowl / .045f);
            return height == 0f ? 0f : height * HardMask(t, x, z);
        }

        /// <summary>Surface of standing water under (x, z), or NoWater on dry land.</summary>
        public float WaterLevel(float x, float z)
        {
            int t = HexMath.TileAt(x, z, W, H, Wrap != 0);
            if (t < 0 || Known[t] == 0) return NoWater;
            return Water[t];
        }
    }
}
