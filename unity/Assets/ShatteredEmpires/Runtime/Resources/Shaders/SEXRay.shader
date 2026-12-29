// fb/treelook (2026-12-29, research report: readability under canopy): the silhouette of an own ground unit where something
// stands between it and the camera (mostly crowns): a proxy volume round the unit (a box round a vehicle, an ellipsoid round a
// squad; UnitRenderer.TreeLook.cs), drawn after the opaque and cutout geometry with ZTest Greater, so only its hidden part
// shows, as a soft team-colour fill with a brighter rim. Instanced from the InstanceBatch buffer (no per-unit material).
// Off with -perf-off xray.
Shader "SE/XRay"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-20" }
        Pass
        {
            Name "XRay"
            Tags { "LightMode" = "UniversalForward" }
            ZTest Greater ZWrite Off Cull Back
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct SEInstance { float4 row0, row1, row2, color; };
            StructuredBuffer<SEInstance> _Instances;
            float4 _SE_ImageOffset;
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 normalWS : TEXCOORD0; float3 positionWS : TEXCOORD1; nointerpolation float4 color : TEXCOORD2; };
            Varyings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                SEInstance inst = _Instances[instanceID];
                float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
                Varyings o;
                o.positionWS = mul(m, float4(v.positionOS, 1)) + float3(_SE_ImageOffset.x, 0, 0);
                o.normalWS = normalize(mul((float3x3)m, v.normalOS));
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = inst.color;
                return o;
            }
            half4 frag(Varyings i) : SV_Target
            {
                float3 view = normalize(_WorldSpaceCameraPos - i.positionWS);
                half rim = (half)pow(1.0 - saturate(dot(normalize(i.normalWS), view)), 2.0);
                half3 team = (half3)i.color.rgb;
                half a = (half)i.color.a * (.38h + .62h * rim);
                return half4(team * (.75h + .6h * rim), a);
            }
            ENDHLSL
        }
    }
}
