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
    }
}
