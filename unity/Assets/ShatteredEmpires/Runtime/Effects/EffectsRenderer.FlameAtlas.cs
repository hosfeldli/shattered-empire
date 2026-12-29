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
        static readonly int FlameFlowId = Shader.PropertyToID("_SE_FlameFlow"), FlameProcId = Shader.PropertyToID("_SE_FlameProc");   // fb/firelook
        const int AtlasFrames = 8, AtlasFrame = 48;
        static Texture2D flameAtlas;
        /// <summary>While set, Flame particles emitted use the flipbook (stretch flag 8 in the particle record).</summary>
        bool emitFlipbook;

        static void EnsureFlameAtlas()
        {
            if (flameAtlas != null) return;
            // fb/firelook: the procedural flame tongues (Billboard.shader SE_ProcFlame) are the default; -perf-off flameproc draws
            // the flipbook below
            Shader.SetGlobalVector(FlameProcId, new Vector4(PerfFlags.OffFlameProc ? 0f : 1f, 3f, 0f, 0f));
            // flame2 (2026-12-20): the simulated fire flipbook (Resources/Textures/FlameAtlas.png, 8 x 8 frames of 128 x 256,
            // tools/blender/build_flame_flipbook.py); the procedural bake below stays the fallback
            var baked = Resources.Load<Texture2D>("Textures/FlameAtlas");
            if (baked != null)
            {
                flameAtlas = baked;
                Shader.SetGlobalTexture(FlameAtlasId, flameAtlas);
                // fb/firelook: its optical flow (tools/blender/build_flame_flow.py) for the motion-vector blend; without it the
                // shader's flow sample reads a linear mid grey (no motion) and the blend is the old crossfade
                var flow = Resources.Load<Texture2D>("Textures/FlameFlow");
                if (flow == null)
                {
                    flow = new Texture2D(1, 1, TextureFormat.RGBA32, false, true) { name = "SE flame flow (none)" };
                    flow.SetPixel(0, 0, new Color32(128, 128, 0, 255)); flow.Apply(false, true);
                }
                Shader.SetGlobalTexture(FlameFlowId, flow);
                return;
            }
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
                        // 2026-12-19 (verification: the fires read as smooth cones): a second, faster curl so the tongue
                        // sways, forks and throws off licks instead of keeping one tapered outline
                        float warp2 = noise.snoise(new float4(u * 4.3f + 5f, v * 3.1f, tc * 1.4f, ts * 1.4f));
                        float n = 0, amp = .5f, fq = 1f, sum = 0;
                        for (int o = 0; o < 5; o++)
                        {
                            n += amp * noise.snoise(new float4((u + warp * .12f * v) * 3.2f * fq, v * 2.4f * fq, tc * fq * .7f + o * 3.1f, ts * fq * .7f));
                            sum += amp; amp *= .5f; fq *= 2.05f;
                        }
                        n = n / sum * .5f + .5f;
                        float centre = .5f + warp * .17f * v + warp2 * .07f * v;
                        // visfix 2026-12-19: a narrower root (at .46 it filled the frame and was cut off square at the frame's sides)
                        float width = math.lerp(.32f, .08f, math.pow(v, 1.1f));
                        float body = 1f - math.smoothstep(width * .15f, width, math.abs(u - centre) + (n - .5f) * .5f * (.4f + v));
                        body *= math.smoothstep(0f, .06f, v) * (1f - math.smoothstep(.34f + n * .58f, .99f, v));
                        body *= math.smoothstep(.30f, .62f, n + (1f - v) * .34f);   // holes and torn-off licks toward the top
                        body *= math.smoothstep(0f, .14f, u) * math.smoothstep(1f, .86f, u);   // never touches the frame's sides
                        body *= math.smoothstep(0f, .16f, v + (.5f - math.abs(u - centre)) * .12f - .04f);   // a rounded root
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
            if (TonguesOn) { EmitTongue(mapPos, mapVel, size, grow, life, alpha, heat, drag, rise, false); return; }   // fb/firelook: a 3D tongue (FlameTongues.cs)
            EnsureFlameAtlas();
            emitFlipbook = true;
            Emit(mapPos, mapVel, size, grow, life, c0, c1, alpha, true, heat, drag, rise, Flame);
            emitFlipbook = false;
        }

        /// <summary>fb/flames: an alpha-blended flipbook flame body (the smoke ring, drawn under the additive cores): it occludes
        /// what is behind it, so a fire reads as a solid mass over bright daylight ground, and its tips cool to soot
        /// (Billboard.shader, _SE_FlameLook).</summary>
        void EmitFlipbookBody(float3 mapPos, float3 mapVel, float size, float grow, float life, float3 c0, float3 c1, float alpha, float heat, float drag, float rise)
        {
            if (TonguesOn) { EmitTongue(mapPos, mapVel, size, grow, life, alpha, heat, drag, rise, true); return; }   // fb/firelook
            EnsureFlameAtlas();
            emitFlipbook = true;
            Emit(mapPos, mapVel, size, grow, life, c0, c1, alpha, false, heat, drag, rise, Flame);
            emitFlipbook = false;
        }
    }
}
