using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Armour results made readable (world pass 2026-12-12; server combat 'hit' events carry ar, docs/balance/DESIGN.md
    /// §Readability). A round that bounces throws a bright fan of sparks off the plate and nothing else, so the player
    /// sees it did no harm; a frontal penetration punches a white-hot jet into the hull; a side or rear penetration
    /// also blows spall and a puff of dark smoke out of the struck face, the hit that hurts most. All through the shared
    /// particle pool: 8-16 particles a hit.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>A round glancing off armour: from = where it came from (map), p = the strike point (map).</summary>
        public void Ricochet(float3 p, float3 from)
        {
            var incoming = math.normalizesafe(p - from, new float3(0, 0, 1));
            // reflected off a roughly vertical plate: the horizontal component flips, everything climbs
            var bounce = math.normalizesafe(new float3(-incoming.x * .6f, .55f, -incoming.z * .6f) + new float3(incoming.x, 0, incoming.z) * .5f);
            Emit(p, float3.zero, .02f, .05f, .05f, new float3(1f, .97f, .85f), new float3(1f, .75f, .4f), 1f, true, 2.2f);
            int n = 6 + (int)(4 * Intensity);
            for (int k = 0; k < n; k++)
            {
                var v = math.normalizesafe(bounce + RandDir() * .45f) * (1.3f + R() * 1.4f);
                Emit(p, v, .005f, 0, .18f + R() * .2f, new float3(1f, .92f, .7f), new float3(1f, .5f, .15f), 1f, true, 2.5f, 1.2f, -2f, Streak, default, true);
            }
            // the round itself skipping away: one long faint streak along the bounce
            Emit(p, bounce * 6f, .006f, 0, .12f, new float3(1f, .85f, .55f), new float3(1f, .6f, .3f), .8f, true, 2f, 0, -1f, Streak, bounce * .15f);
        }

        /// <summary>A penetrating hit on a vehicle: flank = a side or rear penetration (spall and smoke out of the hull).</summary>
        public void Penetration(float3 p, float3 from, bool flank)
        {
            var dir = math.normalizesafe(p - from, new float3(0, 0, 1));
            // the white-hot jet driving into the hull, and a flash at the entry hole
            Emit(p, float3.zero, .03f, .12f, .07f, new float3(1f, .95f, .8f), new float3(1f, .55f, .2f), 1f, true, 2.6f);
            for (int k = 0; k < 5; k++)
                Emit(p, (dir + RandDir() * .25f) * (2f + R() * 1.5f), .006f, 0, .1f + R() * .08f, new float3(1f, .9f, .6f), new float3(1f, .45f, .1f), 1f, true, 2.5f, 2f, 0, Streak, default, true);
            FlashLight(p, flank ? .3f : .18f);
            if (!flank) return;
            // spall: molten fragments blown back out of the struck face, and a puff of dark smoke from inside
            int n = 5 + (int)(4 * Intensity);
            for (int k = 0; k < n; k++)
            {
                var v = (-dir * .6f + RandDir() * .7f + new float3(0, .5f, 0)) * (1f + R());
                Emit(p, v, .005f, 0, .3f + R() * .3f, new float3(1f, .7f, .3f), new float3(.8f, .25f, .05f), 1f, true, 2f, .8f, -2.4f, Streak, default, true);
            }
            for (int k = 0; k < 2; k++)
                Emit(p + new float3(0, .02f, 0), new float3(Wind.x * .05f, .12f + R() * .06f, Wind.z * .05f) - dir * .05f, .04f, .12f, 1.8f + R(),
                    new float3(.14f, .13f, .12f), new float3(.32f, .31f, .3f), .5f, false, 0, .8f, .05f);
            ShakeAt(p, .03f);
        }

        /// <summary>
        /// Suppressive fire landing around a pinned squad (unit flags: suppression 2-3): dust kicks in the ground and
        /// the odd round snapping past. Call a few times a second per suppressed squad near the view.
        /// </summary>
        public void SuppressionKicks(float3 p, float level, float floorY)
        {
            int n = level >= 3 ? 2 : 1;
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f, d = .05f + R() * .18f;
                var at = new float3(p.x + math.cos(a) * d, floorY + .005f, p.z + math.sin(a) * d);
                Emit(at, new float3((R() - .5f) * .1f, .35f + R() * .3f, (R() - .5f) * .1f), .012f, .05f, .5f + R() * .3f,
                    new float3(.45f, .4f, .33f), new float3(.6f, .56f, .5f), .55f, false, 0, 2f, -1.5f);
            }
        }
    }
}
