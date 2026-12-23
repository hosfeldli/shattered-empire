// The Mire's heap (R7 R8 R21 R56; MireSurface.cs): one continuous surface over every hex whose creatures have fused (the
// server's density field, MireField.cs). The mesh is a terrain-hugging grid per 8x8-hex chunk; this shader lifts it by
// the field (MireHeap.hlsl): the creatures in each hex are read from two RGBA32 field textures (the previous and the
// current target, blended by _MireBlend), turned into a heap height that rises with density and the server's pile, and
// interpolated over the hex lattice, then broken into mounds and towers where it is tall. Below the fuse threshold it
// sinks under the ground (the bodies run free there), with a noisy edge so the mass reads as merging blobs that pinch
// off. Burning ground never fuses.
// 2026-12-20 (mirevol lane; the user: "volumetric when dense", "too liquidy"): it was a glossy tar slick a metre or two
// thick; now it is a heap of bodies: the height follows the density (thin edges stay low, one layer ~4 m, the densest
// cores 7-14 m with mounds and towers), the surface is drawn as two layers of crawling, twitching chitin shells with legs
// and ember eyes over dark matte crevices (MireCarpet), with no wet sheen; the creatures (SE/MireCreature) clamber over it.
//   field texel: r = q (mass: creatures = (q/255)^2 x cap x layers), g = pile (decimetres), b = meta (bits 0-2 flow, 3 burning,
//   4 on a structure, 5 trench)
//   _MireGrid = (W, H, period, wrap)   _MireParams = (fuse, cap x layers, time, cap)
Shader "SE/MireSlick"
{
    Properties
    {
        _Gloss ("Chitin gloss", Range(0, 1)) = .5
        _Ember ("Ember colour", Color) = (1, .34, .07, 1)
        _EmberStrength ("Ember strength", Float) = 1.1
        _Base ("Shell colour", Color) = (.06, .048, .042, 1)
        _Crevice ("Crevice colour", Color) = (.012, .009, .008, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+5" }
        Cull Back

        HLSLINCLUDE
        #include "SECommon.hlsl"
        #include "MireHeap.hlsl"
        float _Gloss, _EmberStrength;
        float4 _Ember, _Base, _Crevice;

        // a depth bias: the vertex moved toward the camera along its own view ray (it stays on the same pixel), by about
        // a metre at operational zoom and less closer in, so the surface wins over terrain it hugs only approximately
        float3 SlickPull(float3 p)
        {
            float3 toCam = _WorldSpaceCameraPos - p;
            float d = length(toCam);
            return p + toCam / max(d, 1e-3) * min(.004 + d * .0009, .12);
        }

        struct SlickOut { float3 positionWS; float3 normalWS; float2 map; float fused; float mass; float pile; };

        // normals: forward differences (3 heap evaluations, not 5) and only for the lit pass; the depth and shadow passes
        // take the up vector (the shadow bias barely cares)
        SlickOut MireVertex(float3 positionWS, bool normals)
        {
            SlickOut o;
            float t = _MireParams.z;
            float2 m = float2(positionWS.x, -positionWS.z);
            float fused; float3 f;
            float h = MireHeight(m, t, fused, f);
            o.normalWS = float3(0, 1, 0);
            if (normals && fused > .01)
            {
                float e = .12, fu; float3 ff;
                float hx = MireHeight(m + float2(e, 0), t, fu, ff) - h;
                float hz = MireHeight(m + float2(0, e), t, fu, ff) - h;
                // map z is Unity -z: the Unity-space gradient along z flips sign
                o.normalWS = normalize(float3(-hx / e, 1, hz / e));
            }
            o.positionWS = positionWS + float3(0, h, 0);
            o.map = m; o.fused = fused; o.mass = f.x; o.pile = f.y;
            return o;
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

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float4 data : TEXCOORD2;     // map x, map z, fused, mass
                float fogCoord : TEXCOORD3;
                float pile : TEXCOORD4;      // heap metres
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wp = TransformObjectToWorld(v.positionOS);
                SlickOut s = MireVertex(wp, true);
                o.positionWS = s.positionWS; o.normalWS = s.normalWS;
                o.data = float4(s.map, s.fused, s.mass);
                o.pile = s.pile;
                o.positionCS = TransformWorldToHClip(SlickPull(s.positionWS));
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _MireParams.z;
                float2 m = i.data.xy;
                // the edge: per-pixel noise on the interpolated fusing, so blobs merge and pinch off instead of following triangles
                float edge = (MireFbm(m * 6.1 + float2(-t * .11, t * .08)) - .5) * .55;
                clip(i.data.z + edge - .5);
                float dens = saturate(i.data.w / max(1, _MireParams.w * 2));
                float agit = saturate(.45 + dens * .8);
                // the bodies: two layers of crawling shells over dark crevices (metres)
                float eye, rnd;
                float4 c = MireCarpet(m / MIRE_M, t, agit, eye, rnd);
                half3 n = normalize((float3)i.normalWS);
                // the shells' slopes on the heap's normal (map z is Unity -z)
                float3 tn = float3(-c.y, 0, c.z) * .8;
                n = normalize(n + (half3)tn);
                float body = smoothstep(.08, .2, c.x);
                // shells: dark chitin, each a little different; crevices: near black, matte
                half3 shell = (half3)_Base.rgb * (half)(.7 + .6 * rnd);
                half3 albedo = lerp((half3)_Crevice.rgb, shell, (half)body);
                albedo = lerp((half3)(_Base.rgb * .55 + _Crevice.rgb * .45), albedo, (half)c.w);   // far: the average
                // blightfx (2026-12-22): scorched slick (napalm, flamers, burnt ground) is charred black with embers in its
                // cracks while fresh; hit flashes show which weapons land where (MireHeap.hlsl MireWoundShade)
                float3 wem = 0; float steam = 0, charred = 0;
                [branch] if (_MireWoundN.y > .5) charred = MireWoundShade(m, t, wem, steam);
                albedo = lerp(albedo, half3(.009h, .008h, .007h), (half)(charred * .9));
                eye *= 1 - charred;
                half ao = (half)lerp(.45, 1.0, body);
                half3 color = SE_Shade(albedo, i.positionWS, n, 0) * ao;
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                // a dull chitin sheen on the shells' tops only (no wet gloss)
                color += SE_Specular(n, viewDir, sun, (half)_Gloss, sun.shadowAttenuation) * (half)(.35 * body * c.w * (1 - charred));
                // ember: the eyes, and a faint smoulder deep in the crevices where the heap is compressed
                float compress = saturate(i.data.w / max(1, _MireParams.w * 2.5)) + saturate(i.pile / 8.0);
                float open = smoothstep(.55, .75, MireFbm(m * .7 + float2(-t * .012, t * .01)));
                float smoulder = pow(saturate(1 - c.x * 2.2), 4) * open * saturate(compress) * .07 * c.w;
                float pulse = .75 + .25 * sin(t * 2.1 + rnd * 17);
                float ember = (eye * 1.6 + smoulder) * pulse;
                color += (half3)_Ember.rgb * (half)(ember * _EmberStrength);
                color += (half3)wem;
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
            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 data : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                SlickOut s = MireVertex(TransformObjectToWorld(v.positionOS), false);
                o.positionCS = SE_ShadowPositionCS(s.positionWS, s.normalWS);
                o.data = float3(s.map, s.fused);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { clip(i.data.z - .5); return 0; }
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
            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 data : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                SlickOut s = MireVertex(TransformObjectToWorld(v.positionOS), false);
                o.positionCS = TransformWorldToHClip(SlickPull(s.positionWS));
                o.data = float3(s.map, s.fused);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { clip(i.data.z - .5); return 0; }
            ENDHLSL
        }
    }
}
