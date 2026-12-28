using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Cities;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Battlefields
{
    /// <summary>
    /// fb/rubble (2026-12-25): the server's rubble heaps. A destroyed building, wall piece or field work leaves a low
    /// apron of its own material (concrete, brick, a wall's precast panels, steel, timber) that slows ground units but
    /// never blocks them; a crushed or long-dead wreck is pushed flat into scrap. Each heap is a RubbleField model under
    /// a few loose chunks of the same stuff, on a pale dust decal (the passability cue: pale rough ground is slow going,
    /// an upright hull is a blocker). Fresh heaps dust for a minute, the dust settles over four, and the apron darkens
    /// into the ground as it weathers. Heaps join the per-tile battlefield cells (keyed, rebuilt incrementally).
    /// Off: <c>-perf-off rubble</c> (heaps not drawn, turret throw guessed from a hash as before).
    /// </summary>
    public sealed unsafe partial class WarzoneRenderer
    {
        /// <summary>Burnt-out wrecks still smoking (thin smoke, fed to the effects like <see cref="BurningWrecks"/>).</summary>
        public readonly List<float3> SmoulderingWrecks = new List<float3>();
        /// <summary>Heaps still settling (under a minute old): a low dust drift.</summary>
        public readonly List<float3> DustingRubble = new List<float3>();
        /// <summary>fb/battlefx: a fallen building's heap in its first four minutes (xyz, heap radius): it smokes and drifts dust (EffectsRenderer.Plume).</summary>
        public readonly List<float4> SmokingRubble = new List<float4>();
        /// <summary>The game clock of the last snapshot (set by the bootstrap before <see cref="Update"/>).</summary>
        public float ServerTime;

        const float FreshSeconds = 60f, SettleSeconds = 240f;
        static readonly float[] RubbleLodDistances = { 22f, 46f };
        // server kinds (battlefield.js RUBBLE_KIND): concrete 0, brick 1, wall 2, steel 3, scrap 4, timber 5
        static readonly string[] RubbleNames = { "RubbleField_Concrete", "RubbleField_Brick", "RubbleField_Wall", "RubbleField_Steel", "Chunk_Slab", "Chunk_Sheet", "Chunk_Girder", "Chunk_Beam", "Chunk_Brick" };
        /// <summary>Authored height over width of each model (NATURAL H in build_town.py; models are stored in the unit box).</summary>
        static readonly float[] RubbleAspect = { .16f, .16f, .16f, .16f, .3f, .12f, .12f, .12f, .35f };
        readonly bool[] rubbleReady = new bool[RubbleNames.Length];
        readonly Dictionary<int, List<int>> rubbleByTile = new Dictionary<int, List<int>>();
        RubbleRecord[] rubbleRecs = System.Array.Empty<RubbleRecord>();
        float dustScanAt;
        bool dustPending;

        void LoadRubble(Mesh[] meshes)
        {
            for (int k = 0; k < RubbleNames.Length; k++)
            {
                var m = ModelLibrary.Get(RubbleNames[k]);
                rubbleReady[k] = m != null;
                meshes[(int)Part.RubbleConcrete + k] = m != null ? m : MeshKit.Box;
            }
        }

        /// <summary>fb/fxweak: broken brick rubble (InstancedLit surface 16: fragments of fired brick in several tones, mortar
        /// and plaster crumbs between them, soot; SEMaterials.hlsl SE_BrickRubble) for the brick aprons and clumps.</summary>
        Material brickMaterial;
        bool brickReady;
        public const int BrickRubbleSurface = 16;

        void SetupRubble()
        {
            if (!PerfFlags.OffFxWeak && RenderResources.Instanced != null)
            {
                brickMaterial = new Material(RenderResources.Instanced) { name = "SE brick rubble" };
                brickMaterial.SetFloat("_Surface", BrickRubbleSurface);
                foreach (int k in new[] { 1, 8 })
                {
                    int p = (int)Part.RubbleConcrete + k;
                    var mesh = batches[p].Mesh;
                    batches[p].Dispose();
                    batches[p] = new InstanceBatch(mesh, brickMaterial, 256) { Bounds = new Bounds(Vector3.zero, Vector3.one * 1e5f), GpuCull = true };
                }
                brickReady = rubbleReady[1];
            }
            for (int k = 0; k < RubbleNames.Length; k++)
            {
                int p = (int)Part.RubbleConcrete + k;
                if (!rubbleReady[k]) continue;
                var l1 = ModelLibrary.GetLod(RubbleNames[k], 1);
                var l2 = ModelLibrary.GetLod(RubbleNames[k], 2);
                batches[p].Lods = new[] { l1, l2 };
                batches[p].LodDistances = RubbleLodDistances;
                // chunks are small: gone past the strategic edge; fields carry the read further, without shadows far out
                batches[p].MaxDistance = k < 4 ? 140f : 70f;
                batches[p].NoShadowDistance = k < 4 ? 40f : 26f;
            }
        }

        /// <summary>True every few seconds while a heap's dust is still settling, so its cell is re-keyed by age.</summary>
        bool DustDue()
        {
            if (!dustPending || Time.unscaledTime < dustScanAt) return false;
            dustScanAt = Time.unscaledTime + 4f;
            return true;
        }

        void GroupRubble(BattlefieldState bf, int n)
        {
            foreach (var l in rubbleByTile.Values) { l.Clear(); listPool.Push(l); }
            rubbleByTile.Clear();
            dustPending = false;
            rubbleRecs = PerfFlags.OffRubble ? System.Array.Empty<RubbleRecord>() : bf.Rubble ?? System.Array.Empty<RubbleRecord>();
            for (int i = 0; i < rubbleRecs.Length; i++)
            {
                int t = rubbleRecs[i].Tile;
                if (t < 0 || t >= n || world.Known[t] == 0) continue;
                if (!rubbleByTile.TryGetValue(t, out var l)) rubbleByTile[t] = l = listPool.Count > 0 ? listPool.Pop() : new List<int>(4);
                l.Add(i);
                if (ServerTime - rubbleRecs[i].At < SettleSeconds) dustPending = true;
            }
        }

        int DustStage(in RubbleRecord h)
        {
            float age = ServerTime - h.At;
            return age < FreshSeconds ? 0 : age < SettleSeconds ? 1 : 2;
        }

        ulong KeyRubble(ulong h, int tile)
        {
            if (!rubbleByTile.TryGetValue(tile, out var l)) return h;
            foreach (int i in l)
            {
                var r = rubbleRecs[i];
                h = Mix(h, (uint)(r.Kind | DustStage(r) << 4));
                h = MixF(h, r.X); h = MixF(h, r.Z); h = MixF(h, r.R); h = MixF(h, r.M);
                h = Mix(h, (uint)(r.Type?.GetHashCode() ?? 0));
            }
            return h;
        }

        // the chunks each material sheds (indices into RubbleNames, from 4)
        static readonly int[][] ChunksOf =
        {
            new[] { 4, 4, 5 },      // concrete: slabs with rebar, a roof sheet
            new[] { 8, 8, 7 },      // brick: mortared clumps, a charred beam
            new[] { 4, 4, 4 },      // wall: broken panels
            new[] { 6, 5, 4 },      // steel: a girder, sheet, a slab
            new[] { 5, 6, 5 },      // scrap: torn plate and a frame member
            new[] { 7, 7, 8 },      // timber: beams, a brick clump
        };

        void PutRubble(int k, float3 mapPos, quaternion rot, float width, float height, float3 color)
            => scratch[(int)Part.RubbleConcrete + k].Add(InstanceData.TRS(MapSpace.W(mapPos), rot, new float3(width, height, width), new float4(color, 0)));

        /// <summary>One heap (n: its index on the tile, seeding the scatter).</summary>
        void Heap(in RubbleRecord h, int n, List<float3> dusting, List<float4> smoking)
        {
            int kind = math.clamp(h.Kind, 0, 5), stage = DustStage(h);
            float r = math.max(.05f, h.R), m = math.saturate(h.M);
            float seed = Hash((int)(h.X * 977f), (int)(h.Z * 613f) + n);
            float y = Surface(h.X, h.Z);
            // the dust apron under it: pale and wide while fresh, then settling, then a faint rough patch (the passable-but-slow cue)
            float grow = stage == 0 ? 1.55f : stage == 1 ? 1.4f : 1.28f;
            float alpha = stage == 0 ? .74f : stage == 1 ? .6f : .46f;
            // battlefx (2026-12-25): brick heaps read pinkish on grass; their dust is a greyer plaster-and-brick tan
            bool ruinFx = !PerfFlags.OffRuinFx;
            var dust = kind == 1 ? (ruinFx ? new float3(.58f, .53f, .47f) : new float3(.66f, .54f, .46f)) : kind == 5 ? new float3(.5f, .44f, .36f) : kind == 4 ? new float3(.42f, .38f, .34f) : new float3(.7f, .67f, .61f);
            // fb/fxweak: the gritty warm dust decal, drawn under units and over a plaza (WarzoneRenderer.GroundMarks.cs)
            if (marksReady) HeapDust(h.X, h.Z, h.Yaw + seed, r * 2f * grow, kind, stage);
            else PutScorch(new float3(h.X, y + .005f, h.Z), h.Yaw + seed, new float3(r * 2f * grow, 1f, r * 2f * grow * .9f), new float4(dust, alpha));
            if (stage == 0) dusting.Add(new float3(h.X, y + .03f, h.Z));
            // fb/fxweak: a breached wall piece smokes and dusts too (its heap is small, under the old .16 cut)
            if (stage < 2 && kind != 4 && (r > .16f || kind == 2 && marksReady)) smoking.Add(new float4(h.X, y + .03f, h.Z, math.max(r, .2f)));
            // fb/fxweak: the blast that opened a wall leaves soot across the gap
            if (kind == 2 && marksReady) PutScorch(new float3(h.X, y + .006f, h.Z), h.Yaw + 1.57f, new float3(r * 1.5f, 1f, r * 2.4f), new float4(.12f, .1f, .09f, stage == 2 ? .3f : .5f));
            float weather = stage == 2 ? .9f : 1f;   // a settled heap takes the ground's grime
            var yawQ = quaternion.RotateY(MapSpace.Yaw(h.Yaw));
            if (kind == 4)
            {
                // scrap: the wreck itself, crushed flat and tipped, rusted out
                var typed = TypedWreck(h.Type ?? "");
                bool air = typed == Part.WreckHeli || typed == Part.WreckJet;
                var part = typed != Part.Count && typedReady[(int)typed - FirstTyped] ? typed : (h.Type ?? "").Contains("tank") ? Part.Wreck : Part.LightWreck;
                float s = WreckScale(h.Type ?? "", air) * 1.05f;
                var tilt = quaternion.EulerZXY((seed - .5f) * .22f, MapSpace.Yaw(h.Yaw), (Hash(n, (int)(h.X * 31f)) - .5f) * .3f);
                PutQ(part, new float3(h.X, y - s * .06f, h.Z), tilt, new float3(s * 1.04f, s * .4f, s * 1.04f), new float3(.5f, .38f, .3f) * weather);
            }
            else
            {
                int field = kind == 5 ? 1 : kind;
                // fb/polishfx: a breached wall piece's apron is broken concrete with rebar, not the wall model's big flat panels
                if (kind == 2 && !PerfFlags.OffRubble2) field = 0;
                // brick reads as weathered brick and plaster, not a pink pillow; timber as charred wood
                var tint = kind == 5 ? new float3(.62f, .54f, .46f) : kind == 1 ? new float3(.8f, .72f, .66f) : new float3(.95f);
                // battlefx: brick heaps vary between grey plaster, sooted brick and dull brick, never one pink tone
                if (ruinFx && kind == 1) tint = math.lerp(math.lerp(new float3(.7f, .67f, .63f), new float3(.72f, .6f, .52f), math.frac(seed * 3.7f)), new float3(.42f, .38f, .35f), stage == 0 ? .32f : .18f);
                // fb/fxweak: the brick rubble material (InstancedLit surface 16) paints broken brick, mortar and plaster itself;
                // the tint only shades it per heap, darker while the dust is fresh
                if (brickReady && kind == 1) tint = new float3(.94f + seed * .1f) * (stage == 0 ? .86f : 1f);
                tint *= (.92f + seed * .14f) * weather;
                // a big structure's heap is its ruin's spill: low aprons slumped out round the footprint (the ruin shell
                // itself stands in the middle, drawn by the city); a small one (a wall piece, a field work) is one apron
                int lobes = r > .26f ? 3 : 1;
                for (int k = 0; k < lobes; k++)
                {
                    float a = h.Yaw + k * 2.094f + seed * 1.3f, d = lobes == 1 ? 0f : r * .78f;
                    float lx = h.X + math.cos(a) * d, lz = h.Z + math.sin(a) * d;
                    float width = lobes == 1 ? r * 2f : r * (.9f + Hash(k, n + 13) * .25f), height = width * RubbleAspect[field] * (.3f + .2f * m);
                    var rot = quaternion.RotateY(MapSpace.Yaw(a + 1.1f));
                    if (rubbleReady[field]) PutRubble(field, new float3(lx, Surface(lx, lz) - height * .12f, lz), lobes == 1 ? yawQ : rot, width, height, tint);
                    else Put(Part.Debris, new float3(lx, y, lz), a, new float3(width * .8f, height, width * .7f), tint * .45f);
                }
            }
            // the loose pieces thrown out round the apron's edge
            int chunks = 1 + (int)math.round(m * 3f);
            var of = ChunksOf[kind];
            for (int k = 0; k < chunks; k++)
            {
                int c = of[k % of.Length];
                if (!rubbleReady[c]) continue;
                float a = Hash(n * 7 + k, (int)(h.X * 211f)) * 6.283f, d = r * (.75f + Hash(k, (int)(h.Z * 173f) + n) * .5f);
                float cx = h.X + math.cos(a) * d, cz = h.Z + math.sin(a) * d;
                float size = math.min(.06f, r * (.14f + Hash(k + 3, n) * .12f)) * (kind == 2 ? 1.25f : 1f);
                var rot = quaternion.EulerZXY((Hash(k, n + 9) - .5f) * .5f, a * 2.3f, (Hash(n + 4, k) - .5f) * .5f);
                float shade = (.82f + Hash(k, n + 11) * .2f) * weather;
                var col = c == 7 ? new float3(.62f, .55f, .5f) * shade : c == 6 ? new float3(.7f, .58f, .5f) * shade : new float3(shade);
                PutRubble(c, new float3(cx, Surface(cx, cz) - size * RubbleAspect[c] * .2f, cz), rot, size, size * RubbleAspect[c], col);
            }
        }
    }
}
