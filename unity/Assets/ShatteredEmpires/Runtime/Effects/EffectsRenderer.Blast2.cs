using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trailer pass 4 blast2: the close-camera ground burst (-perf-off blast2).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>blast2: a ground burst near a close camera. A dirt column thrown straight up that hangs and falls back,
        /// a fast dust shock ring hugging the ground, more clods, a crater that fills (snow drifting into it on snow, dark
        /// water on wet ground) and a scorch that stays, and a harder shake for the orbit camera at combat zoom (the body
        /// cam shakes on its own, BodyCam.OnBlast).</summary>
        void CloseBlast(float3 p, float floor, float k, float D, float3 earth, float3 dust, float detail)
        {
            if (PerfFlags.OffBlast2) return;
            float c = CloseK(p, 2.2f);
            if (c <= 0f) return;
            float n = detail * c;
            // the column: earth thrown nearly straight up in a tight bundle, braked by the air and falling back
            int col = (int)(3 + 4 * n * math.min(k, 1.6f));
            for (int i = 0; i < col; i++)
            {
                var v = new float3((R() - .5f) * .35f, 1f, (R() - .5f) * .35f) * D * (3.4f + R() * 1.8f) * (.7f + .3f * k);
                EmitBlast(new float3(p.x, floor, p.z) + new float3((R() - .5f) * D * .15f, D * .05f, (R() - .5f) * D * .15f), v,
                    D * (.42f + R() * .22f), D * .5f, 1.5f + R() * .8f + D, earth * .85f, math.lerp(earth, dust, .5f), .95f, 0f, 1.7f, -1.9f, 22f + R() * 14f, false, .5f, floor);
            }
            int clods = (int)(8 * n * math.min(k, 1.6f));
            for (int i = 0; i < clods; i++)
            {
                var v = new float3(R() - .5f, 1.3f + R() * 1.2f, R() - .5f) * (1.2f * (.6f + .5f * k));
                EmitDebris(p + new float3(0, .03f, 0), v, (.012f + R() * .016f) * (.6f + .5f * k), 1.6f + R(), earth * (.6f + R() * .5f), floor, -3.4f);
            }
            // the shock: a second, faster ring of dust skimming out over the ground
            Emit(new float3(p.x, floor + .01f, p.z), float3.zero, D * .5f, D * 14f, .22f, dust * 1.1f, dust, .42f * c, false, 0, 0, 0, Ring);   // fb/jank: softer (with the lit ring, no white disc)
            // the crater fills by biome: snow sifts back in (a pale mark), wet ground pools dark water; the scorch stays
            // fb/craters: the hole and its soot go into the shared crater field instead of two dark decals stacked per blast
            if (FieldCrater(p, D * .3f, .6f)) { if (ViewDistance < 6f) Shake = math.max(Shake, (.1f + .22f * math.min(k, 1.5f)) * c * c); return; }
            float y = GroundOr(p);
            float3 tint = GroundSnow > .4f ? new float3(.78f, .8f, .84f) : GroundWet > .45f ? new float3(.1f, .11f, .12f) : new float3(.2f, .18f, .15f);
            var d = InstanceData.TRS(MapSpace.W(new float3(p.x, y, p.z)) + new float3(0, .008f, 0), R() * 6.28f,
                new float3(D * .5f, 1, D * .5f * (.8f + R() * .3f)) * MarkScale, MarkColor(tint, GroundSnow > .4f ? .55f : .85f));
            craters.Add(d, markClock);
            if (D < .45f) Scorch(p, D * .35f);   // the base Detonate leaves one for the big blasts only
            // the orbit camera at combat zoom: a close blast jars the view (scaled by the player's shake setting downstream)
            if (ViewDistance < 6f) Shake = math.max(Shake, (.1f + .22f * math.min(k, 1.5f)) * c * c);
        }

    }
}
