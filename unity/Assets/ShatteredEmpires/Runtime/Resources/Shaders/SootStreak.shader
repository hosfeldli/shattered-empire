// fb/buildingfire (2026-12-29): the soot a fire leaves on a wall over each opening it burned out of (EffectsRenderer.BurnSurface).
// One instanced quad per opening, standing on the wall from the window head up: a soft plume of black, narrow at the head and
// widening up the wall, streaked vertically and fading at its top and sides; multiplied into the lit wall (Blend DstColor Zero),
// so it darkens whatever light falls there (sun, fire light, night) and never glows. Fades out with camera distance.
Shader "SE/SootStreak"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-60" }
        Pass
        {
            Name "Soot"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend DstColor Zero
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            struct SESoot { float4 a; float4 b; };   // a: xyz the window head (world), w half width; b: x, z outward normal, y height, w amount
            StructuredBuffer<SESoot> _SE_Soot;

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; nointerpolation float2 data : TEXCOORD1; };

            float SootHash(float2 p) { p = frac(p * float2(.1031, .1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }
            float SootNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(SootHash(i), SootHash(i + float2(1, 0)), f.x), lerp(SootHash(i + float2(0, 1)), SootHash(i + 1), f.x), f.y);
            }

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                SESoot s = _SE_Soot[id];
                float3 n = normalize(float3(s.b.x, 0, s.b.z) + 1e-5);
                float3 t = float3(-n.z, 0, n.x);
                float y = v.uv.y;
                // the plume widens up the wall (the quad is wide enough for the mask below)
                float3 wp = s.a.xyz + t * (v.uv.x * s.a.w * (1 + .9 * y)) + float3(0, y * s.b.y, 0) + n * (.0025 + .002 * y);
                Varyings o;
                o.positionCS = TransformWorldToHClip(wp);
                o.uv = v.uv;
                float dist = distance(_WorldSpaceCameraPos, wp);
                o.data = float2(s.b.w * saturate(1 - (dist - 30) / 40), frac(dot(s.a.xyz, float3(13.1, 7.7, 5.3))) * 37);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float x = i.uv.x, y = i.uv.y, seed = i.data.y;
                // narrow at the head, widening; ragged sides from a slow noise
                float w = .55 + .4 * y + (SootNoise(float2(y * 5 + seed, seed)) - .5) * .25;
                float side = 1 - smoothstep(.45, 1, abs(x) / w);
                float topFade = 1 - smoothstep(.35, 1, y + (SootNoise(float2(x * 3 + seed, 2.7)) - .5) * .3);
                float foot = smoothstep(0, .05, y);
                // vertical streaks: smoke rolling up the face in tongues
                float streak = .55 + .65 * SootNoise(float2(x * 4.5 + seed, y * .9 - seed * .3)) * (.7 + .3 * SootNoise(float2(x * 11 + seed, y * 2.3)));
                float k = saturate(side * topFade * foot * streak * i.data.x * 1.15);
                half3 soot = half3(.09h, .085h, .08h);
                return half4(lerp(half3(1, 1, 1), soot, (half)k), 1);
            }
            ENDHLSL
        }
    }
}
