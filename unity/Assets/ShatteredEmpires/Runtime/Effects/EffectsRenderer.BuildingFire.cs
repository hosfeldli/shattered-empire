using System.Collections.Generic;
using SE.Runtime.Cities;
using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// A burning building burns in stages (fb/firelook, fire item 7), out of its own windows and up its roof line (fb/buildingfire,
    /// 2026-12-29), and since the rework (the user: "the fire is way too fast and very cylindrical always"; the research report
    /// "Fire speed and shape fixes": real building fires are flame sheets stuck to the facade at the windows, a low field of
    /// flamelets on a breached roof, and rooms at different stages) room by room:
    ///   * the fire starts in one upper-floor room (its origin, fixed per building) and reaches the others by their distance from
    ///     it, each room on its own clock (BurnSurface.cs WindowAge): smoke and glow behind the glass, then flames out of its
    ///     windows (flashover), then burnt out and dark, its embers glowing in the room (BurnWindow);
    ///   * a flaming window pours a sheet of flame stuck to the wall: its root in the upper half of the opening, its tip .1-.25
    ///     over the head; each its own size and slow surge; at most 6 a building near, 3 mid, 1 far; the rooms still filling pour
    ///     dark smoke from their heads;
    ///   * from band 2 the roof gives over the first rooms: 4-8 uneven flamelets about .3 tall, their roots sunk into the roof
    ///     (nothing floats over it), a burst every 2-5 s to about 1.5x, the lee roof edge lined with a low sheet; band 3 the
    ///     whole roof; sparks;
    ///   * a heavy grey-black column (Plume) and the flames' own dark smoke;
    ///   * the char, the glow, the rooms and the soot are kept per building (EffectsRenderer.BurnSurface.cs) and outlast the flames;
    ///   * the fire lights the building and the ground round it (the fire light map).
    /// Every flame is placed through PutFlame (EffectsRenderer.FireAnatomy.cs), so the renderer behind it can change without this
    /// file. -perf-off bldseats: the firelook seats below; -perf-off burnstages: the single fire.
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

        /// <summary>The window flames, the roof breach and the roof edge from the building's real openings, by the stage each room
        /// has reached (fb/buildingfire rework, the research report's building rows); false when it has none known. Keys: the
        /// building's tag (0x30000000 ^ seed * 256): openings 4 apart from 0, roof flamelets from 200, the roof edge 216-219, the
        /// collapse from 220, the rubble and the smoulder from 232.</summary>
        bool BuildingFireOpenings(float3 p, float radius, List<FootRect> rects, int band, int seed, string type, float yaw)
        {
            var openings = CityRenderer.OpeningsOf(type, out float top);
            // a building with no glass (a plant, a depot) burns through its roof the same way, staged from a point on its walls
            bool blind = openings == null || openings.Count == 0;
            if (blind && (openings = BlindOpenings(type, rects, ref top)) == null) return false;
            float ground = p.y - .12f;
            math.sincos(yaw, out float sn, out float cs);
            float3 Map(float3 l) => new float3(p.x + l.x * cs + l.z * sn, ground + l.y, p.z - l.x * sn + l.z * cs);
            float3 MapDir(float3 l) => new float3(l.x * cs + l.z * sn, 0, -l.x * sn + l.z * cs);
            ref var r = ref BurnRecord(seed, p, ground, radius, yaw, band, type, openings, top);
            int n = openings.Count, lod = FireLod(p), tag = 0x30000000 ^ (seed * 256);
            float heat = band <= 0 ? .6f : band == 1 ? .7f : band == 2 ? .85f : 1f;
            int mStage = CityRenderer.MeshStage(band);   // the model as it stands (damaged, heavily damaged): its roof fire roots on what is left
            // ---- the windows: the strongest flaming ones (at most 6 near, 3 mid, 1 far), each a sheet of flame stuck to the
            // facade: its root in the upper half of the opening, its tip .1-.25 over the head, hugging the wall; the rooms still
            // filling with smoke pour it from their heads; the burnt-out ones stay dark (their room glows: BurnWindow)
            // fb/buildingfire anti-flash: the detail blends over a band instead of switching at the level's edge (a pan or a zoom
            // switched 6 -> 3 -> 1 windows, sheets -> tongues and the roof's whole layout in one frame): nearW the near detail
            // (1 in, 0 out across e 12-16), midW the middle detail (across 32-36)
            float le = FireLodE(p), nearW = 1f - math.smoothstep(12f, 16f, le), midW = 1f - math.smoothstep(32f, 36f, le);
            int cap = 6, picked = 0, smokers = 0;
            bool smokeOk = lod < 2 && ViewDistance < 70f && AlphaLoad < .75f && !PerfFlags.OffPlumes;
            for (int k = 0; k < (blind ? 0 : n); k++)
            {
                float age = WindowAge(r, k);
                int stage = WindowStage(age);
                if (stage == 0 && lod == 0 && smokers < 4 && R() < .045f)
                {
                    smokers++;
                    var o0 = openings[k];
                    var head = Map(new float3(o0.Center.x, o0.Top, o0.Center.z)) + MapDir(o0.Normal) * .02f;
                    float g0 = .1f + R() * .05f;
                    FireSmoke6(head, Wind * .08f + MapDir(o0.Normal) * .04f + new float3(0, .1f + R() * .05f, 0), .02f + o0.HalfW * .4f, .08f, 3f + R() * 1.5f,
                        new float3(g0, g0 * .96f, g0 * .92f), new float3(.33f, .32f, .31f), .26f, .45f, .05f, .3f * math.saturate(age / .4f), ground);
                }
                if (stage != 1) continue;
                float v = WindowVigour(age) * (.9f + .1f * Hash01(seed, 800 + k));
                if (v < .05f) continue;
                // insertion into the strongest `cap`
                int at = picked < cap ? picked++ : cap;
                if (at == cap) { if (v <= winVig[cap - 1]) continue; at = cap - 1; }
                while (at > 0 && winVig[at - 1] < v) { winVig[at] = winVig[at - 1]; winPick[at] = winPick[at - 1]; at--; }
                winVig[at] = v; winPick[at] = k;
            }
            for (int q = 0; q < picked; q++)
            {
                int k = winPick[q];
                float v = winVig[q];
                var o = openings[k];
                float open = o.Top - o.Bottom;
                float rootY = o.Bottom + open * (.55f + .12f * Hash01(seed, 820 + k));
                float tip = (.1f + .15f * Hash01(seed, 840 + k)) * (.55f + .45f * v);
                float surge = Surge(seed, 860 + k);
                float h = (o.Top - rootY + tip) * (.86f + .28f * surge);
                float w = o.HalfW * 2f * (.75f + .25f * v);
                float lv = heat * (.45f + .55f * v) * (.85f + .15f * surge);
                // (anti-flash: the strongest always; the next two at middle range, the rest near; a sheet near, a tongue far, crossfaded)
                float qw = q == 0 ? 1f : q < 3 ? midW : nearW;
                if (qw < .02f) continue;
                var wroot = Map(new float3(o.Center.x, rootY, o.Center.z));
                if (midW > .02f) PutFlame(tag + k * 4, ElSheet, BodySeat, wroot, MapDir(o.Normal), w, h * qw * midW, lv * qw * midW);
                if (midW < .98f) PutFlame(tag + k * 4 + 3, ElTongue, BodySeat, wroot, MapDir(o.Normal), w, h * qw * (1f - midW), lv * qw * (1f - midW));
                BuildingLight(tag + k * 4, Map(new float3(o.Center.x, o.Top, o.Center.z)) + MapDir(o.Normal) * .07f, lv * qw, .6f);   // the facade lit round it (BurnSurface.cs)
                // dark smoke rolling off the flame's tips and up the wall over it, leaning off with the wind
                if (smokeOk && R() < (lod == 0 ? .3f : .15f) * (.5f + .5f * v))
                    BuildingSmoke(Map(new float3(o.Center.x, rootY + h * .8f, o.Center.z)) + MapDir(o.Normal) * .05f, .035f + o.HalfW * .4f, lv, ground);
            }
            // ---- the roof: once the fire has had its way in the first rooms (band 2 on), it breaks through over them: a field of
            // 4-8 uneven flamelets about .3 tall, their roots sunk into the roof, a burst every 2-5 s to about 1.5x, the roof
            // edge nearest the wind's lee lined with a low sheet; band 3 the whole roof
            var b = rects[0];
            for (int k = 1; k < rects.Count; k++) if (rects[k].HalfW * rects[k].HalfD * rects[k].Top > b.HalfW * b.HalfD * b.Top) b = rects[k];
            if (b.Top < .05f) b.Top = top > .05f ? top * .8f : .3f;
            math.sincos(b.Yaw, out float rs, out float rc);
            float3 OnRect(float u, float v, float hh) => Map(new float3(b.X + u * rc + v * rs, hh, b.Z - u * rs + v * rc));
            float3 RectDir(float u, float v) => MapDir(new float3(u * rc + v * rs, 0, -u * rs + v * rc));
            var oc = openings[r.Origin].Center;
            float cu = math.clamp((oc.x - b.X) * rc - (oc.z - b.Z) * rs, -b.HalfW * .55f, b.HalfW * .55f);
            float cv = math.clamp((oc.x - b.X) * rs + (oc.z - b.Z) * rc, -b.HalfD * .55f, b.HalfD * .55f);
            float a0 = WindowAge(r, r.Origin);
            float g = band >= 2 ? math.saturate((a0 - 1.2f) / 1.5f) : 0f;
            if (blind && band >= 1) g = math.max(g, band == 1 ? .2f : .35f);   // its roof is the only way out for the fire
            if (band >= 3) g = math.max(g, .6f);
            if (g > 0f)
            {
                float eu = math.lerp(.35f, 1f, g) * b.HalfW * .85f, ev = math.lerp(.35f, 1f, g) * b.HalfD * .85f;
                if (g > .8f) { cu *= 1f - (g - .8f) * 5f; cv *= 1f - (g - .8f) * 5f; }   // the whole roof: centred on it
                // (anti-flash: laid out at the near count at every level, so a level change moves none of them; the middle range
                // keeps every third, far off the first, the kept ones widening as the rest shrink away)
                int nf = 4 + (int)math.round(4f * g), third = (nf + 2) / 3;
                float FlameletW(int j) => j == 0 ? 1f : j % third == 0 ? midW : nearW;
                float nfEff = 1f + (nf - 1) * nearW;
                for (int j = 1; j < nf; j++) if (j % third == 0) nfEff += midW - nearW;
                float mean = (band >= 3 ? .3f : .24f) * (.7f + .3f * g);
                // the bursts: one flamelet (and a little its neighbour) every 2-5 s, rising to about 1.5x its height and back
                float period = 2f + 3f * Hash01(seed, 900);
                float tb = markClock / period;
                int kb = (int)math.floor(tb);
                float local = (tb - kb) * period - Hash01(seed, 901 + (kb & 63)) * period * .3f;
                if (local < 0f) { kb--; local += period; }
                float env = math.smoothstep(0f, .5f, local) * (1f - math.smoothstep(.8f, 1.8f, local));
                int jb = (int)(Hash01(seed, 970 + (kb & 63)) * nf) % nf;
                // in clumps, not a row: most round the breach, the rest round a second hole the fire has opened (band 3), each
                // clump a tight knot of uneven flames with bare roof between the clumps (a long narrow roof lined them up)
                float su = b.HalfW * .88f, sv = b.HalfD * .88f;
                float c2u = (Hash01(seed, 912) - .5f) * 2f * su, c2v = (Hash01(seed, 913) - .5f) * 2f * sv;
                if (math.abs(c2u - cu) + math.abs(c2v - cv) < (su + sv) * .5f) { c2u = -c2u; c2v = -c2v; }
                bool two = g > .65f && nf >= 4;
                // the holes burned through the roof under the clumps (the shader: a ragged dark hole, a glowing rim, the tiles
                // round it lit), grown with the fire and kept once open
                {
                    float cr0 = math.min(eu, ev) * 1.2f + math.min(math.max(eu, ev), .25f) * .35f;
                    float br = math.clamp(cr0 * math.lerp(.25f, .45f, g) * .7f, .04f, .18f);   // (rework7: up to .32 read as a disc over the roof; rework8: .22 still a blot)
                    r.Breach = new float4(OnRect(cu, cv, RoofHeight(type, mStage, b, cu, cv, rc, rs)), math.max(br, r.Breach.w));
                    if (two || r.Breach2.w > 0f) r.Breach2 = new float4(OnRect(c2u, c2v, RoofHeight(type, mStage, b, c2u, c2v, rc, rs)), math.max(two ? br * .6f : 0f, r.Breach2.w));
                }
                int smokeAt = smokeOk ? (int)(R() * nf) : -1, smokeAt2 = smokeOk && lod == 0 && band >= 3 ? (int)(R() * nf) : -1;
                if (smokeAt >= 0 && FlameletW(smokeAt) < .5f) smokeAt = 0;
                for (int j = 0; j < nf; j++)
                {
                    bool second = two && j % 3 == 2;
                    float ku = second ? c2u : cu, kv = second ? c2v : cv;
                    float spread = (second ? .55f : 1f) * math.lerp(.45f, .8f, g);
                    // a disc of the clump's own radius (sunflower spacing), squashed to the roof's shape
                    float rr = nf == 1 ? 0f : math.sqrt((j + .5f) / nf), aa = j * 2.39996f + Hash01(seed, 910) * 6.283f;
                    float cr = math.min(eu, ev) * 1.2f + math.min(math.max(eu, ev), .25f) * .35f;
                    float u = math.clamp(ku + math.cos(aa) * rr * cr * spread * (eu >= ev ? 1.4f : 1f), -su, su);
                    float vv = math.clamp(kv + math.sin(aa) * rr * cr * spread * (ev > eu ? 1.4f : 1f), -sv, sv);
                    float fw = FlameletW(j);
                    if (fw < .02f) continue;
                    float w = math.clamp(math.min(eu, ev) * 1.5f / math.sqrt(nfEff), .05f, .15f) * (.6f + .8f * Hash01(seed, 930 + j)) * math.lerp(1.6f, 1f, midW);
                    float sink = .03f + .05f * Hash01(seed, 940 + j);
                    float burst = j == jb ? .5f : j == (jb + 1) % nf ? .2f : 0f;
                    float hj = mean * Uneven(seed, 950 + j) * (1f + burst * env) * math.lerp(1.3f, 1f, midW) * fw;
                    float lv = heat * (.7f + .3f * g) * (.85f + .15f * Surge(seed, 960 + j)) + .1f * burst * env;
                    float roofY = RoofHeight(type, mStage, b, u, vv, rc, rs);
                    PutFlame(tag + 200 + j, ElFlamelet, BodySeat, OnRect(u, vv, roofY - sink), new float3(0, 1, 0), w, hj + sink * fw, math.saturate(lv) * fw);
                    // the smoke pouring off the tips (a building this far gone: one or two billows a tick), leaning with the wind
                    if ((j == smokeAt || j == smokeAt2) && R() < .85f) BuildingSmoke(OnRect(u, vv, roofY + hj * .75f), w * .6f + .03f, math.saturate(lv), ground);
                }
                float breachY = RoofHeight(type, mStage, b, cu, cv, rc, rs);
                BuildingLight(tag + 200, OnRect(cu, cv, breachY + .08f), heat * (.45f + .4f * g), .6f);   // (rework7: at .6 + .6g the roof round the breach went a pale cream at night)
                // the roof edge in the fire's lee (or the nearest the breach in still air): a low sheet licking over it. Only an
                // eave, where the roof holds one height along the piece: on a gable end the roof's slope left the sheet hanging in
                // the air as a curtain with a straight foot. Its foot sits just inside the edge and a little under the roof
                // there, so the roof hides it and the flame rises out of the burning eave
                if (g > .3f)
                {
                    var wind = new float2(Wind.x, Wind.z);
                    bool still = math.lengthsq(wind) < .01f;
                    int best = -1; float bestK = -1e9f, along = 0f, ew = 0f, edgeY = 0f;
                    for (int e = 0; e < 4; e++)
                    {
                        float du = e == 0 ? 1f : e == 1 ? -1f : 0f, dv = e == 2 ? 1f : e == 3 ? -1f : 0f;
                        var dn = RectDir(du, dv);
                        float elen = du != 0f ? b.HalfD * 2f : b.HalfW * 2f;
                        float al = du != 0f ? math.clamp(cv, -b.HalfD * .5f, b.HalfD * .5f) : math.clamp(cu, -b.HalfW * .5f, b.HalfW * .5f);
                        float w0 = math.min(elen * .45f, .2f + .25f * g);
                        float lo = 1e9f, hi = -1e9f;
                        for (int s = -1; s <= 1; s++)
                        {
                            float a = al + s * w0 * .5f;
                            float hh = du != 0f ? RoofHeight(type, mStage, b, du * b.HalfW * .9f, a, rc, rs) : RoofHeight(type, mStage, b, a, dv * b.HalfD * .9f, rc, rs);
                            lo = math.min(lo, hh); hi = math.max(hi, hh);
                        }
                        if (hi - lo > .02f + .12f * w0) continue;   // a gable end or a hip: the roof slopes along it
                        float kk = still ? -(math.abs(cu - du * b.HalfW) * math.abs(du) + math.abs(cv - dv * b.HalfD) * math.abs(dv)) : dn.x * wind.x + dn.z * wind.y;
                        if (kk > bestK) { bestK = kk; best = e; along = al; ew = w0; edgeY = lo; }
                    }
                    if (best >= 0)
                    {
                        float eu2 = best == 0 ? 1f : best == 1 ? -1f : 0f, ev2 = best == 2 ? 1f : best == 3 ? -1f : 0f;
                        float len = eu2 != 0f ? b.HalfD * 2f : b.HalfW * 2f;
                        // a short piece near the breach (two segments at most: a long run along the eave read as a row of blobs),
                        // and once the whole roof burns a second, smaller one further along with bare eave between
                        float3 EdgeAt(float a) => eu2 != 0f ? OnRect(eu2 * b.HalfW * .92f, a, edgeY - .035f) : OnRect(a, ev2 * b.HalfD * .92f, edgeY - .035f);
                        float eh = (.1f + .12f * g) * (.85f + .3f * Surge(seed, 980)) + .06f, elv = heat * (.65f + .25f * g);
                        if (midW > .02f) PutFlame(tag + 216, ElSheet, BodySeat, EdgeAt(along), RectDir(eu2, ev2), ew, eh * midW, elv * midW);
                        if (midW < .98f) PutFlame(tag + 212, ElTongue, BodySeat, EdgeAt(along), RectDir(eu2, ev2), ew, eh * (1f - midW), elv * (1f - midW));
                        if (g > .7f && midW > .02f && len > .7f)
                        {
                            float side = along > 0f ? -1f : 1f, a2 = along + side * (ew * .5f + .12f + .1f * Hash01(seed, 985) + .1f);
                            a2 = math.clamp(a2, -len * .42f, len * .42f);
                            PutFlame(tag + 219, ElTongue, BodySeat, EdgeAt(a2), RectDir(eu2, ev2), .09f + .06f * Hash01(seed, 986),
                                ((.08f + .1f * g) * (.8f + .4f * Surge(seed, 987)) + .06f) * midW, heat * (.55f + .25f * g) * midW);
                        }
                    }
                }
                // sparks lifting off the burning roof, carried downwind
                if (band >= 3 && R() < .35f && ViewDistance < 50f)
                {
                    float spu = cu + (R() - .5f) * eu * 2f, spw = cv + (R() - .5f) * ev * 2f;
                    var sp = OnRect(spu, spw, RoofHeight(type, mStage, b, spu, spw, rc, rs) + .05f);
                    var spv = new float3(Wind.x * .3f + (R() - .5f) * .2f, .35f + R() * .45f, Wind.z * .3f + (R() - .5f) * .2f);
                    Emit(sp, spv, .004f + R() * .003f, 0, 1.4f + R() * 1.6f, new float3(1f, .62f, .2f), new float3(.9f, .22f, .04f), 1f, true, 2.5f, .5f, .1f, Streak, default, true);
                }
            }
            // the ground and the walls lit: a heat spot at the foot (the fire light map)
            if (band >= 1 || r.Share > .3f) FlameSpot(new float3(p.x, ground, p.z), radius * (.45f + .15f * band) * (1f + .7f * math.saturate(UnityEngine.Shader.GetGlobalVector(BurnFrontLightId).w)), .6f);   // (wider at night: the street round a burning building lit)
            // a heavy, grey-black column: over the breach once the roof has gone, else out of the eaves
            if (R() < (band <= 1 ? .45f : .5f)) BuildingColumn(OnRect(cu * g, cv * g, RoofHeight(type, mStage, b, cu * g, cv * g, rc, rs) + .02f), band <= 1 ? .32f : band == 2 ? .45f : .58f, band <= 1 ? .85f : 1f);
            return true;
        }

        readonly int[] winPick = new int[8];

        /// <summary>fb/buildingfire anti-flash: FireLod's measure itself (under 14 near, under 34 middle), for detail that blends.</summary>
        float FireLodE(float3 p)
        {
            float dx = p.x - ViewFocus.x, dz = p.z - ViewFocus.z;
            if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
            return ViewDistance + math.sqrt(dx * dx + dz * dz) * .6f;
        }
        readonly float[] winVig = new float[8];

        /// <summary>A billow of the dark smoke a building fire pours off its flames' tips (at, map; size the tongue's width; heat
        /// 0..1): born narrow and near-black over the tip, lit warm from under, climbing and widening, leaning off downwind and
        /// greying as it thins (the research report: smoke leaves the tips, it is not a haze over the building).</summary>
        void BuildingSmoke(float3 at, float size, float heat, float ground)
        {
            float g = .05f + R() * .04f;
            SmokeThin(out float thin, out float clear);
            FireSmoke6(at, Wind * .34f + new float3((R() - .5f) * .03f, .2f + R() * .08f, (R() - .5f) * .03f), size * (.8f + .4f * R()) * thin, (.3f + .15f * R() + size * 2f) * thin,
                5f + R() * 2f, new float3(g, g * .96f, g * .92f), new float3(.27f, .26f, .25f), (.42f + .1f * heat) * clear, .4f, .06f, .3f * heat, ground);   // (rework7: leaning less and denser, from the high camera it hid the building under it)
        }

        /// <summary>fb/buildingfire (2026-12-30, the user: "reduce the rising smoke a little, it blocks a lot of the screen"): a
        /// burning building's smoke about a third narrower and more see-through at combat zoom (its column covered half the
        /// picture), less so further out, where it still reads as a dark column. thin scales a billow's size, clear its opacity.</summary>
        void SmokeThin(out float thin, out float clear)
        {
            float far = math.saturate((ViewDistance - 5f) / 15f);
            thin = math.lerp(.62f, .86f, far); clear = math.lerp(.58f, .9f, far);   // (rework17 at .68 / .66: the band-1 column still a dark mass at combat zoom)
        }

        /// <summary>A burning building's heavy grey-black column (Plumes.cs PlumeOil's billow, thinned by <see cref="SmokeThin"/>).</summary>
        void BuildingColumn(float3 p, float size, float vigour)
        {
            if (PerfFlags.OffPlumes || vigour <= 0f) return;
            BlastLod(p, out float zoomOut, out bool offView);
            float load = AlphaLoad;
            if (offView || load > .85f) return;
            if (R() > .42f * (1f - zoomOut * .45f) * (load > .6f ? .5f : 1f)) return;
            float plume = 1f + zoomOut * 1.6f + WideK * .55f, floor = GroundOr(p), wob = (R() - .5f) * .04f, g = .07f + R() * .04f;
            SmokeThin(out float thin, out float clear);
            EmitBlast(p + new float3(wob, .05f, -wob), Wind * .14f + new float3(wob, .32f + R() * .1f, -wob), (.14f + size * .4f) * plume * thin, (.34f + size * .6f) * plume * thin,
                7f + R() * 3f, new float3(g, g * .95f, g * .9f), new float3(.40f, .39f, .38f), (.6f * vigour + .12f) * clear, 0f, .28f, .07f,
                26f + R() * 14f, false, .5f, floor - .05f);
        }

        /// <summary>The roof's height over the ground at (u, v) on footprint rect b (rect-local, its yaw's cos rc and sin rs): the
        /// staged model's roof where it has one (a pitched roof's slope, a lower annex), else the rect's top. A damaged
        /// model (stage 1-2, CityRenderer.MeshStage) by what is left of it: a heavily damaged building's roof has partly gone,
        /// so its fire roots on the broken walls and the rubble inside, never in the air where the roof was.</summary>
        static float RoofHeight(string type, int stage, in FootRect b, float u, float v, float rc, float rs)
        {
            float x = b.X + u * rc + v * rs, z = b.Z - u * rs + v * rc;
            float h0 = CityRenderer.RoofAt(type, x, z, out float h) && h > b.Top * .5f && h < b.Top * 2.2f + .1f ? h : b.Top;
            // a lightly damaged model (stage 1) has the same roof bar a hole or two: a flame over a hole roots a little down
            // in it and still shows above the tiles (rework7: rooted on the floor below, the roof flames sank out of sight)
            if (stage > 0 && CityRenderer.RoofAt(type, stage, x, z, out float hs) && hs < b.Top * 2.2f + .1f)
                return stage == 1 ? math.max(math.max(hs, .03f), h0 - .1f) : math.max(hs, .03f);
            return h0;
        }

        static readonly Dictionary<string, List<Opening>> blindOf = new Dictionary<string, List<Opening>>();
        static readonly HashSet<List<Opening>> blindLists = new HashSet<List<Opening>>();

        /// <summary>A building with no glass known: four points high on the walls of its biggest block (one on each face, at an
        /// upper floor's height), only to stage its fire from: no flames, rooms or soot at them (the burn record's Blind). Per type.</summary>
        static List<Opening> BlindOpenings(string type, List<FootRect> rects, ref float top)
        {
            if (type == null || rects == null || rects.Count == 0) return null;
            if (!blindOf.TryGetValue(type, out var list))
            {
                var b = rects[0];
                for (int k = 1; k < rects.Count; k++) if (rects[k].HalfW * rects[k].HalfD > b.HalfW * b.HalfD) b = rects[k];
                float tp = b.Top > .05f ? b.Top : top > .05f ? top * .8f : .3f;
                math.sincos(b.Yaw, out float rs, out float rc);
                list = new List<Opening>(4);
                for (int e = 0; e < 4; e++)
                {
                    float du = e == 0 ? 1f : e == 1 ? -1f : 0f, dv = e == 2 ? 1f : e == 3 ? -1f : 0f;
                    float u = du * b.HalfW, v = dv * b.HalfD;
                    var c = new float3(b.X + u * rc + v * rs, tp * .62f, b.Z - u * rs + v * rc);
                    var nn = new float3(du * rc + dv * rs, 0, -du * rs + dv * rc);
                    list.Add(new Opening { Center = c, Normal = nn, HalfW = math.min(.06f, (du != 0f ? b.HalfD : b.HalfW) * .3f), Bottom = tp * .45f, Top = tp * .8f });
                }
                blindOf[type] = list;
                blindLists.Add(list);
            }
            if (top < .05f) foreach (var o in list) top = math.max(top, o.Top / .8f);
            return list;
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
