// fb/firelook checkpoint 2 (2026-12-30): the fire front at combat zoom as BAKED STRIPS (EffectsRenderer.FireStrips.cs). Each
// front segment is one card carrying a Mantaflow line fire seen from the game's camera pitch (tools/blender/build_fire_strip.py):
//   * atlas 8 x 8 frames (frame k at column k % 8, row k / 8 from the bottom): r the flame light reaching the eye, sqrt-encoded
//     (premultiplied by the smoke in front), g the smoke's opacity, b the flame's coverage; flow (r, g: frame k -> k + 1 in frame
//     uv, .5 + d / (2 RANGE)) so two frames slide into each other instead of cross-dissolving;
//   * the card turns about its own line to face the camera (the bake already holds the 45-degree view), its foot on the ground
//     at both ends and the middle; seen end-on it turns toward the camera and shortens;
//   * played at the real tempo of its flame height (the CPU's frames a second), each at its own frame, mirrored by its seed;
//   * colour from a ramp here: dark red only at the thinnest tips, orange through the body, a yellow-white core, kept at night
//     (the night grade had turned the volumes salmon); smoke dark grey, lit warm right over the flames;
//   * depth-tested and soft where it meets the ground or a trunk; premultiplied over.
Shader "SE/FireStrip"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Name "FireStrip"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vertStrip
            #pragma fragment fragStrip
            #pragma multi_compile_fog
            #include "SECommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            struct SEStrip { float4 A; float4 B; float4 M; float4 P; };
            StructuredBuffer<SEStrip> _SE_FireStrips;
            float _SE_FxTime;
            float _SE_SoftParticles;
            float4 _SE_TimeOfDay;
            float4 _SE_StripLook;   // x heat scale, y core emission, z flame opacity, w smoke opacity (EffectsRenderer.StripLook)
            TEXTURE2D(_SE_StripAtlas); SAMPLER(sampler_SE_StripAtlas);
            TEXTURE2D(_SE_StripFlow); SAMPLER(sampler_SE_StripFlow);
            #define SE_STRIP_FLOW_RANGE .08
            #define SE_STRIP_FOOT_V .0733   // the bake's foot line in the frame (.14 m over 1.91 m)

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 data : TEXCOORD1;    // x frame (0..64), y heat, z seed, w fog
                float4 data2 : TEXCOORD2;   // x view depth, y soft depth (world), z fade, w the foot's v
            };

            Varyings vertStrip(Attributes a, uint id : SV_InstanceID)
            {
                SEStrip s = _SE_FireStrips[id];
                Varyings o = (Varyings)0;
                float3 A = s.A.xyz, B = s.B.xyz, M = s.M.xyz;
                float seed = s.A.w, heat = s.B.w, Hc = s.M.w;
                float2 d2 = B.xz - A.xz;
                float L = length(d2);
                float2 ax = d2 / max(L, 1e-4);
                float3 toCam = _WorldSpaceCameraPos - M;
                float2 vh = normalize(toCam.xz + 1e-5);
                // seen end-on the line turns toward the camera and shortens (a fire line running away from the view piles up)
                float c = abs(dot(ax, vh));
                float k = smoothstep(.55, .92, c);
                float2 rightH = float2(-vh.y, vh.x);
                float2 e2 = normalize(lerp(ax, rightH * (dot(ax, rightH) >= 0 ? 1 : -1), k) + 1e-5);
                float Le = L * lerp(1, .75, k);
                float u = a.uv.x, v = a.uv.y;
                // checkpoint 2b: the foot on the front's curve (A, M and B are on the fire's contour), straightened only as it
                // turns end-on
                float2 bent = u < .25 ? A.xz : (u > .75 ? B.xz : M.xz);
                float2 fxz = lerp(bent, M.xz + e2 * (u - .5) * Le, k);
                float3 foot = float3(fxz.x, u < .25 ? A.y : (u > .75 ? B.y : M.y), fxz.y);
                // the card's up: in the screen plane, square to its line (the bake's own 45-degree view)
                float3 e = float3(e2.x, 0, e2.y);
                float3 fwd = normalize(M - _WorldSpaceCameraPos);
                float3 w = normalize(cross(fwd, e));
                if (w.y < 0) w = -w;
                float3 wp = foot + w * ((v - SE_STRIP_FOOT_V) * Hc);
                o.positionCS = TransformWorldToHClip(wp);
                o.uv = float2(u, v);
                float fr = frac((_SE_FxTime * s.P.x + s.P.y) / 64) * 64;
                o.data = float4(fr, heat, seed, ComputeFogFactor(o.positionCS.z));
                o.data2 = float4(-TransformWorldToView(wp).z, max(Hc * .12, .02), s.P.w, SE_STRIP_FOOT_V);
                return o;
            }

            half4 fragStrip(Varyings i) : SV_Target
            {
                float2 uv = clamp(i.uv, .002, .998);
                float seed = i.data.z;
                if (frac(seed * .173) > .5) uv.x = 1 - uv.x;
                float fr = i.data.x, f0 = floor(fr), fb = fr - f0, f1 = fmod(f0 + 1, 64);
                float2 cell0 = float2(fmod(f0, 8), floor(f0 / 8)), cell1 = float2(fmod(f1, 8), floor(f1 / 8));
                float3 fl = SAMPLE_TEXTURE2D_LOD(_SE_StripFlow, sampler_SE_StripFlow, (cell0 + uv) / 8, 0).rgb;
                float2 dv = (fl.rg - .5) * (2 * SE_STRIP_FLOW_RANGE) * fl.b;
                float2 uv0 = clamp(uv - dv * fb, .002, .998), uv1 = clamp(uv + dv * (1 - fb), .002, .998);
                half4 s0 = SAMPLE_TEXTURE2D_LOD(_SE_StripAtlas, sampler_SE_StripAtlas, (cell0 + uv0) / 8, 0);
                half4 s1 = SAMPLE_TEXTURE2D_LOD(_SE_StripAtlas, sampler_SE_StripAtlas, (cell1 + uv1) / 8, 0);
                half4 t = lerp(s0, s1, (half)fb);
                float e = (float)t.r * t.r;          // the flame light reaching the eye
                float smoke = t.g, cov = t.b;
                float fade = i.data2.z;
                // checkpoint 2b: the strip's ends melt into its overlapping neighbours (no lone thin tongue at a hard end)
                fade *= smoothstep(0, .16, i.uv.x) * smoothstep(1, .84, i.uv.x);
                // soft where the card meets the ground or whatever stands in the fire
                if (_SE_SoftParticles > .5)
                {
                    float2 suv = i.positionCS.xy / _ScaledScreenParams.xy;
                    float eye = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                    fade *= saturate((eye - i.data2.x) / i.data2.y);
                }
                // colour: a ramp of the light (its sqrt-encoded value, so the body and the tips show, not just the core), cooling
                // up the card: a yellow-white core low in the thickest flame, orange through the body, dark red at the thin tips
                float R = t.r;
                float heat = saturate(R * _SE_StripLook.x) * (1 - .25 * smoothstep(.3, .85, i.uv.y)) * (.8 + .2 * i.data.y);
                float3 col = float3(.32, .03, .005);
                col = lerp(col, float3(.85, .17, .02), smoothstep(.18, .4, heat));
                col = lerp(col, float3(1.0, .38, .06), smoothstep(.4, .62, heat));
                col = lerp(col, float3(1.0, .58, .16), smoothstep(.62, .82, heat));
                col = lerp(col, float3(1.0, .82, .5), smoothstep(.86, .99, heat));
                float nightK = saturate(_SE_TimeOfDay.y);
                // the night grade cools and greys: hold the body's orange, never the core (a yellow-white core at night)
                float lumC = dot(col, float3(.3, .55, .15));
                col = max(lerp(lumC.xxx, col, 1 + .35 * nightK * (1 - heat)), 0);
                float emis = (.3 + _SE_StripLook.y * heat * heat) * (_SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1);
                float3 fire = col * emis * smoothstep(.04, .3, R);
                float aF = smoothstep(.05, .5, cov) * _SE_StripLook.z;
                // the smoke: dark grey soot, lit warm just over the flames
                float3 smokeCol = lerp(float3(.08, .075, .07), float3(.022, .02, .019), nightK) + float3(1, .35, .08) * .3 * saturate(e * 4);
                float aS = smoke * _SE_StripLook.w * (1 - aF);
                float3 rgb = MixFog(fire, i.data.w) + smokeCol * aS;
                float alpha = aF + aS;
                rgb *= fade; alpha *= fade;
                if (alpha < .002 && max(rgb.r, max(rgb.g, rgb.b)) < .002) discard;
                return half4((half3)rgb, (half)alpha);
            }
            ENDHLSL
        }
    }
}
