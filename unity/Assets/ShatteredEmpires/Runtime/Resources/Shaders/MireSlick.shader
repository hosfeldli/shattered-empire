// The Mire's heap (R7 R8 R21 R56; MireSurface.cs): one continuous surface over every hex whose creatures have fused (the
// server's density field, MireField.cs). The mesh is a terrain-hugging grid per 8x8-hex chunk; this shader lifts it by
// the field (MireHeap.hlsl): the creatures in each hex are read from two RGBA32 field textures (the previous and the
// current target, blended by _MireBlend), turned into a heap height that rises with density and the server's pile, and
// interpolated over the hex lattice, then broken into mounds and towers where it is tall. Below the fuse threshold it
// sinks under the ground (the bodies run free there), with a noisy edge so the mass reads as merging blobs that pinch
// off. Burning ground never fuses.
// 2026-12-20 (mirevol lane; the user: "volumetric when dense", "too liquidy"): it was a glossy tar slick a metre or two
// thick; now it is a heap of bodies: the height follows the density (thin edges stay low, one layer ~4 m, the densest
// cores 7-14 m with mounds and towers), the surface is drawn as two layers of crawling, twitching chitin shells with legs
// and ember eyes over dark matte crevices (MireCarpet), with no wet sheen; the creatures (SE/MireCreature) clamber over it.
// 2026-12-23 (mirepolish; the coordinator: "almost pure black ... a black hole in the map"): value structure. The chitin is
// an oily dark brown-green (never black), clumps of bodies a few metres across bend the normal and shade their gaps at every
// zoom, the gaps between the mounds of a tall heap are occluded, thin film at the edge is lighter, and the ichor between the
// bodies catches the sun in a subtle wet sheen and glints.
// 2026-12-28 (mire2; the user: "living, glossy, viscous", not leaf shells): the shells are gone. The surface is thick tar
// (MireHeap.hlsl MireTar): heaving swells, ropy folds creeping along the flow, bubbles that swell and pop with a breath of
// ember; glossy (a tight sun highlight and the sky by Fresnel), a faint oil-film sheen at grazing angles, a raised wet
// bead along the edge, and the value lifted off black. The close-up reflection and veins stay behind _SE_MireWet.
//   field texel: r = q (mass: creatures = (q/255)^2 x cap x layers), g = pile (decimetres), b = meta (bits 0-2 flow, 3 burning,
//   4 on a structure, 5 trench)
//   _MireGrid = (W, H, period, wrap)   _MireParams = (fuse, cap x layers, time, cap)
Shader "SE/MireSlick"
{
    Properties
    {
        _Gloss ("Tar gloss", Range(0, 1)) = .86
        _Ember ("Ember colour", Color) = (1, .34, .07, 1)
        _EmberStrength ("Ember strength", Float) = 1.1
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry+5" }
        Cull Back

        HLSLINCLUDE
        // fb/trailer2: units fighting inside the tide fire their muzzle flashes right at its surface; the 1/d² falloff then
        // burnt flat white discs into the slick (trailer Mire reveal). A softer core here; every other surface unchanged
        #define SE_FX_SOFT_CORE .09
        #include "SECommon.hlsl"
        #include "MireHeap.hlsl"
        float _Gloss, _EmberStrength;
        float _SE_MireWet;   // trailer pass 4: the close-up wet tar and blooming embers on (1) or off (-perf-off mirewet)
        float4 _Ember;   // (mirepolish: the shell, crevice and thin-film colours are linear constants in the fragment)

        // a depth bias: the vertex moved toward the camera along its own view ray (it stays on the same pixel), by about
        // a metre at operational zoom and less closer in, so the surface wins over terrain it hugs only approximately
        float3 SlickPull(float3 p)
        {
            float3 toCam = _WorldSpaceCameraPos - p;
            float d = length(toCam);
            return p + toCam / max(d, 1e-3) * min(.004 + d * .0009, .12);
        }

        // fb/mire (2026-12-28; the user: "a full overhaul on the mire visuals"): the front. Per hex the change in creatures between
        // the two field targets (gaining: the mass advances there; losing: it is pushed back or burnt) and the flow direction
        // (meta bits 0-2, NB order; 6 holding), blended over the hex lattice like MireField. Visual only (no CPU twin).
        static const float2 MIRE_DIRS[6] = { float2(1, 0), float2(.5, -.8660254), float2(-.5, -.8660254), float2(-1, 0), float2(-.5, .8660254), float2(.5, .8660254) };
        float3 MireFrontHex(int q, int r)
        {
            int w = (int)_MireGrid.x, h = (int)_MireGrid.y;
            if (r < 0 || r >= h) return 0;
            if (_MireGrid.w > .5) q = ((q % w) + w) % w;
            else if (q < 0 || q >= w) return 0;
            float4 a = LOAD_TEXTURE2D_LOD(_MirePrev, int2(q, r), 0);
            float4 b = LOAD_TEXTURE2D_LOD(_MireNext, int2(q, r), 0);
            float k = _MireParams.y;
            float ma = a.r * a.r * k, mb = b.r * b.r * k;
            uint dir = ((uint)round(b.b * 255.0)) & 7u;
            float2 fl = dir < 6u ? MIRE_DIRS[dir] * saturate(mb / max(1, _MireParams.x)) : 0;
            return float3(mb - ma, fl);
        }
        float3 MireFront(float2 m)
        {
            float r = m.y / 1.5;
            float qa = m.x / 1.7320508 - r * .5;
            float a0 = floor(qa), b0 = floor(r), fa = qa - a0, fb = r - b0;
            int ia = (int)a0, ib = (int)b0;
            if (fa + fb < 1)
                return MireFrontHex(MireOffsetQ(ia, ib), ib) * (1 - fa - fb) + MireFrontHex(MireOffsetQ(ia + 1, ib), ib) * fa + MireFrontHex(MireOffsetQ(ia, ib + 1), ib + 1) * fb;
            return MireFrontHex(MireOffsetQ(ia + 1, ib + 1), ib + 1) * (fa + fb - 1) + MireFrontHex(MireOffsetQ(ia + 1, ib), ib) * (1 - fb) + MireFrontHex(MireOffsetQ(ia, ib + 1), ib + 1) * (1 - fa);
        }

        struct SlickOut { float3 positionWS; float3 normalWS; float2 map; float fused; float mass; float pile; float heap; };

        // normals: forward differences (3 heap evaluations, not 5) and only for the lit pass; the depth and shadow passes
        // take the up vector (the shadow bias barely cares)
        SlickOut MireVertex(float3 positionWS, bool normals)
        {
            SlickOut o;
            float t = _MireParams.z;
            float2 m = float2(positionWS.x, -positionWS.z);
            float fused; float3 f;
            float h = MireHeight(m, t, fused, f);
            o.normalWS = float3(0, 1, 0);
            if (normals && fused > .01)
            {
                float e = .12, fu; float3 ff;
                float hx = MireHeight(m + float2(e, 0), t, fu, ff) - h;
                float hz = MireHeight(m + float2(0, e), t, fu, ff) - h;
                // map z is Unity -z: the Unity-space gradient along z flips sign
                o.normalWS = normalize(float3(-hx / e, 1, hz / e));
            }
            o.positionWS = positionWS + float3(0, h, 0);
            o.map = m; o.fused = fused; o.mass = f.x; o.pile = f.y; o.heap = h / MIRE_M;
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
                float2 pile : TEXCOORD4;     // x the hexes' heap (metres), y the drawn heap's height above the ground (metres)
                float3 front : TEXCOORD5;    // fb/mire: x creatures gained since the last target (lost < 0), yz the flow (map)
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 wp = TransformObjectToWorld(v.positionOS);
                SlickOut s = MireVertex(wp, true);
                o.positionWS = s.positionWS; o.normalWS = s.normalWS;
                o.data = float4(s.map, s.fused, s.mass);
                o.pile = float2(s.pile, s.heap);
                o.front = s.fused > .01 ? MireFront(s.map) : 0;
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
                float edgeD = i.data.z + edge - .5;
                clip(edgeD);
                // fb/tidemass (2026-12-29; the user: "more like a liquid than a mass of creatures"): with the crowd (_SE_MireFilm) the
                // slick is the ground the horde has corrupted, not the horde: patches of tar and slime over the earth that close
                // up where the mass is dense, the ground showing between them, matte but for wet puddles
                bool filmOn = _SE_MireFilm > .5;
                float filmPatch = 1;
                [branch] if (filmOn)
                {
                    float dens0 = saturate(i.data.w / max(1, _MireParams.w * 1.2));
                    filmPatch = MireFbm(m * 4.1 + float2(3.7, -1.3)) * .7 + MireNoise(m * 13.3 + 5.1) * .3;
                    clip(filmPatch + dens0 * .85 + saturate(edgeD * 2) * .2 - .66);
                }
                float dens = saturate(i.data.w / max(1, _MireParams.w * 2));
                float agit = saturate(.45 + dens * .8);
                // the bodies: two layers of crawling shells over dark crevices (metres)
                float eye, rnd;
                float4 c = MireTar(m / MIRE_M, t, agit, i.front.yz, eye, rnd);   // mire2: tar, not shells
                half3 n = normalize((float3)i.normalWS);
                // mirepolish (2026-12-23; the coordinator: "almost pure black over large areas ... a black hole in the map"):
                // value structure that holds at every zoom. Clumps of bodies a few metres across (two octaves drifting and
                // heaving, analytic gradients) bend the normal and shade their gaps, so the mass reads lumpy where the carpet's
                // single shells have faded to their average; stronger where it is dense
                float2 fwm = fwidth(m);
                float pxm = max(fwm.x, fwm.y);
                float3 n1 = MireNoiseD(m * 6.3 + float2(t * .045, -t * .035));
                float3 n2 = MireNoiseD(m * 14.9 + float2(-t * .07, t * .06) + 3.1);
                float k2 = saturate(1.3 - pxm * 14.9 * 1.4);                        // the small octave fades under ~1.5 px a clump
                float clump = n1.x * .62 + lerp(.5, n2.x, k2) * .38;
                float heaveK = .85 + .15 * sin(t * 2.1 + clump * 9);                // the clumps swell and settle as bodies shove
                float lumpK = (.35 + .65 * dens) * saturate(i.data.z * 1.5) * heaveK;
                float2 cg = (n1.yz * 6.3 * .62 + n2.yz * 14.9 * .38 * k2) * (1.5 * MIRE_M) * lumpK;   // rise per world unit (clumps ~1.5 m)
                n = normalize(n + half3(-cg.x, 0, cg.y));
                // the shells' slopes on the heap's normal (map z is Unity -z)
                float3 tn = float3(-c.y, 0, c.z) * .55;   // the tar's swells, folds and bubbles (map z is Unity -z)
                n = normalize(n + (half3)tn);
                float body = smoothstep(.25, .75, c.x);   // crests (folds, domes) against troughs
                // thin: near the edge of the mass and where it is sparse, the film is lighter (a thin wet skin over the ground)
                float thin = max(1 - saturate(edgeD * 3.2), (1 - saturate(dens * 2.2)) * .65);
                // fb/mire: the front. Advancing ground burns along a molten lip, ground the mass is losing dries to a pale crust
                // (troops pushing it back, fire), and the mass streams in drifting streaks along its flow, all readable from the
                // command view (sized in map units, not metres)
                float camD = distance(i.positionWS, _WorldSpaceCameraPos);
                float grow = saturate(i.front.x / max(1, _MireParams.x * .2)), shrink = saturate(-i.front.x / max(1, _MireParams.x * .2));
                float lip = 1 - saturate(edgeD * lerp(7.0, 2.2, saturate(camD * .035)));
                float2 fl = i.front.yz; float fs = length(fl);
                float streak = 0;
                if (fs > .04)
                {
                    float2 fd = fl / fs;
                    float2 q = float2(dot(m, fd), dot(m, float2(-fd.y, fd.x)));
                    streak = (MireNoise(float2(q.x * 1.3 - t * .42, q.y * 5.5)) - .5) * saturate(fs * 1.6) * saturate(i.data.z * 2);
                }
                // colour: oily, dark brown-green chitin (linear), each shell and clump a little different, never black;
                // crevices darker; far, the average
                // units-and-effects 2026-12-23 (after2: still near-black at operational zoom): shell and film 1.5x, crevices 1.6x
                // mire2: tar. Dark warm brown-black on the crests, deeper in the troughs, a thin film lighter and olive at the
                // edge; never black (the gloss carries the form)
                half3 shellC = half3(.062h, .052h, .040h), creviceC = half3(.030h, .025h, .019h), thinC = half3(.11h, .095h, .062h);
                half3 shell = shellC * (half)(.9 + .2 * rnd) * (half)(.85 + .3 * clump);
                half3 albedo = lerp(creviceC, shell, (half)body);
                albedo = lerp(shellC * .7h + creviceC * .3h, albedo, (half)c.w) * (half)(.9 + .2 * clump);
                // some clumps redder, some greener (bodies of a few kinds packed together)
                albedo *= lerp(half3(1.12h, .94h, .82h), half3(.92h, 1.04h, 1.0h), (half)smoothstep(.3, .7, n1.x));
                albedo = lerp(albedo, thinC, (half)(thin * .7));
                albedo *= (half)(1 + streak * .8);
                albedo = lerp(albedo, half3(.15h, .13h, .1h), (half)(lip * shrink * .75));   // fb/mire: the dried, receding rim
                // fb/tidemass: corrupted earth: dark umber mud with olive slime, blacker tar in the low patches
                if (filmOn) albedo = lerp(half3(.085h, .07h, .05h) * (half)(.85 + .3 * clump), albedo * 1.15h, (half)smoothstep(.55, .85, filmPatch)) * lerp(half3(1, 1, 1), half3(.92h, 1.05h, .9h), (half)n1.x);
                // blightfx (2026-12-22): scorched slick (napalm, flamers, burnt ground) is charred black with embers in its
                // cracks while fresh; hit flashes show which weapons land where (MireHeap.hlsl MireWoundShade)
                float3 wem = 0; float steam = 0, charred = 0;
                [branch] if (_MireWoundN.y > .5) charred = MireWoundShade(m, t, wem, steam);
                albedo = lerp(albedo, half3(.011h, .0095h, .008h), (half)(charred * .85));
                eye *= 1 - charred;
                // occlusion: in the gaps between clumps, between the mounds where the heap is tall, under the shells
                float valley = MireLump(m, t);
                half ao = (half)(lerp(.78, 1.0, body) * lerp(1, .6 + .4 * smoothstep(.2, .75, clump), lumpK)
                    * lerp(1, .62 + .38 * smoothstep(.25, .8, valley), saturate(i.pile.y / 4.5)));
                // far, where the shells have faded to their average, the gaps they shade are sub-pixel: most of the occlusion
                // goes with them (stacked, it turned the far mass into a black hole)
                ao = lerp(max(ao, (half).82), ao, (half)c.w);
                half3 color = SE_Shade(albedo, i.positionWS, n, 0) * ao;
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                // mire2: glossy tar: a tight sun highlight over the whole surface (crests brightest), and a broad one
                half filmGloss = filmOn ? (half)(.25 + .75 * smoothstep(.6, .9, filmPatch)) : 1.0h;   // fb/tidemass: matte earth, wet puddles
                color += SE_Specular(n, viewDir, sun, (half)_Gloss, sun.shadowAttenuation) * (half)(.75 * (.55 + .45 * body) * (1 - charred)) * filmGloss;
                // the wet bead along the edge: a raised meniscus catches a line of light (sized to stay a few pixels at any zoom)
                float bead = saturate(edgeD * lerp(26.0, 7.0, saturate(camD * .035))) * (1 - saturate((edgeD - lerp(.05, .2, saturate(camD * .035))) * lerp(30.0, 8.0, saturate(camD * .035))));
                color += SE_Specular(normalize(n + half3(0, .6h, 0)), viewDir, sun, .7h, sun.shadowAttenuation) * (half)(bead * .9 * (1 - charred)) + (half3)thinC * (half)(bead * .35);
                // a faint oil film: thickness bands tint the sky's reflection at grazing angles
                half nvT = saturate(dot(n, viewDir));
                half3 film = (half3)(.5 + .5 * cos(6.2832 * (clump * 1.7 + c.x * .6 + float3(0, .33, .67))));
                color += film * (half)(pow(1 - nvT, 3.0) * .018 * (1 - charred) * (1 - thin * .5));
                // mirepolish: wet. The ichor between the bodies and the thin film catch the sun: a broad sheen over the
                // clumps' sunward faces and sharp glints, brightest on the wet edge; none on the charred
                half wet = (half)(saturate(.3 + .4 * (1 - body) + .55 * thin) * (1 - charred));
                wet *= filmGloss;
                color += SE_Specular(n, viewDir, sun, .5h, sun.shadowAttenuation) * wet * .55h * ao;
                color += SE_Specular(n, viewDir, sun, .82h, sun.shadowAttenuation) * wet * .4h * half3(1.0h, .95h, .82h);
                // ember: the eyes, and a faint smoulder deep in the crevices where the heap is compressed
                float compress = saturate(i.data.w / max(1, _MireParams.w * 2.5)) + saturate(i.pile.x / 8.0);
                float open = smoothstep(.55, .75, MireFbm(m * .7 + float2(-t * .012, t * .01)));
                float smoulder = pow(saturate(1 - c.x * 2.2), 4) * open * saturate(compress) * .07 * c.w;
                float pulse = .75 + .25 * sin(t * 2.1 + rnd * 17);
                float ember = (eye * 2.2 + smoulder) * pulse * (filmOn ? .35 : 1);   // mire2: eye = a bubble popping
                color += (half3)_Ember.rgb * (half)(ember * _EmberStrength);
                // fb/trailer2 (the Mire reveal: "plain and confusing"): from a distance the eyes are sub-pixel and the heap read as a
                // brown carpet; a dense, compressed heap now shows dim molten seams along its open crevices that fade in past a
                // few tens of metres, so the tide reads as a living, smouldering mass at operational zoom and at dusk
                float farK = saturate((distance(i.positionWS, _WorldSpaceCameraPos) - 1.2) * .25);
                float seam = 0;
                UNITY_BRANCH if (farK > .001) seam = open * smoothstep(.5, .72, MireFbm(m * 2.6 + float2(t * .02, -t * .015))) * saturate(compress * 1.5) * pow(saturate(1 - c.x * 1.6), 2) * farK * (1 - charred) * c.w;
                color += (half3)_Ember.rgb * (half)(seam * .7 * pulse * _EmberStrength * (filmOn ? .3 : 1));
                // trailer pass 4 (user: "the Mire up close: a wet, glossy tar surface with specular highlights, ember emissive
                // that blooms"): within a few tens of metres of the lens the ichor is a wet mirror (the sky and the sun in a
                // tight highlight, by Fresnel, strongest in the gaps and on the thin film), and hot seams open in the crevices
                // and the eyes burn bright enough to bloom. Faded by distance and skipped past it.
                UNITY_BRANCH if (_SE_MireWet > .5)
                {
                    float vd = distance(i.positionWS, _WorldSpaceCameraPos);
                    half k = (half)saturate(1.6 - vd * .5);
                    UNITY_BRANCH if (k > .001h)
                    {
                        half3 r = reflect(-viewDir, n);
                        half fres = min(.3h, .04h + .96h * pow(1.0h - saturate(dot(n, viewDir)), 5.0h));   // capped: at a grazing lens the full sky turned the tar to chrome
                        half wetK = (half)(saturate(.4 + .6 * (1 - body) + thin) * (1 - charred));
                        half3 env = GlossyEnvironmentReflection(r, .14h, 1.0h);
                        color += env * fres * wetK * k * .45h;
                        color += SE_Specular(n, viewDir, sun, .95h, sun.shadowAttenuation) * wetK * k * .9h * half3(1.0h, .93h, .8h);
                        float vein = pow(saturate(1 - c.x * 4.0), 4.0) * smoothstep(.7, .86, MireFbm(m * 3.1 + float2(t * .05, -t * .04)));
                        float throb = 1.3 + .8 * sin(t * 3.3 + rnd * 11.0);
                        color += (half3)_Ember.rgb * (half)((vein * throb + eye * 2.4) * k * (1 - charred));
                    }
                }
                // fb/mire: the advancing lip, hotter where it gains fastest, pulsing forward along the flow
                // in the gaps between the shells up close (embers through the crust), the whole band far out where the shells have faded
                float fronting = lip * lip * (.2 + .95 * grow) * lerp(1, .25 + .75 * (1 - body), c.w) * (1 - shrink) * (1 - charred);
                float lipPulse = .7 + .3 * sin(t * 3.6 - dot(m, fs > .04 ? fl / fs : float2(0, 0)) * 7);
                color += (half3)_Ember.rgb * (half)(fronting * lipPulse * _EmberStrength * (filmOn ? .45 : 1));
                color += (half3)wem;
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
                SlickOut s = MireVertex(TransformObjectToWorld(v.positionOS), false);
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
                SlickOut s = MireVertex(TransformObjectToWorld(v.positionOS), false);
                o.positionCS = TransformWorldToHClip(SlickPull(s.positionWS));
                o.data = float3(s.map, s.fused);
                return o;
            }
            half4 frag(Varyings i) : SV_Target { clip(i.data.z - .5); return 0; }
            ENDHLSL
        }
    }
}
