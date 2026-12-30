// fb/infantryanim (2026-12-29, user: "the little dig-in lines that infantry get look horrible"): one man's foxhole, drawn
// as a quad laid on the ground's slope (EffectsRenderer.Foxholes.cs). The surface is a height field worked out per pixel:
// a bowl with steep sides and a flat floor, the spoil thrown up round it into a berm, heaviest at the front (local +z,
// toward the enemy), lumpy, then scattered clods fading into the ground. Its normal is lit like the terrain (sun, shadows,
// night lights, fog, fog of war), the floor darkened as a hole is, so it reads as a pit with a lip at any light.
// Instances use SE/InstancedLit's StructuredBuffer layout. Instance colour: rgb soil tint, a opacity (fades with age).
// The matrix's x / z scale is the quad's size across / along; its y scale carries the hole's depth (world units).
// Drawn before units (Geometry-3, as the battlefield marks), so a man standing in it draws over it and the terrain hides
// what is below the ground.
Shader "SE/Foxhole"
{
    Properties
    {
        _ViewBias ("Pull toward the camera (world units)", Float) = 0.03
        _ViewBiasOrtho ("Extra pull per unit of orthographic half-height", Float) = 0.0012
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Geometry-3" "RenderPipeline" = "UniversalPipeline" }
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

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                half4 color : TEXCOORD2;
                float fogCoord : TEXCOORD3;
                nointerpolation float3 size : TEXCOORD4;    // across, along (world), depth
                nointerpolation float3 axisX : TEXCOORD5;
                nointerpolation float3 axisY : TEXCOORD6;
                nointerpolation float3 axisZ : TEXCOORD7;
            };

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                SEInstance inst = _Instances[id];
                float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
                Varyings o;
                o.positionWS = mul(m, float4(v.positionOS, 1)) + float3(_SE_ImageOffset.x, 0, 0);
                float bias = _ViewBias + (unity_OrthoParams.w > .5 ? unity_OrthoParams.y * _ViewBiasOrtho : _SE_EyeOffset * .36 * _ViewBiasOrtho);
                o.positionCS = TransformWorldToHClip(o.positionWS + GetWorldSpaceNormalizeViewDir(o.positionWS) * bias);
                o.uv = v.uv;
                o.color = inst.color;
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                float3 cx = float3(m[0].x, m[1].x, m[2].x), cy = float3(m[0].y, m[1].y, m[2].y), cz = float3(m[0].z, m[1].z, m[2].z);
                o.size = float3(length(cx), length(cz), length(cy));
                o.axisX = cx / max(o.size.x, 1e-6); o.axisY = cy / max(o.size.z, 1e-6); o.axisZ = cz / max(o.size.y, 1e-6);
                return o;
            }

            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            // the surface over the quad, p in -1..1 (x across, y forward): x = height in units of the depth, y = how much of
            // the pixel is spoil (fresh earth), z = how much is the hole itself
            float3 Surface(float2 p, float seed)
            {
                float2 q = p / float2(.40, .33);                 // the pit (an oval, wider across than front to back)
                float wob = sin(atan2(q.y, q.x) * 3 + seed * 6.28) * .06 + sin(atan2(q.y, q.x) * 5 + seed * 2.1) * .04;
                float r = length(q) * (1 - wob);
                float pit = smoothstep(1.0, .62, r);              // 1 on the floor .. 0 past the lip
                float front = saturate(.5 + .75 * p.y / max(length(p), 1e-3));
                float lumps = .75 + .25 * sin(p.x * 21 + seed * 9) * sin(p.y * 17 - seed * 5);
                float berm = exp(-pow((r - 1.32) / .32, 2)) * (.32 + .68 * front) * lumps;
                float clods = step(.84, Hash(floor((p + seed) * 9))) * smoothstep(2.3, 1.4, r) * (.4 + .6 * front);
                float h = -pit + berm * .55;
                return float3(h, saturate(berm * 1.6 + clods * .7), pit);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float seed = frac(i.color.r * 13.7 + i.color.g * 7.1);
                float3 s = Surface(p, seed);
                // the edge breaks up into the ground (no clean outline)
                float r = length(p / float2(.40, .33));
                float edge = 1 - smoothstep(1.55, 2.35, r + (Hash(floor(p * 23)) - .5) * .35);
                half a = saturate(max(s.z * 1.2, s.y) * edge + s.z * .15) * i.color.a;
                clip(a - .02h);
                // the normal from the height field (world units: depth over the quad's half size)
                const float e = .02;
                float hx = Surface(p + float2(e, 0), seed).x, hz = Surface(p + float2(0, e), seed).x;
                float depth = i.size.z;
                float dhdx = (hx - s.x) * depth / (e * .5 * max(i.size.x, 1e-5)), dhdz = (hz - s.x) * depth / (e * .5 * max(i.size.y, 1e-5));
                float3 nl = normalize(float3(-dhdx, 1, -dhdz));
                half3 n = (half3)normalize(i.axisX * nl.x + i.axisY * nl.y + i.axisZ * nl.z);
                // soil: the floor dark and damp, the fresh spoil a little paler and warmer, the walls between
                half3 soil = (half3)i.color.rgb;
                half3 spoil = soil * half3(1.18, 1.12, 1.02);
                half3 albedo = lerp(soil, spoil, (half)saturate(s.y));
                albedo *= (half)lerp(1.0, .42, s.z * s.z);       // down in the hole little light reaches the floor
                albedo = SRGBToLinear(saturate(albedo));
                half3 color = SE_Shade(albedo, i.positionWS + i.axisY * (s.x * depth), n, 0);
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), a * SE_Visibility(i.positionWS));
            }
            ENDHLSL
        }
    }
}
