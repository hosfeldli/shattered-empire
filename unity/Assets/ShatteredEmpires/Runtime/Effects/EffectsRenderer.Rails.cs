using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/heli (2026-12-23, user: "The helicopter should launch the missiles straight in front of it, this will help with
    /// the body cam as well. It doesn't need to continuously fly, it can line up the shots"). A round fired from an
    /// aircraft's weapon rail (the helicopter's rocket pods and missile racks, the Warthog's pods, the fighter jet's wing
    /// rails: UnitRenderer.TryAirRail) leaves the rail along the airframe's nose, slow at first and accelerating, flies
    /// straight out ahead for the first part of its flight and only then curves onto the target (RailPosition), arriving
    /// at the server's impact time. The server only lets an attack helicopter fire with its nose on the target, so its
    /// rounds fly almost straight; a jet's missile (fired within its 60 degree cone) swings round more. Seen through the
    /// helicopter's body cam (its nose sight), the rounds leave from beside and below the lens straight ahead into the view.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>Progress at the start relative to the mean speed (the rest is the quadratic acceleration).</summary>
        const float RailKick = .3f;
        /// <summary>Length of the straight leg out of the rail: a share of the range, capped (map units).</summary>
        const float RailLead = .45f, RailLeadMax = 1.2f;

        /// <summary>Where a rail-launched round is at fraction t of its flight (map space): a cubic Bezier whose first leg lies along the rail.</summary>
        static float3 RailPosition(in Flight f, float t)
        {
            float s = RailKick * t + (1f - RailKick) * t * t;
            float dist = math.distance(f.From, f.To);
            var p1 = f.From + f.Dir * math.min(RailLeadMax, dist * RailLead);
            var p2 = p1 + (f.To - p1) * .4f;
            float u = 1f - s;
            return u * u * u * f.From + 3f * u * u * s * p1 + 3f * u * s * s * p2 + s * s * s * f.To;
        }

        /// <summary>
        /// The round leaving its rail at <paramref name="from"/> along <paramref name="axis"/> (map space): a small flash at
        /// the mouth, a short back-blast and a puff of smoke blown back past the pod (no ground dust: it is airborne).
        /// </summary>
        public void RailLaunch(float3 from, float3 axis, bool missile)
        {
            float k = missile ? 1.25f : 1f;
            FlashLight(from + axis * .02f, 1.2f * k, .35f, 0f, .09f);
            Blast?.Invoke(from, .1f * k);
            // (aircombat: the flash held to ~10 px on screen, so a launch reads from the command view)
            Emit(from + axis * .01f, axis * .25f, math.max(.022f * k, PixelWorld(10f)), .04f, .07f, new float3(1f, .95f, .8f), new float3(1f, .6f, .24f), .9f, true, 3f);
            Emit(from - axis * .03f, -axis * .3f, .02f * k, .06f, .1f, new float3(1f, .84f, .5f), new float3(1f, .42f, .14f), .75f, true, 2.2f);
            int n = (int)(4 * math.max(.5f, Intensity));
            for (int i = 0; i < n; i++)
            {
                var v = -axis * (.25f + R() * .3f) + RandDir() * .06f + new float3(0, -.05f, 0);
                float g = R() * .06f;
                Emit(from - axis * .04f + RandDir() * .006f, v, .014f * k, .06f, .9f + R() * .6f,
                    new float3(.82f + g, .81f + g, .78f + g), new float3(.64f, .65f, .64f), .42f, false, 0, 2f, .01f);
            }
        }
    }
}
