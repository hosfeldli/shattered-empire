// fb/firelook checkpoint 2 (2026-12-30): the fire front at combat zoom as BAKED STRIPS (EffectsRenderer.FireStrips.cs). Each
// front segment is one card carrying a Mantaflow line fire seen from the game's camera pitch (tools/blender/build_fire_strip.py):
//   * atlas 8 x 8 frames (frame k at column k % 8, row k / 8 from the bottom): r the flame light reaching the eye, sqrt-encoded
//     (premultiplied by the smoke in front), g the smoke's opacity, b the flame's coverage; flow (r, g: frame k -> k + 1 in frame
//     uv, .5 + d / (2 RANGE)) so two frames slide into each other instead of cross-dissolving;
//   * the card stands on its line up the camera's up (the bake already holds the 45-degree view), its foot on the ground at
//     both ends and the middle; seen end-on the CPU fades it into three narrow pieces square to the view (P.z the width of
//     the bake's window each shows, its start from the seed), so no flame stands out across the line;
//   * played at the real tempo of its flame height: its frame (P.x) integrated on the CPU a frame at a time (FireStrips.cs
//     TickStrip), never time x a rate that changes (that played it at -240..+290 frames a second, flashing); mirrored by its seed;
//   * its depth taken ~.6 of its height nearer the camera (its screen position kept), so the card, leaning back from its foot,
//     is not cut along a hard edge by rising ground, trunks or crowns at or behind the line; a trunk really in front still
//     hides it, and a wider soft fade melts what is left;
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
                float4 data2 : TEXCOORD2;   // x view depth, y soft depth (world), z fade, w the card's own u (+2 for a piece)
            };

            Varyings vertStrip(Attributes a, uint id : SV_InstanceID)
            {
                SEStrip s = _SE_FireStrips[id];
                Varyings o = (Varyings)0;
                float3 A = s.A.xyz, B = s.B.xyz, M = s.M.xyz;
                float seed = s.A.w, heat = s.B.w, Hc = s.M.w;
                float u = a.uv.x, v = a.uv.y;
                // checkpoint 2b: the foot on the front's curve (A, M and B are on the fire's contour; a piece's three in a row
                // square to the view)
                float3 foot = u < .25 ? A : (u > .75 ? B : M);
                // the card's up: the camera's, so its tongues stand upright on screen where the line slopes (the bake holds
                // the 45-degree view)
                float3 w = UNITY_MATRIX_V[1].xyz;
                float3 wp = foot + w * ((v - SE_STRIP_FOOT_V) * Hc);
                o.positionCS = TransformWorldToHClip(wp);
                float fog = ComputeFogFactor(o.positionCS.z);
                // the depth nearer the camera (the foot a little, the card above it .6 of its height), the screen position kept
                float3 wpd = wp + normalize(_WorldSpaceCameraPos - wp) * (Hc * lerp(.12, .6, smoothstep(SE_STRIP_FOOT_V, SE_STRIP_FOOT_V + .3, v)));
                float4 cd = TransformWorldToHClip(wpd);
                o.positionCS.z = cd.z / cd.w * o.positionCS.w;
                // a piece shows a window of the frame (its tongues at their natural size), kept off the frame's ends
                float ww = s.P.z;
                float tu = ww > 0 ? lerp(.1, .9 - ww, frac(seed * .3719)) + u * ww : u;
                o.uv = float2(tu, v);
                float fr = clamp(s.P.x, 0, 63.999);
                o.data = float4(fr, heat, seed, fog);
                o.data2 = float4(-TransformWorldToView(wpd).z, max(Hc * .3, .03), s.P.w, u + (ww > 0 ? 2 : 0));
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
                // checkpoint 2b: the strip's ends melt into its overlapping neighbours (no lone thin tongue at a hard end); a
                // piece's wider, so it reads as one flame, not a cut-out
                float lu = i.data2.w, ew = lu > 1.5 ? .3 : .16;
                lu -= lu > 1.5 ? 2 : 0;
                fade *= smoothstep(0, ew, lu) * smoothstep(1, 1 - ew, lu);
                fade *= smoothstep(.002, .055, i.uv.y);   // and its foot, where the frame's lower edge cut a flame off flat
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
