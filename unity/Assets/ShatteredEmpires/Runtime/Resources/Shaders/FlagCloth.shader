// Trailer pass 4 (user: "the flag reads as a plain panel; make a cloth flag that waves in the wind, with a team emblem").
// A captured site's flag (EffectsRenderer.FlagRaise.cs): a grid mesh (u along the fly from the hoist, v up) bent in the
// vertex shader into a travelling wave that grows toward the free end, with a faster flutter on top and a droop that a
// slow rise lets hang; normals come from the same wave. The fragment draws the colours: the side's field, a pale hoist
// band, and the emblem (a ring round a five-pointed star) in off-white, with a fine weave and the folds' light and shade.
// Two-sided, lit by the sun (with its shadows) and the ambient light, fogged like the scene; casts a shadow.
Shader "SE/FlagCloth"
{
    Properties
    {
        _FlagColor ("Team colour", Color) = (.6, .1, .1, 1)
        _FlagTime ("Wave time", Float) = 0
        _FlagDroop ("Droop 0..1", Float) = .2
        _FlagSize ("Size (w, h)", Vector) = (.11, .068, 0, 0)
    }
    HLSLINCLUDE
    #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
    CBUFFER_START(UnityPerMaterial)
    float4 _FlagColor;
    float _FlagTime, _FlagDroop;
    float4 _FlagSize;
    CBUFFER_END
    float4 _SE_ImageOffset;

    // the cloth's displacement at (u, v) in object space (x along the fly, y up, z out of the cloth) and its normal
    float3 FlagBend(float2 uv, out float3 normal)
    {
        float W = _FlagSize.x, H = _FlagSize.y, t = _FlagTime;
        float a = pow(uv.x, 1.25);
        float k = 9.0, w = 6.2;
        float ph = uv.x * k - t * w + uv.y * .9;
        float amp = W * (.07 + .05 * _FlagDroop);
        float z = sin(ph) * amp * a + sin(uv.x * 23 - t * 15 + uv.y * 3) * W * .012 * a;
        float dz = (cos(ph) * k * amp * a + sin(ph) * amp * 1.25 * pow(max(uv.x, 1e-3), .25)) / W;   // dz/dx
        float x = uv.x * W * (1 - .05 * a * (1 - cos(ph)) * .5);
        float y = uv.y * H - _FlagDroop * H * .55 * uv.x * uv.x - (1 - uv.y) * H * .06 * _FlagDroop * uv.x;
        normal = normalize(float3(-dz, 0, 1));
        return float3(x, y, z);
    }
    ENDHLSL
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; float2 uv : TEXCOORD2; float fog : TEXCOORD3; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 n;
                float3 p = FlagBend(v.uv, n);
                o.positionWS = TransformObjectToWorld(p) + float3(_SE_ImageOffset.x, 0, 0);
                o.normalWS = TransformObjectToWorldNormal(n);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // signed distance to a five-pointed star of outer radius r (Inigo Quilez)
            float Star(float2 p, float r, float rf)
            {
                const float2 k1 = float2(0.809016994375, -0.587785252292);
                const float2 k2 = float2(-k1.x, k1.y);
                p.x = abs(p.x);
                p -= 2.0 * max(dot(k1, p), 0.0) * k1;
                p -= 2.0 * max(dot(k2, p), 0.0) * k2;
                p.x = abs(p.x);
                p.y -= r;
                float2 ba = rf * float2(-k1.y, k1.x) - float2(0, 1);
                float h = clamp(dot(p, ba) / dot(ba, ba), 0.0, r);
                return length(p - ba * h) * sign(p.y * ba.x - p.x * ba.y);
            }

            half4 frag(Varyings i, bool front : SV_IsFrontFace) : SV_Target
            {
                float3 n = normalize(i.normalWS) * (front ? 1 : -1);
                float W = _FlagSize.x, H = _FlagSize.y;
                // the colours: field, hoist band, the emblem centred a little toward the hoist (mirrored on the back)
                float2 q = float2((i.uv.x - .42) * W / H, i.uv.y - .5);
                float aa = fwidth(q.y) * 1.2;
                float ring = abs(length(q) - .3) - .035;
                float star = Star(float2(q.x, q.y + .01), .22, .45);
                float emblem = 1 - smoothstep(-aa, aa, min(ring, star));
                float hoist = 1 - smoothstep(.07 - aa, .07 + aa, i.uv.x);
                float edge = smoothstep(.985 - aa, .985 + aa, i.uv.x) + (1 - smoothstep(.03 - aa, .03 + aa, i.uv.y)) + smoothstep(.97 - aa, .97 + aa, i.uv.y);
                half3 field = _FlagColor.rgb;
                half3 pale = half3(.86h, .84h, .78h);
                half3 albedo = lerp(field, pale, saturate(emblem + hoist * .85));
                albedo *= 1 - saturate(edge) * .25;
                // a fine weave, faded out where it is under a pixel
                float2 wv = i.uv * float2(W, H) * 1400;
                float weave = (sin(wv.x) * sin(wv.y)) * (1 - saturate(fwidth(wv.x) * .25));
                albedo *= 1 + weave * .05;
                // light: the sun through the cloth's folds (a little light passes through the thin cloth), the ambient
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float ndl = dot(n, sun.direction);
                float lit = saturate(ndl) + saturate(-ndl) * .3;
                half3 col = albedo * (sun.color * lit * sun.shadowAttenuation + SampleSH(n) * .9);
                col = MixFog(col, i.fog);
                return half4(col, 1);
            }
            ENDHLSL
        }
        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            Cull Off
            ZWrite On
            ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
            float3 _LightDirection;
            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            float4 vert(Attributes v) : SV_POSITION
            {
                float3 n;
                float3 p = FlagBend(v.uv, n);
                float3 ws = TransformObjectToWorld(p) + float3(_SE_ImageOffset.x, 0, 0);
                float3 nw = TransformObjectToWorldNormal(n);
                float4 cs = TransformWorldToHClip(ApplyShadowBias(ws, nw, _LightDirection));
            #if UNITY_REVERSED_Z
                cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
            #else
                cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
            #endif
                return cs;
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
