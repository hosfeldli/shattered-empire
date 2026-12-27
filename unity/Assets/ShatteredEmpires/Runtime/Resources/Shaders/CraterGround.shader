// fb/craters (2026-12-26): shell craters shaded into the ground from the crater field masks (CraterField.cs,
// CraterSplat.shader). Each crater draws a quad over its churned area, but the colour comes only from the masks at the
// pixel's ground position, never from the quad, and the stencil lets each pixel be shaded once: where craters overlap
// the result is one continuous patch of torn ground, whichever quad got there first.
// - The bowl and lip read through light, not dark paint: the normal comes from the mask's height (lip minus bowl), the
//   side of the bowl under the sun's rim takes a soft cast shadow, the floor some occlusion.
// - The surface decides the look. Paved pixels (city plazas, streets and base yards: SE/GroundOverlay sets stencil bit 16)
//   are drawn by the first pass as a dust film, radial cracks, slabs broken round the hole and rubble on dirt in it;
//   everything else by the second as turned soil, drier spoil on the lip, tongues of thrown earth, clods and torn turf.
// - Edges are ragged and soft (world noise on the churn); fine detail fades out with distance before it can shimmer.
// Stencil: bit 16 paved (written by SE/GroundOverlay), bit 32 crater already shaded here (inverted on the first draw).
// Drawn just after the draped overlays and before units and buildings, pulled toward the eye like the other ground marks.
Shader "SE/CraterGround"
{
    Properties
    {
        _ViewBias ("Pull toward the camera (world units)", Float) = 0.07
        _ViewBiasOrtho ("Extra pull per unit of orthographic half-height", Float) = 0.002
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "Queue" = "Geometry-3" "RenderPipeline" = "UniversalPipeline" }
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual
        Cull Off

        HLSLINCLUDE
        #include "SECommon.hlsl"
        #include "SECraterField.hlsl"

        struct SEInstance { float4 row0, row1, row2, color; };
        StructuredBuffer<SEInstance> _Instances;
        float4 _SE_ImageOffset;
        float _ViewBias, _ViewBiasOrtho;
        TEXTURE2D(_CF_Mask); SAMPLER(sampler_CF_Mask);
        TEXTURE2D(_CF_Mask2); SAMPLER(sampler_CF_Mask2);
        float4 _CF_Rect;    // world min x, min z, 1 / width, 1 / depth
        float4 _CF_Texel;   // x: one texel in uv, y: one texel in world units
        float _CF_Debug;    // SE_CRATER_DEBUG=1: the raw masks (r churn, g bowl, b lip)
        TEXTURE2D(_CF_Height); SAMPLER(sampler_CF_Height);   // the ground's height under the masks (a coarse grid)

        struct Attributes { float3 positionOS : POSITION; };
        struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float fogCoord : TEXCOORD1; };

        Varyings CraterVert(Attributes v, uint id : SV_InstanceID)
        {
            SEInstance inst = _Instances[id];
            float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
            Varyings o;
            o.positionWS = mul(m, float4(v.positionOS, 1)) + float3(_SE_ImageOffset.x, 0, 0);
            // draped on the ground: every crater's quad over a pixel lies on the same surface, so they all read the masks at
            // the same place (no seams where one quad hands over to the next); the pull toward the eye clears the relief
            o.positionWS.y = SAMPLE_TEXTURE2D_LOD(_CF_Height, sampler_CF_Height, (o.positionWS.xz - _CF_Rect.xy) * _CF_Rect.zw, 0).r + .012;
            float bias = _ViewBias + (unity_OrthoParams.w > .5 ? unity_OrthoParams.y * _ViewBiasOrtho : _SE_EyeOffset * .36 * _ViewBiasOrtho);
            o.positionCS = TransformWorldToHClip(o.positionWS + GetWorldSpaceNormalizeViewDir(o.positionWS) * bias);
            o.fogCoord = ComputeFogFactor(o.positionCS.z);
            return o;
        }

        float4 CF_Mask(float2 xz) { return SAMPLE_TEXTURE2D_LOD(_CF_Mask, sampler_CF_Mask, (xz - _CF_Rect.xy) * _CF_Rect.zw, 0); }
        float CF_Height(float2 xz) { float4 m = CF_Mask(xz); return m.b - m.g; }

        // one layer over what is there (premultiplied: rgb colour times coverage, a coverage)
        float4 Over(float4 under, float3 c, float k)
        {
            k = saturate(k);
            return float4(c * k + under.rgb * (1 - k), k + under.a * (1 - k));
        }

        half4 CraterFrag(Varyings i, bool paved)
        {
            float3 wp = i.positionWS;
            float2 xz = wp.xz;
            float2 uv = (xz - _CF_Rect.xy) * _CF_Rect.zw;
            float2 inside = saturate(min(uv, 1 - uv) * 40);
            float win = inside.x * inside.y;
            float4 m = CF_Mask(xz);
            float4 m2 = SAMPLE_TEXTURE2D_LOD(_CF_Mask2, sampler_CF_Mask2, uv, 0) * win;
            float churn = m.r * win;
            clip(max(churn, max(m2.r, m2.b)) - .012);
            float depthN = saturate(m.g / .09);
            float lipN = saturate(m.b / .05);

            // the shape in light: slope of the mask's height (lip minus bowl) plus fine relief below
            float t = _CF_Texel.y * 1.5;
            float hx = CF_Height(xz + float2(t, 0)) - CF_Height(xz - float2(t, 0));
            float hz = CF_Height(xz + float2(0, t)) - CF_Height(xz - float2(0, t));
            float2 slope = float2(hx, hz) / (2 * t);
            // world size of a pixel: fine detail fades out before it can shimmer at tactical and operational zoom
            float px = max(length(ddx(xz)), length(ddy(xz)));
            float fine = saturate(1.6 - px * 30);

            float n1 = CF_Noise(xz * 7.3);
            float n2 = CF_Noise(xz * 23 + 4.1);
            float n3 = CF_Noise(xz * 61 + 9.7);
            float grain = lerp(.5, n2 * .6 + n3 * .4, fine);
            const float e = .004;
            float2 dn = float2(CF_Noise((xz + float2(e, 0)) * 23 + 4.1) - n2, CF_Noise((xz + float2(0, e)) * 23 + 4.1) - n2) / e;
            half3 soot = half3(.2h, .18h, .16h) * lerp(.85h, 1.25h, (half)grain);

            float4 acc = 0;
            if (paved)
            {
                // concrete, as in photographs of shelled squares: the paving stays the paving; round the hole it breaks into
                // slabs (thin dark gaps, each slab tipped its own way so the light catches it), radial cracks run out from it,
                // and the hole itself is dusty dirt with a few broken lumps; a faint film of dust, never blotches
                half3 concrete = half3(.55h, .54h, .51h);
                half3 dirt = lerp(half3(.54h, .5h, .44h), half3(.47h, .42h, .36h), (half)depthN) * lerp(.9h, 1.08h, (half)grain);
                acc = Over(acc, half3(.62h, .6h, .56h), .1 * smoothstep(.05, .8, churn) * (.6 + .4 * n1));
                acc = Over(acc, half3(.3h, .29h, .27h), m2.r * lerp(.25, .5, fine));
                // fixall (craters faint on paving at tactical zoom): from afar, where the slab detail has faded, the blast's
                // scorch round the hole carries it: a dark, ragged smudge that the fine relief replaces close up
                float far = saturate((distance(_WorldSpaceCameraPos.xyz, wp) - 4) / 6);   // 0 at combat zoom, 1 from tactical out (fine is still 1 there)
                acc = Over(acc, half3(.19h, .17h, .15h), far * .78 * smoothstep(.02, .35, churn + (n1 - .5) * .2));
                // slabs: each decides from the bowl under its own middle whether it is gone (the hole's edge follows the
                // slab edges, crisp and jagged), broken and tipped, or whole
                const float slabF = 9;
                float4 vr = CF_Voronoi(xz * slabF + 7.7);
                float rcell = CF_Hash(vr.zw);
                float edge = vr.y - vr.x;
                float2 cc = (vr.zw + CF_Hash2(vr.zw) * .9 + .05 - 7.7) / slabF;
                float cellDepth = CF_Mask(cc).g * win;                                   // world units
                float cut = .12 + (rcell - .5) * .04;
                // the opening follows the slabs where they broke out and the bowl's own ragged line where they did not
                float inHole = step(cut, cellDepth) * smoothstep(cut * .4, cut * .65, m.g + (n2 - .5) * .025);
                float gone = inHole;
                // a narrow ring of broken slabs; not every joint opened
                float broken = smoothstep(.03, .08, cellDepth) * (1 - inHole) * step(.25, CF_Hash(vr.zw + 5.1));
                float gap = 1 - smoothstep(.012, .04 + .03 * (1 - fine), edge + (n3 - .5) * .02);
                acc = Over(acc, half3(.26h, .25h, .23h), broken * gap * lerp(.28, .7, fine));
                dirt *= lerp(1.0h, .84h, (half)saturate(m.g / .3)) * lerp(1.0h, .6h, (half)far);   // darker from afar so the hole still reads at tactical zoom
                acc = Over(acc, dirt, gone);
                // broken concrete lying in the hole: angular pieces, each tipped its own way
                float4 vf = CF_Voronoi(xz * 26 + 3.1);
                float fh = CF_Hash(vf.zw + 2.7);
                // heaped in places, sparse in others, some pieces whole, some only a corner
                float heap = smoothstep(.3, .7, CF_Noise(xz * 4.1 + 6.6));
                float piece = gone * step(.75 - .4 * heap, fh) * smoothstep(.03, .06, vf.y - vf.x - .12 * CF_Hash(vf.zw + 9.9));
                acc = Over(acc, concrete * lerp(.74h, 1.0h, (half)CF_Hash(vf.zw + 8.3)), piece * lerp(.35, .95, fine));
                float tipped = piece;
                acc = Over(acc, soot, m.a * lerp(.14, .32, far) * (.4 + .6 * gone));
                float hole = gone;
                slope += (CF_Hash2(vr.zw + 1.3) - .5) * .45 * broken + (CF_Hash2(vf.zw + 4.4) - .5) * 1.3 * tipped * fine;
                slope += dn * .004 * hole * fine;
            }
            else
            {
                // turned soil: damp and dark in the bowl, drier thrown spoil on the lip, tongues of thrown earth, clods and
                // torn turf in the ragged edge; broad patches of lighter and darker earth keep a shelled field from going flat
                half3 loam = half3(.42h, .34h, .25h), damp = half3(.3h, .24h, .18h), spoil = half3(.5h, .43h, .33h);
                half3 turf = half3(.33h, .37h, .19h);
                float broad = CF_Noise(xz * 1.7 + 2.3);
                half3 soil = lerp(loam, damp, (half)saturate(depthN * 1.2 + (n1 - .5) * .3 + (broad - .5) * .5)) * lerp(.82h, 1.12h, (half)grain);
                soil = lerp(soil, spoil * lerp(.88h, 1.06h, (half)grain), (half)(saturate(lipN * .55 - depthN) * (.5 + .5 * n1)));
                float cover = smoothstep(.35, .85, churn + (n1 - .5) * .32 + (grain - .5) * .2 * fine);
                cover *= lerp(.72, 1, saturate(depthN * 2.5 + lipN * .6 + broad * .4));     // turf grows back between bowls
                acc = Over(acc, soil, cover);
                acc = Over(acc, spoil * lerp(.85h, 1.05h, (half)grain), m2.b * .45 * (.6 + .4 * grain));
                float turfM = smoothstep(.55, .72, n1 * .5 + n2 * .5) * smoothstep(.2, .45, churn) * (1 - smoothstep(.55, .9, churn));
                turfM = max(turfM, smoothstep(.66, .78, n1 * .35 + n2 * .65) * (1 - depthN) * .6);   // tufts that survived
                acc = Over(acc, turf * lerp(.8h, 1.15h, (half)n3), turfM * .75);
                acc = Over(acc, loam * lerp(.62h, 1.1h, (half)n3), m2.g * .85 * lerp(.5, 1, fine));
                acc = Over(acc, soot, m.a * .3);
                float2 dl = float2(CF_Noise((xz + float2(.02, 0)) * 7.3) - n1, CF_Noise((xz + float2(0, .02)) * 7.3) - n1) / .02;
                slope += (dn * .011 + dl * .02) * saturate(churn * 1.5 + m2.g) * fine;
            }

            half a = (half)acc.a;
            half3 col = (half3)(acc.rgb / max(acc.a, 1e-3));
            half3 n = normalize(half3(-slope.x, 1, -slope.y));
            // the near rim's shadow on the bowl, toward the sun
            float3 L = _MainLightPosition.xyz;
            float2 toSun = normalize(L.xz + float2(1e-5, 0));
            float tanSun = L.y / max(length(L.xz), .05);
            float h0 = m.b - m.g, shadow = 0;
            [unroll] for (int k = 1; k <= 3; k++)
            {
                float s = .03 * k * k;
                shadow = max(shadow, (CF_Height(xz + toSun * s) - h0 - s * tanSun) / (s * .3 + .004));
            }
            half occlusion = 1.0h - (paved ? .16h : .26h) * (half)depthN;
            half3 color = SE_Shade(SRGBToLinear(saturate(col)), wp, n, 0) * occlusion * (1.0h - (paved ? .35h : .5h) * (half)saturate(shadow));
            half4 result = half4(SE_ApplyFog(color, wp, i.fogCoord), a * SE_Visibility(wp));
            return _CF_Debug > .5 ? half4(churn, depthN, lipN, 1) : result;
        }
        ENDHLSL

        // paved ground (stencil bit 16 set by SE/GroundOverlay), not yet shaded by another crater
        Pass
        {
            Name "CraterPaved"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Stencil { Ref 16 ReadMask 48 WriteMask 32 Comp Equal Pass Invert }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex CraterVert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            half4 frag(Varyings i) : SV_Target { return CraterFrag(i, true); }
            ENDHLSL
        }

        // open ground (terrain): soil and turf
        Pass
        {
            Name "CraterSoil"
            Tags { "LightMode" = "UniversalForward" }
            Stencil { Ref 0 ReadMask 48 WriteMask 32 Comp Equal Pass Invert }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex CraterVert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            half4 frag(Varyings i) : SV_Target { return CraterFrag(i, false); }
            ENDHLSL
        }
    }
}
