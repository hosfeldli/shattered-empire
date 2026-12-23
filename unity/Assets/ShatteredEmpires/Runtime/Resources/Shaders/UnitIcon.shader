// Zoom-dependent unit icons (fb/readable, 2026-12-23; UnitRenderer.Icons.cs). One procedurally instanced quad per icon,
// billboarded in clip space at a constant on-screen size, drawn depth-blind after every transparent (smoke, fire, dust),
// so a unit's marker is never hidden by a hill, a building or a smoke screen.
// Per instance (InstanceData, 64 bytes):
//   row0 = world position (xyz), icon size in screen pixels at the screen's height (w)
//   row1 = symbol cell in the atlas (x), frame (y: 0 friendly rectangle, 1 hostile diamond, 2 friendly air circle,
//          3 hostile air diamond, 4 a facility's rank badge: x is then its level), opacity (z), flags (w: 1 selected,
//          2 hovered, 4 your own)
//   row2 = screen-pixel offset (xy, the stack of a group), -, -
//   color = team fill (rgb)
// The frame is an analytic signed distance (crisp at any size); the symbol is a distance-field atlas (4 x 4 cells of 64 px)
// built at start-up. Dark outline, team fill, light symbol, and a ring outside the frame for the selection or the hover.
Shader "SE/UnitIcon"
{
    Properties
    {
        _MainTex ("Symbol distance atlas (R)", 2D) = "black" {}
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Transparent+100" "RenderPipeline" = "UniversalPipeline" "IgnoreProjector" = "True" }
        Pass
        {
            Name "Icons"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest Always
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"   // SRGBToLinear

            struct SEInstance { float4 row0, row1, row2, color; };
            StructuredBuffer<SEInstance> _Instances;
            float4 _SE_ImageOffset;
            float4 _SE_IconScreen;   // xy: NDC per screen pixel (2 / width, 2 / height)
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 px : TEXCOORD0;      // pixels from the icon's centre (y up)
                nointerpolation float4 a : TEXCOORD1;   // size px, cell, frame, opacity
                nointerpolation float4 b : TEXCOORD2;   // flags
                nointerpolation half3 fill : TEXCOORD3;
            };

            // the quad reaches this far past the frame's size (the selection ring and the soft shadow)
            #define SE_ICON_REACH 0.95

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                SEInstance inst = _Instances[id];
                Varyings o;
                float size = inst.row0.w;
                float3 posWS = inst.row0.xyz + float3(_SE_ImageOffset.x, 0, 0);
                float4 cs = TransformWorldToHClip(posWS);
                float2 corner = v.uv * 2 - 1;
                float2 px = corner * size * SE_ICON_REACH;
                cs.xy += (px + inst.row2.xy) * _SE_IconScreen.xy * cs.w;
                // keep it in front of the near plane's clip range (depth-blind anyway)
                o.positionCS = cs;
                o.px = px;
                o.a = float4(size, inst.row1.x, inst.row1.y, inst.row1.z);
                o.b = float4(inst.row1.w, 0, 0, 0);
                o.fill = (half3)inst.color.rgb;
                // behind the camera: collapse
                if (cs.w <= 0) o.positionCS = float4(0, 0, -2, 1);
                return o;
            }

            float SdBox(float2 p, float2 h, float r) { float2 d = abs(p) - h + r; return length(max(d, 0)) + min(max(d.x, d.y), 0) - r; }
            float SdDiamond(float2 p, float h) { p = abs(p); return (p.x + p.y - h) * 0.70710678; }
            float SdSeg(float2 p, float2 a, float2 b) { float2 pa = p - a, ba = b - a; float h = saturate(dot(pa, ba) / dot(ba, ba)); return length(pa - ba * h); }

            // frame 4 (UnitRenderer.RankBadges.cs): a dark plate with a team border, one gold chevron per level stacked
            // upwards (the half height matches the C# offset that stands the badge on its anchor)
            half4 RankBadge(float2 p, float size, float levels, half3 team, float opacity)
            {
                float n = clamp(round(levels), 1, 5);
                float pitch = .27 * size;
                float2 h = float2(.5 * size, .5 * (.48 * size + pitch * (n - 1)));
                float d = SdBox(p, h, .14 * size);
                float cd = 1e3;
                [unroll] for (int k = 0; k < 5; k++)
                {
                    if (k < (int)n)
                    {
                        float cy = -h.y + .24 * size + k * pitch;
                        float2 apex = float2(0, cy + .08 * size);
                        cd = min(cd, min(SdSeg(p, float2(-.27 * size, cy - .08 * size), apex), SdSeg(p, apex, float2(.27 * size, cy - .08 * size))) - .058 * size);
                    }
                }
                float shadow = saturate(1 - max(d, 0) / max(2.5, size * .14));
                half4 col = half4(0.02, 0.025, 0.03, .45 * shadow * shadow);
                float border = max(1.3, size * .085);
                float inside = saturate(.5 - d);
                float plate = saturate(.5 - (d + border));
                half3 c = lerp(team, half3(.105, .11, .115), plate);
                float chev = saturate(.5 - cd) * plate;
                c = lerp(c, half3(.04, .04, .04), saturate(.5 - (cd - 1.0)) * plate * .6);
                c = lerp(c, half3(1.0, .80, .36), chev);
                col = lerp(col, half4(c, 1), inside);
                col.rgb = SRGBToLinear(col.rgb);
                col.a *= opacity;
                clip(col.a - .004);
                return col;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float size = i.a.x;
                int frame = (int)(i.a.z + .5);
                uint flags = (uint)(i.b.x + .5);
                float2 p = i.px;
                if (frame == 4) return RankBadge(p, size, i.a.y, i.fill, i.a.w);
                // the frame (pixels): friendly rectangle 1.5 : 1, hostile diamond, friendly air circle
                float d;
                float symHalf;
                if (frame == 0) { d = SdBox(p, float2(.6, .4) * size, .07 * size); symHalf = .6 * size; }
                else if (frame == 2) { d = length(p) - .5 * size; symHalf = .44 * size; }
                else { d = SdDiamond(p, .64 * size); symHalf = .43 * size; }
                float outline = max(1.6, size * .075);
                // the symbol: distance atlas, cell (k % 4, k / 4); stored 0.5 at the stroke edge, 8 atlas px of spread
                int cell = (int)(i.a.y + .5);
                float2 suv = p / symHalf * .5 + .5;
                float symD = 1e3;
                if (all(suv > 0) && all(suv < 1))
                {
                    float2 auv = (float2(cell % 4, cell / 4) + suv) * .25;
                    float s = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, auv).r;
                    symD = (.5 - s) * 16.0 * (symHalf / 32.0);   // atlas px (64 per cell, 32 per half) to screen px
                }
                half4 col = 0;
                // soft dark shadow round the frame (reads on snow, sand and smoke alike)
                float shadow = saturate(1 - max(d, 0) / max(2.5, size * .12));
                col = half4(0.02, 0.025, 0.03, .42 * shadow * shadow);
                // selection (green) or hover (light) ring just outside the frame, in the frame's own shape
                if ((flags & 3u) != 0u)
                {
                    float r0 = max(2.5, size * .1), w = max(1.6, size * .07);
                    float ring = saturate(.5 + min(d - r0, r0 + w - d));
                    half3 rc = (flags & 1u) != 0u ? half3(.52, .96, .6) : half3(.95, .95, .9);
                    col = lerp(col, half4(rc, 1), ring);
                }
                // dark outline, then the team fill (a light top-to-bottom shade so it reads as a plate, not a sticker)
                float inside = saturate(.5 - d);
                float fillIn = saturate(.5 - (d + outline));
                half3 fill = i.fill * (1.06h - .14h * (half)saturate(p.y / size + .5));
                half3 c = lerp(half3(.045, .05, .055), fill, fillIn);
                // the symbol, light with a thin dark edge
                float symIn = saturate(.5 - symD);
                float symEdge = saturate(.5 - (symD - max(1.0, size * .045)));
                c = lerp(c, half3(.06, .065, .07), symEdge * fillIn * .55);
                c = lerp(c, half3(.97, .96, .92), symIn * fillIn);
                col = lerp(col, half4(c, 1), inside);
                col.rgb = SRGBToLinear(col.rgb);   // authored in sRGB like the instance tints (GroundDecal)
                col.a *= i.a.w;
                clip(col.a - .004);
                return col;
            }
            ENDHLSL
        }
    }
}
