using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// R42 (feedback 2026-12-18, user: "the autonomous tank should have a railgun that has a clear firing with a blue blast
    /// when it fires"). The server charges the gun (a 'charge' event, def.charge seconds) and then fires a near-instant slug
    /// (a 'launch' event, weapon 'railgun'). Drawn from pooled particles only (no allocation, no per-unit objects):
    /// <list type="bullet">
    /// <item><see cref="RailCharge"/>: blue sparks drawn into the muzzle and a core glow that swells over the charge;</item>
    /// <item><see cref="RailgunShot"/>: an instant blue-white beam to the target with a wide soft halo, a lingering ion trail
    /// that drifts and fades along the line, a blue shock ring and flash at the muzzle, a small refraction pulse (behind the
    /// quality tiers through <see cref="Distortion"/>), and blue-white sparks where the slug strikes.</item>
    /// </list>
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly float3 RailHot = new float3(.82f, .95f, 1f), RailBlue = new float3(.25f, .62f, 1f), RailDeep = new float3(.12f, .32f, 1f);

        public void RailCharge(float3 muzzle, float3 direction, float duration)
        {
            var forward = math.normalizesafe(new float3(direction.x, 0, direction.z), new float3(0, 0, 1));
            var side = new float3(forward.z, 0, -forward.x);
            duration = math.clamp(duration, .2f, 1.5f);
            int sparks = (int)(10 * math.max(.4f, Intensity));
            for (int k = 0; k < sparks; k++)
            {
                // sparks spiral in from a small shell around the muzzle, arriving as the charge completes
                emitDelay = duration * (k / (float)sparks) * .85f;
                float a = R() * 6.283f;
                var offset = side * math.cos(a) * .09f + new float3(0, math.sin(a) * .07f, 0) - forward * (.02f + R() * .05f);
                float life = .16f + R() * .08f;
                Emit(muzzle + offset, -offset / life, .008f, -.02f, life, RailHot, RailBlue, .95f, true, 2.2f, 0, 0, Streak, -offset * .35f);
            }
            for (int k = 0; k < 5; k++)
            {
                // the core glow swells: each puff a little larger and brighter than the last
                emitDelay = duration * k / 5f;
                float s = .018f + .012f * k;
                Emit(muzzle, float3.zero, s, .02f, duration / 5f + .06f, RailHot, RailBlue, .55f + .08f * k, true, 1.8f);
            }
            emitDelay = 0f;
        }

        public void RailgunShot(float3 muzzle, float3 target)
        {
            var d = target - muzzle;
            float len = math.length(d);
            if (len < .05f) return;
            var dir = d / len;
            var side = math.normalizesafe(new float3(dir.z, 0, -dir.x));
            // the beam: bright core segments and a wider, softer halo, all born at once (it reads as instant)
            int segments = math.clamp((int)(len / .3f) + 1, 2, 24);
            float seg = len / segments;
            for (int i = 0; i < segments; i++)
            {
                var at = muzzle + dir * (seg * (i + .5f));
                Emit(at, float3.zero, .012f, 0, .22f, RailHot, RailBlue, 1f, true, 2.8f, 0, 0, Streak, dir * seg * .55f);
                Emit(at, float3.zero, .04f, .02f, .32f, RailBlue, RailDeep, .35f, true, 1.6f, 0, 0, Streak, dir * seg * .6f);
            }
            // the ion trail: soft blue motes along the line that linger, drift and fade
            int motes = (int)math.clamp(len / .14f * math.max(.4f, Intensity), 4, 40);
            for (int i = 0; i < motes; i++)
            {
                emitDelay = R() * .08f;
                var at = muzzle + dir * (len * (i + R()) / motes) + side * (R() - .5f) * .02f;
                var drift = side * (R() - .5f) * .05f + new float3(0, .02f + R() * .03f, 0);
                Emit(at, drift, .018f + R() * .01f, .05f, 1.1f + R() * .7f, RailBlue, RailDeep, .4f, true, .9f, 1.2f, .01f);
            }
            emitDelay = 0f;
            // the muzzle: a blue-white flash, a forward streak and the shock ring
            Emit(muzzle + dir * .03f, float3.zero, .07f, .3f, .09f, RailHot, RailBlue, 1f, true, 2f);
            Emit(muzzle + dir * .05f, float3.zero, .05f, 0, .08f, RailHot, RailBlue, 1f, true, 2f, 0, 0, Streak, dir * .35f);
            Emit(muzzle, float3.zero, .05f, 1.4f, .32f, RailHot, RailBlue, .75f, true, 1.4f, 0, 0, Ring);
            Emit(muzzle + dir * .06f, float3.zero, .03f, .9f, .22f, RailHot, RailBlue, .6f, true, 1.4f, 0, 0, Ring);
            Distortion(muzzle + dir * .05f, .35f, .3f, .45f);
            // the strike: blue-white sparks thrown back along the line and outwards
            for (int k = 0; k < 8 * Intensity; k++)
                Emit(target, (RandDir() * .6f - dir * .5f) * (R() + .6f), .005f, 0, .2f + R() * .2f, RailHot, RailBlue, .95f, true, 2.2f, .5f, -1f, Streak, default, true);
            Emit(target, float3.zero, .05f, .25f, .12f, RailHot, RailBlue, .9f, true, 1.6f);
            FlashLight(muzzle, .9f);
            ShakeAt(muzzle, .03f);
        }
    }
}
