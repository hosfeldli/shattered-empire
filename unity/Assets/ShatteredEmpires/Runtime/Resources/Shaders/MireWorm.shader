// The Worm (2026-12-19; MireWorms.cs, server mireWorm.js): the Mire fused into one ridged tar worm. One procedural
// instanced draw for the body segments and one for the maw (HordeBatch records, 64 bytes, the creatures' layout):
//   posYaw  xyz centre (world), w radius (world units)
//   motion  xyz forward (toward the head, unit, world), w length along it (world units)
//   events  x glow (0..1, falls with its health), y seed, z melt (0 solid .. 1 sinking into the slick), w unused
//   extra   x roll (radians), y segment index from the head (-1 the maw), z, w unused
// Mesh: local +z forward, radius 1, length 1; vertex colour a = 0 molten (the bands in the grooves, the throat),
// g = 0 a tooth. The look: the Mire's glossy black tar, but its own glow pattern: molten bands between the segments
// with a pulse running from the tail to the maw, unlike the creatures' scattered cracks.
Shader "SE/MireWorm"
{
    Properties
    {
        _Gloss ("Wet gloss", Range(0, 1)) = .85
        _Ember ("Ember colour", Color) = (1, .34, .06, 1)
        _BandStrength ("Band strength", Float) = 3.4
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off

        HLSLINCLUDE
        #include "SECommon.hlsl"
        struct HordeInstance { float4 posYaw; float4 motion; float4 events; float4 extra; };
        StructuredBuffer<HordeInstance> _Horde;
        float _HordeTime, _Gloss, _BandStrength;
        float4 _Ember;

        float MW_Hash(float3 p) { p = frac(p * .3183099 + .1); p *= 17.0; return frac(p.x * p.y * p.z * (p.x + p.y + p.z)); }

        void MW_Vertex(uint id, float3 p, float3 n, float4 vcolor, out float3 positionWS, out float3 normalWS, out float4 data)
        {
            HordeInstance h = _Horde[id];
            float T = _HordeTime;
            float3 F = normalize(h.motion.xyz + float3(0, 1e-5, 0));
            float3 upRef = abs(F.y) > .97 ? float3(1, 0, 0) : float3(0, 1, 0);
            float3 R = normalize(cross(upRef, F));
            float3 U = cross(F, R);
            float s, c; sincos(h.extra.x, s, c);
            float3 R2 = R * c + U * s, U2 = U * c - R * s;
            float rad = h.posYaw.w, len = h.motion.w, melt = h.events.z;
            // breathing: the ridges swell in turn down the body; melting: the tar sags, slumps and wobbles into the slick
            float swell = 1 + .05 * sin(T * 3 - h.extra.y * .8);
            float3 lp = float3(p.xy * swell, p.z);
            float wob = sin(T * 2.3 + p.x * 3.1 + h.events.y) * cos(T * 1.7 + p.y * 2.7) * .35 * melt;
            lp.xy *= 1 + wob;
            lp.y -= melt * .35 * saturate(lp.y + 1);
            lp.xy *= 1 + melt * .4;
            positionWS = h.posYaw.xyz + (R2 * lp.x + U2 * lp.y) * rad + F * lp.z * len;
            normalWS = normalize(R2 * n.x + U2 * n.y + F * n.z * saturate(rad / max(len, 1e-4)));
            // data: x glow (molten), y tooth, z melt, w segment index
            data = float4((1 - vcolor.a) * h.events.x, 1 - vcolor.g, melt, h.extra.y);
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fog

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float4 data : TEXCOORD2;
                float fogCoord : TEXCOORD3;
            };

            Varyings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                Varyings o;
                float3 p, n; float4 d;
                MW_Vertex(instanceID, v.positionOS, v.normalOS, v.vcolor, p, n, d);
                o.positionWS = p; o.normalWS = n; o.data = d;
                o.positionCS = TransformWorldToHClip(p);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize((float3)i.normalWS);
                // Cull Off (the procedural meshes' winding is not relied on): the normals are explicit and point outward
                float T = _HordeTime;
                half3 albedo = lerp(half3(.02h, .018h, .02h), half3(.16h, .13h, .1h), (half)i.data.y);   // tar, or a dull bone-dark tooth
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                half3 color = SE_Shade(albedo, i.positionWS, n, 0);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                color += SE_Specular(n, viewDir, sun, (half)_Gloss, sun.shadowAttenuation) * 1.5h;
                half rim = pow(1.0h - saturate(dot(n, viewDir)), 4.0h);
                color += half3(.06h, .065h, .08h) * rim;
                // the bands: a pulse runs from the tail to the maw (segment index falls toward the head)
                float pulse = .55 + .45 * sin(T * 4.5 + i.data.w * .9);
                float throat = i.data.w < -.5 ? 1.4 : 1;
                float ember = i.data.x * pulse * throat * (1 - .6 * i.data.z);
                // a few cracks in the hide (sparse, like the slick's)
                float crack = step(.985, MW_Hash(floor(i.positionWS * 60))) * .5 * (1 - i.data.y);
                color += (half3)_Ember.rgb * (half)((ember * _BandStrength) + crack);
                if (any(isnan(color)) || any(isinf(color))) color = albedo;
                color = clamp(color, 0, 12.0h);
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; };
            struct V2F { float4 positionCS : SV_POSITION; };
            V2F vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                float3 p, n; float4 d;
                MW_Vertex(instanceID, v.positionOS, v.normalOS, v.vcolor, p, n, d);
                V2F o;
                o.positionCS = SE_ShadowPositionCS(p, n);
                return o;
            }
            half4 frag(V2F i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; };
            struct V2F { float4 positionCS : SV_POSITION; };
            V2F vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                float3 p, n; float4 d;
                MW_Vertex(instanceID, v.positionOS, v.normalOS, v.vcolor, p, n, d);
                V2F o;
                o.positionCS = TransformWorldToHClip(p);
                return o;
            }
            half4 frag(V2F i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
