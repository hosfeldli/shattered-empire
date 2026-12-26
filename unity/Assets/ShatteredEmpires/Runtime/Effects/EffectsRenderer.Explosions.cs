using System;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>What went off, for listeners of <see cref="EffectsRenderer.Detonated"/>.</summary>
    public enum BlastKind : byte { Small, Shell, Mortar, Artillery, Bomb, Missile, TankRound, ArmourHit, Vehicle, CookOff, Building, Flak, Strategic }

    /// <summary>
    /// One blast as drawn (explosions lane, 2026-12-22): where, how big and what kind. Radius is the drawn fireball's radius
    /// in map units (a mortar ~.15, a howitzer ~.21, a bomb ~.31, a strategic warhead several units); Strength is the
    /// blast's weight relative to a howitzer shell (1).
    /// </summary>
    public struct BlastInfo
    {
        public float3 Point;
        public float Radius, Strength;
        public BlastKind Kind;
        public bool Water, Air;
    }

    /// <summary>
    /// Explosions lane (2026-12-22, user: "improve the explosion visuals"; plan area 4: flames were flat or static, a still
    /// frame of a blast should look like a photograph). Every blast in the game goes through <see cref="Detonate"/>, sized
    /// by calibre (<see cref="Calibre"/>): a white-hot flash and a pooled light pulse; one to three simulated fireball
    /// sprites (Billboard kind 5: a Mantaflow ground burst baked to an 8 x 8 flipbook, tools/blender/build_explosion_flipbook.py)
    /// that bloom, turn over and rise as their fire cools to deep red inside six-way sun-lit smoke; on soil a crown of dirt
    /// jets, a dark plume of thrown earth and clods on ballistic arcs that land and bounce; on water a white column and
    /// spray; a base surge of dust rolling out along the ground, a flat shock ring and (big blasts) the ground wave and
    /// heat shimmer; lingering smoke sprites lit by the sun that drift with the shared wind and grow darker and thicker
    /// with the blast's size; scorch in the battle-damage mask (decals for the big ones); a camera shake by size and
    /// distance. Level of detail by distance and zoom, a cap on new lights per frame, and the shared particle rings
    /// (when they near full, lingering smoke is trimmed first) keep a heavy barrage inside the budget.
    /// PerfFlags.OffExplosionFx (-perf-off explosions) restores the old procedural blasts.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>
        /// Raised for every blast this renderer draws (shells, bombs, missiles, tank rounds, vehicles and cook-offs,
        /// collapsing buildings, flak, strategic warheads), after the effect is emitted. For other systems that react to
        /// blasts (the Mire's craters and thrown bodies, wildlife). Called on the main thread; do not emit back into it
        /// re-entrantly from a handler that itself detonates.
        /// </summary>
        public event Action<BlastInfo> Detonated;

        /// <summary>How a calibre looks. D: fireball diameter (map units); Fire: how much of it burns; Dirt: earth thrown
        /// up on soil; Smoke: lingering smoke; Dark: how black that smoke is; Debris: chunks thrown.</summary>
        public struct Calibre
        {
            public float D, Fire, Dirt, Smoke, Dark, Debris;
            public BlastKind Kind;
            public Calibre(float d, float fire, float dirt, float smoke, float dark, float debris, BlastKind kind)
            { D = d; Fire = fire; Dirt = dirt; Smoke = smoke; Dark = dark; Debris = debris; Kind = kind; }
            /// <summary>The blast's weight relative to a howitzer shell.</summary>
            public float K => D / .42f;
        }

        /// <summary>The calibre of a weapon's blast (server weapon keys) and its blast radius (the impact event's r; 0 = none).</summary>
        public static Calibre CalibreOf(string weapon, float radius)
        {
            Calibre c;
            switch (weapon)
            {
                // units-and-effects 2026-12-23 (HE pass): high explosive does not burn. Fire is now only the flash and light
                // pulse (and a bomb's brief core); the blast reads as earth, dust and smoke thrown low and wide
                case "mortar": c = new Calibre(.30f, .12f, 1.1f, .85f, .22f, 1f, BlastKind.Mortar); break;
                case "howitzer": c = new Calibre(.42f, .15f, 1.3f, 1f, .3f, 1.3f, BlastKind.Artillery); break;
                case "bombs": c = new Calibre(.62f, .4f, 1.5f, 1.4f, .45f, 1.8f, BlastKind.Bomb); break;
                case "himars": c = new Calibre(.50f, .2f, 1.1f, 1.1f, .5f, 1.2f, BlastKind.Missile); break;
                case "missile": case "warhead": case "aam": c = new Calibre(.46f, .2f, .9f, 1.05f, .55f, 1.1f, BlastKind.Missile); break;
                case "rockets": case "drone_strike": case "drone_charge": c = new Calibre(.24f, .15f, .75f, .6f, .45f, .7f, BlastKind.Shell); break;
                case "cannon":
                    c = radius > 0 ? new Calibre(.30f, .12f, .85f, .7f, .35f, .9f, BlastKind.TankRound) : new Calibre(.17f, .1f, .55f, .45f, .35f, .6f, BlastKind.ArmourHit);
                    break;
                case "atgun": case "fortgun": case "railgun": c = new Calibre(.17f, .1f, .55f, .45f, .35f, .6f, BlastKind.ArmourHit); break;
                default: c = new Calibre(math.clamp(.2f + radius * .24f, .2f, .5f), .12f, 1.1f, .9f, .3f, 1f, BlastKind.Shell); break;
            }
            // a bigger blast radius (upgrades) draws a little bigger
            if (radius > .7f) c.D *= math.clamp(radius / .92f, .9f, 1.25f);
            return c;
        }

        /// <summary>The calibre of a blast given in the old scale (about 1.3 for a shell, .85 a tank round, .24 a squad rocket).</summary>
        public static Calibre CalibreOfScale(float scale)
        {
            float s = math.max(.15f, scale);
            return new Calibre(math.clamp(.325f * s, .1f, .8f), .12f, 1.1f, .9f, .3f, 1f, s >= 1.1f ? BlastKind.Artillery : s >= .6f ? BlastKind.Shell : BlastKind.Small);
        }

        /// <summary>
        /// A strategic warhead's fireball (size: the cloud scale, 1 for the 7.5-unit blast): a cluster of simulated fireball
        /// sprites tens of times a shell's, burning white-yellow and rolling up into the rising stem the mushroom cloud
        /// (EffectsRenderer.Mushroom) takes over, a long, wide light pulse, and the event for listeners.
        /// </summary>
        void StrategicFireball(float3 p, float size)
        {
            float floor = GroundOr(p);
            for (int i = 0; i < 7; i++)
            {
                float a = i * 2.39996f, r = i == 0 ? 0f : .55f * size * math.sqrt(i / 6f);
                var o = new float3(math.cos(a) * r, 0, math.sin(a) * r);
                EmitBlast(new float3(p.x, floor, p.z) + o, new float3(0, .25f * size, 0), (i == 0 ? 13f : 8f + R() * 2f) * size, 1f * size, 6f + R() * 2.5f,
                    new float3(.2f, .17f, .14f), new float3(.42f, .38f, .34f), 1f, 2.2f, .5f, .04f, -.9f, true, .05f, floor - .3f * size);
            }
            FlashLight(p, 14f * size, 10f * size, 1.4f * size, 2f, 2.4f, LinearColor(new Color(1f, .86f, .66f)));
            Detonated?.Invoke(new BlastInfo { Point = p, Radius = 3f * size, Strength = 25f * size, Kind = BlastKind.Strategic });
        }

        /// <summary>A shell, bomb or missile striking the ground at map point p (the server's 'impact' event), drawn by calibre.</summary>
        public void Shell(float3 p, string weapon, float radius, int biome)
        {
            if (PerfFlags.OffExplosionFx) { Impact(p, Mathf.Max(0.6f, radius > 0 ? radius * 1.4f : 0.7f), biome); return; }
            Detonate(p, CalibreOf(weapon, radius), biome);
        }

        // ------------------------------------------------------------------ the blast atlas
        static readonly int BlastAtlasId = Shader.PropertyToID("_SE_BlastAtlas"), BlastHeatId = Shader.PropertyToID("_SE_BlastHeat");
        static Texture2D blastAtlas, blastHeat;
        // the next blast sprite's frame (< 0: play through its life with that curve exponent; >= 0 hold), ground y, pivot, upright
        float blastFrame = -1f, blastGroundY = -1e6f, blastPivot = .5f;
        bool blastUpright;

        float4 BlastGround(float floorY) => new float4(floorY, blastFrame, blastGroundY, blastPivot + (blastUpright ? 2f : 0f));

        static void EnsureBlastAtlas()
        {
            if (blastAtlas != null) return;
            blastAtlas = Resources.Load<Texture2D>("Textures/ExplosionAtlas");
            blastHeat = Resources.Load<Texture2D>("Textures/ExplosionHeat");
            if (blastAtlas == null || blastHeat == null) BakeBlastFallback();
            Shader.SetGlobalTexture(BlastAtlasId, blastAtlas);
            Shader.SetGlobalTexture(BlastHeatId, blastHeat);
        }

        /// <summary>
        /// The fallback when the baked flipbooks are missing: a procedural ground burst in the same layout (8 x 8 frames played
        /// once; r/g/b lit from right, left and above, a coverage; the heat atlas grey), a noisy ball that blooms out of the
        /// ground, rises and thins, with its lighting from the density gradient. Coarser than the simulation, never missing.
        /// </summary>
        static void BakeBlastFallback()
        {
            const int F = 48, N = 8 * F;
            var px = new Color32[N * N];
            var hx = new Color32[N * N];
            for (int k = 0; k < 64; k++)
            {
                float u = k / 63f;
                float radius = .16f + .2f * math.sqrt(math.saturate(u * 4f)) + u * .12f;
                float cy = .1f + radius * .9f + u * .32f;   // rises as it grows
                int ox = (k % 8) * F, oy = (7 - k / 8) * F;   // row k / 8 from the top of the image
                for (int y = 0; y < F; y++)
                    for (int x = 0; x < F; x++)
                    {
                        float fx = (x + .5f) / F, fy = (y + .5f) / F;
                        float Density(float ax, float ay)
                        {
                            float dx = (ax - .5f) / radius, dy = (ay - cy) / (radius * .9f);
                            float n = noise.snoise(new float3(ax * 7f, ay * 7f - u * 3f, k * .05f)) * .5f + noise.snoise(new float3(ax * 15f, ay * 15f, k * .09f)) * .25f;
                            return math.saturate((1f - math.sqrt(dx * dx + dy * dy)) * 2.2f + n);
                        }
                        float dC = Density(fx, fy), dR = Density(fx + .03f, fy), dL = Density(fx - .03f, fy), dU = Density(fx, fy + .03f);
                        float cover = math.saturate(dC * 1.6f) * math.saturate(fy / .04f) * (1f - u * .45f);
                        float lr = math.saturate(.55f + (dC - dR) * 4f), ll = math.saturate(.55f + (dC - dL) * 4f), lt = math.saturate(.6f + (dC - dU) * 4f);
                        float core = math.saturate(1f - math.length(new float2((fx - .5f) / radius, (fy - cy) / radius)) * 1.4f) * dC;
                        float heat = math.saturate(core * 1.6f * math.saturate(1.2f - u * 1.6f));
                        int i = (oy + y) * N + ox + x;
                        px[i] = new Color32((byte)(lr * 255), (byte)(ll * 255), (byte)(lt * 255), (byte)(cover * 255));
                        byte h = (byte)(heat * 255); hx[i] = new Color32(h, h, h, 255);
                    }
            }
            blastAtlas = new Texture2D(N, N, TextureFormat.RGBA32, false, true) { name = "SE blast flipbook (fallback)", wrapMode = TextureWrapMode.Clamp };
            blastAtlas.SetPixels32(px); blastAtlas.Apply(false, true);
            blastHeat = new Texture2D(N, N, TextureFormat.RGBA32, false, true) { name = "SE blast heat (fallback)", wrapMode = TextureWrapMode.Clamp };
            blastHeat.SetPixels32(hx); blastHeat.Apply(false, true);
        }

        /// <summary>
        /// Emit a blast sprite. frame < 0 plays the fireball through its life (the curve exponent -frame); frame >= 0 holds
        /// that frame (a smoke billow, evolving slowly). upright: stands on its pivot (a fireball or plume on the ground);
        /// pivot: the frame's v at the particle's centre. groundY: the ground under it, for the soft fade (-1e6: none).
        /// </summary>
        void EmitBlast(float3 mapPos, float3 mapVel, float size, float grow, float life, float3 c0, float3 c1, float alpha, float heat,
            float drag, float rise, float frame, bool upright, float pivot, float groundY)
        {
            EnsureBlastAtlas();
            blastFrame = frame; blastUpright = upright; blastPivot = pivot; blastGroundY = groundY;
            Emit(mapPos, mapVel, size, grow, life, c0, c1, alpha, false, heat, drag, rise, BlastSprite);
            blastFrame = -1f; blastUpright = false; blastPivot = .5f; blastGroundY = -1e6f;
        }

        // ------------------------------------------------------------------ lights
        // at most this many new blast lights a frame (a barrage would otherwise strobe the effect lights every frame)
        const int BlastLightsPerFrame = 3;
        int blastLightsThisFrame;
        // the effect flashes (EffectsRenderer.Lights, MaxFlashes) are shared with muzzle flashes, rocket launches and the
        // Blight night waves (EffectsRenderer.BlightAtmo NightFlash): slow blast pulses may hold at most this many of them
        const int BlastLightsLive = 16;
        float blastRate, blastRateAt;

        static float3 LinearColor(Color c) { c = c.linear; return new float3(c.r, c.g, c.b); }

        /// <summary>A blast's light pulse: brighter, wider and slower to fade for a bigger blast; capped per frame and in all.</summary>
        void BlastLight(float3 p, float k, float fire)
        {
            if (blastLightsThisFrame >= BlastLightsPerFrame) return;
            int live = 0;
            for (int i = 0; i < flashCount; i++) if (flashDecay[i] < 22f) live++;
            if (live >= BlastLightsLive) return;
            blastLightsThisFrame++;
            float kk = math.min(k, 2.5f);
            // HE (fire low): a short, near-white pulse of a few frames; fuel and ammunition: a longer, warmer glow
            float hold = .45f + .55f * fire;
            FlashLight(p, (2.4f + kk * 3.2f) * (.55f + .45f * fire), .9f + kk * 1.7f, .1f + .12f * kk, (.14f + .1f * kk) * hold, (14f - kk * 3f) / hold,
                LinearColor(new Color(1f, .72f + .2f * (1 - fire), .4f + .38f * (1 - fire))));
        }

        /// <summary>Per frame: the blast light budget renews.</summary>
        void UpdateBlastLights() => blastLightsThisFrame = 0;

        // ------------------------------------------------------------------ the blast
        /// <summary>Soil colours by biome: (thrown earth, dust).</summary>
        static void SoilOf(int biome, out float3 earth, out float3 dust)
        {
            if (biome == 5) { earth = new float3(.52f, .42f, .28f); dust = new float3(.70f, .61f, .46f); }        // desert sand
            else if (biome >= 10) { earth = new float3(.62f, .63f, .65f); dust = new float3(.84f, .85f, .87f); }  // peaks: snow and rock
            else if (biome >= 9) { earth = new float3(.36f, .34f, .31f); dust = new float3(.55f, .53f, .50f); }   // mountain rock
            else { earth = new float3(.24f, .19f, .13f); dust = new float3(.50f, .45f, .37f); }                    // soil
        }

        /// <summary>The view's level of detail for a blast at p: how far out the camera is (0 close .. 1 strategic) and
        /// whether p is well outside the view.</summary>
        void BlastLod(float3 p, out float zoomOut, out bool offView)
        {
            zoomOut = math.saturate((ViewDistance - 30f) / 110f);
            float vx = p.x - ViewFocus.x, vz = p.z - ViewFocus.z;
            if (viewPeriod > 0f) vx -= viewPeriod * math.round(vx / viewPeriod);
            offView = vx * vx + vz * vz > ViewDistance * ViewDistance * 2f;
        }

        /// <summary>A blast of calibre c at map point p over ground of biome (0-1 water). The one place shells, bombs,
        /// missiles, tank rounds and wrecks explode.</summary>
        public void Detonate(float3 p, Calibre c, int biome, bool air = false)
        {
            if (PerfFlags.OffExplosionFx) { if (biome <= 1 && !air) Impact(p, c.K * 1.2f, biome); else Explosion(p, c.K * 1.1f); return; }
            float floor = air ? p.y - 10f : GroundOr(p);
            if (!air) p.y = math.max(p.y, floor);
            float k = c.K, D = c.D;
            bool water = biome <= 1 && !air;
            Blast?.Invoke(p, k * 1.3f);
            AddHeat(p, .2f + k * .35f);
            BlastLod(p, out float zoomOut, out bool offView);
            // zoomed out, a blast's sprites grow so a battle still reads as blasts at strategic zoom (same particle count)
            float boost = 1f + zoomOut * 1.3f;
            // the rings near full (a huge barrage): drop the lingering smoke first, then the dust
            float load = alphaRing.Window / (float)alphaRing.Capacity;
            // a barrage (many blasts a second, time constant 1 s) thins every blast in proportion past eight a second, so
            // overdraw stays bounded however many shells land
            blastRate = blastRate * math.exp(-math.max(fxClock - blastRateAt, 0f)) + 1f; blastRateAt = fxClock;
            float crowd = math.clamp(8f / blastRate, .3f, 1f);
            float detail = Intensity * (1f - zoomOut * .55f) * (load > .8f ? .45f : load > .6f ? .75f : 1f) * crowd;

            // units-and-effects 2026-12-23: only fuel and ammunition burn (a vehicle, a cook-off); bombs show a small, brief
            // core; every other blast is high explosive: a flash of a few frames, then earth, dust and smoke
            bool fuel = c.Kind == BlastKind.Vehicle || c.Kind == BlastKind.CookOff;
            bool core = c.Kind == BlastKind.Bomb;
            // the flash: a white-hot pop at the instant of detonation (about three frames); fuel also blooms a hot core
            Emit(p + new float3(0, D * .1f, 0), float3.zero, D * (fuel ? .9f : .6f) * boost, D * (fuel ? 5f : 3.2f), fuel ? .055f : .05f, new float3(1f, .97f, .9f), new float3(1f, .86f, .64f), 1f, true, 3f);
            if (!water && (fuel || core)) Emit(p + new float3(0, D * .15f, 0), float3.zero, D * (fuel ? .55f : .4f) * boost, D * 2.2f, fuel ? .13f + c.Fire * .05f : .1f, new float3(1f, .78f, .4f), new float3(.9f, .3f, .06f), .85f, true, 2.2f, 2f);

            if (water) { WaterBlast(p, c, boost, detail, offView); Detonated?.Invoke(new BlastInfo { Point = p, Radius = D * .5f, Strength = k, Kind = c.Kind, Water = true }); return; }

            SoilOf(biome, out var earth, out var dust);
            // the smoke the blast leaves: dusty for a shell in the dirt, black for fuel and high explosive; darker and denser the bigger it is
            float dark = math.saturate(c.Dark + (k - 1f) * .12f);
            var soot = math.lerp(dust * .78f, new float3(.07f, .065f, .06f), dark);
            var sootLate = math.lerp(dust * .95f, new float3(.24f, .23f, .22f), dark);
            float lifeF = (1.05f + D * 1.9f) * (.8f + .4f * c.Fire);
            // where the burst and the smoke it leaves stand: the ground under it (an air burst: the burst itself)
            var foot = air ? p : new float3(p.x, floor, p.z);

            // fuel: the fireball, simulated sprites standing on the ground, blooming, turning over and rising as they cool
            int lobes = !fuel ? 0 : offView || crowd < .5f ? 1 : D > .4f && crowd > .8f ? 3 : 2;
            for (int i = 0; i < lobes; i++)
            {
                float s = i == 0 ? 1f : .62f + R() * .18f;
                var o = i == 0 ? float3.zero : new float3((R() - .5f) * D * .5f, 0, (R() - .5f) * D * .5f);
                EmitBlast(p + o, new float3(0, .02f, 0), D * 3.4f * s * boost, D * .15f, lifeF * (i == 0 ? 1f : .78f + R() * .12f),
                    soot, sootLate, .97f, (.9f + 2.2f * c.Fire) * (i == 0 ? 1f : .7f), .8f, .015f, i == 0 ? -1f : 3f + R() * 5f, true, .05f, floor - D * .08f);   // the others hold early domes: a clump, not mushrooms
            }
            // a bomb's core: one small early dome of fire that is gone in about a third of a second
            if (core && !offView)
                EmitBlast(p, new float3(0, .02f, 0), D * 1.5f * boost, D * .3f, .34f, soot, sootLate, .95f, 1.6f, .8f, 0f, 3f + R() * 2f, true, .05f, floor - D * .08f);
            // high explosive: a low, wide, dirty ground burst. Earth and dust billows punched out sideways and a little up,
            // braked hard by the air so the cloud stays wide and close to the ground (no stem, no cap)
            if (!fuel)
            {
                int burst = offView ? 1 : math.max(3, (int)((4f + 3f * math.min(k, 1.6f)) * detail));
                var near = air ? soot : math.lerp(earth, soot, .3f);
                var far = air ? sootLate : math.lerp(dust, sootLate, .45f);
                for (int i = 0; i < burst; i++)
                {
                    float a = i / (float)burst * 6.283f + R() * .7f, r0 = D * (.08f + R() * .28f);
                    var dir = new float3(math.cos(a), 0, math.sin(a));
                    var v = dir * D * (1f + R() * .8f) + new float3(0, D * (air ? .1f : .1f + R() * .25f), 0);   // mostly sideways: a low, wide burst
                    // upright on the ground and leaning to the camera (a free billow this low faded into the ground and,
                    // seen from above, lay flat in the soft-particle fade); a held frame's window is about half the size
                    EmitBlast(foot + dir * r0, v, D * (1.3f + R() * .6f) * boost, D * .9f, 1.9f + R() * 1.2f + D * 1.5f,
                        near, far, .92f, 0f, 2.6f, 0f, 22f + R() * 14f, true, .1f, floor - D * .05f);
                }
            }
            Detonated?.Invoke(new BlastInfo { Point = p, Radius = D * .5f, Strength = k, Kind = c.Kind, Air = air });
            if (!offView) BattleHaze = math.min(1.5f, BattleHaze + .05f * math.min(k, 2f));   // trailer pass 4 smokelight
            if (offView)
            {
                EmitBlast(p + new float3(0, D * .4f, 0), new float3(0, .05f, 0) + Wind * .05f, D * 1.6f * boost, D * .5f, 5f + 3f * c.Smoke,
                    sootLate, sootLate * 1.1f, .45f, 0f, .4f, .03f, 28f + R() * 12f, false, .5f, floor);
                return;
            }
            BlastLight(p, k, c.Fire);

            // fragments and burning debris: hot streaks flung out on arcs
            int sparks = (int)((fuel ? 4 + 7 * k : 2 + 3 * k) * detail);
            for (int i = 0; i < sparks; i++)
            {
                var v = RandDir() * (1.1f + R() * 1.2f) * (.6f + .5f * k); v.y = math.abs(v.y) + .5f;
                if (fuel) Emit(p + new float3(0, D * .1f, 0), v, .007f + .003f * k, 0, .4f + R() * .45f, new float3(1f, .82f, .45f), new float3(1f, .35f, .08f), 1f, true, 2.2f, .7f, -2f, Streak, default, true);
                else Emit(p + new float3(0, D * .1f, 0), v * 1.3f, .005f + .002f * k, 0, .12f + R() * .14f, new float3(1f, .9f, .7f), new float3(.9f, .55f, .3f), .9f, true, 1.4f, .7f, -2f, Streak, default, true);
            }

            if (!air)
            {
                // on soil: a crown of dirt jets, a dark plume of thrown earth and clods on ballistic arcs that land and bounce
                float dirt = c.Dirt;
                int jets = (int)((5 + 6 * dirt) * detail);
                for (int i = 0; i < jets; i++)
                {
                    float a = R() * 6.283f, tilt = .25f + R() * .55f;
                    var v = new float3(math.cos(a) * tilt, 1f, math.sin(a) * tilt) * (1.3f + R() * 1.1f) * (.55f + .45f * k) * (.6f + .4f * dirt);
                    Emit(p + new float3(0, .01f, 0), v, .012f * (.6f + .5f * k), .02f, .55f + R() * .35f, earth * .8f, earth, .9f, false, 0, 1.6f, -2.6f, Streak, default, true);
                }
                int plumes = (int)((3 + 4 * dirt) * detail);
                for (int i = 0; i < plumes; i++)
                {
                    float a = R() * 6.283f, spread = .4f + R() * .6f;   // a wide, low fan of earth, not a column (steep fans stood as dark streaks at range)
                    var v = new float3(math.cos(a) * spread, .75f, math.sin(a) * spread) * (.9f + R() * .7f) * D * 1.5f * (.6f + .4f * dirt);
                    EmitBlast(p + new float3((R() - .5f) * D * .3f, D * .1f, (R() - .5f) * D * .3f), v, D * (.8f + R() * .4f) * boost, D * .8f, 1.6f + R() * .9f + D,
                        earth, math.lerp(earth, dust, .6f), .9f, 0f, 2.1f, -1.1f, 22f + R() * 14f, false, .5f, floor);
                }
                int clods = (int)((6 + 9 * c.Debris * k) * detail);
                for (int i = 0; i < clods; i++)
                {
                    var v = new float3(R() - .5f, R() * 1.1f + .9f, R() - .5f) * (1.05f * (.6f + .5f * k));
                    float gr = .7f + R() * .5f;
                    EmitDebris(p + new float3(0, .03f, 0), v, (.010f + R() * .014f) * (.6f + .5f * k), 1.4f + R() * 1.1f, earth * gr, floor, -3.4f);
                }
                // the base surge: dust rolling out along the ground from the blast, soft where it meets the ground
                int surge = (int)((3 + 3 * k) * detail);   // the HE burst above carries the first push; the surge rolls on from it
                for (int i = 0; i < surge; i++)
                {
                    float a = i / (float)surge * 6.283f + R() * .5f;
                    var dir = new float3(math.cos(a), 0, math.sin(a));
                    EmitBlast(new float3(p.x, floor, p.z) + dir * D * .25f, dir * D * (1.6f + R() * .8f) + new float3(0, .02f, 0), D * (.75f + R() * .3f) * boost, D * .7f,
                        3f + R() * 1.6f + D * 2.5f, math.lerp(dust, soot, .25f), dust * 1.05f, .66f, 0f, 2.2f, 0f, 24f + R() * 16f, true, .15f, floor - D * .05f);
                }
                // the shock: a flat ring tearing out along the ground, the ground wave and (big blasts) the air shimmer
                Emit(p + new float3(0, .015f, 0), float3.zero, D * .3f, D * 9f, .32f, dust * 1.2f, dust, .5f, false, 0, 0, 0, Ring);
                if (k > .6f) GroundShock(p, D * 3.6f, .55f + D * .5f);
                if (k > .9f) Distortion(p, D * 3.4f, .5f, .5f);
                // the ground scorched and torn: the merged battle-damage mask; big blasts also leave a charred decal
                StampDamage(p, D * .55f, .3f * math.min(k, 1.6f), .2f * math.min(k, 1.6f));
                if (D >= .45f && !FieldCrater(p, D * .4f, .8f)) Scorch(p, D * .45f);   // fb/craters: a big blast's charred hole joins the crater field
                CloseBlast(p, floor, k, D, earth, dust, detail);   // trailer pass 4: blast2 (column, shock, crater fill; close cameras only)
            }

            // the smoke it leaves: sun-lit billows that hang low for 10 to 20 s, spreading and thinning as the wind carries them
            // off (a slow drift, barely any lift: settled smoke, not floating puffs), darker and denser for bigger blasts
            // a long-lived bank fills the shared ring in a barrage: past 60 % fewer and shorter, so the oldest smoke thins out
            // instead of being evicted (which popped it away)
            float hold = load > .8f ? .45f : load > .6f ? .7f : 1f;
            int linger = (int)((1.5f + 2.5f * c.Smoke) * detail * (load > .6f ? .5f : 1f));
            for (int i = 0; i < math.max(1, linger); i++)
            {
                var o = new float3((R() - .5f) * D * .9f, D * (.3f + R() * .3f), (R() - .5f) * D * .9f);
                EmitBlast(foot + o, Wind * .06f + new float3((R() - .5f) * .03f, .012f + R() * .016f, (R() - .5f) * .03f) * (.6f + .4f * k), D * (1.9f + R() * .6f) * boost,
                    D * (.2f + .06f * c.Smoke), (10f + R() * 5f + 4f * math.min(c.Smoke * k, 1.25f)) * hold, math.lerp(soot, sootLate, .45f), sootLate, math.min(.95f, .78f + .14f * k * c.Smoke), 0f, 2.2f, .006f,   // drag 2.2: the shader's wind push settles to a slow drift (at .3 a bank left the view in seconds, at 1.1 the close view in 4 s)
                    16f + R() * 12f, false, .5f, floor - D * .6f);   // a denser frame (the late frames were too thin to read at 4 s)   // a free billow (upright it stood as a column at range); its ground fade starts low
            }
            ShakeAt(p, .05f + .12f * k);
        }

        /// <summary>A shell or bomb in water: a white column, spray, a ring of foam and a drifting mist.</summary>
        void WaterBlast(float3 p, Calibre c, float boost, float detail, bool offView)
        {
            float D = c.D, k = c.K;
            var white = new float3(.9f, .93f, .95f);
            var spray = new float3(.74f, .84f, .88f);
            int columns = offView ? 1 : (int)((3 + 3 * k) * detail) + 1;
            for (int i = 0; i < columns; i++)
            {
                var v = new float3((R() - .5f) * .25f, 1f, (R() - .5f) * .25f) * (1.6f + R() * .8f) * D * 3.2f;
                EmitBlast(p + new float3((R() - .5f) * D * .3f, D * .1f, (R() - .5f) * D * .3f), v, D * (.45f + R() * .2f) * boost, D * .55f, 1.6f + R() * .8f + D,
                    white, spray, .85f, 0f, 1.6f, -1.6f, 22f + R() * 14f, false, .5f, p.y);
            }
            if (offView) return;
            CloseSplash(p, k, D, detail);   // trailer pass 4: splash (crown, wave rings, froth; close cameras only)
            int drops = (int)((10 + 10 * k) * detail);
            for (int i = 0; i < drops; i++)
            {
                var v = new float3(R() - .5f, .9f + R() * 1.3f, R() - .5f) * (1.2f + R()) * D * 2.4f;
                Emit(p, v, .01f * k + .006f, .01f, .7f + R() * .5f, white, spray, .85f, false, 0, .4f, -2.8f, Streak, default, true);
            }
            // the foam: low, soft spray billows spreading over the water (flat foam rings were cut into hard sheets by the shore)
            int foam = math.max(3, (int)(5f * detail));
            for (int i = 0; i < foam; i++)
            {
                float a = i / (float)foam * 6.283f + R() * .6f;
                var dir = new float3(math.cos(a), 0, math.sin(a));
                EmitBlast(p + dir * D * .2f, dir * D * (.7f + R() * .4f), D * (.8f + R() * .3f) * boost, D * .55f, 2.2f + R() * 1.2f,
                    white, spray, .45f, 0f, 2.4f, 0f, 24f + R() * 14f, true, .12f, p.y - D * .04f);
            }
            for (int i = 0; i < 3; i++)
                EmitBlast(p + new float3((R() - .5f) * D * .5f, D * .3f, (R() - .5f) * D * .5f), Wind * .07f + new float3(0, .03f, 0), D * 1.1f * boost, D * .4f, 3.5f + R() * 2f,
                    white, spray, .3f, 0f, .4f, .01f, 30f + R() * 12f, false, .5f, p.y);
            ShakeAt(p, .04f + .08f * k);
        }
    }
}
