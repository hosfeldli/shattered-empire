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
        public NativeArray<float4> Tiles;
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

        public void Dispose() { if (Tiles.IsCreated) Tiles.Dispose(); }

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
        public static float Surface(in NativeArray<float4> tiles, int w, int h, bool wrap, float fuse, float cap, float2 m, float t, out float mass)
        {
            float3 f = Field(tiles, w, h, wrap, m);
            mass = f.x;
            float fused = math.saturate((f.x - fuse * .8f) / (fuse * .9f)) * (1f - f.z);
            float hh = Shape(f.y, Lump(m, t));
            float dens = math.saturate(f.x / math.max(1f, cap * 2f));
            float heave = (Noise(m * 2.3f + new float2(t * .8f, t * .55f)) - .5f) * (.25f + .7f * dens) * fused;
            float s = math.saturate(fused / .35f), smooth = s * s * (3f - 2f * s);
            return hh * smooth + .35f * fused + heave + .5f * math.saturate(fused * 3f);
        }
    }
}
