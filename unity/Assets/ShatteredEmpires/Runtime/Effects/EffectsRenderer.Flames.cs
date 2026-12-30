using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/flames (2026-12-26, user: "fix the flames all around to look even better"; the turret jet read as a thin, laser-like
    /// beam). One fire look shared by every source: the flamethrower jets (turrets fl1-3 and the rifle squad's flame troopers),
    /// burning ground (turret napalm, the Blight's Flame Squad), burning buildings and breaches, burning wrecks and spilt fuel,
    /// forest fires and the Mire's fire line.
    ///   * <see cref="FlameVolume"/>: a fire is layered volumes, not single cards: an alpha-blended flipbook body (orange to deep
    ///     red, solid over daylight ground, its tips cooling to soot in Billboard.shader), an additive white-yellow core lower in
    ///     it, a faster lick breaking off its side, and embers.
    ///   * Smoke comes off the flame tips (dark, lit by the fire lights from below), as simulated blast-sprite billows on the
    ///     Medium and higher effects tiers.
    ///   * Heat: each fire leaves a flickering ground glow (the wildfire's SE/GroundGlow batch) and a heat light candidate
    ///     (EffectsRenderer.Lights) that lights the walls, hulls and trees round it, from <see cref="FlameSpot"/>.
    ///   * The jet is a tight rod at the nozzle that snakes, widens with the square of the distance, rides its ballistic arc,
    ///     breaks up past two thirds of its length into rolling fireballs and lands in a lick of flame that climbs the target.
    ///     It never draws past the weapon's reach.
    /// Bounded: a shared per-0.15 s budget of detailed fires (<see cref="FireDetailBudget"/>) and jets
    /// (<see cref="JetDetailBudget"/> per 0.25 s); fires past it draw their cheap form. At most <see cref="MaxFlameSpots"/>
    /// glow spots. No allocation: fixed arrays. -perf-off flames restores the old look (the *Legacy methods).
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly int FlameLookId = Shader.PropertyToID("_SE_FlameLook");
        const int FireDetailBudget = 22, JetDetailBudget = 10, MaxFlameSpots = 128;
        int fireDetailLeft = FireDetailBudget, jetDetailLeft = JetDetailBudget;
        float fireBudgetAt, jetBudgetAt;
        // ground heat glow and fire lights under building, wreck, ground and jet fires: xyz map position, w radius; expiry (fxClock)
        readonly float4[] spotAt = new float4[MaxFlameSpots];
        readonly float[] spotUntil = new float[MaxFlameSpots];
        int spotCount;
        const int MaxSpotLights = 8;
        readonly float[] spotLightD2 = new float[MaxSpotLights];
        readonly int[] spotLightIdx = new int[MaxSpotLights];
        static readonly float3 FlameSootFoot = new float3(.075f, .065f, .058f), FlameSootTop = new float3(.36f, .35f, .34f);

        /// <summary>The flame look is on (not -perf-off flames).</summary>
        static bool FlameLook => !PerfFlags.OffFlames;

        /// <summary>True while this 0.15 s window still has detailed fires to spend (a crowd of fires in view draws the rest cheaply).</summary>
        bool FireDetail()
        {
            if (fxClock - fireBudgetAt > .15f || fxClock < fireBudgetAt) { fireBudgetAt = fxClock; fireDetailLeft = (int)(FireDetailBudget * math.max(.5f, Intensity)); }
            return fireDetailLeft-- > 0;
        }

        bool JetDetail()
        {
            if (fxClock - jetBudgetAt > .25f || fxClock < jetBudgetAt) { jetBudgetAt = fxClock; jetDetailLeft = (int)(JetDetailBudget * math.max(.5f, Intensity)); }
            return jetDetailLeft-- > 0;
        }

        /// <summary>
        /// One layered flame volume rooted at <paramref name="at"/> (map units; the flipbook tongue is .7 x 1.4 of
        /// <paramref name="size"/>, standing on its root): the alpha body, the additive core (scaled by
        /// <paramref name="coreK"/>), a lick off its side and now and then an ember. Uses the current emitDelay. Returns the
        /// particles spent.
        /// </summary>
        int FlameVolume(float3 at, float size, float level, float3 lean, float life, bool close, float coreK = 1f)
        {
            int n = 0;
            bool rich = Intensity >= .7f;
            level = math.saturate(level);
            // the body: alpha-blended so it reads as a solid mass of flame over bright ground; its tips cool to soot in the shader
            if (rich)
            {
                EmitFlipbookBody(at, lean * .9f, size * 1.08f, size * .28f, life * 1.1f, FlameHot, FlameDeep, .62f + .25f * level, .35f, .6f, .05f);
                n++;
            }
            // the core: additive white-yellow heat, lower and narrower, blooming in HDR
            EmitFlipbook(at + new float3(0, size * .03f, 0), lean, size * (rich ? .72f : 1f), size * .2f, life * .8f, FlameCore, FlameHot,
                (rich ? .85f : .8f) * coreK, .7f + .6f * level, .6f, .04f);
            n++;
            // a lick tearing off the side, faster and higher
            if (R() < .35f + .4f * level)
            {
                var o = new float3((R() - .5f) * size * .55f, size * (.25f + R() * .3f), (R() - .5f) * size * .55f);
                EmitFlipbook(at + o, lean * 1.5f + new float3(0, .05f, 0), size * (.38f + R() * .2f), size * .1f, life * (.45f + R() * .2f), FlameHot, FlameDeep,
                    .8f * coreK, .55f, .5f, .12f);
                n++;
            }
            if (close && R() < .3f * level)
            {
                var v = new float3(Wind.x * .3f + (R() - .5f) * .25f, .45f + R() * .5f, Wind.z * .3f + (R() - .5f) * .25f);
                Emit(at + new float3(0, size * .6f, 0), v, .004f + R() * .002f, 0, .8f + R() * 1.1f, new float3(1f, .72f, .3f), new float3(.9f, .25f, .05f), 1f, true, 2.4f, .6f, .15f, Streak, default, true);
                n++;
            }
            return n;
        }

        /// <summary>Dark smoke rolling off flame tips at <paramref name="top"/> (size: the flame's): a simulated billow on the
        /// Medium and higher tiers (lit by the sun and the fire lights), a lit puff below.</summary>
        void FlameSoot(float3 top, float size, float alpha, float groundY)
        {
            float g = R() * .04f;
            var v = Wind * .09f + new float3((R() - .5f) * .04f, .18f + R() * .1f, (R() - .5f) * .04f);
            if (Intensity >= .7f && !PerfFlags.OffExplosionFx)
                EmitBlast(top, v, size * (1.1f + R() * .4f), size * 1.3f, 2.2f + R() * 1.4f, FlameSootFoot + g, FlameSootTop + g, alpha,
                    PerfFlags.OffFireSmoke6 ? .3f : -.75f, .45f, .05f, 24f + R() * 10f, false, .5f, groundY - .05f);   // fb/firelook: lit from the fire below
            else   // fb/firelook: six-way lit on the lower tiers too (EffectsRenderer.FireSmoke6.cs)
                FireSmoke6(top, v, size * .7f, size * 1.2f, 1.8f + R() * 1.2f, FlameSootFoot + g, FlameSootTop + g, alpha * .7f, .45f, .06f, .7f, groundY);
        }

        /// <summary>A fire's heat on the ground and its surroundings for <paramref name="hold"/> seconds: a flickering ground
        /// glow and a heat light (renewed in place by a fire that keeps burning).</summary>
        void FlameSpot(float3 p, float radius, float hold)
        {
            if (!FlameLook || ViewDistance > 60f) return;
            // a fire that keeps burning renews its spot: calls jittered round one building or wreck merge into one or two
            float until = fxClock + hold, merge = math.max(radius * .8f, .2f), near2 = merge * merge;
            int slot = -1, soonest = 0;
            for (int i = 0; i < spotCount; i++)
            {
                float dx = spotAt[i].x - p.x, dz = spotAt[i].z - p.z;
                if (dx * dx + dz * dz < near2)
                {
                    spotUntil[i] = math.max(spotUntil[i], until);
                    spotAt[i].w = math.max(spotAt[i].w * .9f, radius);
                    return;
                }
                if (spotUntil[i] < spotUntil[soonest]) soonest = i;
            }
            if (spotCount < MaxFlameSpots) slot = spotCount++;
            else if (spotUntil[soonest] < until) slot = soonest;
            if (slot < 0) return;
            spotAt[slot] = new float4(p.x, p.y, p.z, radius);
            spotUntil[slot] = until;
        }

        /// <summary>Drops the spots whose fire went out (once a frame, from DrawFireGlow).</summary>
        void ExpireFlameSpots()
        {
            for (int i = 0; i < spotCount; i++)
            {
                if (spotUntil[i] > fxClock) continue;
                spotCount--;
                spotAt[i] = spotAt[spotCount]; spotUntil[i] = spotUntil[spotCount];
                i--;
            }
        }

        /// <summary>The spots' glow quads into the fire-glow batch (after the wildfire's own hexes).</summary>
        void AddFlameSpotGlow(float reach2)
        {
            if (!PerfFlags.OffFlameJet2 && FireMapOn) return;   // fb/buildingfire rework (the review: an orange wash on the ground): the light map lights the ground instead
            for (int i = 0; i < spotCount && fireGlow.Count < MaxFireGlow; i++)
            {
                var s = spotAt[i];
                var p = s.xyz;
                float dx = p.x - ViewFocus.x, dz = p.z - ViewFocus.z;
                if (viewPeriod > 0f) { float k = viewPeriod * math.round(dx / viewPeriod); dx -= k; p.x -= k; }
                if (dx * dx + dz * dz > reach2) continue;
                float fade = math.saturate((spotUntil[i] - fxClock) / .4f);
                float size = s.w * 2.2f;
                float yaw = math.frac(math.sin(p.x * 12.9898f + p.z * 78.233f) * 43758.5453f) * 6.2832f;
                bool bedOnly = FireMapOn && !PerfFlags.OffBurnFront;   // fb/firelook: a small ember heart (the light map lights round it)
                fireGlow.Add(GlowOnGround(p, yaw, bedOnly ? size * .3f : size, .015f, bedOnly ? new float4(1f, .26f, .05f, .12f * fade) : new float4(1f, .38f, .1f, .32f * fade)));
            }
        }

        /// <summary>
        /// fixall (a straight-edged glow where a jet lands on a slope): a ground glow quad laid on the slope under it, tilted to
        /// the ground's mean normal over the quad and lifted to the higher of its centre and its sides, instead of a level quad
        /// that cut into the hillside along a straight line.
        /// </summary>
        InstanceData GlowOnGround(float3 p, float yaw, float size, float lift, float4 color)
        {
            float c = GroundOr(p);
            var q = quaternion.RotateY(yaw);
            if (GroundAt != null)
            {
                float e = math.max(.06f, size * .35f);
                float xa = GroundAt(p.x + e, p.z), xb = GroundAt(p.x - e, p.z), za = GroundAt(p.x, p.z + e), zb = GroundAt(p.x, p.z - e);
                var n = math.normalize(new float3(-(xa - xb) / (2f * e), 1f, -(za - zb) / (2f * e)));
                var nu = MapSpace.W(n);
                q = math.mul((quaternion)Quaternion.FromToRotation(Vector3.up, new Vector3(nu.x, nu.y, nu.z)), q);
                c = math.max(c, (xa + xb + za + zb) * .25f);   // a hollow or a crest: over the higher of the middle and the sides
            }
            return InstanceData.TRS(MapSpace.W(new float3(p.x, c + lift, p.z)), q, new float3(size, 1f, size), color);
        }

        /// <summary>This frame's heat lights for the spots (EffectsRenderer.Lights.cs FlushLights), flickering.</summary>
        void SubmitFlameSpotLights()
        {
            if (!FlameLook || spotCount == 0 || ViewDistance > 45f) return;
            float t = fxClock;
            // only the few spots nearest the view focus light up (a city ablaze would otherwise fill the light budget and
            // cost every lit pixel): a fixed insertion pick, no allocation
            int lit = 0;
            for (int i = 0; i < spotCount; i++)
            {
                float dx = spotAt[i].x - ViewFocus.x, dz = spotAt[i].z - ViewFocus.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                float d2 = dx * dx + dz * dz;
                int j = lit < MaxSpotLights ? lit++ : MaxSpotLights;
                if (j == MaxSpotLights) { if (d2 >= spotLightD2[MaxSpotLights - 1]) continue; j = MaxSpotLights - 1; }
                while (j > 0 && spotLightD2[j - 1] > d2) { spotLightD2[j] = spotLightD2[j - 1]; spotLightIdx[j] = spotLightIdx[j - 1]; j--; }
                spotLightD2[j] = d2; spotLightIdx[j] = i;
            }
            for (int n = 0; n < lit; n++)
            {
                int i = spotLightIdx[n];
                var s = spotAt[i];
                float fade = math.saturate((spotUntil[i] - t) / .4f);
                float flicker = .8f + .12f * math.sin(t * 12.1f + i * 1.93f) + .08f * math.sin(t * 25.3f + i * 4.1f);
                LightCandidate(s.xyz + new float3(0, .08f + s.w * .6f, 0), FireColor, (.35f + s.w * 1.4f) * flicker * fade, .45f + s.w * 2.4f);
            }
        }

        // ------------------------------------------------------------------ the sources

        /// <summary>Continuous fire on a burning building, a breach, a wreck or spilt fuel (size: the fire's spread).</summary>
        void Fire(float3 p, float size, bool vehicle)
        {
            if (!FlameLook) { FireLegacy(p, size, vehicle); return; }
            // a burning vehicle (the game's wreck fires are the small ones) now and then cooks off rounds or fuel
            if (vehicle && R() < .006f) SecondaryExplosion(p);
            float groundY = GroundOr(p);
            FlameSpot(new float3(p.x, groundY, p.z), math.clamp(size * .8f, .05f, .5f), .45f);
            // zoomed well out a fire is one volume and a plain smoke puff (the detail would be a few pixels)
            bool detail = ViewDistance < 45f && FireDetail();
            bool close = ViewDistance < 30f;
            // far out a fire is fewer, bigger volumes (the same mass of flame on screen for fewer particles)
            float far = math.saturate((ViewDistance - 30f) / 60f);
            int volumes = !detail ? 1 : size > .25f ? 3 : 2;
            float top = 0f;
            for (int k = 0; k < volumes; k++)
            {
                var o = new float3(R() - .5f, 0, R() - .5f) * size * (k == 0 ? .35f : .75f);
                float s = size * (k == 0 ? .75f + R() * .2f : .45f + R() * .25f) * (1f + far * .5f) * (detail ? 1f : 1.25f);
                var lean = new float3(Wind.x * .04f, .05f + R() * .06f, Wind.z * .04f);
                FlameVolume(p + o + new float3(0, size * .04f, 0), s, .85f, lean, .42f + R() * .3f, close);
                top = math.max(top, s * 1.3f);
            }
            // a tall tongue licking up out of the mass now and then
            if (detail && R() < .3f)
                EmitFlipbook(p + new float3((R() - .5f) * size * .4f, size * .3f, (R() - .5f) * size * .4f), new float3(Wind.x * .06f, .14f, Wind.z * .06f),
                    size * (.35f + R() * .15f), size * .1f, .28f + R() * .12f, FlameCore, FlameHot, .75f, .8f, .5f, .1f);
            // embers lifted on the hot air
            if (R() < .6f)
            {
                var ev = new float3(R() - 0.5f, 1f + R(), R() - 0.5f) * 0.3f;
                Emit(p + new float3(R() - 0.5f, 0.1f, R() - 0.5f) * size, ev, 0.004f, 0, 1.2f + R(), new float3(1f, 0.6f, 0.2f), new float3(0.8f, 0.2f, 0.05f), 1f, true, 2f, 0.3f, 0.2f, Streak, default, true);
            }
            // smoke rolling off the flame tips (fire-lit, greying as it climbs); light enough that many fires do not stack into a black sheet
            if (!detail) { if (R() < .4f) FireSmoke6(p + new float3(0, top + size * .2f, 0), Wind * .09f + new float3(0, .2f, 0), size * .3f, size * .5f, 1.8f + R(), FlameSootFoot, FlameSootTop, .18f, .45f, .06f, .6f, groundY); }   // fb/firelook: six-way lit
            else
                FlameSoot(p + new float3((R() - .5f) * size * .3f, top + size * .2f, (R() - .5f) * size * .3f), size * .42f, .26f, groundY);
        }

        /// <summary>A flamer volley: a jet from the nozzle <paramref name="from"/> toward <paramref name="to"/> lasting about
        /// <paramref name="seconds"/>, blooming to <paramref name="halfAngle"/> (radians), drawn no longer than
        /// <paramref name="maxReach"/> (0: no limit); <paramref name="bulk"/> scales its body (a turret's projector throws more
        /// fuel than a trooper's wand, and more at each level).</summary>
        public void FlamerJet(float3 from, float3 to, float halfAngle, float seconds = .9f, bool lead = true, float maxReach = 0f, float bulk = 1f)
        {
            if (!FlameLook) { FlamerJetLegacy(from, to, halfAngle, seconds, lead); return; }
            if (!PerfFlags.OffFlameJet2) { FlamerJet2(from, to, halfAngle, seconds, lead, maxReach, bulk); return; }   // fb/buildingfire rework: the torn stream (FlameJet2.cs)
            var d = to - from;
            d.y = 0;
            float len = math.length(d);
            if (len < .05f) return;
            var dir = d / len;
            // the jet ends at the weapon's reach (turrets lane: a target backing away stretched the stream past it)
            if (maxReach > .1f && len > maxReach)
            {
                float lift = to.y - GroundOr(to);
                to = from + dir * maxReach;
                to.y = GroundOr(to) + math.clamp(lift, 0f, .1f);
                len = maxReach;
            }
            float drop = to.y - from.y;
            // a crowd of jets in view: past the budget a volley draws as a plain stream (no landing fire, fireballs or smoke)
            if (lead && !JetDetail()) lead = false;
            var side = new float3(dir.z, 0, -dir.x);
            float spread = math.tan(math.clamp(halfAngle, .05f, 1.2f));
            float zs = 1f + 1.3f * math.saturate((ViewDistance - 12f) / 50f);
            bool near = ViewDistance < 32f, rich = Intensity >= .7f, far = ViewDistance > 45f;
            const float flight = .38f, fall = -2.6f;
            float speed = len / flight;
            float climb = (drop - .5f * fall * flight * flight) / flight;
            var launch = dir * speed + new float3(0, climb, 0);
            float groundTo = GroundOr(to);
            // the cone's half width where it lands, at RTS scale: wide enough to read as a fan of fire, not the full cone
            float endW = math.clamp(len * spread * .2f, .06f, .2f);
            // fb/polishfx (item 33): nothing drawn past the end of the stream. The last ribbon segment's overlap stretch, the
            // fireballs' forward drift and the landing fire all reached .1-.25 beyond it, so a jet at full reach looked longer
            // than the weapon's reach when the target had backed away. -perf-off flamereach restores the old spread.
            bool trim = !PerfFlags.OffFlameReach;
            float endBias = trim ? .32f : 0f;

            // ---- the stream: overlapping fire-ribbon segments re-laid along the arc every lap of the volley. A tight rod at the
            // nozzle, widening with the square of the distance, snaking on two beats; its far third thins as it breaks up into
            // the rolling fireballs below. An additive halo over its outer half blooms it; a white-hot core runs the first half.
            const int segs = 6;
            float step = far ? .1f : .075f;
            int laps = Mathf.Max(4, (int)(seconds / step * math.max(.6f, Intensity)));
            float lapStep = seconds / laps;
            float wob = R() * 6.28f, wob2 = R() * 6.28f;
            for (int k = 0; k < laps; k++)
            {
                float t0 = k * lapStep;
                float reach = math.saturate((t0 + lapStep) / flight);
                float tail = math.saturate((seconds - t0) / (flight * .8f));
                float sway = (math.sin(wob + t0 * 9f) * .1f + math.sin(wob2 + t0 * 15.7f) * .05f) * spread;
                float heave = math.sin(wob2 + t0 * 7.3f) * .025f;
                for (int i = 0; i < segs; i++)
                {
                    float u0 = reach * i / segs, u1 = reach * (i + 1) / segs;
                    var a = ArcPoint(from, launch, fall, flight * u0) + side * (sway * len * u0) + new float3(0, heave * len * u0 * u0, 0);
                    var b = ArcPoint(from, launch, fall, flight * u1) + side * (sway * len * u1) + new float3(0, heave * len * u1 * u1, 0);
                    var mid = (a + b) * .5f;
                    var axis = (b - a) * 1.5f;
                    if (trim && i == segs - 1) mid -= (b - a) * .25f;   // the last segment ends where the stream does
                    float um = (u0 + u1) * .5f;
                    float width = (.014f + .06f * um + endW * 1.25f * math.pow(um, 1.6f)) * bulk * zs * (.55f + .45f * tail);
                    float breakUp = 1f - .55f * math.smoothstep(.65f, 1f, um);
                    emitDelay = t0;
                    Emit(mid, new float3(0, .07f * um, 0), width, width * .9f * um, lapStep * 2.6f, math.lerp(FlameHot, FlameCore, (1f - um) * .35f), FlameDeep,
                        .9f * breakUp, false, .45f, 0, .05f * um, Ribbon, axis);
                    if (rich && !far && lead && i >= 2 && (k & 1) == 0)
                        Emit(mid, new float3(0, .05f * um, 0), width * 1.35f, width * um, lapStep * 3f, FlameHot, FlameDeep, .22f * breakUp, true, .7f, 0, .05f * um, Ribbon, axis);
                    if (um < .55f && (lead || (k & 1) == 0))
                        Emit(mid, float3.zero, width * .32f, 0, lapStep * 2.2f, FlameCore, FlameHot, .8f * (1f - um), true, 1.7f, 0, 0, Streak, axis);
                }
                // rolling fireballs: past the middle the fuel burns in billows that the air brakes hard; they swell and climb
                // off the stream (never far past its end: the forward drift shrinks to nothing toward the target)
                if ((k & (lead ? 1 : 3)) == 0)   // every other lap for the lead jet, every fourth for the squad's other wands
                {
                    float u = .45f + R() * .5f;
                    emitDelay = t0 + flight * u;
                    var p0 = ArcPoint(from, launch, fall, flight * u) + side * (sway * len * u);
                    var v0 = dir * (speed * .6f * (1f - u)) + side * (R() - .5f) * speed * spread * .12f + new float3(Wind.x * .05f, .12f + R() * .1f, Wind.z * .05f);
                    float s = (.05f + endW * .9f * u) * bulk * zs * (.9f + R() * .45f);
                    if (trim)
                    {
                        // the drag brakes the billow within about v / 4 of where it starts: keep it and its swell inside the stream
                        float fwd = speed * .6f * (1f - u), room = math.max(0f, len * (1f - u) - s * 1.4f) * 4f;
                        if (fwd > room) v0 -= dir * (fwd - room);
                    }
                    if (rich) EmitFlipbookBody(p0, v0, s, s * 1.8f, .42f + R() * .22f, FlameHot, FlameDeep, .78f, .4f, 4f, .3f);
                    EmitFlipbook(p0, v0, s * .72f, s * 1.3f, .3f + R() * .15f, FlameCore, FlameHot, .85f, 1f, 4f, .3f);
                }
            }
            // the nozzle: a pilot flame and the flash
            for (int k = 0; k < 4; k++)
            {
                emitDelay = (seconds + .5f) * k / 4f;
                EmitFlipbook(from + new float3(0, .004f, 0), dir * .04f + new float3(0, .03f, 0), .02f * zs, 0, .3f, FlameCore, FlameHot, .9f, .6f, .5f, .02f);
            }
            emitDelay = 0;
            Emit(from, dir * .2f, .045f * zs, .035f, .12f, FlameCore, FlameHot, .65f, true, 2.2f, 1f, 0);
            Distortion(math.lerp(from, to, .55f) + new float3(0, .08f, 0), len * .45f, seconds + .3f, .3f);
            if (!lead) return;

            var foot = new float3(to.x, groundTo, to.z);
            FlameSpot(foot, (.08f + endW * .6f) * bulk * zs, seconds + flight + 1.4f);
            FlashLight(foot, .55f, .5f, .1f, seconds + flight, 1.2f, FireColor);   // a heat light that holds through the volley
            int pulses = Mathf.Max(3, (int)(7 * Intensity));
            for (int k = 0; k < pulses; k++)
            {
                float t0 = seconds * k / pulses;
                // where it lands: flame licking up the target and spreading sideways along the ground
                emitDelay = t0 + flight * .95f;
                {
                    var at = foot + side * (R() - .5f) * endW * 1.7f + dir * (R() - .55f - endBias) * endW * .5f;
                    at.y = GroundOr(at);   // fixall: rooted on the slope where it lands, not at the target's height
                    var lean = new float3(Wind.x * .04f, .16f + R() * .12f, Wind.z * .04f) + side * (R() - .5f) * .12f;
                    FlameVolume(at, (.06f + R() * .05f + endW * .5f) * bulk * zs, 1f, lean, .4f + R() * .25f, near);
                }
                // simulated fireballs rolling up off the landing and turning to smoke (Medium and higher effects)
                if (rich && !PerfFlags.OffExplosionFx && (k % 2) == 0)
                {
                    emitDelay = t0 + flight * .92f;
                    var at = to + side * (R() - .5f) * endW * 1.4f + dir * (R() - .6f - endBias) * endW * .5f + new float3(0, .02f, 0);
                    var v = new float3(Wind.x * .05f, .2f + R() * .15f, Wind.z * .05f) + side * (R() - .5f) * .2f + dir * (trim ? 0f : .04f);
                    float bs = (.1f + endW * .8f) * bulk * zs * (.8f + R() * .4f);
                    // fixall (a straight bottom edge on slopes): the billow's height fade is a level plane, so it sits under the
                    // lowest ground the billow covers (not the target's foot, which cut it level across the downhill side), and the
                    // billow rises clear of the highest (the uphill ground cut its foot in a straight line)
                    SlopeUnder(at, bs * .6f, out float gLo, out float gHi);
                    at.y = math.max(at.y, gHi + bs * .15f);
                    EmitBlast(at, v, bs, (.16f + endW) * bulk * zs, .6f + R() * .35f, new float3(.09f, .075f, .06f), new float3(.3f, .28f, .26f),
                        .9f, 2.2f, 1.2f, .12f, 3f + R() * 4f, false, .5f, math.min(groundTo, gLo) - .02f);
                }
                // dark, oily smoke boiling off the end of the stream and drifting downwind
                if (k % 2 == 1)
                {
                    emitDelay = t0 + flight + R() * .2f;
                    var p = to + dir * (R() - .5f - endBias) * .2f + side * (R() - .5f) * endW + new float3(0, .12f + R() * .06f, 0);
                    FlameSoot(p, (.07f + endW * .5f) * zs, .42f, groundTo);
                }
                // sparks thrown off the stream
                emitDelay = t0 + flight * (.3f + R() * .5f);
                if (R() < .5f)
                {
                    var sp = from + dir * len * (.3f + R() * .6f) + new float3(0, .05f, 0);
                    Emit(sp, dir * .3f + new float3((R() - .5f) * .3f, .1f + R() * .3f, (R() - .5f) * .3f), .005f, 0, .5f + R() * .4f,
                        new float3(1f, .75f, .3f), new float3(.9f, .3f, .06f), 1f, true, 2.4f, .5f, -1.2f, Streak, default, true);
                }
                // burning drips falling out of the stream and catching where they land
                if (near && R() < .4f)
                {
                    float u = .35f + R() * .5f, tu = flight * u;
                    var dp = ArcPoint(from, launch, fall, tu);
                    float floor = GroundOr(dp), h = math.max(.01f, dp.y - floor), tf = math.sqrt(2f * h / 3.2f);
                    emitDelay = t0 + tu;
                    Emit(dp, dir * .25f + new float3(0, -.05f, 0), .006f, 0, tf, new float3(1f, .8f, .4f), new float3(1f, .45f, .1f), .95f, true, 2.2f, .2f, -3.2f, Streak, default, true);
                    emitDelay = t0 + tu + tf;
                    var lp = new float3(dp.x + dir.x * .25f * tf, floor, dp.z + dir.z * .25f * tf);
                    FlameVolume(lp, .022f + R() * .012f, .6f, new float3(Wind.x * .03f, .05f, Wind.z * .03f), .5f + R() * .5f, false);
                }
            }
            // the impact: fuel splattering off the target in burning droplets that arc out sideways and fall
            emitDelay = flight;
            for (int s = 0; s < (near ? 6 : 2); s++)
            {
                var v = dir * (trim ? R() * .1f - .05f : .1f + R() * .25f) + side * (R() - .5f) * 1f + new float3(0, .35f + R() * .45f, 0);
                Emit(to + new float3(0, .04f, 0), v, .007f, 0, .45f + R() * .3f, new float3(1f, .78f, .35f), new float3(.95f, .32f, .06f), 1f, true, 2.2f, .6f, -2.6f, Streak, default, true);
            }
            // burning splashes: fuel that lands keeps burning on the ground and the target for 2-3 s
            int splashes = 2 + (int)(2 * Intensity);
            for (int s = 0; s < splashes; s++)
            {
                var at = to + side * (R() - .5f) * endW * 2.2f + dir * (R() - .5f) * endW * .6f;
                if (s > 0) at.y = GroundOr(at);   // the first one burns on the target itself
                float start = flight + R() * seconds * .8f;
                for (int q = 0; q < 3; q++)
                {
                    emitDelay = start + q * (.6f + R() * .25f);
                    float fade = 1f - q * .22f;
                    FlameVolume(at + new float3((R() - .5f) * .03f, 0, (R() - .5f) * .03f), (.03f + R() * .024f) * fade * zs, .7f * fade,
                        new float3(Wind.x * .03f, .06f, Wind.z * .03f), .6f + R() * .25f, false);
                }
                if (near && R() < .5f)
                {
                    emitDelay = start + 1.2f + R() * .6f;
                    FlameSoot(at + new float3(0, .08f, 0), .04f, .22f, at.y);
                }
            }
            emitDelay = 0;
            if (R() < .35f) Scorch(foot, .12f + len * spread * .25f);   // bounded: the decal ring is shared with craters
        }

        /// <summary>The lowest and highest ground within r of p (its centre and four points round it).</summary>
        void SlopeUnder(float3 p, float r, out float lo, out float hi)
        {
            lo = hi = GroundOr(p);
            if (GroundAt == null) return;
            for (int k = 0; k < 4; k++)
            {
                float g = GroundAt(p.x + (k == 0 ? r : k == 1 ? -r : 0f), p.z + (k == 2 ? r : k == 3 ? -r : 0f));
                lo = math.min(lo, g); hi = math.max(hi, g);
            }
        }

        /// <summary>A patch of ground catching fire: a burst of flame and a scorch mark (the burning itself is <see cref="BurningGround"/>).</summary>
        public void Ignite(float3 p, float radius)
        {
            if (!FlameLook) { IgniteLegacy(p, radius); return; }
            if (!PerfFlags.OffNapalm2 && BodiesOn) { Ignite2(p, radius); return; }   // fb/buildingfire rework: the napalm pool (FlameGround.cs)
            float y = GroundOr(p);
            var at = new float3(p.x, y, p.z);
            Scorch(at, radius * .9f);
            FlameSpot(at, radius * .8f, .8f);
            for (int k = 0; k < 4; k++)
            {
                var o = new float3(R() - .5f, 0, R() - .5f) * radius;
                FlameVolume(at + o, radius * (.22f + R() * .12f), 1f, new float3(Wind.x * .04f, .25f + R() * .15f, Wind.z * .04f), .35f + R() * .2f, true);
            }
            if (Intensity >= .7f && !PerfFlags.OffExplosionFx)
                EmitBlast(at + new float3(0, .02f, 0), new float3(0, .2f, 0), radius * .7f, radius * .6f, .55f, new float3(.09f, .075f, .06f), new float3(.3f, .28f, .26f),
                    .85f, 2f, 1.2f, .1f, 3f + R() * 3f, false, .5f, y - .02f);
        }

        /// <summary>
        /// Ground that is still burning (call a few times a second per burning patch): low, layered flame volumes over the
        /// patch, embers, smoke off their tips and the heat glow. <paramref name="strength"/> 0..1 fades it out as the fire dies.
        /// </summary>
        public void BurningGround(float3 p, float radius, float strength)
        {
            if (!FlameLook) { BurningGroundLegacy(p, radius, strength); return; }
            if (!PerfFlags.OffNapalm2 && BodiesOn)
            {
                // fb/buildingfire rework: a lasting pool fire (FlameGround.cs PoolFire: low flamelets, a downwind sheet, black columns, then a smoulder)
                FeedPool(p, radius, strength);
                if (R() < .25f * strength)
                {
                    var ev = new float3(R() - .5f, 1f + R(), R() - .5f) * .25f;
                    Emit(p + new float3((R() - .5f) * radius, .04f, (R() - .5f) * radius), ev, .004f, 0, 1f + R(), new float3(1f, .6f, .2f), new float3(.8f, .2f, .05f), 1f, true, 2f, .3f, .2f, Streak, default, true);
                }
                return;
            }
            float y = GroundOr(p);
            FlameSpot(new float3(p.x, y, p.z), radius * (.3f + .25f * strength), .3f);
            bool detail = FireDetail();
            int n = detail ? Mathf.Max(1, (int)((1.5f + radius * 3f) * strength * Intensity)) : 1;
            bool close = ViewDistance < 30f;
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f, r = radius * math.sqrt(R());
                var at = new float3(p.x + math.cos(a) * r, y, p.z + math.sin(a) * r);
                at.y = GroundAt != null ? GroundAt(at.x, at.z) : y;
                float s = (.05f + R() * .05f) * (.6f + .4f * strength);
                FlameVolume(at, s, strength, new float3(Wind.x * .04f, .1f + R() * .08f, Wind.z * .04f), .34f + R() * .26f, close);
            }
            if (strength > .5f && R() < .06f) Distortion(new float3(p.x, y + .2f, p.z), radius * 1.2f, .5f, .25f * strength);
            if (R() < .3f * strength)
                FlameSoot(new float3(p.x + (R() - .5f) * radius, y + .1f, p.z + (R() - .5f) * radius), radius * .3f, .24f, y);
        }

        /// <summary>One hex of burning forest for one tick (dispatch: the layered look, or the old one with -perf-off flames).</summary>
        int ForestFlames(float3 p, float level, bool close, bool front = false) => FlameLook ? ForestFlamesLayered(p, level, close, front) : ForestFlamesLegacy(p, level, close);

        /// <summary>The wildfire's flame budget per tick: the layered volumes cost about twice the old tongues each.</summary>
        int ForestFlameBudget => FlameLook ? 190 : FireFlameBudget;

        int ForestFlamesLayered(float3 p, float level, bool close, bool front = false)
        {
            int spent = 0;
            int trees = TreesNear != null ? TreesNear(p.x, p.z, .8f, treeBuf) : 0;
            if (trees > 0)
            {
                int lit = math.min(trees, 1 + (int)(level * 2f * math.max(.5f, Intensity)));
                for (int k = 0; k < lit; k++)
                {
                    var t = treeBuf[(int)(R() * trees) % trees];
                    float h = math.clamp(t.z, .15f, 1.6f), cr = math.clamp(t.w, .04f, .5f);
                    float gy = GroundAt != null ? GroundAt(t.x, t.y) : p.y;
                    var lean = new float3(Wind.x * (.05f + R() * .06f), .14f + R() * .14f, Wind.z * (.05f + R() * .06f));
                    float body = .55f + .45f * level;
                    // the crown fire: a layered volume in the canopy, its tips licking up past it
                    float a = R() * 6.283f, rr = cr * .55f * math.sqrt(R());
                    var at = new float3(t.x + math.cos(a) * rr, gy + h * (.2f + R() * .25f), t.y + math.sin(a) * rr);
                    // fixall: on the front a strong blaze runs up the whole crown and licks above it
                    float s = h * (.24f + R() * .14f) * body * (front && level > .5f ? 1.35f : 1f);
                    spent += FlameVolume(at, s, level, lean, .6f + R() * .45f, close);
                    // and smoke rolling off it
                    if (close && level > .5f && R() < .2f)
                    {
                        FlameSoot(at + new float3(0, s * 1.4f, 0), s * .6f, .34f * (1f - .6f * FireFar), gy);
                        spent++;
                    }
                    // the foot of the tree: the trunk and the litter round it burning
                    if (R() < .6f)
                    {
                        float a2 = R() * 6.283f, r2 = cr * (.2f + R() * .5f);
                        var f = new float3(t.x + math.cos(a2) * r2, gy, t.y + math.sin(a2) * r2);
                        spent += FlameVolume(f, h * (.14f + R() * .1f) * body, level * .8f, lean * .8f, .45f + R() * .35f, close);
                    }
                }
            }
            int tongues = trees > 0 ? (R() < level ? 1 : 0) : 1 + (int)(level * 2f * Intensity);
            for (int k = 0; k < tongues; k++)
            {
                float a = R() * 6.283f, r = .78f * math.sqrt(R());
                var at = new float3(p.x + math.cos(a) * r, 0, p.z + math.sin(a) * r);
                at.y = GroundAt != null ? GroundAt(at.x, at.z) : p.y;
                float s = (.08f + R() * R() * .15f) * (.55f + .45f * level);
                var lean = new float3(Wind.x * (.05f + R() * .06f), .16f + R() * .16f, Wind.z * (.05f + R() * .06f));
                spent += FlameVolume(at, s, level, lean, .35f + R() * .4f, close);
            }
            if (close)
            {
                int sparks = R() < level ? 2 : 1;
                for (int k = 0; k < sparks; k++)
                {
                    if (R() > .75f * level) continue;
                    var v = new float3(Wind.x * .35f + (R() - .5f) * .3f, .5f + R() * .7f, Wind.z * .35f + (R() - .5f) * .3f);
                    Emit(p + new float3((R() - .5f) * 1.2f, .2f + R() * .35f, (R() - .5f) * 1.2f), v, .005f + R() * .003f, 0, 1.2f + R() * 1.6f,
                        new float3(1f, .72f, .28f), new float3(.9f, .25f, .05f), 1f, true, 2.5f, .5f, .15f, Streak, default, true);
                    spent++;
                }
                if (level > .65f && R() < .12f) Distortion(p + new float3(0, .4f, 0), .7f, .6f, .35f * level);
            }
            return spent;
        }

        /// <summary>The flame look's shader switch (Billboard.shader _SE_FlameLook), once a frame from Draw.</summary>
        static void SetFlameLook() => Shader.SetGlobalFloat(FlameLookId, FlameLook ? 1f : 0f);
    }
}
