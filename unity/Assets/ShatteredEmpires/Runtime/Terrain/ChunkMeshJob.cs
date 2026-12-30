using System.Runtime.InteropServices;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Landscape
{
    /// <summary>
    /// R13 (feedback 2026-12-18): the map's biome look, from the server's defs.MAP_STYLE.biome (sketchMaps.js biomeOf: an 'auto'
    /// map resolves one from its seed). The terrain chunks (ground palette, snow and sand cover, tree species, density and
    /// colour, rocks) and the atmosphere's grade (Atmosphere.Biome) follow it.
    /// </summary>
    public static class BiomeLook
    {
        /// <remarks>Desert (1) is retired (fb/cleanup 2026-12-22, user: "remove the desert biome, it's too different and looks too
        /// bad"). The server no longer generates it, and an old 'arid' map (a save or a sketch) parses as Temperate, so nothing
        /// sets it. Its branches in this file are unreachable. The number stays reserved so the per-look tables (Atmosphere)
        /// keep their columns.</remarks>
        public const int Temperate = 0, Desert = 1, Boreal = 2, Wetland = 3, Highland = 4, Autumn = 5;
        public static int Parse(string id) => id switch
        {
            "boreal" => Boreal, "wetland" => Wetland, "highland" => Highland, "autumn" => Autumn, _ => Temperate,   // ('arid' too)
        };
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TerrainVertex
    {
        public float3 Position;
        public float3 Normal;
        public Color32 Color;
        /// <summary>Biome material weights (world round 3, maps request): r desert sand, g tundra, b marsh; a lying snow (R13, boreal
        /// look). Water ignores them (river ribbons carry their far-LOD lift here instead).</summary>
        public Color32 Biome;
        /// <summary>foliage round 2 (2026-12-23): the wood under this point (ChunkMeshJob.WoodAt): r forest cover (fuller inside a
        /// wood), g dense (infantry-proof) core, b turned autumn groves, a conifer share. Terrain.shader darkens the forest floor
        /// with it and, from high up, lays the woods' canopy mass over it (foliage2 only; 0 off land).</summary>
        public Color32 Wood;

        public static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.UNorm8, 4),
        };
    }

    /// <summary>
    /// Builds one 16×16-hex chunk off the main thread: the detailed ground (the exact sector
    /// triangulation every height query uses), a coarse LOD, the water surfaces (sea, lakes, river
    /// ribbons) and the chunk's trees. Writes straight into Mesh.MeshData, so the main thread only
    /// uploads finished meshes. Positions are relative to the chunk origin for float precision.
    /// </summary>
    [BurstCompile(FloatMode = FloatMode.Fast)]
    public unsafe partial struct ChunkMeshJob : IJob
    {
        [NativeDisableUnsafePtrRestriction] public float* Height;
        [NativeDisableUnsafePtrRestriction] public float* Water;
        [NativeDisableUnsafePtrRestriction] public byte* Known;
        [NativeDisableUnsafePtrRestriction] public byte* GeoFlags;
        [NativeDisableUnsafePtrRestriction] public byte* Biome;
        [NativeDisableUnsafePtrRestriction] public int* Nb;
        [NativeDisableUnsafePtrRestriction] public float* Impacts;
        [NativeDisableUnsafePtrRestriction] public byte* ImpactCounts;
        [NativeDisableUnsafePtrRestriction] public float* Trenches;
        [NativeDisableUnsafePtrRestriction] public float* Pads;   // building pads (TerrainView.Pads); null: none
        [NativeDisableUnsafePtrRestriction] public byte* Geo;
        [NativeDisableUnsafePtrRestriction] public byte* Dense;   // §30 dense forest (WorldModel.Dense), 1 per hex; null: none
        [NativeDisableUnsafePtrRestriction] public float* ServerRockSlots;   // fb/citywalls: the server's large rocks (TerrainView.Rocks); null: none
        public int ServerRocks;
        [NativeDisableUnsafePtrRestriction] public int* HardIndex;   // fb/groundfix: hard ground (TerrainView.HardIndex); null: none
        [NativeDisableUnsafePtrRestriction] public float* HardData;
        public int W, H, WrapFlag, Cx, Cy, Cs, Seed;
        public float Period, OriginX, TreeDensity;
        /// <summary>Ticket 4: a custom map's look (server defs.MAP_STYLE): tree season (0 summer, 1 autumn, 2 winter, 3 spring) and tree height.</summary>
        public int Season;
        public float TreeHeight;
        /// <summary>R13 (feedback 2026-12-18): the map's biome look (<see cref="BiomeLook"/>, server defs.MAP_STYLE.biome): ground
        /// palette, snow cover, tree species and density, rocks.</summary>
        public int Look;
        /// <summary>R13: boulders and rock outcrops (Counts[6]); foliage lane (2026-12-22): in thirds, boulders (Counts[6]),
        /// bedrock outcrops (Counts[7]) and scree (Counts[8]).</summary>
        public NativeArray<InstanceData> Rocks;

        public Mesh.MeshDataArray Meshes;                 // 0 detailed ground, 1 coarse ground, 2 water
        [ReadOnly] public NativeArray<VertexAttributeDescriptor> Layout;   // TerrainVertex layout (Burst needs a native array)
        [ReadOnly] public NativeArray<byte> Blocked;       // chunk-local: no trees (towns, roads, buildings: bits 1, 2), no rocks (bit 4: sites)
        const byte TreeBlockBits = 3, RockBlockBit = 4, ClearBit = 8;
        /// <summary>fixall: discs (x, z, radius) kept free of trees and shrubs, first ClearingCount used; Blocked bit 8 marks the hexes they reach.</summary>
        [ReadOnly] public NativeArray<float3> Clearings;
        public int ClearingCount;
        /// <summary>fb/polishfx (item 32): 1 keeps woodland-floor patches (ferns) out of the clearings too, as trees and shrubs
        /// already are (a fern clump stood inside a turret's construction site); 0 the old placement (-perf-off siteferns).</summary>
        public int ClearFerns;

        bool InClearing(int i, float x, float z)
        {
            if (ClearingCount == 0) return false;
            int lr = i / W - Cy * Cs, lq = i % W - Cx * Cs;
            if (lr < 0 || lr >= Cs || lq < 0 || lq >= Cs || (Blocked[lr * Cs + lq] & ClearBit) == 0) return false;
            for (int k = 0; k < ClearingCount; k++)
            {
                float3 c = Clearings[k];
                float dx = HexMath.DxWrap(c.x, x, Period, WrapFlag != 0), dz = z - c.y;
                if (dx * dx + dz * dz < c.z * c.z) return true;
            }
            return false;
        }
        // chunk-local burnt / felled ground (TerrainRenderer.Growth, feedback 2026-12-18 R1/R15/R52): bits 0-1 stage, bit 2 burnt, bits 3-8 fall dir + 1
        [ReadOnly] public NativeArray<ushort> Growth;
        // chunk-local, read and extended (perf pass 2): tree / groundcover slots already destroyed by a crater or a
        // trench stay gone even after the server forgets that crater (TerrainRenderer.TreeScars); 0 = legacy
        public NativeArray<uint> TreeScars;
        public NativeArray<ulong> GrassScars;
        public int StickyScars;
        public NativeArray<InstanceData> TreesA;           // broadleaf
        public NativeArray<InstanceData> TreesB;           // conifer
        public NativeArray<InstanceData> TreesC;           // oak (art round 2, TreeOak)
        public NativeArray<InstanceData> TreesD;           // poplar (TreePoplar)
        /// <summary>foliage round 2: forest-floor undergrowth (fern clumps, F2_ShrubFern) in woods, thickest at their edges (Counts[9]); empty without foliage2.</summary>
        public NativeArray<InstanceData> Floor;
        /// <summary>Authored species available: bit 0 oak, bit 1 poplar (0: broadleaf and fir only, as before).</summary>
        public int Species;
        public NativeArray<InstanceData> Grass, Understory;
        /// <summary>foliage2 (2026-12-23): 1 when the grass draws the F2 grass patches (SE/Foliage _Grass): their placement, ground tint and class.</summary>
        public int Grass2;
        /// <summary>fb/grassgpu: 1 while the GPU blade field draws the grass (Rendering/GrassField.cs): no tuft-card instances are written.</summary>
        public int NoGrassCards;
        /// <summary>foliage2 (2026-12-23): 1 with the F2 trees (autumn maps turn more of their woods, a tree here and there in the green ones).</summary>
        public int Foliage2;
        /// <summary>fb/treelook (2026-12-29): 1 for the tree variety (a small lean per tree, dead and winter-bare broadleaves, saplings
        /// and shrubs along the wood's open edge); off with -perf-off treeshape.</summary>
        public int TreeLook;
        /// <summary>fb/treepass (2026-12-30): 1 with the F4 trees and bushes: autumn colours by species, bare winter bushes, snow on
        /// crowns and bushes where the ground lies white, and no ferns or straw there; off with -perf-off treepass.</summary>
        public int TreePass;
        float plantSnow;   // the lying-snow weight of the hex being planted (Execute; 0 off snowy looks)
        public NativeArray<int> Counts;                    // trees A/B, grass, understory, trees C/D
        public NativeArray<float> BoundsOut;               // min xyz, max xyz

        TerrainView View => new TerrainView
        {
            W = W, H = H, Wrap = WrapFlag, Period = Period, Height = Height, Water = Water, Known = Known,
            GeoFlags = GeoFlags, Biome = Biome, Nb = Nb, Impacts = Impacts, ImpactCounts = ImpactCounts, Trenches = Trenches, Pads = Pads,
            Rocks = ServerRockSlots, ServerRocks = ServerRocks,   // fb/citywalls
            HardIndex = HardIndex, HardData = HardData,   // fb/groundfix
        };

        static float Hash(int a, int b)
        {
            uint h = (uint)(a * 374761393 + b * 668265263);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0xffffff) / 16777216f;
        }

        static float3 BiomeColor(int b)
        {
            switch (b)
            {
                case 0: return new float3(0.10f, 0.17f, 0.20f);   // deep sea floor
                case 1: return new float3(0.30f, 0.33f, 0.27f);   // shallow floor
                case 2: return new float3(.46f, .50f, .37f);   // temperate grass
                case 3: return new float3(.51f, .51f, .40f);   // dry meadow
                case 4: return new float3(.44f, .48f, .34f);   // forest floor (fb/forestfloor: near the grass, a touch darker and yellower; was .36 .42 .31)
                case 5: return new float3(0.72f, 0.62f, 0.42f);   // desert
                case 6: return new float3(0.55f, 0.57f, 0.52f);   // tundra
                case 7: return new float3(.39f, .45f, .36f);   // marsh
                case 8: return new float3(.47f, .51f, .37f);   // hills: grassy downs (green over red: the shader grasses them)
                case 9: return new float3(.47f, .46f, .44f);   // mountain: bare rock (the shader's slope rock does the faces)
                case 10: return new float3(0.86f, 0.88f, 0.90f);  // peak snow
                case 11: return new float3(0.45f, 0.16f, 0.07f);  // lava fields
                case 12: return new float3(0.30f, 0.29f, 0.28f);  // ash
                default: return new float3(0.4f, 0.4f, 0.4f);
            }
        }

        float3 HexColor(int i)
        {
            var c = BiomeColor(Biome[i]);
            byte f = GeoFlags[i];
            if ((f & 32) != 0) c = math.lerp(c, new float3(0.3f, 0.29f, 0.28f), 0.6f);   // ash fall
            if ((f & 16) != 0) c = math.lerp(c, new float3(0.6f, 0.52f, 0.36f), 0.4f);   // drought
            if ((f & 4) != 0) c *= new float3(0.92f, 0.95f, 0.88f);                       // volcanic soil
            // HILLS_MOUNTAINS (2026-11-19): impassable mountains read as such: snow caps their upper slopes well below the
            // general snow line (ShadeAt), so a range stands out as a pale wall from the strategic camera
            if (Biome[i] == 9) c = math.lerp(c, new float3(.86f, .88f, .90f), math.saturate((Height[i] - 2.5f) * .8f));
            c = LookGround(Biome[i], c);   // R13: the biome's palette
            float n = Hash(i, Seed) - 0.5f;
            return c * (1f + n * .025f);
        }

        /// <summary>Biome material weights of hex i (world round 3): x desert, y tundra, z marsh, one-hot; blended across
        /// hex edges exactly like the colour, so Terrain.shader fades the sand, moss and peat materials in at the borders.
        /// R13: w lying snow; and the map's biome look spreads them: a rocky desert lays sand and gravel over its plains and
        /// grassland, a boreal map snow (in large patches, Terrain.shader) and some tundra moss over its open land.</summary>
        float4 HexBiome(int i)
        {
            int b = Biome[i];
            var w = new float4(b == 5 ? 1 : 0, b == 6 ? 1 : 0, b == 7 ? 1 : 0, 0);
            if (Look == BiomeLook.Desert)
                w.x = b == 5 ? 1f : b == 3 ? .72f : b == 2 ? .5f : b == 8 ? .4f : b == 4 ? .22f : b == 12 ? .3f : 0f;
            else if (Look == BiomeLook.Boreal)
            {
                w.y = b == 6 ? 1f : b == 3 ? .45f : b == 2 ? .3f : b == 8 ? .35f : 0f;
                w.w = b == 6 ? 1f : b == 3 ? .78f : b == 8 ? .72f : b == 2 ? .58f : b == 9 ? .6f : b == 4 ? .55f : b == 7 ? .25f : 0f;   // fb/forestfloor: the woods hold snow like the open ground (was .4: a dark floor under the spruce)
            }
            else if (Look == BiomeLook.Highland) w.w = b == 9 ? .35f : 0f;
            return w;
        }

        static Color32 PackBiome(float4 w) => Pack(w.xyz, w.w);

        static Color32 Pack(float3 c, float a)
        {
            c = math.saturate(c);
            return new Color32((byte)(c.x * 255f), (byte)(c.y * 255f), (byte)(c.z * 255f), (byte)(math.saturate(a) * 255f));
        }

        // The ground normal: the local gradient (+-0.1) blended with a wider one (+-0.4, about two mesh steps). The local one
        // alone followed each sector crease of the height field, so the coarse far mesh (7 vertices a hex) and steep ground
        // lit as hard polygon facets (art review 2026-12-23: cliff shading). The blend keeps small relief, smooths the creases.
        float3 Normal(in TerrainView v, float x, float z)
        {
            const float e = 0.1f, w = 0.4f;
            float hx = v.GroundHeight(x + e, z) - v.GroundHeight(x - e, z);
            float hz = v.GroundHeight(x, z + e) - v.GroundHeight(x, z - e);
            float wx = v.GroundHeight(x + w, z) - v.GroundHeight(x - w, z);
            float wz = v.GroundHeight(x, z + w) - v.GroundHeight(x, z - w);
            float sx = .4f * hx / (2f * e) + .6f * wx / (2f * w), sz = .4f * hz / (2f * e) + .6f * wz / (2f * w);
            return math.normalize(new float3(-sx, 1f, sz));   // map gradient, mirrored into Unity space
        }

        /// <summary>
        /// The vertex colour: snow on high ground over the base colour. Alpha (Terrain.shader): 0 sea or lake floor (no slope
        /// rock, no ground relief), 1 dry land; shoreline lane (2026-12-22): .5..1 land in the wet band above the waterline
        /// (wetness = (1 - a) * 2). The beach sand comes from the coast field (CoastShade), no longer from the absolute
        /// height, which drew sand on every low hex as a hex-edged patch.
        /// </summary>
        Color32 ShadeAt(float3 baseColor, float y, float alpha)
        {
            float snow = math.saturate((y - 4.1f) * 1.2f);
            float3 c = math.lerp(baseColor, new float3(0.9f, 0.92f, 0.94f), snow);
            return Pack(c, alpha);
        }

        /// <summary>Support of the colour and biome-material blur (world units; the hex spacing is √3).</summary>
        const float AttrRadius = 2.3f;

        /// <summary>
        /// Shoreline lane (2026-12-22): the ground colour and biome material weights at a map point (x, z) of hex tile: the
        /// hex attributes of the hex, its ring and the ring beyond blended by a compact kernel (2.3) at a domain-warped point,
        /// so sand, marsh, tundra, snow and the ground palette meet in soft, wandering patches instead of meeting along the
        /// hex edges (the sector-mean blend drew every patch as a hexagon). One continuous function of the position: shared
        /// vertices of neighbouring hexes and chunks get the same values.
        /// </summary>
        void BlurAttrs(in TerrainView v, int tile, float x, float z, out float3 col, out float4 bio)
        {
            int* ring = stackalloc int[19];
            v.Ring2(tile, ring);
            v.CoastWarp(x + 37.7f, z - 21.3f, out float wx, out float wz);
            float qx = x + wx * .8f, qz = z + wz * .8f;
            const float invR2 = 1f / (AttrRadius * AttrRadius);
            float3 c = 0; float4 b = 0; float sw = 0;
            for (int n = 0; n < 19; n++)
            {
                int h = ring[n];
                if (h < 0 || Known[h] == 0) continue;
                float dx = HexMath.DxWrap(qx, HexMath.CenterX(h, W), Period, WrapFlag != 0), dz = HexMath.CenterZ(h, W) - qz;
                float r2 = (dx * dx + dz * dz) * invR2;
                if (r2 >= 1f) continue;
                float k = 1f - r2; k = k * k * k;
                c += HexColor(h) * k; b += HexBiome(h) * k; sw += k;
            }
            if (sw <= 0f) { col = HexColor(tile); bio = HexBiome(tile); return; }
            col = c / sw; bio = b / sw;
        }

        /// <summary>foliage round 2: the wood attributes of hex h (TerrainVertex.Wood): cover .55 at a wood's edge to 1 inside it
        /// (by wooded neighbours), its dense core, whether its grove has turned (autumn maps, as TreeColor) and its conifer share.</summary>
        float4 HexWood(int h)
        {
            if (Foliage2 == 0 || !Wooded(h)) return 0;
            int wooded = 0;
            for (int d = 0; d < 6; d++) { int n = Nb[h * 6 + d]; if (n < 0 || Known[n] == 0 || Wooded(n)) wooded++; }
            float cover = (.55f + .45f * (wooded / 6f)) * (Biome[h] == 4 || WasWood(h) ? 1f : .6f);
            float dense = Biome[h] == 4 && Dense != null && Dense[h] != 0 || WasWood(h) && (WoodMem[h] & 2) != 0 ? 1f : 0f;
            float cx = HexMath.CenterX(h, W), cz = HexMath.CenterZ(h, W);
            int groveId = (int)math.floor(cx / 12f) + (int)math.floor(cz / 12f) * 4099;
            float turned = Look == BiomeLook.Autumn && Season != 1 && Season != 2 ? (Hash(groveId, Seed + 11) < .56f ? .85f : .12f) : Season == 1 ? .8f : 0f;
            float conifer = Look == BiomeLook.Boreal ? .88f : Look == BiomeLook.Desert ? .6f : (Biome[h] == 4 || WasWood(h)) && Hash(h, Seed + 9) < .3f ? 1f : 0f;
            return new float4(cover, dense, turned * (1f - conifer * .8f), conifer);
        }

        /// <summary>foliage round 2: the wood attributes at map point (x, z) of hex tile, blended over a short support (1.25: the
        /// hex and the border with its neighbours) so the forest-floor and canopy tint follow the wood, not the open ground beside it.</summary>
        float4 WoodAt(in TerrainView v, int tile, float x, float z)
        {
            if (Foliage2 == 0) return 0;
            int* ring = stackalloc int[19];
            v.Ring2(tile, ring);
            v.CoastWarp(x + 37.7f, z - 21.3f, out float wx, out float wz);
            float qx = x + wx * .35f, qz = z + wz * .35f;
            const float invR2 = 1f / (1.25f * 1.25f);
            float4 acc = 0; float sw = 0;
            for (int n = 0; n < 7; n++)
            {
                int h = ring[n];
                if (h < 0 || Known[h] == 0) continue;
                float dx = HexMath.DxWrap(qx, HexMath.CenterX(h, W), Period, WrapFlag != 0), dz = HexMath.CenterZ(h, W) - qz;
                float r2 = (dx * dx + dz * dz) * invR2;
                if (r2 >= 1f) continue;
                float k = 1f - r2; k = k * k;
                acc += HexWood(h) * k; sw += k;
            }
            return sw > 0f ? acc / sw : HexWood(tile);
        }
        static Color32 PackWood(float4 w) => Pack(w.xyz, w.w);

        /// <summary>The map's beach: pale sand on temperate and autumn coasts, ochre in the rocky desert, grey shingle in the boreal north, mud in the wetland.</summary>
        float3 BeachColor() => Look == BiomeLook.Desert ? new float3(.78f, .66f, .47f) : Look == BiomeLook.Boreal ? new float3(.55f, .55f, .52f)
            : Look == BiomeLook.Wetland ? new float3(.50f, .48f, .40f) : Look == BiomeLook.Highland ? new float3(.60f, .58f, .52f) : new float3(.72f, .66f, .51f);

        float PNoise(float x, float z, float frequency, float offset)
        {
            int cells = math.max(4, (int)math.round(Period * frequency));
            float scale = cells / Period;
            return TerrainView.PeriodicNoise(x * scale + offset, z * scale - offset * .7f, cells);
        }

        /// <summary>
        /// Shoreline lane (2026-12-22): the coast's surface at a point of shore hex tile, at drawn height y: from the same coast
        /// field as the drawn waterline (TerrainView.CoastField). Under the water a sandy shelf darkening to the sea floor; above
        /// it a beach of the map's sand in a band of height over the water (wider on a low coast, a thin strand under a cliff),
        /// its inland edge frayed by noise, and the wet band at the waterline (carried in the alpha: Terrain.shader darkens and
        /// glosses it). The sand rides the desert-sand material weight, so it gets that material's grain. Returns the alpha.
        /// </summary>
        float CoastShade(in TerrainView v, int tile, float x, float z, float y, ref float3 col, ref float4 bio)
        {
            float s = v.CoastField(tile, x, z, out float level, out float rise, out _);
            if (level <= TerrainView.NoWater * .5f) return v.IsSea(tile) ? 0f : 1f;
            float h = y - level;
            float n1 = PNoise(x, z, .9f, 3.7f), n2 = PNoise(x, z, 2.6f, 9.1f);
            float3 sand = BeachColor() * (.94f + n2 * .12f);
            // beach lane (2026-12-23): the wet band, a band of the smooth coast field round its zero line (the drawn waterline),
            // on both sides of it: wet sand above the water, and the same darker sand under the shallow water, so the clear
            // shallows show no pale strip beyond a dark one. It was a shader darkening of the drawn height's sign (h < .03 to
            // .055 above the water, nothing under it): on a broad low beach the coast shaping holds the ground at its floor
            // just over the water, so wet or dry was decided by millimetres of mesh height and ended at the first vertex under
            // the water, a dark straight-sided strip with the triangles' teeth along it. Linear in the field (no narrow ramp
            // per vertex), so it interpolates smoothly across the refined triangles.
            float wet = math.saturate(1f - math.abs(s) / (.30f + .10f * n2));
            float darken = 1f - .26f * wet;
            if (h < 0f) { col = UnderwaterColor(h, n2, out bio) * darken; return 0f; }
            // (soft ramps: a weight that jumps within one triangle of the refined grid draws that triangle's straight edges)
            // (the ramps span two or more cells of the refined grid; Terrain.shader turns the soft weight into a crisp, frayed edge)
            // beach (2026-12-23): the sand's inland edge is a contour of the smooth coast field. It was the drawn height over the
            // water (h < .16): the ground there is the hex sectors' flat triangles, so the edge ran in straight segments, and the
            // half-blended strip along it read as a dark sawtooth. The width the height test gave survives: the beach profile
            // rises about (.10 + .55 rise) per unit of field (TerrainView.CoastGround), so the sand reaches the field value where
            // the profile is .16 over the water: wide on a low coast, a thin strand under high land. rise is itself a smooth blur.
            float edge = math.min(1.15f, (.16f + .07f * n1) / (.10f + .55f * math.min(rise, 2f)));
            float beach = 1f - math.smoothstep(edge * .3f, edge, s + (n1 - .5f) * .35f * math.min(1f, edge * 1.5f));
            // never on ground left well above the water (where the zone eases back to the hex heights): a soft, wide cap
            beach *= 1f - math.smoothstep(.3f, .8f, h);
            // and out before the inland hexes, which are never coast-shaded (exactly 0 on their edges: no cut there)
            beach *= v.SmoothCoastZone(tile, x, z);
            col = math.lerp(col, sand, beach) * darken;
            bio.x = math.max(bio.x, beach * .9f);
            bio.yz *= 1f - beach;
            bio.w *= 1f - math.max(beach * .6f, wet);
            return 1f - wet * .5f;
        }

        /// <summary>The bed under standing water at depth -h: a sandy shelf darkening to the sea floor. Every water vertex uses
        /// it (shore or not), so an open-water hex never shows its own biome colour as a hexagon through the clear water.</summary>
        float3 UnderwaterColor(float h, float n2, out float4 bio)
        {
            float3 sand = BeachColor() * (.94f + n2 * .12f);
            float shelf = math.smoothstep(0f, .14f, -h), deep = math.smoothstep(.08f, .55f, -h);
            bio = new float4((1f - shelf) * .9f, 0, 0, 0);   // beach lane: the beach's sand weight (.9) at the waterline
            // (beach lane: the beach's own sand at the waterline, the cooler wet tint only a few centimetres down: no step there)
            float3 bed = math.lerp(sand, sand * new float3(.88f, .90f, .86f), math.smoothstep(0f, .06f, -h));
            return math.lerp(math.lerp(bed, BiomeColor(1), shelf), BiomeColor(0), deep);
        }

        /// <summary>A vertex of an open-water hex (sea or lake, no shore): the bed colour at its depth under the hex's water,
        /// and whether it is under water (vertex alpha 0: no slope rock or ground relief, as on the shore hexes' bed).</summary>
        bool FloorShade(int i, float x, float z, float y, ref float3 col, ref float4 bio)
        {
            float level = WaterLevelFor(i);
            if (level <= TerrainView.NoWater * .5f || y >= level) return false;
            col = UnderwaterColor(y - level, PNoise(x, z, 2.6f, 9.1f), out bio);
            return true;
        }

        /// <summary>Whether a plant or tree at drawn height y in hex i would stand in the water or on the beach (margin over the water).</summary>
        static bool AtWater(in TerrainView v, int i, float y, float margin) => v.HasShore(i) && y < v.NearWaterLevel(i) + margin;

        /// <summary>
        /// The water surface over hex i: its own sea or lake level, or (a shore hex) the highest level of a
        /// neighbouring sea or lake. Water drawn over the shore is hidden wherever the ground rises above
        /// it, so the coastline is the true intersection of terrain and water, not a hex outline.
        /// </summary>
        float WaterLevelFor(int i)
        {
            if (Water[i] > TerrainView.NoWater * 0.5f) return Water[i];
            float best = TerrainView.NoWater;
            for (int d = 0; d < 6; d++)
            {
                int n = Nb[i * 6 + d];
                if (n >= 0 && Known[n] != 0 && Water[n] > best) best = Water[n];
            }
            return best;
        }

        void WaterVertex(ref NativeArray<TerrainVertex> wv, ref int vw, in TerrainView v, float level, float x, float z)
        {
            float depth = StandingDepth(v, level, x, z);
            wv[vw++] = new TerrainVertex { Position = new float3(x - OriginX, level, -z), Normal = new float3(0, 1, 0), Color = Pack(new float3(0, 1, 1), depth / 0.9f) };
        }

        static float StandingDepth(in TerrainView view, float level, float x, float z)
        {
            // Outer hex corners can round just beyond the finite map. The generic terrain
            // query returns zero there; treating that as a seabed clipped away the last
            // water triangles and exposed a bright zigzag against the ocean horizon.
            int tile = HexMath.TileAt(x, z, view.W, view.H, view.Wrap != 0);
            return tile < 0 ? .9f : level - view.GroundHeight(x, z);
        }

        // Clip each water triangle to the actual terrain intersection before upload.
        // This works for procedural draws, offscreen cameras and all graphics presets;
        // it does not depend on Unity including procedural terrain in a depth prepass.
        /// <summary>Each water hex is drawn this much larger than its hex about its centre (no seam between hexes or chunks).</summary>
        const float WaterOverlap = 1.002f;

        void WaterTriangle(ref NativeArray<TerrainVertex> vertices, ref NativeArray<uint> indices,
            ref int vi, ref int ii, in TerrainView view, float level, float2 a, float2 b, float2 c)
        {
            float3* input = stackalloc float3[3];
            float3* clipped = stackalloc float3[4];
            input[0] = new float3(a, StandingDepth(view, level, a.x, a.y));
            input[1] = new float3(b, StandingDepth(view, level, b.x, b.y));
            input[2] = new float3(c, StandingDepth(view, level, c.x, c.y));
            int count = 0;
            for (int edge = 0; edge < 3; edge++)
            {
                var p = input[edge]; var q = input[(edge + 1) % 3];
                bool inside = p.z > 0, nextInside = q.z > 0;
                if (inside) clipped[count++] = p;
                if (inside != nextInside) clipped[count++] = math.lerp(p, q, p.z / (p.z - q.z));
            }
            for (int k = 1; k + 1 < count; k++) for (int corner = 0; corner < 3; corner++)
            {
                var p = clipped[corner == 0 ? 0 : corner == 1 ? k : k + 1];
                vertices[vi] = new TerrainVertex { Position = new float3(p.x - OriginX, level, -p.y),
                    Normal = new float3(0, 1, 0), Color = Pack(new float3(0, 1, 1), p.z / .9f) };
                indices[ii++] = (uint)vi++;
            }
        }

        /// <summary>A river, or a headwater stream (geo flag bit 7), with a downstream direction.</summary>
        bool IsChannel(int i) => i >= 0 && Known[i] != 0 && (GeoFlags[i] & 1) != 0
            && (Geo[i * 6 + 5] & 7) > 0 && (GeoFlags[i] & 2) == 0;

        /// <summary>A hex on a river, or beside a river or a blocked hex in this chunk (road, town, building): where poplars line the way.</summary>
        bool LinedHex(int i)
        {
            if (IsChannel(i)) return true;
            int n0 = Cy * Cs, q0 = Cx * Cs;
            for (int d = 0; d < 6; d++)
            {
                int n = Nb[i * 6 + d];
                if (n < 0) continue;
                if (IsChannel(n)) return true;
                int lr = n / W - n0, lq = n % W - q0;
                if (lr >= 0 && lr < Cs && lq >= 0 && lq < Cs && (Blocked[lr * Cs + lq] & TreeBlockBits) != 0) return true;
            }
            return false;
        }

        /// <summary>
        /// The species of a non-conifer tree (deterministic per hex and slot): 0 broadleaf, 2 oak, 3 poplar. Poplars line
        /// rivers, roads and settlements and stand in marsh; oaks fill open meadow and form stands in woods; broadleaf
        /// stays the woodland tree and fills dense forest alone.
        /// </summary>
        int BroadleafSpecies(int i, int t, int b, bool dense, bool lined)
        {
            if (dense || Species == 0) return 0;
            float stand = Hash(i, Seed + 41), pick = Hash(i * 37 + t, Seed + 42);
            if ((Species & 2) != 0 && (lined && pick < .65f || b == 7 && pick < .5f)) return 3;
            if ((Species & 1) != 0 && ((b == 2 || b == 3) && pick < .7f || b == 4 && stand < .2f && pick < .6f)) return 2;
            return 0;
        }

        /// <summary>R13: the biome look's ground palette (hex colour before shading): a rocky desert's gravel, ochre sand and red
        /// rock; a boreal map's cold grey-green, pale snowfields and needle floor; autumn's olive-gold grass and leaf litter. fb/forestfloor
        /// (2026-12-26): every wood's floor sits close to its grass in value and hue (the trees mark the forest from high up).</summary>
        float3 LookGround(int b, float3 c)
        {
            switch (Look)
            {
                case BiomeLook.Desert:
                    return b == 2 ? new float3(.60f, .54f, .40f) : b == 3 ? new float3(.67f, .58f, .42f) : b == 4 ? new float3(.58f, .52f, .38f)
                        : b == 5 ? new float3(.76f, .62f, .42f) : b == 8 ? new float3(.60f, .50f, .38f) : b == 9 ? new float3(.56f, .46f, .38f)
                        : b == 7 ? new float3(.47f, .47f, .36f) : c;
                case BiomeLook.Boreal:
                    return b == 2 ? new float3(.44f, .48f, .41f) : b == 3 ? new float3(.54f, .55f, .50f) : b == 4 ? new float3(.42f, .46f, .38f)
                        : b == 6 ? new float3(.62f, .64f, .63f) : b == 8 ? new float3(.47f, .49f, .43f) : c;
                case BiomeLook.Autumn:
                    return b == 2 ? new float3(.49f, .50f, .36f) : b == 3 ? new float3(.55f, .52f, .38f) : b == 4 ? new float3(.48f, .48f, .34f)
                        : b == 8 ? new float3(.50f, .50f, .37f) : c;
                default: return c;
            }
        }

        /// <summary>A hex that grows a wood (for stand edges): forest, and on a boreal map the tundra's spruce stands.</summary>
        bool Wooded(int n) { int nb = Biome[n]; return nb == 4 || Look == BiomeLook.Boreal && nb == 6 || WasWood(n); }
        /// <summary>fb/treepass: a wood that burnt down and still stands, charred: the woods beside it do not move or shrink, nor does its floor change.</summary>
        bool WasWood(int n) => TreePass != 0 && WoodMem.Length > n && (WoodMem[n] & 1) != 0;

        /// <summary>
        /// R12 / R13: the trees of hex i. A forest is a dense stand (R12: 11-17 trees, about twice the former 5.5-9.5), fewer
        /// toward an open edge (by how many neighbours are wooded) so a wood ends in a thin fringe, and glades open where the
        /// gap noise dips. Elsewhere the groves of the former scatter. The biome look scales it: open, scrubby woodland in a
        /// rocky desert, large spruce stands across the boreal tundra, fuller groves on autumn grassland.
        /// </summary>
        float TreeCount(int i, int b, float cx, float cz, float grove)
        {
            float count = b == 4 ? 7.8f + grove * 4f :   // trees2: forests a little thinner (was 9.5 + 5 grove), so the ground shows between crowns
                 b == 6 ? 1.3f : b == 7 ? 2 : b == 8 ? 1 + grove * 2 : b == 9 ? .8f : b == 2 ? .12f + grove * 2.4f : b == 3 ? grove * 1.25f : 0;
            if (b == 4)
            {
                int wooded = 0;
                for (int d = 0; d < 6; d++) { int n = Nb[i * 6 + d]; if (n < 0 || Known[n] == 0 || Wooded(n)) wooded++; }
                count *= .42f + .58f * (wooded / 6f);
                // foliage2 (2026-12-23, user: "more dense forests"): a wood's interior a quarter fuller; its fringe stays thin, so
                // units at the edge stay in view (the open crowns keep the floor visible inside)
                if (Foliage2 != 0 && wooded == 6) count *= 1.25f;
                float glade = noise.snoise(new float2(cx, cz) * .21f + Seed * .017f + 31.7f);
                count *= math.lerp(.3f, 1f, math.smoothstep(-.8f, -.4f, glade));
            }
            switch (Look)
            {
                case BiomeLook.Desert: count *= b == 4 ? .35f : b == 2 ? .15f : b == 3 ? .08f : b == 8 ? .45f : b == 9 ? .5f : 1f; break;
                case BiomeLook.Boreal:
                    if (b == 6) count = grove > .3f ? 2f + grove * 10f : .4f;   // spruce stands in large patches across the snowfields
                    else if (b == 2 || b == 3) count = (b == 2 ? .3f : .1f) + grove * 3.4f;
                    else if (b == 4) count *= 1.1f;
                    else if (b == 8) count *= 1.4f;
                    break;
                case BiomeLook.Autumn: if (b == 2) count *= 1.3f; else if (b == 4) count *= 1.05f; break;
            }
            return count;
        }

        /// <summary>
        /// R12: where tree slot t of hex i stands. Outside woods a random point (exactly the former placement). In a wood the
        /// best of three candidates for the stand field: a clump noise (stands about 20 m across with gaps between them), less
        /// toward a sector edge that faces open ground, so the trees gather and draw back from the wood's edge.
        /// </summary>
        void TreePosition(int i, int t, int b, float cx, float cz, out float x, out float z)
        {
            bool stand = b == 4 || Look == BiomeLook.Boreal && b == 6;
            float best = float.MinValue; x = cx; z = cz;
            for (int c = 0; c < (stand ? 3 : 1); c++)
            {
                int slot = t + c * 101;
                int k = (int)(Hash(i * 13 + slot, Seed + 1) * 6) % 6, k2 = (k + 1) % 6;
                float u = Hash(i * 17 + slot, Seed + 2), w = Hash(i * 19 + slot, Seed + 3);
                if (u + w > 1f) { u = 1f - u; w = 1f - w; }
                u *= 0.9f; w *= 0.9f;
                float px = cx + u * HexMath.CornerX[k] + w * HexMath.CornerX[k2], pz = cz + u * HexMath.CornerZ[k] + w * HexMath.CornerZ[k2];
                if (!stand) { x = px; z = pz; return; }
                float clump = noise.snoise(new float2(px, pz) * 1.3f + Seed * .021f) * .5f + .5f;
                int n = Nb[i * 6 + HexMath.PosMod(1 - k, 6)];   // the neighbour across this sector's outer edge
                float open = n >= 0 && Known[n] != 0 && !Wooded(n) ? math.smoothstep(.3f, .85f, u + w) : 0f;
                float f = clump - open * 1.2f;
                if (f > best) { best = f; x = px; z = pz; }
            }
        }

        /// <summary>R13: the biome's conifer share: boreal woods are spruce with a few birches, a rocky desert's are pine and juniper
        /// among dusty scrub oak; elsewhere the former mix (a third of forest hexes conifer, all hill, fell and tundra trees).</summary>
        bool LookConifer(int i, int t, int b, bool conifer)
        {
            float h = Hash(i * 41 + t, Seed + 19);
            if (Look == BiomeLook.Boreal) return b == 7 ? h > .5f : h > .12f;
            if (Look == BiomeLook.Desert) return h < .6f;
            return conifer;
        }

        /// <summary>
        /// Foliage lane (2026-12-22): how close (x, z) in wood hex i lies to an edge facing open ground: 0 inside the wood, rising to
        /// 1 at such an edge. The wood's outer trees are made younger and lower by it (a mantle of smaller trees and shrubs).
        /// </summary>
        float EdgeOpen(int i, float x, float z, float cx, float cz)
        {
            float best = 0f;
            for (int k = 0; k < 6; k++)
            {
                int n = Nb[i * 6 + HexMath.PosMod(1 - k, 6)];   // the neighbour across sector k's outer edge (as TreePosition)
                if (n < 0 || Known[n] == 0 || Wooded(n)) continue;
                float mx = (HexMath.CornerX[k] + HexMath.CornerX[(k + 1) % 6]) * .5f, mz = (HexMath.CornerZ[k] + HexMath.CornerZ[(k + 1) % 6]) * .5f;
                float t = ((x - cx) * mx + (z - cz) * mz) / math.max(1e-4f, mx * mx + mz * mz);
                best = math.max(best, math.smoothstep(.35f, .95f, t));
            }
            return best;
        }

        /// <summary>
        /// fb/treelook: per tree a lean of up to about four degrees (most nearly upright), a few dead broadleaves in open woods and
        /// most broadleaves bare in winter (instance alpha -1: SE/Foliage drops their leaf cards, the impostor shows the bare set),
        /// and along a wood's open edge a sapling or shrub at the foot of some trees, so the forest has a skirt instead of a wall.
        /// </summary>
        void TreeVariety(in TerrainView v, int i, int t, int b, float x, float y, float z, float cx, float cz, float s, bool conifer, bool dense, float4 col, ref InstanceData inst, ref int understory)
        {
            float lh = Hash(i * 59 + t, Seed + 19), la = Hash(i * 61 + t, Seed + 20) * 6.283f;
            var axis = new float3(math.cos(la), 0, math.sin(la));
            var q = math.mul(quaternion.AxisAngle(axis, lh * lh * .075f), quaternion.RotateY(MapSpace.Yaw(Hash(i * 31 + t, Seed) * 6.283f)));
            float3 sc = new float3(math.length(new float3(inst.Row0.x, inst.Row1.x, inst.Row2.x)), math.length(new float3(inst.Row0.y, inst.Row1.y, inst.Row2.y)), math.length(new float3(inst.Row0.z, inst.Row1.z, inst.Row2.z)));
            if (!conifer && (Season == 2 ? Hash(i * 67 + t, Seed + 21) < .72f : !dense && Hash(i * 67 + t, Seed + 21) < .03f))
                col = new float4(.36f, .33f, .29f, -1f);   // bare (the bark keeps its own colour)
            inst = InstanceData.TRS(MapSpace.W(x, y - 0.01f, z), q, sc, col);
            if (b != 4 || dense || understory >= Understory.Length) return;
            float edge = EdgeOpen(i, x, z, cx, cz);
            float h = Hash(i * 71 + t, Seed + 22);
            if (edge < .35f || h > .6f) return;
            float a = Hash(i * 73 + t, Seed + 23) * 6.283f, rr = .10f + .12f * h;
            float sx = x + math.cos(a) * rr, sz = z + math.sin(a) * rr;
            float sy = v.GroundHeight(sx, sz);
            float k = .75f + Hash(i * 79 + t, Seed + 24) * .5f;
            Understory[understory++] = InstanceData.TRS(MapSpace.W(sx, sy - .004f, sz), MapSpace.Yaw(h * 41f), new float3(s * .52f, s * .44f, s * .52f) * k,
                TreePass != 0 && Season == 2 ? ShrubColor(i, 200 + t, h, dense) : WithSnow(new float4(.31f + h * .08f, .40f + h * .06f, .23f, 0)));
        }

        /// <summary>fb/treepass: the hex's lying-snow weight into a plant's instance alpha, in whole steps of 1/16: above the shrub
        /// variant (0-.8), below a bare tree's -1 (SE/Foliage SE_PlantSnow).</summary>
        float4 WithSnow(float4 col)
        {
            int k = TreePass == 0 ? 0 : (int)math.round(math.saturate(plantSnow) * 16f);
            if (k > 0) col.w = col.w < -.5f ? -1f - k : math.min(col.w, .9f) + k;
            return col;
        }

        /// <summary>fb/treepass: the colour of a turned tree, by species (0 broadleaf, 2 oak, 3 poplar): limes and maples gold, orange
        /// and red, oaks russet and brown gold, poplars and birches clear yellow; one in ten still green.</summary>
        float3 AutumnColor(int i, int t, int species, float3 green, float tone)
        {
            float pick = Hash(i * 43 + t, Seed + 14), h = Hash(i * 83 + t, Seed + 26);
            float3 c = species == 2 ? (pick < .45f ? new float3(.60f, .40f, .17f) : pick < .80f ? new float3(.66f, .49f, .19f) : new float3(.55f, .30f, .15f))
                : species == 3 || Look == BiomeLook.Boreal ? (pick < .75f ? new float3(.78f, .64f, .20f) : new float3(.68f, .60f, .24f))
                : pick < .36f + tone * .2f ? new float3(.76f, .58f, .18f) : pick < .72f + tone * .1f ? new float3(.76f, .42f, .14f) : new float3(.64f, .27f, .14f);
            return h > .90f ? math.lerp(green, c, .25f) : math.lerp(green, c, .72f + h * .22f);
        }

        /// <summary>fb/treepass: the instance alpha of a plant whose hex burnt out at `at` seconds (Time.time; -1000: before this client looked):
        /// 1100 + at + its shrub variant when leafy, -(1101 + at) when bare. What the front never reached inside the hex burns from then on (SE/Foliage SE_PlantFire).
        /// h (0..1, the plant's own): what is left standing when the hex burns out catches one after another over eight seconds.</summary>
        static float Burnt(float a, int at, float h) { if (at > 0) at += (int)(h * 8.99f); return a < -.5f ? -(1101f + at) : 1100f + at + math.frac(math.max(a, 0f)); }

        /// <summary>R13: tree size by biome look: scrubby in the rocky desert, tall spruce in the boreal woods.</summary>
        float LookTreeScale(int b) => Look == BiomeLook.Desert ? .76f : Look == BiomeLook.Boreal && (b == 4 || b == 6) ? 1.06f : 1f;

        /// <summary>
        /// The colour of tree t of hex i (instance tint over the leaf atlas). Ticket 4 seasons: summer as always; autumn turns
        /// most groves to rust and gold, winter leaves broadleaves bare and frosts the conifers, spring brings fresh green and
        /// blossom. R13 biome looks: an autumn map turns about two groves in five to gold, orange and maple red (a few trees in
        /// each still green, the conifers dark among them); boreal spruce is darker and bluer; desert pine and scrub dusty olive.
        /// R2: a broad tonal drift across the canopy (stands darker or lighter, warmer or cooler over a few hexes), so a forest
        /// seen from the strategic camera is never one flat green.
        /// </summary>
        float4 TreeColor(int i, int t, float cx, float cz, float g, bool conifer, bool dense, int species = 0)
        {
            int groveId = (int)math.floor(cx / 12f) + (int)math.floor(cz / 12f) * 4099;
            float groveHash = Hash(groveId, Seed + 11);
            float autumn = groveHash < (Season == 1 ? .8f : Look == BiomeLook.Autumn ? (Foliage2 != 0 ? .56f : .42f) : .055f) ? 1f : 0f;
            var col = conifer ? new float4(.26f + g * .04f, .35f + g * .05f, .25f, 0)
                : new float4(.36f + g * .07f + autumn * .14f, .44f + g * .06f - autumn * .04f, .29f + g * .025f, 0);
            if (Look == BiomeLook.Boreal && conifer) col.xyz = new float3(.19f + g * .03f, .27f + g * .04f, .22f + g * .02f);
            else if (Look == BiomeLook.Desert) col.xyz = conifer ? new float3(.31f + g * .04f, .34f + g * .04f, .23f) : new float3(.46f + g * .05f, .45f + g * .04f, .29f);
            if (TreePass != 0 && !conifer && Season != 2 && autumn > 0 && (Season == 1 || Look == BiomeLook.Autumn && Season == 0))
                col.xyz = AutumnColor(i, t, species, new float3(.36f + g * .07f, .44f + g * .06f, .29f), Hash(groveId, Seed + 15)) * (.92f + g * .16f);   // fb/treepass
            else if (Look == BiomeLook.Autumn && Season != 1 && Season != 2 && !conifer && autumn > 0)
            {
                float pick = Hash(i * 43 + t, Seed + 14), tone = Hash(groveId, Seed + 15);
                float3 turn = pick < .32f + tone * .2f ? new float3(.74f, .56f, .17f) : pick < .68f + tone * .1f ? new float3(.76f, .38f, .12f) : new float3(.63f, .17f, .10f);
                if (pick < .9f) col.xyz = math.lerp(col.xyz, turn * (.9f + g * .2f), .85f);
            }
            else if (Foliage2 != 0 && Look == BiomeLook.Autumn && Season != 1 && Season != 2 && !conifer && Hash(i * 47 + t, Seed + 16) < .24f)
                col.xyz = math.lerp(col.xyz, new float3(.70f, .58f, .20f), .5f);   // foliage2: a green grove on an autumn map has a few trees turning
            else if (Season == 1 && !conifer) col.xyz = math.lerp(col.xyz, new float3(.62f + g * .14f, .38f + g * .16f, .16f), .55f * autumn);
            else if (Season == 2) col.xyz = conifer ? math.lerp(col.xyz, new float3(.74f, .78f, .80f), .32f) : new float3(.40f + g * .05f, .35f + g * .04f, .30f);
            else if (Season == 3 && !conifer) col.xyz = groveHash < .12f ? new float3(.86f, .74f + g * .1f, .80f) : col.xyz * new float3(1.08f, 1.18f, .92f);
            if (dense) col.xyz *= .82f;   // dense forest reads darker at every zoom
            float drift = noise.snoise(new float2(cx, cz) * .06f + Seed * .009f + 7.1f);
            float warm = noise.snoise(new float2(cz, cx) * .045f + Seed * .011f - 3.3f);
            col.xyz *= (1f + drift * .10f) * new float3(1f + warm * .045f, 1f, 1f - warm * .05f);
            return col;
        }

        /// <summary>
        /// Decision 2026-12-19: the colour of a shrub (instance tint over the leaf atlas; see tools/blender/build_shrubs.py).
        /// Fresh green in summer, rust and gold in autumn (and in an autumn map's turned groves), brown-grey in a temperate
        /// winter, dusty sage in the rocky desert (ShrubDry), and near white on a boreal winter map, where ShrubSnow carries its
        /// own dark green and its snow in the vertex colour. Shaded darker under a dense canopy.
        /// </summary>
        float4 ShrubColor(int i, int t, float g, bool dense)
        {
            float3 c;
            if (Look == BiomeLook.Desert) c = new float3(.56f + g * .05f, .53f + g * .04f, .38f + g * .02f);
            else if (Look == BiomeLook.Boreal && Season == 2 && TreePass == 0) return new float4(.88f + g * .08f, .91f + g * .06f, .95f + g * .04f, 0);
            else
            {
                c = new float3(.34f + g * .07f, .44f + g * .06f, .27f + g * .03f);
                if (Look == BiomeLook.Boreal) c *= new float3(.86f, .9f, .92f);
                float h = Hash(i * 71 + t, Seed + 81);
                if (TreePass != 0 && (Season == 2 || Season == 1 || Look == BiomeLook.Autumn))
                {
                    // fb/treepass. Winter: half of them bare twigs, the rest evergreens (juniper, holly) and brown-leaved beech scrub.
                    // Autumn: hazel gold, bramble russet, spindle and dogwood crimson, some still green
                    float w = 0f, pick = Hash(i * 89 + t, Seed + 82);
                    if (Season == 2) { if (h < .52f) w = -1f; c = h < .52f ? new float3(.42f, .36f, .30f) : h < .84f ? new float3(.27f + g * .04f, .35f + g * .04f, .25f) : new float3(.46f, .36f, .24f); }
                    else if (h < (Season == 1 ? .82f : .5f)) c = math.lerp(c, pick < .42f ? new float3(.68f, .55f, .20f) : pick < .78f ? new float3(.64f, .40f, .17f) : new float3(.55f, .27f, .17f), .60f + g * .30f);
                    if (dense) c *= .8f;
                    return WithSnow(new float4(c, w));
                }
                if (Season == 1 || Look == BiomeLook.Autumn && h < .3f)
                    c = math.lerp(c, h < .5f ? new float3(.66f, .40f, .14f) : new float3(.62f, .52f, .20f), Season == 1 ? .6f : .75f);
                else if (Season == 2) c = new float3(.42f + g * .05f, .38f + g * .04f, .31f);
                else if (Season == 3) c *= new float3(1.06f, 1.14f, .94f);
            }
            if (dense) c *= .8f;
            // foliage round 2: a shrub variant for SE/Foliage (instance alpha): white blossom (hawthorn, elder), yellow (gorse,
            // broom), pink (heather, dog rose), or red-leaved (dogwood); most stay plain green. None in winter or the desert.
            float variant = 0f;
            if (Foliage2 != 0 && Season != 2 && Look != BiomeLook.Desert)
            {
                float vh = Hash(i * 151 + t, Seed + 125);
                bool spring = Season == 3;
                variant = vh < (spring ? .22f : .10f) ? .2f : vh < (spring ? .30f : .17f) ? .4f : vh < (spring ? .36f : .22f) ? .6f : vh < (Look == BiomeLook.Autumn || Season == 1 ? .40f : .29f) ? .8f : 0f;
                if (Look == BiomeLook.Boreal && variant > .1f && variant < .7f) variant = vh < .05f ? .6f : 0f;   // the north: a little heather only
            }
            if (TreePass != 0 && plantSnow > .2f) variant = 0f;   // fb/treepass: nothing flowers in the snow
            return WithSnow(new float4(c, variant));
        }

        /// <summary>
        /// Decision 2026-12-19 (user: "make sure world-gen is more dense"): shrubs in hex i, into the Understory batch (the
        /// Blender shrub). Scattered shrubs and scrub on open ground, gathered in thickets by a broad noise (many in the rocky
        /// desert's scrub, on wood edges and on boreal tundra), regrowth scrub on burnt ground; and hedgerows on fields: a line of
        /// shrubs (now and then a hedge tree) along the hex edges where a field boundary (a coarse cell grid, wobbled) or a road
        /// or town (a blocked neighbour) runs, so the open country reads as fields and lanes. Scenery only: nothing on the server,
        /// never on blocked tiles (roads, towns, building sites), river margins, craters or trench works.
        /// </summary>
        void PlaceShrubs(in TerrainView v, int i, int b, float cx, float cz, int gStage, bool gBurnt, int q0, int n0, int local, ref int understory, ref int treeA, bool gStand = false)
        {
            if (gStage == 1 && gBurnt && !gStand) return;   // ash (fb/treepass: a hex that burnt standing keeps its bushes, charred)
            float per = b == 2 ? .9f : b == 3 ? .7f : b == 7 ? 1.2f : b == 8 ? .8f : b == 5 ? .4f : b == 6 ? .5f : b == 12 ? .3f : 0f;
            if (b == 4)
            {
                int wooded = 0;
                for (int d = 0; d < 6; d++) { int n = Nb[i * 6 + d]; if (n < 0 || Known[n] == 0 || Wooded(n)) wooded++; }
                per = wooded < 6 ? 1.8f : .3f;   // a shrubby wood edge
            }
            if (Look == BiomeLook.Desert) per = b == 3 ? 1.7f : b == 2 ? 1.9f : b == 5 ? 1.1f : b == 8 ? 1.3f : b == 4 ? 2f : per;
            else if (Look == BiomeLook.Boreal && b == 6) per = 1.1f;
            if (gStage == 2) per += 1.5f;   // scrub coming back on felled or burnt ground
            float thicket = noise.snoise(new float2(cx, cz) * .23f + Seed * .023f + 5.3f) * .5f + .5f;
            float count = per * math.lerp(.25f, 1.9f, math.smoothstep(.3f, .8f, thicket)) * TreeDensity;
            int whole = (int)math.min(count, 6f);
            if (whole < 6 && Hash(i, Seed + 83) < count - whole) whole++;
            for (int t = 0; t < whole && understory < Understory.Length; t++)
            {
                int k = (int)(Hash(i * 89 + t, Seed + 84) * 6) % 6, k2 = (k + 1) % 6;
                float u = Hash(i * 97 + t, Seed + 85), w = Hash(i * 101 + t, Seed + 86);
                if (u + w > 1) { u = 1 - u; w = 1 - w; }
                float x = cx + u * HexMath.CornerX[k] + w * HexMath.CornerX[k2], z = cz + u * HexMath.CornerZ[k] + w * HexMath.CornerZ[k2];
                PutShrub(v, i, 40 + t, x, z, Hash(i * 103 + t, Seed + 87), 1f, ref understory);
            }
            // hedgerows: open fields only (no hedges in the desert; fewer on the boreal tundra)
            if (b != 2 && b != 3 || Look == BiomeLook.Desert || gStage != 0 && !(gStand && gStage == 1)) return;
            for (int k = 0; k < 6; k++)
            {
                int n = Nb[i * 6 + HexMath.PosMod(1 - k, 6)];
                if (n < 0 || Known[n] == 0) continue;
                int nq = n % W - q0, nr = n / W - n0;
                bool road = nq >= 0 && nq < Cs && nr >= 0 && nr < Cs && (Blocked[nr * Cs + nq] & TreeBlockBits) != 0;
                int nb = Biome[n];
                bool hedge;
                if (road) hedge = Hash(i * 7 + k, Seed + 88) < .45f;   // a hedge or tree line along the road (or a town's edge)
                else
                {
                    if (n < i || nb != 2 && nb != 3 && nb != 4) continue;   // each field edge once; fields meet fields or woods
                    float nx = HexMath.CenterX(n, W), nz = HexMath.CenterZ(n, W);
                    hedge = FieldOf(cx, cz) != FieldOf(nx, nz) && Hash(i * 11 + k, Seed + 89) < (Look == BiomeLook.Boreal ? .35f : .7f);
                }
                if (!hedge) continue;
                int k2 = (k + 1) % 6;
                float ax = cx + HexMath.CornerX[k] * .9f, az = cz + HexMath.CornerZ[k] * .9f, bx = cx + HexMath.CornerX[k2] * .9f, bz = cz + HexMath.CornerZ[k2] * .9f;
                for (int s = 0; s < 4 && understory < Understory.Length; s++)
                {
                    float f = (s + .5f) / 4f + (Hash(i * 13 + k * 4 + s, Seed + 90) - .5f) * .12f;
                    PutShrub(v, i, 60 + k * 4 + s, ax + (bx - ax) * f, az + (bz - az) * f, Hash(i * 17 + k * 4 + s, Seed + 91), 1.2f, ref understory);
                }
                // now and then a hedge tree, in tree slots 30 and 31 (the sticky scar bits the woods leave free)
                int slot = k < 3 ? 30 : 31;
                uint bit = StickyScars != 0 ? 1u << slot : 0u;
                if (Hash(i * 19 + k, Seed + 92) < .3f && treeA < TreesA.Length && (TreeScars[local] & bit) == 0)
                {
                    float x = (ax + bx) * .5f, z = (az + bz) * .5f;
                    if (OnChannel(i, x, z) || AtWater(v, i, v.GroundHeight(x, z), .06f)) continue;
                    if (math.abs(v.DamageHeight(i, x, z)) > .012f || v.OnTrenchWorks(i, x, z)) { TreeScars[local] |= bit; continue; }
                    float g = Hash(i * 23 + k, Seed + 93), sc = (.36f + g * .2f) * LookTreeScale(b);
                    float th = TreeHeight > 0 ? TreeHeight : 1f;
                    TreesA[treeA++] = InstanceData.TRS(MapSpace.W(x, v.GroundHeight(x, z) - .01f, z), MapSpace.Yaw(g * 6.283f), new float3(sc, sc * (.9f + g * .3f) * th, sc), TreeColor(i, slot, cx, cz, g, false, false));
                }
            }
        }

        /// <summary>A field of the hedged countryside: a coarse cell grid (about 7 x 6 units), its lines wobbled by noise.</summary>
        int FieldOf(float x, float z)
        {
            float wob = noise.snoise(new float2(x, z) * .09f + Seed * .007f) * 1.6f;
            return (int)math.floor((x + wob) / 7f) * 7919 + (int)math.floor((z - wob) / 6f);
        }

        /// <summary>
        /// foliage round 2 (2026-12-23): forest-floor undergrowth: fern and bramble clumps (F2_ShrubFern, about knee high:
        /// never over a man's head) through a wood, thickest along its edge facing open ground and in its dense core, a few in
        /// marsh. Seeded per hex like everything else here.
        /// </summary>
        void PlaceFloor(in TerrainView v, int i, int b, float cx, float cz, bool dense, ref int floor)
        {
            bool wood = Wooded(i);
            if (!wood && b != 7) return;
            if (TreePass != 0 && plantSnow > .12f) return;   // fb/treepass: no ferns where snow lies
            int wooded = 0;
            for (int d = 0; d < 6; d++) { int n = Nb[i * 6 + d]; if (n < 0 || Known[n] == 0 || Wooded(n)) wooded++; }
            float count = !wood ? 2f : dense ? 8f : wooded < 6 ? 6f + (6 - wooded) * .8f : 4f;
            if (Look == BiomeLook.Desert) count *= .3f;
            else if (Look == BiomeLook.Boreal || Season == 2) count *= .40f;
            count *= TreeDensity;
            int whole = (int)math.min(count, 12f);
            if (whole < 12 && Hash(i, Seed + 120) < count - whole) whole++;
            for (int t = 0; t < whole && floor < Floor.Length; t++)
            {
                int k = (int)(Hash(i * 131 + t, Seed + 121) * 6) % 6, k2 = (k + 1) % 6;
                float u = Hash(i * 137 + t, Seed + 122), w = Hash(i * 139 + t, Seed + 123);
                if (u + w > 1) { u = 1 - u; w = 1 - w; }
                // the edge: half of them pushed out toward the hex border, where the wood meets the field
                if (wooded < 6 && (t & 1) == 0) { float push = .35f + .5f * (u + w); u = math.min(u * (1f + push), .98f - w); }
                float x = cx + u * HexMath.CornerX[k] + w * HexMath.CornerX[k2], z = cz + u * HexMath.CornerZ[k] + w * HexMath.CornerZ[k2];
                if (OnChannel(i, x, z) || math.abs(v.DamageHeight(i, x, z)) > .01f || v.OnTrenchWorks(i, x, z) || InClearing(i, x, z)) continue;
                float y = v.GroundHeight(x, z);
                if (AtWater(v, i, y, .04f)) continue;
                float g = Hash(i * 149 + t, Seed + 124);
                float sc = (.10f + g * .06f) * (dense ? 1.1f : 1f);
                float3 c = new float3(.36f + g * .06f, .46f + g * .05f, .26f + g * .03f);
                if (Season == 1 || Look == BiomeLook.Autumn) c = math.lerp(c, new float3(.60f, .44f, .18f), Season == 1 ? .6f : .35f + g * .3f);   // bracken turning
                else if (Season == 2 || Look == BiomeLook.Boreal) c = new float3(.44f + g * .05f, .35f + g * .04f, .24f);   // dead winter bracken (boreal: through the lying snow)
                if (dense) c *= .85f;
                Floor[floor++] = InstanceData.TRS(MapSpace.W(x, y - .003f, z), MapSpace.Yaw(g * 6.283f + t), new float3(sc, sc * (.85f + g * .3f), sc), new float4(c, 0));
            }
        }

        void PutShrub(in TerrainView v, int i, int slot, float x, float z, float g, float big, ref int understory)
        {
            if (OnChannel(i, x, z) || math.abs(v.DamageHeight(i, x, z)) > .01f || v.OnTrenchWorks(i, x, z) || InClearing(i, x, z) || AtWater(v, i, v.GroundHeight(x, z), .045f)) return;
            float sc = (.13f + g * .11f) * big * (Look == BiomeLook.Desert ? .85f : 1f);
            Understory[understory++] = InstanceData.TRS(MapSpace.W(x, v.GroundHeight(x, z) - .004f, z), MapSpace.Yaw(g * 6.283f + slot), new float3(sc, sc * (.8f + g * .35f), sc), ShrubColor(i, slot, g, false));
        }

        /// <summary>
        /// R13: rock outcrops and scattered boulders in hex i. Most in the rocky desert (crags on its hills and fells, boulder
        /// fields on the gravel plains), granite erratics on boreal tundra, a few on hills and fells everywhere. They gather in
        /// outcrops where a broad noise rises, a stray boulder between. 1-3.5 m boulders, now and then an 8 m crag. Rocks are
        /// scenery: they never block movement, and they skip river margins, craters and trench works.
        /// </summary>
        void PlaceRocks(in TerrainView v, int i, int b, float cx, float cz, bool rockFree, ref int rocks, ref int outcrops, ref int screes)
        {
            // fb/citywalls (user: "have collisions on large rocks"): the crags and big boulders are the server's (staticObstacles.js,
            // sent in the welcome), which block ground movement; drawn first, at the server's place and size. The terrain adds
            // only the small boulders and scree, which units walk through.
            bool server = v.ServerRocks != 0 && v.Rocks != null;
            if (server && Rocks.IsCreated) ServerRockPieces(v, i, ref rocks, ref outcrops, ref screes);
            if (!rockFree) return;
            float per;
            switch (Look)
            {
                case BiomeLook.Desert: per = b == 5 ? .8f : b == 3 ? 1.1f : b == 2 ? .9f : b == 8 ? 3f : b == 9 ? 3.5f : b == 4 ? .6f : b == 12 ? 1.5f : 0f; break;
                case BiomeLook.Boreal: per = b == 6 ? 1.4f : b == 8 ? 1.6f : b == 9 ? 2.2f : b == 3 ? .5f : b == 2 ? .3f : b == 4 ? .3f : 0f; break;
                case BiomeLook.Highland: per = b == 8 ? 2f : b == 9 ? 2.6f : b == 2 || b == 3 ? .35f : 0f; break;
                default: per = b == 8 ? .45f : b == 9 ? 1.4f : b == 2 || b == 3 ? .14f : b == 4 ? .1f : 0f; break;   // 2026-12-19: stray boulders in the fields and woods
            }
            if (per <= 0f || !Rocks.IsCreated) return;
            int third = Rocks.Length / 3;
            float crop = noise.snoise(new float2(cx, cz) * .14f + Seed * .019f - 11.3f) * .5f + .5f;
            float count = per * math.lerp(.15f, 2.4f, math.smoothstep(.35f, .85f, crop)) * math.max(.5f, TreeDensity);
            int whole = (int)math.min(count, 8f);
            if (whole < 8 && Hash(i, Seed + 71) < count - whole) whole++;
            var tint = Look == BiomeLook.Desert ? new float4(.82f, .63f, .48f, 0) : Look == BiomeLook.Boreal ? new float4(.60f, .62f, .64f, 0) : new float4(.66f, .64f, .60f, 0);
            // foliage lane (2026-12-22): where the outcrop noise peaks on rocky ground, bedrock breaks the surface: a stratified
            // outcrop, the boulders gathered round it and scree spilled downhill of it. Elsewhere the boulders still gather
            // about one point of the hex (a cluster with strays), never an even scatter.
            bool crag = !server && crop > .58f && per >= .8f && Hash(i, Seed + 77) < .75f;
            float ox = cx, oz = cz;
            {
                int k = (int)(Hash(i * 71, Seed + 78) * 6) % 6, k2 = (k + 1) % 6;
                float u = Hash(i * 73, Seed + 79) * .55f, w = Hash(i * 75, Seed + 80) * .55f;
                ox = cx + u * HexMath.CornerX[k] + w * HexMath.CornerX[k2]; oz = cz + u * HexMath.CornerZ[k] + w * HexMath.CornerZ[k2];
            }
            if (crag && !OnChannel(i, ox, oz) && math.abs(v.DamageHeight(i, ox, oz)) <= .02f && !v.OnTrenchWorks(i, ox, oz) && outcrops < third)
            {
                float h = Hash(i * 87, Seed + 81);
                float size = (.10f + h * .08f) * (b >= 9 ? 1.5f : b == 8 ? 1.2f : 1f);
                if (SitRock(v, i, ox, oz, size, h, .8f, new float3(1f), out var inst, out float3 down))
                {
                    var col = tint; col.xyz *= .86f + h * .18f;
                    inst.Color = col;
                    Rocks[third + outcrops++] = inst;
                    // scree below it: one or two spills on the downhill side
                    for (int sc = 0; sc < (b >= 8 ? 2 : 1) && screes < third; sc++)
                    {
                        float sa = (Hash(i * 91 + sc, Seed + 82) - .5f) * 1.6f;
                        float2 dir = math.normalizesafe(new float2(down.x, -down.z) + new float2(math.cos(sa), math.sin(sa)) * .6f, new float2(1, 0));
                        float d = size * (.75f + .35f * sc);
                        float sx = ox + dir.x * d, sz = oz + dir.y * d;
                        if (OnChannel(i, sx, sz) || v.OnTrenchWorks(i, sx, sz)) continue;
                        float ss = size * (.55f + Hash(i * 93 + sc, Seed + 83) * .3f);
                        if (SitRock(v, i, sx, sz, ss, Hash(i * 95 + sc, Seed + 84), 1f, new float3(1f), out var si, out _)) { si.Color = col * .97f; Rocks[third * 2 + screes++] = si; }
                    }
                }
            }
            for (int r = 0; r < whole; r++)
            {
                int k = (int)(Hash(i * 79 + r, Seed + 74) * 6) % 6, k2 = (k + 1) % 6;
                float u = Hash(i * 97 + r, Seed + 75), w = Hash(i * 101 + r, Seed + 76);
                if (u + w > 1f) { u = 1f - u; w = 1f - w; }
                float x = cx + u * HexMath.CornerX[k] + w * HexMath.CornerX[k2], z = cz + u * HexMath.CornerZ[k] + w * HexMath.CornerZ[k2];
                // two in three gather about the hex's rock point (the outcrop when there is one)
                if (Hash(i * 103 + r, Seed + 85) < .67f) { float g = crag ? .45f : .3f; x = ox + (x - cx) * g; z = oz + (z - cz) * g; }
                if (OnChannel(i, x, z) || math.abs(v.DamageHeight(i, x, z)) > .02f || v.OnTrenchWorks(i, x, z)) continue;
                float h = Hash(i * 83 + r, Seed + 72), big = Hash(i * 89 + r, Seed + 73);
                if (server && big > .84f) continue;   // fb/citywalls: big boulders come from the server
                float size = (.05f + h * .09f) * (big > .84f ? 2.2f : 1f) * (b >= 8 ? 1.25f : 1f);
                if (!SitRock(v, i, x, z, size, h + r, .6f, new float3(.8f + big * .5f, .6f + h * .6f, .8f + (1f - big) * .4f), out var inst, out _)) continue;
                var col = tint; col.xyz *= (.82f + big * .26f) * (.95f + h * .1f);
                inst.Color = col;
                if (rocks < third) Rocks[rocks++] = inst;
                // now and then a little scree at a big boulder's foot
                if (big > .84f && screes < third && SitRock(v, i, x + size * .7f, z - size * .3f, size * .5f, big, 1f, new float3(1f), out var s2, out _)) { s2.Color = col; Rocks[third * 2 + screes++] = s2; }
            }
        }

        /// <summary>
        /// fb/citywalls: hex i's server rocks (TerrainView.Rocks): an outcrop with scree below it, or a big boulder, as the
        /// terrain drew them before (same sizes and look), at the server's position so what is drawn is what blocks.
        /// </summary>
        void ServerRockPieces(in TerrainView v, int i, ref int rocks, ref int outcrops, ref int screes)
        {
            int third = Rocks.Length / 3;
            var tint = Look == BiomeLook.Desert ? new float4(.82f, .63f, .48f, 0) : Look == BiomeLook.Boreal ? new float4(.60f, .62f, .64f, 0) : new float4(.66f, .64f, .60f, 0);
            for (int s = 0; s < TerrainView.RockSlots; s++)
            {
                float* r = v.Rocks + (i * TerrainView.RockSlots + s) * 4;
                float size = r[2];
                if (size <= 0) continue;
                float x = r[0], z = r[1];
                int kind = (int)r[3] >> 8;
                float h = ((int)r[3] & 255) / 255f;
                if (kind == 1)
                {
                    if (outcrops >= third || !SitRock(v, i, x, z, size, h, .8f, new float3(1f), out var inst, out float3 down)) continue;
                    var col = tint; col.xyz *= .86f + h * .18f;
                    inst.Color = col;
                    Rocks[third + outcrops++] = inst;
                    for (int sc = 0; sc < 2 && screes < third; sc++)
                    {
                        float sa = (Hash(i * 91 + sc, Seed + 82) - .5f) * 1.6f;
                        float2 dir = math.normalizesafe(new float2(down.x, -down.z) + new float2(math.cos(sa), math.sin(sa)) * .6f, new float2(1, 0));
                        float d = size * (.75f + .35f * sc);
                        float sx = x + dir.x * d, sz = z + dir.y * d;
                        float ss = size * (.55f + Hash(i * 93 + sc, Seed + 83) * .3f);
                        if (SitRock(v, i, sx, sz, ss, Hash(i * 95 + sc, Seed + 84), 1f, new float3(1f), out var si, out _)) { si.Color = col * .97f; Rocks[third * 2 + screes++] = si; }
                    }
                }
                else
                {
                    if (rocks >= third || !SitRock(v, i, x, z, size, h, .6f, new float3(1.25f, .6f + h * .6f, .85f), out var inst, out _)) continue;
                    var col = tint; col.xyz *= 1.06f * (.95f + h * .1f);
                    inst.Color = col;
                    Rocks[rocks++] = inst;
                    if (screes < third && SitRock(v, i, x + size * .7f, z - size * .3f, size * .5f, h, 1f, new float3(1f), out var s2, out _)) { s2.Color = col; Rocks[third * 2 + screes++] = s2; }
                }
            }
        }

        /// <summary>
        /// Foliage lane (2026-12-22): a rock of the given size at map (x, z), seated IN the ground: tilted toward the slope under
        /// it (by <paramref name="follow"/>, 0..1), at the lowest ground under its footprint (the mesh reaches about a fifth of its
        /// height below its ground line, so no edge floats on a slope), turned by <paramref name="h"/>. False in the water or on
        /// the beach. <paramref name="down"/>: the downhill direction (Unity space).
        /// </summary>
        bool SitRock(in TerrainView v, int i, float x, float z, float size, float h, float follow, float3 stretch, out InstanceData inst, out float3 down)
        {
            inst = default; down = default;
            size *= 2f;   // the authored rocks are ~1 across (build_rocks.py); the sizes above are the old radius-1 boulder's
            float y = v.GroundHeight(x, z);
            if (AtWater(v, i, y, .004f)) return false;   // shoreline: rocks stay out of the water and off the beach
            float e = math.max(size * .5f, .02f);
            float hx0 = v.GroundHeight(x - e, z), hx1 = v.GroundHeight(x + e, z), hz0 = v.GroundHeight(x, z - e), hz1 = v.GroundHeight(x, z + e);
            float low = math.min(math.min(math.min(hx0, hx1), math.min(hz0, hz1)), y);
            // ground normal in Unity space (map z is Unity -z)
            var n = math.normalize(new float3(-(hx1 - hx0) / (2f * e), 1f, (hz1 - hz0) / (2f * e)));
            down = new float3(n.x, 0, n.z);
            var up = new float3(0, 1, 0);
            var tilt = math.normalize(math.lerp(up, n, follow));
            float3 axis = math.cross(up, tilt);
            float s = math.length(axis);
            var q = quaternion.RotateY(MapSpace.Yaw(h * 6.283f));
            if (s > 1e-4f) q = math.mul(quaternion.AxisAngle(axis / s, math.asin(math.min(1f, s))), q);
            inst = InstanceData.TRS(MapSpace.W(x, math.lerp(y, low, .7f) - size * .04f, z), q, size * stretch, new float4(1, 1, 1, 0));
            return true;
        }

        float2 ChannelDirection(int tile)
        {
            var center = new float2(HexMath.CenterX(tile, W), HexMath.CenterZ(tile, W));
            int flow = (Geo[tile * 6 + 5] & 7) - 1;   // low 3 bits: flow (the high bits are unused)
            if (flow < 0 || flow > 5) return new float2(1, 0);
            float2 ahead = center + new float2(HexMath.DirX[flow], HexMath.DirZ[flow]) * HexMath.Sqrt3;
            float2 behind = center;
            int biggest = -1;
            for (int d = 0; d < 6; d++)
            {
                int n = Nb[tile * 6 + d];
                if (!IsChannel(n) || (Geo[n * 6 + 5] & 7) - 1 != (d + 3) % 6 || Geo[n * 6 + 4] <= biggest) continue;
                biggest = Geo[n * 6 + 4];
                behind = center + new float2(HexMath.DirX[d], HexMath.DirZ[d]) * HexMath.Sqrt3;
            }
            return math.normalizesafe(ahead - behind, new float2(1, 0));
        }

        /// <summary>
        /// visfix (2026-12-19): the Hermite centreline of channel j's reach to its downstream hex, with j's centre in the
        /// image of refX. The ribbon mesh and the vegetation clearing (<see cref="OnChannel"/>) share it, so trees stay out
        /// of the water wherever the river bends.
        /// </summary>
        void ChannelSpline(int j, float refX, out float2 from, out float2 to, out float2 startTangent, out float2 endTangent)
        {
            float cx = refX + HexMath.DxWrap(refX, HexMath.CenterX(j, W), Period, WrapFlag != 0), cz = HexMath.CenterZ(j, W);
            int d = (Geo[j * 6 + 5] & 7) - 1;
            int nb = Nb[j * 6 + d];
            float tx = cx + HexMath.DirX[d] * HexMath.Sqrt3, tz = cz + HexMath.DirZ[d] * HexMath.Sqrt3;
            if (nb >= 0 && Known[nb] != 0) { tx = cx + HexMath.DxWrap(cx, HexMath.CenterX(nb, W), Period, WrapFlag != 0); tz = HexMath.CenterZ(nb, W); }
            from = new float2(cx, cz); to = new float2(tx, tz);
            float length = math.distance(from, to);
            startTangent = ChannelDirection(j) * length * .88f;
            endTangent = (IsChannel(nb) ? ChannelDirection(nb) : math.normalizesafe(to - from)) * length * .88f;
        }

        /// <summary>A point of a Hermite reach at t, with its unit direction.</summary>
        static float2 Hermite(float2 from, float2 to, float2 startTangent, float2 endTangent, float t, out float2 dir)
        {
            float t2 = t * t, t3 = t2 * t;
            var tangent = from * (6 * t2 - 6 * t) + startTangent * (3 * t2 - 4 * t + 1) + to * (-6 * t2 + 6 * t) + endTangent * (3 * t2 - 2 * t);
            dir = math.normalizesafe(tangent, new float2(1, 0));
            return from * (2 * t3 - 3 * t2 + 1) + startTangent * (t3 - 2 * t2 + t) + to * (-2 * t3 + 3 * t2) + endTangent * (t3 - t2);
        }

        /// <summary>
        /// visfix (2026-12-19, rivers looked like straight runs from hex to hex at battle zoom): the centreline swings across
        /// its own axis by a smooth vector field sampled on the map, so the meanders are continuous from reach to reach
        /// (two reaches meet at one point with one direction) and the river stops following the hex rows. The field is
        /// periodic with a wrapping world.
        /// </summary>
        float2 Meander(float2 p, float2 dir)
        {
            var across = new float2(-dir.y, dir.x);
            float k1 = MeanderFrequency(.71f), k2 = MeanderFrequency(.49f);
            var field = new float2(math.sin(p.x * k1 + math.sin(p.y * .53f) * 1.3f), math.sin(p.y * .67f + math.sin(p.x * k2 + 1.7f) * 1.3f));
            return across * math.dot(field, across) * .32f;
        }

        float MeanderFrequency(float k) => WrapFlag != 0 && Period > 1f
            ? 6.2831853f * math.max(1f, math.round(Period * k / 6.2831853f)) / Period : k;

        /// <summary>Whether p lies within reach of the drawn centreline of channel j between t0 and t1.</summary>
        bool NearReach(int j, float refX, float2 p, float reach, float t0, float t1)
        {
            ChannelSpline(j, refX, out var from, out var to, out var startTangent, out var endTangent);
            float2 previous = default;
            for (int s = 0; s <= 6; s++)
            {
                var q = Hermite(from, to, startTangent, endTangent, math.lerp(t0, t1, s / 6f), out var dir);
                q += Meander(q, dir);
                if (s > 0)
                {
                    var e = q - previous; float l = math.lengthsq(e);
                    float u = l > 1e-8f ? math.saturate(math.dot(p - previous, e) / l) : 0f;
                    if (math.distancesq(p, previous + e * u) < reach * reach) return true;
                }
                previous = q;
            }
            return false;
        }

        /// <summary>
        /// Half-width of the water ribbon. Rivers follow the server's navigation width (actionNavigation.riverAt:
        /// .12 + .049·log2(flow/42), at most .37) by flow bucket (terrainGeo: 1..4), so what looks like water is
        /// where wading slows units and deep rivers stop vehicles (2026-11-18: rivers were drawn at about half that).
        /// </summary>
        float ChannelWidth(int tile) => (GeoFlags[tile] & 1) != 0
            ? math.min(.33f, .13f + (math.max(1, Geo[tile * 6 + 4] >> 4) - 1) * .05f) : .04f;

        /// <summary>
        /// G2 (2026-12-18, dotted-river.jpg): the coarse LOD's ground at (x, z), the plane through hex t's centre and the two
        /// corners of the sector holding the point, exactly as the Lo mesh triangulates it. It ignores the carved channel,
        /// so far away it stands over a river ribbon laid on the detailed ground and hid all of it but a dash per hex.
        /// </summary>
        float CoarseHeight(in TerrainView v, float x, float z)
        {
            int t = HexMath.TileAt(x, z, W, H, WrapFlag != 0);
            if (t < 0 || Known[t] == 0) return float.MinValue;
            float dx = HexMath.DxWrap(HexMath.CenterX(t, W), x, Period, WrapFlag != 0), dz = z - HexMath.CenterZ(t, W);
            TerrainView.LocateSector(dx, dz, out int k, out float u, out float w);
            return Height[t] * (1 - u - w) + v.CornerHeight(t, k) * u + v.CornerHeight(t, (k + 1) % 6) * w;
        }

        /// <summary>
        /// How far a river ribbon vertex at (x, z) and height y must rise to clear the coarse LOD ground, packed for the
        /// water shader (TexCoord0.r, 0..RiverLiftRange): Water.shader lifts it by that much where the coarse LOD is drawn.
        /// A bank vertex also carries its outward direction (Unity xz, g and b as 0..1) and the ribbon's half width there
        /// (a, over 0...4; 0 marks the middle line), so the shader can hold a far ribbon at least a few pixels wide: a stream
        /// narrower than a pixel otherwise breaks into dashes under rasterisation alone.
        /// </summary>
        Color32 RiverLift(in TerrainView v, float x, float z, float y, float2 outward = default, float2 axis = default)
        {
            float lift = math.clamp(CoarseHeight(v, x, z) + .014f - y, 0f, RiverLiftRange);
            float halfWidth = math.length(outward);
            // 2026-12-19: the middle line carries the across axis too (a = 0 still marks it), so the far meander moves it with the banks
            float axisLength = math.length(axis);
            var dir = halfWidth > 1e-5f ? outward / halfWidth * .5f + .5f : axisLength > 1e-5f ? axis / axisLength * .5f + .5f : new float2(.5f, .5f);
            return new Color32((byte)math.round(lift / RiverLiftRange * 255f), (byte)math.round(dir.x * 255f), (byte)math.round(dir.y * 255f),
                (byte)math.round(math.saturate(halfWidth / .4f) * 255f));
        }

        /// <summary>The largest far-LOD lift a river vertex can carry (Water.shader _RiverLiftRange must match).</summary>
        const float RiverLiftRange = .6f;

        /// <summary>Whether (x, z) lies on (or at the wet margin of) river hex i's channel: no trees or plants there.</summary>
        bool OnChannel(int i, float x, float z)
        {
            if ((GeoFlags[i] & 1) == 0) return false;
            float cx = HexMath.CenterX(i, W), cz = HexMath.CenterZ(i, W);
            float reach = ChannelWidth(i) * 1.45f + .05f;
            var p = new float2(x, z); var c = new float2(cx, cz);
            if (math.distancesq(p, c) < reach * reach) return true;
            // visfix: along the drawn (curved, meandering) centreline: this hex's own reach as far as its downstream edge,
            // and the last half of every reach flowing in through an edge
            if (IsChannel(i) && NearReach(i, cx, p, reach, 0f, .56f)) return true;
            for (int d = 0; d < 6; d++)
            {
                int n = Nb[i * 6 + d];
                if (IsChannel(n) && (Geo[n * 6 + 5] & 7) - 1 == (d + 3) % 6 && NearReach(n, cx, p, reach, .44f, 1f)) return true;
            }
            return false;
        }

        bool HasChannelUpstream(int tile)
        {
            for (int d = 0; d < 6; d++)
            {
                int n = Nb[tile * 6 + d];
                if (IsChannel(n) && (Geo[n * 6 + 5] & 7) - 1 == (d + 3) % 6) return true;
            }
            return false;
        }

        void DamageVertex(ref NativeArray<TerrainVertex> vertices, ref NativeArray<uint> indices, ref int vi, ref int ii,
            in TerrainView view, int tile, float cx, float cz, float ax, float az, float bx, float bz, float2 uv, float3 color, bool sea,
            ref float3 min, ref float3 max)
        {
            float x = cx + uv.x * ax + uv.y * bx, z = cz + uv.x * az + uv.y * bz;
            float y = view.GroundHeight(x, z), depression = view.DamageHeight(tile, x, z);
            // Shell damage is not a smooth bowl: a jagged floor, a broken raised lip and thrown clods on top
            // of the shared crater datum (render-only relief, a few decimetres, so actors still stand true).
            float relief = CraterRelief(view, tile, x, z, out float scorch, out float spoil);
            y += relief;
            BlurAttrs(view, tile, x, z, out color, out var bio);
            // shoreline: the beach, the wet band and the shallow shelf from the coast field (the sea floor flag elsewhere)
            float alpha = sea ? 0f : 1f;
            if (view.HasShore(tile)) alpha = CoastShade(view, tile, x, z, y, ref color, ref bio);
            var pos = new float3(x - OriginX, y, -z);
            min = math.min(min, pos); max = math.max(max, pos);
            var soil = Biome[tile] >= 9 ? new float3(.30f, .28f, .25f) : new float3(.27f, .23f, .16f);
            if (view.Trenches != null)
            {
                // the turned-earth scar of a trench line: only along the line actually dug (its links and ends,
                // TerrainView.TrenchNearest), a little wider than the works, never running on past the last node
                float across = view.TrenchNearest(tile, x, z, out _, out _, out _, out _, out _, out _);
                if (across < .24f) color = math.lerp(color, soil * .72f, math.saturate((.24f - across) / .09f) * .82f);
            }
            var shaded = math.lerp(color, soil, math.saturate(math.abs(depression) * 28));
            if (scorch > 0 || spoil > 0)
            {
                // blackened, blast-burnt floor; turned subsoil (paler, redder) thrown over the lip in uneven sprays
                float grain = Hash((int)math.floor(x * 41f), (int)math.floor(z * 41f) + 977);
                shaded = math.lerp(shaded, soil * new float3(1.18f, 1.08f, .98f) * (.86f + grain * .3f), spoil * .7f);
                // burnt earth, not a black hole: a dark brown-grey that still reads as soil under any light
                shaded = math.lerp(shaded, soil * new float3(.62f, .58f, .56f) * (.85f + grain * .4f), scorch * .62f);
            }
            float3 normal = Normal(view, x, z);
            if (scorch > 0 || spoil > 0)
            {
                // the relief is finer than the ground normal's footprint: tilt the normal by its own slope
                const float e = .035f;
                float rx = CraterRelief(view, tile, x + e, z, out _, out _) - CraterRelief(view, tile, x - e, z, out _, out _);
                float rz = CraterRelief(view, tile, x, z + e, out _, out _) - CraterRelief(view, tile, x, z - e, out _, out _);
                normal = math.normalize(normal + new float3(-rx, 0, rz) * (1f / (2f * e)));
            }
            vertices[vi] = new TerrainVertex { Position = pos, Normal = normal, Color = ShadeAt(shaded, y, alpha), Biome = PackBiome(bio), Wood = sea ? default : PackWood(WoodAt(view, tile, x, z)) };
            indices[ii++] = (uint)vi++;
        }

        /// <summary>Lattice value noise in [0, 1) (deterministic, Burst-safe).</summary>
        static float ValueNoise(float x, float z, int seed)
        {
            int ix = (int)math.floor(x), iz = (int)math.floor(z);
            float fx = x - ix, fz = z - iz;
            fx = fx * fx * (3 - 2 * fx); fz = fz * fz * (3 - 2 * fz);
            float a = Hash(ix + seed * 7919, iz), b = Hash(ix + 1 + seed * 7919, iz);
            float c = Hash(ix + seed * 7919, iz + 1), d = Hash(ix + 1 + seed * 7919, iz + 1);
            return math.lerp(math.lerp(a, b, fx), math.lerp(c, d, fx), fz);
        }

        /// <summary>A hex (or its neighbour) holds a shell crater: its ground is tessellated finer.</summary>
        bool CraterHex(int tile)
        {
            if (ImpactCounts == null) return false;
            if (ImpactCounts[tile] != 0) return true;
            for (int d = 0; d < 6; d++) { int n = Nb[tile * 6 + d]; if (n >= 0 && ImpactCounts[n] != 0) return true; }
            return false;
        }

        /// <summary>
        /// Render relief added to the shared crater bowls (TerrainView.DamageHeight): a jagged, uneven floor, a
        /// raised lip broken into lobes and gaps, and lumps of thrown earth scattered beyond it. Also returns
        /// how scorched (floor) and how covered in thrown subsoil (lip and ejecta) the point is, for colour.
        /// </summary>
        internal static float CraterRelief(in TerrainView view, int tile, float x, float z, out float scorch, out float spoil)
        {
            scorch = 0; spoil = 0;
            if (view.ImpactCounts == null || view.Impacts == null) return 0;
            float relief = 0;
            for (int cell = -1; cell < 6; cell++)
            {
                int n = cell < 0 ? tile : view.Nb[tile * 6 + cell];
                if (n < 0 || view.ImpactCounts[n] == 0) continue;
                float dx = HexMath.DxWrap(HexMath.CenterX(n, view.W), x, view.Period, view.Wrap != 0), dz = z - HexMath.CenterZ(n, view.W);
                for (int k = 0; k < view.ImpactCounts[n]; k++)
                {
                    int index = (n * 6 + k) * 4;
                    float ox = dx - view.Impacts[index], oz = dz - view.Impacts[index + 1];
                    float radius = math.max(.05f, view.Impacts[index + 2]), depth = view.Impacts[index + 3];
                    float d = math.sqrt(ox * ox + oz * oz) / radius;
                    if (d >= 1.9f) continue;
                    float theta = math.atan2(oz, ox);
                    int seed = n * 6 + k;
                    float wx = x / radius, wz = z / radius;
                    // jagged floor: broken lumps and smaller pits across the bowl
                    float floorNoise = ValueNoise(wx * 4.2f, wz * 4.2f, seed) * .65f + ValueNoise(wx * 9.5f, wz * 9.5f, seed + 31) * .35f - .5f;
                    float inside = math.saturate(1f - d * d);
                    relief += depth * .42f * floorNoise * inside;
                    // the lip: raised in lobes, torn open in places
                    float lobes = .55f + .45f * math.sin(theta * 5f + seed * 1.7f) * math.cos(theta * 3f - seed);
                    float torn = ValueNoise(theta * 2.4f + seed * 3.1f, d * 3f, seed + 7);
                    float band = math.saturate(1f - math.abs(d - 1.05f) / .32f);
                    float lip = band * band * math.saturate(lobes * (.35f + torn * 1.1f));
                    relief += depth * .30f * lip;
                    // thrown clods: isolated bumps on a jittered lattice beyond the lip, thinning outward
                    float clodField = ValueNoise(wx * 7.5f, wz * 7.5f, seed + 53);
                    float reach = math.saturate((1.75f - d) / .6f) * math.saturate((d - .9f) / .15f);
                    float clod = math.saturate((clodField - .62f) / .2f) * reach;
                    relief += depth * .22f * clod;
                    // healing (server-replicated, encoded in the depth): the thrown spoil weathers away in the first
                    // half of the heal, the burnt floor fades with the bowl itself
                    float fresh = math.saturate(depth / (radius * TerrainView.ImpactDepthPerRadius));
                    scorch = math.max(scorch, math.saturate((1.02f - d) / .35f) * (.7f + .3f * torn) * fresh);
                    spoil = math.max(spoil, math.max(lip, clod * .8f + reach * .25f) * math.saturate(fresh * 2f - 1f));
                }
            }
            if (relief == 0f && scorch <= 0f && spoil <= 0f) return 0f;
            // fb/groundfix: no shell damage drawn on hard ground (a compound's paving, TerrainView.HardMask), as DamageHeight
            float hard = view.HardMask(tile, x, z);
            scorch *= hard; spoil *= hard;
            return relief * hard;
        }

        public void Execute()
        {
            var v = View;
            v.RidgeCache = null;   // the ridge cache belongs to the main thread; jobs compute the noise directly
            v.RidgeFilled = null;
            int n0 = Cy * Cs, q0 = Cx * Cs;
            int hexes = 0, damaged = 0, cratered = 0, water = 0, shoreWater = 0, rivers = 0, shore = 0;
            for (int lr = 0; lr < Cs; lr++)
                for (int lq = 0; lq < Cs; lq++)
                {
                    int q = q0 + lq, r = n0 + lr;
                    if (q >= W || r >= H) continue;
                    int i = r * W + q;
                    if (Known[i] == 0) continue;
                    hexes++;
                    // sized exactly as the refine test below (a building pad is refined too: without it the detailed
                    // buffer overflowed in chunks with many pads; scale pass 2026-11-20)
                    if (v.HasDamage(i) || v.HasShore(i) || v.HasPad(i)) { damaged++; if (CraterHex(i)) cratered++; }
                    if (v.HasShore(i)) shore++;
                    if (WaterLevelFor(i) > TerrainView.NoWater * 0.5f) { water++; if (v.HasShore(i)) shoreWater++; }
                    if (IsChannel(i)) rivers++;
                }
            float3 bmin = new float3(1e9f), bmax = new float3(-1e9f);

            // ---------------- detailed ground: 6 sectors × 7 points × 6 triangles per hex
            var hi = Meshes[0];
            // refined hexes: 36 sector triangles split 3x3 (972 vertices), or 4x4 around craters (1728)
            hi.SetVertexBufferParams((hexes - damaged) * 42 + (damaged - cratered) * 972 + cratered * 1728 + rivers * 52, Layout);
            hi.SetIndexBufferParams((hexes - damaged) * 108 + (damaged - cratered) * 972 + cratered * 1728 + rivers * 144, IndexFormat.UInt32);
            var hv = hi.GetVertexData<TerrainVertex>();
            var hix = hi.GetIndexData<uint>();
            var lo = Meshes[1];
            lo.SetVertexBufferParams((hexes - shore) * 7 + shore * 42, Layout);   // a shore hex keeps its sectors (shoreline)
            lo.SetIndexBufferParams((hexes - shore) * 18 + shore * 108, IndexFormat.UInt32);
            var lv = lo.GetVertexData<TerrainVertex>();
            var lix = lo.GetIndexData<uint>();
            int vh = 0, ih = 0, vl = 0, il = 0;
            float* h7 = stackalloc float[7];
            int treeA = 0, treeB = 0, treeC = 0, treeD = 0, grass = 0, understory = 0, rocks = 0, outcrops = 0, screes = 0, floor = 0;
            for (int lr = 0; lr < Cs; lr++)
                for (int lq = 0; lq < Cs; lq++)
                {
                    int q = q0 + lq, r = n0 + lr;
                    if (q >= W || r >= H) continue;
                    int i = r * W + q;
                    if (Known[i] == 0) continue;
                    float cx = HexMath.CenterX(i, W), cz = HexMath.CenterZ(i, W);
                    bool seaFloor = v.IsSea(i);
                    float3 own = HexColor(i);
                    bool refine = v.HasDamage(i) || v.HasShore(i) || v.HasPad(i);   // a building pad's terrace needs the finer mesh
                    int div = refine && CraterHex(i) ? 4 : 3;
                    float step = 1f / div;
                    for (int k = 0; k < 6; k++)
                    {
                        int k2 = (k + 1) % 6;
                        v.SectorHeights(i, k, h7);
                        float ax = HexMath.CornerX[k], az = HexMath.CornerZ[k], bx = HexMath.CornerX[k2], bz = HexMath.CornerZ[k2];
                        int baseV = vh;
                        if (refine)
                        {
                            // Dense geometry is limited to damage and banks. Units, streets and
                            // water sample this same surface, including the organic shoreline relief.
                            for (int tri = 0; tri < 6; tri++)
                            {
                                int a = TerrainView.SectorTris[tri * 3], middle = TerrainView.SectorTris[tri * 3 + 1], c = TerrainView.SectorTris[tri * 3 + 2];
                                float2 pa = new float2(TerrainView.SectorU[a], TerrainView.SectorV[a]);
                                float2 pb = new float2(TerrainView.SectorU[middle], TerrainView.SectorV[middle]);
                                float2 pc = new float2(TerrainView.SectorU[c], TerrainView.SectorV[c]);
                                for (int row = 0; row < div; row++) for (int column = 0; column < div - row; column++)
                                {
                                    float2 p0 = pa + (pb - pa) * (row * step) + (pc - pa) * (column * step);
                                    float2 p1 = p0 + (pb - pa) * step, p2 = p0 + (pc - pa) * step;
                                    DamageVertex(ref hv, ref hix, ref vh, ref ih, v, i, cx, cz, ax, az, bx, bz, p0, own, seaFloor, ref bmin, ref bmax);
                                    DamageVertex(ref hv, ref hix, ref vh, ref ih, v, i, cx, cz, ax, az, bx, bz, p1, own, seaFloor, ref bmin, ref bmax);
                                    DamageVertex(ref hv, ref hix, ref vh, ref ih, v, i, cx, cz, ax, az, bx, bz, p2, own, seaFloor, ref bmin, ref bmax);
                                    if (row + column >= div - 1) continue;
                                    float2 p3 = p1 + (pc - pa) * step;
                                    DamageVertex(ref hv, ref hix, ref vh, ref ih, v, i, cx, cz, ax, az, bx, bz, p1, own, seaFloor, ref bmin, ref bmax);
                                    DamageVertex(ref hv, ref hix, ref vh, ref ih, v, i, cx, cz, ax, az, bx, bz, p3, own, seaFloor, ref bmin, ref bmax);
                                    DamageVertex(ref hv, ref hix, ref vh, ref ih, v, i, cx, cz, ax, az, bx, bz, p2, own, seaFloor, ref bmin, ref bmax);
                                }
                            }
                            continue;
                        }
                        for (int p = 0; p < 7; p++)
                        {
                            float u = TerrainView.SectorU[p], w = TerrainView.SectorV[p];
                            float x = cx + u * ax + w * bx, z = cz + u * az + w * bz;
                            float y = h7[p];
                            // shoreline: blended attributes (BlurAttrs), not the per-hex sector means
                            BlurAttrs(v, i, x, z, out var col, out var bio);
                            bool under = FloorShade(i, x, z, y, ref col, ref bio) || seaFloor;
                            var pos = new float3(x - OriginX, y, -z);   // Unity world: map z mirrored (see Space)
                            bmin = math.min(bmin, pos); bmax = math.max(bmax, pos);
                            hv[vh++] = new TerrainVertex { Position = pos, Normal = Normal(v, x, z), Color = ShadeAt(col, y, under ? 0f : 1f), Biome = PackBiome(bio), Wood = under ? default : PackWood(WoodAt(v, i, x, z)) };
                        }
                        // SECTOR_TRIS winds counter-clockwise in the right-handed map; mirrored into Unity's
                        // left-handed world that is clockwise, Unity's front face, so the order is kept
                        for (int t = 0; t < 18; t++) hix[ih++] = (uint)(baseV + TerrainView.SectorTris[t]);
                    }
                    // coarse LOD: centre and the six corners
                    int baseL = vl;
                    if (v.HasShore(i))
                    {
                        // shoreline (2026-12-22): a shore hex keeps its whole sector triangulation on the drawn (coast field)
                        // ground, so the far coast is the same curved line as the near one, not the coarse hexagon. Points it
                        // shares with a non-shore hex (zone 0) take the coarse heights, so it meets the coarse hexes beside it.
                        for (int k = 0; k < 6; k++)
                        {
                            int k2 = (k + 1) % 6, sectorBase = vl;
                            for (int p = 0; p < 7; p++)
                            {
                                float u = TerrainView.SectorU[p], w = TerrainView.SectorV[p];
                                float x = cx + u * HexMath.CornerX[k] + w * HexMath.CornerX[k2], z = cz + u * HexMath.CornerZ[k] + w * HexMath.CornerZ[k2];
                                float y;
                                if ((p == 1 || p == 2 || p == 3) && v.CoastZone(i, k, u, w) <= 0f)
                                    y = p == 1 ? v.CornerHeight(i, k) : p == 2 ? v.CornerHeight(i, k2) : (v.CornerHeight(i, k) + v.CornerHeight(i, k2)) * .5f;
                                else y = v.GroundHeight(x, z);
                                BlurAttrs(v, i, x, z, out var col, out var bio);
                                float alpha = CoastShade(v, i, x, z, y, ref col, ref bio);
                                lv[vl++] = new TerrainVertex { Position = new float3(x - OriginX, y, -z), Normal = Normal(v, x, z), Color = ShadeAt(col, y, alpha), Biome = PackBiome(bio), Wood = PackWood(WoodAt(v, i, x, z)) };
                            }
                            for (int t = 0; t < 18; t++) lix[il++] = (uint)(sectorBase + TerrainView.SectorTris[t]);
                        }
                    }
                    else
                    {
                        BlurAttrs(v, i, cx, cz, out var ownCol, out var ownBio);
                        bool ownUnder = FloorShade(i, cx, cz, Height[i], ref ownCol, ref ownBio) || seaFloor;
                        lv[vl++] = new TerrainVertex { Position = new float3(cx - OriginX, Height[i], -cz), Normal = Normal(v, cx, cz), Color = ShadeAt(ownCol, Height[i], ownUnder ? 0f : 1f), Biome = PackBiome(ownBio), Wood = ownUnder ? default : PackWood(WoodAt(v, i, cx, cz)) };
                        for (int k = 0; k < 6; k++)
                        {
                            float x = cx + HexMath.CornerX[k], z = cz + HexMath.CornerZ[k];
                            float y = v.CornerHeight(i, k);
                            BlurAttrs(v, i, x, z, out var col, out var bio);
                            bool under = FloorShade(i, x, z, y, ref col, ref bio) || seaFloor;
                            lv[vl++] = new TerrainVertex { Position = new float3(x - OriginX, y, -z), Normal = Normal(v, x, z), Color = ShadeAt(col, y, under ? 0f : 1f), Biome = PackBiome(bio), Wood = under ? default : PackWood(WoodAt(v, i, x, z)) };
                        }
                        for (int k = 0; k < 6; k++)
                        {
                            lix[il++] = (uint)baseL;
                            lix[il++] = (uint)(baseL + 1 + k);
                            lix[il++] = (uint)(baseL + 1 + (k + 1) % 6);
                        }
                    }
                    // trees
                    if (seaFloor || v.IsLake(i)) continue;
                    // fb/citywalls: a server rock blocks movement even where no trees grow (a plaza's edge), so it is drawn there too
                    if ((Blocked[lr * Cs + lq] & TreeBlockBits) != 0) { if (v.ServerRocks != 0) PlaceRocks(v, i, Biome[i], cx, cz, false, ref rocks, ref outcrops, ref screes); continue; }
                    int b = Biome[i];
                    plantSnow = 0f;   // fb/treepass
                    if (TreePass != 0 && (Look == BiomeLook.Boreal || Look == BiomeLook.Highland)) { BlurAttrs(v, i, cx, cz, out _, out var snowBio); plantSnow = snowBio.w; }
                    float groveNoise = noise.snoise(new float2(cx, cz) * .095f + Seed * .013f) * .5f + .5f;
                    float grove = math.smoothstep(.40f, .72f, groveNoise);
                    // fb/treepass: a hex that burnt standing keeps its own trees and bushes, charred (instance alpha past 50, SE/Foliage), so
                    // the wood goes from green through brown to black without a tree changing place, kind or size. The server turns a burnt
                    // wood into grassland; WoodMem remembers it was one (TerrainRenderer.SetGrowth), and whether it was a dense core
                    int wood = TreePass != 0 && WoodMem.Length > i ? WoodMem[i] : 0, growBits = Growth.IsCreated ? Growth[lr * Cs + lq] : 0;
                    bool gStand = TreePass != 0 && ((growBits & 3) == 1 || (growBits & 3) == 2) && (growBits & 4) != 0 && (growBits >> 3) == 0;
                    int burntAt = gStand && BurntAt.IsCreated && BurntAt[lr * Cs + lq] != 0 ? BurntAt[lr * Cs + lq] : -1000;
                    int tb = gStand && (wood & 1) != 0 ? 4 : b, under0 = understory, hedge0 = treeA;
                    float count = TreeCount(i, tb, cx, cz, grove);   // R12 / R13: dense stands, thinned at the edges, by biome
                    // §30 dense forest (infantry cannot pass): a closed canopy of darker trees over thick undergrowth.
                    // Only interior forest hexes are dense, and every extra tree goes through the same LOD bands.
                    bool dense = b == 4 && Dense != null && Dense[i] != 0 || tb == 4 && b != 4 && (wood & 2) != 0;
                    if (dense) count = (14f + grove * 3f) * (Look == BiomeLook.Desert ? .45f : 1f) * (Foliage2 != 0 ? 1.18f : 1f);   // foliage2: infantry-proof cores fuller still   // R12: a closed canopy (was 11-12); trees2: 14-17 (was 17-21) with the open crowns
                    // R1/R15/R52: burnt and felled woods. Ash: charred snags, or the felled trunks lying away from the blast;
                    // scrub: a few of them left among low shrubs; young forest: the forest's own trees, small
                    int growth = Growth.IsCreated ? Growth[lr * Cs + lq] : 0, gStage = growth & 3, gDir = (growth >> 3) - 1;
                    bool gBurnt = (growth & 4) != 0;
                    if (gStand) { }   // fb/treepass: its own trees
                    else if (gStage == 1) count = gDir >= 0 ? 6f + grove * 2 : 4f + grove * 2;
                    else if (gStage == 2) count = gDir >= 0 ? 4f : 3f;
                    count *= TreeDensity;
                    int whole = (int)math.min(count, 30f);   // R12: at most 30 slots, inside the 32 sticky scar bits
                    if (whole < 30 && Hash(i, Seed + 5) < count - whole) whole++;
                    bool lined = whole > 0 && (Species & 2) != 0 && LinedHex(i);   // poplar rows (art round 2 species)
                    for (int t = 0; t < whole; t++)
                    {
                        // a point inside the hex; in woods (R12) the best of a few candidates for the stand field, so trees
                        // gather in clumps with gaps between them and draw back from an open edge
                        TreePosition(i, t, tb, cx, cz, out float x, out float z);
                        if (OnChannel(i, x, z) || InClearing(i, x, z)) continue;   // keep river channels and their wet margins clear (fixall: and defence slots)
                        uint treeBit = StickyScars != 0 && t < 32 ? 1u << t : 0u;
                        if ((TreeScars[lr * Cs + lq] & treeBit) != 0 && (gStand || gStage != 1 && gStage != 2)) continue;   // destroyed earlier (felled and burnt woods draw their remains): stays destroyed (perf pass 2)
                        float y = v.GroundHeight(x, z);
                        if (AtWater(v, i, y, .06f)) continue;   // shoreline: no trees in the shallows or on the beach
                        if (math.abs(v.DamageHeight(i, x, z)) > .012f || v.OnTrenchWorks(i, x, z)) { TreeScars[lr * Cs + lq] |= treeBit; continue; }
                        // fb/forestdrive: felled ahead of a hull (gone for good) or on a worn lane (ChunkMeshJob.ForestDrive.cs)
                        bool fdFall = false; float fdAngle = 0f;
                        int fdCut = (gStage == 1 || gStage == 2) && !gStand ? 0 : ForestCut(i, lr * Cs + lq, x, z, cx, cz, out fdFall, out fdAngle);
                        if (fdCut == 2) TreeScars[lr * Cs + lq] |= treeBit;
                        // The detailed tree library is normalized to about one unit tall.
                        // Mature canopy needs a comparable scale to the command buildings.
                        float s = 0.38f + Hash(i * 23 + t, Seed + 4) * 0.23f;
                        bool conifer = tb == 6 || tb == 9 || tb == 8 || (tb == 4 && Hash(i, Seed + 9) < 0.3f) || y > 3f;
                        if ((gStage == 1 || gStage == 2) && !gStand)
                        {
                            float gh = Hash(i * 37 + t, Seed + 12);
                            if (gStage == 2 && (t & 1) == 0)
                            {
                                // scrub: a low shrub of new growth
                                // (2026-12-19: the Blender shrub, not a squashed broadleaf)
                                var shrub = InstanceData.TRS(MapSpace.W(x, y - .004f, z), MapSpace.Yaw(gh * 6.283f), new float3(s * .45f, s * .36f, s * .45f), new float4(.34f + gh * .06f, .42f + gh * .05f, .24f, 0));
                                if (understory < Understory.Length) Understory[understory++] = shrub;
                                continue;
                            }
                            float4 dead = gBurnt ? new float4(.055f + gh * .03f, .048f + gh * .025f, .043f + gh * .02f, 0)
                                : gStage == 1 ? new float4(.36f + gh * .05f, .38f + gh * .04f, .24f, 0) : new float4(.33f + gh * .05f, .29f + gh * .04f, .22f, 0);
                            InstanceData snag;
                            if (gDir >= 0)
                            {
                                // a felled trunk: tipped over (85-95 degrees) toward the fall direction, a little scatter
                                float ang = (gDir * 10f + (gh - .5f) * 24f) * math.PI / 180f;
                                var fall = new float3(math.cos(ang), 0, -math.sin(ang));   // map (cos, sin) in Unity space
                                var axis = math.normalize(math.cross(new float3(0, 1, 0), fall));
                                var fallRot = math.mul(quaternion.AxisAngle(axis, math.PI * (.47f + gh * .05f)), quaternion.RotateY(MapSpace.Yaw(Hash(i * 31 + t, Seed) * 6.283f)));
                                snag = InstanceData.TRS(MapSpace.W(x, y + .01f, z), fallRot, new float3(s * .8f, s * (.85f + gh * .3f), s * .8f), dead);
                            }
                            else snag = InstanceData.TRS(MapSpace.W(x, y - .01f, z), MapSpace.Yaw(gh * 6.283f), new float3(s * .38f, s * (.8f + gh * .35f), s * .38f), dead);   // a charred snag
                            if (treeB < TreesB.Length) TreesB[treeB++] = snag;
                            continue;
                        }
                        bool topple = false;   // fb/treepass: a charred trunk coming down in its own time as the ash turns to scrub
                        if (gStand && gStage == 2)
                        {
                            // fb/treepass: scrub: a third of the burnt trunks still stand, new growth comes up between them
                            float gh = Hash(i * 37 + t, Seed + 12);
                            if (gh > .34f)
                            {
                                if (gh < .62f && fdCut == 0 && understory < Understory.Length)
                                    Understory[understory++] = InstanceData.TRS(MapSpace.W(x, y - .004f, z), MapSpace.Yaw(gh * 6.283f), new float3(s * .45f, s * .36f, s * .45f), new float4(.34f + gh * .06f, .42f + gh * .05f, .24f, 0));
                                topple = fdCut == 0 && TrackFresh.IsCreated && (TrackFresh[lr * Cs + lq] & 2) != 0;
                                if (!topple) continue;
                            }
                        }
                        if (gStage == 3) s *= .5f + Hash(i * 41 + t, Seed + 13) * .15f;   // young forest
                        else if (tb == 4 && !dense || Look == BiomeLook.Boreal && tb == 6) s *= 1f - .3f * EdgeOpen(i, x, z, cx, cz) * (.6f + .4f * Hash(i * 43 + t, Seed + 16));   // foliage lane: the wood's mantle
                        float g = Hash(i * 29 + t, Seed + 6);
                        // R13: the biome's species mix (boreal spruce, desert juniper and pine) and size; the colour by season,
                        // biome (autumn patches) and stand (R2: broad tonal drift across the canopy)
                        conifer = LookConifer(i, t, tb, conifer);
                        var col = TreeColor(i, t, cx, cz, g, conifer, dense, TreePass != 0 && !conifer ? BroadleafSpecies(i, t, tb, dense, lined) : 0);
                        s *= LookTreeScale(tb);
                        float th = TreeHeight > 0 ? TreeHeight : 1f, tw = 1f + (th - 1f) * .5f;   // Ticket 4: taller trees grow a little wider too
                        if (Foliage2 != 0) tw *= .88f + Hash(i * 53 + t, Seed + 17) * .26f;   // foliage round 2: crowns of different widths, so a stand's outline varies
                        var inst = InstanceData.TRS(MapSpace.W(x, y - 0.01f, z), MapSpace.Yaw(Hash(i * 31 + t, Seed) * 6.283f), new float3(s * tw, s * (0.9f + g * 0.4f) * th, s * tw), col);
                        int noShrub = int.MaxValue;   // a tree that goes over leaves no new bush
                        if (TreeLook != 0) { if (fdCut != 0 || topple) TreeVariety(v, i, t, tb, x, y, z, cx, cz, s, conifer, dense, col, ref inst, ref noShrub); else TreeVariety(v, i, t, tb, x, y, z, cx, cz, s, conifer, dense, col, ref inst, ref understory); }   // fb/treelook
                        if (!conifer && plantSnow > 0f) inst.Color = WithSnow(inst.Color);   // fb/treepass
                        if (gStand) inst.Color.w = Burnt(inst.Color.w, burntAt, Hash(i * 71 + t, Seed + 29));   // fb/treepass
                        int species = conifer ? 1 : BroadleafSpecies(i, t, tb, dense, lined);
                        if (fdCut != 0) { if (fdFall) EmitFall(inst, species, x, y, z, fdAngle); continue; }   // fb/forestdrive; fb/treepass: the very tree that stood there goes over
                        if (topple) { EmitFall(inst, species, x, y, z, 100f + Hash(i * 61 + t, Seed + 23) * 6.283f); continue; }
                        if (species == 1) { if (treeB < TreesB.Length) TreesB[treeB++] = inst; }
                        else if (species == 2) { if (treeC < TreesC.Length) TreesC[treeC++] = inst; }
                        else if (species == 3) { if (treeD < TreesD.Length) TreesD[treeD++] = inst; }
                        else if (treeA < TreesA.Length) TreesA[treeA++] = inst;
                    }
                    // R13: rock outcrops and scattered boulders (the rocky desert above all; fells, hills and tundra elsewhere)
                    // artaudit 2026-12-23: never in a settlement plaza, base compound or point site (TerrainRenderer.RockBlockedAt)
                    // fb/citywalls: the server's large rocks block movement, so they are drawn wherever they are (TerrainView.Rocks)
                    bool rockFree = (Blocked[lr * Cs + lq] & RockBlockBit) == 0;
                    if (rockFree || v.ServerRocks != 0) PlaceRocks(v, i, b, cx, cz, rockFree, ref rocks, ref outcrops, ref screes);
                    // Meadows and forest edges have coherent groundcover, with a quiet soil base
                    // beneath it. All placement is seeded and regenerated only with its chunk.
                    // 2026-12-19 (denser world-gen): fuller ground cover; dry tufts on desert sand and straw on the tundra (were 48 / 30 / 18 / 0)
                    int plants = (int)((b == 2 || b == 3 ? 56 : b == 4 || b == 7 ? 36 : b == 8 ? 24 : b == 5 || b == 6 ? 18 : 0) * TreeDensity);
                    // foliage2: grass patches (a few tufts each) tinted by the ground colour under them: a class (meadow, dry
                    // grassland, woodland floor) and a wildflower chance in the instance alpha (SE/Foliage SE_GrassSetup)
                    float3 g2Ground = 0; float4 g2Bio = 0; float g2Class = 0, g2Flowers = 0;
                    if (Grass2 != 0)
                    {
                        plants = (int)((b == 2 || b == 3 ? 72 : b == 4 ? 58 : b == 7 ? 54 : b == 8 ? 42 : b == 6 ? 24 : b == 5 ? 16 : 0) * TreeDensity);   // foliage round 2b: a fuller carpet (was 64 / 54 / 52 / 40 / 22)
                        BlurAttrs(v, i, cx, cz, out g2Ground, out g2Bio);
                        plants = (int)(plants * (1f - math.saturate(g2Bio.w) * .55f));   // lying snow: a few stalks poke through
                        g2Class = b == 4 || dense ? 2 : b == 3 || b == 5 || b == 6 || Look == BiomeLook.Desert ? 1 : 0;
                        float meadow = noise.snoise(new float2(cx, cz) * .31f + Seed * .019f + 11.3f) * .5f + .5f;
                        g2Flowers = (b == 2 ? .10f + .55f * math.smoothstep(.55f, .85f, meadow) : b == 3 ? .06f + .25f * math.smoothstep(.6f, .9f, meadow)
                            : b == 8 ? .12f : b == 4 ? .04f : b == 7 ? .08f : 0f)
                            * (Season == 2 ? 0f : Season == 1 || Look == BiomeLook.Autumn ? .35f : Look == BiomeLook.Boreal ? .45f : 1f);
                        // winter and lying snow: a few dry, straw-coloured stalks through it (no leafy herbs or ferns on the snow)
                        if (Season == 2 || g2Bio.w > .3f) { plants = (int)(plants * .32f); g2Class = 1; g2Flowers = 0; }   // round 2b: was .45 (the fuller patches)
                    }
                    if (gStage == 1 && gBurnt) plants = gStand ? math.min(plants, 6) : 0;               // ash: nothing grows yet (fb/treepass: only the wood's own bushes, charred)
                    else if (gStage == 2 && gBurnt) plants /= 3;        // scrub: the first green comes back
                    for (int t = 0; t < plants; t++)
                    {
                        int k = (int)(Hash(i * 47 + t, Seed + 31) * 6) % 6, k2 = (k + 1) % 6;
                        float u = Hash(i * 53 + t, Seed + 32), v2 = Hash(i * 59 + t, Seed + 33);
                        if (u + v2 > 1) { u = 1 - u; v2 = 1 - v2; }
                        float x = cx + u * HexMath.CornerX[k] + v2 * HexMath.CornerX[k2];
                        float z = cz + u * HexMath.CornerZ[k] + v2 * HexMath.CornerZ[k2];
                        if (OnChannel(i, x, z)) continue;
                        if (Look == BiomeLook.Desert && Hash(i * 67 + t, Seed + 35) > .38f) continue;   // R13: sparse dry tufts on desert ground
                        ulong plantBit = StickyScars != 0 && t < 64 ? 1ul << t : 0ul;
                        if ((GrassScars[lr * Cs + lq] & plantBit) != 0) continue;
                        if (LaneTrees != 0 && Tracks[lr * Cs + lq] != 0 && OnLane(i, lr * Cs + lq, x, z, cx, cz, .8f, 2, out _)) continue;   // fb/forestdrive: trodden off a track
                        if (math.abs(v.DamageHeight(i, x, z)) > .006f || v.OnTrenchWorks(i, x, z)) { GrassScars[lr * Cs + lq] |= plantBit; continue; }
                        float y = v.GroundHeight(x, z), variation = Hash(i * 61 + t, Seed + 34);
                        if (AtWater(v, i, y, .03f)) continue;   // shoreline: no grass on wet sand or under the water
                        if (ClearFerns != 0 && Grass2 != 0 && g2Class >= 2 && InClearing(i, x, z)) continue;   // fb/polishfx: no ferns in a build site or slot
                        float scale = .68f + variation * .47f;
                        var color = new float4(.47f + variation * .10f, .53f + variation * .07f, .31f + variation * .065f, 0);
                        if (Season == 2) color.xyz = math.lerp(color.xyz, new float3(.66f, .62f, .50f), .55f);        // Ticket 4: winter straw
                        else if (Season == 1) color.xyz = math.lerp(color.xyz, new float3(.62f, .52f, .30f), .35f);   // autumn grass
                        if (Look == BiomeLook.Desert) color.xyz = math.lerp(color.xyz, new float3(.70f, .62f, .44f), .7f);        // R13: sun-bleached desert grass
                        else if (Look == BiomeLook.Autumn) color.xyz = math.lerp(color.xyz, new float3(.60f, .55f, .33f), .22f);  // R13: turning grass
                        if (Grass2 != 0)
                        {
                            // the ground's own colour (the terrain palette), turned by season, a little drift per patch
                            float3 gc = g2Ground * (.94f + variation * .12f);
                            if (Season == 2) gc = math.lerp(gc, new float3(.64f, .60f, .49f), .55f);
                            else if (Season == 1) gc = math.lerp(gc, new float3(.62f, .53f, .32f), .35f);
                            if (Look == BiomeLook.Boreal && (b == 6 || b == 3 || b == 8)) gc = math.lerp(gc, new float3(.58f, .56f, .42f), .40f);   // tundra straw
                            if (g2Bio.w > .3f) gc = math.lerp(gc, new float3(.62f, .58f, .46f), .65f);   // round 2b: dry stalks through lying snow, not the summer green under it
                            if (dense) gc *= .92f;   // shaded forest floor (fb/forestfloor: gentler, was .80)
                            color = new float4(gc, g2Class + math.min(g2Flowers, .98f) * .5f);
                            scale = .85f + variation * .30f;
                        }
                        quaternion plantRot = quaternion.RotateY(MapSpace.Yaw(variation * 6.283f));
                        if (Grass2 != 0)
                        {
                            // foliage round 2b: the patch (about 10 m across) lies on the ground's slope, so on a hillside its downhill
                            // tufts do not hover above the ground; steep banks carry none (the terrain's sward fades there too)
                            float gx = (v.GroundHeight(x + .1f, z) - v.GroundHeight(x - .1f, z)) * 5f, gz = (v.GroundHeight(x, z + .1f) - v.GroundHeight(x, z - .1f)) * 5f;
                            float3 gn = math.normalize(new float3(-gx, 1f, gz));   // Unity space (map z is flipped)
                            if (gn.y < .90f) continue;   // steeper than about 26 degrees: bare (tufts tipped onto a steep bank read as dark strokes)
                            float3 axis = math.cross(new float3(0, 1, 0), gn);
                            float al = math.length(axis);
                            if (al > 1e-4f) plantRot = math.mul(quaternion.AxisAngle(axis / al, math.asin(math.min(al, 1f))), plantRot);
                        }
                        var plant = InstanceData.TRS(MapSpace.W(x, y - .0007f, z), plantRot, new float3(scale), color);
                        if (grass < Grass.Length && NoGrassCards == 0 && (TreePass == 0 || plantSnow < .12f) && !(gStand && gStage == 1)) Grass[grass++] = plant;   // fb/grassgpu: none under the blade field
                        if (dense) color.xyz *= .78f;   // shaded forest floor
                        // 2026-12-19: the understory is the Blender shrub now (about 1 unit across: 3-6 m bushes; it was a 1/2-unit
                        // tuft of six bare stalks drawn at .55-.95)
                        if ((t < 3 || dense && t < 6) && (tb == 4 || tb == 7 || groveNoise > .63f) && (variation > .38f || dense) && understory < Understory.Length)
                            Understory[understory++] = InstanceData.TRS(MapSpace.W(x, y - .004f, z), MapSpace.Yaw(variation * 6.283f), new float3(.15f + variation * .09f, (.13f + variation * .08f) * (dense ? 1.15f : 1f), .15f + variation * .09f), ShrubColor(i, t, variation, dense));
                    }
                    // 2026-12-19: scattered shrubs and scrub on open ground, hedgerows along field edges and roads
                    PlaceShrubs(v, i, tb, cx, cz, gStage, gBurnt, q0, n0, lr * Cs + lq, ref understory, ref treeA, gStand);
                    if (TreePass != 0)
                        for (int u = under0; u < understory; u++)
                        {
                            // fb/treepass: the bushes of a burnt hex are charred; those a heavy hull drove over lie flat
                            var bush = Understory[u];
                            if (gStand && gStage == 1) bush.Color.w = Burnt(bush.Color.w, burntAt, Hash(i * 71 + u - under0, Seed + 31));
                            if (LaneTrees != 0 && ShrubDown(i, lr * Cs + lq, bush.Row0.w, -bush.Row2.w, cx, cz)) Flatten(ref bush);
                            Understory[u] = bush;
                        }
                    if (gStand && gStage == 1) for (int u = hedge0; u < treeA; u++) { var h = TreesA[u]; if (math.abs(h.Color.w) < 50f) { h.Color.w = Burnt(h.Color.w, burntAt, Hash(i * 71 + u - hedge0, Seed + 37)); TreesA[u] = h; } }
                    if (Foliage2 != 0 && Floor.IsCreated && gStage != 1) PlaceFloor(v, i, b, cx, cz, dense, ref floor);
                }
            lo.subMeshCount = 1;
            lo.SetSubMesh(0, new SubMeshDescriptor(0, il), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            Counts[0] = treeA; Counts[1] = treeB; Counts[2] = grass; Counts[3] = understory; Counts[4] = treeC; Counts[5] = treeD; Counts[6] = rocks; Counts[7] = outcrops; Counts[8] = screes; if (Counts.Length > 9) Counts[9] = floor;

            // ---------------- water: flat hexes at the water level, river ribbons along the flow
            var wm = Meshes[2];
            int waterCapacity = (water - shoreWater) * 216 + shoreWater * 1944;
            wm.SetVertexBufferParams(waterCapacity + rivers * 39, Layout);
            wm.SetIndexBufferParams(waterCapacity + rivers * 144, IndexFormat.UInt32);
            var wv = wm.GetVertexData<TerrainVertex>();
            var wix = wm.GetIndexData<uint>();
            int vw = 0, iw = 0;
            for (int lr = 0; lr < Cs; lr++)
                for (int lq = 0; lq < Cs; lq++)
                {
                    int q = q0 + lq, r = n0 + lr;
                    if (q >= W || r >= H) continue;
                    int i = r * W + q;
                    if (Known[i] == 0) continue;
                    float cx = HexMath.CenterX(i, W), cz = HexMath.CenterZ(i, W);
                    float level = WaterLevelFor(i);
                    if (level > TerrainView.NoWater * 0.5f)
                    {
                        // vertex colour alpha = water depth there (0 at the shoreline, 1 deep): the shader
                        // turns it into colour, transparency and shore foam
                        // each sector is split in four, so the depth (and with it the transparent
                        // waterline) is sampled finely enough to follow the real shore, not the hex
                        // (colour r = 0 marks standing water; rivers carry r = 1)
                        for (int k = 0; k < 6; k++)
                        {
                            int k2 = (k + 1) % 6;
                            var center = new float2(cx, cz);
                            var da = new float2(HexMath.CornerX[k], HexMath.CornerZ[k]);
                            var db = new float2(HexMath.CornerX[k2], HexMath.CornerZ[k2]);
                            for (int tri = 0; tri < 6; tri++)
                            {
                                int ia = TerrainView.SectorTris[tri * 3], ib = TerrainView.SectorTris[tri * 3 + 1], ic = TerrainView.SectorTris[tri * 3 + 2];
                                var pa = center + da * TerrainView.SectorU[ia] + db * TerrainView.SectorV[ia];
                                var pb = center + da * TerrainView.SectorU[ib] + db * TerrainView.SectorV[ib];
                                var pc = center + da * TerrainView.SectorU[ic] + db * TerrainView.SectorV[ic];
                                // 2026-12-19 (verification: a thin zigzag line across open sea): neighbouring hexes and chunks
                                // compute their shared edge from different centres and chunk origins, so the edge was not
                                // watertight and rasterisation dropped pixels along it. Each hex's water now reaches ~2 mm past
                                // its edge (scaled about its centre, so its own sectors still meet exactly): an invisible overlap
                                pa = center + (pa - center) * WaterOverlap; pb = center + (pb - center) * WaterOverlap; pc = center + (pc - center) * WaterOverlap;
                                if (!v.HasShore(i)) WaterTriangle(ref wv, ref wix, ref vw, ref iw, v, level, pa, pb, pc);
                                else for (int row = 0; row < 3; row++) for (int column = 0; column < 3 - row; column++)
                                {
                                    var p0 = pa + (pb - pa) * (row / 3f) + (pc - pa) * (column / 3f);
                                    var p1 = p0 + (pb - pa) / 3f; var p2 = p0 + (pc - pa) / 3f;
                                    WaterTriangle(ref wv, ref wix, ref vw, ref iw, v, level, p0, p1, p2);
                                    if (row + column < 2) WaterTriangle(ref wv, ref wix, ref vw, ref iw, v, level, p1, p1 + (pc - pa) / 3f, p2);
                                }
                            }
                        }
                        bmin.y = math.min(bmin.y, level); bmax.y = math.max(bmax.y, level);
                    }
                    if (IsChannel(i))
                    {
                        int d = (Geo[i * 6 + 5] & 7) - 1;
                        int nb = Nb[i * 6 + d];
                        bool stream = (GeoFlags[i] & 1) == 0;
                        // fb/infra (item 2): the server's river class (geo byte 5 bit 3): a deep river (vehicles need a bridge)
                        // is dark, fast and steep-banked; a shallow river (a ford for every unit) is pale and rippled over a
                        // gravel bed, with gravel bars along its banks, and a little wider
                        bool deep = !stream && (Geo[i * 6 + 5] & 8) != 0;
                        float widen = stream || deep ? 1f : 1.12f;
                        float half = ChannelWidth(i) * widen, endHalf = IsChannel(nb) ? ChannelWidth(nb) * widen : half;
                        ChannelSpline(i, cx, out var from, out var to, out var startTangent, out var endTangent);
                        bool source = !HasChannelUpstream(i);
                        bool fadeEnd = !IsChannel(nb) && !(nb >= 0 && Known[nb] != 0 && (v.IsLake(nb) || v.IsSea(nb)));
                        int baseR = vw;
                        int baseBank = vh;
                        byte* coveredByLake = stackalloc byte[13];
                        // a channel: banks at the shoreline (depth 0, so they fade into the ground) and
                        // a deeper middle; r = 1 marks running water (silty colour, little foam)
                        // (green 0 marks a deep river for WaterSurface.shader, green 1 a shallow ford)
                        float cls = deep ? 0f : 1f;
                        var bank = Pack(new float3(1, cls, 1), 0);
                        var mid = Pack(new float3(1, cls, 1), stream ? 0.18f : deep ? 0.80f : 0.24f);
                        float flowSpeed = stream ? .55f : deep ? math.min(1.25f, .9f + (Geo[i * 6 + 4] >> 4) * .1f) : .5f;
                        for (int s = 0; s <= 12; s++)
                        {
                            float t = s / 12f;
                            var p = Hermite(from, to, startTangent, endTangent, t, out var dir);
                            p += Meander(p, dir);   // visfix: smooth meanders continuous across reaches
                            // visfix: a rounded head and tail (over .22 of the reach the circular taper ran out to a spike)
                            float head = math.saturate(t / .1f), tail = math.saturate((1 - t) / .1f);
                            float taper = (source ? math.sqrt(math.max(0, 1 - (1 - head) * (1 - head))) : 1f)
                                * (fadeEnd ? math.sqrt(math.max(0, 1 - (1 - tail) * (1 - tail))) : 1f);
                            // rcpolish (2026-12-28, a river ended square on open grass): a spring, or a river that ends on dry
                            // land, narrows over its whole last reach and its water thins out (depth to 0, WaterSurface.shader
                            // fades it into the wet ground) instead of stopping at full width; drawing only, navigation unchanged
                            float spring = (source ? math.smoothstep(0f, 1f, t) : 1f) * (fadeEnd ? math.smoothstep(0f, 1f, 1 - t) : 1f);
                            taper *= math.lerp(.18f, 1f, spring);
                            float thin = (source ? math.smoothstep(.05f, .8f, t) : 1f) * (fadeEnd ? math.smoothstep(.05f, .8f, 1 - t) : 1f);
                            var midHere = thin < 1f ? Pack(new float3(1, cls, 1), (stream ? 0.18f : deep ? 0.80f : 0.24f) * thin) : mid;
                            // natural variation: each bank wanders on its own (broad pools and narrows plus a finer
                            // ripple), sampled from the map position so neighbouring ribbons meet exactly; the
                            // ribbon's middle moves to midway between the two banks
                            float leftVariation = 1 + .14f * math.sin(p.x * 2.3f + p.y * 1.7f) + .05f * math.sin(p.x * 8.7f + p.y * 5.3f) + .02f * math.sin(p.x * 17.2f - p.y * 11.1f);
                            float rightVariation = 1 + .14f * math.sin(p.x * 1.9f - p.y * 2.6f + 1.3f) + .05f * math.sin(p.x * 8.3f - p.y * 6.1f) + .02f * math.sin(p.x * 15.7f + p.y * 12.3f);
                            var across = new float2(-dir.y, dir.x) * math.lerp(half, endHalf, t) * taper;
                            p += across * (rightVariation - leftVariation) * .5f;
                            var side = across * (leftVariation + rightVariation) * .5f;
                            float px = p.x, pz = p.y;
                            float y = v.GroundHeight(px, pz) + .014f;
                            int waterTile = HexMath.TileAt(px, pz, W, H, WrapFlag != 0);
                            float standingLevel = waterTile >= 0 ? WaterLevelFor(waterTile) : TerrainView.NoWater;
                            coveredByLake[s] = (byte)(standingLevel > v.GroundHeight(px, pz) + .003f ? 1 : 0);
                            if (waterTile >= 0 && Water[waterTile] > -1e8f) y = math.max(y, Water[waterTile] + .001f);
                            // G2: each vertex also carries its lift over the coarse LOD ground (Biome slot, which water ignores
                            // otherwise), so the ribbon stays one unbroken line when the chunk draws its Lo mesh
                            // shoreline (2026-12-22): the water normal carries the downstream direction and speed (Unity xz; WaterSurface.shader
                            // scrolls the ripples along it); standing water keeps (0, 1, 0)
                            var flowN = new float3(dir.x * flowSpeed, 1f, -dir.y * flowSpeed);
                            wv[vw++] = new TerrainVertex { Position = new float3(px - side.x - OriginX, y, -(pz - side.y)), Normal = flowN, Color = bank, Biome = RiverLift(v, px - side.x, pz - side.y, y, new float2(-side.x, side.y)) };
                            wv[vw++] = new TerrainVertex { Position = new float3(px - OriginX, y, -pz), Normal = flowN, Color = midHere, Biome = RiverLift(v, px, pz, y, default, new float2(side.x, -side.y)) };
                            wv[vw++] = new TerrainVertex { Position = new float3(px + side.x - OriginX, y, -(pz + side.y)), Normal = flowN, Color = bank, Biome = RiverLift(v, px + side.x, pz + side.y, y, new float2(side.x, -side.y)) };
                            // The river has a wet earthen margin, sampled on the same
                            // ground as the landscape rather than a floating decorative plate.
                            for (int shoreSide = -1; shoreSide <= 1; shoreSide += 2)
                                for (int edge = 0; edge < 2; edge++)
                                {
                                    // fb/infra: a ford's broad gravel bars, a deep river's narrow, steep, dark banks
                                    // rcpolish: at a spring the wet margin stays a little wider than the thinning water (a damp, marshy head)
                                    var marginSide = spring < 1f ? math.normalizesafe(side, new float2(-dir.y, dir.x)) * math.max(math.length(side), half * .55f * (1 - spring)) : side;
                                    var margin = p + marginSide * shoreSide * (edge == 0 ? (deep ? .80f : stream ? .73f : .95f) : (deep ? 1.28f : stream ? 1.38f : 1.78f));
                                    float gy = v.GroundHeight(margin.x, margin.y) + .0015f;
                                    var pos = new float3(margin.x - OriginX, gy, -margin.y);
                                    int cell = HexMath.TileAt(margin.x, margin.y, W, H, WrapFlag != 0);
                                    int dryCell = cell >= 0 && Known[cell] != 0 ? cell : i;
                                    BlurAttrs(v, dryCell, margin.x, margin.y, out var dry, out var dryBio);   // shoreline: the same blended ground as beside it
                                    var tint = edge == 0 ? (deep ? new float3(.17f, .15f, .12f) : stream ? new float3(.40f, .38f, .32f) : new float3(.64f, .61f, .53f)) : dry;
                                    // the inner margin is wet earth (Terrain.shader wet band), on a ford pale dry gravel; the outer one dry ground
                                    // rcpolish: the wet band closes into dry ground at a spring's tip (no square end of wet earth)
                                    bool tip = source && s == 0 || fadeEnd && s == 12;
                                    hv[vh++] = new TerrainVertex { Position = pos, Normal = Normal(v, margin.x, margin.y), Color = tip ? Pack(dry, 1f) : Pack(tint, edge == 0 ? (deep ? .85f : stream ? .62f : .96f) : 1f), Biome = edge == 0 && !tip ? default : PackBiome(dryBio) };
                                    bmin = math.min(bmin, pos); bmax = math.max(bmax, pos);
                                }
                        }
                        for (int s = 0; s < 12; s++)
                        {
                            if (coveredByLake[s] != 0 || coveredByLake[s + 1] != 0) continue;
                            for (int side = 0; side < 2; side++)
                            {
                                uint a = (uint)(baseBank + s * 4 + side * 2), b = a + 1, c = a + 4, farCorner = c + 1;
                                if (side == 0)
                                { hix[ih++] = a; hix[ih++] = b; hix[ih++] = c; hix[ih++] = b; hix[ih++] = farCorner; hix[ih++] = c; }
                                else
                                { hix[ih++] = b; hix[ih++] = a; hix[ih++] = c; hix[ih++] = b; hix[ih++] = c; hix[ih++] = farCorner; }
                            }
                            for (int c = 0; c < 2; c++)
                            {
                                uint a = (uint)(baseR + s * 3 + c), b = a + 1, a2 = a + 3, b2 = a + 4;
                                wix[iw++] = a; wix[iw++] = a2; wix[iw++] = b;
                                wix[iw++] = b; wix[iw++] = a2; wix[iw++] = b2;
                            }
                        }
                    }
                }
            wm.subMeshCount = 1;
            hi.subMeshCount = 1;
            hi.SetSubMesh(0, new SubMeshDescriptor(0, ih), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            wm.SetSubMesh(0, new SubMeshDescriptor(0, iw), MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices);
            if (hexes == 0) { bmin = float3.zero; bmax = float3.zero; }
            BoundsOut[0] = bmin.x; BoundsOut[1] = bmin.y - 0.5f; BoundsOut[2] = bmin.z;
            BoundsOut[3] = bmax.x; BoundsOut[4] = bmax.y + 0.6f; BoundsOut[5] = bmax.z;
        }
    }
}
