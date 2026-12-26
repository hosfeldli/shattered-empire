using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// The Mire hurt (blightfx lane, 2026-12-22; Round 3 "Blight look" part A): the particles and marks of damage and fire
    /// on the swarm, all pooled (the shared particle rings and one more FadingMarks ring for tar stains). Positions are map
    /// space (x, height, z), on the heap's top where there is one; scale grows with the zoom so it reads at operational
    /// distance. The slick's own reaction (craters, lanes, collapses, scorch, flashes) is drawn by SE/MireSlick from
    /// SE.Runtime.Horde.MireWounds; the bodies' (husks, burning, the fire line's wall) by MireBodies.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        static readonly float3 TarWet = new float3(.09f, .075f, .06f);   // Tar: EffectsRenderer.MireAir.cs
        static readonly float3 OilSmoke = new float3(.07f, .065f, .06f), OilSmokeFar = new float3(.24f, .23f, .22f);
        const int MaxTarStains = 900;
        const float TarStainHold = 42f, TarStainFade = 22f;
        FadingMarks tarStains;

        void EnsureTarStains()
        {
            if (tarStains != null || craterMaterial == null) return;
            tarStains = new FadingMarks(FadingMarks.NewBatch(craterQuad, craterMaterial, MaxTarStains, false), MaxTarStains, TarStainHold, TarStainFade, sink: false);
        }

        /// <summary>A dark stain of ichor and tar where a creature died (fades over about a minute).</summary>
        public void MireTarStain(float3 p, float size, bool burnt = false)
        {
            EnsureTarStains();
            if (tarStains == null) return;
            float y = GroundOr(p);
            float3 c = burnt ? new float3(.06f, .05f, .045f) : new float3(.1f + R() * .04f, .12f, .05f);
            var d = InstanceData.TRS(MapSpace.W(new float3(p.x, y, p.z)) + new float3(0, .008f, 0), R() * 6.28f,
                new float3(size * 2f, 1, size * 2f * (.6f + R() * .6f)) * MarkScale, MarkColor(c, .75f + R() * .15f));
            tarStains.Add(d, markClock);
        }

        /// <summary>
        /// A round landing on the mass: a wet puff of tar and ichor, droplets flung up, and by weapon a spark (kind 0 machine
        /// gun: hot yellow sparks, many small; 1 cannon or shell: an orange flare and a bigger splash; 3 rifle: a small pale spark).
        /// </summary>
        public void MireHitPuff(float3 p, int kind, float scale)
        {
            float floor = p.y - .01f;
            bool big = kind == 1;
            float s = scale * (big ? 1.8f : 1f);
            Emit(p + new float3(0, .01f, 0), new float3(0, .05f, 0), .018f * s, .05f * s, .35f + R() * .2f, TarWet, Tar, .75f, false, 0, 2.5f, .02f);
            int n = big ? 7 : kind == 0 ? 3 : 2;
            for (int k = 0; k < n; k++)
            {
                var v = new float3(R() - .5f, .7f + R() * .8f, R() - .5f) * .45f * s;
                EmitDebris(p + new float3(0, .01f, 0), v, (.004f + R() * .004f) * s, .5f + R() * .4f, R() < .4f ? BileDark : Tar, floor, -3.6f);
            }
            float3 hot = kind == 0 ? new float3(1f, .86f, .5f) : big ? new float3(1f, .6f, .25f) : new float3(1f, .95f, .85f);
            int sparks = kind == 0 ? 2 : big ? 3 : 1;
            for (int k = 0; k < sparks; k++)
            {
                var v = new float3(R() - .5f, .6f + R() * .6f, R() - .5f) * .7f * s;
                Emit(p + new float3(0, .012f, 0), v, .0025f * s, 0, .12f + R() * .08f, hot, new float3(1f, .45f, .1f), 1f, true, 2.4f, 1f, -1f, Streak, default, true);
            }
            if (big) Emit(p + new float3(0, .02f, 0), float3.zero, .03f * s, .06f * s, .12f, new float3(1f, .7f, .35f), new float3(1f, .4f, .1f), .8f, true, 2f);
        }

        /// <summary>A shell or bomb blowing a hole in the mass (radius in map units): tar and bodies' remains thrown out in a ring, a wet shock ring.</summary>
        public void MireCraterBlast(float3 p, float radius, float scale)
        {
            float floor = GroundOr(p);
            int n = Mathf.Max(8, (int)(22 * Intensity));
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f;
                var v = new float3(math.cos(a), .55f + R() * .9f, math.sin(a)) * (.6f + R() * .8f) * math.max(.5f, radius) * 1.6f;
                EmitDebris(p + new float3(math.cos(a) * radius * .3f, .03f, math.sin(a) * radius * .3f), v, (.008f + R() * .012f) * math.max(1f, scale * .7f), .9f + R() * .7f,
                    R() < .3f ? Bruise * .6f : R() < .5f ? BileDark : Tar, floor, -3.4f);
            }
            // a sheet of tar spray in a crown
            for (int k = 0; k < 10; k++)
            {
                float a = k / 10f * 6.283f + R() * .4f;
                Emit(p + new float3(0, .04f, 0), new float3(math.cos(a), .9f + R() * .5f, math.sin(a)) * radius * .9f, .03f * scale, .09f * scale, .45f + R() * .25f,
                    TarWet, Tar, .8f, false, 0, 2.2f, -1.2f);
            }
            Emit(p + new float3(0, .02f, 0), float3.zero, radius * .4f, radius * 1.4f, .5f, BileDark * .6f, Tar, .45f, false, 0, 0, 0, Ring);
            for (int k = 0; k < 3; k++)
                MireTarStain(p + new float3((R() - .5f) * radius, 0, (R() - .5f) * radius), radius * (.35f + R() * .3f));
        }

        /// <summary>A pile slumping: a spray of tar and bodies' remains rolling outward round its foot, dust.</summary>
        public void MireCollapse(float3 p, float radius, float amp, float scale)
        {
            float floor = GroundOr(p);
            int n = Mathf.Max(6, (int)(16 * Intensity * amp));
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f;
                var v = new float3(math.cos(a), .25f + R() * .5f, math.sin(a)) * (.5f + R() * .6f) * radius;
                EmitDebris(p + new float3(math.cos(a) * radius * .4f, .1f + R() * .15f, math.sin(a) * radius * .4f), v, (.01f + R() * .01f) * scale, 1.1f + R() * .6f, R() < .5f ? Tar : BileDark, floor, -3.2f);
            }
            for (int k = 0; k < 6; k++)
            {
                float a = k / 6f * 6.283f + R();
                Emit(p + new float3(math.cos(a) * radius * .7f, .02f, math.sin(a) * radius * .7f), new float3(math.cos(a), .15f, math.sin(a)) * radius * .4f,
                    .08f * scale, .3f * scale, 1.4f + R(), new float3(.3f, .27f, .22f), new float3(.45f, .43f, .4f), .35f, false, 0, 1.6f, .02f);
            }
            ShakeAt(p, .05f * amp);
        }

        /// <summary>
        /// A burning hex of the mass (call a few times a second each): a churning wall of burning bodies' flames, embers and a
        /// column of oily smoke that thickens with the kill rate (creatures a second burning there).
        /// </summary>
        public void MireFireColumn(float3 p, float radius, float rate, float scale)
        {
            float y = GroundOr(p);
            float k = math.saturate(rate / 60f);
            int tongues = Mathf.Max(1, (int)((2 + 4 * k) * Intensity));
            for (int i = 0; i < tongues; i++)
            {
                float a = R() * 6.283f, r = radius * math.sqrt(R());
                var at = new float3(p.x + math.cos(a) * r, y, p.z + math.sin(a) * r);
                if (GroundAt != null) at.y = GroundAt(at.x, at.z);
                float s = (.05f + R() * .05f) * (.7f + .6f * k) * scale;
                // fb/flames: a layered flame volume (alpha body, half-strength core: many overlapping still must not wash the front out)
                if (FlameLook) { FlameVolume(at + new float3(0, .01f, 0), s * 1.25f, k, new float3(Wind.x * .05f, .16f + R() * .12f, Wind.z * .05f), .35f + R() * .3f, false, .5f); continue; }
                EmitFlipbook(at + new float3(0, .01f, 0), new float3(Wind.x * .05f, .16f + R() * .12f, Wind.z * .05f), s * 1.3f, -.01f, .35f + R() * .3f, FlameHot, FlameDeep, .7f, .35f, .5f, .03f);   // mirepolish: hot orange, not the pale core (many overlapping washed the front out)
            }
            if (R() < .7f)
            {
                var ev = new float3(R() - .5f, 1.2f + R(), R() - .5f) * .3f;
                Emit(new float3(p.x + (R() - .5f) * radius, y + .04f, p.z + (R() - .5f) * radius), ev, .0035f, 0, 1.1f + R(), new float3(1f, .6f, .2f), new float3(.8f, .2f, .05f), 1f, true, 2f, .3f, .2f, Streak, default, true);
            }
            // the smoke column: dark, oily and rising high; denser and wider the more burn there
            int puffs = R() < .35f + .65f * k ? (k > .6f ? 2 : 1) : 0;
            for (int i = 0; i < puffs; i++)
            {
                float g = R() * .04f;
                float s = radius * (.35f + .35f * k) * math.max(1f, scale * .6f);
                Emit(new float3(p.x + (R() - .5f) * radius * .7f, y + .12f + R() * .08f, p.z + (R() - .5f) * radius * .7f), Wind * .07f + new float3((R() - .5f) * .04f, .26f + .14f * k, (R() - .5f) * .04f),
                    s, s * (1.6f + k), 3.6f + 2.2f * k + R(), OilSmoke + g, OilSmokeFar + g, .28f + .22f * k, false, 0, .3f, .06f + .04f * k);
            }
            if (k > .3f && R() < .05f) Distortion(new float3(p.x, y + .25f, p.z), radius * 1.3f, .6f, .25f * k);
        }

        /// <summary>Scorched slick steaming (call now and then): a pale wisp rising and drifting.</summary>
        public void MireSteam(float3 p, float radius, float strength)
        {
            float g = R() * .06f;
            Emit(new float3(p.x + (R() - .5f) * radius, p.y + .02f, p.z + (R() - .5f) * radius), Wind * .1f + new float3(0, .12f + R() * .08f, 0),
                radius * .18f, radius * .5f, 1.6f + R() * 1.2f, new float3(.62f + g, .62f + g, .6f + g), new float3(.72f, .72f, .72f), .2f * strength, false, 0, .6f, .04f);
        }

        /// <summary>The ground cracking and lifting in a ring over the Worm's coming eruption (s 0..1 how near): dust and lifted clods round the ring.</summary>
        public void WormSurfacing(float3 p, float radius, float s, float scale)
        {
            float floor = GroundOr(p);
            int n = Mathf.Max(1, (int)((1 + 4 * s) * Intensity));
            for (int k = 0; k < n; k++)
            {
                float a = R() * 6.283f, r = radius * (.62f + R() * .2f);
                var at = new float3(p.x + math.cos(a) * r, floor, p.z + math.sin(a) * r);
                if (GroundAt != null) at.y = GroundAt(at.x, at.z);
                var v = new float3(math.cos(a) * .2f, .4f + R() * .9f * s, math.sin(a) * .2f) * (.5f + s);
                float gr = .17f + R() * .07f;
                EmitDebris(at + new float3(0, .01f, 0), v, (.008f + R() * .012f) * scale, .8f + R() * .5f, new float3(gr, gr * .85f, gr * .7f), at.y, -3.2f);
                if (R() < .6f)
                    Emit(at + new float3(0, .02f, 0), new float3(math.cos(a) * .05f, .12f + .1f * s, math.sin(a) * .05f), .05f * scale, .22f * scale, 1.6f + R(),
                        new float3(.42f, .38f, .31f), new float3(.56f, .53f, .47f), .4f, false, 0, 1.4f, .03f);
            }
            if (R() < .2f + .3f * s) Emit(p + new float3(0, .02f, 0), float3.zero, radius * .5f, radius * .4f, .4f, Tar, Tar, .35f * s, false, 0, 0, 0, Ring);
            ShakeAt(p, (.02f + .07f * s * s));
        }

        /// <summary>The cracks of the ground over a Worm's eruption to come: dark radial fissures (once, as it starts to heave).</summary>
        public void WormCracks(float3 p, float radius)
        {
            EnsureTarStains();
            if (tarStains == null) return;
            float y = GroundOr(p);
            for (int k = 0; k < 11; k++)
            {
                float a = k / 11f * 6.283f + R() * .4f, r = radius * (.45f + R() * .35f);
                var at = new float3(p.x + math.cos(a) * r, y, p.z + math.sin(a) * r);
                if (GroundAt != null) at.y = GroundAt(at.x, at.z);
                // a long thin mark along the radius (Unity yaw of a map direction (dx, dz) is atan2(dx, -dz))
                float yaw = math.atan2(math.cos(a), -math.sin(a));
                var d = InstanceData.TRS(MapSpace.W(at) + new float3(0, .009f, 0), yaw, new float3(radius * (.08f + R() * .05f), 1, radius * (.55f + R() * .35f)) * MarkScale,
                    MarkColor(new float3(.05f, .04f, .035f), .85f));
                tarStains.Add(d, markClock);
            }
        }

        /// <summary>The Worm's weak point: sparks and a hot halo off the pulsing core (map point, pulse 0..1).</summary>
        public void WormCore(float3 p, float pulse, float scale)
        {
            Emit(p, new float3(0, .03f, 0), .05f * scale * (1f + pulse), .03f * scale, .16f, new float3(1f, .55f, .18f), new float3(1f, .3f, .05f), .45f + .35f * pulse, true, 1.6f);
            if (R() < .6f)
            {
                var v = new float3(R() - .5f, .8f + R(), R() - .5f) * .3f;
                Emit(p, v, .003f * scale, 0, .6f + R() * .5f, new float3(1f, .7f, .3f), new float3(.9f, .25f, .05f), 1f, true, 2f, .4f, .1f, Streak, default, true);
            }
        }

        /// <summary>A Spore Spire's tip swelling before it fires (s 0..1): a hot glow at the mouth, sparks and a drip of tar.</summary>
        public void SpireTip(float3 p, float s, float scale)
        {
            Emit(p, new float3(0, .02f, 0), (.03f + .05f * s) * scale, .02f * scale, .12f, new float3(1f, .62f, .22f), new float3(1f, .35f, .08f), .35f + .5f * s, true, 1.8f);
            if (R() < s)
            {
                var v = new float3(R() - .5f, .4f + R() * .5f, R() - .5f) * .25f;
                Emit(p, v, .0025f * scale, 0, .4f + R() * .4f, new float3(1f, .75f, .35f), new float3(.9f, .3f, .05f), 1f, true, 2f, .4f, -.4f, Streak, default, true);
            }
        }

        void UpdateBlightFx() => tarStains?.Refresh(markClock);
        void DrawBlightFx(WrapImages images) => tarStains?.Draw(images);
        void ClearBlightFx() => tarStains?.Clear();
        void DisposeBlightFx() { tarStains?.Dispose(); tarStains = null; }
    }
}
