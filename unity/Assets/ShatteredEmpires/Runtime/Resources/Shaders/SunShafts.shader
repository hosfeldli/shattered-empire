// Sun shafts (SunShafts.cs, world round 3; Ultra only): single scattering of sunlight in the low haze. Each pixel's ray is
// marched (12 jittered steps) from the eye to the opaque surface or a reach limit; at every step the air is lit by the
// sun through the main-light shadow map (ridges, buildings, trees) and the drifting cloud shadows (SE_CloudShadow, the
// same field that shades the ground), weighted by a haze density that thins with height and a forward-scattering phase.
// The result is added over the scene: beams through cloud gaps and between buildings, darker lanes in their shadows.
// Rays come from SunShafts.cs as world-space corner rays (exact for perspective and orthographic cameras).
Shader "SE/SunShafts"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-30" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "SunShafts"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "SECommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float4x4 _SE_ShaftRayO;   // rows: world ray origin at the screen corners (bottom-left, bottom-right, top-left, top-right)
            float4x4 _SE_ShaftRayD;   // rows: world ray direction at the same corners (forward component 1)
            float4 _SE_ShaftCam;      // x orthographic, y near, z far
            float4 _SE_ShaftParams;   // x strength, y reach (world units), z haze scale height

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 origin : TEXCOORD0; float3 ray : TEXCOORD1; };

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionCS = float4(v.positionOS.xy, UNITY_NEAR_CLIP_VALUE, 1);
                float su = v.positionOS.x * .5 + .5;
                float sv = v.positionOS.y * _ProjectionParams.x * .5 + .5;
                o.origin = lerp(lerp(_SE_ShaftRayO[0].xyz, _SE_ShaftRayO[1].xyz, su), lerp(_SE_ShaftRayO[2].xyz, _SE_ShaftRayO[3].xyz, su), sv);
                o.ray = lerp(lerp(_SE_ShaftRayD[0].xyz, _SE_ShaftRayD[1].xyz, su), lerp(_SE_ShaftRayD[2].xyz, _SE_ShaftRayD[3].xyz, su), sv);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 uv = GetNormalizedScreenSpaceUV(i.positionCS);
                float raw = SampleSceneDepth(uv);
                #if UNITY_REVERSED_Z
                    bool sky = raw <= 1e-7;
                    float depth01 = 1 - raw;
                #else
                    bool sky = raw >= 1 - 1e-7;
                    float depth01 = raw;
                #endif
                float eyeDepth = _SE_ShaftCam.x > .5 ? lerp(_SE_ShaftCam.y, _SE_ShaftCam.z, depth01) : LinearEyeDepth(raw, _ZBufferParams);
                float rayScale = max(length(i.ray), 1e-6);
                float3 dir = i.ray / rayScale;
                float dist = min(sky ? 1e5 : eyeDepth * rayScale, _SE_ShaftParams.y);
                float3 sun = normalize(_MainLightPosition.xyz);
                // forward-scattering phase (Henyey-Greenstein, g .72) plus a little isotropic light
                float cosT = dot(dir, sun);
                float g = .72;
                float phase = (1 - g * g) / pow(max(1 + g * g - 2 * g * cosT, 1e-3), 1.5) * .08 + .05;
                // only fairly horizontal rays cross much low air
                float horizontal = saturate(1.2 - abs(dir.y) * 1.5);
                if (horizontal <= 0 || dist <= .01) return 0;
                const int STEPS = 12;
                float jitter = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(.06711056, .00583715))));
                float stepLen = dist / STEPS, inscatter = 0;
                [loop] for (int s = 0; s < STEPS; s++)
                {
                    float3 p = i.origin + dir * ((s + jitter) * stepLen);
                    float density = exp(-max(p.y, 0) / _SE_ShaftParams.z);
                    float shadow = MainLightRealtimeShadow(TransformWorldToShadowCoord(p));
                    float lit = shadow * saturate(1 - SE_CloudShadow(p) * 1.25);
                    inscatter += max(lit, 0) * density;
                }
                inscatter *= stepLen / _SE_ShaftParams.y;   // the fraction of the reach this ray crosses
                half3 color = _MainLightColor.rgb * (half)(inscatter * phase * horizontal * _SE_ShaftParams.x);
                return half4(color, 0);
            }
            ENDHLSL
        }
    }
}
