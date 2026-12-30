// fb/grassgpu (2026-12-29): the grass map of the GPU blade field (Rendering/GrassField.cs), drawn from straight above into a
// square around the view whenever the view moves on or the ground changes:
//   0 Terrain: the terrain chunk meshes into three targets: height, normal x / z and vertex alpha (float); palette and wood
//              cover; biome weights. The highest surface wins (depth by height).
//   1 Mask:    roads, junctions and base yards (the city street meshes) and river ribbons (the chunks' water meshes) into the
//              mask (r: no grass); max blend.
//   2 Lanes:   the worn lanes of fb/forestdrive (segments from GrassField.SetLanes) into the mask: r trodden away, g flattened.
Shader "SE/GrassMap"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Common.hlsl"
        float4 _SE_GrassMapRect;    // x min x, y min z, z 1 / size, w clip-space y sign
        float4 _SE_GrassMapDepth;   // x min height, y 1 / height range, z the draw's x offset (chunk origin + world image)
        float4 _SE_GrassMaskValue;  // what pass 1 writes
        float4 SE_MapClip(float3 wp)
        {
            float2 uv = (wp.xz - _SE_GrassMapRect.xy) * _SE_GrassMapRect.z;
            float z = saturate((wp.y - _SE_GrassMapDepth.x) * _SE_GrassMapDepth.y) * .98 + .01;   // higher: nearer (reversed Z)
            #if !UNITY_REVERSED_Z
            z = 1.0 - z;
            #endif
            return float4(uv.x * 2.0 - 1.0, (uv.y * 2.0 - 1.0) * _SE_GrassMapRect.w, z, 1.0);
        }
        ENDHLSL

        Pass
        {
            Name "Terrain"
            ZWrite On ZTest LEqual Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 color : COLOR; float4 biome : TEXCOORD0; float4 wood : TEXCOORD1; };
            struct V { float4 positionCS : SV_POSITION; float3 wp : TEXCOORD0; float3 n : TEXCOORD1; float4 color : TEXCOORD2; float4 biome : TEXCOORD3; float wood : TEXCOORD4; };
            struct Out { float4 a : SV_Target0; float4 b : SV_Target1; float4 c : SV_Target2; };
            V vert(Attributes v)
            {
                V o;
                o.wp = v.positionOS + float3(_SE_GrassMapDepth.z, 0, 0);
                o.positionCS = SE_MapClip(o.wp);
                o.n = v.normalOS; o.color = v.color; o.biome = v.biome; o.wood = v.wood.r;
                return o;
            }
            Out frag(V i)
            {
                Out o;
                float3 n = normalize(i.n);
                o.a = float4(i.wp.y, n.x, n.z, max(i.color.a, .0));
                o.b = float4(i.color.rgb, i.wood);
                o.c = i.biome;
                return o;
            }
            ENDHLSL
        }

        Pass
        {
            Name "Mask"
            ZWrite Off ZTest Always Cull Off
            BlendOp Max
            Blend One One
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float3 positionOS : POSITION; };
            float4 vert(Attributes v) : SV_POSITION
            {
                float3 wp = v.positionOS + float3(_SE_GrassMapDepth.z, 0, 0);
                float4 c = SE_MapClip(wp);
                c.z = .5;
                return c;
            }
            float4 frag() : SV_Target { return _SE_GrassMaskValue; }
            ENDHLSL
        }

        Pass
        {
            Name "Lanes"
            ZWrite Off ZTest Always Cull Off
            BlendOp Max
            Blend One One
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct SELane { float4 ab; float4 info; };   // ab: ends a, b (Unity xz); info: x half width, y trodden away (0/1), z flatten, w worn-track level (1-3; 0 a plain band)
            StructuredBuffer<SELane> _SE_GrassLanes;
            struct V { float4 positionCS : SV_POSITION; float2 xz : TEXCOORD0; nointerpolation uint lane : TEXCOORD1; };
            V vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                SELane l = _SE_GrassLanes[iid];
                float2 a = l.ab.xy, b = l.ab.zw;
                float2 ax = b - a;
                float len = max(length(ax), 1e-4);
                ax /= len;
                float2 nx = float2(-ax.y, ax.x);
                float hw = l.info.x * 1.15;
                uint corner = vid % 6u;
                float2 k = corner == 0u ? float2(0, -1) : corner == 1u ? float2(1, -1) : corner == 2u ? float2(1, 1)
                    : corner == 3u ? float2(0, -1) : corner == 4u ? float2(1, 1) : float2(0, 1);
                float2 p = a - ax * hw + ax * (len + hw * 2.0) * k.x + nx * hw * k.y;
                V o;
                o.xz = p;
                o.lane = iid;
                float4 c = SE_MapClip(float3(p.x, 0, p.y));
                c.z = .5;
                o.positionCS = c;
                return o;
            }
            float LaneHash(float2 p) { p = frac(p * float2(.1031, .1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }
            float LaneNoise(float2 p)
            {
                float2 c = floor(p), f = p - c;
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(LaneHash(c), LaneHash(c + float2(1, 0)), f.x), lerp(LaneHash(c + float2(0, 1)), LaneHash(c + 1.0), f.x), f.y);
            }
            float4 frag(V i) : SV_Target
            {
                SELane l = _SE_GrassLanes[i.lane];
                float2 a = l.ab.xy, b = l.ab.zw;
                float2 ab = b - a;
                if (l.info.w > .5)
                {
                    // a piece of a worn track's ribbon (WornTracks.Strip: ruts at .2 of its width either side of the middle); the
                    // pieces overlap a little, so a bend leaves no gap at the outer rut
                    float len = max(length(ab), 1e-4);
                    float2 dir = ab / len, off = i.xz - a;
                    float s = dot(off, dir);
                    if (s < -.04 || s > len + .04) return 0;
                    float w = l.info.x * 2.0, d = abs(dot(off, float2(-dir.y, dir.x)));
                    float texel = max(fwidth(i.xz.x), fwidth(i.xz.y));
                    float n = LaneNoise(i.xz * 13.0) * .6 + LaneNoise(i.xz * 31.0 + 7.3) * .4 - .5;   // ragged edges
                    float rut = max(w * .075, texel);
                    float ruts = 1.0 - smoothstep(rut * .6, rut * 1.5, abs(d - w * .2) + n * rut * .9);
                    float road = 1.0 - smoothstep(w * .30, w * .43, d + n * w * .16);
                    float beside = 1.0 - smoothstep(w * .32, w * .54, d + n * w * .14);
                    return float4(lerp(ruts, road, saturate(l.info.w - 2.0)) * l.info.y, beside * l.info.z, 0, 0);
                }
                float k = saturate(dot(i.xz - a, ab) / max(dot(ab, ab), 1e-6));
                float r = length(i.xz - (a + ab * k)) / max(l.info.x, 1e-4);
                float core = 1.0 - smoothstep(.55, 1.0, r);
                float band = 1.0 - smoothstep(.85, 1.15, r);
                return float4(core * l.info.y, band * l.info.z, 0, 0);
            }
            ENDHLSL
        }
    }
}
