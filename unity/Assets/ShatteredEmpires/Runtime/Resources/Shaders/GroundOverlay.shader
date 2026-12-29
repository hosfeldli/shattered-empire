// Draped ground overlays: streets, verges, kerbs, base plazas, socket pads, painted markings and field pads
// (CityRenderer's street mesh). These are thin layers a few millimetres apart that follow the terrain, and
// depth alone cannot order them: their tessellations differ from each other and from the terrain mesh, and
// the match camera is orthographic at long range, so they used to z-fight and stripe.
//
// Ordering is by painter's order instead: the CPU emits the mesh layer by layer (lowest lift first), and
// the colour pass is pulled toward the camera along the view ray (no change in screen position, only
// depth) so every layer passes the depth test against the terrain and against the layers below it; the
// last layer written wins, exactly once per pixel order. A separate unbiased depth pass writes the true
// surface depth, so units, buildings, water and bridges drawn later still test against the real ground
// (feet are not cut off, water does not cover bridge decks).
// Same vertex layout and instance buffer as SE/InstancedLit.
Shader "SE/GroundOverlay"
{
    Properties
    {
        _Gloss ("Gloss", Range(0, 1)) = 0.1
        _ViewBias ("Colour pass pull toward the camera (world units)", Float) = 0.035
        _ViewBiasOrtho ("Extra pull per unit of orthographic half-height", Float) = 0.0015
    }
    SubShader
    {
        // after the terrain (Geometry-10), before buildings, units and props (Geometry)
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry-5" }
        Cull Back

        HLSLINCLUDE
        #include "SECommon.hlsl"
        #include "SESurfaces.hlsl"
        #include "SEBaseYard.hlsl"
        #include "SERoads.hlsl"   // roads art 2026-12-13: country roads, verges, ditches, bridge decks
        struct SEInstance { float4 row0, row1, row2, color; };
        StructuredBuffer<SEInstance> _Instances;
        float4 _SE_ImageOffset;
        float _Gloss, _ViewBias, _ViewBiasOrtho;

        float3 SE_OverlayWorld(uint id, float3 positionOS)
        {
            SEInstance inst = _Instances[id];
            float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
            return mul(m, float4(positionOS, 1.0)) + float3(_SE_ImageOffset.x, 0, 0);
        }
        ENDHLSL

        // The true surface depth, written before the colour (URP draws SRPDefaultUnlit ahead of UniversalForward).
        // Order does not matter for correctness: the colour pass is biased past it either way.
        Pass
        {
            Name "OverlayDepth"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float3 positionOS : POSITION; };
            float4 vert(Attributes v, uint id : SV_InstanceID) : SV_POSITION { return TransformWorldToHClip(SE_OverlayWorld(id, v.positionOS)); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            ZWrite Off ZTest LEqual
            // fb/baseground: a held base's hardstand fades into the terrain at its rim (alpha); everything else is opaque (alpha 1)
            Blend SrcAlpha OneMinusSrcAlpha
            // fb/craters: marks paved ground (plazas, streets, yards) for SE/CraterGround, which shades shell holes there as broken
            // concrete. fb/baseground: the PavedMark pass below does it instead, leaving a base's gravel hardstand unmarked
            // (craters there are dug in earth); with -perf-off baseground no gravel is drawn and every pixel is marked as before.
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fog

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; float2 uv : TEXCOORD0; float2 surface : TEXCOORD1; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                float fogCoord : TEXCOORD3;
                float3 materialPos : TEXCOORD4;
                nointerpolation uint surface : TEXCOORD5;
                float2 uv : TEXCOORD6;
            };

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                Varyings o;
                float3 p = SE_OverlayWorld(id, v.positionOS);
                o.positionWS = p;
                o.normalWS = normalize(v.normalOS);
                SEInstance inst = _Instances[id];
                // artaudit 2026-12-23: a country road band split across its width (CityRenderer.RoadStrip) carries its strip in the
                // vertex alpha (16 j + n: strip j of n, counted from the uv-0 edge), so uv.x still runs 0..1 across the whole band
                uint strip = (uint)round(v.vcolor.a * 255.0);
                bool split = strip < 255u && (strip & 15u) > 1u;
                o.color = half4(inst.color.rgb * v.vcolor.rgb, inst.color.a * (split ? 1.0 : v.vcolor.a));
                // Pull along the ray to the eye: for an orthographic camera that is the camera's back vector,
                // for a perspective one the direction to the eye; either way the pixel stays where it is.
                // (the telephoto match camera: the same pull as the orthographic one at that zoom, from its eye offset)
                float bias = _ViewBias + (unity_OrthoParams.w > .5 ? unity_OrthoParams.y * _ViewBiasOrtho : _SE_EyeOffset * .36 * _ViewBiasOrtho);
                o.positionCS = TransformWorldToHClip(p + GetWorldSpaceNormalizeViewDir(p) * bias);
                o.fogCoord = ComputeFogFactor(TransformWorldToHClip(p).z);
                o.materialPos = v.positionOS;
                o.surface = (uint)v.surface.x;
                o.uv = v.uv;
                if (split) o.uv.x = ((float)(strip >> 4) + v.uv.x) / (float)(strip & 15u);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                half3 albedo = i.color.rgb;
                half photoVariation = 1.0h;
                half smoothness = _Gloss;
                half alpha = 1.0h;
                half lieShade = 1.0h;   // fb/terrainlook: a country road shares the ground's hollow shade (SE_HollowShade)
                // base-art 2026-12-13: bits 16/32/64 flag a held base's yard surfaces (SEBaseYard.hlsl); the low bits are the kind
                uint kind = i.surface & 15u;
                if ((i.surface & 128u) != 0u)
                {
                    // roads art 2026-12-13: bit 128 flags a country road band (SERoads.hlsl); the low bits are the kind
                    half roadHeight = 1.0h, roadGloss = smoothness;
                    albedo = SE_Road(albedo, i.positionWS, i.surface, i.uv, roadHeight, roadGloss);
                    smoothness = roadGloss;
                    n = SE_Relief(i.positionWS, n, roadHeight, .0010h);
                    lieShade = SE_HollowShade(SE_LieOfLand(i.positionWS));
                }
                else if (i.surface >= 16u)
                {
                    half yardHeight = 1.0h, yardGloss = smoothness;
                    // fb/baseground: bit 256 (without the road bit 128) selects the compound's one material scheme
                    if ((i.surface & 256u) != 0u) albedo = SE_BaseYard2(albedo, i.positionWS, i.surface, i.uv, yardHeight, yardGloss, alpha);
                    else albedo = SE_BaseYard(albedo, i.positionWS, i.surface, i.uv, yardHeight, yardGloss);
                    smoothness = yardGloss;
                    n = SE_Relief(i.positionWS, n, yardHeight, .0009h);
                }
                if (kind != 0u)
                {
                    half4 surface = SE_Surface(i.materialPos, n, kind);
                    smoothness = i.surface >= 16u ? smoothness : surface.b;
                    if ((i.surface & 256u) != 0u && (i.surface & 128u) == 0u) { /* fb/baseground: the yard scheme carries its own detail */ }
                    else
                    if (SE_HasPhoto(kind))
                    {
                        half3 photo = SE_Architecture(i.materialPos, n, kind);
                        half luminance = dot(photo, half3(.25h, .60h, .15h));
                        half average = kind == 1u ? .32h : kind == 2u ? .13h : kind == 3u ? .25h : .15h;
                        photoVariation = clamp(luminance / average, kind == 2u ? .60h : .82h, kind == 2u ? 1.42h : 1.20h);
                        n = SE_Relief(i.positionWS, n, luminance, kind == 2u ? .0007h : .0003h);
                    }
                    else
                    {
                        albedo *= (0.58h + surface.r * 0.53h) * (1.0h - surface.a * 0.15h);
                        n = SE_Relief(i.positionWS, n, surface.g, kind == 8u ? .00035h : .0015h);
                    }
                }
                half3 color = SE_Shade(SRGBToLinear(saturate(albedo)) * photoVariation * lieShade, i.positionWS, n, i.color.a * _SE_CityPower);
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half spec = pow(saturate(dot(n, normalize(sun.direction + viewDir))), lerp(12.0h, 78.0h, smoothness))
                    * smoothness * smoothness * sun.shadowAttenuation;
                color += sun.color * spec * _SE_Glare;
                if (any(isnan(color)) || any(isinf(color))) color = SRGBToLinear(saturate(albedo)) * .35h;
                color = clamp(color, 0, 12.0h);
                clip(alpha - .004h);
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), alpha);
            }
            ENDHLSL
        }

        // fb/baseground: the paved mark for SE/CraterGround (stencil bit 16), drawn with the colour pass's pull toward the camera.
        // Everything the overlay draws is paved except a held base's gravel hardstand (yard bit 16 + scheme bit 256, soil kind
        // 10), where a crater is dug in earth like the land round it. The forward renderer draws UniversalForwardOnly after
        // UniversalForward for the same object, so this costs one cheap extra pass over the overlay.
        Pass
        {
            Name "PavedMark"
            Tags { "LightMode" = "UniversalForwardOnly" }
            ZWrite Off ZTest LEqual ColorMask 0
            Stencil { Ref 16 WriteMask 16 Comp Always Pass Replace }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float3 positionOS : POSITION; float2 surface : TEXCOORD1; };
            struct Varyings { float4 positionCS : SV_POSITION; nointerpolation uint surface : TEXCOORD0; };
            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                Varyings o;
                float3 p = SE_OverlayWorld(id, v.positionOS);
                float bias = _ViewBias + (unity_OrthoParams.w > .5 ? unity_OrthoParams.y * _ViewBiasOrtho : _SE_EyeOffset * .36 * _ViewBiasOrtho);
                o.positionCS = TransformWorldToHClip(p + GetWorldSpaceNormalizeViewDir(p) * bias);
                o.surface = (uint)v.surface.x;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                if ((i.surface & (16u | 128u | 256u)) == (16u | 256u) && (i.surface & 15u) == 10u) discard;
                return 0;
            }
            ENDHLSL
        }

        // Prepass / depth texture: the true surface.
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
            float4 vert(Attributes v, uint id : SV_InstanceID) : SV_POSITION { return TransformWorldToHClip(SE_OverlayWorld(id, v.positionOS)); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
