using SE.Runtime.Effects;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// A night wave's light (blightatmo 2026-12-22, Round 3 "Blight look"; server hordeDirector.nightFor, wire 'nt'): while
    /// the field is dark the defenders' illumination flares go up over the front, a few at a time.
    /// Each one is a magnesium-white star hanging under a small parachute. It pops over the ground between the line and the
    /// mass, then sinks and drifts with the wind for about <see cref="BurnSeconds"/>, swinging on its shrouds and flickering,
    /// with a lit smoke trail. It gutters orange and fades as it burns out.
    /// Light: one pooled point light per flare (capped by preset; no shadows, URP's additional-light shadows are off) moves
    /// with the swinging star. The strongest flare near the view also steers the scene's main light
    /// (<see cref="LightDir"/>, <see cref="LightAmount"/>, read by Atmosphere.FlareLight), so buildings, trees and units throw
    /// long shadows that swing with it. It reuses the main light's shadow map, so it costs no extra shadow pass.
    /// Presentation only: no allocation per frame, nothing at all by day.
    /// </summary>
    public sealed class BlightNight : System.IDisposable
    {
        public const int MaxFlares = 4;
        public const float BurnSeconds = 24f;
        struct Flare { public float3 P; public float Born, Seed; public bool Live; }
        readonly Flare[] flares = new Flare[MaxFlares];
        readonly Light[] lights = new Light[MaxFlares];
        GameObject root;
        float nextAt, smokeAt;
        int count;
        Vector3 lightDir = new Vector3(0f, -.5f, .86f);
        /// <summary>Flares in the air now (captures, tests).</summary>
        public int Burning => count;
        /// <summary>Unity world direction of the strongest flare's light near the view (from the flare toward the view's ground).</summary>
        public Vector3 LightDir => lightDir;
        /// <summary>Captures: the map position of the longest-burning flare in the air, if any.</summary>
        public bool TryOldest(out float3 p)
        {
            p = default; float born = float.MaxValue; bool any = false;
            for (int i = 0; i < MaxFlares; i++) if (flares[i].Live && flares[i].Born < born) { born = flares[i].Born; p = flares[i].P; any = true; }
            return any;
        }
        /// <summary>0..1 how strongly that flare lights the view (its burn, flicker and nearness).</summary>
        public float LightAmount { get; private set; }

        static readonly float3 Magnesium = new float3(1f, .97f, .9f), Gutter = new float3(1f, .55f, .18f);

        /// <summary>
        /// Per frame. <paramref name="night"/> 0..1 the night wave's dark; <paramref name="front"/> where the flares should
        /// light (the mass nearest the view, toward the line), or null when there is no front near the view;
        /// <paramref name="focus"/> the view's focus on the map. Flares go up only in a dark wave (<paramref name="wave"/>);
        /// the ones in the air burn out either way.
        /// </summary>
        public void Update(EffectsRenderer fx, float night, bool wave, float3? front, float3 wind, System.Func<float, float, float> ground, float3 focus, float camDistance, float time, float dt, int max = MaxFlares)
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
                    flares[i] = new Flare { P = new float3(x, ground(x, z) + UnityEngine.Random.Range(1.6f, 2f), z), Born = time, Seed = UnityEngine.Random.value * 100f, Live = true };
                    fx.NightFlash(flares[i].P, 3f, 2.5f, .25f);   // the pop as it lights
                    count++;
                    break;
                }
            }
            if (count == 0) { LightAmount = Mathf.MoveTowards(LightAmount, 0f, dt * 2f); return; }
            EnsureLights();
            float size = Mathf.Clamp(camDistance / 16f, 1f, 3f), glowLife = Mathf.Max(dt * 1.3f, .016f);
            bool smoke = time >= smokeAt;
            if (smoke) smokeAt = time + .1f;
            float best = 0f; float3 bestAt = default;
            float reach = 5f + camDistance * .12f;
            for (int i = 0; i < MaxFlares; i++)
            {
                ref var f = ref flares[i];
                var l = lights[i];
                if (!f.Live) { if (l.enabled) l.enabled = false; continue; }
                float age = time - f.Born, life = age / BurnSeconds;
                float g = ground(f.P.x, f.P.z);
                if (life >= 1f || f.P.y < g + .12f) { f.Live = false; count--; l.enabled = false; continue; }
                // the parachute: sinks slowly and drifts with the wind
                f.P += new float3(wind.x * .035f, -.05f, wind.z * .035f) * dt;
                // the star swings under it like a pendulum (about 3 s a swing, a slower sideways sway); the light swings
                // wider than the drawn star so the pool and the shadows visibly move
                float sx = Mathf.Sin(time * 2.1f + f.Seed), sz = Mathf.Sin(time * 1.37f + f.Seed * 1.7f) * .6f;
                float lever = .045f * size;
                var star = f.P + new float3(sx * lever * .45f, -lever, sz * lever * .45f);
                var lit = f.P + new float3(sx * .22f, -.05f, sz * .22f);
                // ignites over half a second, full for most of its burn, then gutters orange and fades over the last 18 %
                float fade = Mathf.Clamp01((1f - life) / .18f);
                float burn = Mathf.Clamp01(age / .5f) * fade;
                float flicker = .84f + .16f * Mathf.PerlinNoise(time * 11f, f.Seed);
                if (fade < 1f) flicker *= .55f + .45f * Mathf.PerlinNoise(time * 23f, f.Seed + 7f);   // sputtering at the end
                var hot = math.lerp(Gutter, Magnesium, fade);
                float dark = Mathf.Clamp01(night * 1.4f);
                l.transform.position = MapSpace.W(lit);
                l.intensity = 3.2f * burn * flicker * dark;
                l.range = 3.5f + (f.P.y - g) * 1.8f;
                l.color = new Color(hot.x, hot.y * .95f, hot.z * .85f);
                l.enabled = l.intensity > .02f;
                // the star: a hard white core, a halo that blooms softly and a faint wide glow (all additive, one frame)
                fx.NightGlow(star, .024f * size, hot, burn * flicker, glowLife);
                fx.NightGlow(star, .085f * size, hot, .26f * burn * flicker, glowLife);
                fx.NightGlow(star, .28f * size, hot * .8f, .05f * burn, glowLife);
                // the parachute over it, lit from below by its own flare
                fx.FlareCanopy(f.P + new float3(0, .012f * size, 0), .032f * size, .25f + .75f * burn * flicker, glowLife);
                if (smoke) fx.FlareSmoke(star + new float3(0, .008f, 0), .02f * size, new float3(wind.x, 0, wind.z) * .02f);
                // the strongest flare near the view steers the main light
                float dx = lit.x - focus.x, dz = lit.z - focus.z;
                float w = burn * flicker * Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dz * dz) / reach);
                if (w > best) { best = w; bestAt = lit; }
            }
            if (best > 0f)
            {
                // from the flare down to the view's ground, kept between 18 and 55 degrees up so the shadows run long
                var d = (Vector3)(MapSpace.W(new float3(focus.x, ground(focus.x, focus.z), focus.z)) - MapSpace.W(bestAt));
                var flat = new Vector3(d.x, 0f, d.z);
                if (flat.sqrMagnitude < 1e-4f) flat = new Vector3(lightDir.x, 0f, lightDir.z);
                flat.Normalize();
                float up = Mathf.Clamp(Mathf.Atan2(-d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg, 18f, 55f) * Mathf.Deg2Rad;
                var want = flat * Mathf.Cos(up) + Vector3.down * Mathf.Sin(up);
                lightDir = Vector3.Slerp(lightDir, want, Mathf.Clamp01(dt * 5f)).normalized;
            }
            LightAmount = Mathf.MoveTowards(LightAmount, best, dt * 3f);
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
                l.type = LightType.Point; l.shadows = LightShadows.None; l.color = new Color(1f, .92f, .77f); l.enabled = false;
                lights[i] = l;
            }
        }

        /// <summary>A new match (or none): every flare out.</summary>
        public void Clear()
        {
            for (int i = 0; i < MaxFlares; i++) { flares[i].Live = false; if (lights[i] != null) lights[i].enabled = false; }
            count = 0; nextAt = 0f; LightAmount = 0f;
        }

        public void Dispose()
        {
            Clear();
            if (root != null) { if (Application.isPlaying) Object.Destroy(root); else Object.DestroyImmediate(root); }
            root = null;
        }
    }
}
