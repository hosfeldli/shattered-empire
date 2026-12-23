// A map event's flooded river crossing (mapevents polish, 2026-12-23; GameBootstrap.MapEvents.cs builds the mesh).
// Two materials of this shader:
//   _Bank 0 - the floodwater: one flat surface fitted to the flooded hexes. Its colour is muddy brown-green, opaque where
//     deep (it hides the river ribbon and the bases of anything standing in it) and almost clear at the margin. The edge
//     follows the hexes but is broken by noise, so no polygon outline shows. Silt swirls drift with the wind, rain rings
//     show when it rains, and the sky reflection and glints are dull.
//   _Bank 1 - the wet bank: a band draped on the ground just outside the water (and a little under its clear margin).
//     It darkens the ground multiplicatively, as soaked earth does.
// Vertex colour: r = how far inside the flood (1 inside, 0 on the flood's outline; on the bank, 1 at the waterline, 0 at
// the outer edge), g = the rising level 0..1, a = the water depth / 1.5 (world units).
// No depth texture (the project turns it off): the depth comes from the mesh, as in SE/WaterSurface.
Shader "SE/FloodWater"
{
    Properties
    {
        _WaterTex ("Wave normal rg, foam b, height a (GroundNoise.BuildWater)", 2D) = "gray" {}
        _Bank ("Wet bank band (multiply) instead of water", Float) = 0
        [Enum(UnityEngine.Rendering.BlendMode)] _Src ("Src blend", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _Dst ("Dst blend", Float) = 10
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-40" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_Src] [_Dst]
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog
            #include "SECommon.hlsl"
            TEXTURE2D(_WaterTex); SAMPLER(sampler_WaterTex);
            CBUFFER_START(UnityPerMaterial)
                float _Bank;
            CBUFFER_END

            struct Attributes { float3 positionOS : POSITION; half4 color : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 color : TEXCOORD1;
                float fogCoord : TEXCOORD2;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wp = TransformObjectToWorld(v.positionOS);
                o.positionWS = wp;
                // the bank band is draped on the ground: pulled toward the eye along the view ray (screen position kept) so
                // it wins over the terrain it only approximately follows (SE/GroundDecal)
                float bias = _Bank > .5 ? .02 + (unity_OrthoParams.w > .5 ? unity_OrthoParams.y * .0008 : _SE_EyeOffset * .36 * .0008) : 0;
                o.positionCS = TransformWorldToHClip(wp + GetWorldSpaceNormalizeViewDir(wp) * bias);
                o.color = v.color;
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.positionWS.xz;
                float t = _Time.y;
                float2 wind = normalize(_SE_Wind.xy + float2(.001, .001));
                // the outline: the interpolated "inside" value, broken by two octaves of noise so the hex edges never show
                half ragged = (half)(SE_CloudNoise(p * 1.35 + float2(3.1, 7.7)) * .65 + SE_CloudNoise(p * 4.2 - t * .01) * .35 - .5);
                half inside = (half)i.color.r + ragged * .55h;
                half rise = (half)i.color.g;
                if (_Bank > .5)
                {
                    // soaked ground: darker and browner, strongest at the waterline, gone at the band's edge
                    // (the noise only moves the band's inner part: it is always gone at its outer edge, so no polygon shows)
                    half soak = (half)i.color.r;
                    half k = saturate(smoothstep(0.0h, .8h, soak + ragged * .5h * soak) * rise * 1.1h);
                    half3 wet = half3(.66h, .62h, .52h);
                    half3 m = lerp(half3(1, 1, 1), wet, k);
                    return half4(m, 1);
                }

                float depth = i.color.a * 1.5;
                half coverage = smoothstep(.04h, .42h, inside);
                clip(coverage - .01h);
                float viewDistance = SE_ViewDistance(i.positionWS);
                half nearDetail = (half)(1.0 - smoothstep(10.0, 55.0, viewDistance));

                // slow, heavy water: two reads of the wave map drifting downwind, flattened (silt-laden floodwater is calm)
                float2 uvA = p * .09 + wind * t * .012;
                float2 uvB = float2(p.x * .4848 + p.y * .8746, p.y * .4848 - p.x * .8746) * .23 - wind * t * .008;
                half4 wa = SAMPLE_TEXTURE2D(_WaterTex, sampler_WaterTex, uvA);
                half4 wb = SAMPLE_TEXTURE2D(_WaterTex, sampler_WaterTex, uvB);
                float2 slope = (float2)((wa.rg - .5h) * 2.0h) * .6 + (float2)((wb.rg - .5h) * 2.0h) * .35;
                half4 wx = SE_WeatherAt(p);
                half rough = saturate(min(_SE_Wind.z, 3.0) * .2h + wx.b * 1.0h);
                slope *= .09 * (1.0 + rough) * lerp(1.0, .4, smoothstep(25.0, 150.0, viewDistance));
                half3 n = normalize(half3(slope.x, 1, slope.y));
                half ripple = SE_RainRipples(p, wx.g * (half)_SE_WxParams.y) * nearDetail;
                n = normalize(n + half3(ripple * .25h, 0, ripple * .18h));

                // colour: muddy brown-green, darker and more opaque with depth; silt swirls drift through it
                half depthK = (half)(1.0 - exp(-depth * 3.2));
                half silt = (half)SE_CloudNoise(p * .55 + wind * t * .02) * .6h + (half)SE_CloudNoise(p * 1.9 - wind * t * .035) * .4h;
                half3 shallowC = half3(.25h, .175h, .075h), deepC = half3(.095h, .085h, .035h);
                half3 body = lerp(shallowC, deepC, depthK);
                body *= lerp(.82h, 1.18h, silt);
                half opacity = lerp(.10h, .97h, (half)(1.0 - exp(-depth * 9.0)));

                half3 view = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half3 illumination = SE_Ambient(half3(0, 1, 0)) + sun.color * .55h * lerp(.6h, 1.0h, sun.shadowAttenuation);
                half ndv = saturate(dot(n, view));
                half fresnel = (.02h + .98h * pow(1.0h - ndv, 5.0h)) * .38h;
                half3 sky = lerp(SE_Ambient(half3(0, 1, 0)) * half3(.80h, .90h, 1.0h), half3(.22h, .26h, .28h), .45h);
                half spec = pow(saturate(dot(n, normalize(sun.direction + view))), 160.0h) * .28h * sun.shadowAttenuation
                    * lerp(1.0h, .3h, (half)smoothstep(40.0, 160.0, viewDistance));
                half3 color = body * illumination;
                if (_SE_FxLightCount > 0) color += body * SE_FxLights(i.positionWS, n) * .6h;

                // scum and foam: a thin dirty line at the waterline (where it is shallow and near the outline), and floating
                // streaks of froth where the wave map's foam field peaks
                half edgeLine = (1.0h - smoothstep(.0h, .06h, abs(inside - .22h))) * (1.0h - depthK) * .22h;
                half froth = smoothstep(.72h, .9h, wa.b * .6h + wb.b * .4h) * .22h * rise;
                half foam = saturate(edgeLine + froth) * coverage;
                half3 foamColor = illumination * half3(.42h, .36h, .26h);

                half reflectK = fresnel * (1.0h - foam);
                half alphaBody = opacity * coverage;
                half alpha = saturate(alphaBody + reflectK * coverage + spec * .5h * coverage + foam * .7h);
                half3 rgb = color * alphaBody + sky * reflectK * coverage + sun.color * spec * _SE_Glare * coverage;
                rgb = lerp(rgb / max(alpha, 1e-3h), foamColor, foam * .75h);
                return half4(SE_ApplyFog(rgb, i.positionWS, i.fogCoord), alpha);
            }
            ENDHLSL
        }
    }
}
