using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29, research report fire item 6): the fire light map. Every fire near the view (each burning forest
    /// hex and every flame spot: buildings, wrecks, burning ground, jets, burning men) is splatted into one small top-down
    /// light texture (<see cref="FireMapRes"/>², a window round the view focus, re-splatted ~15 times a second) with the same
    /// falloff a fx light has (inverse square from a point a little above the ground, faded to its range). SECommon's
    /// SE_FireLight reads it in SE_Shade (ground, buildings, units, decals) and Foliage reads it for the woods, so a forest
    /// fire lights hundreds of trees and the ground round it instead of the 14 nearest hexes, and the 32 ranked fx lights are
    /// left to muzzle flashes, blasts and vehicles (the wildfire's and the flame spots' light candidates are not submitted
    /// while the map is on). Bilinear in the shader by four loads (no sampler: Terrain is at its limit), its flicker a cheap
    /// per-position beat there. Medium and higher effects tiers, view distance under 90; -perf-off firelightmap: the fx
    /// lights as before. CPU: the splats' texel boxes only (no allocation); the texture is 128² RHalf.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        const int FireMapRes = 128;
        static readonly int FireLightTexId = Shader.PropertyToID("_SE_FireLightTex"), FireLightRectId = Shader.PropertyToID("_SE_FireLightRect"),
            FireLightColorId = Shader.PropertyToID("_SE_FireLightColor");
        Texture2D fireMap;
        float[] fireMapSum;
        ushort[] fireMapPx;
        float fireMapAt = -1f;
        bool fireMapLive;

        /// <summary>The light map stands in for the fire lights this frame.</summary>
        bool FireMapOn => fireMapLive;

        /// <summary>Re-splat the fire light map (from Draw, before the lights are flushed) and hand it to the shaders.</summary>
        void UpdateFireLightMap()
        {
            // (also the procedural flames' volume: three depth slices on Medium and higher, one below; Billboard SE_ProcFlame)
            Shader.SetGlobalVector(FlameProcLiveId, new Vector4(PerfFlags.OffFlameProc ? 0f : 1f, Intensity >= .7f ? 3f : 1f, 0f, 0f));
            bool want = !PerfFlags.OffFireLightMap && Intensity >= .7f && ViewDistance < 90f && (fireCount > 0 && !PerfFlags.OffWildfire || spotCount > 0 && FlameLook || bodyCount > 0);
            if (!want)
            {
                if (fireMapLive) { fireMapLive = false; Shader.SetGlobalVector(FireLightRectId, Vector4.zero); }
                return;
            }
            fireMapLive = true;
            if (fxClock - fireMapAt < 1f / 15f && fxClock >= fireMapAt) return;
            fireMapAt = fxClock;
            if (fireMap == null)
            {
                fireMap = new Texture2D(FireMapRes, FireMapRes, TextureFormat.RHalf, false, true) { name = "SE fire light map", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Point };
                fireMapSum = new float[FireMapRes * FireMapRes];
                fireMapPx = new ushort[FireMapRes * FireMapRes];
                Shader.SetGlobalTexture(FireLightTexId, fireMap);
            }
            // the window: the light candidates' reach round the focus, its corner snapped to whole texels (no crawl)
            float size = math.clamp((ViewDistance * 1.3f + 4f) * 2f, 16f, 200f), texel = size / FireMapRes;
            float minX = math.floor((ViewFocus.x - size * .5f) / texel) * texel, minZ = math.floor((-ViewFocus.z - size * .5f) / texel) * texel;   // world z = -map z
            System.Array.Clear(fireMapSum, 0, fireMapSum.Length);
            // fb/firelook checkpoint 2b: where the arrival field is drawn the front markers and the crowns light the ground at the
            // flames' foot (SplatBodies); a light at every burning hex's middle lit the burnt ground behind the front orange
            if (fireCount > 0 && !PerfFlags.OffWildfire && !frontMapLive)
                for (int i = 0; i < fireCount; i++)
                {
                    float lv = fireLevel[i];
                    if (lv < .2f) continue;
                    // as SubmitFireLights: half a unit up among the flames, (.55 + .8 lv) strong, 1.8 + lv in range
                    SplatFire(firePos[i], .5f, (.55f + lv * .8f) * .8f, 1.2f + lv * .6f, minX, minZ, texel);   // falls off quickly (no wash over the wood)
                }
            if (spotCount > 0 && FlameLook)
                for (int i = 0; i < spotCount; i++)
                {
                    float fade = math.saturate((spotUntil[i] - fxClock) / .4f);
                    if (fade <= 0f) continue;
                    var s = spotAt[i];
                    // as SubmitFlameSpotLights
                    SplatFire(s.xyz, .08f + s.w * .6f, (.35f + s.w * 1.4f) * fade, .45f + s.w * 2.4f, minX, minZ, texel);
                }
            SplatBodies(minX, minZ, texel);   // the persistent flame bodies (FireBodies.cs)
            SplatBuildingBurns(minX, minZ, texel);   // fb/buildingfire: the flaming windows' and roof breaches' tight light (BurnSurface.cs)
            // summed over a whole forest the inverse squares pile up (a burning wood lit its floor white at night): a soft
            // knee, 1 gives .5, nothing passes 1
            for (int k = 0; k < fireMapPx.Length; k++) { float sk = fireMapSum[k]; fireMapPx[k] = Mathf.FloatToHalf(sk / (1f + sk)); }
            fireMap.SetPixelData(fireMapPx, 0);
            fireMap.Apply(false, false);
            Shader.SetGlobalVector(FireLightRectId, new Vector4(minX, minZ, 1f / size, 1f));
            float emis = Shader.GetGlobalVector(FireGradeLightId).y;
            // by day the sun drowns a fire's light: under half of it shows (Atmosphere's gloom in _SE_BurnFront.w)
            float gloom = math.saturate(Shader.GetGlobalVector(BurnFrontLightId).w);
            var c = FireColor * (emis > 0f ? emis : 1f) * math.lerp(.4f, 1.5f, gloom);   // fb/firelook step 4: .75 at night left the ground round a forest front unlit   // fb/firelook (the lead: "strong at night: the burning building and the ground round it lit")   // (at night the dark ambient makes the same light read far stronger)
            Shader.SetGlobalVector(FireLightColorId, new Vector4(c.x, c.y, c.z, fxClock));
        }

        static readonly int FlameProcLiveId = Shader.PropertyToID("_SE_FlameProc");
        static readonly int FireGradeLightId = Shader.PropertyToID("_SE_FireGrade"), BurnFrontLightId = Shader.PropertyToID("_SE_BurnFront");

        /// <summary>One fire's light into the map: intensity x (1 - (d/range)^4)^2 / (h^2 + d^2), as SE_FxLights.</summary>
        void SplatFire(float3 mapPos, float h, float intensity, float range, float minX, float minZ, float texel)
        {
            float x = mapPos.x, dxw = x - ViewFocus.x;
            if (viewPeriod > 0f) x -= viewPeriod * math.round(dxw / viewPeriod);
            float wz = -mapPos.z;
            int x0 = (int)math.floor((x - range - minX) / texel), x1 = (int)math.floor((x + range - minX) / texel);
            int z0 = (int)math.floor((wz - range - minZ) / texel), z1 = (int)math.floor((wz + range - minZ) / texel);
            if (x1 < 0 || z1 < 0 || x0 >= FireMapRes || z0 >= FireMapRes) return;
            x0 = math.max(x0, 0); z0 = math.max(z0, 0); x1 = math.min(x1, FireMapRes - 1); z1 = math.min(z1, FireMapRes - 1);
            float inv = 1f / (range * range), h2 = math.max(h * h, .012f);
            for (int j = z0; j <= z1; j++)
            {
                float dz = minZ + (j + .5f) * texel - wz;
                int row = j * FireMapRes;
                for (int i = x0; i <= x1; i++)
                {
                    float dx = minX + (i + .5f) * texel - x;
                    float d2 = dx * dx + dz * dz;
                    float f = (d2 + h2) * inv;
                    if (f >= 1f) continue;
                    float fade = 1f - f * f;
                    fireMapSum[row + i] += intensity * fade * fade * .5f / (d2 + h2 + .25f);   // the fx lights' soft core
                }
            }
        }
    }
}
