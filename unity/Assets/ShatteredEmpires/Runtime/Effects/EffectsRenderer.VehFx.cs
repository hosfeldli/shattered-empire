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
        public void VehicleFx(float3 point, float3 velocity, float hp, bool dusty)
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
            if (!PerfFlags.OffBurnStages && hp < 70f) { VehicleBurn(point, hp, speed); return; }   // fb/firelook: lit smoke and a real deck fire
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
        void VehicleBurn(float3 point, float hp, float speed = 0f)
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
    }
}
