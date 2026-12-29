// fb/groundfix (2026-12-29, user: "the worn traffic lines also aren't seamless, there are segments that are disconnected"):
// the worn tracks as continuous ribbons (Battlefields/WornTracks.cs). The ribbon mesh carries everything per vertex:
// color rgb tint, a opacity (ends fade, wear blends along the line); uv.x across, uv.y metres along (the strips repeat);
// uv2.x how much of a dirt road it is (the trail and road strips blend, so a track widening into a road has no step).
// Drawn through an InstanceBatch with one identity instance (the same StructuredBuffer layout as SE/GroundDecal), so it
// gets the world-wrap images and the view-ray pull of the ground decals.
Shader "SE/WornTrack"
{
    Properties
    {
        _MainTex ("Trail strip (RGBA)", 2D) = "white" {}
        _RoadTex ("Dirt road strip (RGBA)", 2D) = "white" {}
        _ViewBias ("Pull toward the camera (world units)", Float) = 0.03
        _ViewBiasOrtho ("Extra pull per unit of orthographic half-height", Float) = 0.0012
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-60" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog
            #include "SECommon.hlsl"

            struct SEInstance { float4 row0, row1, row2, color; };
            StructuredBuffer<SEInstance> _Instances;
            float4 _SE_ImageOffset;
            float _ViewBias, _ViewBiasOrtho;
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_RoadTex); SAMPLER(sampler_RoadTex);

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; float2 uv2 : TEXCOORD1; float4 color : COLOR; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 uv : TEXCOORD1; half4 color : TEXCOORD2; float fogCoord : TEXCOORD3; };

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                SEInstance inst = _Instances[id];
                float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
                Varyings o;
                o.positionWS = mul(m, float4(v.positionOS, 1)) + float3(_SE_ImageOffset.x, 0, 0);
                float bias = _ViewBias + (unity_OrthoParams.w > .5 ? unity_OrthoParams.y * _ViewBiasOrtho : _SE_EyeOffset * .36 * _ViewBiasOrtho);
                o.positionCS = TransformWorldToHClip(o.positionWS + GetWorldSpaceNormalizeViewDir(o.positionWS) * bias);
                o.uv = float3(v.uv, v.uv2.x);
                o.color = v.color * inst.color;
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 trail = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv.xy);
                half4 road = SAMPLE_TEXTURE2D(_RoadTex, sampler_RoadTex, i.uv.xy);
                half4 tex = lerp(trail, road, (half)saturate(i.uv.z));
                half a = tex.a * i.color.a;
                clip(a - .02h);
                half3 albedo = SRGBToLinear(saturate(tex.rgb * i.color.rgb));
                half3 color = SE_Shade(albedo, i.positionWS, half3(0, 1, 0), 0);
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), a * SE_Visibility(i.positionWS));
            }
            ENDHLSL
        }
    }
}
