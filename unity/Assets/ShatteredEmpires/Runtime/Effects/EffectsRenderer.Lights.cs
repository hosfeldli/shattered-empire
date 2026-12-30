using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Light from effects (lighting pass, 2026-12-22, graphics queue step 2). Explosions, muzzle flashes, rocket launches
    /// and fires light what is around them. They used to be two small pools of URP point lights (8 flashes, 4 fires);
    /// URP's forward path then gave each instanced batch (all the trees, all the hulls) only the few lights it judged most
    /// important for the whole batch, so most flashes lit only the ground and a forest fire left the trunks around it as
    /// black silhouettes. Now every effect light is a candidate here; each frame the strongest (by brightness and reach,
    /// discounted by distance from the view focus) are chosen, up to <see cref="LightBudget"/> by the effects setting, and
    /// handed to every SE_Shade surface as two small global arrays (SECommon SE_FxLights). Nothing is allocated per frame.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxShaderLights = 32, MaxFlashes = 48, MaxCandidates = 160;
        static readonly int FxLightCountId = Shader.PropertyToID("_SE_FxLightCount"),
            FxLightPosId = Shader.PropertyToID("_SE_FxLightPos"), FxLightColorId = Shader.PropertyToID("_SE_FxLightColor");
        static readonly float3 FlashColor = Linear(1f, .63f, .28f), FireColor = Linear(1f, .5f, .18f);
        static float3 Linear(float r, float g, float b) { var c = new Color(r, g, b).linear; return new float3(c.r, c.g, c.b); }

        // short-lived flashes (map position, strength, reach, seconds left)
        readonly float4[] flashAt = new float4[MaxFlashes];   // xyz map position, w intensity
        readonly float2[] flashShape = new float2[MaxFlashes]; // x range, y life left
        // explosions lane (2026-12-22): each flash's own fade rate (per second; 22 the shared pop) and linear colour, so a
        // big blast's pulse is warmer and lasts longer (EffectsRenderer.Explosions BlastLight)
        readonly float[] flashDecay = new float[MaxFlashes];
        readonly float3[] flashTint = new float3[MaxFlashes];
        int flashCount;

        // this frame's candidates: xyz world position (wrapped to the view's image), w range; colour x intensity; score
        readonly float4[] candPos = new float4[MaxCandidates];
        readonly float3[] candColor = new float3[MaxCandidates];
        readonly float[] candScore = new float[MaxCandidates];
        int candCount;
        readonly Vector4[] shaderPos = new Vector4[MaxShaderLights], shaderColor = new Vector4[MaxShaderLights];
        int shownLights = -1;

        /// <summary>How many effect lights the surfaces may sum this frame: 32 on High and Ultra effects, 16 on Medium,
        /// none on Low (as before: the old pools were off below .7).</summary>
        int LightBudget => PerfFlags.OffFxLights ? 0 : Intensity >= .9f ? MaxShaderLights : Intensity >= .7f ? 16 : 0;
        /// <summary>Effect lights handed to the shaders last frame (for the perf overlay and captures).</summary>
        public int EffectLightsShown => math.max(0, shownLights);

        void FlashLight(float3 point, float scale) => FlashLight(point, 1.6f + scale * 2.2f, .8f + scale * 1.4f, .15f);

        /// <summary>A flash with its own strength and reach (flame2 2026-12-20: local flashes, e.g. a rocket launch or a
        /// flamer splash, that must not flood the ground around them), raised by <paramref name="lift"/> and lasting
        /// <paramref name="life"/> seconds (airhimars: the HIMARS mouth and backblast flashes are shorter). When all
        /// <see cref="MaxFlashes"/> are live the weakest is replaced.</summary>
        void FlashLight(float3 point, float intensity, float range, float lift, float life = .16f)
            => FlashLight(point, intensity, range, lift, life, 22f, FlashColor);

        /// <summary>Explosions lane (2026-12-22): a flash with its own fade rate (per second) and linear colour.</summary>
        void FlashLight(float3 point, float intensity, float range, float lift, float life, float decayRate, float3 color)
        {
            if (LightBudget == 0) return;
            int slot = flashCount;
            if (flashCount >= MaxFlashes)
            {
                slot = 0;
                float weakest = float.MaxValue;
                for (int i = 0; i < MaxFlashes; i++)
                {
                    float w = flashAt[i].w * flashShape[i].x * flashShape[i].y;
                    if (w < weakest) { weakest = w; slot = i; }
                }
            }
            else flashCount++;
            flashAt[slot] = new float4(point + new float3(0, lift, 0), intensity);
            flashShape[slot] = new float2(range, life);
            flashDecay[slot] = decayRate; flashTint[slot] = color;
        }

        void UpdateFlashes(float dt)
        {
            for (int i = 0; i < flashCount; i++)
            {
                flashShape[i].y -= dt;
                flashAt[i].w *= math.exp(-dt * flashDecay[i]);
                if (flashShape[i].y > 0f && flashAt[i].w > .02f) continue;
                flashCount--;
                flashAt[i] = flashAt[flashCount]; flashShape[i] = flashShape[flashCount];
                flashDecay[i] = flashDecay[flashCount]; flashTint[i] = flashTint[flashCount];
                i--;
            }
        }

        void ClearLights()
        {
            flashCount = 0; candCount = 0; fireLightCount = 0;
            if (shownLights != 0) { Shader.SetGlobalFloat(FxLightCountId, 0); shownLights = 0; }
        }

        /// <summary>One candidate light at a map position: scored by brightness x reach, discounted with distance from the
        /// view focus (a blast at the edge of the view loses to one at its centre).</summary>
        void LightCandidate(float3 mapPos, float3 color, float intensity, float range)
        {
            if (intensity <= .01f || range <= .01f) return;
            float dx = mapPos.x - ViewFocus.x, dz = mapPos.z - ViewFocus.z;
            if (viewPeriod > 0f) { float k = math.round(dx / viewPeriod) * viewPeriod; dx -= k; mapPos.x -= k; }
            float reach = ViewDistance * 1.3f + 4f;
            float d2 = dx * dx + dz * dz;
            if (d2 > reach * reach) return;
            float score = intensity * range * range / (1f + d2 / (reach * reach * .2f));
            int slot = candCount;
            if (candCount >= MaxCandidates)
            {
                slot = 0;
                for (int i = 1; i < MaxCandidates; i++) if (candScore[i] < candScore[slot]) slot = i;
                if (candScore[slot] >= score) return;
            }
            else candCount++;
            var w = MapSpace.W(mapPos);
            candPos[slot] = new float4(w, range);
            candColor[slot] = color * intensity;
            candScore[slot] = score;
        }

        /// <summary>Chooses this frame's lights and hands them to the shaders (called from Draw, once per frame).</summary>
        void FlushLights()
        {
            int budget = LightBudget;
            if (budget > 0)
            {
                for (int i = 0; i < flashCount; i++) LightCandidate(flashAt[i].xyz, flashTint[i], flashAt[i].w, flashShape[i].x);
                if (!FireMapOn)   // fb/firelook: the fire light map lights them instead (EffectsRenderer.FireLightMap.cs)
                {
                SubmitFireLights();
                SubmitFlameSpotLights();   // fb/flames: building, wreck, ground and jet fires (EffectsRenderer.Flames.cs)
                }
            }
            int n = math.min(budget, candCount);
            // partial selection: the n best to the front (n <= 32, candidates <= 160)
            for (int k = 0; k < n; k++)
            {
                int best = k;
                for (int i = k + 1; i < candCount; i++) if (candScore[i] > candScore[best]) best = i;
                if (best != k)
                {
                    (candScore[k], candScore[best]) = (candScore[best], candScore[k]);
                    (candPos[k], candPos[best]) = (candPos[best], candPos[k]);
                    (candColor[k], candColor[best]) = (candColor[best], candColor[k]);
                }
                var p = candPos[k];
                shaderPos[k] = new Vector4(p.x + 0f, p.y, p.z, 1f / (p.w * p.w));
                shaderColor[k] = new Vector4(candColor[k].x, candColor[k].y, candColor[k].z, 0f);
            }
            candCount = 0;
            if (n > 0)
            {
                Shader.SetGlobalVectorArray(FxLightPosId, shaderPos);
                Shader.SetGlobalVectorArray(FxLightColorId, shaderColor);
            }
            if (n != shownLights) { Shader.SetGlobalFloat(FxLightCountId, n); shownLights = n; }
        }
    }
}
