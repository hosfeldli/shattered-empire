using Unity.Mathematics;
using UnityEngine;
using SE.Runtime.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// BLIGHT survival mode effects (docs/gameplay-overhaul/HORDE_MODE.md): ichor, acid, spores, eruptions. All
    /// positions are map space (x, ground height, z). The palette stays sickly (bile green, bruise purple, pus yellow)
    /// so the horde never reads as a team colour or as ordinary blood and fire.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly float3 Bile = new float3(.55f, .72f, .14f), BileDark = new float3(.2f, .28f, .05f);
        static readonly float3 Pus = new float3(.86f, .82f, .42f), Bruise = new float3(.32f, .16f, .26f);
        static readonly float3 Ichor = new float3(.3f, .36f, .1f), Spore = new float3(.62f, .7f, .38f);

        /// <summary>A creature torn apart: a wet burst of ichor and flesh, and a dark stain left on the ground.</summary>
        public void BlightGore(float3 p, float size, bool big = false)
        {
            float floor = GroundOr(p);
            int n = Mathf.Max(3, (int)((big ? 14 : 6) * Intensity));
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - .5f, R() * 1.2f + .5f, R() - .5f) * (big ? 1.3f : .8f) * size * 6f;
                var c = R() < .3f ? Bruise : R() < .5f ? Ichor : BileDark;
                EmitDebris(p + new float3(0, .02f, 0), v, (.006f + R() * .01f) * (big ? 2.2f : 1f), .8f + R() * .9f, c, floor, -3.6f);
            }
            Emit(p + new float3(0, .02f, 0), float3.zero, .05f * size * 8f, .18f * size * 8f, .5f, Bile * .8f, BileDark, .55f, false, 0, 2f, .02f);
            BlightSplat(p, (big ? .28f : .14f) * (.8f + R() * .5f));
        }

        /// <summary>A lasting dark-green stain (creature remains, acid burns), on the scorch decals.</summary>
        public void BlightSplat(float3 p, float size)
        {
            float y = GroundOr(p);
            var d = InstanceData.TRS(MapSpace.W(new float3(p.x, y, p.z)) + new float3(0, .007f, 0), R() * 6.28f,
                new float3(size * 2f, 1, size * 2f * (.7f + R() * .5f)) * MarkScale, MarkColor(new float3(.2f + R() * .05f, .27f, .07f), .82f));
            craters.Add(d, markClock);
        }

        /// <summary>A glob of acid lobbed from a spitter: a trail of droplets on an arc, then a hissing splash.</summary>
        public void BlightSpit(float3 from, float3 to)
        {
            int n = Mathf.Max(4, (int)(7 * Intensity));
            for (int k = 0; k < n; k++)
            {
                float t = k / (float)n;
                var p = math.lerp(from, to, t) + new float3(0, math.sin(t * math.PI) * math.distance(from, to) * .32f + .03f, 0);
                Emit(p, new float3(0, -.05f, 0), .016f + .01f * (1 - t), .01f, .18f + t * .3f, Bile, BileDark, .9f, true, .5f, 1f, -.2f);
            }
            BlightAcid(to, .5f);
        }

        /// <summary>Acid landing: a splash of bright bile and a curl of greenish vapour.</summary>
        public void BlightAcid(float3 p, float scale)
        {
            Emit(p + new float3(0, .02f, 0), float3.zero, .05f * scale, .16f * scale, .22f, new float3(.8f, 1f, .3f), Bile, .85f, true, 1.2f);
            for (int k = 0; k < 4; k++)
                Emit(p + new float3(0, .02f, 0), new float3(R() - .5f, R() * .5f + .2f, R() - .5f) * .25f * scale, .04f * scale, .18f * scale, 1.2f + R(),
                    Spore, new float3(.5f, .55f, .4f), .4f, false, 0, 1.2f, .08f);
            if (R() < .4f) BlightSplat(p, .06f * scale + .03f);
        }

        /// <summary>The ground heaving and splitting as creatures tunnel up (burrow ambush) or a husk claws out of its grave.</summary>
        public void BlightEruption(float3 p, float scale)
        {
            float floor = GroundOr(p);
            int n = Mathf.Max(4, (int)(10 * Intensity * scale));
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - .5f, R() * 1.4f + .8f, R() - .5f) * .9f * scale;
                float g = .16f + R() * .08f;
                EmitDebris(p + new float3((R() - .5f) * .2f * scale, .02f, (R() - .5f) * .2f * scale), v, (.01f + R() * .016f) * scale, 1.2f + R(), new float3(g, g * .86f, g * .7f), floor, -3.4f);
            }
            for (int k = 0; k < 5; k++)
                Emit(p + new float3(0, .03f, 0), new float3(R() - .5f, R() * .3f + .1f, R() - .5f) * .4f * scale, .1f * scale, .4f * scale, 2f + R() * 1.5f,
                    new float3(.4f, .37f, .3f), new float3(.55f, .53f, .46f), .45f, false, 0, 1.4f, .03f);
            Emit(p + new float3(0, .02f, 0), float3.zero, .2f * scale, .5f * scale, .5f, BileDark, BileDark, .4f, false, 0, 0, 0, Ring);
            if (scale > .9f) GroundShock(p, scale * 1.3f, .7f);
            ShakeAt(p, .05f * scale);
        }

        /// <summary>A cloud of spores rising from a corpse that will not stay dead (infection), or puffing from a hive.</summary>
        public void BlightSpores(float3 p, float scale)
        {
            int n = Mathf.Max(3, (int)(6 * Intensity));
            for (int k = 0; k < n; k++)
                Emit(p + new float3((R() - .5f) * .1f, .03f, (R() - .5f) * .1f), new float3(R() - .5f, R() * .4f + .15f, R() - .5f) * .12f * scale,
                    .03f * scale, .12f * scale, 2.5f + R() * 2f, Spore, new float3(.45f, .5f, .3f), .5f, false, 0, .8f, .05f);
            if (R() < .5f) Emit(p + new float3(0, .04f, 0), new float3(0, .05f, 0), .02f * scale, .05f * scale, 1.2f, Pus, Bile, .8f, true, .4f, .5f, .02f);
        }

        /// <summary>A colossus slam: a shock ring of dust and flesh, a heavy thump in the camera.</summary>
        public void BlightSlam(float3 p, float radius)
        {
            for (int k = 0; k < 10; k++)
            {
                float a = k / 10f * 6.283f + R() * .3f;
                Emit(p + new float3(0, .03f, 0), new float3(math.cos(a), .05f, math.sin(a)) * radius * 1.4f, .07f, .26f, 1.1f + R() * .6f,
                    new float3(.42f, .38f, .3f), new float3(.55f, .5f, .44f), .5f, false, 0, 2f, .02f);
            }
            Emit(p + new float3(0, .02f, 0), float3.zero, radius * .5f, radius * 1.6f, .45f, BileDark, BileDark, .35f, false, 0, 0, 0, Ring);
            GroundShock(p, radius * 1.6f, .55f);
            ShakeAt(p, .16f);
        }

        /// <summary>A burst broodsac: a wet pop and a spray of pus and membrane.</summary>
        public void BlightBurst(float3 p)
        {
            Emit(p + new float3(0, .05f, 0), float3.zero, .08f, .4f, .35f, Pus, Bile, .8f, false, 0, 2f);
            BlightGore(p, .03f, true);
        }

        /// <summary>A hive burning down: a sickly fire, a column of spore smoke and a lot of mess.</summary>
        public void BlightHiveBurn(float3 p)
        {
            Explosion(p, .9f);
            for (int k = 0; k < 6; k++) Fire(p + new float3((R() - .5f) * .6f, .02f, (R() - .5f) * .6f), .25f);
            for (int k = 0; k < 8; k++)
                Emit(p + new float3(0, .1f, 0), new float3(R() - .5f, R() + .6f, R() - .5f) * .3f, .15f, .6f, 5f + R() * 3f, Spore * .7f, new float3(.35f, .38f, .28f), .5f, false, 0, .5f, .08f);
            BlightGore(p, .06f, true);
            ShakeAt(p, .2f);
        }

        // ------------------------------------------------------------------ telegraphed specials (world round 3, 2026-12-12;
        // docs/blight/DESIGN.md §7 events). All pooled particles, a few delayed births for sequences, no new state.

        /// <summary>
        /// A Bloater bursting (`blast`): a bile-white flash, a caustic cloud rolling out to the blast radius, acid flung
        /// in arcs, and a green acid pool that bubbles and steams for about 6 s. A dud (shot before it swelled) only
        /// pops: a wet splash and a little vapour.
        /// </summary>
        public void BlightBlast(float3 p, float radius, bool dud)
        {
            Blast?.Invoke(p, dud ? .2f : .6f);
            float floor = GroundOr(p);
            if (dud)
            {
                BlightBurst(p);
                BlightAcid(p, .7f);
                return;
            }
            radius = math.max(.35f, radius);
            Emit(p + new float3(0, .06f, 0), float3.zero, radius * .25f, radius * 1.4f, .14f, new float3(.9f, 1f, .55f), Bile, .9f, true, 1.6f);
            // the caustic cloud: low, heavy puffs rolling out to the radius, sickly yellow-green going to grey
            int n = Mathf.Max(6, (int)(14 * Intensity));
            for (int k = 0; k < n; k++)
            {
                float a = k / (float)n * 6.283f + R() * .4f, s = .6f + R() * .6f;
                Emit(p + new float3(0, .04f, 0), new float3(math.cos(a) * s, .06f + R() * .08f, math.sin(a) * s) * radius * 1.3f, radius * .16f, radius * .42f, 2.2f + R() * 1.6f,
                    new float3(.66f, .74f, .3f), new float3(.5f, .54f, .42f), .5f, false, 0, 1.9f, .02f);
            }
            // acid flung out in arcs, landing as droplets
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - .5f, R() * .9f + .6f, R() - .5f) * radius * 2.2f;
                EmitDebris(p + new float3(0, .04f, 0), v, .008f + R() * .008f, 1f + R() * .6f, R() < .5f ? Bile : Pus, floor, -3.6f);
            }
            Emit(p + new float3(0, .02f, 0), float3.zero, radius * .3f, radius * 1.8f, .5f, Bile * .7f, BileDark, .45f, false, 0, 0, 0, Ring);
            Distortion(p, radius * 1.3f, .5f, .45f);
            GroundShock(p, radius * 1.3f, .55f);
            BlightSplat(p, radius * .55f);
            AddEmitter(new float3(p.x, floor + .01f, p.z), radius * .5f, 6f, EmitterAcid);
            ShakeAt(p, .13f);
        }

        /// <summary>One beat of an acid pool: a bubble popping somewhere on it and a thin, low caustic vapour.</summary>
        void AcidPoolTick(float3 p, float size, float vigour)
        {
            float a = R() * 6.283f, d = math.sqrt(R()) * size * .8f;
            var at = p + new float3(math.cos(a) * d, .005f, math.sin(a) * d);
            if (R() < .7f) Emit(at, new float3(0, .02f, 0), .006f + R() * .006f, .02f, .25f, new float3(.85f, 1f, .4f), Bile, .7f * vigour, true, .4f, 1f, 0, Ring);
            Emit(at + new float3(0, .01f, 0), Wind * .05f + new float3(0, .05f + R() * .04f, 0), size * .22f, size * .35f, 1.6f + R(),
                new float3(.62f, .72f, .3f), new float3(.5f, .55f, .42f), .24f * vigour, false, 0, .8f, .02f);
        }

        /// <summary>
        /// A Screamer's shriek (`shriek`): a heat-shimmer ring racing out over the frenzy radius, a ring of spores lifted
        /// off the ground behind it and grass-dust kicked outward, so the frenzied area is visible at a glance.
        /// </summary>
        public void BlightShriek(float3 p, float radius)
        {
            radius = math.max(.6f, radius);
            Distortion(p, radius, .7f, .6f);
            Emit(p + new float3(0, .03f, 0), float3.zero, radius * .1f, radius * 1.4f, .7f, Spore, BileDark, .55f, false, .3f, 0, 0, Ring);
            int n = Mathf.Max(8, (int)(18 * Intensity));
            for (int k = 0; k < n; k++)
            {
                float a = k / (float)n * 6.283f + R() * .2f;
                var dir = new float3(math.cos(a), 0, math.sin(a));
                // born as the ring passes their radius (it covers it in .7 s)
                float r0 = radius * (.35f + R() * .6f);
                emitDelay = r0 / radius * .5f;
                Emit(p + dir * r0 + new float3(0, .02f, 0), dir * .25f + new float3(0, .12f + R() * .1f, 0), .03f, .14f, 1.8f + R() * 1.2f,
                    Spore, new float3(.48f, .5f, .38f), .38f, false, 0, 1.2f, .04f);
            }
            emitDelay = 0;
            BlightSpores(p, 1.2f);
        }

        /// <summary>
        /// A Leaper's pounce (`pounce`): dust thrown back at take-off, and a heavier burst and a dust ring when it lands
        /// on the target about a third of a second later.
        /// </summary>
        public void BlightPounce(float3 from, float3 to, float flight = .32f)
        {
            var dir = math.normalizesafe(new float3(to.x - from.x, 0, to.z - from.z), new float3(1, 0, 0));
            DustKick(from, -dir, .7f);
            emitDelay = flight;
            DustKick(to, dir, 1.1f);
            Emit(to + new float3(0, .01f, 0), float3.zero, .05f, .5f, .45f, new float3(.42f, .38f, .3f), new float3(.5f, .47f, .4f), .4f, false, 0, 0, 0, Ring);
            emitDelay = 0;
        }

        /// <summary>
        /// A Colossus charge (`charge`): it tears off in a dust burst and leaves a trampled-dust trail along its run,
        /// each puff born as it passes, ending in a heavy burst at the end of the run.
        /// </summary>
        public void BlightCharge(float3 from, float3 to)
        {
            var d = new float3(to.x - from.x, 0, to.z - from.z);
            float len = math.length(d);
            var dir = len > 1e-3f ? d / len : new float3(1, 0, 0);
            var side = new float3(-dir.z, 0, dir.x);
            DustKick(from, -dir, 1.6f);
            float runTime = math.min(1.6f, len / 3.5f);
            int n = Mathf.Clamp((int)(len / .12f * Intensity), 3, 40);
            for (int k = 1; k <= n; k++)
            {
                float t = k / (float)n;
                emitDelay = t * runTime;
                var at = math.lerp(from, to, t);
                float y = GroundOr(at);
                for (int s = -1; s <= 1; s += 2)
                    Emit(new float3(at.x, y + .02f, at.z) + side * s * .1f, side * s * .18f + new float3(0, .08f + R() * .06f, 0) - dir * .1f, .06f, .2f, 1.6f + R() * 1.2f,
                        new float3(.44f, .4f, .32f), new float3(.55f, .52f, .45f), .34f, false, 0, 1.4f, .02f);
                if (R() < .4f)
                    EmitDebris(new float3(at.x, y + .02f, at.z), (side * (R() - .5f) - dir * .3f + new float3(0, 1f, 0)) * .5f, .01f + R() * .008f, 1.2f, new float3(.2f, .17f, .13f), y, -3.4f);
            }
            emitDelay = runTime;
            DustKick(to, dir, 1.8f);
            emitDelay = 0;
            ShakeAt(from, .1f);
        }

        /// <summary>
        /// A wall or defense broken by the swarm (`breach`): masonry and timber thrown out of the gap, a dust cloud
        /// rolling out of it and a few heavy blocks dropping at its foot.
        /// </summary>
        public void BlightBreach(float3 p)
        {
            float floor = GroundOr(p);
            int n = Mathf.Max(6, (int)(16 * Intensity));
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - .5f, R() * 1.1f + .5f, R() - .5f) * 1.2f;
                float g = .34f + R() * .16f;
                var c = R() < .25f ? new float3(.3f, .22f, .14f) : new float3(g, g * .97f, g * .92f);   // timber or masonry
                EmitDebris(p + new float3(0, .08f + R() * .06f, 0), v, .012f + R() * .016f, 2.2f + R(), c, floor, -3.2f);
            }
            for (int k = 0; k < 7; k++)
            {
                float a = k / 7f * 6.283f + R() * .5f;
                Emit(p + new float3(0, .05f, 0), new float3(math.cos(a) * .5f, .12f + R() * .1f, math.sin(a) * .5f), .1f, .36f, 2.6f + R() * 1.5f,
                    new float3(.56f, .53f, .47f), new float3(.64f, .62f, .58f), .48f, false, 0, 1.5f, .02f);
            }
            rubble.Add(InstanceData.TRS(MapSpace.W(new float3(p.x, floor + .012f, p.z)), R() * 6.28f, new float3(.05f, .025f, .04f), new float4(.42f, .4f, .37f, 0)), markClock);
            ShakeAt(p, .07f);
        }

        /// <summary>A Crawler hauling itself over a wall (`windup` climb): dirt and grit kicked off the wall top.</summary>
        public void BlightClimb(float3 wallTop, float delay)
        {
            float floor = GroundOr(wallTop);
            emitDelay = math.max(0f, delay);
            for (int k = 0; k < 4; k++)
                EmitDebris(wallTop + new float3((R() - .5f) * .06f, 0, (R() - .5f) * .06f), new float3(R() - .5f, R() * .3f, R() - .5f) * .4f, .005f + R() * .005f, 1f + R() * .5f,
                    new float3(.26f, .23f, .18f), floor, -3.4f);
            Emit(wallTop, new float3(0, -.04f, 0), .025f, .09f, 1.1f, new float3(.46f, .42f, .35f), new float3(.55f, .52f, .46f), .3f, false, 0, 1.6f, 0);
            emitDelay = 0;
        }

        /// <summary>
        /// A surge breaking toward the lines (`surge`): a low haze of dust and spores hanging over the mass at its rally
        /// point, thicker the more creatures move, drifting with the wind.
        /// </summary>
        public void BlightSurge(float3 p, int creatures)
        {
            float size = math.clamp(math.sqrt(math.max(creatures, 1)) * .18f, .5f, 3f);
            int n = Mathf.Clamp((int)(size * 6 * Intensity), 4, 22);
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f, d = math.sqrt(R()) * size;
                var at = p + new float3(math.cos(a) * d, 0, math.sin(a) * d);
                at.y = GroundOr(at) + .06f + R() * .12f;
                emitDelay = R() * 2.5f;
                bool spore = R() < .35f;
                Emit(at, Wind * .1f + new float3((R() - .5f) * .05f, .02f, (R() - .5f) * .05f), .25f + R() * .2f, .3f, 6f + R() * 4f,
                    spore ? Spore * .8f : new float3(.46f, .42f, .34f), new float3(.52f, .5f, .44f), spore ? .16f : .2f, false, 0, .6f, .005f);
            }
            emitDelay = 0;
        }

        /// <summary>
        /// Rot receding after its nest burned (`recede`): the rot dries out and flakes, pale crusts lifting off the
        /// ground and blowing away across its radius over several seconds.
        /// </summary>
        public void BlightRecede(float3 p, float radius)
        {
            radius = math.max(.5f, radius);
            int n = Mathf.Clamp((int)(radius * 10 * Intensity), 6, 40);
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f, d = math.sqrt(R()) * radius;
                var at = p + new float3(math.cos(a) * d, 0, math.sin(a) * d);
                at.y = GroundOr(at) + .01f;
                emitDelay = R() * 5f;
                // flakes: tiny pale crusts tumbling up and off downwind; and a faint drying dust
                Emit(at, Wind * .2f + new float3((R() - .5f) * .1f, .14f + R() * .12f, (R() - .5f) * .1f), .006f + R() * .006f, 0, 1.6f + R(),
                    new float3(.5f, .48f, .36f), new float3(.42f, .38f, .3f), .9f, false, 0, 1f, -.05f);
                if (R() < .4f)
                    Emit(at, Wind * .1f + new float3(0, .05f, 0), .08f, .25f, 2.5f + R() * 1.5f, new float3(.5f, .48f, .38f), new float3(.58f, .56f, .5f), .22f, false, 0, 1f, .02f);
            }
            emitDelay = 0;
        }

        /// <summary>Dust thrown up by a heavy footfall or a leap: a burst of puffs and grit, pushed along dir.</summary>
        void DustKick(float3 p, float3 dir, float scale)
        {
            float floor = GroundOr(p);
            for (int k = 0; k < 4; k++)
                Emit(new float3(p.x, floor + .02f, p.z), (dir * .35f + new float3(R() - .5f, .25f + R() * .2f, R() - .5f) * .3f) * scale, .05f * scale, .2f * scale, 1.3f + R(),
                    new float3(.44f, .4f, .32f), new float3(.55f, .52f, .45f), .38f, false, 0, 1.8f, .02f);
            for (int k = 0; k < 3; k++)
                EmitDebris(new float3(p.x, floor + .02f, p.z), (dir * .3f + new float3(R() - .5f, .8f + R() * .5f, R() - .5f) * .4f) * scale, .006f + R() * .006f, .9f, new float3(.22f, .19f, .14f), floor, -3.4f);
        }
    }
}
