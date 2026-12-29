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
                HullFire(0x48000000 ^ (id * 4), point, yaw, type, k);
                if (R() < .5f) FireSmoke6(point + new float3(0, .14f, 0), Wind * .12f + new float3(0, .14f, 0), .045f, .17f, 3f, new float3(.46f), new float3(.64f), .34f, .5f, .04f, .5f, ground);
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

        /// <summary>fb/buildingfire (item 9, from real vehicle fires): a burning hull is not one cone. Fuel and ammunition burn
        /// in the engine bay and pour out of the deck grilles, and the crew compartment burns out of the open hatches (a
        /// tank's turret hatch, a car's cabin and its engine at the front). Each is a persistent flame body (FireBodies.cs) on
        /// the hull, keyed by the vehicle so it travels with it, swelling and settling on its own slow curve (8-17 s); the
        /// engine fire is a raymarched volume up close (High and Ultra). The fire lights the ground round the hull.
        /// key: a tagged base (four keys from it); k: 0..1 how big the fire has got.</summary>
        void HullFire(int key, float3 point, float yaw, string type, float k)
        {
            bool tracked = type == null || type.Contains("tank") || type.Contains("ifv") || type.Contains("apc") || type.Contains("artillery") || type.Contains("spg");
            // as drawn (WorldScale.Vehicle .235, tanks x1.1): a hull about .26 long, its deck about .075 up
            float len = tracked ? .26f : .2f, deck = tracked ? .075f : .05f;
            bool known = !float.IsNaN(yaw);
            if (!known) { yaw = (key & 1023) * .37f; len *= .35f; }   // a wreck: no heading, keep the fires near its middle
            var f = new float3(math.sin(yaw), 0, math.cos(yaw));
            float ground = point.y;
            float seed = math.frac(math.sin(key * 1.731f) * 4375.85f);
            float Swell(int j) => .5f + .3f * math.sin(markClock * 6.283f / (8f + 9f * math.frac(seed * 7.3f + j * .37f)) + seed * 40f + j * 2.1f)
                + .2f * math.sin(markClock * 6.283f / (17f + 5f * j) + seed * 13f);
            // the engine bay: the biggest and steadiest (at the back of a tracked hull, the front of a wheeled one)
            var engine = point + f * (tracked ? -.3f : .3f) * len + new float3(0, deck, 0);
            float s0 = Swell(0);
            KeepFlame(key, BodyHull, engine, .048f + .022f * k, (.2f + .12f * k) * (.85f + .25f * s0), (.6f + .35f * k) * (.75f + .3f * s0));
            if (VolumesOn && k > .3f) RequestFireVolume(key ^ 3, engine - new float3(0, .01f, 0), .04f + .02f * k, (.18f + .1f * k) * (.8f + .3f * s0), .5f + .4f * k);
            // the hatch or cabin: smaller, surging in and out
            var hatch = point + f * (tracked ? .05f : -.04f) * len + new float3(0, deck + (tracked ? .03f : .015f), 0);
            float s1 = Swell(1);
            if (k > .15f || s1 > .55f) KeepFlame(key ^ 1, BodyHull, hatch, .03f + .014f * k, (.13f + .09f * k) * (.7f + .5f * s1), (.35f + .5f * k) * (.4f + .7f * s1));
            // a big fire: a second deck grille or the far side of the cabin
            if (k > .55f)
            {
                var side = new float3(f.z, 0, -f.x) * (.18f * len * (seed < .5f ? 1f : -1f));
                KeepFlame(key ^ 2, BodyHull, engine + side + f * .12f * len, .026f, (.1f + .06f * k) * (.7f + .5f * Swell(2)), (.35f + .35f * k) * (.5f + .6f * Swell(2)));
            }
            if (R() < .45f) FlameSpot(new float3(point.x, ground, point.z), .16f + .08f * k, .6f);
            if (CloseView && R() < .06f + .06f * k)
                Emit(engine + new float3(0, .04f, 0), new float3((R() - .5f) * .06f, .16f + R() * .1f, (R() - .5f) * .06f), .004f, .002f, .7f + R() * .5f,
                    new float3(1f, .75f, .35f), new float3(1f, .35f, .08f), .9f, true, 2f, .3f, .1f);   // a spark
        }
    }
}
