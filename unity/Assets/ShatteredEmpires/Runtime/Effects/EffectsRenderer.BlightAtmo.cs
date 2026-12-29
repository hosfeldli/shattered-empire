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

        /// <summary>
        /// fb/tideclean (2026-12-29; the user on a Brute attacking a base: the red-orange glow on the ground "should be
        /// removed"): set each frame while a Black Tide match plays (GameBootstrap.Horde). A fire's heat light then stays tight
        /// round the flames (it lights the burning building and what stands in the fire, not a wide orange pool over the
        /// ground and the swarm) and fires lay no glow decal on the ground (EffectsRenderer.Flames SubmitFlameSpotLights,
        /// Wildfire DrawFireGlow). Fewer, smaller lights: cheaper, never dearer.
        /// </summary>
        public bool TideCalm;

        /// <summary>A slow, wide, faint puff of spores over the slick at p, drifting with <paramref name="drift"/> (map units a second).</summary>
        public void SporeHaze(float3 p, float size, float alpha, float3 drift, float life = 9f)
        {
            if (Intensity < .3f) return;
            Emit(p, drift + new float3((R() - .5f) * .02f, .006f + R() * .006f, (R() - .5f) * .02f), size, size * .45f, life * (.8f + R() * .4f),
                SporeHazeA, SporeHazeB, alpha, false, 0, .1f, .004f);
        }

        /// <summary>One frame of a burning flare's glow (additive; <paramref name="life"/> about one frame, so call it every frame it burns).</summary>
        public void NightGlow(float3 p, float size, float3 color, float alpha, float life = .07f)
        {
            Emit(p, float3.zero, size, 0f, life, color, color * .8f, alpha, true, 3f, 1f, 0f);
        }

        /// <summary>One frame of an illumination flare's parachute: a small pale canopy, lit from below by
        /// <paramref name="lit"/> 0..1 (its own flare's burn).</summary>
        public void FlareCanopy(float3 p, float size, float lit, float life)
        {
            var c = math.lerp(new float3(.16f, .17f, .2f), new float3(.92f, .86f, .74f), lit);
            Emit(p, float3.zero, size, 0f, life, c, c, .95f, false, 0f, 1f, 0f);
        }

        /// <summary>The smoke a hanging flare trails: lit warm where it leaves the star, cooling to the night's blue-grey as it
        /// spreads, lingers and drifts (the trail stays up as the flare sinks under it).</summary>
        public void FlareSmoke(float3 p, float size, float3 drift)
        {
            Emit(p, drift + new float3((R() - .5f) * .004f, .004f, (R() - .5f) * .004f), size, size * 2.2f, 5f + R() * 1.5f,
                new float3(.88f, .84f, .76f), new float3(.2f, .22f, .27f), .3f, false, 0, .6f, .002f);
        }

        /// <summary>A night wave: a muzzle flash or a burst lights the ground round it for a moment (the pooled combat lights).</summary>
        public void NightFlash(float3 p, float intensity, float range, float life = .1f) => FlashLight(p, intensity, range, .06f, life);
    }
}
