using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trailer pass 4 vehfx: vehicle dust plumes and damage stages (-perf-off vehfx).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>vehfx: a vehicle's state shows: on dry ground a full rolling dust plume behind it at speed (snow
        /// spray in snow), and as it is hurt it smokes grey, then black with flames licking from the deck.</summary>
        /// fb/buildingfire: id, yaw (map heading, atan2(dx, dz)) and type place a burning hull's fire on its deck, hatches and cabin.
        public void VehicleFx(float3 point, float3 velocity, float hp, bool dusty, int id = -1, float yaw = float.NaN, string type = null)
        {
            if (PerfFlags.OffVehFx) return;
            float speed = math.length(velocity);
            var back = point - math.normalizesafe(velocity) * .14f;
            if (speed > .06f && (dusty || GroundSnow > .4f) && R() < .7f)
            {
                bool snow = GroundSnow > .4f;
                var c0 = snow ? new float3(.86f, .88f, .9f) : new float3(.68f, .62f, .52f);   // fb/trailer2: paler and thinner (the trailer march: the plumes read as dark smoke columns over green fields)
                var c1 = snow ? new float3(.9f, .92f, .95f) : new float3(.76f, .72f, .64f);
                EmitBlast(back + new float3((R() - .5f) * .06f, .01f, (R() - .5f) * .06f), Wind * .08f - velocity * .15f + new float3(0, .03f, 0),
                    .09f + .06f * R(), .12f, 2.2f + R(), c0, c1, .22f * math.min(1f, speed * 2f), 0f, 1.6f, .004f, 24f + R() * 12f, true, .15f, point.y - .01f);
            }
            if (!PerfFlags.OffBurnStages && hp < 70f) { VehicleBurn(point, hp, speed, id, yaw, type); return; }   // fb/firelook: lit smoke and a real deck fire
            if (hp < 70f && hp >= 35f && R() < .35f)   // stage 1: grey smoke from the engine deck
                Emit(point + new float3(0, .1f, 0), Wind * .1f + new float3(0, .1f, 0), .03f, .1f, 2f, new float3(.42f), new float3(.6f), .25f, false, 0, .5f, .03f);
            else if (hp < 35f)                       // stage 2: thick black smoke and fire on the deck, lighting the hull
            {
                Emit(point + new float3(0, .12f, 0), Wind * .12f + new float3(0, .14f, 0), .045f, .16f, 2.6f, new float3(.06f), new float3(.2f), .45f, false, 0, .5f, .04f);
                if (R() < .6f)
                    Emit(point + new float3((R() - .5f) * .05f, .07f, (R() - .5f) * .05f), new float3(0, .12f, 0), .022f, .02f, .35f + R() * .2f,
                        new float3(1f, .7f, .3f), new float3(.9f, .25f, .05f), .9f, true, 2f, .6f, .1f);
                if (CloseView && R() < .25f) FlashLight(point, .5f, .35f, .08f, .3f, 4f, FireColor);
            }
        }

        /// <summary>fb/firelook (fire item 7): a hurt vehicle's damage stages. Hit (hp under 70): grey smoke curls off the
        /// engine deck (six-way lit). Badly hurt (under 35): the deck is on fire: a small flame volume that flares and gutters,
        /// sparks, oily black smoke glowing over it and its heat light on the hull.</summary>
        void VehicleBurn(float3 point, float hp, float speed = 0f, int id = -1, float yaw = float.NaN, string type = null)
        {
            float ground = point.y;
            if (hp >= 35f)
            {
                if (R() < .3f) FireSmoke6(point + new float3((R() - .5f) * .03f, .1f, (R() - .5f) * .03f), Wind * .1f + new float3(0, .1f, 0), .03f, .1f, 2f,
                    new float3(.4f), new float3(.6f), .22f, .5f, .03f, 0f, ground);
                return;
            }
            float k = math.saturate((35f - hp) / 30f);   // the lower, the bigger the fire
            // fb/firelook (the lead: a smooth flame from the hatches and deck under white-grey smoke, not a grainy cone): a halted
            // hull burns as one persistent flame body keyed by where it stands (FireBodies.cs; a moving one keeps the particle
            // flames, which do not trail behind it)
            // fb/buildingfire (item 9): a known hull burns from two or three fixed places (HullFire) that surge and settle
            // slowly, and its ground is lit; the speckled particle cone is gone. -perf-off vehfire2: as firelook left it.
            if (id >= 0 && BodiesOn && !PerfFlags.OffVehFire2)
            {
                HullFire(0x48000000 ^ (id * 8), point, yaw, type, k);
                return;
            }
            bool still = speed < .02f && BodiesOn;
            if (still) KeepFlame(0x40000000 ^ ((int)math.floor(point.x * 4f) * 7919 + (int)math.floor(point.z * 4f) * 104729), BodyHull, point + new float3(0, .02f, 0), .035f + .02f * k, .1f + .08f * k, .5f + .3f * k);
            if (R() < .5f) FireSmoke6(point + new float3(0, .13f, 0), Wind * .12f + new float3(0, .14f, 0), .04f, .16f, 2.6f, new float3(.4f), new float3(.58f), .34f, .5f, .04f, .5f, ground);
            // (called once a .15 s fire tick: two volumes keep the deck alight)
            for (int n = 0; n < 2; n++)
            {
                if (R() > (still ? .3f : .85f)) continue;
                var deck = point + new float3((R() - .5f) * .06f, .06f, (R() - .5f) * .06f);
                FlameVolume(deck, (.05f + .04f * k) * (.8f + .4f * R()), .6f + .4f * k, new float3(Wind.x * .05f, .06f, Wind.z * .05f), .4f + R() * .25f, CloseView, .9f);
            }
            if (CloseView && R() < .25f) FlashLight(point, .5f + .3f * k, .35f + .15f * k, .08f, .3f, 4f, FireColor);
            if (R() < .1f) FlameSpot(new float3(point.x, ground, point.z), .1f + .05f * k, .5f);
        }

        /// <summary>fb/buildingfire (item 9) and its rework (the research report's vehicle row: real vehicle fires burn as
        /// compartment fires, the flames coming out of the openings, several tongues of different sizes, growing from one
        /// compartment, under a black column): a burning hull is 2-4 tongues at its openings, never one body on the hull. A
        /// tracked hull: the two engine-deck grilles at the back, the turret hatch, the driver's hatch; a wheeled one: the
        /// engine grille at the front, the broken cabin windows each side, the wheel arches. The fire starts in one compartment
        /// (the engine bay mostly, now and then the crew's) and spreads to the next over 4-20 s, more of them the worse the hull
        /// is hurt; each tongue rooted inside the hull (no flat base shows), its own size and slow swell (8-17 s); a whole
        /// involved hull reaches about .45 tall. Tongues stay keyed by the vehicle, so they travel with it. Black oily smoke
        /// pours from the biggest; the fire lights the ground round it (the fire light map). The smoulder of a hit hull
        /// (VehicleBurn, hp 35-70) is unchanged. key: a tagged base (eight keys from it); k: 0..1 how big the fire has got.</summary>
        void HullFire(int key, float3 point, float yaw, string type, float k)
        {
            bool tracked = type == null || type.Contains("tank") || type.Contains("ifv") || type.Contains("apc") || type.Contains("artillery") || type.Contains("spg");
            // as drawn (WorldScale.Vehicle .235, tanks x1.1): a hull about .26 long and .13 wide, its deck about .075 up
            float len = tracked ? .26f : .2f, wid = tracked ? .13f : .1f, deck = tracked ? .075f : .05f;
            bool known = !float.IsNaN(yaw);
            if (!known) { yaw = (key & 1023) * .37f; len *= .45f; wid *= .6f; }   // a wreck: no heading, keep the fires near its middle
            var f = new float3(math.sin(yaw), 0, math.cos(yaw));
            var sd = new float3(f.z, 0, -f.x);
            float ground = point.y;
            float seed = math.frac(math.sin(key * 1.731f) * 4375.85f);
            int sk = (int)(seed * 1e5f);
            float Swell(int j) => .5f + .3f * math.sin(markClock * 6.283f / (8f + 9f * math.frac(seed * 7.3f + j * .37f)) + seed * 40f + j * 2.1f)
                + .2f * math.sin(markClock * 6.283f / (17f + 5f * j) + seed * 13f);
            // how long it has burned (the fire spreads compartment to compartment)
            if (!hullFireStart.TryGetValue(key, out float start)) { start = markClock; hullFireStart[key] = start; }
            hullFireSeen[key] = markClock;
            float burnt = markClock - start;
            bool crewFirst = seed > .78f;
            // fb/buildingfire anti-flash: the tongues a level drops shrink away across its edge (BuildingFire.cs FireLodE) instead
            // of switching off in a frame: the first always, the second and third to middle range, the fourth near
            float le = FireLodE(point), nearW = 1f - math.smoothstep(12f, 16f, le), midW = 1f - math.smoothstep(32f, 36f, le);
            int most = k < .3f ? 2 : k < .65f ? 3 : 4, budget = most;
            float spread = 1f / (.5f + k);   // a badly hurt hull spreads faster
            float bigH = 0f; float3 bigTop = point;
            for (int j = 0; j < 4 && j < budget; j++)
            {
                // the compartments in the order the fire reaches them
                int slot = crewFirst ? (j + 2) & 3 : j;
                float at = j == 0 ? 0f : (j == 1 ? 3f + 3f * Hash01(sk, 1) : j == 2 ? 8f + 6f * Hash01(sk, 2) : 15f + 9f * Hash01(sk, 3)) * spread;
                float grow = math.smoothstep(at, at + 4f, burnt);
                float tw = j == 0 ? 1f : j < 3 ? midW : nearW;   // fb/buildingfire anti-flash
                if (grow <= 0f || tw < .02f) continue;
                float3 p; float r, h; int shape = ElTongue;
                if (tracked)
                {
                    switch (slot)
                    {
                        case 0: p = point - f * (.32f * len) + sd * (.22f * wid) + new float3(0, deck - .015f, 0); r = .048f + .022f * k; h = .38f + .4f * k; break;    // engine grille
                        case 1: p = point - f * (.36f * len) - sd * (.24f * wid) + new float3(0, deck - .015f, 0); r = .036f + .016f * k; h = .26f + .28f * k; break;   // the other grille
                        case 2: p = point + f * (.04f * len) + sd * (.12f * wid) + new float3(0, deck + .02f, 0); r = .026f + .01f * k; h = .22f + .22f * k; break;    // turret hatch
                        default: p = point + f * (.34f * len) - sd * (.16f * wid) + new float3(0, deck - .02f, 0); r = .022f + .008f * k; h = .16f + .16f * k; break;   // driver's hatch
                    }
                }
                else
                {
                    switch (slot)
                    {
                        case 0: p = point + f * (.38f * len) + new float3(0, deck * .85f, 0); r = .04f + .018f * k; h = .29f + .34f * k; break;                        // engine grille
                        case 1: p = point + f * (.05f * len) + sd * (.3f * wid) + new float3(0, deck * .85f, 0); r = .022f + .008f * k; h = .19f + .19f * k; break;   // a cabin window
                        case 2: p = point + f * (.05f * len) - sd * (.3f * wid) + new float3(0, deck * .85f, 0); r = .022f + .008f * k; h = .18f + .19f * k; break;   // the other
                        default: p = point + f * ((seed < .5f ? .3f : -.3f) * len) + sd * ((seed < .3f || seed > .8f ? .42f : -.42f) * wid) + new float3(0, .025f, 0); r = .02f; h = .11f + .1f * k; break;   // a tyre in its arch
                    }
                }
                // (rework10 review: from the play camera the tongues still drew about half the hull's height, the photos' 1-2x)
                float sw = Swell(j);
                h *= (.8f + .4f * Hash01(sk, 10 + j)) * (.85f + .3f * sw) * (.45f + .55f * grow);
                // (rework8 review: from the play camera the tongues read as small flat-orange flecks half hidden by the deck stowage;
                // the photos show a compact, bright yellow-orange tongue 1-2x the hull's height) hotter, so the body draws taller and
                // its core yellow
                float lv = (.68f + .32f * k) * (.78f + .22f * sw) * (.55f + .45f * grow);
                h *= tw; lv *= tw;   // fb/buildingfire anti-flash
                PutFlame(key + j, shape, BodyHull, p, sd, r * 1.6f * (.9f + .2f * Hash01(sk, 20 + j)), h, lv);   // (2r: with its edge flames the fire stood wider than the hull, off its sides)
                if (h > bigH) { bigH = h; bigTop = p + new float3(0, h * .85f, 0); }
                // (no raymarched volume over the grille as well: its box cut the tongue with a straight side, and it doubled it)
            }
            // the black column off the biggest tongue: oily, thin near the ground so the units round it stay readable, billowing
            // out as it climbs and leaning off downwind (lit warm only low down: lit all its life, a thin column read as an
            // orange beam standing over the wreck)
            if (bigH > 0f && R() < .5f)
            {
                float g = .06f + R() * .04f;
                // (2026-12-30, the user: the rising smoke blocks a lot of the screen) a little thinner at combat zoom, less than a building's
                SmokeThin(out float vt, out float vc); vt = math.lerp(1f, vt, .6f); vc = math.lerp(1f, vc, .6f);
                FireSmoke6(bigTop, Wind * .3f + new float3((R() - .5f) * .05f, .15f + R() * .07f, (R() - .5f) * .05f), (.035f + .02f * k) * vt, (.26f + .14f * k + R() * .08f) * vt, 3.8f + R() * 1.6f,
                    new float3(g, g * .96f, g * .92f), new float3(.27f, .26f, .25f), (.42f + .15f * k) * vc, .45f, .05f, .12f, ground);
            }
            if (R() < .45f) FlameSpot(new float3(point.x, ground, point.z), .16f + .08f * k, .6f);
            if (bigH > 0f) BuildingLight(key ^ 0x2A5, bigTop - new float3(0, bigH * .5f, 0), .45f + .4f * k, .6f);   // the hull and the ground round it lit (BurnSurface.cs)
            if (CloseView && R() < .06f + .06f * k)
                Emit(bigTop - new float3(0, bigH * .5f, 0), new float3((R() - .5f) * .06f, .16f + R() * .1f, (R() - .5f) * .06f), .004f, .002f, .7f + R() * .5f,
                    new float3(1f, .75f, .35f), new float3(1f, .35f, .08f), .9f, true, 2f, .3f, .1f);   // a spark
            if (markClock - hullSweepAt > 5f) SweepHullFires();
        }

        // when each burning hull caught (its compartments catch in turn); forgotten 10 s after its fire was last seen
        readonly System.Collections.Generic.Dictionary<int, float> hullFireStart = new System.Collections.Generic.Dictionary<int, float>();
        readonly System.Collections.Generic.Dictionary<int, float> hullFireSeen = new System.Collections.Generic.Dictionary<int, float>();
        readonly System.Collections.Generic.List<int> hullSweep = new System.Collections.Generic.List<int>();
        float hullSweepAt;

        void SweepHullFires()
        {
            hullSweepAt = markClock;
            hullSweep.Clear();
            foreach (var kv in hullFireSeen) if (markClock - kv.Value > 10f || kv.Value > markClock) hullSweep.Add(kv.Key);
            foreach (var key in hullSweep) { hullFireSeen.Remove(key); hullFireStart.Remove(key); }
        }
    }
}
