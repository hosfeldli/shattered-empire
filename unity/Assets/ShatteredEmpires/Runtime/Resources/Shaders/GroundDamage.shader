// The battle-damage mask (EffectsRenderer.Damage.cs, world round 3): a map-wide RG texture, R churned earth, G scorch.
// Pass 0 adds damage stamps (one quad per stamp from a StructuredBuffer, ragged noisy edges, additive so overlapping
// craters build up into continuous churned ground); pass 1 heals the whole mask by a few 8-bit steps (reverse subtract).
// Drawn into the render texture with a command buffer, outside any camera: positions are written in clip space.
Shader "SE/GroundDamage"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off
        HLSLINCLUDE
            #pragma target 4.5
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            float4 ClipFromUV(float2 uv)
            {
                float2 c = uv * 2 - 1;
                #if UNITY_UV_STARTS_AT_TOP
                    c.y = -c.y;   // a render texture's first row is its top here; sampled uv v must land on the same texel
                #endif
                return float4(c, .5, 1);
            }
        ENDHLSL

        Pass
        {
            Name "Stamp"
            Blend One One
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            struct Stamp { float4 rect; float4 amount; };
            StructuredBuffer<Stamp> _SE_Stamps;
            struct Varyings { float4 positionCS : SV_POSITION; float2 local : TEXCOORD0; float4 amount : TEXCOORD1; };
            static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };

            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                Stamp s = _SE_Stamps[iid];
                float2 k = Corners[vid % 6];
                Varyings o;
                o.positionCS = ClipFromUV(s.rect.xy + k * s.rect.zw);
                o.local = k;
                o.amount = s.amount;
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
            float Noise(float2 p)
            {
                float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + float2(1, 1)), f.x), f.y);
            }

            float4 frag(Varyings i) : SV_Target
            {
                // a lobed, torn outline (no two stamps alike) with a soft fall-off, the centre fully torn
                float a = atan2(i.local.y, i.local.x);
                float lobes = Noise(float2(a * 1.6 + i.amount.z, i.amount.z * 3.1)) * .35 + Noise(i.local * 3.5 + i.amount.z) * .25;
                float r = length(i.local) / (.72 + lobes);
                float k = saturate(1 - r);
                k = k * k * (3 - 2 * k);
                return float4(i.amount.x * k, i.amount.y * k * k, 0, 0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Heal"
            Blend One One
            BlendOp RevSub
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            float _HealSteps;
            float4 vert(uint vid : SV_VertexID) : SV_POSITION
            {
                float2 uv = float2((vid << 1) & 2, vid & 2);   // one triangle covering the target
                return float4(uv * 2 - 1, .5, 1);
            }
            float4 frag() : SV_Target { float s = _HealSteps / 255.0; return float4(s, s * .7, 0, 0); }
            ENDHLSL
        }
    }
}
