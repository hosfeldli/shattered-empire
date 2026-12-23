using System;
using UnityEngine;

namespace SE.Runtime.Audio
{
    public static partial class AudioSynth
    {
        /// <summary>
        /// 2026-12-23 (repair drone team, no recording in the repo): a short burst of arc welding, ~0.8 s of crackling
        /// broadband hiss over a 100 Hz mains hum, with random pops. Played while a repair drone welds.
        /// </summary>
        public static AudioClip Weld(int variant)
        {
            rng = new System.Random(5200 + variant * 17);
            float seconds = .8f + variant * .1f;
            int n = (int)(seconds * Rate);
            var d = new float[n];
            var hiss = new float[n];
            for (int i = 0; i < n; i++) hiss[i] = R();
            HighPass(hiss, 2200f);
            float pop = 0f;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                if (rng.NextDouble() < .0012) pop = 1f;
                pop *= .9985f;
                float flutter = .55f + .45f * (float)Math.Sin(2 * Math.PI * 7.3 * t + variant) * (float)Math.Sin(2 * Math.PI * 2.1 * t);
                float hum = (float)Math.Sin(2 * Math.PI * 100 * t) * .18f + (float)Math.Sin(2 * Math.PI * 200 * t) * .08f;
                float env = Math.Min(1f, t / .03f) * Math.Min(1f, (seconds - t) / .12f);
                d[i] = env * (hiss[i] * (flutter + pop * 1.6f) * .7f + hum);
            }
            LowPass(d, 7000f);
            return Clip("weld" + variant, d, false);
        }

        /// <summary>2026-12-23: a quadcopter lifting off its launch case: the motors spooling up from a low whine (~0.9 s).</summary>
        public static AudioClip DroneLaunch(int variant)
        {
            rng = new System.Random(5300 + variant * 13);
            float seconds = .9f;
            int n = (int)(seconds * Rate);
            var d = new float[n];
            var hiss = new float[n];
            for (int i = 0; i < n; i++) hiss[i] = R();
            LowPass(hiss, 2500f);
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate, u = t / seconds;
                float f = 90f + 140f * Mathf.SmoothStep(0, 1, Math.Min(1f, u * 1.6f)) + variant * 6f;
                phase += 2 * Math.PI * f / Rate;
                float s = 0;
                for (int h = 1; h <= 5; h++) s += (float)Math.Sin(phase * h) / h;
                float env = Math.Min(1f, t / .05f) * (u < .75f ? 1f : (1f - u) / .25f);
                d[i] = env * (s * .45f + hiss[i] * .25f * u);
            }
            return Clip("drone_launch" + variant, d, false);
        }
    }
}
