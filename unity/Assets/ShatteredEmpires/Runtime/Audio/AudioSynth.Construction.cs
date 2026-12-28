using System;
using System.Collections.Generic;
using UnityEngine;

namespace SE.Runtime.Audio
{
    /// <summary>
    /// fixall (2026-12-26): building-site cues, synthesized once at start-up (own synthesis, no recordings), registered only
    /// where no recorded take of the same name exists. Played quietly from the pooled 3D voices by
    /// <see cref="AudioDirector.Construction"/> for the near building sites (CityRenderer.Construction.cs ConstructionFx):
    /// - "cn_dig": an excavator bucket biting into soil (a scrape and a dull thud, a little hydraulic whine);
    /// - "cn_hammer": a few hammer blows on timber or a steel pin, each a short knock with a ring;
    /// - "cn_weld": an arc welder (a buzzing crackle that flares and settles);
    /// - "cn_crane": a crane winch hoisting (a geared motor whine rising, a chain's clinks);
    /// - "cn_done": a structure finished (scaffold tubes clanking down onto a stack, then a short two-note chime).
    /// </summary>
    public static partial class AudioSynth
    {
        public static void FillConstructionCues(Dictionary<string, AudioClip[]> shots)
        {
            if (!shots.ContainsKey("cn_dig")) shots["cn_dig"] = Variants(3, v => Dig(v));
            if (!shots.ContainsKey("cn_hammer")) shots["cn_hammer"] = Variants(4, v => Hammer(v));
            if (!shots.ContainsKey("cn_weld")) shots["cn_weld"] = Variants(3, v => SiteWeld(v));
            if (!shots.ContainsKey("cn_crane")) shots["cn_crane"] = Variants(2, v => Crane(v));
            if (!shots.ContainsKey("cn_done")) shots["cn_done"] = Variants(2, v => Done(v));
            // fb/buildfeel (2026-12-28): your placement settling, and a turret waking on completion
            if (!shots.ContainsKey("cn_place")) shots["cn_place"] = Variants(3, v => Place(v));
            if (!shots.ContainsKey("cn_alive")) shots["cn_alive"] = Variants(2, v => Alive(v));
        }

        static float Env(float t, float attack, float decay) => t < attack ? t / attack : (float)Math.Exp(-(t - attack) / decay);

        /// <summary>The bucket scraping through soil and grit, a dull thud as it bites, the hydraulics whining under it.</summary>
        static float[] Dig(int variant)
        {
            rng = new System.Random(5100 + variant * 31);
            int n = (int)(1.3f * Rate);
            var d = new float[n];
            var scrape = new float[n]; for (int i = 0; i < n; i++) scrape[i] = R();
            var rumble = (float[])scrape.Clone();
            LowPass(scrape, 2400f); HighPass(scrape, 350f);
            LowPass(rumble, 140f);
            float bite = .32f + variant * .07f, whineHz = 210f + variant * 25f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                // the scrape swells over the bite, grainy (gravel ticks ride on it)
                float sw = (float)Math.Sin(Math.PI * Math.Min(1, t / 1.15f));
                float grit = rng.NextDouble() < .004 ? R() * .8f : 0f;
                float s = (scrape[i] * .55f + grit) * sw * (.6f + .4f * (float)Math.Sin(t * 23f + variant));
                float thud = t > bite ? rumble[i] * 6f * Env(t - bite, .006f, .09f) + (float)Math.Sin(2 * Math.PI * 62 * (t - bite)) * Env(t - bite, .004f, .07f) * .7f : 0f;
                float whine = (float)Math.Sin(2 * Math.PI * whineHz * t * (1 + .06f * t)) * .07f * sw;
                d[i] = s + thud + whine;
            }
            Reverb(d, .12f, .6f);
            Fade(d, .15f);
            return d;
        }

        /// <summary>Two to four hammer blows a little apart: a sharp knock with a woody or steely ring.</summary>
        static float[] Hammer(int variant)
        {
            rng = new System.Random(5200 + variant * 37);
            int blows = 2 + variant % 3;
            float gap = .34f + variant * .04f;
            int n = (int)((blows * gap + .5f) * Rate);
            var d = new float[n];
            bool steel = variant % 2 == 1;
            float ringHz = steel ? 1850f + variant * 120f : 620f + variant * 60f;
            var click = new float[n]; for (int i = 0; i < n; i++) click[i] = R();
            HighPass(click, 1500f);
            for (int b = 0; b < blows; b++)
            {
                int s0 = (int)((b * gap + (float)rng.NextDouble() * .04f) * Rate);
                float k = .75f + (float)rng.NextDouble() * .25f;
                for (int i = s0; i < n; i++)
                {
                    float t = (i - s0) / (float)Rate;
                    if (t > .35f) break;
                    float knock = click[i] * Env(t, .0005f, .006f) * 1.2f;
                    float body = (float)Math.Sin(2 * Math.PI * (steel ? 240 : 160) * t) * Env(t, .001f, .025f) * .8f;
                    float ring = (float)Math.Sin(2 * Math.PI * ringHz * t) * Env(t, .001f, steel ? .09f : .03f) * (steel ? .45f : .3f);
                    d[i] += (knock + body + ring) * k;
                }
            }
            Reverb(d, .16f, .62f);
            Fade(d, .08f);
            return d;
        }

        /// <summary>An arc welder: a mains-hum buzz under a dense frying crackle that flares and settles.</summary>
        static float[] SiteWeld(int variant)
        {
            rng = new System.Random(5300 + variant * 41);
            int n = (int)(1.1f * Rate);
            var d = new float[n];
            var fry = new float[n]; for (int i = 0; i < n; i++) fry[i] = R();
            HighPass(fry, 2600f);
            float pop = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float on = Math.Min(1f, t / .03f) * Math.Min(1f, (1.08f - t) / .06f);
                if (rng.NextDouble() < .02) pop = R();
                pop *= .985f;
                float crackle = fry[i] * (.35f + .65f * Math.Abs(pop));
                float hum = (float)(Math.Sin(2 * Math.PI * 100 * t) + .4 * Math.Sin(2 * Math.PI * 200 * t)) * .12f;
                float flare = .8f + .2f * (float)Math.Sin(t * 9f + variant * 2f);
                d[i] = (crackle * .8f + hum) * on * flare;
            }
            Fade(d, .06f);
            return d;
        }

        /// <summary>A crane winch: a geared electric motor winding up, a chain clinking over the sheave, a soft brake clunk.</summary>
        static float[] Crane(int variant)
        {
            rng = new System.Random(5400 + variant * 43);
            int n = (int)(2.4f * Rate);
            var d = new float[n];
            var noise = new float[n]; for (int i = 0; i < n; i++) noise[i] = R();
            LowPass(noise, 900f);
            float baseHz = 92f + variant * 14f, phase = 0, phase2 = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float spin = Math.Min(1f, t / .5f) * Math.Min(1f, Math.Max(0f, (2.05f - t) / .35f));
                float hz = baseHz * (.7f + .3f * spin);
                phase += 2 * (float)Math.PI * hz / Rate; phase2 += 2 * (float)Math.PI * hz * 4.02f / Rate;
                float motor = ((float)Math.Sin(phase) * .5f + (float)Math.Sin(phase2) * .18f + noise[i] * .35f) * spin;
                // the chain: a link clinks every so often while it runs
                float link = 0;
                float lt = t % (.16f - .03f * spin);
                if (spin > .3f) link = (float)Math.Sin(2 * Math.PI * 2900 * lt) * Env(lt, .0004f, .012f) * .22f;
                float brake = t > 2.08f ? (float)Math.Sin(2 * Math.PI * 70 * (t - 2.08f)) * Env(t - 2.08f, .002f, .05f) * .6f : 0f;
                d[i] = motor * .55f + link + brake;
            }
            Reverb(d, .14f, .66f);
            Fade(d, .2f);
            return d;
        }

        /// <summary>A structure finished: scaffold tubes clanking onto a stack, then a short, bright two-note chime.</summary>
        static float[] Done(int variant)
        {
            rng = new System.Random(5500 + variant * 47);
            int n = (int)(2.2f * Rate);
            var d = new float[n];
            // tubes: five or six hollow metallic clanks, tumbling closer together
            float at = .02f;
            for (int c = 0; c < 6; c++)
            {
                int s0 = (int)(at * Rate);
                float hz = 900f + (float)rng.NextDouble() * 700f, k = 1f - c * .1f;
                for (int i = s0; i < n; i++)
                {
                    float t = (i - s0) / (float)Rate;
                    if (t > .4f) break;
                    d[i] += ((float)Math.Sin(2 * Math.PI * hz * t) + .5f * (float)Math.Sin(2 * Math.PI * hz * 2.76f * t)) * Env(t, .0008f, .07f) * .35f * k
                          + R() * Env(t, .0005f, .004f) * .3f * k;
                }
                at += .09f + (float)rng.NextDouble() * .07f - c * .008f;
            }
            // the chime: a rising fourth, soft bell partials
            float n1 = variant == 0 ? 784f : 698f, n2 = n1 * 4f / 3f;
            for (int k2 = 0; k2 < 2; k2++)
            {
                float hz = k2 == 0 ? n1 : n2;
                int s0 = (int)((.85f + k2 * .2f) * Rate);
                for (int i = s0; i < n; i++)
                {
                    float t = (i - s0) / (float)Rate;
                    d[i] += ((float)Math.Sin(2 * Math.PI * hz * t) + .35f * (float)Math.Sin(2 * Math.PI * hz * 2.01f * t) + .12f * (float)Math.Sin(2 * Math.PI * hz * 3.98f * t))
                          * Env(t, .004f, .45f) * .3f;
                }
            }
            Reverb(d, .22f, .72f);
            Fade(d, .25f);
            return d;
        }

        /// <summary>fb/buildfeel: a structure placed: a soft heavy thud into earth (stakes and a slab set down), a short wooden
        /// knock and a quiet, low two-tick confirm.</summary>
        static float[] Place(int variant)
        {
            rng = new System.Random(5600 + variant * 53);
            int n = (int)(.75f * Rate);
            var d = new float[n];
            var body = new float[n]; for (int i = 0; i < n; i++) body[i] = R();
            var grit = (float[])body.Clone();
            LowPass(body, 180f + variant * 20f);
            LowPass(grit, 3000f); HighPass(grit, 600f);
            float knock = .05f + variant * .015f, kHz = 420f + variant * 60f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float thud = body[i] * 9f * Env(t, .004f, .11f) + (float)Math.Sin(2 * Math.PI * (58f + variant * 4f) * t) * Env(t, .003f, .09f) * .8f;
                float dust = grit[i] * .25f * Env(t, .01f, .16f);
                float wood = t > knock ? (float)Math.Sin(2 * Math.PI * kHz * (t - knock)) * Env(t - knock, .0008f, .03f) * .35f : 0f;
                float tick = 0f;
                for (int k = 0; k < 2; k++) { float t0 = .2f + k * .09f; if (t > t0) tick += (float)Math.Sin(2 * Math.PI * (k == 0 ? 1180f : 1570f) * (t - t0)) * Env(t - t0, .001f, .035f) * .11f; }
                d[i] = thud + dust + wood + tick;
            }
            Reverb(d, .12f, .5f);
            Fade(d, .12f);
            return d;
        }

        /// <summary>fb/buildfeel: a turret coming alive: the traverse motor spinning up and down twice, then the gun's bolt racked.</summary>
        static float[] Alive(int variant)
        {
            rng = new System.Random(5700 + variant * 59);
            int n = (int)(2.2f * Rate);
            var d = new float[n];
            var hiss = new float[n]; for (int i = 0; i < n; i++) hiss[i] = R();
            LowPass(hiss, 1800f);
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                // two traverse runs (.1-.8 s, .9-1.6 s): a geared whine rising and falling, with a gear-tooth buzz
                float run = 0f, f = 0f;
                for (int k = 0; k < 2; k++) { float t0 = .1f + k * .8f, u = (t - t0) / .7f; if (u > 0 && u < 1) { run = (float)Math.Sin(Math.PI * u); f = 160f + 260f * run; } }
                phase += 2 * Math.PI * f / Rate;
                float whine = ((float)Math.Sin(phase) + .4f * (float)Math.Sin(phase * 3.01)) * run * .16f + hiss[i] * run * .05f;
                float bolt = 0f;
                for (int k = 0; k < 2; k++)
                {
                    float t0 = 1.75f + k * .14f;
                    if (t > t0) bolt += ((float)Math.Sin(2 * Math.PI * (k == 0 ? 1900f : 1300f) * (t - t0)) + R() * .6f) * Env(t - t0, .0005f, .02f) * .45f;
                }
                d[i] = whine + bolt;
            }
            Reverb(d, .1f, .4f);
            Fade(d, .15f);
            return d;
        }

    }
}
