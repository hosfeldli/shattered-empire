using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Strategic missile presentation beyond the cloud itself (nuke pass, 2026-12-13; docs/WORLD_VISUAL_PASS.md "Nuke"):
    /// - <see cref="NukeAftermath"/>: what a detonation leaves on the ground: a scorched, churned blast disc in the damage mask,
    ///   burnt earth marks across the core, fires (a firestorm) and smouldering smoke in the core, flung debris, and the
    ///   camera shake arriving with the shock front (by distance) instead of at the flash.
    /// - <see cref="FalloutHaze"/>: the lingering contamination over a fallout zone, a thin, low, sickly haze (a few puffs a second).
    /// - <see cref="SiloVent"/>: an armed silo breathing steam from its vents (launch prep).
    /// - <see cref="SiloLaunchPrep"/>: the doors' blow-out at launch: a ring of steam and dust thrown off the pad.
    /// All particles come from the shared pool, scaled by Effects quality; the event costs nothing once it has passed.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        float nukeShakeAt = -1f, nukeShakeAmount;

        /// <summary>A detonation's ground aftermath at map point p; radius is the server's blast radius (7.5); delay the sound's travel time.</summary>
        public void NukeAftermath(float3 p, float radius, float delay)
        {
            float q = math.max(.35f, Intensity), floor = GroundOr(p);
            var g = new float3(p.x, floor, p.z);
            // the flash lights the whole scene a little longer than any shell's
            Flash = math.max(Flash, 1.45f);
            // scorched, churned ground: the core burnt black, the blast disc torn and singed out to its edge
            StampDamage(g, radius * .55f, .9f, 1f);
            StampDamage(g, radius * .95f, .45f, .55f);
            for (int k = 0; k < 7; k++)
            {
                float a = k * 6.283f / 7 + R() * .6f, d = k == 0 ? 0 : radius * (.18f + R() * .22f);
                Scorch(g + new float3(math.cos(a) * d, 0, math.sin(a) * d), radius * (k == 0 ? .34f : .16f + R() * .08f));
            }
            // a firestorm in the core and smouldering ground around it for a minute or more
            int fires = (int)(10 * q);
            for (int k = 0; k < fires; k++)
            {
                float a = R() * 6.283f, d = radius * (.12f + R() * .38f);
                var at = new float3(p.x + math.cos(a) * d, 0, p.z + math.sin(a) * d);
                at.y = GroundOr(at) + .04f;
                AddEmitter(at, .26f + R() * .14f, 45f + R() * 40f, EmitterFire);
            }
            for (int k = 0; k < (int)(6 * q); k++)
            {
                float a = R() * 6.283f, d = radius * (.3f + R() * .45f);
                var at = new float3(p.x + math.cos(a) * d, 0, p.z + math.sin(a) * d);
                at.y = GroundOr(at) + .05f;
                AddEmitter(at, .4f + R() * .2f, 70f + R() * 50f, EmitterSmoke);
            }
            // debris: masonry, earth and burning fragments thrown out of the core
            for (int k = 0; k < (int)(36 * q); k++)
            {
                var v = new float3(R() - .5f, .9f + R() * 1.2f, R() - .5f) * new float3(radius * .9f, 2.2f, radius * .9f);
                float s = .03f + R() * .05f, c = .16f + R() * .1f;
                EmitDebris(g + new float3(0, .2f, 0), v, s, 6f + R() * 4f, new float3(c, c * .95f, c * .9f), floor, -3.4f);
            }
            for (int k = 0; k < (int)(16 * q); k++)
                Emit(g + new float3(0, .3f, 0), new float3(R() - .5f, .8f + R(), R() - .5f) * new float3(radius * .7f, 3f, radius * .7f), .02f, 0, 1.8f + R(),
                    new float3(1f, .75f, .35f), new float3(.9f, .25f, .05f), 1f, true, 2.2f, .2f, -2.4f, Streak, default, true);
            // the shock arrives with the sound: a strong shake then (a small kick at the flash)
            ShakeAt(p, .35f);
            nukeShakeAt = fxClock + delay; nukeShakeAmount = 1.3f;
            nukeShakePoint = p;
        }
        float3 nukeShakePoint;

        /// <summary>Called from Update: the delayed shock-front shake (see <see cref="NukeAftermath"/>).</summary>
        void UpdateNuke()
        {
            if (nukeShakeAt < 0f || fxClock < nukeShakeAt) return;
            nukeShakeAt = -1f;
            // a strategic shock is felt well beyond the frame: the reach is the view's, doubled
            float dx = nukeShakePoint.x - ViewFocus.x, dz = nukeShakePoint.z - ViewFocus.z;
            if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
            float k = math.saturate(1f - math.sqrt(dx * dx + dz * dz) / math.max(30f, ViewDistance * 2.2f));
            Shake = math.max(Shake, nukeShakeAmount * (.25f + .75f * k));
        }

        /// <summary>A fallout zone's haze (call about twice a second while the zone lives; strength 1 fresh, 0 gone).</summary>
        public void FalloutHaze(float3 p, float radius, float strength)
        {
            int n = strength > .5f ? 2 : 1;
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f, d = radius * math.sqrt(R()) * .9f;
                var at = new float3(p.x + math.cos(a) * d, 0, p.z + math.sin(a) * d);
                at.y = GroundOr(at) + .15f + R() * .25f;
                float g = R() * .04f;
                Emit(at, Wind * .05f + new float3(0, .01f, 0), radius * .22f, radius * .12f, 5f + R() * 3f,
                    new float3(.46f + g, .48f + g, .36f + g), new float3(.40f, .43f, .33f), .12f + .14f * strength, false, 0, .6f, .002f);
            }
            if (R() < .35f * strength)   // embers still glowing in the scorched core
            {
                float a = R() * 6.283f, d = radius * .4f * R();
                var at = new float3(p.x + math.cos(a) * d, 0, p.z + math.sin(a) * d);
                at.y = GroundOr(at) + .03f;
                Emit(at, new float3(0, .08f, 0), .012f, 0, 1.2f + R(), new float3(1f, .55f, .2f), new float3(.6f, .12f, .03f), .9f, true, 1.8f, .3f, .05f);
            }
        }

        /// <summary>An armed silo breathing steam from its vents (call about once a second); atMouth: p is the vent's mouth itself.</summary>
        public void SiloVent(float3 p, float size, bool atMouth = false)
        {
            var at = atMouth ? p + new float3((R() - .5f) * .06f, 0, (R() - .5f) * .06f) : new float3(p.x + (R() - .5f) * size * .4f, GroundOr(p) + size * .35f, p.z + (R() - .5f) * size * .4f);
            Emit(at, Wind * .2f + new float3(0, .22f + R() * .1f, 0), size * .14f, size * .3f, 2.4f + R(),
                new float3(.92f, .92f, .9f), new float3(.84f, .85f, .87f), .32f, false, 0, .7f, .04f);
        }

        /// <summary>Seconds after a launch that the motor lights: the blast doors run apart over .7 s (CityRenderer.SiloDoorOpen).</summary>
        const float SiloIgnition = .35f;

        /// <summary>
        /// The launch itself, on top of <see cref="MissileLaunch"/>: the doors blow steam and dust off the pad in a ring, a
        /// hot plume roars up out of the shaft and a thick smoke column stands over the silo for most of a minute.
        /// </summary>
        public void SiloLaunchPrep(float3 p)
        {
            float q = math.max(.4f, Intensity), floor = GroundOr(p);
            var g = new float3(p.x, math.max(floor + .05f, p.y), p.z);   // p: the mouth of the shaft, on the launch block's deck
            for (int k = 0; k < (int)(26 * q); k++)
            {
                float a = k * 6.283f / (26 * q) + R() * .2f;
                var side = new float3(math.cos(a), 0, math.sin(a));
                Emit(g + side * .2f, side * (1.4f + R() * .9f) + new float3(0, .05f + R() * .1f, 0), .16f, .7f, 3.5f + R() * 2.5f,
                    new float3(.86f, .84f, .8f), new float3(.62f, .6f, .56f), .55f, false, 0, 1.6f, .03f);
            }
            emitDelay = SiloIgnition;   // the plume and the column follow when the doors stand half open
            for (int k = 0; k < (int)(10 * q); k++)   // the hot plume out of the shaft
                Emit(g + new float3(0, .1f + k * .12f, 0), new float3((R() - .5f) * .2f, 1.4f + R() * .8f, (R() - .5f) * .2f), .18f, .35f, .7f + R() * .4f,
                    new float3(1f, .86f, .55f), new float3(1f, .42f, .12f), 1f, true, 3.2f, 1.2f, 0);
            for (int k = 0; k < (int)(12 * q); k++)   // the column that stands over the silo
                Emit(g + new float3((R() - .5f) * .3f, .2f + k * .35f, (R() - .5f) * .3f), Wind * .08f + new float3(0, .18f + R() * .12f, 0), .35f, .8f, 16f + R() * 10f,
                    new float3(.82f, .81f, .79f), new float3(.6f, .6f, .61f), .5f, false, 0, .4f, .03f);
            emitDelay = 0f;
            AddEmitter(g, .32f, 25f, EmitterSmoke);
            ShakeAt(p, .7f);
        }
    }
}
