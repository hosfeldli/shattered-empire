// The Mire's slick (R7 R8 R21 R56; MireSurface.cs): one continuous tar surface over every hex whose creatures have fused
// (the server's density field, MireField.cs). The mesh is a terrain-hugging grid per 8x8-hex chunk; this shader lifts
// it by the field: the creatures in each hex are read from two RGBA32 field textures (the previous and the current
// target, blended by _MireBlend) and interpolated over the hex lattice (three hex centres, barycentric weights), so the
// mass is a smooth surface that swells, heaves, piles up against what blocks it and climbs onto structures. Below the
// fuse threshold it sinks under the ground (the bodies run free there), with a noisy edge so the slick reads as
// merging blobs that pinch off. Burning ground never fuses. Glossy black with ember cracks that flow with the mass and
// glow hotter where it is compressed; the creatures (SE/MireCreature) share the same ember.
// 2026-12-19 (verification vs the mockups): the glow is sparse and restrained (cracks open only in scattered patches,
// pools only where the mass is compressed), the tar is glossier (a cold sky sheen), and the surface never dips under
// the ground: it rides a little above it and is pulled toward the camera in depth (SlickPull), so the terrain's own
// triangulation can no longer poke through it on slopes.
//   field texel: r = q (mass: creatures = (q/255)^2 x cap x layers), g = pile (decimetres), b = meta (bits 0-2 flow, 3 burning,
//   4 on a structure, 5 trench)
//   _MireGrid = (W, H, period, wrap)   _MireParams = (fuse, cap x layers, time, cap)
Shader "SE/MireSlick"
{
    Properties
    {
        _Gloss ("Gloss", Range(0, 1)) = .88
        _Ember ("Ember colour", Color) = (1, .34, .07, 1)
        _EmberStrength ("Ember strength", Float) = 1.35
        _Base ("Base colour", Color) = (.018, .016, .02, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+5" }
        Cull Back

        HLSLINCLUDE
        #include "SECommon.hlsl"
        TEXTURE2D(_MirePrev);
        TEXTURE2D(_MireNext);
        float _MireBlend;
        float4 _MireGrid, _MireParams;
        float _Gloss, _EmberStrength;
        float4 _Ember, _Base;

        static const float MIRE_M = 1.0 / 25.0;   // world units a metre (WorldScale.MetresPerUnit)

        // creatures, pile (m) and burning (0/1) of one hex (offset q, r), blended between the two targets
        float3 MireHex(int q, int r)
        {
            int w = (int)_MireGrid.x, h = (int)_MireGrid.y;
            if (r < 0 || r >= h) return 0;
            if (_MireGrid.w > .5) q = ((q % w) + w) % w;
            else if (q < 0 || q >= w) return 0;
            float4 a = LOAD_TEXTURE2D_LOD(_MirePrev, int2(q, r), 0);
            float4 b = LOAD_TEXTURE2D_LOD(_MireNext, int2(q, r), 0);
            float k = _MireParams.y;
            float ma = a.r * a.r * k, mb = b.r * b.r * k;
            float mass = lerp(ma, mb, _MireBlend);
            float pile = lerp(a.g, b.g, _MireBlend) * 25.5;       // decimetres / 10 = metres
            uint meta = (uint)round(b.b * 255.0);
            float fire = (meta & 8u) != 0u ? 1.0 : 0.0;
            return float3(mass, pile, fire);
        }

        // axial (qa, r) -> offset q
        int MireOffsetQ(int qa, int r) { return qa + ((r - (r & 1)) >> 1); }

        // the field at a map position: barycentric over the three nearest hex centres (the triangular dual lattice)
        float3 MireField(float2 m)
        {
            float r = m.y / 1.5;
            float qa = m.x / 1.7320508 - r * .5;
            float a0 = floor(qa), b0 = floor(r), fa = qa - a0, fb = r - b0;
            int ia = (int)a0, ib = (int)b0;
            float3 o;
            if (fa + fb < 1)
            {
                o = MireHex(MireOffsetQ(ia, ib), ib) * (1 - fa - fb)
                  + MireHex(MireOffsetQ(ia + 1, ib), ib) * fa
                  + MireHex(MireOffsetQ(ia, ib + 1), ib + 1) * fb;
            }
            else
            {
                o = MireHex(MireOffsetQ(ia + 1, ib + 1), ib + 1) * (fa + fb - 1)
                  + MireHex(MireOffsetQ(ia + 1, ib), ib) * (1 - fb)
                  + MireHex(MireOffsetQ(ia, ib + 1), ib + 1) * (1 - fa);
            }
            return o;
        }

        float MireHash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
        float MireNoise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            float2 u = f * f * (3 - 2 * f);
            return lerp(lerp(MireHash(i), MireHash(i + float2(1, 0)), u.x), lerp(MireHash(i + float2(0, 1)), MireHash(i + float2(1, 1)), u.x), u.y);
        }
        float MireFbm(float2 p) { return MireNoise(p) * .55 + MireNoise(p * 2.13 + 7.1) * .3 + MireNoise(p * 4.37 + 3.3) * .15; }

        // how fused a point is (0 loose bodies .. 1 one slick), with a noisy edge (merging, pinching blobs)
        float MireFused(float3 f, float2 m, float t)
        {
            float fuse = _MireParams.x;
            float edge = (MireFbm(m * 2.3 + float2(t * .07, -t * .05)) - .5) * fuse * .9;
            return saturate((f.x + edge - fuse * .8) / (fuse * .9)) * (1 - f.z);
        }

        // the slick's height above the ground at a map position (world units) and how fused it is
        float MireHeight(float2 m, float t, out float fused, out float3 f)
        {
            f = MireField(m);
            fused = MireFused(f, m, t);
            float body = .35 + .65 * saturate(f.x / max(1, _MireParams.w));      // one layer: ~1 m of tar
            float heave = (MireNoise(m * 1.7 + float2(t * .35, t * .21)) - .5) * .25 * fused;   // the mass breathes and heaves
            // never below the ground (a vertex sunk under it dragged whole triangles of the fused slick under the terrain:
            // the tan shards); unfused ground is clipped in the fragment instead, and a fused one rides half a metre up
            return (fused * body + f.y * smoothstep(0, .3, fused) + heave) * MIRE_M + .5 * MIRE_M * saturate(fused * 3);
        }

        // a depth bias: the vertex moved toward the camera along its own view ray (it stays on the same pixel), by about
        // a metre at operational zoom and less closer in, so the surface wins over terrain it hugs only approximately
        float3 SlickPull(float3 p)
        {
            float3 toCam = _WorldSpaceCameraPos - p;
            float d = length(toCam);
            return p + toCam / max(d, 1e-3) * min(.004 + d * .0009, .12);
        }

        struct SlickOut { float3 positionWS; float3 normalWS; float2 map; float fused; float mass; float pile; };

        SlickOut MireVertex(float3 positionWS)
        {
            SlickOut o;
            float t = _MireParams.z;
            float2 m = float2(positionWS.x, -positionWS.z);
            float fused; float3 f;
            float h = MireHeight(m, t, fused, f);
            float e = .3, fu; float3 ff;
            float hx = MireHeight(m + float2(e, 0), t, fu, ff) - MireHeight(m - float2(e, 0), t, fu, ff);
            float hz = MireHeight(m + float2(0, e), t, fu, ff) - MireHeight(m - float2(0, e), t, fu, ff);
            // map z is Unity -z: the Unity-space gradient along z flips sign
            o.normalWS = normalize(float3(-hx / (2 * e), 1, hz / (2 * e)));
            o.positionWS = positionWS + float3(0, h, 0);
            o.map = m; o.fused = fused; o.mass = f.x; o.pile = f.y;
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fog

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float4 data : TEXCOORD2;     // map x, map z, fused, mass
                float fogCoord : TEXCOORD3;
                float pile : TEXCOORD4;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wp = TransformObjectToWorld(v.positionOS);
                SlickOut s = MireVertex(wp);
                o.positionWS = s.positionWS; o.normalWS = s.normalWS;
                o.data = float4(s.map, s.fused, s.mass);
                o.pile = s.pile;
                o.positionCS = TransformWorldToHClip(SlickPull(s.positionWS));
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _MireParams.z;
                float2 m = i.data.xy;
                // the edge: per-pixel noise on the interpolated fusing, so blobs merge and pinch off instead of following triangles
                float edge = (MireFbm(m * 6.1 + float2(-t * .11, t * .08)) - .5) * .55;
                clip(i.data.z + edge - .5);
                half3 n = normalize((float3)i.normalWS);
                // wet ripples riding the surface
                float rip = MireNoise(m * 9 + float2(t * .6, -t * .4)) - .5;
                n = normalize(n + half3(rip * .18h, 0, -rip * .12h));
                float compress = saturate(i.data.w / max(1, _MireParams.w * 2.5)) + saturate(i.pile / 4.0);
                // ember cracks: thin bright seams in a slow fbm that drifts and splits, hotter where the mass is compressed
                // (sparse: the mockups show dark glossy tar with a few glowing cracks, not a web of them)
                float c = MireFbm(m * 3.2 + float2(t * .045, t * .03));
                float open = smoothstep(.6, .76, MireFbm(m * .7 + float2(-t * .012, t * .01)));      // where cracks open at all
                float seam = (1 - saturate(abs(c - .5) * 70)) * open;
                float pool = smoothstep(.84, .9, MireFbm(m * 1.4 - float2(t * .02, -t * .015))) * saturate(compress * 1.5);
                float fleck = step(.992, MireHash(floor(m * 18) + floor(t * .5))) * .6;              // glints of ember in the mass
                float pulse = .75 + .25 * sin(t * 2.1 + c * 17);
                float ember = (seam * (.3 + .6 * compress) + pool * .45 + fleck) * pulse;
                half3 albedo = (half3)_Base.rgb;
                half3 color = SE_Shade(albedo, i.positionWS, n, 0);
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                color += SE_Specular(n, viewDir, sun, (half)_Gloss, sun.shadowAttenuation) * 1.3h;
                // wet tar: a cold sky sheen at grazing angles, so the slick reads glossy rather than flat black
                half fres = pow(1.0h - saturate(dot(n, viewDir)), 5.0h);
                color += half3(.07h, .08h, .1h) * (.25h + fres);
                color += (half3)_Ember.rgb * (half)(ember * _EmberStrength);
                color = clamp(color, 0, 12.0h);
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 data : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                SlickOut s = MireVertex(TransformObjectToWorld(v.positionOS));
                o.positionCS = SE_ShadowPositionCS(s.positionWS, s.normalWS);
                o.data = float3(s.map, s.fused);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { clip(i.data.z - .5); return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 data : TEXCOORD0; };
            Varyings vert(Attributes v)
            {
                Varyings o;
                SlickOut s = MireVertex(TransformObjectToWorld(v.positionOS));
                o.positionCS = TransformWorldToHClip(SlickPull(s.positionWS));
                o.data = float3(s.map, s.fused);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { clip(i.data.z - .5); return 0; }
            ENDHLSL
        }
    }
}
