using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// A simulated mushroom cloud (strategic strikes, reactor failures), evolving over most of a minute.
    ///
    /// Nuke VFX pass (2026-12-13; user: the cloud was "a lumpy, brown, plastic-looking mass with a crinkled noise
    /// texture"): the 2026-11-19 lathe mesh is replaced by a ray-marched volume (SE/NukePlume). Each cloud is one box
    /// draw; its shape is analytic and set here each frame from the cloud's age, and the shader billows it with a baked
    /// 3D noise, lights it from the sun with self-shadowing and from the fireball inside. The timeline, in cloud units
    /// (one unit is `Scale` world units; a strategic warhead is ~1.6):
    ///  · 0-1.6 s: the white-hot fireball (flash) at ~.7 above the ground; a Wilson condensation shell flashes out round
    ///    it and clears from below by ~3.5 s;
    ///  · the cap climbs fast, then slows and spreads into a toroidal cap whose smoke turns round the tube (up the
    ///    middle, out over the top, down the rim, in underneath), fiery inside and cooling under a skin of soot to
    ///    grey-brown smoke over ~10 s;
    ///  · the stem is dust drawn up from a flared foot into the cap (its noise rises), leaning downwind as it drifts;
    ///    a condensation skirt rings it below the cap from ~1.5 s to ~16 s, a thin ice veil (pileus) tops the cap early;
    ///  · the base surge rolls outward over the ground to about the blast radius and settles;
    ///  · after ~25 s the cloud thins from its edges into wisps and fades by 46 s.
    /// Particles remain for the firestorm round the base. Cost: one box draw per live cloud and wrap image; the ray
    /// march's steps follow the Effects quality (<see cref="Intensity"/>). No allocation after the first cloud.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        sealed class Mushroom
        {
            public float3 Base; public float Scale, Age, Seed; public float3 Drift;
            public float Roll, Rise, SurgeRoll;   // integrated circulation: cap roll angle, stem rise, surge roll angle
        }
        const int MushroomLimit = 4;
        const float MushroomLife = 46f;
        readonly Mushroom[] mushrooms = new Mushroom[MushroomLimit];
        int mushroomCount;

        Mesh plumeBox;
        Material plumeMaterial;
        Texture3D plumeNoise;
        readonly MaterialPropertyBlock plumeBlock = new MaterialPropertyBlock();
        // per live cloud, this frame: the box (world centre, size) and the shader's eight vectors
        readonly Bounds[] plumeBounds = new Bounds[MushroomLimit];
        readonly Vector4[,] plumeParams = new Vector4[MushroomLimit, 10];
        readonly float[] surgeLift = new float[8];
        int plumeLive;
        static readonly int[] PlumeIds =
        {
            Shader.PropertyToID("_C0"), Shader.PropertyToID("_C1"), Shader.PropertyToID("_C2"), Shader.PropertyToID("_C3"),
            Shader.PropertyToID("_C4"), Shader.PropertyToID("_C5"), Shader.PropertyToID("_C6"), Shader.PropertyToID("_C7"),
            Shader.PropertyToID("_C8"), Shader.PropertyToID("_C9"),
        };
        static readonly int PlumeNoiseId = Shader.PropertyToID("_SE_CloudNoise"), PlumeQualityId = Shader.PropertyToID("_SE_PlumeQuality");

        /// <summary>Start a rolling mushroom cloud at a map position (scale 1 = the old 2.7-radius warhead's size).</summary>
        public void MushroomCloud(float3 mapPos, float scale)
        {
            if (mushroomCount >= MushroomLimit) { for (int i = 1; i < mushroomCount; i++) mushrooms[i - 1] = mushrooms[i]; mushroomCount--; }
            mushrooms[mushroomCount++] = new Mushroom { Base = MapSpace.W(mapPos), Scale = scale, Seed = R() * 7f };
            Distortion(mapPos, 24f * scale, 3.2f, 1f);
        }

        void UpdateMushrooms(float dt, float camX, float period, bool wrap)
        {
            var wind = MapSpace.W(Wind);
            plumeLive = 0;
            for (int m = 0; m < mushroomCount; m++)
            {
                var c = mushrooms[m];
                c.Age += dt;
                if (c.Age >= MushroomLife) { mushrooms[m--] = mushrooms[--mushroomCount]; continue; }
                float t = c.Age;
                // drift: the top leans downwind (cloud units, applied by height in the shader)
                c.Drift += new float3(wind.x, 0, wind.z) * dt * .05f * math.saturate(t / 8f) / math.max(c.Scale, .1f);
                // the circulation slows as the cloud spends its heat
                c.Roll += dt * (1.1f * math.exp(-t / 9f) + .12f);
                c.Rise += dt * (1.3f * math.exp(-t / 10f) + .18f);
                c.SurgeRoll += dt * (1.6f * math.exp(-t / 4f) + .08f);
                BuildPlume(plumeLive++, c, t);
                // --- firestorm around the base (pooled flame particles, rate limited)
                if (t < 26f && Intensity > .2f && R() < .7f)
                {
                    float s = c.Scale;
                    float a = R() * 6.283f, d = s * (.4f + R() * 2.8f) * math.saturate(t / 4f + .2f);
                    var wp = c.Base + new float3(math.cos(a) * d, 0, math.sin(a) * d);
                    var map = new float3(wp.x, wp.y, -wp.z);
                    if (GroundAt != null) map.y = GroundAt(map.x, map.z);
                    Fire(map, (.25f + R() * .25f) * s * math.saturate(1.2f - t / 26f));
                }
                mushrooms[m] = c;
            }
        }

        void EnsurePlume()
        {
            if (plumeMaterial != null) return;
            plumeBox = Resources.GetBuiltinResource<Mesh>("Cube.fbx");   // a closed unit cube, -0.5..0.5
            var shader = Resources.Load<Shader>("Shaders/NukePlume");
            if (shader == null) Debug.LogError("Shattered Empires: missing shader Shaders/NukePlume");
            plumeMaterial = new Material(shader != null ? shader : Shader.Find("Universal Render Pipeline/Unlit")) { name = "SE mushroom cloud" };
            // the baked tiling noise (tools/fx/bake-cloud-noise.mjs): 64^3 RGBA8, x fastest
            var bytes = Resources.Load<TextAsset>("Textures/CloudNoise3D");
            const int N = 64;
            plumeNoise = new Texture3D(N, N, N, TextureFormat.RGBA32, false) { name = "SE cloud noise", wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
            if (bytes != null && bytes.bytes.Length == N * N * N * 4) plumeNoise.SetPixelData(bytes.bytes, 0);
            else Debug.LogError("Shattered Empires: missing or malformed Textures/CloudNoise3D");
            plumeNoise.Apply(false, true);
            if (bytes != null) Resources.UnloadAsset(bytes);
            plumeMaterial.SetTexture(PlumeNoiseId, plumeNoise);
        }

        void BuildPlume(int slot, Mushroom c, float t)
        {
            EnsurePlume();
            float s = c.Scale;
            float grow = 1 - math.exp(-t / 4.5f), spread = 1 - math.exp(-t / 7f);
            float H = .75f + 3.5f * grow;                                   // cap centre above the ground
            float R = .2f + 1.75f * spread;                                 // torus ring radius
            float r = .5f + .55f * spread;                                  // tube radius (the early fireball is the tube round a tiny ring)
            float heat = math.pow(math.saturate(1f - t / 11f), 1.4f);       // the inner fire, glowing for ~10 s
            float flash = math.saturate(1 - t / 1.6f);                      // the white-hot fireball of the first moments
            float stemForm = math.saturate((t - .4f) / 3.5f);               // the stem is drawn up as the fireball lifts off
            float topR = (.3f + .22f * spread), footR = (.45f + .6f * spread);
            float fade = 1 - math.smoothstep(MushroomLife * .62f, MushroomLife, t);
            float erode = math.smoothstep(MushroomLife * .45f, MushroomLife, t) * .9f;
            float reach = .5f + 4.1f * (1 - math.exp(-t / 3f)), rs = .3f + .4f * (1 - math.exp(-t / 4f));
            float surge = math.saturate(t * 3f) * math.saturate(1.25f - t / 16f);
            float wilson = math.smoothstep(.2f, .5f, t) * (1 - math.smoothstep(1.4f, 2.8f, t));
            float wilsonR = .9f + 2.0f * (1 - math.exp(-math.max(0, t - .2f) / .7f));
            float skirt = math.smoothstep(1.4f, 3f, t) * (1 - math.smoothstep(9f, 17f, t));
            float skirtR = topR + .55f + .9f * (1 - math.exp(-math.max(0, t - 1.4f) / 3f));
            float skirtY = (H - .55f * r) * .62f;
            float pileus = math.smoothstep(1.6f, 3f, t) * (1 - math.smoothstep(6f, 12f, t));
            float cooled = math.saturate(t / 14f);
            var drift = c.Drift;
            plumeParams[slot, 0] = new Vector4(c.Base.x, c.Base.y, c.Base.z, s);
            plumeParams[slot, 1] = new Vector4(t, c.Seed, fade, erode);
            plumeParams[slot, 2] = new Vector4(H, R, r, heat);
            plumeParams[slot, 3] = new Vector4(topR, footR, flash, stemForm);
            plumeParams[slot, 4] = new Vector4(reach, rs, surge, c.Roll);
            plumeParams[slot, 5] = new Vector4(drift.x, drift.y, drift.z, wilson);
            plumeParams[slot, 6] = new Vector4(wilsonR, skirt, skirtR, skirtY);
            plumeParams[slot, 7] = new Vector4(pileus, c.Rise, c.SurgeRoll, cooled);
            // 0.8.1 polish: the ground under the surge front at eight azimuths (cloud units above ground zero), so the surge
            // rolls over hills and down slopes instead of reading as a flat ring cut off by the terrain (NukePlume SurgeLift)
            float liftLo = 0, liftHi = 0;
            var lift = surgeLift;
            for (int k = 0; k < 8; k++)
            {
                float a = k * (math.PI / 4f);
                float wx = c.Base.x + math.cos(a) * reach * s, wz = c.Base.z + math.sin(a) * reach * s;
                float g = GroundAt != null ? GroundAt(wx, -wz) : c.Base.y;
                lift[k] = math.clamp((g - c.Base.y) / math.max(s, .01f), -2.5f, 3.5f);
                liftLo = math.min(liftLo, lift[k]); liftHi = math.max(liftHi, lift[k]);
            }
            plumeParams[slot, 8] = new Vector4(lift[0], lift[1], lift[2], lift[3]);
            plumeParams[slot, 9] = new Vector4(lift[4], lift[5], lift[6], lift[7]);
            // the box: everything the shape can reach (billows add ~.5), the lean included
            float half = math.max(math.max(R + r, reach + rs), math.max(wilson > 0 ? wilsonR : 0, pileus > 0 ? R + r + .5f : 0)) + .7f;
            float top = math.max(math.max(H + r * 1.1f + (pileus > 0 ? .7f : 0), wilson > 0 ? .75f + wilsonR : 0), liftHi + rs * 2f) + .6f;
            float3 lo = new float3(-half + math.min(0, drift.x), -.4f + liftLo, -half + math.min(0, drift.z));
            float3 hi = new float3(half + math.max(0, drift.x), top, half + math.max(0, drift.z));
            plumeBounds[slot] = new Bounds((Vector3)(c.Base + (lo + hi) * .5f * s), (Vector3)((hi - lo) * s));
        }

        void DrawMushrooms(WrapImages images)
        {
            if (plumeLive == 0 || plumeMaterial == null) return;
            // the march by Effects quality: Low (.25) 36 steps of .2 and 2 light steps, no detail; High (1+) up to 96 of .1, 4 light steps
            float tier = math.saturate((Intensity - .25f) / 1f);
            plumeMaterial.SetTexture(PlumeNoiseId, plumeNoise);   // re-bound every frame: a shader reload drops undeclared properties
            float steps = math.round(math.lerp(36, 96, tier)), step = math.lerp(.2f, .1f, tier);
            int light = tier < .3f ? 2 : tier < .7f ? 3 : 4;
            // 0.8.1 GPU safety (a player's driver reset right after a nuke): the march costs pixels covered × steps × (1 +
            // light steps). Above a fixed budget (about a third of a 1080p screen at High) the steps drop and lengthen so
            // the march still spans the cloud, and the light march shortens; a frame-time governor cuts further while
            // frames run long, so a weak GPU never sits in one draw long enough for Windows to reset it (TDR).
            float cover = 0f;
            var cam = Camera.main;
            for (int m = 0; m < plumeLive; m++)
            {
                int n = images.For(plumeBounds[m], out float a, out float b, out float c);
                for (int k = 0; k < n; k++)
                {
                    var bb = plumeBounds[m]; bb.center += new Vector3(k == 0 ? a : k == 1 ? b : c, 0, 0);
                    cover += ScreenCover(cam, bb);
                }
            }
            float dtNow = Time.unscaledDeltaTime;
            plumeGovern = dtNow > .07f ? math.max(.2f, plumeGovern * .8f) : math.min(1f, plumeGovern + .01f);
            float pixels = cam != null ? (float)cam.pixelWidth * cam.pixelHeight : 1920f * 1080f;
            float work = cover * pixels * steps * (1 + light);
            float budget = PlumeBudget * plumeGovern;
            if (work > budget)
            {
                float f = math.max(.3f, budget / work);
                if (f < .6f) { light = math.min(light, 2); f = math.min(1f, f * 1.6f); }
                float newSteps = math.max(24f, math.round(steps * f));
                step = math.min(.35f, step * steps / newSteps);
                steps = newSteps;
            }
            plumeMaterial.SetVector(PlumeQualityId, new Vector4(steps, step, light, tier >= .3f && plumeGovern > .6f ? 1 : 0));
            for (int m = 0; m < plumeLive; m++)
            {
                var box = plumeBounds[m];
                int n = images.For(box, out float a, out float b, out float c);
                for (int k = 0; k < n; k++)
                {
                    float shift = k == 0 ? a : k == 1 ? b : c;
                    for (int i = 0; i < 10; i++) plumeBlock.SetVector(PlumeIds[i], plumeParams[m, i]);
                    var p0 = plumeParams[m, 0];
                    plumeBlock.SetVector(PlumeIds[0], new Vector4(p0.x + shift, p0.y, p0.z, p0.w));
                    var bounds = box; bounds.center += new Vector3(shift, 0, 0);
                    Graphics.RenderMesh(new RenderParams(plumeMaterial) { worldBounds = bounds, matProps = plumeBlock,
                        shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false },
                        plumeBox, 0, Matrix4x4.TRS(bounds.center, Quaternion.identity, bounds.size));
                }
            }
        }

        /// <summary>March samples a frame the clouds may cost before their steps drop (0.8.1; ~1/3 of 1080p × 96 × 5).</summary>
        const float PlumeBudget = 3.2e8f;
        float plumeGovern = 1f;

        /// <summary>The share of the screen (0..1+) a box covers: its projected rectangle, 1 when the camera is in or at it.</summary>
        static float ScreenCover(Camera cam, Bounds box)
        {
            if (cam == null) return 1f;
            var lo = box.min; var hi = box.max;
            float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
            for (int i = 0; i < 8; i++)
            {
                var v = cam.WorldToViewportPoint(new Vector3((i & 1) == 0 ? lo.x : hi.x, (i & 2) == 0 ? lo.y : hi.y, (i & 4) == 0 ? lo.z : hi.z));
                if (!(v.z > .01f)) return 1f;   // a corner behind (or at) the camera: assume it fills the view
                x0 = math.min(x0, v.x); y0 = math.min(y0, v.y); x1 = math.max(x1, v.x); y1 = math.max(y1, v.y);
            }
            float w = math.saturate(x1) - math.saturate(x0), h = math.saturate(y1) - math.saturate(y0);
            return w > 0 && h > 0 ? w * h : 0f;
        }

        void DisposeMushrooms()
        {
            if (plumeMaterial != null) Object.Destroy(plumeMaterial);
            if (plumeNoise != null) Object.Destroy(plumeNoise);
        }
    }
}
