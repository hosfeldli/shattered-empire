using System;
using UnityEngine;

namespace SE.Runtime.Audio
{
    public static partial class AudioSynth
    {
        /// <summary>
        /// fb/polishmove (2026-12-28, jank item 29: "no cheering sound on capture"; no crowd recording in the repo and none
        /// in the free libraries already credited): a squad's "hur-RAH!" when its side takes a site, synthesized (original,
        /// no licence). About fourteen men, each a glottal pulse train (a sawtooth with breath noise) through three formant
        /// band-passes gliding from the "u" of "hur" to the open "a" of "rah", entering raggedly over a third of a second,
        /// pitch thrown up on the shout and wavering, a few carrying on in a ragged whoop; then the field's own echo.
        /// About 2.8 s; two variants. Built once at start-up (a few million filter steps).
        /// </summary>
        public static AudioClip Cheer(int variant)
        {
            rng = new System.Random(6100 + variant * 29);
            const float seconds = 2.8f;
            int n = (int)(seconds * Rate);
            var d = new float[n];
            int men = 13 + variant * 2;
            for (int m = 0; m < men; m++)
            {
                float onset = .02f + (float)rng.NextDouble() * .34f;
                float hur = .12f + (float)rng.NextDouble() * .08f;                 // the "hur" before the shout
                float length = .75f + (float)rng.NextDouble() * .75f + (m % 4 == 0 ? .5f : 0f);
                float f0 = 112f + (float)rng.NextDouble() * 70f;                   // soldiers' voices, shouting high
                float vibHz = 4.5f + (float)rng.NextDouble() * 2f, vibPh = (float)rng.NextDouble() * 6.28f;
                float gain = .55f + (float)rng.NextDouble() * .45f;
                float pan = (float)rng.NextDouble();                              // nearer and further men (level and brightness)
                bool whoop = m % 5 == 2;                                           // one in five rises again at the end
                // formant filter state (three band-passes, coefficients refreshed every 32 samples)
                float b0a = 0, b1a = 0, b2a = 0, a1a = 0, a2a = 0, x1a = 0, x2a = 0, y1a = 0, y2a = 0;
                float b0b = 0, b1b = 0, b2b = 0, a1b = 0, a2b = 0, x1b = 0, x2b = 0, y1b = 0, y2b = 0;
                float b0c = 0, b1c = 0, b2c = 0, a1c = 0, a2c = 0, x1c = 0, x2c = 0, y1c = 0, y2c = 0;
                float phase = (float)rng.NextDouble();
                int i0 = (int)(onset * Rate), i1 = Math.Min(n, (int)((onset + hur + length + .35f) * Rate));
                for (int i = i0; i < i1; i++)
                {
                    float t = (i - i0) / (float)Rate;
                    float shout = Mathf.SmoothStep(0f, 1f, (t - hur * .7f) / (hur * .6f));   // 0 "hur" .. 1 "RAH"
                    float end = hur + length;
                    float env = Math.Min(1f, t / .035f) * (.55f + .45f * shout);
                    if (t > end) env *= (float)Math.Exp(-(t - end) / .09f);
                    env *= .85f + .15f * (float)Math.Sin(2 * Math.PI * 7.1 * t + m);   // shimmer
                    // pitch: low on "hur", thrown up on "RAH", wavering, sagging as the breath runs out (a whoop rises again)
                    float tail = Mathf.Clamp01((t - hur - length * .55f) / (length * .45f));
                    float pitch = f0 * (1f + .42f * shout - .12f * tail * (whoop ? -2.2f : 1f)) * (1f + .025f * (float)Math.Sin(vibHz * 6.2832f * t + vibPh));
                    phase += pitch / Rate;
                    if (phase >= 1f) phase -= 1f;
                    float src = (phase * 2f - 1f) * .8f + R() * .22f;            // pulse train with breath
                    if ((i & 31) == 0 || i == i0)
                    {
                        // "u" (F1 450, F2 1000) gliding to "a" (F1 760, F2 1250); F3 near 2500, a shout's brightness
                        float f1 = Mathf.Lerp(450f, 760f, shout), f2 = Mathf.Lerp(1000f, 1250f, shout), f3 = 2450f + 120f * pan;
                        Bandpass(f1, 6f, out b0a, out b1a, out b2a, out a1a, out a2a);
                        Bandpass(f2, 8f, out b0b, out b1b, out b2b, out a1b, out a2b);
                        Bandpass(f3, 10f, out b0c, out b1c, out b2c, out a1c, out a2c);
                    }
                    float ya = b0a * src + b1a * x1a + b2a * x2a - a1a * y1a - a2a * y2a; x2a = x1a; x1a = src; y2a = y1a; y1a = ya;
                    float yb = b0b * src + b1b * x1b + b2b * x2b - a1b * y1b - a2b * y2b; x2b = x1b; x1b = src; y2b = y1b; y1b = yb;
                    float yc = b0c * src + b1c * x1c + b2c * x2c - a1c * y1c - a2c * y2c; x2c = x1c; x1c = src; y2c = y1c; y1c = yc;
                    d[i] += env * gain * (1f - .45f * pan) * (ya + yb * .7f + yc * (.35f + .25f * shout) * (1f - .5f * pan));
                }
            }
            // the crowd's breath and scuffle under the voices
            var bed = new float[n];
            for (int i = 0; i < n; i++) bed[i] = R();
            HighPass(bed, 500f); LowPass(bed, 2600f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                d[i] += bed[i] * .05f * Math.Min(1f, t / .2f) * (float)Math.Exp(-Math.Max(0f, t - 1.2f) / .5f);
            }
            HighPass(d, 120f);
            LowPass(d, 6500f);
            Reverb(d, .28f, .55f);   // open ground: a short slap back off the walls and the trees
            Fade(d, .25f);
            return Clip("cheer" + variant, d, false);
        }

        /// <summary>RBJ band-pass (constant 0 dB peak) at hz with quality q, normalised to a0 = 1.</summary>
        static void Bandpass(float hz, float q, out float b0, out float b1, out float b2, out float a1, out float a2)
        {
            double w = 2 * Math.PI * hz / Rate, alpha = Math.Sin(w) / (2 * q), a0 = 1 + alpha;
            b0 = (float)(alpha / a0); b1 = 0f; b2 = (float)(-alpha / a0);
            a1 = (float)(-2 * Math.Cos(w) / a0); a2 = (float)((1 - alpha) / a0);
        }
    }
}
