// fb/tidemass (2026-12-29; the user: "special units are hard to distinguish"): a ring of a strain's own colour on the
// ground round its feet (MireStrains.cs), so a Brute, Spitter, Bulwark, Delver or Swarm picks out of a dense horde at a
// glance at the tactical zoom. One procedural instanced draw of a ground quad (6 vertices) per strain (HordeBatch
// records, 64 bytes): posYaw xyz centre on the ground (world); motion x ring radius (world units), w seed; events y
// strength. Additive, depth-tested and not written; colour from _Strain (rgb, a strength).
Shader "SE/MireStrainRing"
{
    Properties
    {
        _Strain ("Strain accent", Color) = (1, 1, 1, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-10" }
        Pass
        {
            Name "Ring"
            Tags { "LightMode" = "UniversalForward" }
            Blend One One
            ZWrite Off ZTest LEqual Cull Off
            Offset -2, -2
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct HordeInstance { float4 posYaw; float4 motion; float4 events; float4 extra; };
            StructuredBuffer<HordeInstance> _Horde;
            float4 _Strain;
            float _HordeTime;
            static const float2 Corners[6] = { float2(-1, -1), float2(1, -1), float2(1, 1), float2(-1, -1), float2(1, 1), float2(-1, 1) };
            struct Varyings { float4 positionCS : SV_POSITION; float2 local : TEXCOORD0; float2 k : TEXCOORD1; };

            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                HordeInstance h = _Horde[iid];
                float2 c = Corners[vid % 6];
                float r = h.motion.x;
                float3 p = h.posYaw.xyz + float3(c.x * r, .006, c.y * r);
                Varyings o;
                o.positionCS = TransformWorldToHClip(p);
                o.local = c;
                o.k = float2(h.motion.w, h.events.y);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float d = length(i.local);
                // a crisp band at .8 of the radius over a faint glow inside it, slowly pulsing; nothing past the rim
                float band = saturate(1 - abs(d - .8) / .08);
                float fill = saturate(.8 - d) * .2;
                float pulse = .75 + .25 * sin(_HordeTime * 2.6 + i.k.x * 6.2832);
                float a = (band * band + fill) * pulse * step(d, 1) * i.k.y;
                return half4((half3)_Strain.rgb * (half)(a * _Strain.a * 2.0), 0);
            }
            ENDHLSL
        }
    }
}
