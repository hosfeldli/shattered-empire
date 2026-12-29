using System.Collections.Generic;
using SE.Runtime.Cities;
using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// A burning building burns in stages (fb/firelook, fire item 7), now (fb/buildingfire, 2026-12-29: the lead's comparison
    /// with real structure fires, a fully involved convent and a gutted house) out of its own windows and up its roof line:
    ///   * the fire starts in one upper-floor window (its origin, fixed per building) and spreads window to window outward from
    ///     it: the nearer a window, the sooner it burns (CityRenderer.OpeningsOf: the model's real glazing);
    ///   * each burning window pours one long-lived flame from its head that licks up the wall (a persistent flame body,
    ///     EffectsRenderer.FireBodies), bigger as the fire takes hold; each surges and settles on its own slow curve (periods
    ///     of 7-20 s over the shader's puffing-law pulse), never a stream of short flames;
    ///   * band 2 breaks through the roof over the origin; band 3, gutted, lines the roof line with flame along both eaves of
    ///     the main block, with a raymarched volume through the roof near the view and sparks lifting off;
    ///   * a heavy grey-black column (Plume) and the windows' own dark smoke (the bodies' tips);
    ///   * the char, the window glow and the soot streaks are kept per building (EffectsRenderer.BurnSurface.cs): they grow
    ///     over the burn from the origin and outlast the flames;
    ///   * the fire lights the building and the ground round it at night (the seats light the fire light map, a ground spot).
    /// Budget: at most 6 window flames and 10 roof seats a building, only within the fire view (GameBootstrap's reach). With
    /// -perf-off bldseats the firelook seats below; -perf-off burnstages the single fire.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>One tick (~.15 s) of a burning building at p (its roof-fire point), footprint radius, damage band 0..3 and a
        /// stable per-building seed (its id).</summary>
        public void BuildingFire(float3 p, float radius, int band, int seed, string type = null, float yaw = 0f)
        {
            if (PerfFlags.OffBurnStages) { Fire(p + new float3(R() - .5f, 0, R() - .5f) * .5f, .35f); return; }
            radius = math.clamp(radius, .15f, .7f);
            int seats = band <= 1 ? 2 : band == 2 ? 2 + (Hash01(seed, 2) < .5f ? 1 : 0) : 3 + (Hash01(seed, 3) < .6f ? 1 : 0);
            if (type != null && !PerfFlags.OffFlameTongue && CityRenderer.Footprints.TryGetValue(type, out var rects) && rects.Count > 0)
            {
                // fb/buildingfire: out of the real windows and along the roof line
                if (!PerfFlags.OffBldSeats && BodiesOn && BuildingFireOpenings(p, radius, rects, band, seed, type, yaw)) return;
                // fb/firelook (redirect C): with the building's recorded walls, the fire burns out of the building itself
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

        /// <summary>A slow surge 0..1 for one flame: two incommensurate swells of 7-20 s (the fire breathes, it does not flicker).</summary>
        float Surge(int seed, int k)
        {
            float a = 6.2832f / (7f + 9f * Hash01(seed, 300 + k)), b = 6.2832f / (11f + 9f * Hash01(seed, 330 + k));
            float s = .5f + .32f * math.sin(markClock * a + Hash01(seed, 360 + k) * 6.283f) + .18f * math.sin(markClock * b + Hash01(seed, 390 + k) * 6.283f);
            return math.saturate(s);
        }

        /// <summary>The window flames and the roof line from the building's real openings; false when it has none known.</summary>
        bool BuildingFireOpenings(float3 p, float radius, List<FootRect> rects, int band, int seed, string type, float yaw)
        {
            var openings = CityRenderer.OpeningsOf(type, out float top);
            if (openings == null || openings.Count == 0) return false;
            float ground = p.y - .12f;
            math.sincos(yaw, out float sn, out float cs);
            float3 Map(float3 l) => new float3(p.x + l.x * cs + l.z * sn, ground + l.y, p.z - l.x * sn + l.z * cs);
            float3 MapDir(float3 l) => new float3(l.x * cs + l.z * sn, 0, -l.x * sn + l.z * cs);
            ref var r = ref BurnRecord(seed, p, ground, radius, yaw, band, type, openings, top);
            int n = openings.Count;
            var order = r.Order;
            // how far the fire has spread through the windows: by the damage and by how long it has burned
            float share = r.Share;
            int burning = math.clamp((int)math.ceil(share * n), 1, n);
            int flames = math.min(burning, band <= 1 ? 2 : band == 2 ? 4 : 6);
            float heat = band <= 0 ? .6f : band == 1 ? .7f : band == 2 ? .85f : 1f;
            for (int k = 0; k < flames; k++)
            {
                // the burning windows the flames come out of: the origin's first, then spread out among the burning ones
                int rank = k == 0 ? 0 : (int)(k * burning / (float)flames);
                var o = openings[order[rank]];
                float open = o.Top - o.Bottom;
                float rf = math.clamp(o.HalfW * (band >= 2 ? 1.05f : .85f), .025f, .085f);
                var nrm = MapDir(o.Normal);
                // rooted in the opening, just outside the wall: it pours out of the window head and licks up
                var root = Map(new float3(o.Center.x, o.Bottom + open * .1f, o.Center.z)) - nrm * (rf * .5f);   // (its foot on the sill inside the wall: the wall hides the cut root)
                float up = math.clamp((top - o.Top) * 1.25f + rf * 1.6f + open, .08f, .38f) * (band >= 2 ? 1.25f : 1f);
                float surge = Surge(seed, k);
                float lv = heat * (.62f + .38f * surge) * (rank == 0 ? 1f : .85f + .15f * Hash01(seed, 120 + k));
                KeepFlame(0x30000000 ^ (seed * 64 + 1 + order[rank]), BodySeat, root, rf, up * (.8f + .3f * surge), lv);
            }
            // the roof: through it over the origin at band 2, the whole roof line at band 3
            var b = rects[0];
            for (int k = 1; k < rects.Count; k++) if (rects[k].HalfW * rects[k].HalfD * rects[k].Top > b.HalfW * b.HalfD * b.Top) b = rects[k];
            if (b.Top < .05f) b.Top = top > .05f ? top * .8f : .3f;
            math.sincos(b.Yaw, out float rs, out float rc);
            float3 OnRect(float u, float v, float h) => Map(new float3(b.X + u * rc + v * rs, h, b.Z - u * rs + v * rc));
            if (band == 2)
            {
                // the roof gives over the origin's side
                var oc = openings[order[0]].Center;
                float u = math.clamp((oc.x - b.X) * .6f, -b.HalfW * .6f, b.HalfW * .6f), v = math.clamp((oc.z - b.Z) * .6f, -b.HalfD * .6f, b.HalfD * .6f);
                float s = Surge(seed, 20);
                KeepFlame(0x30000000 ^ (seed * 64 + 50), BodySeat, OnRect(u, v, b.Top * .8f), math.clamp(math.min(b.HalfW, b.HalfD) * .55f, .07f, .16f), .32f + .14f * s + b.Top * .2f, .8f + .2f * s);
            }
            else if (band >= 3)
            {
                bool alongW = b.HalfW >= b.HalfD;
                float len = alongW ? b.HalfW : b.HalfD, wid = alongW ? b.HalfD : b.HalfW;
                int per = math.clamp((int)math.round(len * 2f / .09f), 3, 6);
                int key = 51;
                for (int side = -1; side <= 1; side += 2)
                    for (int j = 0; j < per; j++, key++)
                    {
                        float s = (j + .5f) / per * 2f - 1f;
                        float u = alongW ? s * b.HalfW * .9f : side * wid * .72f;
                        float v = alongW ? side * wid * .72f : s * b.HalfD * .9f;
                        float sg = Surge(seed, key);
                        // tall narrow tongues along the eaves, staggered (wide domes read as one flat blob)
                        float rr = math.clamp(wid * .26f, .04f, .085f) * (.8f + .4f * Hash01(seed, key + 200));
                        KeepFlame(0x30000000 ^ (seed * 64 + key), BodySeat, OnRect(u, v, b.Top * .8f), rr, (.22f + .2f * sg) * (.7f + .6f * Hash01(seed, key)) + b.Top * .2f, .75f + .25f * sg);
                    }
                RequestFireVolume(seed * 2 + 1, OnRect(0, 0, b.Top * .9f), math.clamp(len * .6f, .1f, .45f) + .04f, .6f, .9f);
                // sparks lifting off the roof, carried downwind
                if (R() < .35f && ViewDistance < 50f)
                {
                    var at = OnRect((R() - .5f) * b.HalfW * 1.6f, (R() - .5f) * b.HalfD * 1.6f, b.Top + .05f);
                    var v = new float3(Wind.x * .3f + (R() - .5f) * .2f, .35f + R() * .45f, Wind.z * .3f + (R() - .5f) * .2f);
                    Emit(at, v, .004f + R() * .003f, 0, 1.4f + R() * 1.6f, new float3(1f, .62f, .2f), new float3(.9f, .22f, .04f), 1f, true, 2.5f, .5f, .1f, Streak, default, true);
                }
            }
            // the ground and the walls lit: a heat spot at the foot (ground glow and the fire light map)
            if (band >= 1 || share > .3f) FlameSpot(new float3(p.x, ground, p.z), radius * (.45f + .15f * band), .6f);
            // a heavy, grey-black column over the main block
            if (R() < (band <= 1 ? .45f : .5f)) Plume(OnRect(0, 0, b.Top + .02f), band <= 1 ? .32f : band == 2 ? .45f : .58f, PlumeOil, band <= 1 ? .85f : 1f);
            return true;
        }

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

        /// <summary>fb/buildingfire: a damaged (not burning) building's breach fire (CityRenderer.DamageEmitters) as one steady
        /// flame (a persistent body keyed by the building and the breach) instead of short flames re-lit every tick; a burning
        /// building's own fire (BuildingFire) covers its breaches.</summary>
        public void BreachFire(int id, int k, float3 at, float size, bool burning)
        {
            if (PerfFlags.OffBldSeats || !BodiesOn) { Fire(at + new float3(R() - .5f, 0, R() - .5f) * .08f, size); return; }
            if (burning) return;
            float s = Surge(id, 400 + k);
            KeepFlame(0x10000000 ^ (id * 8 + (k & 7)), BodySeat, at - new float3(0, .02f, 0), math.clamp(size * .35f, .04f, .1f), math.clamp(size * .8f, .1f, .3f) * (.8f + .3f * s), .55f + .3f * s);
        }
    }
}
