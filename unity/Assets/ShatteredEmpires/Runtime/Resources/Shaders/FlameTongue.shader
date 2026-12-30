// fb/firelook (2026-12-29, the user: "their fire still looks like flat sprites"): a flame tongue as a small 3D shell, not a
// camera-facing card. Each instance is one flame particle from the same emitters the cards used (EffectsRenderer.FlameTongues:
// the record is the particle core's ParticleGpu, evaluated in closed form from its age), drawn as a low-poly teardrop lathe
// (EffectsRenderer.TongueMesh) rooted where it was born:
//   * vertex: the teardrop is sized by the particle (its rise stretches it rather than carrying it off), varied per seed
//     (height, girth, an elliptic cross-section, a turn), and bent by a world-space turbulence field rising faster than the
//     flame, more toward the tip, plus the wind's lean and a slow sway; a fast particle (the flamer's jet) instead flies
//     along its path and stretches along its velocity;
//   * fragment: the shell's optical depth from the view angle (thick where it faces the camera, thin to nothing at its
//     silhouette, so there is no card edge from any side), eroded by rising 3D noise harder toward the top and later in its
//     life (ragged edges, tips tearing off into licks, the root lifting away at the end), soft where it meets the ground or
//     what is burning, and lit by a blackbody ramp in linear light (deep red at the thin cool edges, orange through the body,
//     yellow-white only in the thick root core: an LDR body with HDR only in the core, for ACES);
//   * premultiplied over: the body hides what is behind it a little (a fire reads as a mass by day), back faces first.
// -perf-off flametongue: the cards (Billboard.shader) at every zoom.
Shader "SE/FlameTongue"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        HLSLINCLUDE
        #include "FlameTongue.hlsl"
        Varyings vertTongue(Attributes a, uint id : SV_InstanceID)
        {
            uint slot = ((uint)_SE_FxRing.x + id) % (uint)max(_SE_FxRing.y, 1);
            SEParticle rec = _Particles[slot];
            Varyings o = (Varyings)0;
            float age = _SE_FxTime - rec.posBirth.w;
            if (age < 0 || age >= rec.velLife.w) { o.positionCS = float4(0, 0, -2, 1); return o; }
            float life = rec.velLife.w, u = age / life;
            // the particle's motion (as Billboard's SE_DragMotion: v' = a - k v)
            float k = max(rec.motion.z, 1e-3), e = exp(-k * age), k1 = (1 - e) / k, k2 = (age - k1) / k;
            float3 acc = float3(0, rec.motion.w, 0);
            float3 offset = rec.velLife.xyz * k1 + acc * k2;
            float3 vel = rec.velLife.xyz * e + acc * k1;
            float size = max(.004, rec.motion.x + rec.motion.y * age);
            float seed = rec.spin.z;
            float h1 = frac(seed * .137), h2 = frac(seed * .611), h3 = frac(seed * .293), h4 = frac(seed * .917);
            float speed = length(rec.velLife.xyz);
            float jet = saturate((speed - .6) / .8);   // a fast particle flies its path; a slow one stays rooted
            float3 born = rec.posBirth.xyz;
            if (_SE_FxWrap.z > .5) { float sh = _SE_FxWrap.y * round((_SE_FxWrap.x - born.x) / _SE_FxWrap.y); born.x += sh; }
            float3 base = born + offset * lerp(.3, 1, jet);
            float env = saturate(u / .16);
            float H = (size * 1.3 + max(offset.y, 0) * .45 * (1 - jet)) * lerp(.65, 1.35, h1) * (.5 + .5 * env);
            float R = size * .21 * lerp(.75, 1.25, h2) * (.7 + .3 * env);
            float vl = length(vel);
            float3 axis = normalize(lerp(float3(0, 1, 0), vel / max(vl, 1e-4) + float3(0, .25, 0), jet * saturate(vl * 1.2)));
            // a jet blob: rounder and only a little drawn out along its flight (a long cone read as a spike)
            H *= lerp(1, .8 * (1 + .6 * saturate(vl * .3)), jet);
            R *= 1 + .35 * jet;
            float3 side = normalize(cross(axis, abs(axis.x) < .9 ? float3(1, 0, 0) : float3(0, 0, 1)));
            float3 side2 = cross(axis, side);
            float v = a.uv.y, th = a.uv.x * 6.2832 + h3 * 6.2832;
            float ell = lerp(.72, 1.3, h4);
            float r = SE_TProfile(v) * R;
            float c = cos(th), s = sin(th);
            float3 radial = side * (c * ell) + side2 * (s / ell);
            float3 wp = base + radial * r + axis * (v * H);
            // world-space turbulence rising faster than the flame, bending it more toward the tip
            float t = _SE_FxTime * .7;   // (the user: "flames don't move that fast")
            float sc = 1.0 / max(H, .02);
            // (2026-12-30) from the tongue's own base: the world position times 1 / H, which grows with the tongue, slid the
            // field by hundreds of cells a second (flashing turbulence); from the base it only scales with the flame
            float3 rp = wp - base;
            float3 np = float3(rp.x * sc * 1.6, rp.y * sc * 1.6 - t * 2.4, rp.z * sc * 1.6) + seed * 7.31;
            float3 d = float3(SE_TN3(np) - .5, 0, SE_TN3(np + 31.7) - .5) + float3(SE_TN3(np * 2.3 + 5.1) - .5, 0, SE_TN3(np * 2.3 + 17.9) - .5) * .45;
            float bend = v * v;
            wp += d * H * .6 * (.2 + bend);
            float3 wind = float3(_SE_FxWind.x, 0, _SE_FxWind.z);
            float wl = length(wind);
            wind *= min(wl, 1.5) / max(wl, 1e-4);
            wp += (wind * .22 + float3(sin(t * 2.3 + seed), 0, cos(t * 1.9 + seed * 1.3)) * .07) * H * bend * (1 - jet);
            // the lathe's normal (the profile's slope, before the bend)
            float dr = (SE_TProfile(min(v + .03, 1)) - SE_TProfile(max(v - .03, 0))) * R / (.06 * max(H, 1e-3));
            float3 nrm = normalize(side * (c / ell) + side2 * (s * ell) - axis * dr);
            bool body = rec.stretch.w >= 16;
            o.positionWS = wp;
            o.normalWS = nrm;
            o.positionCS = TransformWorldToHClip(wp);
            o.data = float4(v, u, seed, body ? 1 : 0);
            o.data2 = float4((rec.spin.w - .6) * .22 + (body ? -.08 : .1), rec.color0.a * (body ? .75 : .45), H, ComputeFogFactor(o.positionCS.z));
            o.misc = float4(.7, 1, 0, 0);
            o.base = base;
            return o;
        }
        ENDHLSL

        Pass
        {
            // the far side first (its back faces), fainter: the near side over it gives the tongue a thickness
            Name "TongueBack"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Front
            HLSLPROGRAM
            #pragma vertex vertTongue
            #pragma fragment fragBack
            #pragma multi_compile_fog
            half4 fragBack(Varyings i) : SV_Target { return fragTongue(i, .55); }
            ENDHLSL
        }
        Pass
        {
            Name "TongueFront"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex vertTongue
            #pragma fragment fragFront
            #pragma multi_compile_fog
            half4 fragFront(Varyings i) : SV_Target { return fragTongue(i, 1); }
            ENDHLSL
        }
    }
}
