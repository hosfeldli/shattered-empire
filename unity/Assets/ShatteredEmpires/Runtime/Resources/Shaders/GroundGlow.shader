// The glowing ground under burning forest (lighting pass, 2026-12-22; EffectsRenderer.Wildfire.cs DrawFireGlow): an
// additive flat quad per burning hex near the view, from the same StructuredBuffer layout as SE/GroundDecal. The texture
// (R8) is a soft radial falloff broken into ember patches; the shader flickers it on two beats seeded by the instance's
// yaw, so neighbouring hexes do not pulse together. Fades in fog and in unexplored ground like the other decals.
// Instance colour: rgb glow colour, a = strength.
Shader "SE/GroundGlow"
{
    Properties
    {
        _MainTex ("Glow (R)", 2D) = "white" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent-55" "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "SECommon.hlsl"

            struct SEInstance { float4 row0, row1, row2, color; };
            StructuredBuffer<SEInstance> _Instances;
            float4 _SE_ImageOffset;
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float2 uv : TEXCOORD1; half4 color : TEXCOORD2; float fogCoord : TEXCOORD3; float seed : TEXCOORD4; };

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                SEInstance inst = _Instances[id];
                float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
                Varyings o;
                o.positionWS = mul(m, float4(v.positionOS, 1)) + float3(_SE_ImageOffset.x, 0, 0);
                // deeper than GroundDecal's bias: a glow is wider than a crater, and terrain relief under it must not clip it into
                // straight-edged pieces (the depth push moves only the depth, not where the glow lands on screen)
                float bias = .3 + (unity_OrthoParams.w > .5 ? unity_OrthoParams.y * .0006 : _SE_EyeOffset * .36 * .0006);
                o.positionCS = TransformWorldToHClip(o.positionWS + GetWorldSpaceNormalizeViewDir(o.positionWS) * bias);
                o.uv = v.uv;
                o.color = inst.color;
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                o.seed = atan2(inst.row2.x, inst.row0.x);   // the yaw the CPU seeded per hex
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                // the soft round falloff is computed here, so the quad's square edges can never show whatever the texture
                // holds (the R8 ember texture alone left hard-edged orange squares over a burning wood); the texture breaks it up
                float2 q = i.uv * 2.0 - 1.0;
                half fall = (half)saturate(1.0 - length(q));
                fall = fall * fall * (3.0h - 2.0h * fall);
                half g = fall * SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, i.uv).r;
                float t = _Time.y;
                half flicker = (half)(.78 + .14 * sin(t * 7.1 + i.seed * 3.0) + .08 * sin(t * 17.3 + i.seed * 7.0));
                // hot heart: the brightest texels lean yellow
                half3 c = SRGBToLinear(saturate(i.color.rgb)) * lerp(1.0h, half3(1.25h, 1.6h, 1.4h), g * g);
                half3 color = c * g * i.color.a * flicker;
                #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
                color *= (half)saturate(i.fogCoord);
                #endif
                return half4(color * SE_Visibility(i.positionWS), 0);
            }
            ENDHLSL
        }
    }
}
