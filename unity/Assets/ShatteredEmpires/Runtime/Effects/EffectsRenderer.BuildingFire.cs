using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29, fire item 7): a burning building burns in stages. It used to be one small fire jittered round
    /// its centre (fx.Fire(p, .35) every tick, whatever its state), which read as a few cards on the roof. Now, by its damage
    /// band (StructureStore.DamageBand):
    ///   * band 0-1, it has just caught: smoke pours from it (a lit column) and one or two small fires show in its windows;
    ///   * band 2: fires at two or three seats across its footprint (fixed per building, so they burn in place and do not
    ///     hop round), bigger, with sparks and a dark column;
    ///   * band 3, gutted: it roars: three or four big seats through the roof, a tall tongue now and then, a thick column.
    /// The seats are spread over the building's footprint radius. Budgeted like every fire (FireDetail). The building's
    /// own roof char and holes come from its damage overlay and staged models (CityRenderer.Damage.cs). -perf-off burnstages:
    /// the single fire as before.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>One tick (~.15 s) of a burning building at p (its roof-fire point), footprint radius, damage band 0..3 and a
        /// stable per-building seed.</summary>
        public void BuildingFire(float3 p, float radius, int band, int seed, string type = null, float yaw = 0f)
        {
            if (PerfFlags.OffBurnStages) { Fire(p + new float3(R() - .5f, 0, R() - .5f) * .5f, .35f); return; }
            radius = math.clamp(radius, .15f, .7f);
            int seats = band <= 1 ? 2 : band == 2 ? 2 + (Hash01(seed, 2) < .5f ? 1 : 0) : 3 + (Hash01(seed, 3) < .6f ? 1 : 0);
            // fb/firelook (redirect C): with the building's recorded walls, the fire burns out of the building itself: in its
            // windows while it has just caught, up through its roofs once it is well alight (BuildingFireOnWalls)
            if (type != null && !PerfFlags.OffFlameTongue && SE.Runtime.Cities.CityRenderer.Footprints.TryGetValue(type, out var rects) && rects.Count > 0)
            {
                BuildingFireOnWalls(p, rects, band, seed, seats, yaw);
                return;
            }
            // fb/firelook (redirect B): a building well alight burns as a volume near the camera (FireVolumes.cs)
            if (band >= 2) RequestFireVolume(seed * 2 + 1, p - new float3(0, .04f, 0), radius * .75f + .12f, band >= 3 ? 1.05f : .8f, band >= 3 ? 1f : .8f);
            float size = band <= 1 ? .3f : band == 2 ? .36f : .44f;   // the old single fire was .35
            for (int k = 0; k < seats; k++)
            {
                // a seat: a fixed spot on the footprint, the first near the middle
                float a = Hash01(seed, 10 + k) * 6.283f, d = radius * (k == 0 ? .15f : .35f + .4f * Hash01(seed, 20 + k));
                var at = p + new float3(math.cos(a) * d, (Hash01(seed, 30 + k) - .3f) * .04f, math.sin(a) * d);
                // each seat flares and dies back on its own beat
                float beat = .75f + .25f * math.sin(fxClock * (1.3f + Hash01(seed, 40 + k)) + k * 2.1f);
                if (band <= 1 && k > 0 && R() > .7f) continue;   // the second fire flickers in and out
                Fire(at + new float3(R() - .5f, 0, R() - .5f) * size * .25f, size * beat * (.85f + .3f * Hash01(seed, 50 + k)));
            }
            // a tall tongue through the gutted roof
            if (band >= 3 && R() < .25f && ViewDistance < 60f)
            {
                float a = R() * 6.283f, d = radius * .3f * R();
                EmitFlipbook(p + new float3(math.cos(a) * d, .03f, math.sin(a) * d), new float3(Wind.x * .06f, .2f, Wind.z * .06f),
                    .3f + R() * .15f, .08f, .32f + R() * .14f, FlameCore, FlameHot, .8f, .9f, .45f, .12f);
            }
            // the smoke: heavier the further it has gone (the band 0-1 building is mostly smoke)
            if (R() < (band <= 1 ? .45f : .35f)) Plume(p + new float3(0, .02f, 0), band <= 1 ? .3f : band == 2 ? .4f : .5f, PlumeAsh, band <= 1 ? .8f : 1f);
        }

        static float Hash01(int seed, int k) => math.frac(math.sin(seed * 12.9898f + k * 78.233f) * 43758.5453f);

        /// <summary>fb/firelook: a burning building's fire on its own walls (p: its ground point lifted .12; yaw its facing),
        /// as the burning convent and house of the reference footage. Each seat is a persistent flame body (FireBodies.cs):
        ///   * band 0-1, just caught: one or two windows burn, a flame pouring out of the window top and licking up the wall;
        ///   * band 2: two or three windows, bigger, and the fire through the roof over the biggest block;
        ///   * band 3, gutted: the roof line lined with flame along its long sides, windows pouring;
        /// the windows' own orange glow, the soot above them and the char spreading from the fire are the building's shader
        /// (InstancedLit, from the fire light map these seats light); a heavy dark column over it (Plume).
        /// Without the bodies (-perf-off firebody) the seats are the particle fires as before.</summary>
        void BuildingFireOnWalls(float3 p, System.Collections.Generic.List<SE.Runtime.Cities.FootRect> rects, int band, int seed, int seats, float yaw)
        {
            float ground = p.y - .12f;
            math.sincos(yaw, out float sn, out float cs);
            int big = 0;
            for (int k = 1; k < rects.Count; k++) if (rects[k].HalfW * rects[k].HalfD * rects[k].Top > rects[big].HalfW * rects[big].HalfD * rects[big].Top) big = k;
            bool bodies = BodiesOn;
            float3 At(SE.Runtime.Cities.FootRect r, float u, float v, float h)
            {
                math.sincos(r.Yaw, out float rs, out float rc);
                float lx = r.X + u * rc + v * rs, lz = r.Z - u * rs + v * rc;
                return new float3(p.x + lx * cs + lz * sn, ground + h, p.z - lx * sn + lz * cs);
            }
            // the windows: on the boxes' faces, the upper floors first
            int windows = band <= 1 ? (Hash01(seed, 5) < .5f ? 1 : 2) : band == 2 ? 2 + (Hash01(seed, 6) < .5f ? 1 : 0) : 2;
            for (int k = 0; k < windows; k++)
            {
                var r = rects[k == 0 ? big : (int)(Hash01(seed, 60 + k) * rects.Count) % rects.Count];
                if (r.Top < .05f) r.Top = .3f;
                int face = (int)(Hash01(seed, 70 + k) * 4f) & 3;
                float along = (Hash01(seed, 80 + k) - .5f) * 1.3f;
                float u = face < 2 ? (face == 0 ? 1f : -1f) * r.HalfW * 1.05f : along * r.HalfW;
                float v = face < 2 ? along * r.HalfD : (face == 2 ? 1f : -1f) * r.HalfD * 1.05f;
                float h = r.Top * (.5f + .25f * Hash01(seed, 90 + k));   // a window top on an upper floor
                var at = At(r, u, v, h);
                float lv = band <= 1 ? (k == 0 ? .6f : .45f) : band == 2 ? .8f : .9f;
                if (bodies) KeepFlame(seed * 16 + k, BodySeat, at, band <= 1 ? .06f : .08f, r.Top * (band <= 1 ? .55f : .75f), lv);
                else Fire(at + new float3(R() - .5f, 0, R() - .5f) * .04f, band <= 1 ? .22f : .3f);
            }
            var b = rects[big];
            if (b.Top < .05f) b.Top = .3f;
            var top = At(b, 0f, 0f, b.Top * .9f);
            if (band == 2)
            {
                if (bodies) KeepFlame(seed * 16 + 8, BodySeat, At(b, (Hash01(seed, 11) - .5f) * b.HalfW, (Hash01(seed, 12) - .5f) * b.HalfD, b.Top * .92f), math.clamp(math.min(b.HalfW, b.HalfD) * .7f, .08f, .25f), .5f, .85f);
                else Fire(top, .36f);
            }
            if (band >= 3)
            {
                // the roof line lined with flame: seats along both long sides of the biggest block, and its middle
                bool alongW = b.HalfW >= b.HalfD;
                for (int k = 0; k < 5; k++)
                {
                    float s = k == 4 ? 0f : ((k & 1) == 0 ? -.5f : .5f);
                    float side = k == 4 ? 0f : (k < 2 ? 1f : -1f) * .75f;
                    float u = alongW ? s * b.HalfW * 1.4f : side * b.HalfW;
                    float v = alongW ? side * b.HalfD : s * b.HalfD * 1.4f;
                    var at = At(b, u, v, b.Top * .95f);
                    if (bodies) KeepFlame(seed * 16 + 9 + k, BodySeat, at, math.clamp(math.min(b.HalfW, b.HalfD) * .55f, .08f, .22f), .45f + .2f * Hash01(seed, 13 + k), 1f);
                    else if (k < 3) Fire(at, .42f);
                }
                RequestFireVolume(seed * 2 + 1, top, math.clamp(math.max(b.HalfW, b.HalfD) * .85f, .12f, .6f) + .06f, 1.0f, 1f);
            }
            // a heavy, dark column
            if (R() < (band <= 1 ? .45f : .4f)) Plume(top + new float3(0, .02f, 0), band <= 1 ? .3f : band == 2 ? .42f : .55f, PlumeOil, band <= 1 ? .8f : 1f);
        }
    }
}
