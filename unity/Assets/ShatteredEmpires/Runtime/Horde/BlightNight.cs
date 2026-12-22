using SE.Runtime.Effects;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// A night wave's light (blightatmo 2026-12-22, Round 3 "Blight look"; server hordeDirector.nightFor, wire 'nt'): while
    /// the field is dark the defenders' illumination flares go up over the front, a few at a time. Each one pops high over
    /// the ground between your line and the mass, hangs and drifts down with the wind for about
    /// <see cref="BurnSeconds"/>, flickering, lighting the ground under it with one pooled point light (no shadows), with a
    /// glow and a trail of pale smoke from the shared particle ring. Muzzle flashes and fire are lit by the effects' own
    /// pooled lights (GameBootstrap.BlightAtmo.cs). Presentation only: <see cref="MaxFlares"/> lights at most, no allocation
    /// per frame, nothing at all by day.
    /// </summary>
    public sealed class BlightNight : System.IDisposable
    {
        public const int MaxFlares = 4;
        public const float BurnSeconds = 22f;
        struct Flare { public float3 P; public float Born, Seed; public bool Live; }
        readonly Flare[] flares = new Flare[MaxFlares];
        readonly Light[] lights = new Light[MaxFlares];
        GameObject root;
        float nextAt, smokeAt;
        int count;
        /// <summary>Flares in the air now (captures, tests).</summary>
        public int Burning => count;

        /// <summary>
        /// Per frame. <paramref name="night"/> 0..1 the night wave's dark; <paramref name="front"/> where the flares should
        /// light (the mass nearest the view, toward the line), or null when there is no front near the view. Flares go up
        /// only in a dark wave (<paramref name="wave"/>); the ones in the air burn out either way.
        /// </summary>
        public void Update(EffectsRenderer fx, float night, bool wave, float3? front, float3 wind, System.Func<float, float, float> ground, float camDistance, float time, float dt, int max = MaxFlares)
        {
            if (fx == null) return;
            if (wave && night > .55f && front.HasValue && time >= nextAt && count < max)
            {
                // a new flare every 4-8 s, a little faster the darker it is; at most `max` in the air
                nextAt = time + UnityEngine.Random.Range(4f, 8f) * Mathf.Lerp(1.3f, 1f, night);
                for (int i = 0; i < MaxFlares; i++)
                {
                    if (flares[i].Live) continue;
                    var f = front.Value;
                    float a = UnityEngine.Random.value * 6.283f, r = UnityEngine.Random.Range(.4f, 2.2f);
                    float x = f.x + Mathf.Cos(a) * r, z = f.z + Mathf.Sin(a) * r;
                    flares[i] = new Flare { P = new float3(x, ground(x, z) + UnityEngine.Random.Range(1.5f, 1.9f), z), Born = time, Seed = UnityEngine.Random.value * 100f, Live = true };
                    fx.NightFlash(flares[i].P, 3f, 2.5f, .25f);   // the pop as it lights
                    count++;
                    break;
                }
            }
            if (count == 0) return;
            EnsureLights();
            float size = Mathf.Clamp(camDistance / 16f, 1f, 3f);
            bool smoke = time >= smokeAt;
            if (smoke) smokeAt = time + .3f;
            for (int i = 0; i < MaxFlares; i++)
            {
                ref var f = ref flares[i];
                var l = lights[i];
                if (!f.Live) { if (l.enabled) l.enabled = false; continue; }
                float age = time - f.Born, life = age / BurnSeconds;
                float g = ground(f.P.x, f.P.z);
                if (life >= 1f || f.P.y < g + .12f) { f.Live = false; count--; l.enabled = false; continue; }
                // hangs under its parachute: sinks slowly, drifts with the wind, sways
                f.P += new float3(wind.x * .035f + Mathf.Sin(time * .9f + f.Seed) * .01f, -.055f, wind.z * .035f + Mathf.Cos(time * .7f + f.Seed) * .01f) * dt;
                // full light for most of its burn, sputtering out over the last fifth; a quick flare-up as it ignites
                float burn = Mathf.Clamp01(age / .6f) * Mathf.Clamp01((1f - life) / .2f);
                float flicker = .85f + .15f * Mathf.PerlinNoise(time * 9f, f.Seed);
                l.transform.position = MapSpace.W(f.P);
                l.intensity = 2.4f * burn * flicker * Mathf.Clamp01(night * 1.4f);
                l.range = 3.2f + (f.P.y - g) * 1.6f;
                l.enabled = l.intensity > .02f;
                fx.NightGlow(f.P, .05f * size, new float3(1f, .93f, .8f), .9f * burn);
                if (smoke) fx.FlareSmoke(f.P + new float3(0, .03f, 0), .035f * size, new float3(wind.x, 0, wind.z) * .02f);
            }
        }

        void EnsureLights()
        {
            if (root != null) return;
            root = new GameObject("SE Blight flares");
            if (Application.isPlaying) Object.DontDestroyOnLoad(root);
            for (int i = 0; i < MaxFlares; i++)
            {
                var child = new GameObject("Flare light " + i);
                child.transform.SetParent(root.transform);
                var l = child.AddComponent<Light>();
                l.type = LightType.Point; l.shadows = LightShadows.None; l.color = new Color(1f, .9f, .74f); l.enabled = false;
                lights[i] = l;
            }
        }

        /// <summary>A new match (or none): every flare out.</summary>
        public void Clear()
        {
            for (int i = 0; i < MaxFlares; i++) { flares[i].Live = false; if (lights[i] != null) lights[i].enabled = false; }
            count = 0; nextAt = 0f;
        }

        public void Dispose()
        {
            Clear();
            if (root != null) { if (Application.isPlaying) Object.Destroy(root); else Object.DestroyImmediate(root); }
            root = null;
        }
    }
}
