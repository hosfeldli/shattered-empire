using System;
using System.Collections.Generic;
using UnityEngine;

namespace SE.Runtime.Audio
{
    /// <summary>
    /// World round 3 (2026-12-12) battle-feel cues, synthesized once at start-up and registered only where no recorded
    /// take exists (a fresh clone without the git-ignored recordings, or cues the recordings never had):
    /// - "crack": the supersonic crack of rounds passing close over a pinned squad (an N-wave snap, a thin whip tail);
    /// - "collapse_crack" and "collapse_settle": the first and last stages of a building coming down (structural
    ///   failure before the rumble, then debris trickling and settling after it);
    /// - the "fire" bed: a crackling fire (pops and spits over a low roar) for burning wrecks and buildings.
    /// </summary>
    public static partial class AudioSynth
    {
        public static void FillWorldCues(Dictionary<string, AudioClip[]> shots, Dictionary<string, AudioClip> loops)
        {
            if (!shots.ContainsKey("crack")) shots["crack"] = Variants(4, v => Crack(v));
            if (!shots.ContainsKey("collapse_crack")) shots["collapse_crack"] = Variants(2, v => StructuralCrack(v));
            if (!shots.ContainsKey("collapse_settle")) shots["collapse_settle"] = Variants(2, v => Settle(v));
            if (!shots.ContainsKey("collapse")) shots["collapse"] = Variants(2, v => Collapse(v));
            if (!loops.ContainsKey("fire")) loops["fire"] = FireCrackle();
        }

        /// <summary>A bullet's sonic boom passing within a few metres: a sharp N-wave (rise, linear fall, rise), then a short whip.</summary>
        static float[] Crack(int variant)
        {
            rng = new System.Random(2200 + variant * 17);
            int n = (int)(.16f * Rate);
            var d = new float[n];
            float wave = .0009f + variant * .00015f;                      // N-wave length ~1 ms
            var hiss = new float[n];
            for (int i = 0; i < n; i++) hiss[i] = R();
            HighPass(hiss, 3500f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float nw = t < wave ? 1f - 2f * t / wave : 0f;                 // +1 down to -1 across the wave
                float snap = t < wave * 1.15f ? nw : 0f;
                float whip = hiss[i] * (float)Math.Exp(-t / .012f) * .55f;    // the thin tail of the passing round
                float thump = (float)(Math.Sin(2 * Math.PI * 180 * t) * Math.Exp(-t / .01f)) * .25f;
                d[i] = snap * 1.6f + whip + thump;
            }
            Reverb(d, .18f, .7f);
            Fade(d, .03f);
            return d;
        }

        /// <summary>Structural failure: a deep wooden-concrete crack, a groaning creak, then the first slabs letting go.</summary>
        static float[] StructuralCrack(int variant)
        {
            rng = new System.Random(2300 + variant * 23);
            int n = (int)(1.6f * Rate);
            var d = new float[n];
            var noise = new float[n];
            for (int i = 0; i < n; i++) noise[i] = R();
            var crackle = (float[])noise.Clone();
            HighPass(crackle, 900f);
            LowPass(noise, 300f);
            float groanHz = 55f + variant * 9f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float crack = crackle[i] * (float)Math.Exp(-t / .05f) * 1.4f;
                // splintering: a cluster of sharp ticks in the first 0.4 s
                float ticks = rng.NextDouble() < .006 * Math.Exp(-t / .4) ? R() * 1.2f : 0f;
                float groan = (float)(Math.Sin(2 * Math.PI * groanHz * t * (1 + .25f * t)) * Math.Sin(Math.PI * Math.Min(1, t / 1.3f))) * .45f;
                float give = noise[i] * (float)(Math.Exp(-Math.Abs(t - 1.1f) / .2f)) * .9f;
                d[i] = crack + ticks + groan + give;
            }
            Reverb(d, .4f, .84f);
            Fade(d, .2f);
            return d;
        }

        /// <summary>After the fall: masonry and glass trickling down and settling, sparser and quieter over a few seconds.</summary>
        static float[] Settle(int variant)
        {
            rng = new System.Random(2400 + variant * 29);
            int n = (int)(4f * Rate);
            var d = new float[n];
            var r = new System.Random(2450 + variant);
            int pieces = 90;
            for (int k = 0; k < pieces; k++)
            {
                float t0 = (float)Math.Pow(r.NextDouble(), 1.8) * 3.4f;            // most early, a few late
                int at = (int)(t0 * Rate);
                float amp = (float)(.15 + r.NextDouble() * .6) * (float)Math.Exp(-t0 / 1.6f);
                float hz = 900f + (float)r.NextDouble() * 2600f;                  // stone clicks; a few glass tinkles higher
                bool glass = r.NextDouble() < .12;
                if (glass) hz *= 2.2f;
                int len = (int)((glass ? .06f : .025f) * Rate);
                for (int i = 0; i < len && at + i < n; i++)
                {
                    float t = i / (float)Rate;
                    d[at + i] += (float)(Math.Sin(2 * Math.PI * hz * t) * Math.Exp(-t / (glass ? .015f : .006f))) * amp + R() * amp * .4f * (float)Math.Exp(-t / .004f);
                }
            }
            // a dusty low rumble dying away under it
            var low = new float[n];
            for (int i = 0; i < n; i++) low[i] = R();
            LowPass(low, 140f);
            for (int i = 0; i < n; i++) d[i] += low[i] * 2.5f * (float)Math.Exp(-i / (float)Rate / 1.1f);
            Reverb(d, .38f, .82f);
            Fade(d, .5f);
            return d;
        }

        /// <summary>A burning fire: a low wind-like roar, irregular pops and spits, and the hiss of sap and fuel.</summary>
        static AudioClip FireCrackle()
        {
            rng = new System.Random(2500);
            const float seconds = 6f;
            int n = (int)(seconds * Rate);
            var roar = NoiseBed(seconds, 220f, 30f);
            var hiss = NoiseBed(seconds, 0, 4000f);
            var d = new float[n];
            var r = new System.Random(2501);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                float swell = .7f + .3f * (float)(Math.Sin(t * 1.7) * Math.Sin(t * .63 + 1.1));
                d[i] = roar[i] * 1.8f * swell + hiss[i] * .06f * swell;
            }
            // pops: short damped bursts, clustered
            for (int k = 0; k < 260; k++)
            {
                int at = (int)(r.NextDouble() * (n - Rate * .05f));
                float amp = (float)Math.Pow(r.NextDouble(), 2.2) * 1.2f;
                int len = (int)(.008f * Rate + r.NextDouble() * .02f * Rate);
                float hz = 1200f + (float)r.NextDouble() * 3000f;
                for (int i = 0; i < len; i++)
                {
                    float t = i / (float)Rate;
                    d[at + i] += (R() * .7f + (float)Math.Sin(2 * Math.PI * hz * t) * .3f) * amp * (float)Math.Exp(-t / .003f);
                }
            }
            return Clip("fire_crackle", Seam(d, .25f), true);
        }
    }
}
