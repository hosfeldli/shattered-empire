using System;
using SE.Core.World;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// The Mire's heap on the CPU (mirevol lane, 2026-12-20): the C# twin of Resources/Shaders/MireHeap.hlsl, so the
    /// creatures (MireBodies) stand and clamber on the same surface SE/MireSlick draws. Each hex's heap rises smoothly with
    /// its creatures (a thin hex stays at the ground, one layer ~4 m, three ~7 m) plus the server's pile, blended over the
    /// hex lattice and broken into mounds and towers by a slow lump noise where it is tall. Keep in step with the shader.
    /// <see cref="Tiles"/> holds per hex (creatures, heap metres, burning, 0), rebuilt each frame from the field's active
    /// hexes (a few thousand at most); Burst jobs read it.
    /// </summary>
    public sealed class MireHeap : IDisposable
    {
        public const float HeapMax = 7.5f;
        /// <summary>
        /// fb/tidemass (2026-12-29): the heap is a film of corrupted ground under the crowd (MireCrowd), a few centimetres of tar
        /// and slime, not a tar mountain over the buildings; the crowd stacks and climbs itself. Set per frame by the bootstrap
        /// (PerfFlags.OffTideCrowd: the heap as before). SE/MireSlick reads the same switch (_SE_MireFilm).
        /// </summary>
        public static bool Film;   // main thread only: Burst jobs take it as Surface's film argument
        /// <summary>Metres the film stands above the ground where fused.</summary>
        public const float FilmHeight = .06f;
        public NativeArray<float4> Tiles;
        /// <summary>The obstacle field the heap banks against (MireObstacles.Cells; a one-cell placeholder with Obst.N = 0 when there is none).</summary>
        public NativeArray<float2> ObstCells;
        public MireObstParams Obst;
        /// <summary>The Mire's moves this frame (MireMoves.Build): the tells and moves that lift the heap (none: N = 0).</summary>
        public MireMoveSet Moves;
        /// <summary>blightfx (2026-12-22): this frame's wounds in the heap (MireWounds.Build: craters, lanes, collapses, heaves; none: N = 0).</summary>
        public MireWoundSet Wounds;
        public int W, H;
        public bool Wrap;
        public float Fuse = 40f, Cap = 240f;
        int[] written = Array.Empty<int>();
        int writtenCount;

        /// <summary>Per frame: the blended field into <see cref="Tiles"/> (the hexes that left the field are zeroed).</summary>
        public void Update(MireField f, float time)
        {
            if (f == null || f.Q == null) return;
            if (!Tiles.IsCreated || Tiles.Length != f.N)
            {
                if (Tiles.IsCreated) Tiles.Dispose();
                Tiles = new NativeArray<float4>(f.N, Allocator.Persistent, NativeArrayOptions.ClearMemory);
                written = new int[f.N];
                writtenCount = 0;
            }
            W = f.W; H = f.H; Wrap = f.Wrap; Fuse = f.Fuse; Cap = f.Cap;
            for (int i = 0; i < writtenCount; i++) Tiles[written[i]] = float4.zero;
            writtenCount = 0;
            float blend = f.Blend(time);
            for (int i = 0; i < f.ActiveCount; i++)
            {
                int t = f.Active[i];
                float mass = f.Mass(t, blend), pile = f.PileMetres(t, blend);
                float fire = f.Burning(t) ? 1f : 0f;
                Tiles[t] = new float4(mass, HexHeap(mass, pile, Fuse, Cap) * (1f - fire), fire, 0f);
                written[writtenCount++] = t;
            }
        }

        NativeArray<float2> placeholder;

        /// <summary>Point the heap at an obstacle field (null: none; the heap then reads a one-cell placeholder it never samples).</summary>
        public void SetObstacles(MireObstacles o)
        {
            if (o != null && o.Cells.IsCreated) { ObstCells = o.Cells; Obst = o.Params; return; }
            if (!placeholder.IsCreated) placeholder = new NativeArray<float2>(1, Allocator.Persistent);
            ObstCells = placeholder; Obst = default;
        }

        public void Dispose()
        {
            if (Tiles.IsCreated) Tiles.Dispose();
            if (placeholder.IsCreated) placeholder.Dispose();
        }

        // ------------------------------------------------------------------ the shared functions (Burst-safe, static)

        /// <summary>Metres of heap a hex of <paramref name="mass"/> creatures with <paramref name="pile"/> metres of server pile stands.</summary>
        public static float HexHeap(float mass, float pile, float fuse, float cap)
        {
            float k = math.saturate((mass - fuse * .6f) / (fuse * 1.4f));
            return k * HeapMax * (1f - math.exp(-mass / math.max(1f, cap) * .85f)) + pile;
        }

        public static float Hash(float2 p)
        {
            p = math.frac(p * new float2(123.34f, 456.21f));
            p += math.dot(p, p + 45.32f);
            return math.frac(p.x * p.y);
        }

        public static float Noise(float2 p)
        {
            float2 i = math.floor(p), f = p - i;
            float2 u = f * f * (3f - 2f * f);
            return math.lerp(math.lerp(Hash(i), Hash(i + new float2(1, 0)), u.x), math.lerp(Hash(i + new float2(0, 1)), Hash(i + new float2(1, 1)), u.x), u.y);
        }

        public static float Lump(float2 m, float t)
            => Noise(m * 1.55f + new float2(t * .031f, -t * .023f)) * .65f + Noise(m * 3.7f + new float2(5.2f - t * .05f, 5.2f + t * .04f)) * .35f;

        public static float Shape(float h, float n) => h * math.lerp(1f, .3f + 1.6f * n * n, math.saturate(h / 3f));

        static int OffsetQ(int qa, int r) => qa + ((r - (r & 1)) >> 1);

        static float4 Hex(in NativeArray<float4> tiles, int w, int h, bool wrap, int q, int r)
        {
            if (r < 0 || r >= h) return float4.zero;
            if (wrap) q = ((q % w) + w) % w;
            else if (q < 0 || q >= w) return float4.zero;
            return tiles[r * w + q];
        }

        /// <summary>The field at a map position: (creatures, heap metres, burning), barycentric over the three nearest hexes.</summary>
        public static float3 Field(in NativeArray<float4> tiles, int w, int h, bool wrap, float2 m)
        {
            float r = m.y / 1.5f;
            float qa = m.x / 1.7320508f - r * .5f;
            float a0 = math.floor(qa), b0 = math.floor(r), fa = qa - a0, fb = r - b0;
            int ia = (int)a0, ib = (int)b0;
            float4 o;
            if (fa + fb < 1f)
                o = Hex(tiles, w, h, wrap, OffsetQ(ia, ib), ib) * (1f - fa - fb) + Hex(tiles, w, h, wrap, OffsetQ(ia + 1, ib), ib) * fa
                  + Hex(tiles, w, h, wrap, OffsetQ(ia, ib + 1), ib + 1) * fb;
            else
                o = Hex(tiles, w, h, wrap, OffsetQ(ia + 1, ib + 1), ib + 1) * (fa + fb - 1f) + Hex(tiles, w, h, wrap, OffsetQ(ia + 1, ib), ib) * (1f - fb)
                  + Hex(tiles, w, h, wrap, OffsetQ(ia, ib + 1), ib + 1) * (1f - fa);
            return o.xyz;
        }

        /// <summary>
        /// The heap's top above the ground at a map position, in metres (SE/MireSlick MireHeight without its noisy edge);
        /// mass = the creatures there.
        /// </summary>
        public static float Surface(in NativeArray<float4> tiles, int w, int h, bool wrap, float fuse, float cap, in NativeArray<float2> ocells, in MireObstParams op, in MireMoveSet mv, in MireWoundSet ws, float2 m, float t, out float mass, bool film = false)
        {
            float3 f = Field(tiles, w, h, wrap, m);
            mass = f.x;
            float boost = 0f, lift = mv.N > 0 ? mv.Lift(m, t, ref boost) : 0f;
            // blightfx: craters and lanes open holes in the slick (wmul), rims, banks and spills lift it (wlift)
            float wmul = 1f, wlift = ws.N > 0 ? ws.Heap(m, ref wmul) : 0f;
            if (film) fuse *= .35f;   // fb/tidemass: the film fuses from a third of the fuse (SE/MireSlick MireFused)
            float fused = math.max(math.saturate((f.x - fuse * .8f) / (fuse * .9f)) * (1f - f.z), boost) * wmul;
            float hh = Shape(f.y, Lump(m, t));
            float dens = math.saturate(f.x / math.max(1f, cap * 2f));
            float heave = (Noise(m * 2.3f + new float2(t * .8f, t * .55f)) - .5f) * (.25f + .7f * dens) * fused;
            float s = math.saturate(fused / .35f), smooth = s * s * (3f - 2f * s);
            float baseH = hh * smooth + .35f * fused + heave + .5f * math.saturate(fused * 3f);
            if (film)
            {
                // fb/tidemass: a film; the moves' tells and the wounds still lift it (a pile, a rim)
                baseH = FilmHeight * fused + heave * .08f;
                if (lift != 0f) baseH = math.max(baseH + lift * smooth * .5f, .02f * fused);
                if (wlift != 0f) baseH = math.max(baseH + wlift * smooth * .25f, 0f);
                return baseH;
            }
            if (op.N > 0 && fused > 0f)
            {
                float2 ob = MireObstacles.Sample(ocells, op, m, out float fade);
                baseH += Bank(ob, fade, dens, smooth, baseH);
            }
            if (lift != 0f) baseH = math.max(baseH + lift * smooth, .2f * fused);
            if (wlift != 0f) baseH = math.max(baseH + wlift * smooth, 0f);
            return baseH;
        }

        /// <summary>
        /// 2026-12-20 (mirepile; the user: "make the mire pile around trees and buildings and walls"): the heap banks up
        /// against what stands in it (MireObstacles), like a drift: the surface rises toward the obstacle by up to 1.5 m at
        /// a thin edge and 5.5 m where the mass is densest, reaching 4-9 m out (the heap mesh is ~4 m between vertices), but never past 70 % of the obstacle's height
        /// (a heap already taller than that is left as it is: a tree in the thick of it is simply engulfed). More than a
        /// metre inside a footprint the heap sinks to a 0.3 m skin (by 3 m in it is all gone), so a building taller than the
        /// heap stands up out of the drift round its walls instead of under a slab (one lower than the heap is engulfed). ob = (signed distance m, obstacle height m), fade = the field
        /// window's edge fade, fusedSmooth = smoothstep(0, .35, fused), heap = the surface there without the bank (m).
        /// Metres. SE/MireSlick MireBank: keep in step.
        /// </summary>
        public static float Bank(float2 ob, float fade, float dens, float fusedSmooth, float heap)
        {
            float reach = 4f + 5f * dens;
            float k = math.saturate(1f - math.max(ob.x, 0f) / reach);
            float hgt = math.min(math.max(0f, ob.y * .7f - heap), 1.5f + 4f * dens);
            float sink = math.smoothstep(1f, 3f, -ob.x) * fade * math.saturate((ob.y - heap) / 3f);
            return hgt * k * k * (3f - 2f * k) * fade * fusedSmooth * (1f - sink) - math.max(0f, heap - .3f) * sink;
        }
    }
}
