using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Destruction: buildings that collapse storey by storey (a dust burst rolling out from the base, masonry
    /// chunks falling on ballistic arcs that land, bounce and rest, then lingering smoke columns and fires over
    /// a rubble spill that settles into the ground over two minutes), vehicles that blow apart (hull pieces thrown, a scorched patch, a burning
    /// wreck pouring oily smoke and cooking off secondary explosions) and charred scorch marks. Everything is
    /// pooled in fixed arrays (timed stages, long-lived emitters, a fading rubble ring) and emits through the
    /// shared particle budget, so nothing allocates per frame and cost stays bounded however much is destroyed.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int MaxRubble = 5000, MaxPending = 96, MaxEmitters = 48;   // R52: rubble lasts 8x longer and there is more of it
        // rubble and vehicle fragments settle into the ground and are gone two minutes after they fell
        const float RubbleHold = 45f * RecoveryScale, RubbleFade = 75f * RecoveryScale;
        const byte StageCollapse = 0, StageSecondary = 1, StageSiloFlash = 2;
        const byte EmitterSmoke = 0, EmitterFire = 1, EmitterWreck = 2, EmitterAcid = 3;

        struct Pending { public float At, Scale, Floor; public float3 Point; public byte Kind; }
        struct Emitter { public float3 Point; public float Size, Age, Life, Next; public byte Kind; }

        readonly FadingMarks rubble;
        readonly Pending[] pending = new Pending[MaxPending];
        int pendingCount;
        readonly Emitter[] emitters = new Emitter[MaxEmitters];
        int emitterCount;

        float GroundOr(float3 p) => GroundAt != null ? GroundAt(p.x, p.z) : p.y;

        static readonly System.Collections.Generic.Dictionary<string, float> buildingRadius = new System.Collections.Generic.Dictionary<string, float>();

        /// <summary>The radius of the walls a building's fire burns on (CityRenderer.FireWalls): the headquarters' is its operations
        /// building, not its yard.</summary>
        public static float FireRadius(string key, float fallback) => key != null && key.StartsWith("town") ? .26f * SE.Runtime.Cities.CityRenderer.HqScale : BuildingRadius(key, fallback);

        /// <summary>
        /// A building type's footprint radius (map units) from the walls the city renderer recorded for it
        /// (CityRenderer.Footprints), so a collapse throws dust and rubble as wide as the building really is.
        /// Cached per type once its footprint is known; fallback when the type has not been drawn yet.
        /// </summary>
        public static float BuildingRadius(string type, float fallback)
        {
            if (string.IsNullOrEmpty(type)) return fallback;
            if (buildingRadius.TryGetValue(type, out float r)) return r;
            if (!SE.Runtime.Cities.CityRenderer.Footprints.TryGetValue(type, out var rects) || rects.Count == 0) return fallback;
            float reach = 0f;
            foreach (var f in rects)
                reach = math.max(reach, math.sqrt(f.X * f.X + f.Z * f.Z) + math.sqrt(f.HalfW * f.HalfW + f.HalfD * f.HalfD));
            r = math.clamp(reach * .85f, .12f, 1.2f);
            buildingRadius[type] = r;
            return r;
        }

        /// <summary>
        /// A building collapsing at a map point (e.g. the server's 'demolish' event, or a building destroyed).
        /// scale: the building's footprint radius in map units (about .15 for a hut, .3 a block, .6 a works).
        /// </summary>
        public void BuildingCollapse(float3 point, float scale)
        {
            float r = math.clamp(scale, .08f, 1.2f);
            float floor = GroundOr(point);
            var g = new float3(point.x, floor, point.z);
            Blast?.Invoke(g, r * 2f);
            if (collapseOnly < 0) FlashLight(g + new float3(0, .08f, 0), .4f + r);   // (fb/buildingfire: a building burned down falls without the white flash; BurnCollapse flares it warm)
            ShakeAt(g, .1f + r * .25f);
            BurnCollapse(g, r);   // fb/buildingfire: a burning building comes down in sparks, flame and smoke (EffectsRenderer.BurnSurface.cs)
            // the structure gives way: a dense dust wave bursts out along the ground from its base
            // explosions lane (2026-12-22): as simulated, sun-lit billows of masonry dust that roll out and climb into a
            // collapse cloud (blast sprites, EffectsRenderer.Explosions); the old flat puffs with -perf-off explosions
            bool sprites = !PerfFlags.OffExplosionFx;
            if (sprites)
            {
                BlastLod(g, out float zoomOut, out _);
                float boost = 1f + zoomOut * 1.3f;
                // fxweak (2026-12-25): the warm, dark, debris-laden collapse dust (EffectsRenderer.FxWeak) replaces the grey wave,
                // cloud and pale surge below (the same billow count)
                if (!PerfFlags.OffFxWeak) CollapseDust(g, r, floor, boost);
                else {
                int wave = 6 + (int)(r * 9);
                for (int k = 0; k < wave; k++)
                {
                    float a = k / (float)wave * 6.283f + R() * .5f;
                    float shade = .42f + R() * .1f;
                    var dir = new float3(math.cos(a), 0, math.sin(a));
                    EmitBlast(g + dir * r * .45f + new float3(0, .05f + r * .1f, 0), dir * (.35f + R() * .3f) * (.5f + r) + new float3(0, .03f + R() * .04f, 0),
                        (.2f + R() * .1f) * (.6f + r) * boost, .22f * (.6f + r), 3.2f + R() * 2f, new float3(shade, shade * .95f, shade * .87f), new float3(.6f, .58f, .54f), .8f, 0f,
                        1.5f, .012f, 22f + R() * 14f, false, .5f, floor);
                }
                for (int k = 0; k < 3 + (int)(r * 4); k++)   // the cloud boiling up out of the fall
                    EmitBlast(g + new float3((R() - .5f) * r * .6f, r * (.3f + R() * .4f), (R() - .5f) * r * .6f), new float3((R() - .5f) * .06f, .14f + R() * .1f, (R() - .5f) * .06f) + Wind * .05f,
                        (.35f + R() * .15f) * (.5f + r) * boost, .2f * (.5f + r), 6f + R() * 4f, new float3(.46f, .44f, .4f), new float3(.62f, .6f, .57f), .62f, 0f, .5f, .035f, 26f + R() * 14f, false, .5f, floor);
                // battlefx (2026-12-25): the wave above is a mid grey that vanished on paving; a pale masonry-dust surge rolls out
                // wider and lower, and a tan column climbs out of the fall, so the collapse reads at tactical and operational zoom
                if (!PerfFlags.OffRuinFx)
                {
                    int surge = 8 + (int)(r * 10);
                    for (int k = 0; k < surge; k++)
                    {
                        float a = (k + R() * .6f) / surge * 6.283f;
                        var dir = new float3(math.cos(a), 0, math.sin(a));
                        float shade = .5f + R() * .08f;
                        EmitBlast(g + dir * r * (.6f + R() * .3f) + new float3(0, .03f, 0), dir * (.55f + R() * .35f) * (.45f + r) + new float3(0, .015f, 0),
                            (.22f + R() * .12f) * (.6f + r) * boost, .36f * (.6f + r), 4.5f + R() * 2.5f, new float3(shade, shade * .92f, shade * .8f), new float3(.68f, .64f, .57f), .85f, 0f,
                            1.7f, .018f, 30f + R() * 18f, false, .5f, floor);
                    }
                    for (int k = 0; k < 2 + (int)(r * 3); k++)
                        EmitBlast(g + new float3((R() - .5f) * r * .5f, r * (.5f + R() * .5f), (R() - .5f) * r * .5f), new float3((R() - .5f) * .05f, .2f + R() * .12f, (R() - .5f) * .05f) + Wind * .06f,
                            (.4f + R() * .2f) * (.5f + r) * boost, .24f * (.5f + r), 8f + R() * 4f, new float3(.52f, .48f, .42f), new float3(.66f, .63f, .58f), .7f, 0f, .45f, .03f, 26f + R() * 14f, false, .5f, floor);
                }
                }
                Detonated?.Invoke(new BlastInfo { Point = g, Radius = r, Strength = .5f + r, Kind = BlastKind.Building });
            }
            int ring = sprites ? 0 : 7 + (int)(r * 10);   // smoke pass: was 10 + 14r puffs living 3.5-6 s
            for (int k = 0; k < ring; k++)
            {
                float a = k / (float)ring * 6.283f + R() * .5f;
                float shade = .38f + R() * .12f;
                Emit(g + new float3(math.cos(a) * r * .4f, .03f, math.sin(a) * r * .4f), new float3(math.cos(a), .06f + R() * .08f, math.sin(a)) * (.45f + R() * .35f) * (.5f + r),
                    (.09f + R() * .05f) * (.6f + r), .26f * (.6f + r), 2.6f + R() * 1.8f, new float3(shade, shade * .94f, shade * .86f), new float3(.56f, .54f, .5f), .62f, false, 0, 1.4f, .015f);
            }
            // then it comes down storey by storey: each stage drops masonry and lifts more dust
            int stages = 3 + (int)(r * 4);
            float at = .05f;
            for (int k = 0; k < stages; k++)
            {
                Schedule(StageCollapse, at, g, r * (1f - k * .1f), floor);
                at += .28f + R() * .22f;
            }
            // what is left: a rubble spill beyond the walls, a scorched patch, fires in the wreckage, a smoke column
            SpillRubble(g, r, 26 + (int)(r * 48), false);   // R52: a heavier spill (was 14 + 26r)
            CloseCollapse(g, r, floor);   // trailer pass 4: bldcollapse (close cameras only)
            Scorch(g, r * 1.5f);
            AddEmitter(g + new float3((R() - .5f) * r * .3f, .05f, (R() - .5f) * r * .3f), r * .55f, 60f + R() * 40f, EmitterSmoke);
            int fires = 1 + (r > .3f ? 1 : 0) + (r > .55f ? 1 : 0);
            for (int k = 0; k < fires; k++)
                AddEmitter(g + new float3((R() - .5f) * r * .9f, .04f, (R() - .5f) * r * .9f), math.min(.35f, r * .5f), 20f + R() * 25f, EmitterFire);
        }

        /// <summary>
        /// fb/jank (2026-12-27, trailer: "turret finishing construction gives a black puff"): a structure completed. The scaffold
        /// is struck: a low ring of pale, sunlit dust rolls off the site and settles. It used <see cref="StageDust"/>, the
        /// destruction-stage burst (grey masonry dust, a dark column, thrown chunks, a rubble spill and a shake), which read as a
        /// black puff of smoke over a new turret.
        /// </summary>
        public void CompletionDust(float3 point, float r)
        {
            r = math.clamp(r, .12f, .7f);
            float floor = GroundOr(point);
            var g = new float3(point.x, floor, point.z);
            int ring = 5 + (int)(r * 8);
            for (int k = 0; k < ring; k++)
            {
                float a = k / (float)ring * 6.283f + R() * .5f;
                float shade = .66f + R() * .08f;
                Emit(g + new float3(math.cos(a) * r * .55f, .02f + R() * .03f, math.sin(a) * r * .55f), new float3(math.cos(a), .06f + R() * .08f, math.sin(a)) * (.16f + R() * .14f),
                    (.05f + R() * .03f) * (.6f + r), .16f * (.6f + r), 1.4f + R() * .8f, new float3(shade, shade * .96f, shade * .88f), new float3(.74f, .72f, .67f), .32f, false, 0, 1.8f, .01f);
            }
        }

        /// <summary>
        /// A building's model dropping to a worse destruction stage (CityRenderer.StageDust): a burst of masonry dust rolling
        /// out from its base and up its walls, a few chunks thrown and a small rubble spill, covering the mesh swap.
        /// r: the building's drawn radius (map units).
        /// </summary>
        public void StageDust(float3 point, float r)
        {
            r = math.clamp(r, .15f, .7f);
            float floor = GroundOr(point);
            var g = new float3(point.x, floor, point.z);
            int ring = 6 + (int)(r * 10);
            for (int k = 0; k < ring; k++)
            {
                float a = k / (float)ring * 6.283f + R() * .5f;
                float shade = .44f + R() * .12f;
                Emit(g + new float3(math.cos(a) * r * .55f, .03f + R() * .05f, math.sin(a) * r * .55f), new float3(math.cos(a), .12f + R() * .2f, math.sin(a)) * (.25f + R() * .25f),
                    (.08f + R() * .05f) * (.6f + r), .2f * (.6f + r), 2.2f + R() * 1.4f, new float3(shade, shade * .95f, shade * .87f), new float3(.6f, .58f, .54f), .55f, false, 0, 1.6f, .03f);
            }
            for (int k = 0; k < 4; k++)   // a column of dust from the breach
                Emit(g + new float3((R() - .5f) * r * .6f, .12f + R() * .12f, (R() - .5f) * r * .6f), new float3((R() - .5f) * .1f, .18f + R() * .12f, (R() - .5f) * .1f),
                    .1f + R() * .05f, .22f, 2.6f + R() * 1.2f, new float3(.5f, .48f, .44f), new float3(.62f, .6f, .56f), .5f, false, 0, 1.2f, .05f);
            for (int i = 0; i < 5; i++)
            {
                float a = R() * 6.283f;
                EmitDebris(g + new float3(0, .15f, 0), new float3(math.cos(a) * (.3f + R() * .4f), .8f + R() * .8f, math.sin(a) * (.3f + R() * .4f)),
                    .008f + R() * .012f, 1.8f + R(), new float3(.42f, .4f, .37f), floor);
            }
            SpillRubble(g, r * .9f, 5 + (int)(r * 10), false);
            ShakeAt(g, .04f + r * .06f);
        }

        /// <summary>
        /// A vehicle destroyed at a map point: a catastrophic blast, hull pieces (and the turret) thrown on arcs,
        /// a scorched patch with scattered fragments, and a wreck that burns and cooks off a few secondary explosions.
        /// scale: the vehicle's size class (about .2 for a tank, .12 a light vehicle).
        /// </summary>
        /// <remarks>variant (server kill 'dv', world pass 2026-12-12): 0 a plain kill, 2 a burning wreck (fire and a long
        /// oily plume for one and a half to two minutes), 4 a turret pop: the ammunition goes up in a tall fireball, the
        /// turret is thrown high and several cook-offs follow.</remarks>
        public void VehicleDestroyed(float3 point, float yaw, float scale, int variant = 0)
        {
            float k = math.clamp(scale / .2f, .5f, 1.6f);
            float floor = GroundOr(point);
            var g = new float3(point.x, floor, point.z);
            // explosions lane (2026-12-22): fuel and ammunition: a bigger, fierier fireball than a shell's, and black smoke
            if (!PerfFlags.OffExplosionFx) Detonate(g + new float3(0, .03f, 0), new Calibre(.3f * k, 1f, .35f, 1.2f, .85f, .5f, BlastKind.Vehicle), 2);
            else Explosion(g + new float3(0, .03f, 0), .85f * k);
            if (variant == 4 && !PerfFlags.OffExplosionFx)
            {
                // the magazine: a column of fire roaring out of the turret ring, then rolling up as a black ball
                for (int i = 0; i < 3; i++)
                    EmitBlast(g + new float3((R() - .5f) * .03f, .02f, (R() - .5f) * .03f) * k, new float3(0, (.6f + i * .35f) * k, 0), (.5f + i * .16f) * k, .15f * k, 1.6f + i * .35f,
                        new float3(.07f, .06f, .05f), new float3(.2f, .19f, .18f), 1f, 3f, 1.4f, -.2f, -.8f, true, .05f, floor);
            }
            if (variant == 4)
            {
                // the magazine: a column of fire out of the turret ring, white at its root (the blast sprites above draw it
                // unless explosion effects are off)
                for (int i = 0; i < (PerfFlags.OffExplosionFx ? 6 : 0); i++)
                    Emit(g + new float3(0, .06f * k + i * .05f * k, 0), new float3((R() - .5f) * .08f, .9f + R() * .6f, (R() - .5f) * .08f) * k,
                        .05f * k, .22f * k, .35f + R() * .25f, new float3(1f, .9f, .6f), new float3(.9f, .3f, .05f), .95f, true, 2.4f, 1.6f, -.2f);
                float lift = yaw + (R() - .5f) * 1.2f;
                EmitDebris(g + new float3(0, .1f * k, 0), new float3(math.sin(lift) * .25f, 3.4f, math.cos(lift) * .25f) * k, .04f * k, 4f, new float3(.1f, .1f, .09f), floor);
                if (PerfFlags.OffExplosionFx) FlashLight(g + new float3(0, .2f * k, 0), .8f * k);   // else the blast's own pulse lights it
                ShakeAt(g, .16f * k);
            }
            for (int i = 0; i < 9; i++)
            {
                float a = R() * 6.283f;
                float speed = (.35f + R() * .55f) * k;
                float shade = .08f + R() * .1f;
                EmitDebris(g + new float3(0, .05f * k, 0), new float3(math.cos(a) * speed, (1f + R() * 1.3f) * k, math.sin(a) * speed),
                    (.010f + R() * .014f) * k, 2f + R() * 1.5f, new float3(shade, shade * .95f, shade * .9f), floor);
            }
            // the turret (or cab roof) lifted off and dropped beside the hull
            float ta = yaw + (R() - .5f) * 2.4f;
            EmitDebris(g + new float3(0, .08f * k, 0), new float3(math.sin(ta) * .35f, 2f, math.cos(ta) * .35f) * k, .036f * k, 3.2f, new float3(.12f, .12f, .11f), floor);
            Scorch(g, .24f * k);
            SpillRubble(g, .18f * k, 6 + (int)(k * 4), true);
            float burn = variant == 2 ? 90f + R() * 30f : variant == 4 ? 50f + R() * 25f : 35f + R() * 25f;
            AddEmitter(g + new float3(0, .04f, 0), (variant == 2 ? .19f : .15f) * k, burn, EmitterWreck);
            int cookOffs = variant == 4 ? 3 + (int)(R() * 3f) : 1 + (int)(R() * 2.6f);
            float at = 1.2f + R() * 1.5f;
            for (int i = 0; i < cookOffs; i++) { Schedule(StageSecondary, at, g, k, floor); at += 1.5f + R() * 4f; }
        }

        /// <summary>A cook-off: stored rounds or fuel going up in a burning wreck.</summary>
        public void SecondaryExplosion(float3 p)
        {
            float floor = GroundOr(p);
            var g = new float3(p.x + (R() - .5f) * .03f, floor + .03f, p.z + (R() - .5f) * .03f);
            // explosions lane (2026-12-22): a cook-off is a small blast of its own: a fiery ball, a spray of burning rounds, black smoke
            if (!PerfFlags.OffExplosionFx)
            {
                Detonate(g, new Calibre(.15f, 1f, 0f, .5f, .85f, .3f, BlastKind.CookOff), 2);
                for (int i = 0; i < 5; i++)
                    Emit(g, RandDir() * (1f + R()) + new float3(0, .8f, 0), .006f, 0, .5f + R() * .4f, new float3(1f, .8f, .4f), new float3(1f, .35f, .1f), 1f, true, 2f, .6f, -2.2f, Streak, default, true);
                return;
            }
            Emit(g + new float3(0, .03f, 0), float3.zero, .07f, .36f, .09f, new float3(1f, .8f, .45f), new float3(.9f, .3f, .06f), .9f, true, 1.4f);
            for (int i = 0; i < 6; i++)
                Emit(g, RandDir() * (1f + R()) + new float3(0, .8f, 0), .006f, 0, .5f + R() * .4f, new float3(1f, .8f, .4f), new float3(1f, .35f, .1f), 1f, true, 2f, .6f, -2.2f, Streak, default, true);
            for (int i = 0; i < 2; i++)   // smoke pass: 2 puffs living 3-4.5 s (was 3 living 4-6 s)
                Emit(g + new float3(0, .04f, 0), new float3((R() - .5f) * .1f, .22f + R() * .1f, (R() - .5f) * .1f), .06f, .16f, 3f + R() * 1.5f,
                    new float3(.06f, .055f, .05f), new float3(.25f, .24f, .23f), .6f, false, 0, .5f, .06f);
            for (int i = 0; i < 3; i++)
                EmitDebris(g, new float3(R() - .5f, 1.2f + R(), R() - .5f) * .5f, .008f + R() * .008f, 1.5f, new float3(.22f, .21f, .19f), floor);
            FlashLight(g, .35f);
            ShakeAt(g, .05f);
        }

        /// <summary>A charred blast mark on the ground (fades out over three minutes, like the crater marks).</summary>
        public void Scorch(float3 p, float radius)
        {
            float y = GroundOr(p);
            StampDamage(p, radius * 1.2f, .25f, .7f);   // battle-damage mask: scorched, torn ground that merges with its neighbours
            // fb/buildingfire (rework11 review: under the napalm and the flamethrower's landing, on a hillside, a long straight
            // hard edge cut the burnt ground: the decal is a flat quad, so the slope rising through it hid the rest of it) the
            // decal only where the ground under it is flat; on a slope the damage mask above chars the ground itself
            float reach = radius * 1.25f * MarkScale, lo = y, hi = y;
            for (int k = 0; k < 8; k++)
            {
                float a = k * .785f, g = GroundOr(p + new float3(math.cos(a) * reach, 0, math.sin(a) * reach));
                lo = math.min(lo, g); hi = math.max(hi, g);
            }
            if (hi > y + .006f || lo < y - .03f) return;
            float shade = .2f + R() * .04f;   // burnt earth (a near-black disc read as a hole in the map)
            var d = InstanceData.TRS(MapSpace.W(new float3(p.x, y, p.z)) + new float3(0, .007f, 0), R() * 6.28f,
                new float3(radius * 2f, 1, radius * 2f * (.75f + R() * .4f)) * MarkScale, MarkColor(new float3(shade, shade * .9f, shade * .78f), .8f));
            craters.Add(d, markClock);
        }

        void SpillRubble(float3 g, float r, int n, bool metal)
        {
            for (int i = 0; i < n; i++)
            {
                float a = R() * 6.283f, dist = r * (.3f + R() * .85f);
                float x = g.x + math.cos(a) * dist, z = g.z + math.sin(a) * dist;
                float s = (metal ? .006f + R() * .012f : .01f + R() * .028f) * math.min(1.2f, .5f + r * 1.5f);
                var size = new float3(s * (1f + R()), s * (.3f + R() * .5f), s * (.7f + R() * .7f));
                float y = (GroundAt != null ? GroundAt(x, z) : g.y) + size.y * .2f;   // half buried
                var rot = quaternion.EulerZXY((R() - .5f) * .9f, R() * 6.283f, (R() - .5f) * .9f);
                float3 color;
                if (metal) { float m = .22f + R() * .12f; color = new float3(m, m * .95f, m * .88f); }
                else if (R() < .22f) { float c = .2f + R() * .08f; color = new float3(c, c * .9f, c * .8f); }   // charred timber
                else { float c = .36f + R() * .2f; color = new float3(c, c * .95f, c * (.85f + R() * .1f)); }   // masonry, brick dust
                var d = InstanceData.TRS(MapSpace.W(new float3(x, y, z)), rot, size, new float4(color, 0));
                rubble.Add(d, markClock);
            }
        }

        void Schedule(byte kind, float delay, float3 point, float scale, float floor)
        {
            if (pendingCount >= MaxPending) return;
            pending[pendingCount++] = new Pending { At = delay, Point = point, Scale = scale, Floor = floor, Kind = kind };
        }

        /// <summary>
        /// The nearest still-burning effect fire (a burning wreck or a collapse fire) within reach of a map point, for the
        /// fire-crackle bed (world round 3). Scans the 48 emitters; no allocation.
        /// </summary>
        public float3? NearestFire(float3 focus, float reach)
        {
            float best = reach * reach; int found = -1;
            for (int i = 0; i < emitterCount; i++)
            {
                ref var e = ref emitters[i];
                if (e.Kind != EmitterFire && e.Kind != EmitterWreck) continue;
                if (e.Age > e.Life * .8f) continue;   // all but out
                float dx = e.Point.x - focus.x, dz = e.Point.z - focus.z;
                if (viewPeriod > 0f) dx -= viewPeriod * math.round(dx / viewPeriod);
                float d = dx * dx + dz * dz;
                if (d < best) { best = d; found = i; }
            }
            // fb/firelook: a man burning to death near the view crackles too (EffectsRenderer.BurningMan.cs)
            if (found < 0 && fxClock - burnBodyClock < .5f && math.distancesq(burnBodyAt.xz, focus.xz) < best) return burnBodyAt;
            if (found < 0) return null;
            var p = emitters[found].Point;
            if (viewPeriod > 0f) p.x = focus.x + (p.x - focus.x) - viewPeriod * math.round((p.x - focus.x) / viewPeriod);
            return p;
        }

        void AddEmitter(float3 point, float size, float life, byte kind)
        {
            int slot = emitterCount;
            if (emitterCount >= MaxEmitters)
            {
                // full: replace the one nearest its end
                slot = 0;
                float left = float.MaxValue;
                for (int i = 0; i < emitterCount; i++)
                {
                    float remaining = emitters[i].Life - emitters[i].Age;
                    if (remaining < left) { left = remaining; slot = i; }
                }
            }
            else emitterCount++;
            emitters[slot] = new Emitter { Point = point, Size = size, Age = 0, Life = life, Next = 0, Kind = kind };
        }

        void CollapseStage(in Pending stage)
        {
            float r = stage.Scale;
            var g = stage.Point;
            // masonry and timbers falling out of the storey that gives way, on arcs, landing around the base
            int chunks = 6 + (int)(r * 12 * Intensity);
            for (int i = 0; i < chunks; i++)
            {
                float a = R() * 6.283f, dist = R() * r * .55f;
                var from = g + new float3(math.cos(a) * dist, r * (.25f + R() * .55f), math.sin(a) * dist);
                var vel = new float3(math.cos(a) * (.1f + R() * .45f) * r, .1f + R() * .45f, math.sin(a) * (.1f + R() * .45f) * r);
                float c = R() < .25f ? .12f + R() * .06f : .34f + R() * .2f;
                EmitDebris(from, vel, (.012f + R() * .022f) * math.min(1.3f, .5f + r * 1.4f), 2.4f + R() * 1.6f, new float3(c, c * .94f, c * .86f), stage.Floor, -3f);
            }
            // dust boils up out of the falling storey and spreads low around it
            for (int i = 0; i < 3 + (int)(r * 4); i++)   // smoke pass: was 4 + 6r puffs living 5-9 s
            {
                float a = R() * 6.283f;
                float shade = .4f + R() * .12f;
                if (!PerfFlags.OffExplosionFx)   // explosions lane: sun-lit masonry dust billows (blast sprites)
                {
                    EmitBlast(g + new float3(math.cos(a) * r * .5f * R(), .05f + R() * r * .3f, math.sin(a) * r * .5f * R()),
                        new float3(math.cos(a) * .25f, .1f + R() * .12f, math.sin(a) * .25f) * (.5f + r), (.2f + R() * .1f) * (.5f + r), .28f * (.5f + r), 3.5f + R() * 3f,
                        PerfFlags.OffFxWeak ? new float3(shade, shade * .95f, shade * .88f) : new float3(shade * .78f, shade * .66f, shade * .52f),   // fxweak: warm, shadowed masonry dust
                        PerfFlags.OffFxWeak ? new float3(.6f, .58f, .55f) : new float3(.56f, .48f, .38f), PerfFlags.OffFxWeak ? .7f : .82f, 0f, .9f, .03f, 22f + R() * 14f, false, .5f, stage.Floor);
                    continue;
                }
                Emit(g + new float3(math.cos(a) * r * .5f * R(), .03f + R() * r * .3f, math.sin(a) * r * .5f * R()),
                    new float3(math.cos(a) * .25f, .1f + R() * .12f, math.sin(a) * .25f) * (.5f + r),
                    (.12f + R() * .06f) * (.5f + r), .3f * (.5f + r), 3.5f + R() * 3f, new float3(shade, shade * .95f, shade * .88f), new float3(.6f, .58f, .55f), .55f, false, 0, .9f, .03f);
            }
            ShakeAt(g, .04f + r * .08f);
            Blast?.Invoke(g, r);
        }

        void UpdateDestruction(float dt)
        {
            UpdateBlastLights();   // explosions lane: the per-frame light budget and slow blast-light decay (EffectsRenderer.Explosions)
            if (dt <= 0) return;
            for (int i = 0; i < pendingCount; i++)
            {
                pending[i].At -= dt;
                if (pending[i].At > 0) continue;
                var stage = pending[i];
                pending[i--] = pending[--pendingCount];
                if (stage.Kind == StageCollapse) CollapseStage(stage);
                else if (stage.Kind == StageSiloFlash) { FlashLight(stage.Point, stage.Scale); Blast?.Invoke(stage.Point, 1.5f); }
                else SecondaryExplosion(stage.Point + new float3((R() - .5f) * .04f * stage.Scale, 0, (R() - .5f) * .04f * stage.Scale));
            }
            for (int i = 0; i < emitterCount; i++)
            {
                ref var e = ref emitters[i];
                e.Age += dt;
                if (e.Age >= e.Life) { emitters[i--] = emitters[--emitterCount]; continue; }
                e.Next -= dt;
                if (e.Next > 0) continue;
                // fires die down and smoke thins over the emitter's life
                float vigour = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(.55f, 1f, e.Age / e.Life));
                // world pass 2026-12-12: zoomed out, plumes billow larger so a burning base or a wrecked column still
                // reads at strategic zoom (same particle count)
                float plume = 1f + math.saturate((ViewDistance - 35f) / 110f) * 1.6f;
                switch (e.Kind)
                {
                    case EmitterSmoke:
                    {
                        e.Next = .42f + R() * .2f;   // smoke pass: a puff every .42-.62 s living 6.5-9.5 s (was .3-.45 s, 9-13 s)
                        float g = .30f + R() * .07f;   // battle feel (2026-12-12): ash grey-brown that lightens as it thins (black blankets hid the town at mid zoom)
                        // explosions lane: sun-lit smoke billows that climb and lean downwind into a column (blast sprites)
                        if (!PerfFlags.OffExplosionFx)
                        {
                            e.Next = .55f + R() * .25f;
                            EmitBlast(e.Point + new float3((R() - .5f) * e.Size * .4f, e.Size * .2f, (R() - .5f) * e.Size * .4f), Wind * .1f + new float3(0, .2f + R() * .08f, 0),
                                e.Size * (.75f + R() * .35f) * plume, e.Size * .7f * plume, 7f + R() * 3f, new float3(g, g * .96f, g * .9f), new float3(.6f, .58f, .55f), .5f * vigour, 0f, .3f, .05f,
                                26f + R() * 14f, false, .5f, e.Point.y - .05f);
                            break;
                        }
                        Emit(e.Point + new float3((R() - .5f) * e.Size * .4f, 0, (R() - .5f) * e.Size * .4f), Wind * .1f + new float3(0, .2f + R() * .08f, 0),
                            e.Size * (.45f + R() * .3f) * plume, e.Size * .6f * plume, 6.5f + R() * 3f, new float3(g, g * .96f, g * .9f), new float3(.6f, .58f, .55f), .32f * vigour, false, 0, .3f, .05f);
                        break;
                    }
                    case EmitterFire:
                        e.Next = .14f + R() * .06f;
                        Fire(e.Point, math.max(.05f, e.Size * vigour), false);
                        break;
                    case EmitterAcid:
                        // a Bloater's acid pool (EffectsRenderer.Blight): bubbles popping across it and a low caustic vapour
                        e.Next = .09f + R() * .07f;
                        AcidPoolTick(e.Point, e.Size, vigour);
                        break;
                    default:
                    {
                        // a burning wreck: low flames and a thick, oily black plume
                        e.Next = .16f + R() * .08f;
                        if (vigour > .25f) Fire(e.Point, e.Size * vigour, true);
                        float g = .25f + R() * .05f;
                        // battle feel (2026-12-12): the plume was a low black blob (dark, dense, short-lived). Now a dark oily
                        // root that rises higher, widens and greys as it thins downwind, so a wreck reads as a burning column
                        // explosions lane: a wreck's plume as oily black billows that rise, lean downwind and grey as they thin
                        if (!PerfFlags.OffExplosionFx)
                        {
                            if (R() < .45f) EmitBlast(e.Point + new float3(0, .06f, 0), Wind * .13f + new float3((R() - .5f) * .03f, .3f + R() * .08f, (R() - .5f) * .03f),
                                .1f * plume, .28f * plume, 6f + R() * 2.5f, new float3(.08f, .075f, .07f), new float3(.42f, .41f, .4f), .45f * vigour + .1f, 0f, .3f, .07f,
                                26f + R() * 14f, false, .5f, e.Point.y - .05f);
                            break;
                        }
                        if (R() < .5f) Emit(e.Point + new float3(0, .04f, 0), Wind * .13f + new float3((R() - .5f) * .03f, .3f + R() * .08f, (R() - .5f) * .03f),
                            .04f * plume, .2f * plume, 5f + R() * 2f, new float3(g, g * .95f, g * .9f), new float3(.56f, .54f, .5f), .24f * vigour + .05f, false, 0, .3f, .07f);
                        break;
                    }
                }
            }
        }

        void ClearDestruction()
        {
            rubble.Clear();
            pendingCount = 0; emitterCount = 0;
        }
    }
}
