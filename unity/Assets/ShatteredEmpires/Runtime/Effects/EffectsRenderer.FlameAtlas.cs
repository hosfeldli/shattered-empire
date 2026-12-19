using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// R6 (feedback 2026-12-18): a flipbook for fire. An 8 x 8 atlas of 48-pixel frames that loop (time runs round a circle
    /// in 4D simplex noise, so frame 63 flows into frame 0): a turbulent tongue, wide and hot at the root, breaking into
    /// licks and loose wisps at the top, with five octaves of detail the per-pixel procedural flame cannot afford. r is
    /// heat (the shader colours it white-yellow at the core through orange to deep red), a is the shape. Built once,
    /// lazily, on the first fire (about 0.6 M noise samples), and shared through the global _SE_FlameAtlas. Particles opt in
    /// with <see cref="EmitFlipbook"/> around their Flame emissions; the procedural tongue stays the fallback.
    /// The plan suggested a Blender smoke-sim render; this procedural bake needs no asset pipeline step and can be swapped
    /// for a rendered atlas later (same layout: 8 x 8 frames, r heat, a alpha).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly int FlameAtlasId = Shader.PropertyToID("_SE_FlameAtlas");
        const int AtlasFrames = 8, AtlasFrame = 48;
        static Texture2D flameAtlas;
        /// <summary>While set, Flame particles emitted use the flipbook (stretch flag 8 in the particle record).</summary>
        bool emitFlipbook;

        static void EnsureFlameAtlas()
        {
            if (flameAtlas != null) return;
            int size = AtlasFrames * AtlasFrame;
            var px = new Color32[size * size];
            for (int f = 0; f < AtlasFrames * AtlasFrames; f++)
            {
                float th = f * 2f * math.PI / (AtlasFrames * AtlasFrames);
                float tc = math.cos(th) * 1.3f, ts = math.sin(th) * 1.3f;
                int ox = (f % AtlasFrames) * AtlasFrame, oy = (f / AtlasFrames) * AtlasFrame;
                for (int y = 0; y < AtlasFrame; y++)
                    for (int x = 0; x < AtlasFrame; x++)
                    {
                        float u = (x + .5f) / AtlasFrame, v = (y + .5f) / AtlasFrame;
                        // the rising, curling body: domain-warped noise, looping in time
                        float warp = noise.snoise(new float4(u * 2.1f, v * 1.6f - .4f, tc, ts));
                        float n = 0, amp = .5f, fq = 1f, sum = 0;
                        for (int o = 0; o < 5; o++)
                        {
                            n += amp * noise.snoise(new float4((u + warp * .12f * v) * 3.2f * fq, v * 2.4f * fq, tc * fq * .7f + o * 3.1f, ts * fq * .7f));
                            sum += amp; amp *= .5f; fq *= 2.05f;
                        }
                        n = n / sum * .5f + .5f;
                        float centre = .5f + warp * .09f * v;
                        float width = math.lerp(.44f, .05f, math.pow(v, 1.2f));
                        float body = 1f - math.smoothstep(width * .12f, width, math.abs(u - centre) + (n - .5f) * .28f);
                        body *= math.smoothstep(0f, .07f, v) * (1f - math.smoothstep(.42f + n * .5f, .99f, v));
                        body *= math.smoothstep(.22f, .6f, n + (1f - v) * .28f);
                        float heat = math.saturate((1f - v) * .85f + (n - .5f) * .8f + .15f) * math.saturate(body * 1.6f);
                        px[(oy + y) * size + ox + x] = new Color32((byte)(heat * 255), 0, 0, (byte)(math.saturate(body) * 255));
                    }
            }
            flameAtlas = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            { name = "SE flame flipbook", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            flameAtlas.SetPixels32(px);
            flameAtlas.Apply(false, true);
            Shader.SetGlobalTexture(FlameAtlasId, flameAtlas);
        }

        /// <summary>Emit a flipbook flame tongue (map units; same parameters as a Flame-kind Emit).</summary>
        void EmitFlipbook(float3 mapPos, float3 mapVel, float size, float grow, float life, float3 c0, float3 c1, float alpha, float heat, float drag, float rise)
        {
            EnsureFlameAtlas();
            emitFlipbook = true;
            Emit(mapPos, mapVel, size, grow, life, c0, c1, alpha, true, heat, drag, rise, Flame);
            emitFlipbook = false;
        }
    }
}
