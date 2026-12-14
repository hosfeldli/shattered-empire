// The mushroom cloud of a strategic burst as a ray-marched volume (nuke VFX pass, 2026-12-13; replaces the 2026-11-19
// lathe mesh, which read as a lumpy brown plastic mass with a crinkled texture).
//
// EffectsRenderer.Mushroom.cs draws one box per cloud (front faces culled, so it also works with the eye inside) and
// sets the cloud's evolving shape per draw. Here every pixel marches its view ray through the box:
//  · the shape is analytic, in units of the cloud's scale: a toroidal cap (a fat torus with a dome over its middle,
//    leaving a concave, churning underside), a stem that rises out of a flared foot, narrows and leans downwind, the
//    base surge (a flat ring rolling outward over the ground), and the condensation features: the Wilson shell that
//    flashes out round the fireball, the skirt ring round the stem and the thin ice cap (pileus) over the cap;
//  · it billows with a baked, tiling 3D noise (Resources/Textures/CloudNoise3D.bytes: Perlin-Worley base shape, Worley
//    puffs for erosion): the cap's noise turns rigidly round the torus tube (up the middle, out over the top, down the
//    rim and in underneath), the stem's rises, the surge's rolls outward;
//  · light: the sun with self-shadowing (a short march toward it), a two-lobe phase (silver lining against the sun),
//    a multiple-scattering term, sky ambient darkening into the cap's underside, the fireball's own glow (blackbody,
//    seen through gaps in the soot and lighting the smoke round it), cooling to grey-brown smoke over ~10 s;
//  · empty space is skipped by the shape's distance bound, the march stops on the scene depth and when opaque, and
//    the step count follows the Effects quality tier (_SE_PlumeQuality).
// Cost: only while a cloud lives (one box draw per cloud and wrap image). Output is premultiplied.
Shader "SE/NukePlume"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+50" "RenderType" = "Transparent" }
        Pass
        {
            Name "Plume"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Front
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "SECommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            TEXTURE3D(_SE_CloudNoise); SAMPLER(sampler_SE_CloudNoise);
            float _SE_SoftParticles;
            float4 _SE_PlumeQuality;   // x max steps, y step (cloud units), z light steps, w detail (0/1)
            // per cloud (MaterialPropertyBlock)
            float4 _C0;   // xyz base (world, ground zero), w scale (world units per cloud unit)
            float4 _C1;   // x age (s), y seed, z fade (0..1), w erosion (0..1, the dying cloud)
            float4 _C2;   // x cap centre height, y torus ring radius, z torus tube radius, w heat (0..1)
            float4 _C3;   // x stem top radius, y stem foot radius, z flash (0..1), w stem formed (0..1)
            float4 _C4;   // x surge reach, y surge tube, z surge strength, w cap roll angle (rad)
            float4 _C5;   // xyz drift of the top (cloud units, world axes), w Wilson shell strength
            float4 _C6;   // x Wilson radius, y skirt strength, z skirt radius, w skirt height
            float4 _C7;   // x pileus strength, y stem rise (cloud units), z surge roll angle, w cooled (0 hot .. 1 cold smoke)
            float4 _C8, _C9;   // 0.8.1: the ground under the surge front at eight azimuths (0, 45, ... deg from world +x toward +z), cloud units above ground zero

            struct Attributes { float3 position : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 world : TEXCOORD0; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.world = TransformObjectToWorld(v.position);
                o.positionCS = TransformWorldToHClip(o.world);
                return o;
            }

            // ---------------------------------------------------------------- shape (cloud units, q relative to the base)
            float sdEllipsoid(float3 p, float3 r)
            {
                float k0 = length(p / r), k1 = length(p / (r * r));
                return k0 * (k0 - 1.0) / max(k1, 1e-4);
            }
            float smin(float a, float b, float k) { float h = saturate(.5 + .5 * (b - a) / k); return lerp(b, a, h) - k * h * (1 - h); }

            struct Parts { float cap, stem, surge, wilson, skirt, pileus; };

            // the lean of the column: the top drifts downwind
            float3 Unlean(float3 q)
            {
                float topY = _C2.x + _C2.z;
                float lean = saturate(q.y / max(topY, .01));
                q.xz -= _C5.xz * lean * lean;
                return q;
            }

            // 0.8.1 polish: the base surge hugs the terrain (it read as a flat ring cut off by hills): its height follows the
            // ground sampled under the front (_C8/_C9), blended in from ground zero toward the front
            float SurgeLift(float2 xz)
            {
                float L[8] = { _C8.x, _C8.y, _C8.z, _C8.w, _C9.x, _C9.y, _C9.z, _C9.w };
                float f = frac(atan2(xz.y, xz.x) * .1591549 + 1) * 8;
                int i0 = (int)f % 8, i1 = (i0 + 1) % 8;
                return lerp(L[i0], L[i1], frac(f)) * saturate(length(xz) / max(_C4.x, .01));
            }

            Parts Shape(float3 q)
            {
                Parts s;
                float H = _C2.x, R = _C2.y, r = _C2.z;
                float rho = length(q.xz);
                // cap: a slightly flattened fat torus, and a dome over its middle that leaves the underside concave
                float tor = length(float2(rho - R, (q.y - H) * 1.04)) - r;
                float dome = sdEllipsoid(q - float3(0, H + .32 * r, 0), float3(R + .1 * r, .95 * r, R + .1 * r));
                s.cap = smin(tor, dome, .35 * r);
                // stem: grows up from the ground as the dust is drawn in, a flared foot, a waist, a skirt under the cap
                float capBase = H - .55 * r;
                float y01 = saturate(q.y / max(capBase, .01));
                float rad = lerp(_C3.y, _C3.x, smoothstep(0, .55, y01)) + _C3.y * .7 * exp(-max(q.y, 0) / .3)
                    + smoothstep(.8, 1.0, y01) * r * .35;
                float stem = rho - rad;
                stem = max(stem, q.y - lerp(.2, capBase + .2 * r, _C3.w));
                stem = max(stem, -q.y - .15);
                s.stem = _C3.w > .01 ? stem : 9;
                // base surge: a flattened ring rolling outward along the ground, with a thin floor of dust inside it
                float reach = _C4.x, rs = _C4.y * .72;
                float qy = q.y - SurgeLift(q.xz);
                float ring = length(float2(rho - reach, (qy - rs * .35) * 1.7)) - rs;
                float floorDust = max(rho - reach, abs(qy - .06) - .12);
                s.surge = _C4.z > .01 ? smin(ring, floorDust, .25 * rs) : 9;
                // the Wilson cloud: a thin shell flashing out round the fireball, clearing from below
                float3 w = q - float3(0, .75, 0);
                float shell = abs(length(w) - _C6.x) - .07 - .05 * _C6.x;
                shell = max(shell, -(w.y + _C6.x * (.55 - .5 * saturate(_C1.x / 3.0))));
                s.wilson = _C5.w > .01 ? shell : 9;
                // the condensation skirt: a thin flat ring round the stem below the cap
                float skirt = length(float2(rho - _C6.z, (q.y - _C6.w) * 2.6)) - .16 - .05 * _C6.z;
                s.skirt = _C6.y > .01 ? skirt : 9;
                // pileus: a thin veil hanging over the top of the cap
                float veil = abs(sdEllipsoid(q - float3(0, H + .2 * r, 0), float3(R + r + .45, r + .55, R + r + .45))) - .06;
                veil = max(veil, -(q.y - (H + .25 * r)));
                s.pileus = _C7.x > .01 ? veil : 9;
                return s;
            }
            float Bound(Parts s) { return min(min(min(s.cap, s.stem), min(s.surge, s.wilson)), min(s.skirt, s.pileus)); }

            // ---------------------------------------------------------------- noise domains
            float4 Noise(float3 p) { return SAMPLE_TEXTURE3D_LOD(_SE_CloudNoise, sampler_SE_CloudNoise, p, 0); }

            // the cap's noise turns rigidly round the torus tube: up the middle, out over the top, down the rim, in under
            float3 CapDomain(float3 q)
            {
                float H = _C2.x, R = _C2.y;
                float rho = max(length(q.xz), 1e-4);
                float2 u = q.xz / rho;
                float2 v = float2(rho - R, q.y - H);
                float a = _C4.w, ca = cos(a), sa = sin(a);
                float2 vr = float2(v.x * ca - v.y * sa, v.x * sa + v.y * ca);   // where this point's smoke was at the start
                float rr = R + vr.x;
                // near the axis the azimuthal mapping pinches: fall back to the unrolled domain there
                return lerp(q, float3(u.x * rr, H + vr.y, u.y * rr), saturate(rho / (.6 * _C2.z + .05)));
            }
            float3 SurgeDomain(float3 q)
            {
                float reach = _C4.x, rs = _C4.y * .72;
                float rho = max(length(q.xz), 1e-4);
                float2 u = q.xz / rho;
                float2 v = float2(rho - reach, q.y - rs * .35);
                float a = _C7.z, ca = cos(a), sa = sin(a);
                float2 vr = float2(v.x * ca - v.y * sa, v.x * sa + v.y * ca);
                return float3(u.x * (reach + vr.x), vr.y, u.y * (reach + vr.x)) + float3(0, 0, 17.3);
            }
            float3 StemDomain(float3 q)
            {
                float tw = q.y * .35 + _C7.y * .2, c = cos(tw), s = sin(tw);
                return float3(q.x * c - q.z * s, q.y - _C7.y, q.x * s + q.z * c) + float3(31.7, 0, 0);
            }

            // density of one part: the shape's distance, pushed out into billows by the base noise, eroded at its edge
            float PartDensity(float sdf, float3 dom, float freq, float amp, float soft, float detail, out float n)
            {
                float4 b = Noise(dom * freq + _C1.y);
                n = b.r;
                float d = saturate((-sdf + (b.r - .42) * amp) / soft);
                if (detail > 0 && d > 0 && d < 1)
                {
                    float4 f = Noise(dom * freq * 2.3 + _C1.y * 1.7);
                    float puffs = f.g * .65 + f.b * .35;
                    d = saturate(d - (1 - puffs) * .38 * (1 - d));
                }
                // dying: the cloud thins from its edges into wisps
                d = saturate(d * (1 + _C1.w) - _C1.w * (1.15 - b.r));
                return d;
            }

            struct PlumeSample { float sigma; float3 albedo; float3 emit; float ao; };

            float3 Blackbody(float t)   // 0 dull red .. 1 white-yellow
            {
                float3 c = lerp(float3(.55, .06, .01), float3(1.0, .38, .06), saturate(t * 2));
                c = lerp(c, float3(1.0, .78, .42), saturate(t * 2 - .8));
                return lerp(c, float3(1.0, .95, .85), saturate(t * 3 - 2.2));
            }

            PlumeSample Density(float3 qRaw, float detail)
            {
                PlumeSample o; o.sigma = 0; o.albedo = 0; o.emit = 0; o.ao = 1;
                float3 q = Unlean(qRaw);
                Parts s = Shape(q);
                float H = _C2.x, R = _C2.y, r = _C2.z, heat = _C2.w, flash = _C3.z, cool = _C7.w;
                float wsum = 0;
                // cap
                if (s.cap < .45 * r)
                {
                    float n;
                    // the torus rolls (CapDomain); the dome over the middle churns in place (rolled noise drew concentric rings there)
                    float wd = saturate((R - length(q.xz)) / (.7 * r + .01));
                    float d = 0, nd = 0;
                    n = 0;
                    if (wd < 1) d = PartDensity(s.cap, CapDomain(q), .4, .85 * r, .3 * r + .05, detail, n);
                    if (wd > 0)
                    {
                        float dd = PartDensity(s.cap, q + float3(0, -_C7.y * .12, 0) + 5.3, .4, .85 * r, .3 * r + .05, detail, nd);
                        d = lerp(d, dd, wd); n = lerp(n, nd, wd);
                    }
                    if (d > 0)
                    {
                        float sig = d * lerp(9, 6, cool);
                        // soot over fire: early the cap is the fireball; it cools under a skin of soot that cracks open
                        float tor = length(float2(length(q.xz) - R, (q.y - H) * 1.12)) / max(r, .01);
                        float core = saturate(1.15 - tor);
                        float soot = saturate((n - .62 + (1 - heat) * 1.1 - core * .5) * 3.5);
                        float temp = saturate(heat * (.45 + core * .7) + flash);
                        float3 smoke = lerp(float3(.05, .04, .035), float3(.19, .165, .145), saturate(cool * 1.2));
                        // the top catches the sun paler, the underside is browner and dirtier
                        smoke *= lerp(.85, 1.12, saturate((q.y - H) / max(r, .01) * .5 + .5));
                        float3 e = Blackbody(temp) * (temp * temp * 5 + flash * 9) * (1 - soot * (1 - flash));
                        o.sigma += sig; o.albedo += smoke * sig; o.emit += e * sig;
                        o.ao = lerp(.4, 1, saturate((q.y - (H - r)) / (2 * r))) * lerp(.55, 1, n);
                        wsum += sig;
                    }
                }
                // stem
                if (s.stem < .5)
                {
                    float n;
                    float d = PartDensity(s.stem, StemDomain(q), .55, .5, .35, detail, n);
                    if (d > 0)
                    {
                        float sig = d * 4.6 * lerp(.7, 1, saturate(q.y / max(H, .01)));
                        float3 dust = lerp(float3(.24, .19, .14), float3(.18, .155, .135), saturate(q.y / max(H, .01)));
                        float hot = heat * saturate(q.y / max(H, .01)) * (1 - n) * .8;
                        o.sigma += sig; o.albedo += dust * sig; o.emit += Blackbody(hot * .6) * hot * hot * 3 * sig;
                        o.ao = min(o.ao, lerp(.6, .9, n));
                        wsum += sig;
                    }
                }
                // base surge
                if (s.surge < .5)
                {
                    float n;
                    float d = PartDensity(s.surge, SurgeDomain(q - float3(0, SurgeLift(q.xz), 0)), .6, .45, .3, detail, n);
                    if (d > 0)
                    {
                        float sig = d * 1.1 * _C4.z;
                        o.sigma += sig; o.albedo += float3(.25, .21, .17) * sig;
                        o.emit += Blackbody(.3) * flash * 2 * sig;
                        o.ao = min(o.ao, lerp(.55, .85, n));
                        wsum += sig;
                    }
                }
                // condensation: Wilson shell, skirt, pileus (white, translucent)
                float cond = 0;
                if (s.wilson < .3)
                {
                    float n = Noise(q * .7 + _C1.y).g;
                    cond += saturate((-s.wilson + (n - .5) * .12) / .08) * _C5.w * .75;
                }
                if (s.skirt < .4)
                {
                    float n = Noise(q * .8 + _C1.y + float3(0, -_C1.x * .05, 0)).g;
                    cond += saturate((-s.skirt + (n - .45) * .3) / .14) * _C6.y * 1.3;
                }
                if (s.pileus < .3)
                {
                    float n = Noise(q * .6 + _C1.y).r;
                    cond += saturate((-s.pileus + (n - .5) * .12) / .08) * _C7.x * 1.6;
                }
                if (cond > 0) { o.sigma += cond; o.albedo += float3(.92, .93, .95) * cond; wsum += cond; }
                if (wsum > 0) { o.albedo /= wsum; o.emit /= wsum; }
                o.sigma *= _C1.z;
                return o;
            }

            // optical depth toward the sun: the shape and the base noise only
            float LightDensity(float3 qRaw)
            {
                float3 q = Unlean(qRaw);
                Parts s = Shape(q);
                float r = _C2.z, d = 0;
                if (s.cap < .3 * r)
                {
                    float n = Noise(CapDomain(q) * .4 + _C1.y).r;
                    d += saturate((-s.cap + (n - .42) * .85 * r) / (.3 * r + .05)) * lerp(9, 6, _C7.w);
                }
                if (s.stem < .3) d += saturate(-s.stem / .35) * 2.6;
                if (s.surge < .3) d += saturate(-s.surge / .3) * 2.2 * _C4.z;
                return d * _C1.z;
            }

            float PlumeIGN(float2 p) { return frac(52.9829189 * frac(dot(p, float2(.06711056, .00583715)))); }
            float HG(float c, float g) { float g2 = g * g; return (1 - g2) / (12.566 * pow(max(1 + g2 - 2 * g * c, 1e-4), 1.5)); }

            half4 frag(Varyings i) : SV_Target
            {
                float scale = max(_C0.w, 1e-3);
                float3 cam = _WorldSpaceCameraPos;
                bool ortho = unity_OrthoParams.w > .5;
                float3 fwd = -UNITY_MATRIX_V[2].xyz;
                float3 rd = ortho ? fwd : normalize(i.world - cam);
                float3 ro = ortho ? i.world - fwd * dot(i.world - cam, fwd) : cam;
                // the box in object space (a unit cube)
                float3 oro = TransformWorldToObject(ro), ord = mul((float3x3)GetWorldToObjectMatrix(), rd);
                float3 inv = 1 / ord;
                float3 t0 = (-.5 - oro) * inv, t1 = (.5 - oro) * inv;
                float3 tmin = min(t0, t1), tmax = max(t0, t1);
                float tn = max(max(tmin.x, tmin.y), max(tmin.z, 0)), tf = min(min(tmax.x, tmax.y), tmax.z);
                if (tf <= tn) discard;
                // the object ray has the world ray's parameter (same origin, direction scaled), so t is world distance
                // when ord is not normalised: convert by the direction's length in object space
                // (t from the unnormalised ord equals world distance because ord = M * rd with |rd| = 1)
                float2 suv = GetNormalizedScreenSpaceUV(i.positionCS);
                if (_SE_SoftParticles > .5)
                {
                    float raw = SampleSceneDepth(suv);
                    float eye;
                    if (ortho)
                    {
                        #if UNITY_REVERSED_Z
                        raw = 1 - raw;
                        #endif
                        eye = lerp(_ProjectionParams.y, _ProjectionParams.z, raw);
                    }
                    else eye = LinearEyeDepth(raw, _ZBufferParams);
                    tf = min(tf, eye / max(dot(rd, fwd), 1e-4));
                }
                if (tf <= tn) discard;

                float3 base = _C0.xyz;
                float3 sun = _MainLightPosition.xyz;
                float sunLen = dot(sun, sun);
                sun = sunLen > 1e-6 ? sun * rsqrt(sunLen) : float3(0, 1, 0);
                float cosSun = dot(rd, sun);
                float phase = lerp(HG(cosSun, -.15), HG(cosSun, .7), .35) * 12.566;   // 1 = isotropic
                float3 sunCol = clamp(_MainLightColor.rgb, 0, 40);
                float3 skyCol = SE_Ambient(half3(0, 1, 0));
                float3 groundCol = SE_Ambient(half3(0, -1, 0));
                // 0.8.1 GPU safety: hard caps whatever the uniforms say (a runaway march can trip the driver's timeout)
                int maxSteps = clamp((int)_SE_PlumeQuality.x, 0, 96);
                float stepLen = clamp(_SE_PlumeQuality.y, .05, .5) * scale;   // world units
                int lightSteps = clamp((int)_SE_PlumeQuality.z, 0, 4);
                float detail = _SE_PlumeQuality.w;
                float jitter = PlumeIGN(i.positionCS.xy);
                float t = tn + stepLen * jitter;
                float T = 1;
                float3 C = 0;
                float depthSum = 0, depthW = 0;
                float lightStep0 = .22;
                [loop] for (int k = 0; k < maxSteps; k++)
                {
                    if (t > tf || T < .02) break;   // early out once nearly opaque
                    float3 pw = ro + rd * t;
                    float3 q = (pw - base) / scale;
                    float bound = Bound(Shape(Unlean(q)));
                    if (bound > .6)
                    {
                        // empty space: jump toward the shape (its distance is a bound in cloud units; billows reach ~.5)
                        t += max((bound - .5) * scale * .8, stepLen);
                        continue;
                    }
                    PlumeSample s = Density(q, detail);
                    float dt = stepLen;
                    // near the camera the volume fades, so a close view looks through it instead of into a wall
                    float nearFade = saturate((t - 1.2) / 3.5);
                    float sigma = s.sigma * nearFade / scale;   // per world unit
                    if (sigma > 1e-4)
                    {
                        // sun: optical depth along a short march toward the light (geometric steps)
                        float od = 0, ls = lightStep0;
                        float3 lq = q;
                        [loop] for (int j = 0; j < lightSteps; j++)
                        {
                            lq += sun * ls;
                            od += LightDensity(lq) * ls;
                            ls *= 1.9;
                        }
                        float beer = exp(-od), ms = exp(-od * .22) * .32;
                        float powder = 1 - exp(-s.sigma * 1.6);
                        float sunTerm = (beer * phase * lerp(.6, 1, powder) + ms) * (1 - SE_CloudShadow(pw) * .7);
                        float3 amb = lerp(groundCol * .9, skyCol, s.ao) * s.ao;
                        float3 lit = s.albedo * (sunCol * sunTerm * 1.45 + amb * .75) + s.emit;
                        float ext = exp(-sigma * dt);
                        C += T * lit * (1 - ext);
                        depthSum += t * T * (1 - ext); depthW += T * (1 - ext);
                        T *= ext;
                    }
                    t += dt;
                }
                // keep the blend finite whatever the flash does to the lights (isnan() can be compiled away)
                C = clamp(C, 0, 60);
                if (any((asuint(C) & 0x7fffffff) > 0x7f800000) || (asuint(T) & 0x7fffffff) > 0x7f800000) { C = 0; T = 1; }
                float alpha = 1 - T;
                if (alpha < .002) discard;
                // fog at the volume's average depth along the ray
                float3 fogAt = ro + rd * (depthW > 0 ? depthSum / depthW : tn);
                float fogCoord = ComputeFogFactor(TransformWorldToHClip(fogAt).z);
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                C = MixFogColor(C, (half3)(unity_FogColor.rgb + SE_SunScatter(fogAt)) * alpha, (half)fogCoord);
                #endif
                return half4(C, alpha);
            }
            ENDHLSL
        }
    }
}
