using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// What the barracks upgrades look like in battle (server actionUpgrades.js event flags): a grenade lands and
    /// throws a ring of dust over the troops in cover (the server's area burst); a squad's anti-tank rocket leaves
    /// with a back-blast and a smoke trail; a marksman's shot is one long, bright, fast streak; a round stopped by a
    /// plate carrier strikes a small spark. Pooled particles only.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>The grenade's area burst where it lands: a low ring of dust and thrown earth (the blast itself comes from the impact event).</summary>
        public void GrenadeBurst(float3 p)
        {
            float floor = GroundAt != null ? GroundAt(p.x, p.z) : p.y;
            var g = new float3(p.x, floor + .01f, p.z);
            // R48 (2026-12-18, user: shrink the small munitions): a hand grenade at man scale. Its dust ring reached ~14 m and
            // its cloud ~6 m puffs; now a ring of ~4 m, a short flash and a tight, low cloud
            Emit(g, float3.zero, .03f, .3f, .45f, new float3(.52f, .47f, .38f), new float3(.58f, .55f, .5f), .45f, false, 0, 0, 0, Ring);
            Emit(g + new float3(0, .012f, 0), float3.zero, .022f, .09f, .07f, new float3(1f, .8f, .45f), new float3(.9f, .35f, .08f), .9f, true, 1.3f);
            int n = 5 + (int)(3 * Intensity);
            for (int k = 0; k < n; k++)
            {
                float a = k * 6.2831853f / n + R() * .4f;
                var v = new float3(math.cos(a) * (.5f + R() * .3f), .25f + R() * .35f, math.sin(a) * (.5f + R() * .3f));
                Emit(g + new float3(0, .01f, 0), v * .2f, .014f, .035f, 1.1f + R() * .6f, new float3(.46f, .41f, .33f), new float3(.55f, .53f, .49f), .45f, false, 0, 2.2f, .02f);
            }
            for (int k = 0; k < 3; k++)
            {
                float shade = .18f + R() * .08f;
                EmitDebris(g, new float3(R() - .5f, 1f + R() * .6f, R() - .5f) * .3f, .003f + R() * .003f, 1.1f, new float3(shade, shade * .86f, shade * .7f), floor);
            }
        }

        /// <summary>The back-blast of a shoulder-fired anti-tank rocket (the rocket itself flies as a projectile).</summary>
        public void RocketBackBlast(float3 from, float3 to)
        {
            var back = math.normalizesafe(from - to, new float3(0, 0, -1));
            back.y = math.max(back.y, .05f);
            // R48: at man scale (the flash and the four puffs were metres across)
            Emit(from + back * .015f, back * .3f, .014f, .06f, .09f, new float3(1f, .78f, .4f), new float3(.8f, .3f, .06f), .8f, true, 1.2f, 4f);
            for (int k = 0; k < 4; k++)
                Emit(from + back * .025f, back * (.2f + R() * .15f) + new float3((R() - .5f) * .08f, .03f, (R() - .5f) * .08f), .014f, .05f, 1f + R() * .5f,
                    new float3(.66f, .64f, .6f), new float3(.72f, .71f, .69f), .4f, false, 0, 2.5f, .02f);
        }

        /// <summary>A designated marksman's precision shot: one long, bright, fast streak and a puff where it strikes.</summary>
        public void MarksmanShot(float3 from, float3 to)
        {
            var d = to - from;
            float length = math.length(d);
            if (length < 1e-4f) return;
            Emit((from + to) * .5f, float3.zero, .0045f, 0, .07f, new float3(1f, .95f, .78f), new float3(1f, .8f, .45f), .95f, true, 1.6f, 0, 0, Streak, d * .5f);
            Emit(to, new float3(0, .05f, 0), .012f, .03f, .35f, new float3(.62f, .58f, .5f), new float3(.6f, .58f, .55f), .5f, false, 0, 1.5f, .02f);
        }

        /// <summary>A round stopped by a plate carrier (body armour saved the man): a small bright spark.</summary>
        public void ArmourSave(float3 p)
        {
            for (int k = 0; k < 5; k++)
                Emit(p, RandDir() * (.4f + R() * .4f) + new float3(0, .2f, 0), .003f, 0, .12f + R() * .12f, new float3(1f, .9f, .6f), new float3(1f, .5f, .15f), 1f, true, 2f, .6f, -1.5f, Streak, default, true);
        }

        // ---------------------------------------------------------------- fb/upgrade1 (2026-12-28): the new upgrades' effects

        /// <summary>A reactive armour tile blowing off the hull (tank Reactive Armour): a hard flash, sparks and plate
        /// fragments thrown out towards the shooter, a dirty grey puff and a brief light.</summary>
        public void ReactivePop(float3 p, float3 from)
        {
            var o = math.normalizesafe(new float3(from.x - p.x, 0, from.z - p.z), new float3(0, 0, 1));
            float floor = GroundOr(p);
            Emit(p, float3.zero, .035f, .16f, .09f, new float3(1f, .96f, .82f), new float3(1f, .6f, .2f), 1f, true, 2.8f);
            Emit(p + o * .02f, o * .25f, .03f, .1f, .16f, new float3(1f, .72f, .3f), new float3(.9f, .3f, .06f), .9f, true, 2f, 3f);
            int n = 8 + (int)(4 * Intensity);
            for (int k = 0; k < n; k++)
            {
                var v = math.normalizesafe(o + RandDir() * .7f + new float3(0, .35f, 0)) * (1.2f + R() * 1.3f);
                Emit(p, v, .005f, 0, .16f + R() * .16f, new float3(1f, .92f, .7f), new float3(1f, .5f, .15f), 1f, true, 2.5f, 1.4f, -2.2f, Streak, default, true);
            }
            for (int k = 0; k < 4; k++)
                EmitDebris(p, (o * (.5f + R() * .4f) + new float3((R() - .5f) * .5f, .6f + R() * .5f, (R() - .5f) * .5f)) * .6f, .006f + R() * .004f, 1.2f, new float3(.27f, .29f, .23f), floor);
            for (int k = 0; k < 3; k++)
                Emit(p + RandDir() * .01f, o * .05f + new float3(0, .06f + R() * .04f, 0), .03f, .1f, 1.1f + R() * .5f, new float3(.42f, .4f, .37f), new float3(.55f, .54f, .52f), .55f, false, 0, 2f, .02f);
            FlashLight(p, .22f);
        }

        /// <summary>Active protection killing a rocket or missile just short of the hull (exo Active Protection): the
        /// counter-charge's streak out of the hull, the warhead bursting in the air, its black smoke.</summary>
        public void ApsIntercept(float3 p, float3 from)
        {
            var o = math.normalizesafe(from - p, new float3(0, 0, 1));
            var at = p + o * .16f + new float3(0, .04f, 0);
            Emit((p + at) * .5f, float3.zero, .004f, 0, .06f, new float3(1f, .95f, .8f), new float3(1f, .75f, .4f), .9f, true, 2f, 0, 0, Streak, (at - p) * .5f);
            Emit(at, float3.zero, .04f, .14f, .1f, new float3(1f, .97f, .88f), new float3(1f, .62f, .22f), 1f, true, 3f);
            int n = 7 + (int)(4 * Intensity);
            for (int k = 0; k < n; k++)
                Emit(at, RandDir() * (1f + R() * 1.2f), .004f, 0, .14f + R() * .12f, new float3(1f, .9f, .65f), new float3(1f, .45f, .12f), 1f, true, 2.4f, 1.6f, -1.8f, Streak, default, true);
            for (int k = 0; k < 2; k++)
                Emit(at + RandDir() * .01f, new float3(0, .05f, 0), .035f, .09f, 1.3f + R() * .4f, new float3(.2f, .19f, .18f), new float3(.4f, .39f, .37f), .6f, false, 0, 2f, .015f);
            FlashLight(at, .2f);
        }

        /// <summary>
        /// A smoke screen on the ground at p for about <paramref name="seconds"/> (armoured car Smoke Dischargers, mortar
        /// Smoke Rounds; wide: over the hexes round it as well). Thick white billows at body height that stay put, renewed
        /// in a few relays (emitDelay) so the screen holds its density until it thins out at the end.
        /// </summary>
        public void SmokeScreen(float3 p, float seconds, bool wide)
        {
            float floor = GroundOr(p), reachR = wide ? .95f : .4f;
            seconds = math.clamp(seconds, 2f, 20f);
            // the launchers' pop: a few grenades arcing out before the cloud blooms
            Emit(new float3(p.x, floor + .05f, p.z), float3.zero, .03f, .2f, .12f, new float3(1f, .95f, .85f), new float3(.9f, .8f, .6f), .6f, true, 1.2f);
            int ring = wide ? 9 : 5, relays = (int)math.clamp(math.ceil(seconds / 4f), 1f, 5f);
            float seg = seconds / relays;
            for (int r = 0; r < relays; r++)
            {
                emitDelay = r * seg;
                for (int k = 0; k < ring + 1; k++)
                {
                    float a = k * 6.2832f / ring + R() * .5f, d = k == ring ? 0f : reachR * (.45f + R() * .55f);
                    var at = new float3(p.x + math.cos(a) * d, floor + .05f + R() * .04f, p.z + math.sin(a) * d);
                    float g = .78f + R() * .1f, life = seg + 1.8f + R() * .6f;
                    Emit(at, Wind * .015f + new float3((R() - .5f) * .02f, .012f, (R() - .5f) * .02f), (wide ? .2f : .15f) + R() * .05f, .16f, life,
                        new float3(g, g, g * .98f), new float3(.82f, .82f, .8f), r == relays - 1 ? .55f : .7f, false, 0, 2.5f, .004f);
                }
            }
            emitDelay = 0f;
        }

        /// <summary>
        /// An SP gun's star shell (Star Shells): a bright flare that bursts high over p and drifts down under its parachute
        /// for <paramref name="seconds"/>, lighting the ground below (a faint warm pool about <paramref name="radius"/> hexes
        /// wide). Pooled particles in relays (no light: it lasts too long for the flash lights).
        /// </summary>
        public void StarShell(float3 p, float seconds, float radius)
        {
            float floor = GroundOr(p), top = floor + 1.15f, bottom = floor + .35f;
            seconds = math.clamp(seconds, 2f, 20f);
            var drift = Wind * .02f;
            var fall = new float3(drift.x, -(top - bottom) / seconds, drift.z);
            var start = new float3(p.x, top, p.z);
            // the shell bursting open
            Emit(start, float3.zero, .06f, .25f, .25f, new float3(1f, 1f, .92f), new float3(1f, .8f, .45f), 1f, true, 3.5f);
            Emit(start, new float3(0, .02f, 0), .06f, .2f, 2.6f, new float3(.8f, .8f, .78f), new float3(.62f, .62f, .6f), .45f, false, 0, 1.5f, .01f);
            int relays = (int)math.clamp(math.ceil(seconds / 2.5f), 1f, 8f);
            float seg = seconds / relays;
            for (int r = 0; r < relays; r++)
            {
                emitDelay = r * seg;
                var at = start + fall * (r * seg);
                bool last = r == relays - 1;
                // the burning star (white, yellowing), its halo that carries it at distance, and the pool of light below
                Emit(at, fall, .028f, 0, seg + .25f, new float3(1f, 1f, .94f), last ? new float3(1f, .62f, .25f) : new float3(1f, .92f, .7f), 1f, true, 4f, 0f, 0f);
                Emit(at, fall, .2f, 0, seg + .25f, new float3(1f, .94f, .78f), new float3(1f, .8f, .5f), .3f, true, 1.6f, 0f, 0f);
                Emit(new float3(p.x, floor + .03f, p.z), float3.zero, radius * .45f, 0, seg + .3f, new float3(1f, .93f, .78f), new float3(1f, .86f, .62f), last ? .05f : .09f, true, 0f, 0f, 0f);
                // a thread of smoke left behind it
                Emit(at + new float3(0, .03f, 0), drift, .02f, .05f, 3f, new float3(.85f, .85f, .83f), new float3(.7f, .7f, .68f), .3f, false, 0, 1.2f, .005f);
            }
            emitDelay = 0f;
        }
    }
}
