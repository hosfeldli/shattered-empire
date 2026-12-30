using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/buildingfire rework (2026-12-29; the research report's flamethrower-landing and napalm rows; the user dislikes
    /// coloured ground washes): the fires a flamethrower leaves where its fuel lands, and burning napalm, as lasting flame
    /// elements (PutFlame, EffectsRenderer.FireAnatomy.cs) instead of short particle flames, teardrop shells and an orange glow
    /// on the ground:
    ///   * a landing (<see cref="AddLanding"/>, from FlamerJet2): a short fire on the splash line, a low curtain of flame .3-.8 long across the
    ///     jet (as wide as the cone's fan where it lands, so the fire matches what it burns) and 2-4 narrow tongues round it,
    ///     each living 2-6 s; the next volley at the same target renews it; a char decal where it first lands;
    ///   * a napalm pool (<see cref="FeedPool"/>, from BurningGround: a turret's napalm, the Flame Squad's burning ground):
    ///     wide, short and very sooty: a broken ring of low flame round its edge (longest and tallest downwind) and 1-3 narrow
    ///     tongues inside, one or two black columns; when it goes out it smoulders for 25 s.
    /// Their only light is the fire light map's (FlameSpot). At most <see cref="MaxGroundFires"/> at once, ticked ten times a
    /// second; nothing allocates. Keys: 0x5C000000 and 32 per fire (a landing: its line 0-2, its small flames 4-7; a pool: tongues 0-4, its ring of edge flames 5-19, three apiece, then the smoulder 24-26). -perf-off flamejet2 / napalm2: as before.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        struct GroundFire
        {
            public int Key, Volleys;
            public bool Pool;
            public float3 P, Dir;
            public float Len, Radius, Strength, Start, Until, Fed;
        }

        const int MaxGroundFires = 48;
        readonly GroundFire[] groundFires = new GroundFire[MaxGroundFires];
        int groundFireCount, groundFireSerial;
        float groundFireTick;

        int GroundFireSlot()
        {
            if (groundFireCount < MaxGroundFires) return groundFireCount++;
            int old = 0;
            for (int i = 1; i < groundFireCount; i++) if (groundFires[i].Fed < groundFires[old].Fed) old = i;
            return old;
        }

        int NewGroundFireKey() => 0x5C000000 ^ ((++groundFireSerial & 0x7FFFF) << 5);

        /// <summary>A jet's fuel landing at foot (map, on the ground), the jet's horizontal direction dir, the fan's length across it;
        /// it burns for hold more seconds. True when it is a new fire (not one renewed by the next volley).</summary>
        bool AddLanding(float3 foot, float3 dir, float len, float hold)
        {
            float merge = math.max(len * .6f, .12f);
            for (int i = 0; i < groundFireCount; i++)
            {
                ref var g = ref groundFires[i];
                if (g.Pool) continue;
                float dx = g.P.x - foot.x, dz = g.P.z - foot.z;
                if (dx * dx + dz * dz > merge * merge) continue;
                g.Until = math.max(g.Until, markClock + hold);
                g.Fed = markClock; g.Volleys++;
                g.P = math.lerp(g.P, foot, .3f);
                g.Dir = math.normalizesafe(math.lerp(g.Dir, dir, .3f), dir);
                g.Len = math.max(g.Len * .9f, len);
                return false;
            }
            int s = GroundFireSlot();
            groundFires[s] = new GroundFire { Key = NewGroundFireKey(), P = foot, Dir = dir, Len = len, Start = markClock, Until = markClock + hold, Fed = markClock, Volleys = 1 };
            return true;
        }

        /// <summary>Burning napalm at p (a burning hex's patch, radius) this tick, strength 0..1 as it dies down.</summary>
        void FeedPool(float3 p, float radius, float strength)
        {
            for (int i = 0; i < groundFireCount; i++)
            {
                ref var g = ref groundFires[i];
                if (!g.Pool) continue;
                float dx = g.P.x - p.x, dz = g.P.z - p.z;
                if (dx * dx + dz * dz > radius * radius * .25f) continue;
                g.Fed = markClock; g.Strength = strength; g.Radius = radius;
                return;
            }
            int s = GroundFireSlot();
            groundFires[s] = new GroundFire { Key = NewGroundFireKey(), Pool = true, P = p, Radius = radius, Strength = strength, Start = markClock, Fed = markClock, Dir = new float3(1, 0, 0) };
        }

        /// <summary>Ten times a second: every landing and pool keeps its flames (from EffectsRenderer's update).</summary>
        void TickFlameGround(float dt)
        {
            if (groundFireCount == 0) return;
            groundFireTick += dt;
            if (groundFireTick < .1f) return;
            groundFireTick = 0f;
            bool bodies = BodiesOn;
            for (int i = 0; i < groundFireCount; i++)
            {
                ref var g = ref groundFires[i];
                bool done = g.Pool ? PoolFire(g, bodies) : LandingFire(g, bodies);
                if (!done) continue;
                groundFires[i] = groundFires[--groundFireCount];
                i--;
            }
        }

        /// <summary>One landing's flames this tick; true when it has burned out.</summary>
        bool LandingFire(in GroundFire g, bool bodies)
        {
            float age = markClock - g.Start, left = g.Until - markClock;
            if (left < 0f || !bodies) return left < 0f;
            float k = math.saturate(left / 1.5f) * math.smoothstep(0f, .3f, age);
            int lod = FireLod(g.P);
            var side = new float3(g.Dir.z, 0, -g.Dir.x);
            var up = new float3(0, 1, 0);
            float len = math.clamp(g.Len, .3f, .8f);
            var root = g.P; root.y = GroundOr(root) - .012f;
            // the splash line: a low curtain of flame across the jet, leaning on the way the fuel was going, its top ragged (a
            // row of round flames read as a stack of eggs from above, one long body as a sausage)
            FlameLine(g.Key, root, g.Dir, len, (.08f + .05f * Hash01(g.Key, 1)) * (.6f + .4f * k) * (.9f + .2f * Surge(g.Key, 2)), .85f * k, lod);
            // 2-4 narrow tongues round it, each burning 2-6 s (again while volleys keep landing)
            int subs = lod == 0 ? 4 : lod == 1 ? 2 : 0;
            for (int j = 0; j < subs; j++)
            {
                float life = 2f + 4f * Hash01(g.Key, 10 + j), cyc = (age + Hash01(g.Key, 20 + j) * 3f) % (life + 1.2f);
                float env = math.smoothstep(0f, .3f, cyc) * (1f - math.smoothstep(life - 1f, life, cyc)) * k;
                if (env <= .02f) continue;
                var at = g.P + side * ((Hash01(g.Key, 30 + j) - .5f) * len * 1.1f) + g.Dir * ((Hash01(g.Key, 40 + j) - .35f) * .14f);
                at.y = GroundOr(at) - .01f;
                PutFlame(g.Key + 4 + j, ElFlamelet, BodySeat, at, up, .025f + .02f * Hash01(g.Key, 50 + j), (.08f + .08f * Hash01(g.Key, 60 + j)) * (.7f + .3f * env), env);
            }
            FlameSpot(root, .12f + len * .2f, .3f);
            return false;
        }

        /// <summary>A line of flame on the ground (keys key..key+2), len long, facing (and leaning toward) dir: a sheet in 1-3
        /// segments of their own height (FireAnatomy PutFlame), one tongue far off.</summary>
        void FlameLine(int key, float3 mid, float3 dir, float len, float h, float level, int lod)
        {
            mid.y = GroundOr(mid) - .012f;
            PutFlame(key, lod == 2 ? ElTongue : ElSheet, BodySeat, mid, dir, lod == 2 ? len * .4f : len, h * (lod == 2 ? 1.3f : 1f), level);
        }

        /// <summary>One napalm pool's flames this tick; true when its smoulder is over.</summary>
        bool PoolFire(in GroundFire g, bool bodies)
        {
            float since = markClock - g.Fed;
            if (since > 25.6f) return true;
            if (!bodies) return false;
            int lod = FireLod(g.P);
            var up = new float3(0, 1, 0);
            float rad = math.clamp(g.Radius, .2f, .7f);
            if (since < .6f)
            {
                float k = math.saturate(.35f + .65f * g.Strength);
                var wind = new float3(Wind.x, 0, Wind.z);
                var wd = math.lengthsq(wind) > .0025f ? math.normalize(wind) : new float3(math.cos(Hash01(g.Key, 150) * 6.283f), 0, math.sin(Hash01(g.Key, 150) * 6.283f));
                // a broken ring of low flame round its edge (a big fire's luminous wall round its base), leaning in over the pool, the
                // downwind side the longest and tallest, bare gaps between; a few narrow tongues inside; one tongue far off
                float wa = math.atan2(wd.z, wd.x);
                int ring = lod == 0 ? 5 : lod == 1 ? 3 : 0;   // (rework7: four read as a few stray flames, not a pool)
                for (int j = 0; j < ring; j++)
                {
                    float a = wa + j * (6.283f / ring) + (Hash01(g.Key, 100 + j) - .5f) * (j == 0 ? .3f : 1f);
                    var outw = new float3(math.cos(a), 0, math.sin(a));
                    var at = g.P + outw * rad * (.62f + .12f * Hash01(g.Key, 104 + j));
                    float len = rad * (j == 0 ? 1.1f : .55f + .3f * Hash01(g.Key, 108 + j));
                    // (rework9 review: the pool's flames stood 4-5 times a man's height, tall tongues rather than a low pool; burning
                    // fuel on the ground flames 1-3 m high, a man is drawn ~.05 tall)
                    float h = (j == 0 ? .085f + .05f * k : .05f + .04f * Hash01(g.Key, 112 + j) * k) * (.85f + .3f * Surge(g.Key, 116 + j));
                    FlameLine(g.Key + 5 + j * 3, at, -outw, j == 0 ? len : math.min(len, .44f), h, k * (j == 0 ? 1f : .8f + .2f * Hash01(g.Key, 120 + j)), lod);
                }
                int nf = lod == 0 ? 5 : lod == 1 ? 3 : 1;
                for (int j = 0; j < nf; j++)
                {
                    float rr = lod == 2 ? 0f : rad * (.12f + .42f * Hash01(g.Key, 124 + j)), a = Hash01(g.Key, 128 + j) * 6.283f;
                    var at = new float3(g.P.x + math.cos(a) * rr, 0, g.P.z + math.sin(a) * rr);
                    at.y = GroundOr(at) - .01f;
                    float w = (lod == 2 ? math.clamp(rad * .6f, .1f, .25f) : .04f + .03f * Hash01(g.Key, 132 + j));
                    float h = (.055f + .05f * Uneven(g.Key, 136 + j)) * (.6f + .4f * k) * (.8f + .35f * Surge(g.Key, 140 + j)) * (lod == 2 ? 1.3f : 1f);
                    PutFlame(g.Key + j, ElFlamelet, BodySeat, at, up, w, h, k * (.8f + .2f * Surge(g.Key, 144 + j)));
                }
                // one or two black columns
                int cols = Hash01(g.Key, 170) < .5f ? 1 : 2;
                for (int c = 0; c < cols; c++)
                {
                    if (R() > .3f) continue;
                    float a = Hash01(g.Key, 180 + c) * 6.283f;
                    var at = g.P + new float3(math.cos(a), 0, math.sin(a)) * rad * .35f;
                    at.y = GroundOr(at) + .1f;
                    float gg = .05f + R() * .03f;
                    FireSmoke6(at, Wind * .12f + new float3((R() - .5f) * .03f, .22f + R() * .08f, (R() - .5f) * .03f), .05f + rad * .06f, .22f + rad * .25f, 5f + R() * 2f,
                        new float3(gg, gg * .95f, gg * .9f), new float3(.24f, .23f, .22f), .55f * k, .45f, .06f, .6f, at.y - .1f);
                }
                FlameSpot(g.P, rad * .6f, .3f);
                return false;
            }
            // out: two or three dull smouldering flames and a grey thread for 25 s
            float s = 1f - since / 25.6f;
            for (int j = 0; j < 3; j++)
            {
                float a = Hash01(g.Key, 200 + j) * 6.283f, d = rad * (.15f + .45f * Hash01(g.Key, 210 + j));
                var at = new float3(g.P.x + math.cos(a) * d, 0, g.P.z + math.sin(a) * d);
                at.y = GroundOr(at) + .004f;
                KeepFlame(g.Key + 24 + j, BodySmoulder, at, .035f + .02f * Hash01(g.Key, 220 + j), .04f + .04f * s, math.saturate(.18f + .32f * s * (.6f + .4f * Surge(g.Key, 230 + j))));
            }
            if (R() < .08f * s) FireSmoke6(g.P + new float3(0, .04f, 0), Wind * .08f + new float3(0, .1f, 0), .025f, .1f, 3f, new float3(.32f), new float3(.5f), .2f * s, .45f, .04f, 0f, g.P.y);
            return false;
        }
    }
}
