// The Worm (2026-12-19; MireWorms.cs, server mireWorm.js): the Mire fused into one worm. One procedural instanced draw for
// the body segments and one for the maw (HordeBatch records, 64 bytes, the creatures' layout):
//   posYaw  xyz centre (world), w radius (world units)
//   motion  xyz forward (toward the head, unit, world), w length along it (world units)
//   events  x glow (0..1, falls with its health), y seed, z melt (0 solid .. 1 sinking into the mass), w spacing (world
//           units between segments: the along-body coordinate)
//   extra   x roll (radians), y segment index from the head (-1 the maw), z flow (metres a second the hide streams
//           toward the head), w 1 the Worm (its hide is lumped; Spore Spires, MireSpires.cs, pass 0: carpet only), 2 the
//           Worm's weak point (blightfx 2026-12-22: a molten core lit from within, events.x its pulse), 3 a form of the
//           mass (fb/tidemass 2026-12-29, MireForms.cs: a lobe of a strain or a spire; lumped like the Worm, its hide in
//           metres round a closed ellipsoid, its seams and eyes in the material's _Ember, the strain's accent)
// Mesh: local +z forward, radius 1, length 1; vertex colour a = 0 a deep seam (the old molten band, the throat),
// g = 0 a tooth.
// 2026-12-20 (mirevol lane; the user: "the worm looks way too simple, they need to be a flowing worm mass", "too
// liquidy"): the hide is a knobbly mass of bodies, not glossy tar: the surface is pushed out in lumps that stream from
// the tail to the head, and drawn as the Mire's body carpet (MireHeap.hlsl: crawling chitin shells with legs and ember
// eyes over dark crevices) in coordinates that flow toward the maw, matte; the seams smoulder faintly in the crevices.
// Creatures clamber all over it on top (MireWorms emits them as MireBodies clingers).
Shader "SE/MireWorm"
{
    Properties
    {
        _Gloss ("Chitin gloss", Range(0, 1)) = .5
        _Ember ("Ember colour", Color) = (1, .34, .06, 1)
        _BandStrength ("Seam strength", Float) = 1.6
        _Base ("Shell colour", Color) = (.06, .048, .042, 1)
        _Crevice ("Crevice colour", Color) = (.012, .009, .008, 1)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Off

        HLSLINCLUDE
        #include "SECommon.hlsl"
        #include "MireHeap.hlsl"
        struct HordeInstance { float4 posYaw; float4 motion; float4 events; float4 extra; };
        StructuredBuffer<HordeInstance> _Horde;
        float _HordeTime, _Gloss, _BandStrength;
        float4 _Ember, _Base, _Crevice;

        struct WormV { float3 positionWS; float3 normalWS; float4 data; float2 hide; float3 around; float3 fwd; };

        // the lumps on the hide at (angle from the top, along the body in metres, flowing), continuous round the body
        float MW_Lump(float phi, float q, float rm)
        {
            float k = rm / 2.2;
            return MireNoise(float2(q / 2.6, cos(phi) * k + 3.1)) * .5 + MireNoise(float2(q / 2.6 + 17.3, sin(phi) * k - 5.7)) * .5;
        }

        WormV MW_Vertex(uint id, float3 p, float3 n, float4 vcolor)
        {
            WormV o;
            HordeInstance h = _Horde[id];
            float T = _HordeTime;
            float3 F = normalize(h.motion.xyz + float3(0, 1e-5, 0));
            float3 upRef = abs(F.y) > .97 ? float3(1, 0, 0) : float3(0, 1, 0);
            float3 R = normalize(cross(upRef, F));
            float3 U = cross(F, R);
            float s, c; sincos(h.extra.x, s, c);
            float3 R2 = R * c + U * s, U2 = U * c - R * s;
            float rad = h.posYaw.w, len = h.motion.w, melt = h.events.z;
            bool maw = h.extra.y < -.5;
            // the hide's coordinates: round the body from the top (the seam is on the belly) and along it from the head
            float phi = atan2(p.x, p.y);
            float rm = rad / MIRE_M;
            float along = (max(h.extra.y, 0) * h.events.w - p.z * len) / MIRE_M;
            float q = along + T * h.extra.z;                       // the hide streams toward the head
            // knobbly: lumps of bodies push the surface out (not the maw's lip and teeth)
            bool form = h.extra.w > 2.5;
            float lump = maw || h.extra.w < .5 || (h.extra.w > 1.5 && !form) ? .45 : MW_Lump(phi, q, rm);
            float bulge = 1 + (lump - .45) * .42 + sin(T * 7 + q * 1.3 + phi * 3) * .03;
            float3 lp = float3(p.xy * bulge, p.z);
            // melting into the mass near the ground: it sags, spreads and churns
            float wob = sin(T * 3.3 + p.x * 3.1 + h.events.y) * cos(T * 2.7 + p.y * 2.7) * .35 * melt;
            lp.xy *= 1 + wob;
            lp.y -= melt * .35 * saturate(lp.y + 1);
            lp.xy *= 1 + melt * .4;
            o.positionWS = h.posYaw.xyz + (R2 * lp.x + U2 * lp.y) * rad + F * lp.z * len;
            o.normalWS = normalize(R2 * n.x + U2 * n.y + F * n.z * saturate(rad / max(len, 1e-4)));
            // data: x seam glow, y tooth, z melt, w segment index
            o.data = float4(form ? h.events.x * (1 - vcolor.a * .5) : h.extra.w > 1.5 ? h.events.x : (1 - vcolor.a) * h.events.x, 1 - vcolor.g, melt,
                form ? 200 + h.extra.y : h.extra.w > 1.5 ? 100 : h.extra.w > .5 ? h.extra.y : -2 - h.extra.y);
            // round the body in metres: the Worm's segments are unit-radius meshes, but a spire's model is a slim column
            // in a unit-height box, so its own radius is used (with rad alone, its hide ran ~10x too fast round it: the
            // seams' noise aliased into flat orange patches and the bodies into vertical streaks)
            o.hide = float2(phi * rm * bulge * (h.extra.w > .5 && !form ? 1 : length(p.xy)), q);
            o.around = normalize(R2 * cos(phi) - U2 * sin(phi));
            o.fwd = F;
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

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                float4 data : TEXCOORD2;
                float fogCoord : TEXCOORD3;
                float2 hide : TEXCOORD4;
                half3 around : TEXCOORD5;
                half3 fwd : TEXCOORD6;
            };

            Varyings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                Varyings o;
                WormV w = MW_Vertex(instanceID, v.positionOS, v.normalOS, v.vcolor);
                o.positionWS = w.positionWS; o.normalWS = w.normalWS; o.data = w.data;
                o.hide = w.hide; o.around = w.around; o.fwd = w.fwd;
                o.positionCS = TransformWorldToHClip(w.positionWS);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize((float3)i.normalWS);
                // Cull Off (the procedural meshes' winding is not relied on): the normals are explicit and point outward
                float T = _HordeTime;
                // data.w: the segment index (-1 the maw's throat); a spire's is folded under -2 (its seams keep their glow)
                // a tooth: vertex g exactly 0 (the spire model paints its tar in rgb at ~.04, which is no tooth)
                bool tooth = i.data.y > .995, throat = i.data.w < -.5 && i.data.w > -1.5, spire = i.data.w <= -1.5, formL = i.data.w > 199.5;
                float segIndex = spire ? -2 - i.data.w : formL ? i.data.w - 200 : i.data.w;
                // the bodies of the hide (not on the teeth or the throat)
                float eye = 0, rnd = 0;
                float4 cp = MireCarpet(i.hide, T, .9, eye, rnd);       // (unconditional: it takes screen derivatives)
                if (tooth || throat) { cp = float4(.45, 0, 0, 0); eye = 0; }
                float body = smoothstep(.08, .2, cp.x);
                // the shells' slopes: round the body and along it (the hide's v runs from the head to the tail)
                n = normalize(n + (half3)(-(float3)i.around * cp.y + (float3)i.fwd * cp.z) * .55h);
                half3 shell = (half3)_Base.rgb * (half)(.7 + .6 * rnd);
                half3 albedo = lerp((half3)_Crevice.rgb, shell, (half)body);
                // too far for single bodies (a spire's hide, the worm from afar): a crusty mottle of clumps and crevices, not a
                // smooth grey sheen
                half mottle = (half)(.45 + 1.1 * MireFbm(i.hide * .35 + float2(0, T * .05)));
                albedo = lerp((half3)(_Base.rgb * .55 + _Crevice.rgb * .45) * mottle, albedo, (half)cp.w);
                if (tooth) albedo = half3(.16h, .13h, .1h);   // a dull bone-dark tooth
                half ao = (half)lerp(.45, 1.0, body);
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                half3 color = SE_Shade(albedo, i.positionWS, n, 0) * (tooth ? 1.0h : ao);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                color += SE_Specular(n, viewDir, sun, (half)_Gloss, sun.shadowAttenuation) * (half)(tooth ? .5 : .35 * body * cp.w);
                half rim = pow(1.0h - saturate(dot(n, viewDir)), 3.0h);
                color += half3(.045h, .036h, .03h) * rim;
                // ember: the eyes of the bodies, the seams smouldering in the crevices (a pulse running tail to maw), the throat
                float pulse = .55 + .45 * sin(T * 4.5 + segIndex * .9);
                float deep = pow(saturate(1 - cp.x * 1.8), 2);
                float seam = i.data.x * pulse * (throat ? 2.2 : spire ? 1.6 : formL ? deep * .5 : deep * .12) * (1 - .6 * i.data.z);
                // a spire's painted glow (vertex colour, interpolated over big triangles) only says where seams run: drawn as
                // thin ember cracks through the chitin there, branching (two scales), not as flat orange patches
                float2 hp = i.hide;
                float w0 = fwidth(hp.x) + fwidth(hp.y);   // (outside the branch: screen derivatives)
                if (spire)
                {
                    float c0 = abs(MireNoise(hp * .45 + float2(0, T * .02)) - .5), c1 = abs(MireNoise(hp * 1.2 + 7.7) - .5);
                    float vein = saturate(1 - c0 / (.028 + w0 * .1)) + saturate(1 - c1 / (.018 + w0 * .25)) * .55;
                    seam *= saturate(vein) * 1.2 + .04;
                }
                float ember = seam * _BandStrength + eye * 1.6 * (1 - i.data.z * .5);
                color += (half3)_Ember.rgb * (half)ember;
                // blightfx: the weak point: a molten core lit from within, brightest at its middle and pulsing, veined
                if (i.data.w > 99.5 && i.data.w < 199.5)
                {
                    half facing = saturate(dot(n, viewDir));
                    float veins = saturate(1 - abs(MireNoise(i.hide * .9 + float2(T * .7, 0)) - .5) * 6);
                    half k = (half)i.data.x;
                    color = SE_Shade(half3(.05h, .02h, .01h), i.positionWS, n, 0)
                        // (captures: brighter read as a flat cream patch, the tonemapper washing it out; deep red-orange, a hot
                        // middle only at the pulse's peak, a dark crust round its rim)
                        + half3(.9h, .22h, .03h) * (half)((.8 + 1.6 * k) * (.25 + .75 * facing * facing) + veins * 1.1 * k)
                        + half3(1.0h, .55h, .15h) * (half)(pow(facing, 6) * 1.2 * k * k);
                }
                if (any(isnan(color)) || any(isinf(color))) color = albedo;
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
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; };
            struct V2F { float4 positionCS : SV_POSITION; };
            V2F vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                WormV w = MW_Vertex(instanceID, v.positionOS, v.normalOS, v.vcolor);
                V2F o;
                o.positionCS = SE_ShadowPositionCS(w.positionWS, w.normalWS);
                return o;
            }
            half4 frag(V2F i) : SV_Target { return 0; }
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
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; };
            struct V2F { float4 positionCS : SV_POSITION; };
            V2F vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                WormV w = MW_Vertex(instanceID, v.positionOS, v.normalOS, v.vcolor);
                V2F o;
                o.positionCS = TransformWorldToHClip(w.positionWS);
                return o;
            }
            half4 frag(V2F i) : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
