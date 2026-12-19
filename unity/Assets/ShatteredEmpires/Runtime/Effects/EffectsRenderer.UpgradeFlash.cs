using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    public sealed partial class EffectsRenderer
    {
        /// <summary>
        /// R23: a building's level or tier just landed (StructureStore.Upgraded): a bright ring rolls out from its base,
        /// sparks in the team colour climb and the scaffold's dust settles. No shake, no debris (it is not damage).
        /// r: the building's drawn radius (map units).
        /// </summary>
        public void UpgradeFlash(float3 point, float r, float3 team)
        {
            r = math.clamp(r, .15f, .8f);
            float floor = GroundOr(point);
            var g = new float3(point.x, floor, point.z);
            var white = new float3(1f, .93f, .72f);
            Emit(g + new float3(0, .03f, 0), float3.zero, r * .4f, r * 2.2f, .9f, white, team, .75f, true, .2f, 0, 0, Ring);
            Emit(g + new float3(0, r * .5f, 0), float3.zero, r * .6f, r * .4f, .35f, white, white, .8f, true, .4f);
            for (int i = 0; i < 10; i++)
            {
                float a = R() * 6.283f;
                Emit(g + new float3(math.cos(a) * r * .6f, .05f + R() * r * .5f, math.sin(a) * r * .6f), new float3(math.cos(a) * .05f, .25f + R() * .2f, math.sin(a) * .05f),
                    .012f, 0, .9f + R() * .5f, white, team, .7f, true);
            }
            for (int k = 0; k < 6; k++)
            {
                float a = k / 6f * 6.283f + R() * .4f;
                float shade = .55f + R() * .08f;
                Emit(g + new float3(math.cos(a) * r * .7f, .03f, math.sin(a) * r * .7f), new float3(math.cos(a), .1f, math.sin(a)) * (.12f + R() * .1f),
                    .07f * (.6f + r), .15f, 1.6f + R() * .8f, new float3(shade, shade * .96f, shade * .9f), new float3(.62f, .6f, .56f), .35f, false, 0, 1.6f, .02f);
            }
        }
    }
}
