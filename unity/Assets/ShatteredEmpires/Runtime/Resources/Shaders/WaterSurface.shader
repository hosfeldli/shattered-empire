// The in-game sea, lakes and rivers (shoreline lane, 2026-12-22; Water.shader stays for anything else that uses it).
// The mesh (ChunkMeshJob) is clipped against the drawn ground, and every vertex carries the water's true depth there
// (vertex colour alpha x .9 world units; r = 1 marks running water), sampled on the same refined grid as the shore ground,
// so the depth is exact at the waterline and follows the curved coast. That replaces a camera depth texture: the project
// turns the URP depth texture off (ProjectSetup: no copy pass, no depth prepass for the procedural terrain draws) and the
// mesh depth also holds at every LOD, in every camera, at no per-pixel cost.
//   - colour: shallow turquoise over the sand shelf to deep blue-green, opacity rising with depth (a shallow bay shows its
//     bed, open sea is opaque), so deep and shallow read at a glance from every zoom
//   - two scrolling reads of the generated wave map (GroundNoise.BuildWater) at different scales and headings, a third close
//     in, and a large slow macro noise that swells and calms them patch by patch, so no repeat shows
//   - a foam band at the waterline (the wave map's foam field scrolling over it, thresholded) with wavelets lapping in
//   - Fresnel reflection of the sky, the sun's glitter, a gentle vertex swell away from the shore
//   - rivers flow: the vertex normal carries the downstream direction and speed, and the ripples scroll along it
//   - the weather as before: gusts and storms roughen it, cat's-paws, whitecaps in strong wind, rain rings
// _Horizon (the ocean beyond the map) and _RiverFar (river ribbons over the coarse ground LOD) as in Water.shader.
Shader "SE/WaterSurface"
{
    Properties
    {
        _WaterTex ("Wave normal rg, foam b, height a (GroundNoise.BuildWater)", 2D) = "gray" {}
        _Horizon ("Ocean beyond map boundary", Float) = 0
        _OceanBounds ("Playable columns, rows, wrapping", Vector) = (64, 64, 0, 0)
        _RiverFar ("Chunk drawn over the coarse ground LOD", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-50" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            // one water layer per pixel: neighbouring hexes overlap by a hair (ChunkMeshJob.WaterOverlap) so the surface is
            // watertight, and the stencil keeps that overlap (and a river ribbon over its own bend or a lake) from blending
            // twice into a dark hairline along every hex edge
            Stencil { Ref 64 ReadMask 64 WriteMask 64 Comp NotEqual Pass Replace }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog
            #include "SECommon.hlsl"
            TEXTURE2D(_WaterTex); SAMPLER(sampler_WaterTex);
            // Shared look hooks (later lighting / sky / time-of-day steps drive them; unset = the defaults below): the sky colour the
            // water reflects (rgb, a = how much it replaces the ambient-derived sky). Wind and weather come from SECommon.hlsl
            // globals (_SE_Wind, SE_WeatherAt, _SE_Wetness) shared with the ground, foliage and smoke.
            half4 _SE_SkyReflect;
            CBUFFER_START(UnityPerMaterial)
                float _Horizon;
                float4 _OceanBounds;
                float _RiverFar;
            CBUFFER_END

            // normal (ChunkMeshJob): xz the downstream direction times the flow speed on a river ribbon, (0, 1, 0) on
            // standing water. uv0 (ChunkMeshJob.RiverLift): r a river vertex's lift over the coarse ground LOD; on a bank
            // vertex gb its outward direction (Unity xz, packed 0..1) and a the ribbon's half width (0...4)
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; float4 lift : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 color : TEXCOORD1;
                float fogCoord : TEXCOORD2;
                half2 flow : TEXCOORD3;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                float3 positionOS = v.positionOS;
                // G2: over the coarse ground LOD a river ribbon rises by its packed lift (Water.shader)
                positionOS.y += v.lift.r * .6 * _RiverFar;
                if (v.lift.a > .001)
                {
                    float halfWidth = v.lift.a * .4;
                    float minimum = SE_ViewDistance(TransformObjectToWorld(positionOS)) * .0016;
                    float2 outward = normalize(v.lift.gb * 2.0 - 1.0 + 1e-5);
                    float drawn = max(minimum, halfWidth * lerp(1.0, .35, _RiverFar));
                    positionOS.xz += outward * (drawn - halfWidth);
                }
                if (_RiverFar > .5 && abs(v.lift.g - .5) + abs(v.lift.b - .5) > .01)
                {
                    float2 axis = normalize(v.lift.gb * 2.0 - 1.0 + 1e-5);
                    float2 middle = v.positionOS.xz - axis * v.lift.a * .4 + float2(unity_ObjectToWorld._m03, unity_ObjectToWorld._m23);
                    float2 field = float2(sin(middle.x * .83 + sin(middle.y * .61) * 1.4), sin(middle.y * .77 + sin(middle.x * .57 + 1.7) * 1.4)) * .30;
                    positionOS.xz += axis * dot(field, axis);
                    positionOS.y += .03;
                }
                float3 wp = TransformObjectToWorld(positionOS);
                // a gentle swell on standing water, nothing at the waterline (the clipped shore edge stays on the ground)
                float still = (1.0 - v.color.r) * (1.0 - _Horizon) * saturate(v.color.a * .9 * 14.0);
                float t = _Time.y;
                wp.y += (sin(dot(wp.xz, float2(.83, .55)) * 1.7 + t * 1.15) + sin(dot(wp.xz, float2(-.47, .88)) * 2.3 + t * .83) * .6) * .0026 * still;
                o.positionWS = wp;
                o.positionCS = TransformWorldToHClip(wp);
                o.color = v.color;
                o.flow = (half2)v.normalOS.xz;
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // the wave map's normal at uv (rg: the slope, .5 flat), as a world-space xz slope
            half2 WaveSlope(half4 s) { return (s.rg - .5h) * 2.0h; }

            half4 frag(Varyings i) : SV_Target
            {
                if (_Horizon > .5)
                {
                    // the ocean outside the map: the map's own hexes are cut out (see Water.shader)
                    float row = -i.positionWS.z * (2.0 / 3.0);
                    float column = i.positionWS.x * .577350269 - row * .5;
                    float3 cube = float3(column, row, -column - row);
                    float3 rounded = floor(cube + .5), error = abs(rounded - cube);
                    if (error.x > error.y && error.x > error.z) rounded.x = -rounded.y - rounded.z;
                    else if (error.y > error.z) rounded.y = -rounded.x - rounded.z;
                    int r = (int)rounded.y;
                    int q = (int)rounded.x + (r - (r & 1)) / 2;
                    float3 e = cube - rounded;
                    float inner = max(abs(e.x - e.y), max(abs(e.y - e.z), abs(e.z - e.x)));
                        // shoreline: the map's water is translucent now, so the ocean plane must not show under it along the hex
                    // edges: every inner map hex is cut out whole (the map's water hexes reach a hair past their outline);
                    // only the outermost ring keeps the old pixel-wide overlap, so no sky shows through at the map's edge
                    bool inMap = r >= 0 && r < (int)_OceanBounds.y && (_OceanBounds.z > .5 || q >= 0 && q < (int)_OceanBounds.x);
                    bool edgeRing = r == 0 || r == (int)_OceanBounds.y - 1 || (_OceanBounds.z < .5 && (q == 0 || q == (int)_OceanBounds.x - 1));
                    // artaudit 2026-12-23 (the seam on open sea): the outermost ring is no longer cut at all. The ocean draws after
                    // the map's water (TerrainRenderer: its queue is one later), so the stencil keeps it out wherever the map's own
                    // water drew and it only fills what that left uncovered: before, it drew first along a band inside the ring's
                    // hexes (a darker hex outline) and its own hex test, a hair off the mesh's, left slivers of sky between the two
                    if (inMap && !edgeRing) discard;
                }
                float physicalDepth = lerp(i.color.a * .9, 1.4, _Horizon);
                clip(physicalDepth - .0005);
                half river = i.color.r * (1.0h - (half)_Horizon);
                float2 p = i.positionWS.xz;
                float t = _Time.y;
                float viewDistance = SE_ViewDistance(i.positionWS);
                half nearDetail = (half)(1.0 - smoothstep(10.0, 55.0, viewDistance));
                float2 wind = normalize(_SE_Wind.xy + float2(.001, .001));
                float flowSpeed = length((float2)i.flow);
                float2 flowDir = flowSpeed > .01 ? (float2)i.flow / flowSpeed : wind;

                // the large, slow macro field: swells and calm patches, and which way the surface drifts there
                half macro = (half)SE_CloudNoise(p * .021 + t * float2(.0021, -.0013));
                half macro2 = (half)SE_CloudNoise(p * .0071 + float2(13.7, 4.1) - t * .0009);
                half swell = lerp(.45h, 1.35h, saturate(macro * .7h + macro2 * .5h - .1h));

                // two scrolling reads of the wave map, at incommensurate scales and headings; a third close in. A river's
                // ripples run downstream (and quicker the bigger it is), standing water drifts with the wind.
                float2 driftA = lerp(wind * .016, flowDir * (.05 + flowSpeed * .11), river);
                float2 driftB = lerp(float2(-wind.y, wind.x) * .011 - wind * .006, flowDir * (.08 + flowSpeed * .16), river);
                float2 rA = float2(p.x * .7986 - p.y * .6018, p.x * .6018 + p.y * .7986);    // 37 degrees
                float2 rB = float2(p.x * .4848 + p.y * .8746, p.y * .4848 - p.x * .8746);    // -61 degrees
                float2 uvA = rA * .105 + mul(float2x2(.7986, -.6018, .6018, .7986), driftA) * t;
                float2 uvB = rB * .27 + mul(float2x2(.4848, .8746, -.8746, .4848), driftB) * t;
                half4 wa = SAMPLE_TEXTURE2D(_WaterTex, sampler_WaterTex, uvA);
                half4 wb = SAMPLE_TEXTURE2D(_WaterTex, sampler_WaterTex, uvB);
                half2 sa = WaveSlope(wa), sb = WaveSlope(wb);
                // back into world axes (inverse rotations)
                float2 slope = float2(sa.x * .7986 + sa.y * .6018, -sa.x * .6018 + sa.y * .7986) * .85
                    + float2(sb.x * .4848 - sb.y * .8746, sb.x * .8746 + sb.y * .4848) * .55;
                half4 wc = half4(.5h, .5h, .5h, .5h);
                UNITY_BRANCH if (nearDetail > .01h)
                {
                    float2 uvC = p * 1.13 + float2(.31, .77) + lerp(wind * .045, flowDir * (.25 + flowSpeed * .5), river) * t;
                    wc = SAMPLE_TEXTURE2D(_WaterTex, sampler_WaterTex, uvC);
                    slope += (float2)WaveSlope(wc) * .32 * nearDetail;
                }
                slope *= swell * lerp(1.0, .4, smoothstep(25.0, 150.0, viewDistance));
                // fb/infra (item 2): ChunkMeshJob marks a river's class in green: 1 a shallow ford (choppy, rippled over its
                // gravel bed), 0 a deep river (a smoother, faster, glassy pull)
                half ford = river * i.color.g, deepRiver = river * (1.0h - i.color.g);
                slope *= lerp(1.0, .55, river) * (1.0 + ford * 1.25) * (1.0 - deepRiver * .15);   // rivers: smoother, the flow reads in the scrolling
                // weather (world pass 2026-12-12): gusts and storms roughen the water; gust fronts run downwind as darker
                // cat's-paws; rain rings where it is raining
                half4 wx = SE_WeatherAt(p);
                half rough = saturate(min(_SE_Wind.z, 3.0) * .25h + _SE_Wind.w * .5h + wx.b * 1.2h);
                half paw = (half)SE_CloudNoise(p * .35 - wind * t * (.8 + _SE_Wind.z * .3));
                slope += wind * sin(dot(p, wind) * 15.0 - t * 3.1) * rough * (.25 + paw * .6) * .35;
                float strength = .16 * (1.0 + rough);
                half3 n = normalize(half3(slope.x * strength, 1, slope.y * strength));
                half ripple = SE_RainRipples(p, wx.g * (half)_SE_WxParams.y) * nearDetail;
                n = normalize(n + half3(ripple * .25h, 0, ripple * .18h));

                // depth: colour and opacity (Beer-Lambert-like; a river's middle line is its deepest)
                half depthK = (half)(1.0 - exp(-physicalDepth * 5.5));
                half3 shallowC = half3(.050h, .175h, .165h), deepC = half3(.009h, .040h, .056h);
                half3 body = lerp(shallowC, deepC, depthK);
                body = lerp(body, half3(.048h, .070h, .058h), river * .45h);   // silty running water
                half opacity = lerp(.16h, .965h, (half)(1.0 - exp(-physicalDepth * 8.0)));
                opacity = lerp(opacity, max(opacity, .55h + depthK * .4h), river);
                // fb/infra: a ford is pale and clear (its pebbled bed shows through); a deep river dark and opaque
                body = lerp(body, half3(.17h, .29h, .26h), ford * .85h);
                opacity = lerp(opacity, .34h + depthK * .22h, ford);
                body = lerp(body, half3(.008h, .024h, .040h), deepRiver * .75h);
                opacity = lerp(opacity, max(opacity, .95h), deepRiver);
                // artaudit 2026-12-23: open sea (the depth's .9 cap) is opaque, as the ocean beyond the map is, so the map's edge
                // shows no tone step where the two meet (the 3.5% of sea floor showing through was all that differed)
                opacity = lerp(opacity, 1.0h, (half)smoothstep(.6, .88, physicalDepth) * (1.0h - river));
                half coverage = river > .5h ? smoothstep(.005h, .11h, i.color.a) : smoothstep(.0005h, .012h, (half)physicalDepth);

                half3 view = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half3 illumination = SE_Ambient(half3(0, 1, 0)) + sun.color * .55h * lerp(.6h, 1.0h, sun.shadowAttenuation);
                half ndv = saturate(dot(n, view));
                half fresnel = .02h + .98h * pow(1.0h - ndv, 5.0h);
                fresnel *= .62h;
                half skyVariation = .94h + .06h * (half)SE_CloudNoise(p * .17 + wind * t * .008);
                half3 sky = lerp(SE_Ambient(half3(0, 1, 0)) * half3(.80h, .92h, 1.10h), half3(.22h, .30h, .37h), .35h) * skyVariation;
                // the reflected sky brightens toward the horizon (grazing views), darker straight down
                sky = lerp(sky, _SE_SkyReflect.rgb * skyVariation, saturate(_SE_SkyReflect.a));
                sky *= lerp(.82h, 1.12h, 1.0h - ndv);
                // (fading with distance: far off the glints of sub-pixel waves alias into a white sheet)
                half spec = pow(saturate(dot(n, normalize(sun.direction + view))), 220.0h) * .55h * sun.shadowAttenuation
                    * lerp(1.0h, .3h, (half)smoothstep(40.0, 160.0, viewDistance));
                half sparkle = pow(saturate(dot(n, normalize(sun.direction + view))), 40.0h) * .035h * sun.shadowAttenuation * (half)nearDetail;
                // a little light scattered back up in the shallows and on the swell's crests
                half3 scatter = shallowC * illumination * (1.0h - depthK) * .35h + body * illumination * saturate(wa.a - .55h) * .5h;
                half3 color = body * illumination + scatter;
                // light from effects (SECommon SE_FxLights): a fire or a blast on the bank lights the water beside it
                if (_SE_FxLightCount > 0) color += body * SE_FxLights(i.positionWS, n) * .6h;

                // foam: a band at the waterline, wavelets lapping in over the shelf, broken by the scrolling foam field
                half foamField = wa.b * .55h + wb.b * .45h;
                foamField = lerp(foamField, wc.b, nearDetail * .35h);
                half edgeNoise = (half)SE_CloudNoise(p * 3.1 + t * float2(.05, -.03));
                // the distance to the waterline across the surface, from the depth and its slope (screen derivatives of the
                // interpolated mesh depth), so a broad shallow flat gets a thin band at its edge, not foam all over
                float pixelSize = sqrt(max(length(ddx(i.positionWS)) * length(ddy(i.positionWS)), 1e-8));
                float depthSlope = length(float2(ddx(physicalDepth), ddy(physicalDepth))) / pixelSize;
                half shoreDist = (half)(physicalDepth / max(depthSlope, .05));
                half foamWidth = .07h + edgeNoise * .07h + (half)smoothstep(30.0, 140.0, viewDistance) * .12h;
                // the band itself follows the interpolated depth (smooth along the curved waterline); the distance only
                // suppresses it over broad shallow flats (its slope is per triangle, so it must not shape the edge)
                half band = (1.0h - smoothstep(0.0h, .010h + edgeNoise * .010h + (half)smoothstep(30.0, 140.0, viewDistance) * .02h, (half)physicalDepth))
                    * (1.0h - smoothstep(foamWidth * 2.5h, foamWidth * 5.0h, shoreDist));
                half lap = (half)sin(physicalDepth * 70.0 - t * 1.7 + macro * 6.0 + edgeNoise * 2.0);
                half wavelets = smoothstep(.55h, .95h, lap) * (1.0h - smoothstep(.015h, .07h, (half)physicalDepth))
                    * (1.0h - smoothstep(foamWidth * 3.0h, foamWidth * 7.0h, shoreDist));
                half shoreFoam = saturate((band * 1.2h + wavelets * .55h) * smoothstep(.30h, .62h, foamField + band * .25h));
                // fb/polishfx (item 30): the band was all but invisible, its alpha multiplied by the body's coverage, which is
                // near zero exactly where the band is strongest. A subtle broken line of foam now shows along every coast:
                // a wider band and lapping lines, a gentler threshold on the foam field, and its own quick coverage
                bool foamFix = _SE_PolishOff.y < .5;
                half foamCover = coverage;
                if (foamFix)
                {
                    half band2 = (1.0h - smoothstep(0.0h, .010h + edgeNoise * .010h + (half)smoothstep(30.0, 140.0, viewDistance) * .025h, (half)physicalDepth))
                        * (1.0h - smoothstep(foamWidth * 2.5h, foamWidth * 5.0h, shoreDist));
                    shoreFoam = saturate((band2 * .8h + wavelets * .4h) * smoothstep(.28h, .6h, foamField + band2 * .25h));
                    foamCover = river > .5h ? coverage : smoothstep(0.0h, .0025h, (half)physicalDepth);
                }
                shoreFoam *= lerp(1.0h, .35h, river);
                // fb/infra: a ford breaks into white riffles over its gravel; a deep river shows thin streaks drawn downstream
                shoreFoam = max(shoreFoam, ford * smoothstep(.58h, .86h, foamField) * .6h);
                shoreFoam = max(shoreFoam, deepRiver * smoothstep(.86h, .97h, (half)(wa.a * .6 + wb.a * .4)) * .28h);
                // whitecaps: broken foam on the crests in strong wind and storms (open water, not rivers)
                // (sparse: broken streaks on the crests, never a white sheet, even in a gale)
                half crest = smoothstep(.70h, .92h, foamField * .6h + wa.a * .25h + paw * .25h);
                half caps = crest * saturate((rough - .5h) * 1.6h) * (1.0h - river) * saturate(depthK * 3.0h) * .6h;
                half capFar = (half)smoothstep(12.0, 30.0, viewDistance);
                caps = lerp(caps, saturate((rough - .5h) * 1.6h) * (1.0h - river) * .06h, capFar);
                half foam = saturate(shoreFoam + caps * .6h);
                half3 foamColor = illumination * half3(.80h, .84h, .86h);

                // compose: the body at its opacity, the sky reflection and glitter over it (also on the clear shallows)
                half reflectK = fresnel * (1.0h - foam);
                half alphaBody = opacity * coverage;
                half alpha = saturate(alphaBody + reflectK + spec * .5h + foam * (foamFix ? .55h : .9h) * foamCover);
                half3 rgb = color * alphaBody + sky * reflectK + sun.color * (spec + sparkle) * _SE_Glare;
                rgb = lerp(rgb / max(alpha, 1e-3h), foamColor, foam * .85h);
                rgb *= 1.0h - paw * rough * .12h;   // cat's-paws darken the surface where the gust hits
                alpha = lerp(alpha, 1.0h, (half)_Horizon);
                alpha *= coverage > 0 ? 1.0h : 0.0h;
                // the horizon is a very large quad: per-fragment fog (see Water.shader)
                float fragmentFog = ComputeFogFactor(TransformWorldToHClip(i.positionWS).z);
                return half4(SE_ApplyFog(rgb, i.positionWS, fragmentFog), alpha);
            }
            ENDHLSL
        }
    }
}
