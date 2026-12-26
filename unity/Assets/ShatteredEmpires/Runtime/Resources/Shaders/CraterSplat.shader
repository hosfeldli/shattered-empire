// fb/craters (2026-12-26): writes shell craters into the crater field masks (CraterField.cs), two render textures over
// the ground round the camera. One quad per crater from the same StructuredBuffer layout as SE/InstancedLit (instance
// colour: x seed, y freshness 1..0, z extra soot 0..1, w opacity). Blended with max, channel by channel, so where craters
// overlap the deepest bowl, the highest lip, the widest churn and every crack win: a shelled area becomes one continuous
// field of torn ground, never discs stacked on discs.
// Mask 0 (half): r churned ground 0..1, g bowl depth and b lip height (world units), a soot 0..1.
// Mask 1 (8-bit): r radial cracks (paving), g thrown chunks and clods, b ejecta rays, a unused.
// Drawn with a command buffer, outside any camera: positions are written in clip space from the masks' world rectangle.
Shader "SE/CraterSplat"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Splat"
            ZWrite Off ZTest Always Cull Off
            Blend One One
            BlendOp Max
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
            #include "SECraterField.hlsl"

            struct SEInstance { float4 row0, row1, row2, color; };
            StructuredBuffer<SEInstance> _Instances;
            float4 _SE_ImageOffset;
            float4 _CF_SplatRect;   // world min x, min z, 1 / width, 1 / depth
            float _CF_Extent;       // the quad's half-size in crater radii

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 local : TEXCOORD0; float2 world : TEXCOORD1; float4 p : TEXCOORD2; float r : TEXCOORD3; };
            struct Masks { float4 a : SV_Target0; float4 b : SV_Target1; };

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                SEInstance inst = _Instances[id];
                float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
                float3 wp = mul(m, float4(v.positionOS, 1)) + float3(_SE_ImageOffset.x, 0, 0);
                Varyings o;
                float2 c = (wp.xz - _CF_SplatRect.xy) * _CF_SplatRect.zw * 2 - 1;
                #if UNITY_UV_STARTS_AT_TOP
                    c.y = -c.y;   // a render texture's first row is its top here; sampled uv v must land on the same texel
                #endif
                o.positionCS = float4(c, .5, 1);
                o.local = (v.uv * 2 - 1) * _CF_Extent;
                o.world = wp.xz;
                o.p = inst.color;
                o.r = length(float3(inst.row0.x, inst.row1.x, inst.row2.x)) / (2 * _CF_Extent);
                return o;
            }

            // n lines out from the middle at seeded angles, wobbling, thinning and ending at seeded lengths (d, the distance
            // in radii; ang, the angle 0..1; returns 0..1 on a line)
            float Spokes(float d, float ang, float n, float seed, float start, float minLen, float addLen, float w0, float w1, float wobble)
            {
                float a = ang * n + seed;
                float k = floor(a);
                float cell = k - n * floor(k / n);   // the same line on both sides of the angle seam
                float f = frac(a) + (CF_Noise(float2(d * 3.1 + cell * 7.3, seed)) - .5) * wobble;
                float c = .5 + (CF_Hash(float2(cell, seed)) - .5) * .6;
                float len = minLen + addLen * CF_Hash(float2(cell + 11.0, seed + 3.0));
                float off = abs(f - c) * 6.2832 / n * max(d, .2);
                float w = lerp(w0, w1, saturate((d - start) / max(len - start, .01)));
                return (1 - smoothstep(w * .4, w, off)) * smoothstep(start - .1, start + .1, d) * (1 - smoothstep(len - .25, len, d));
            }

            Masks frag(Varyings i)
            {
                float seed = i.p.x * 61.7;
                float fresh = saturate(i.p.y), op = saturate(i.p.w), r = max(i.r, .02);
                float2 q = i.local;
                q.x *= 1 + (frac(seed * .37) - .5) * .3;   // a little oval, never a perfect circle
                float d = length(q), th = atan2(q.y, q.x);
                float ang = th / 6.2832 + .5;
                float2 wq = i.world / r;                   // the ground, in this crater's radii
                // an irregular outline: broad lobes round the rim and lumps where the ground broke differently
                float lob = (CF_Noise(float2(th * 1.15 + seed, seed * .3)) - .5) * .36 + (CF_Noise(wq * 1.6 + seed) - .5) * .24;
                float dd = d / (1 + lob);
                // the bowl: deepest in the middle, a lumpy floor of broken ground; it settles as the crater heals
                float inner = saturate(1 - dd * dd);
                float floorLumps = CF_Noise(wq * 3.4 + seed * 1.3);
                float depth = inner * inner * (.8 + .4 * floorLumps) * r * .45 * (.3 + .7 * fresh);
                // the lip of thrown earth: raised in torn lobes, weathering down first
                float torn = CF_Noise(float2(th * 2.6 + seed * 3.1, dd * 2.5 + seed));
                float band = exp(-((dd - 1.05) * (dd - 1.05)) / (.28 * .28));
                float rim = band * saturate(.35 + torn) * r * .14 * (.2 + .8 * fresh);
                // churned ground: ragged and soft-edged, wider while fresh, shrinking toward a pock as it heals
                float n = CF_Fbm(i.world * 2.6 + seed * .1);
                float reach = 1.35 + .75 * fresh;
                float churn = 1 - smoothstep(reach * .55, reach, dd + (n - .5) * 1.0);
                churn *= .55 + .45 * fresh;
                // blast soot in and round the hole while it is fresh
                float soot = saturate(fresh * fresh + i.p.z) * (1 - smoothstep(.05, .95, dd + (n - .5) * .6)) * (.5 + .5 * CF_Noise(i.world * 5 + 3));
                // radial cracks through paving: a few long ones and many short ones; they stay when the hole is filled
                float cracks = max(Spokes(d, ang, 9, seed, .85, 1.3, 1.0, .07, .012, .5), .8 * Spokes(d, ang, 23, seed + 5.1, .8, .95, .55, .035, .008, .7));
                cracks *= .55 + .45 * fresh;
                // thrown chunks and clods round the lip, thinning outward
                float chunks = smoothstep(.66, .76, CF_Noise(i.world * 16 + seed)) * smoothstep(.85, 1.15, dd) * (1 - smoothstep(1.5, 2.3, dd)) * (.35 + .65 * fresh);
                // ejecta rays: tongues of thrown earth out past the churn, fading as the crater weathers
                float rays = Spokes(d, ang, 13, seed * 1.7 + 2.0, 1.0, 1.5, .8, .5, .22, .35) * (.5 + .5 * CF_Noise(i.world * 7 + seed)) * fresh;
                float edge = saturate((_CF_Extent - d) * 3) * op;
                Masks o;
                o.a = float4(churn, depth, rim, soot) * edge;
                o.b = float4(cracks, chunks, rays, 0) * edge;
                return o;
            }
            ENDHLSL
        }
    }
}
