// fb/treelook (2026-12-29, research report: readability under canopy): the silhouette of an own ground unit where something
// stands between it and the camera (mostly crowns): a proxy volume round the unit (a box round a vehicle, an ellipsoid round a
// squad, a man's outline per soldier close in; UnitRenderer.TreeLook.cs), drawn after the opaque and cutout geometry with ZTest Greater, so only its hidden part
// shows, as a soft team-colour fill with a brighter rim. Instanced from the InstanceBatch buffer (no per-unit material).
// Off with -perf-off xray.
Shader "SE/XRay"
{
    Properties
    {
        [HideInInspector] _Flat ("One flat tint (vehicles)", Float) = 0
        [HideInInspector] _Foot ("Volume's foot below its origin (share of its height)", Float) = 0.5
        [HideInInspector] _StencilComp ("Stencil compare (6 not equal: each pixel once)", Float) = 8
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-20" }
        Pass
        {
            Name "XRay"
            Tags { "LightMode" = "UniversalForward" }
            ZTest Greater ZWrite Off Cull Back
            Stencil { Ref 8 ReadMask 8 WriteMask 8 Comp [_StencilComp] Pass Replace }
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            struct SEInstance { float4 row0, row1, row2, color; };
            StructuredBuffer<SEInstance> _Instances;
            float4 _SE_ImageOffset;
            CBUFFER_START(UnityPerMaterial)
                float _Flat, _Foot, _StencilComp;
            CBUFFER_END
            float _SE_SoftParticles;   // 1 when the camera depth texture is there (as Billboard.shader)
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 positionWS : TEXCOORD1; nointerpolation float4 color : TEXCOORD2; nointerpolation float ground : TEXCOORD3; };
            Varyings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                SEInstance inst = _Instances[instanceID];
                float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
                Varyings o;
                o.positionWS = mul(m, float4(v.positionOS, 1)) + float3(_SE_ImageOffset.x, 0, 0);
                o.normalWS = normalize(mul((float3x3)m, v.normalOS));
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = inst.color;
                o.ground = inst.row1.w - _Foot * abs(inst.row1.y);   // the volume's foot
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float3 view = normalize(_WorldSpaceCameraPos - i.positionWS);
                half rim = (half)pow(1.0 - saturate(dot(normalize(i.normalWS), view)), 2.0);
                half3 team = (half3)i.color.rgb;
                rim = lerp(rim, .5h, (half)_Flat);   // a vehicle's parts overlap: one tint, whichever is drawn first
                half a = (half)i.color.a * (.38h + .62h * rim);
                // groundfix (2026-12-29, review: a blue wedge on the ground under a selected tank, its gun and flanks tinted): only
                // what really stands in front of the unit shows it, a crown or a building well nearer the camera; not the unit's own
                // hull, barrel or tracks sticking out of the proxy, nor the ground it stands on cutting the proxy's lower edge
                if (_SE_SoftParticles > .5)
                {
                    float scene = LinearEyeDepth(SampleSceneDepth(GetNormalizedScreenSpaceUV(i.positionCS)), _ZBufferParams);
                    float here = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                    a *= (half)smoothstep(.07, .17, here - scene);
                    // fb/xraymen (2026-12-30): and only what stands clearly taller than a man (.07): grass blades and the men in front
                    // of him do not hide a unit. The point the camera sees lies on the same ray, at the ratio of the two depths.
                    float seen = _WorldSpaceCameraPos.y + (i.positionWS.y - _WorldSpaceCameraPos.y) * scene / max(here, 1e-4);
                    a *= (half)smoothstep(.10, .14, seen - i.ground);
                }
                clip(a - .004h);
                return half4(team * (.75h + .6h * rim), a);
            }
            ENDHLSL
        }
    }
}
