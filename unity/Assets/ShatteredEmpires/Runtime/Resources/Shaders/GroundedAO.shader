// fb/grassfix (2026-12-29): URP's ambient occlusion with the GPU grass taken as the ground it stands on. The occlusion reads a
// copy of the depth made after the blades are drawn, so every gap between two blades counted as a dark corner: close in the
// sward went near black. Here a pixel that lies within a blade's height of the grass map's ground (Rendering/GrassField.cs) is
// moved along its view ray onto that ground before the occlusion is worked out; units, trees and buildings keep their contact
// shade on it. Only the first pass (the estimate) is ours, around URP's own SSAO.hlsl; the blurs and blends are URP's passes in
// its order (the feature picks passes by number). Set on the renderer feature by Effects/Atmosphere.cs.
Shader "Hidden/SE/GroundedAO"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        // 0 - Occlusion estimation
        Pass
        {
            Name "SSAO_Occlusion"
            ZTest Always ZWrite Off Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment SE_GroundedSSAO
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #pragma multi_compile_local_fragment _INTERLEAVED_GRADIENT _BLUE_NOISE
            #pragma multi_compile_local_fragment _SOURCE_DEPTH_LOW _SOURCE_DEPTH_MEDIUM _SOURCE_DEPTH_HIGH _SOURCE_DEPTH_NORMALS
            #pragma multi_compile_local_fragment _ _ORTHOGRAPHIC
            #pragma multi_compile_local_fragment _SAMPLE_COUNT_LOW _SAMPLE_COUNT_MEDIUM _SAMPLE_COUNT_HIGH
            #include_with_pragmas "Packages/com.unity.render-pipelines.core/ShaderLibrary/FoveatedRenderingKeywords.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            float4 _SE_GrassField, _SE_GrassRect;            // x on; xy map min, z 1 / size (GrassField.Generate)
            TEXTURE2D_FLOAT(_SE_GrassHeight);                // the grass map: r ground height, gb its normal's x and z, a ground drawn there
            float SE_SceneDepth(float2 uv) { return SampleSceneDepth(uv); }
            float SE_GroundedDepth(float2 uv)
            {
                float raw = SampleSceneDepth(uv);
                UNITY_BRANCH if (_SE_GrassField.x > .5 && raw > 0.00001)
                {
                    float3 wp = ComputeWorldSpacePosition(uv, raw, UNITY_MATRIX_I_VP), v = normalize(wp - _WorldSpaceCameraPos), q = wp;
                    float k = 0.0;
                    // three steps along the view ray: each lands on the tilt of the ground under the last, so on a crease or a
                    // rounded bank the pixels of a blade and of the ground beside it end on one surface (one step left them
                    // apart, and the occlusion read corners there)
                    [unroll] for (int i = 0; i < 3; i++)
                    {
                        float2 gr = (q.xz - _SE_GrassRect.xy) * _SE_GrassRect.z;
                        if (any(gr <= 0.0) || any(gr >= 1.0)) { k = i == 0 ? 0.0 : k; break; }
                        float4 g = SAMPLE_TEXTURE2D_LOD(_SE_GrassHeight, sampler_LinearClamp, gr, 0);
                        // the height above the slope itself: straight up, a blade leaning out from a steep bank reads taller
                        float3 n = float3(g.g, sqrt(saturate(1.0 - g.g * g.g - g.b * g.b)), g.b);
                        float up = (q.y - g.r) * n.y, into = -dot(v, n);
                        if (i == 0)
                        {
                            // (blades stand up to about .043, reeds .075; what is taller goes back to its own depth slowly, or
                            // a trunk would show a dark line where the shift ends)
                            k = g.a > .9 && up > -.01 && into > .04 ? 1.0 - smoothstep(.055, .110, up) : 0.0;
                            if (k <= 0.0) break;
                        }
                        q += v * (up / max(into, .06));
                    }
                    if (k > 0.0)
                    {
                        float4 c = mul(UNITY_MATRIX_VP, float4(lerp(wp, q, k), 1.0));
                        raw = c.z / c.w;
                    }
                }
                return raw;
            }
            #define SampleSceneDepth SE_GroundedDepth
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/SSAO.hlsl"

            // where the ground falls away from the eye a blade's height reaches far along the ray and the shift above lands
            // beside the real ground: near the ground the occlusion fades out as the view gets that flat
            half4 SE_GroundedSSAO(Varyings input) : SV_Target
            {
                half4 r = SSAO(input);
                float raw = SE_SceneDepth(input.texcoord);
                UNITY_BRANCH if (_SE_GrassField.x > .5 && r.x > 0.0 && raw > 0.00001)
                {
                    float3 wp = ComputeWorldSpacePosition(input.texcoord, raw, UNITY_MATRIX_I_VP);
                    float2 gr = (wp.xz - _SE_GrassRect.xy) * _SE_GrassRect.z;
                    if (all(gr > 0.0) && all(gr < 1.0))
                    {
                        float4 g = SAMPLE_TEXTURE2D_LOD(_SE_GrassHeight, sampler_LinearClamp, gr, 0);
                        float3 n = float3(g.g, sqrt(saturate(1.0 - g.g * g.g - g.b * g.b)), g.b);
                        float low = g.a > .9 ? 1.0 - smoothstep(.055, .110, (wp.y - g.r) * n.y) : 0.0;
                        r.x *= 1.0 - low * (1.0 - smoothstep(.15, .40, -dot(normalize(wp - _WorldSpaceCameraPos), n)));
                    }
                }
                return r;
            }
            ENDHLSL
        }

        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_BILATERAL_HORIZONTALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_BILATERAL_VERTICALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_BILATERAL_FINALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_BILATERAL_FINALBLUR_AFTEROPAQUE"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_GAUSSIAN_HORIZONTALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_GAUSSIAN_VERTICALBLUR"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_GAUSSIAN_VERTICALBLUR_AFTEROPAQUE"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_KAWASE"
        UsePass "Hidden/Universal Render Pipeline/ScreenSpaceAmbientOcclusion/SSAO_KAWASE_AFTEROPAQUE"
    }
}
