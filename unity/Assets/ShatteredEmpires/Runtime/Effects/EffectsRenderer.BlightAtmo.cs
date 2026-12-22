using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// The Blight's atmosphere (blightatmo 2026-12-22, Round 3 "Blight look"): spore haze drifting over the slick, and the
    /// light of a night wave (an illumination flare's glow and smoke, muzzle flashes lit as pooled lights). Thin public
    /// wrappers over the shared particle ring and the pooled combat lights; the Blight side (Horde/BlightNight.cs,
    /// GameBootstrap.BlightAtmo.cs) decides where and how often. Map space (x, height, z).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly float3 SporeHazeA = new float3(.34f, .4f, .27f), SporeHazeB = new float3(.27f, .31f, .24f);

        /// <summary>A slow, wide, faint puff of spores over the slick at p, drifting with <paramref name="drift"/> (map units a second).</summary>
        public void SporeHaze(float3 p, float size, float alpha, float3 drift, float life = 9f)
        {
            if (Intensity < .3f) return;
            Emit(p, drift + new float3((R() - .5f) * .02f, .006f + R() * .006f, (R() - .5f) * .02f), size, size * .45f, life * (.8f + R() * .4f),
                SporeHazeA, SporeHazeB, alpha, false, 0, .1f, .004f);
        }

        /// <summary>One frame of a burning flare's glow (additive, short-lived: call it every frame it burns).</summary>
        public void NightGlow(float3 p, float size, float3 color, float alpha)
        {
            Emit(p, float3.zero, size, 0f, .07f, color, color * .8f, alpha, true, 3f, 1f, 0f);
        }

        /// <summary>The smoke a hanging flare trails (a pale puff that lingers and drifts).</summary>
        public void FlareSmoke(float3 p, float size, float3 drift)
        {
            Emit(p, drift + new float3(0, .01f, 0), size, size * 1.6f, 3.5f + R(), new float3(.62f, .62f, .6f), new float3(.4f, .41f, .42f), .22f, false, 0, .5f, .005f);
        }

        /// <summary>A night wave: a muzzle flash or a burst lights the ground round it for a moment (the pooled combat lights).</summary>
        public void NightFlash(float3 p, float intensity, float range, float life = .1f) => FlashLight(p, intensity, range, .06f, life);
    }
}
