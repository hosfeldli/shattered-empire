// Terrain chunks: vertex-coloured biome surface with world-space detail so large areas never look
// uniform. Photographed grass and earth are hex-tiled (three randomly offset lookups blended over a
// hexagonal lattice, after Mikkelsen 2022) so their repeat never shows; a far-scale photo layer and
// generated multi-scale ground noise (GroundNoise.cs: macro colour drift from lush green hollows through
// olive to straw-dry rises, tussocks, worn patches of loam, earth and dust, fine grain, and their filtered
// relief for hummocks and cavities) break up grassland and biome boundaries without shimmer at any zoom;
// slope rock blends by height so ledges show before cracks; developed city ground; base
// aprons and headquarters plazas from the territory field (one cohesive compound under every ring base,
// paved further with each tier); churned no-man's land and crater bowls with torn clods, scorched cores
// and pale rim debris; rain-wet ground; drifting cloud shadows; a soft glowing territory border in each
// owner's team colour; fog of war. Meshes are built off the main thread by Burst jobs.
Shader "SE/Terrain"
{
    Properties
    {
        _TerrainAtlas ("Grass / earth / limestone / aggregate", 2D) = "white" {}
        _GrassTex ("Short grass", 2D) = "white" {}
        _GrassNormal ("Grass normal", 2D) = "bump" {}
        _EarthTex ("Photographed forest earth", 2D) = "white" {}
        _EarthNormal ("Forest earth normal", 2D) = "bump" {}
        _DetailScale ("Detail scale", Float) = 1.35
        _DetailStrength ("Detail strength", Range(0, 0.5)) = 0.10
        _GroundNoise ("Ground noise (GroundNoise.cs)", 2D) = "gray" {}
        _GroundDetail ("Ground detail (GroundNoise.cs)", 2D) = "gray" {}
        _Foliage2Ground ("foliage2: lush sward and wood canopy (RenderResources)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry-10" }

        HLSLINCLUDE
        #include "SECommon.hlsl"
        #include "SESurfaces.hlsl"
        TEXTURE2D(_TerrainAtlas); SAMPLER(sampler_TerrainAtlas);
        TEXTURE2D(_GrassTex); SAMPLER(sampler_GrassTex);
        TEXTURE2D(_GrassNormal); SAMPLER(sampler_GrassNormal);
        TEXTURE2D(_EarthTex); SAMPLER(sampler_EarthTex);
        TEXTURE2D(_EarthNormal); SAMPLER(sampler_EarthNormal);
        // Procedural ground (GroundNoise.cs), tileable: noise r macro fbm, g clump height, b patch field, a grain;
        // detail r clump height, g patch field, ba the signed clump-height gradient (.5 = flat). Unset: flat grey.
        TEXTURE2D(_GroundNoise);
        TEXTURE2D(_GroundDetail);
        float4 _TerrainAtlas_TexelSize;
        CBUFFER_START(UnityPerMaterial)
            float _DetailScale;
            float _DetailStrength;
            float _Foliage2Ground;
        CBUFFER_END
        // _SE_Wetness (global rain wetness) is declared in SECommon.hlsl since the weather pass (2026-12-12)

        // Territory and base ground (Cities/TerritoryField.cs). Both share one sampler state.
        // _SE_TerritoryTex: rgb team colour (sRGB values), a signed distance to the border (0.5 = border).
        // _SE_BaseGroundTex: r apron ramp, g plaza ramp, b tier/3, a maintained.
        // _SE_TerritoryParams: x enabled, y signed-distance range (world units). Unset (0) disables both.
        TEXTURE2D(_SE_TerritoryTex); SAMPLER(sampler_SE_TerritoryTex);
        // battle-damage mask (EffectsRenderer.Damage.cs): R churned earth, G scorch, map UV
        TEXTURE2D(_SE_DamageTex); SAMPLER(sampler_SE_DamageTex);
        float _SE_DamageOn;
        TEXTURE2D(_SE_BaseGroundTex);
        float _SE_DetailSoft;   // grain fix (2026-12-22, Atmosphere): >1 biases the close photo layers one notch blurrier
        float4 _SE_TerritoryParams;
        float4 _SE_YardLook;   // fb/baseground (CityRenderer.BaseGround.cs): w 1 while the compound scheme is on
        // bodycam2 (2026-12-23): 1 while a body cam is open (GameBootstrap.BodyCam.cs): the territory border line is not drawn
        float _SE_FirstPerson;
        // Ring of influence edge (TerritoryField, 2026-11-18): _SE_InfluenceTex r = signed distance to the edge of the local
        // player's defense ring of influence (0.5 = the edge, inside > 0.5), same encoding as the territory alpha.
        // _SE_InfluenceParams: x strength (0 off, faint when idle, 1 while placing a defense), y range. _SE_InfluenceColor: sRGB team colour.
        TEXTURE2D(_SE_InfluenceTex);
        TEXTURE2D(_SE_CanopyTex); float4 _SE_CanopyParams;   // fb/treelook: crown coverage (CanopyField.cs); x on, y shade, z sun offset, w occlusion
        float4 _SE_InfluenceParams;
        float4 _SE_InfluenceColor;
        // fb/grassgpu (Rendering/GrassField.cs): x 1 while the blade field draws, y its level-of-detail scale, z/w its logical-distance
        // fade; rect: xy min, z 1 / size of its square, w the level at which far blades start to fade
        float4 _SE_GrassField, _SE_GrassRect;

        float SE_Hash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
        float SE_Noise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            float2 u = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(SE_Hash(i), SE_Hash(i + float2(1, 0)), u.x), lerp(SE_Hash(i + float2(0, 1)), SE_Hash(i + float2(1, 1)), u.x), u.y);
        }
        // fixall (2026-12-27, burnt ground looked pixelated): value noise sits on a square lattice, so a sharp threshold of it
        // (ash drifts, green shoots, coals) cuts square-cornered blocks. Two lattices, the second turned 37 degrees, averaged
        // and stretched back to the same spread: round, organic blobs. Twice the cost, so only where it shows.
        float SE_NoiseRound(float2 p)
        {
            float2 q = float2(p.x * .8 - p.y * .6, p.x * .6 + p.y * .8) * 1.07 + 17.3;
            return saturate(.5 + (SE_Noise(p) + SE_Noise(q) - 1.0) * .72);
        }

        // Shoreline lane (2026-12-22): height-based blending. At a transition the material whose surface stands higher wins
        // (grass tufts hold over sand, rock ledges over turf, sand in the hollows), over a soft band of the given depth, so
        // two materials meet along their own relief instead of a linear cross-fade. w: the layer's plain weight.
        half SE_HeightBlend(half w, half hBase, half hLayer, half depth)
        {
            half a = hBase + (1.0h - w), b = hLayer + w;
            half m = max(a, b) - depth;
            half wa = max(a - m, 0.0h), wb = max(b - m, 0.0h);
            return wb / max(wa + wb, 1e-4h);
        }

        float2 SE_Hash22(float2 p)
        {
            float3 p3 = frac(p.xyx * float3(.1031, .1030, .0973));
            p3 += dot(p3, p3.yzx + 33.33);
            return frac((p3.xx + p3.yz) * p3.zy);
        }

        // Hexagonal lattice for hex-tiling: barycentric weights of the three nearest lattice
        // vertices (Mikkelsen, "Practical Real-Time Hex-Tiling", JCGT 2022).
        void SE_HexGrid(float2 uv, out float3 w, out float2 v1, out float2 v2, out float2 v3)
        {
            uv *= 3.4641016;   // 2 * sqrt(3)
            const float2x2 gridToSkewed = float2x2(1.0, 0.0, -0.57735027, 1.15470054);
            float2 skewed = mul(gridToSkewed, uv);
            float2 baseId = floor(skewed);
            float3 temp = float3(frac(skewed), 0);
            temp.z = 1.0 - temp.x - temp.y;
            float s = step(0.0, -temp.z);
            float s2 = 2.0 * s - 1.0;
            w = float3(-temp.z * s2, s - temp.y * s2, s - temp.x * s2);
            v1 = baseId + float2(s, s);
            v2 = baseId + float2(s, 1.0 - s);
            v3 = baseId + float2(1.0 - s, s);
        }

        // A tiling photograph without a visible repeat: every hexagonal cell (cells per uv unit)
        // reads the texture at its own random offset, cross-faded over narrow seams. Gradients come
        // from the continuous uv so the offsets never pick a coarse mip.
        half4 SE_HexTiled(TEXTURE2D_PARAM(tex, samp), float2 uv, float cells)
        {
            float2 dx = ddx(uv), dy = ddy(uv);
            float3 w; float2 v1, v2, v3;
            SE_HexGrid(uv * cells, w, v1, v2, v3);
            half4 a = SAMPLE_TEXTURE2D_GRAD(tex, samp, uv + SE_Hash22(v1) * 7.13, dx, dy);
            half4 b = SAMPLE_TEXTURE2D_GRAD(tex, samp, uv + SE_Hash22(v2) * 7.13, dx, dy);
            half4 c = SAMPLE_TEXTURE2D_GRAD(tex, samp, uv + SE_Hash22(v3) * 7.13, dx, dy);
            w = pow(max(w, 0.0), 3.0);
            w /= max(w.x + w.y + w.z, 1e-4);
            return a * (half)w.x + b * (half)w.y + c * (half)w.z;
        }

        // The same with gradients supplied by the caller, so it may run inside a dynamic branch.
        half4 SE_HexTiledGrad(TEXTURE2D_PARAM(tex, samp), float2 uv, float cells, float2 dx, float2 dy)
        {
            float3 w; float2 v1, v2, v3;
            SE_HexGrid(uv * cells, w, v1, v2, v3);
            half4 a = SAMPLE_TEXTURE2D_GRAD(tex, samp, uv + SE_Hash22(v1) * 7.13, dx, dy);
            half4 b = SAMPLE_TEXTURE2D_GRAD(tex, samp, uv + SE_Hash22(v2) * 7.13, dx, dy);
            half4 c = SAMPLE_TEXTURE2D_GRAD(tex, samp, uv + SE_Hash22(v3) * 7.13, dx, dy);
            w = pow(max(w, 0.0), 3.0);
            w /= max(w.x + w.y + w.z, 1e-4);
            return a * (half)w.x + b * (half)w.y + c * (half)w.z;
        }

        // Atlas regions are sampled with explicit gradients: frac must never choose a
        // coarse mip at a repeat seam. The inset keeps neighbouring materials separate.
        half3 SurfacePhoto(float2 uv, uint layer)
        {
            float2 quadrant = float2(layer & 1u, layer < 2u ? 1.0 : 0.0);
            float2 inset = max(_TerrainAtlas_TexelSize.xy * 3.0, 0.003);
            float2 span = 0.5 - inset * 2.0;
            float2 coord = quadrant * 0.5 + inset + frac(uv) * span;
            return SAMPLE_TEXTURE2D_GRAD(_TerrainAtlas, sampler_TerrainAtlas, coord, ddx(uv) * span, ddy(uv) * span).rgb;
        }

        // A world-space frequency snapped to a whole number of repeats per world period (_SE_FogParams.x = 1/period),
        // so the ground detail lines up across the wrap seam.
        float SE_PeriodScale(float f)
        {
            float invPeriod = _SE_FogParams.x;
            return invPeriod > 1e-5 ? max(1.0, round(f / invPeriod)) * invPeriod : f;
        }

        half3 GroundPhoto(float2 uv, uint layer)
        {
            // Two orientations with a slow, continuous blend remove recognisable repeats.
            half blend = smoothstep(0.20h, 0.80h, SE_Noise(uv * 0.19 + 37.2));
            return lerp(SurfacePhoto(uv, layer), SurfacePhoto(float2(-uv.y, uv.x) + 0.37, layer), blend);
        }

        // env-art 2026-12-12: the ground of an old, abandoned town (unclaimed compounds and urban hexes). Instead of
        // one pale gravel disc: grey-brown packed earth with gravel spread in drifts, darker trodden earth along the
        // ring road, broken flagstone paving on the square and in patches near the lots (stones missing, grass in
        // the joints), and worn turf creeping in toward the edge so the town fades into the countryside.
        // inside: 0 at the town's edge, 1 well inside; core: 1 on the square inside the ring road, 0 outside.
        // Returns the albedo; pave is the paved fraction (flat, no tussock relief), green the turf fraction.
        // xzFw: fwidth(xz), taken by the caller outside any dynamic branch.
        half3 SE_TownGround(float2 xz, float2 xzFw, half3 turf, half3 earth, half3 aggregate, half inside, half core, half grain,
            out half pave, out half green)
        {
            half n1 = (half)SE_Noise(xz * 1.35 + 5.3), n2 = (half)SE_Noise(xz * 4.6 + 3.1), n3 = (half)SE_Noise(xz * 12.5 + 9.4);
            // packed earth, less saturated than field soil, mottled; gravel spread in drifts
            half3 soil = earth * half3(1.12h, 1.02h, .90h);
            half3 packed = lerp(soil, dot(soil, half3(.3h, .5h, .2h)).xxx * half3(1.04h, 1.0h, .94h), .35h);
            packed *= lerp(.82h, 1.06h, n2) * (.90h + grain * .20h);
            half3 gravel = lerp(packed, aggregate * half3(.62h, .60h, .57h), .6h) * (.92h + n3 * .16h);
            half3 g = lerp(packed, gravel, smoothstep(.55h, .80h, n1 * .55h + n3 * .45h) * .6h);
            // trodden earth along the ring road (it runs where the square's ramp is half way)
            half ringBand = saturate(core * (1.0h - core) * 4.0h);
            g *= 1.0h - ringBand * .16h * (.6h + n2 * .4h);

            // flagstones in running bond, about one metre, antialiased joints; fades out once a stone is under ~3 px
            float2 cellUv = xz / float2(.062, .044);
            float row = floor(cellUv.y);
            cellUv.x += frac(row * .5) + SE_Hash(float2(row, 3.7)) * .3;
            float2 id = floor(cellUv), f = frac(cellUv);
            float2 fw = max(xzFw / float2(.062, .044), 1e-4);
            float2 dEdge = min(f, 1.0 - f);
            half jointK = (half)(1.0 - saturate(min((dEdge.x - .06) / fw.x, (dEdge.y - .08) / fw.y) + .5));
            half visible = 1.0h - smoothstep(.18h, .45h, (half)max(fw.x, fw.y));
            half stoneH = (half)SE_Hash(id);
            // ruins pass 3: darker, weathered flags (they read near white in sun beside the ruins)
            half3 stone = lerp(half3(.22h, .21h, .19h), half3(.32h, .30h, .27h), stoneH) * (.86h + grain * .24h);
            stone = lerp(stone, stone * half3(1.06h, .98h, .88h), smoothstep(.75h, .95h, (half)SE_Hash(id + 17.3)) * .6h);   // a few warm sandstone flags
            // where paving lies: the square, plus broken patches near the lots; stones missing at the patch edges
            half paveField = core * .95h + (n1 - .5h) * .55h + (n2 - .5h) * .25h + inside * .18h - .08h;
            pave = smoothstep(.42h, .56h, paveField);
            half missing = step(paveField - .42h, (half)SE_Hash(id + 41.0) * .22h);   // ragged, stone-by-stone patch edge
            pave *= 1.0h - missing * visible;
            half3 joint = lerp(packed * .62h, turf * .72h, saturate(.35h + (1.0h - core) * .5h));
            half3 paving = lerp(stone, joint, jointK);
            paving = lerp(g * .95h, paving, visible);
            paving *= 1.0h - smoothstep(.58h, .80h, n3) * .10h;   // grime and old stains
            paving = lerp(paving, packed * .85h, smoothstep(.55h, .85h, n2) * .35h);   // ruins pass 3: dust and soot drifted over the flags
            g = lerp(g, paving, pave);

            // worn turf creeping in from the edge and in patches through the town, sparing the paving
            half creep = (1.0h - inside) * 1.25h + (n1 - .5h) * .6h + (n3 - .5h) * .22h + (1.0h - core) * .22h - ringBand * .25h;
            green = smoothstep(.34h, .62h, creep) * (1.0h - pave * .85h);
            half3 weeds = turf * lerp(half3(1.02h, 1.0h, .86h), half3(.92h, .98h, .88h), n2);   // tired, slightly yellowed
            return lerp(g, weeds, green);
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

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; half4 biome : TEXCOORD0; half4 wood : TEXCOORD1; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                float fogCoord : TEXCOORD3;
                half4 biome : TEXCOORD4;   // biome material weights: x desert, y tundra, z marsh, w lying snow (R13; ChunkMeshJob.HexBiome)
                half4 wood : TEXCOORD5;    // foliage round 2: r forest cover, g dense core, b turned autumn grove, a conifer (ChunkMeshJob.WoodAt)
            };

            // fb/firelook checkpoint 2b: the fire's arrival field is SECommon's SE_FireField
            float _SE_DebugHexGrid;
            float4 _SE_TimeOfDay;   // fb/firelook: y the night's weight (Atmosphere.cs)
            // fb/firelook (2026-12-30): how much flame stands here, 0..1 (the front markers' strips splatted into the field
            // window's a, EffectsRenderer.FireFront.cs SplatFlames; bilinear, four loads); 1 where the window carries none
            half SE_FrontFlame(float3 wp)
            {
                if (_SE_FrontInfo.w < .5) return 1.0h;
                float2 q = (wp.xz - _SE_FrontRect.xy) * _SE_FrontRect.zw - .5;
                int2 c = clamp((int2)floor(q), int2(0, 0), (int2)_SE_FrontInfo.xy - 2); float2 f = saturate(q - c);
                float a = LOAD_TEXTURE2D_LOD(_SE_FrontTex, c, 0).a, b = LOAD_TEXTURE2D_LOD(_SE_FrontTex, int2(c.x + 1, c.y), 0).a;
                float d = LOAD_TEXTURE2D_LOD(_SE_FrontTex, int2(c.x, c.y + 1), 0).a, e = LOAD_TEXTURE2D_LOD(_SE_FrontTex, c + 1, 0).a;
                return (half)lerp(lerp(a, b, f.x), lerp(d, e, f.x), f.y);
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.color = v.color;
                o.biome = v.biome;
                o.wood = v.wood;
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize(i.normalWS);
                float3 wp = i.positionWS;
                float2 p = wp.xz * _DetailScale;
                // View scale: the rig distance. The in-match camera is orthographic (size = distance * .36),
                // where eye distance says nothing about zoom.
                float camDist = unity_OrthoParams.w > .5 ? unity_OrthoParams.y / .36 : SE_ViewDistance(wp);
                half nearDetail = 1.0h - smoothstep(8.0h, 32.0h, (half)camDist);
                half midDetail = 1.0h - smoothstep(24.0h, 110.0h, (half)camDist);

                // Ground detail at three scales from the generated noise (GroundNoise.cs), every layer mip-filtered so
                // it fades to its mean with distance instead of shimmering. Macro: soft colour drift over tens of
                // hexes, independent of the hex grid, so biome colours wander across hex boundaries. Meso: tussocks
                // and worn patches, two rotated, differently scaled reads cross-faded by the macro field so neither
                // repeat shows. Micro: grain close in. The detail texture carries each scale's gradient, so the light
                // catches the bumps. Five reads in all (four outside the close-up branch).
                float2 xz = wp.xz;
                float2 uvMacro = xz * SE_PeriodScale(.0105) + float2(.13, .71);
                float2 uvDrift = xz.yx * SE_PeriodScale(.027) + float2(.57, .29);
                half4 macA = SAMPLE_TEXTURE2D(_GroundNoise, sampler_GrassTex, uvMacro);
                half m1 = macA.r, m2 = macA.b, m3 = macA.g;
                half macro = m1 * .55h + m2 * .30h + m3 * .15h;
                // the drift read: broad hummocks (its relief) and which soil a stretch of worn ground shows
                half4 drift = SAMPLE_TEXTURE2D(_GroundDetail, sampler_GrassTex, uvDrift);
                half2 hummockGrad = (drift.ab - .5h) * 2.0h;
                hummockGrad = hummockGrad.yx;
                half tone = drift.g;
                float sM1 = SE_PeriodScale(.30), sM2 = SE_PeriodScale(.21);
                float2 uvM1 = xz * sM1 + float2(.31, .17);
                float2 uvM2 = float2(-xz.y, xz.x) * sM2 + float2(.73, .41);
                half4 mesA = SAMPLE_TEXTURE2D(_GroundDetail, sampler_GrassTex, uvM1);
                half4 mesB = SAMPLE_TEXTURE2D(_GroundDetail, sampler_GrassTex, uvM2);
                half wM = smoothstep(.30h, .70h, m2);
                half clump = lerp(mesA.r, mesB.r, wM);
                half patch = lerp(mesA.g, mesB.g, wM);
                // world-space tussock gradient, the second read rotated back into world axes
                half2 gA = (mesA.ba - .5h) * 2.0h, gB = (mesB.ba - .5h) * 2.0h;
                half2 tussockGrad = lerp(gA, half2(gB.y, -gB.x) * .70h, wM);
                // micro grain, only where it can be seen (gradients from outside the branch keep the mips right)
                half microDetail = 1.0h - smoothstep(10.0h, 46.0h, (half)camDist);
                half grain = .5h; half2 grainGrad = 0;
                float sMi = SE_PeriodScale(1.15);
                float2 uvMi = xz * sMi + float2(.21, .67);
                float2 gdxMi = ddx(uvMi) * max(_SE_DetailSoft, 1.0), gdyMi = ddy(uvMi) * max(_SE_DetailSoft, 1.0);
                UNITY_BRANCH if (microDetail > .001h)
                {
                    half4 micro = SAMPLE_TEXTURE2D_GRAD(_GroundDetail, sampler_GrassTex, uvMi, gdxMi, gdyMi);
                    grain = lerp(.5h, micro.r, microDetail);
                    grainGrad = (micro.ba - .5h) * 2.0h * microDetail;
                }
                // patch edges soften with distance, so a mip-averaged field never snaps patches on and off
                half soft = lerp(.08h, .22h, smoothstep(30.0h, 160.0h, (half)camDist));

                // (perf, workstream A) the close-up photo layers (four hex-tiled reads, twelve samples) only
                // run where they show; the gradients come from outside the branch so mips stay correct
                float2 gdx = ddx(wp.xz), gdy = ddy(wp.xz);
                // grain fix (2026-12-22): the close photo layers (grass and earth colour and normals) read a little further
                // down their mips, so their near-pixel detail (lit harder by the stronger sun) no longer sparkles as grain
                float detailSoft = max(_SE_DetailSoft, 1.0);
                float2 tdx = gdx * detailSoft, tdy = gdy * detailSoft;
                bool nearOn = nearDetail > .001h;
                half3 grassFar = SAMPLE_TEXTURE2D(_GrassTex, sampler_GrassTex, wp.xz * .83 + .21).rgb;
                half3 grass = grassFar;
                UNITY_BRANCH if (nearOn) grass = SE_HexTiledGrad(TEXTURE2D_ARGS(_GrassTex, sampler_GrassTex), wp.xz * 7.0, .45, tdx * 7.0, tdy * 7.0).rgb;
                half grassLuma = dot(grass, half3(.25h, .60h, .15h));
                half farLuma = dot(grassFar, half3(.25h, .60h, .15h));
                half3 palette = SRGBToLinear(i.color.rgb);
                // vertex alpha (ChunkMeshJob.ShadeAt): 0 sea or lake floor, 1 dry land, .5..1 the wet band at the waterline
                half landK = saturate((half)i.color.a * 2.0h);
                half shoreWet = saturate(2.0h - (half)i.color.a * 2.0h) * landK;
                // vegetated land (green over red in the biome colour); deserts, rock and snow are not
                half vegetated = saturate((i.color.g - i.color.r) * 14.0h + .35h);
                // grassland proper for the new detail: green clearly over blue as well, so snow, tundra, rock and
                // sand (whose biome colours are near grey or red-over-green) keep their own look
                half lushland = saturate((i.color.g - i.color.b) * 10.0h - .4h) * saturate((i.color.g - i.color.r) * 20.0h + 1.0h);
                // beach (2026-12-23): fading into sand (biome x, the beach and desert weight) the ground is no longer grassland:
                // grass drawn over a half-sand colour took the soil patches and tussock shade and read as a dark brown strip
                lushland *= 1.0h - smoothstep(.05h, .5h, (half)i.biome.x);
                half3 albedo = palette * lerp(1.0h, clamp(grassLuma / .075h, .78h, 1.22h), nearDetail * .40h);
                // Close views retain the photograph's fine organic colour rather than
                // turning every blade into a high-contrast luminance pattern.
                albedo = lerp(albedo, grass * lerp(.85h, 1.12h, i.color.g), nearDetail * .12h);
                // A far-scale reading of the photograph keeps mid-distance ground textured.
                albedo *= lerp(1.0h, clamp(farLuma / .075h, .86h, 1.14h), midDetail * (1.0h - nearDetail * .6h) * .35h);
                // Grassland colour: no single green. Moisture follows the macro field and the lie of the land (low
                // ground near water stays lush, high rises dry out): deep green hollows, olive middle ground and
                // straw-yellow dry rises, with smaller olive bands drifting through.
                half slope = 1.0h - n.y;
                // fb/terrainlook (2026-12-28): the lie of the land (Landscape/ReliefField.cs, 0 with -perf-off relief): broad rises dry
                // toward olive and straw, dales and hollows stay lush, so the hills read by colour from the command camera
                half2 lie = SE_LieOfLand(wp);
                half dry = smoothstep(.30h, .82h, m1 * .62h + m2 * .38h + ((half)wp.y - .9h) * .18h + clamp(lie.y, -.4h, .4h) * .60h * (half)_SE_ReliefParams.w);
                half3 lushT = half3(.88h, 1.04h, .93h), oliveT = half3(1.0h, 1.0h, .84h), dryT = half3(1.14h, 1.05h, .78h);
                half3 hue = dry < .5h ? lerp(lushT, oliveT, dry * 2.0h) : lerp(oliveT, dryT, dry * 2.0h - 1.0h);
                hue = lerp(hue, oliveT * half3(.95h, .97h, .97h), smoothstep(.58h, .82h, m3) * .40h);
                albedo *= lerp(half3(1.0h, 1.0h, 1.0h), hue, lushland * .80h);
                albedo *= .92h + macro * .16h;
                // shoreline: a very large, slow variation over hundreds of metres (the ground noise read at a fifth of the macro
                // scale) so no field, sand sheet or hillside repeats from the strategic camera
                half4 macB = SAMPLE_TEXTURE2D(_GroundNoise, sampler_GrassTex, xz * SE_PeriodScale(.0023) + float2(.47, .19));
                albedo *= lerp(half3(.95h, .96h, 1.0h), half3(1.05h, 1.03h, .95h), macB.r) * (.95h + macB.b * .10h);
                // Tussocks: dense clumps darker and greener, their sun-bleached tops paler (more so where dry).
                half grassy = lushland * (1.0h - smoothstep(.25h, .55h, slope));
                albedo *= lerp(1.0h, lerp(.83h, 1.10h, clump), grassy * .80h);
                albedo = lerp(albedo, albedo * half3(1.07h, 1.04h, .86h), saturate(clump * 2.0h - 1.1h) * grassy * (.20h + dry * .35h));
                // fine grain close in: blades and pebbles
                albedo *= .88h + grain * .24h;

                // Far away the soil takes the photograph's mean colour (its smallest mip) instead of a
                // near-black constant: churned ground and crater floors read as earth, not black blobs.
                half3 earthDetail = SAMPLE_TEXTURE2D_LOD(_EarthTex, sampler_EarthTex, float2(.5, .5), 12).rgb;
                UNITY_BRANCH if (nearOn) earthDetail = lerp(earthDetail, SE_HexTiledGrad(TEXTURE2D_ARGS(_EarthTex, sampler_EarthTex), wp.xz * 3.2, .5, tdx * 3.2, tdy * 3.2).rgb, nearDetail);
                half3 earth = lerp(half3(.075h, .061h, .038h), earthDetail, .72h);
                // Worn ground: sparse, yellowed grass around small patches of brown soil or pale dust (more on dry
                // rises and slopes, fewer in damp lowland), and broad trodden areas at the macro scale.
                // tussocks fray the patch edges, so they never read as flat cut-outs
                half cover = patch + (dry - .5h) * .26h + slope * .70h + (m3 - .5h) * .10h + (clump - .5h) * .12h + (grain - .5h) * .06h - (half)_Foliage2Ground * .09h;   // foliage round 2b: fewer worn patches in the lush sward
                half sparse = smoothstep(.66h - soft, .81h, cover) * lushland;
                half worn = smoothstep(.82h - soft, .82h + soft, cover) * lushland;
                // each patch its own soil: dark loam, brown earth or pale dust (dust only where it is dry)
                half3 loam = earth * half3(1.10h, 1.02h, .94h);
                half3 brown = earth * half3(1.45h, 1.28h, 1.10h);
                half3 dust = half3(.18h, .16h, .12h);
                half3 soilT = lerp(loam, brown, smoothstep(.25h, .60h, tone));
                soilT = lerp(soilT, dust, smoothstep(.55h, .85h, tone) * dry * .7h);
                soilT *= .80h + grain * .40h;
                albedo = lerp(albedo, albedo * half3(1.05h, 1.02h, .88h), sparse * .45h);
                albedo = lerp(albedo, soilT, worn * .72h);
                // a trodden, slightly darker rim where the turf gives way to bare soil
                albedo *= 1.0h - saturate(worn * (1.0h - worn) * 4.0h) * .10h;
                half bare = smoothstep(.70h, .88h, macA.b * .65h + m3 * .35h + (patch - .5h) * .14h) * lushland * .30h;
                albedo = lerp(albedo, earth * half3(1.30h, 1.25h, 1.15h) * (.85h + grain * .3h), bare);
                // cavity: the hollows between tussocks hold shade
                albedo *= lerp(1.0h, .88h + clump * .12h, grassy * (1.0h - worn));
                // foliage round 2 (2026-12-23, user: "the grass can definitely be much more lush"): with foliage2 the grassland
                // is a living sward at every zoom where it can be seen. Two finer reads of the clump field (about 1 and 3 m
                // tufts) shade it into dark gaps and sunlit, yellow-green tops with their own relief, so at the tactical zoom,
                // where the grass cards have shrunk away, the ground still reads as thick turf; and the palette's straw drift
                // is pulled back toward a fuller green (dry rises stay a little paler, worn patches keep their soil).
                half2 swardGrad = 0;
                UNITY_BRANCH if (_Foliage2Ground > .5)
                {
                    half swVis = grassy * (1.0h - worn) * (1.0h - smoothstep(22.0h, 64.0h, (half)camDist));
                    half4 sA = SAMPLE_TEXTURE2D_GRAD(_GroundDetail, sampler_GrassTex, xz * SE_PeriodScale(3.3) + float2(.41, .09), gdx * SE_PeriodScale(3.3), gdy * SE_PeriodScale(3.3));
                    half4 sB = SAMPLE_TEXTURE2D_GRAD(_GroundDetail, sampler_GrassTex, float2(xz.y, -xz.x) * SE_PeriodScale(8.1) + float2(.17, .63), float2(gdx.y, -gdx.x) * SE_PeriodScale(8.1), float2(gdy.y, -gdy.x) * SE_PeriodScale(8.1));
                    half sward = sA.r * .58h + sB.r * .42h;
                    // round 2b: a broad drift between deep and fresh green meadow (about 20 m), so a field is never one flat tint
                    half drift = (half)SAMPLE_TEXTURE2D_GRAD(_GroundDetail, sampler_GrassTex, xz * SE_PeriodScale(1.15) + float2(.66, .28), gdx * SE_PeriodScale(1.15), gdy * SE_PeriodScale(1.15)).g;
                    half lushK = lushland * (1.0h - worn) * (1.0h - sparse * .5h);
                    albedo = lerp(albedo, albedo * half3(.82h, 1.08h, .70h), lushK * (.50h + .26h * (1.0h - dry)));   // round 2b: a fuller green
                    albedo *= lerp(half3(1, 1, 1), lerp(half3(.84h, .92h, .94h), half3(1.08h, 1.06h, .90h), smoothstep(.30h, .70h, drift)), lushK * .55h);
                    albedo *= lerp(1.0h, lerp(.66h, 1.20h, sward), swVis);
                    albedo = lerp(albedo, albedo * half3(1.06h, 1.12h, .80h), saturate(sward * 2.2h - 1.2h) * swVis * .60h);
                    swardGrad = (sA.ba - .5h) * 2.0h * swVis;
                }
                // fb/grassgpu: under the blade field the ground between the blades is in their shade (a field reads full, not
                // see-through); the shade fades out exactly as the blades do (their square's edge, their far level, the zoom)
                UNITY_BRANCH if (_SE_GrassField.x > .5)
                {
                    float2 gr = (wp.xz - _SE_GrassRect.xy) * _SE_GrassRect.z;
                    half gEdge = (half)saturate(min(min(gr.x, 1.0 - gr.x), min(gr.y, 1.0 - gr.y)) * 16.0);
                    half gLam = (half)max(log2(max(distance(_WorldSpaceCameraPos, wp) * _SE_GrassField.y, 1e-6)), 0.0);
                    half under = gEdge * (1.0h - smoothstep((half)_SE_GrassRect.w, (half)_SE_GrassRect.w + 1.0h, gLam))
                        * (1.0h - smoothstep((half)_SE_GrassField.z, (half)_SE_GrassField.w, (half)camDist)) * grassy * (1.0h - worn) * (1.0h - sparse * .5h);
                    half3 deep = lerp(half3(.66h, .72h, .58h), half3(.78h, .82h, .74h), (half)saturate((gLam - 1.0h) / 2.4h));   // the sward's shaded floor between the blades
                    albedo *= lerp(half3(1, 1, 1), deep, under);
                }

                // Biome materials (world round 3, maps request: arid maps carry DESERT, boreal TUNDRA, wetland MARSH).
                // The weights blend across hex edges like the colour, so each material fades in at its border.
                half3 bw = saturate(i.biome.xyz);
                half snowW = saturate(i.biome.w);   // R13: a boreal map's lying snow
                // shoreline: fray every biome border with the patch and tussock fields (only inside the transition: a full or
                // empty weight stays put), then let the higher surface win at the border (SE_HeightBlend)
                half fray = (patch - .5h) * .9h + (clump - .5h) * .35h + (m3 - .5h) * .3h;
                bw = saturate(bw + fray * bw * (1.0h - bw) * 4.0h * .45h);
                half grassH = clump * .7h + grain * .3h;
                bw.x = SE_HeightBlend(bw.x, grassH, .42h + (m1 - .5h) * .3h + (1.0h - clump) * .2h, .18h) * step(.004h, bw.x);
                bw.z = SE_HeightBlend(bw.z, grassH, .5h + (patch - .5h) * .4h, .2h) * step(.004h, bw.z);
                half2 biomeGrad = 0;
                half wetBiome = 0;
                UNITY_BRANCH if (bw.x + bw.y + bw.z + snowW > .004h)
                {
                    if (bw.x > .004h)
                    {
                        // DESERT: sand with broad dune swells (light on the crests, darker troughs), reddish streaks,
                        // meandering wind ripples close in and pale gravel pans with scattered stones
                        half dune = m1 * .6h + m2 * .4h;
                        half3 sand = palette * lerp(half3(.86h, .84h, .82h), half3(1.08h, 1.05h, 1.0h), smoothstep(.30h, .72h, dune));
                        sand *= lerp(half3(1, 1, 1), half3(1.07h, .99h, .88h), smoothstep(.55h, .82h, tone) * .55h);
                        float2 rd = float2(.80, .60);
                        float ph = dot(xz, rd) * 26.0 + (m3 - .5) * 9.0 + (clump - .5) * 3.0;
                        half rip = (half)sin(ph);
                        half ripK = microDetail * saturate(1.0h - slope * 2.5h);
                        sand *= 1.0h + rip * .05h * ripK;
                        biomeGrad += (half2)(rd * cos(ph)) * .12h * ripK * bw.x;
                        half pan = smoothstep(.70h, .84h, patch + (grain - .5h) * .22h);
                        sand = lerp(sand, earth * half3(1.62h, 1.42h, 1.12h) * (.8h + grain * .4h), pan * .5h);
                        sand = lerp(sand, half3(.13h, .11h, .09h), saturate((grain - .80h) * 6.0h) * microDetail * .5h);
                        albedo = lerp(albedo, sand * (.92h + grain * .16h), bw.x);
                        biomeGrad += hummockGrad * .10h * bw.x;
                    }
                    if (bw.y > .004h)
                    {
                        // TUNDRA: dark olive moss in the damp, pale lichen crusts on the rises, frost-heaved stones and
                        // old snow lingering in the hollows whatever the weather; a cold cast over all of it
                        half3 moss = palette * half3(.74h, .84h, .66h);
                        half3 lichen = palette * half3(1.20h, 1.19h, 1.08h);
                        half3 tund = lerp(moss, palette, smoothstep(.35h, .62h, clump));
                        tund = lerp(tund, lichen, smoothstep(.60h, .76h, patch + (grain - .5h) * .3h) * .8h);
                        tund = lerp(tund, half3(.26h, .26h, .25h) * (.8h + grain * .4h), saturate((grain - .74h) * 5.0h) * microDetail * .6h);
                        half lingering = smoothstep(.64h, .74h, m2 * .7h + (1.0h - dry) * .2h + (tone - .5h) * .2h) * saturate(1.0h - slope * 2.0h);
                        tund = lerp(tund, half3(.78h, .80h, .84h), lingering * .85h);
                        tund *= half3(.96h, .98h, 1.02h);
                        albedo = lerp(albedo, tund, bw.y);
                        biomeGrad += tussockGrad * .07h * bw.y;
                    }
                    if (bw.z > .004h)
                    {
                        // MARSH: wet black-brown peat, yellow-green reed beds in clumps, and standing water in the low
                        // ground (fed to the surface weather as wetness, so the hollows hold sky-mirroring pools)
                        half low = smoothstep(.52h, .66h, m1 * .55h + m3 * .45h + (.6h - (half)wp.y) * .15h);
                        half3 peat = palette * half3(.58h, .56h, .48h);
                        half3 reeds = palette * half3(1.04h, 1.08h, .76h) * lerp(.8h, 1.15h, clump);
                        half reedK = smoothstep(.45h, .70h, clump + (grain - .5h) * .3h) * (1.0h - low);
                        albedo = lerp(albedo, lerp(peat, reeds, reedK), bw.z);
                        wetBiome = bw.z * lerp(.65h, 1.0h, low);
                        biomeGrad += tussockGrad * .09h * reedK * bw.z;
                    }
                    if (snowW > .004h)
                    {
                        // R13 (feedback 2026-12-18, boreal tundra): old lying snow in large patches whatever the weather. The macro
                        // field sets where (patches several hexes across, more of the land the more the weight: whole snowfields
                        // on tundra, drifts on meadows, a dusting under the spruce), the worn-patch and tussock fields fray the
                        // edges, steep ground sheds it, and tussocks and stones poke through near the edge. Cool blue in the
                        // hollows, bright on the rises; its own surface relief is soft (the snow smooths the ground's bumps).
                        half field = m1 * .55h + m2 * .30h + (tone - .5h) * .22h + (patch - .5h) * .18h + (clump - .5h) * .10h;
                        half thresh = lerp(.80h, .26h, snowW);
                        half lie = smoothstep(thresh - .05h, thresh + .07h, field) * saturate(1.0h - slope * 2.4h);
                        lie *= saturate(.80h + (grain - .5h) * .9h + (lie - .5h) * .6h);
                        lie = saturate(lie * smoothstep(.0h, .25h, snowW));
                        half3 snowCol = lerp(half3(.66h, .71h, .79h), half3(.86h, .88h, .91h), smoothstep(.25h, .75h, tone * .6h + m3 * .4h)) * (.95h + grain * .08h);
                        albedo = lerp(albedo, snowCol, lie);
                        biomeGrad *= 1.0h - lie * .7h;
                        hummockGrad *= 1.0h - lie * .5h;
                        tussockGrad *= 1.0h - lie * .8h;
                    }
                }

                half3 weights = pow(abs(n), 4);
                weights /= max(dot(weights, half3(1, 1, 1)), .001h);
                half3 rock = GroundPhoto(wp.zy * .73, 2u) * weights.x
                    + GroundPhoto(p * .58, 2u) * weights.y + GroundPhoto(wp.xy * .73, 2u) * weights.z;
                rock *= half3(.93h, .94h, .93h) * (.92h + m2 * .16h);
                // cliffs (art review 2026-12-23: close-up rock read as blurry, smeared grey noise). A second, finer octave of
                // the rock photo (triplanar, about 3x the frequency) adds its own contrast over the coarse read, mean-preserving,
                // near the camera; and sedimentary strata run along the height, warped by slow noise so they undulate, each layer
                // its own tone with a dark parting between layers. Strata show on steep faces only and fade out with their own
                // screen frequency, so far cliffs never shimmer. Both feed rockLuma, so the relief normal picks up the ledges.
                half nearRock = 1.0h - smoothstep(14.0h, 70.0h, (half)camDist);
                half coarseLuma = dot(rock, half3(.3h, .5h, .2h));
                half3 rockFine = SurfacePhoto(wp.zy * 2.31 + .19, 2u) * weights.x + SurfacePhoto(p * 1.83 + .53, 2u) * weights.y
                    + SurfacePhoto(wp.xy * 2.31 + .71, 2u) * weights.z;
                half fineLuma = dot(rockFine, half3(.3h, .5h, .2h)) * (.92h + m2 * .16h) * .93h;
                rock *= clamp(1.0h + (fineLuma - coarseLuma) * 1.1h * nearRock, .45h, 1.6h);
                // cliff capture review (2026-12-23): evenly spaced, unbroken partings read as ruled contour lines. The beds now
                // dip across the range (a slow tilt), warp more, skip about 45% of partings (beds one to three units thick), and
                // each parting breaks along its length, so the face reads as weathered layered rock
                float sy = wp.y * 5.5 + dot(wp.xz, float2(.21, -.13)) + (SE_Noise(wp.xz * .31 + 5.3) - .5) * 2.6
                    + (SE_Noise(wp.xz * 1.7 + 1.1) - .5) * .45;
                float syFw = fwidth(sy), fy = frac(sy);
                float2 bed = SE_Hash22(float2(floor(sy), 3.7));
                half layerTone = (half)bed.x;
                half keepParting = (half)step(.45, bed.y) * (half)smoothstep(.25, .6, SE_Noise(wp.xz * 2.3 + wp.y * 1.3 + floor(sy) * 7.1));
                half parting = lerp(1.0h, (half)smoothstep(0.0, max(syFw * 1.5, .07), min(fy, 1.0 - fy)), keepParting);
                half strataK = (half)saturate(1.0 - syFw * 1.4) * saturate((1.0h - abs(n.y)) * 2.2h - .35h);
                rock *= lerp(1.0h, (.84h + layerTone * .30h) * lerp(.70h, 1.0h, parting), strataK * .85h);
                half rockLuma = dot(rock, half3(.3h, .5h, .2h));
                // Height-aware transition: bright ledges show first, grass holds in the cracks.
                // shoreline: rock takes slopes over about 35 degrees (1 - cos 35 = .18), feathered by noise, and meets the turf
                // by height (ledges over cracks); the rock photo is triplanar, so cliffs never stretch. Bright snow-covered
                // ground keeps some of its snow on the steep (a range still reads pale from far away).
                // (a broad ramp and strong noise: the slope is interpolated per triangle, so a narrow threshold drew triangle edges)
                half steepW = smoothstep(.11h, .36h, slope + (m3 - .5h) * .20h + (patch - .5h) * .14h + (clump - .5h) * .05h);
                half steep = SE_HeightBlend(steepW, grassH * .8h, rockLuma * 2.2h + (m2 - .5h) * .3h, .26h) * step(.002h, steepW);
                steep *= 1.0h - smoothstep(.62h, .80h, dot(palette, half3(.3h, .5h, .2h))) * .45h;
                steep *= landK;
                albedo = lerp(albedo, rock, steep);

                float4 gf = SE_Ground(wp);
                half3 aggregate = GroundPhoto(p * 1.26, 3u);
                half district = smoothstep(.24h, .88h, gf.r) * (1.0h - steep);
                // env-art 2026-12-12: urban hexes get the old-town ground (packed earth, broken paving, turf creeping
                // in toward the hex edges) instead of a flat aggregate wash
                half townPave = 0;
                float2 xzFw = abs(gdx) + abs(gdy);
                UNITY_BRANCH if (district > .003h)
                {
                    half tPave, tGreen;
                    half3 town = SE_TownGround(xz, xzFw, albedo, earth, aggregate, district * .6h, 0, grain, tPave, tGreen);
                    albedo = lerp(albedo, town, district * .85h);
                    townPave = tPave * district;
                }

                // Base compounds: compacted gravel aprons that grow with tier, concrete paving from
                // tier 2 (wider at tier 3) and the headquarters plaza. Abandoned compounds keep weeds.
                half apron = 0;
                bool territoryOn = _SE_TerritoryParams.x > .5;
                if (territoryOn)
                {
                    half4 bg = SAMPLE_TEXTURE2D_LOD(_SE_BaseGroundTex, sampler_SE_TerritoryTex, SE_MapUV(wp), 0);
                    UNITY_BRANCH if (bg.r > .01h && bg.a < .6h)
                    {
                        // env-art 2026-12-12: an unclaimed (abandoned) compound is an old town, not a gravel disc: town
                        // ground with a wide, ragged, mostly green edge that blends into the countryside
                        half ragged = (SE_Noise(wp.xz * .85 + 1.7) - .5h) * .30h + (SE_Noise(wp.xz * 1.9) - .5h) * .16h + (SE_Noise(wp.xz * 6.1) - .5h) * .06h;
                        half townMask = smoothstep(.34h, .62h, bg.r + ragged) * (1.0h - steep * .7h);
                        half inside = saturate((bg.r - .5h) * 2.2h + ragged);
                        half core = saturate(bg.g / .55h);
                        // ruins pass 3 (2026-12-23, review: "a huge, bright, flat paved disc ... an empty circle"): the old square
                        // is broken into flagged patches with packed earth, gravel and turf between them, so it no longer reads
                        // as one pale disc the size of the town
                        half broken = (SE_Noise(wp.xz * 2.4 + 8.3) - .5h) * 1.5h + (SE_Noise(wp.xz * 5.7 + 2.9) - .5h) * .5h;
                        core *= saturate(.45h + broken);
                        half tPave, tGreen;
                        half3 town = SE_TownGround(xz, xzFw, albedo, earth, aggregate, inside, core, grain, tPave, tGreen);
                        albedo = lerp(albedo, town, townMask);
                        townPave = max(townPave, tPave * townMask);
                        // only the paving is flat and keeps battle scars off; packed earth and turf churn like land
                        apron = townMask * tPave * .85h;
                    }
                    else if (bg.r > .01h)
                    {
                        half ragged = (SE_Noise(wp.xz * 1.9) - .5h) * .26h + (SE_Noise(wp.xz * 6.1) - .5h) * .10h;
                        apron = smoothstep(.44h, .60h, bg.r + ragged) * (1.0h - steep * .7h);
                        half keep = bg.a;
                        half tierN = bg.b * 3.0h;
                        // base-art 2026-12-13: a used verge of dirty gravel and trodden earth with darker wheel-worn
                        // patches (it was a pale beige ring that framed the base slab)
                        half3 gravel = lerp(earth, aggregate, .50h) * lerp(.80h, 1.0h, m3) * half3(1.0h, .98h, .93h);
                        gravel = lerp(gravel, earth * half3(.78h, .74h, .68h), smoothstep(.45h, .70h, (half)SE_Noise(wp.xz * 1.3 + 4.1)) * .55h);
                        float2 cell = wp.xz / .46;
                        float2 f = abs(frac(cell) - .5);
                        half seam = smoothstep(.465h, .495h, (half)max(f.x, f.y));
                        half panel = .90h + (half)SE_Hash(floor(cell)) * .16h;
                        half3 concrete = lerp(half3(.30h, .30h, .28h), aggregate * 1.6h, .35h) * panel * (1.0h - seam * .38h);
                        half pavedEdge = .80h - saturate(tierN - 2.0h) * .12h;
                        half paved = smoothstep(pavedEdge, pavedEdge + .08h, bg.r + ragged * .4h) * saturate(tierN - 1.0h) * step(.6h, keep);
                        paved = max(paved, smoothstep(.45h, .62h, bg.g + ragged * .3h) * keep);
                        half3 apronAlbedo = lerp(lerp(albedo, gravel, .55h), gravel, keep);
                        // base-art 2026-12-13: a held base's slab is the draped yard overlay (SEBaseYard.hlsl); paving here only showed as a
                        // pale ring round its ragged rim, so the verge stays dirt and gravel, a little more trodden toward the base
                        apronAlbedo = lerp(apronAlbedo, apronAlbedo * .90h, paved);
                        // fb/baseground: the verge round a held base is driven over: tyre tracks in the trodden earth in a few
                        // headings, each in its own stretch, and the gravel thrown out of the yard thinning out into it
                        UNITY_BRANCH if (_SE_YardLook.w > .5 && keep > .6h)
                        {
                            half track = 0;
                            [unroll] for (int tk = 0; tk < 3; tk++)
                            {
                                float2 td = tk == 0 ? float2(1, 0) : tk == 1 ? float2(.5, .866) : float2(-.5, .866);
                                float2 tr = float2(dot(wp.xz, td), dot(wp.xz, float2(-td.y, td.x)));
                                half ta = (half)SE_Noise(float2(tr.x * 1.1, tr.y * 26.0) + tk * 7.3);
                                half tb = (half)SE_Noise(float2(tr.x * .6 + 3.0, tr.y * 8.0) + tk * 3.1);
                                half region = saturate(((half)SE_Noise(wp.xz * .35 + tk * 11.0) - .45h) * 3.0h);
                                track = max(track, smoothstep(.58h, .76h, ta) * smoothstep(.35h, .70h, tb) * region);
                            }
                            apronAlbedo = lerp(apronAlbedo, apronAlbedo * half3(.72h, .70h, .66h), track * .55h * nearDetail);
                        }
                        // a darker trodden berm where the apron meets the land
                        half berm = saturate(apron * (1.0h - apron) * 4.0h);
                        albedo = lerp(albedo, apronAlbedo, apron) * (1.0h - berm * .10h);
                    }
                }

                // No-man's land: the old flat darkening, now torn into clods and furrows.
                half clod = SE_Noise(wp.xz * 9.0) * .6h + SE_Noise(wp.xz * 23.0 + 7.7) * .4h;
                // World round 3: the battle-damage mask. Craters, blasts, scorches and tank traffic stamped on the GPU
                // add up, so a shelled field reads as one stretch of torn, scorched ground with ragged, clod-broken
                // edges, on top of the per-hex no-man's land the server reports.
                half2 dmg = 0;
                if (_SE_DamageOn > .5) dmg = (half2)SAMPLE_TEXTURE2D_LOD(_SE_DamageTex, sampler_SE_DamageTex, SE_MapUV(wp), 0).rg;
                half churnMask = smoothstep(.06h, .5h, dmg.r + (clod - .5h) * .22h);
                half scorchMask = smoothstep(.08h, .55h, dmg.g + (clod - .5h) * .3h);
                half scar = saturate(max(gf.g, churnMask * (1.0h - apron)));
                half3 churned = earth * half3(.64h, .61h, .56h) * lerp(.70h, 1.25h, clod);
                albedo = lerp(albedo, churned, scar * .85h);
                // Crater bowls (the damage mesh tints its depression toward soil): torn soil inside,
                // a scorched core at the bottom, and pale ejecta and debris on the rims.
                half cratered = saturate(gf.a * 2.5h + scar * .6h);
                half soilness = saturate((i.color.r - i.color.g) * 12.0h + .1h) * cratered;
                half core = smoothstep(.55h, .92h, soilness);
                half rim = saturate(1.0h - abs(soilness - .28h) / .18h) * cratered;
                half3 scorched = half3(.062h, .054h, .044h) * lerp(.8h, 1.4h, clod);   // charred soil, not a black hole
                half3 debris = lerp(aggregate * half3(.85h, .82h, .78h), rock, .35h) * lerp(.75h, 1.25h, SE_Noise(wp.xz * 31.0));
                albedo = lerp(albedo, churned * .85h, soilness * .6h);
                albedo = lerp(albedo, scorched, core * .55h);
                albedo = lerp(albedo, scorched * lerp(1.0h, 1.6h, clod), scorchMask * (1.0h - apron) * .6h);
                albedo = lerp(albedo, debris, rim * smoothstep(.45h, .75h, clod) * .7h);

                // Wildfire (feedback 2026-12-18 R1, GroundField _SE_FireTex): burnt ground is charcoal with pale ash drifts,
                // ragged at its edge; felled timber leaves dark forest litter; a burning hex glows with embers (added after
                // lighting, below) under the flames EffectsRenderer.Wildfire draws.
                half emberGlow = 0;
                half frontGlow = 0;   // fb/firelook checkpoint 2: the glowing front line
                // fixall (burnt ground looked pixelated): the mask is one texel per hex and its odd rows sit half a hex over,
                // so a straight lookup cut burnt ground into blocks and stair-steps. A four-tap tent over about a hex softens it
                // everywhere (four lookups of a small texture), and inside fire ground a noise-warped tent makes the edge ragged
                // and natural, blended in from the soft one so there is no seam where the branch starts
                half4 fireG = (half4)((SE_Fire(wp + float3(.6, 0, .35)) + SE_Fire(wp + float3(-.6, 0, -.35)) + SE_Fire(wp + float3(-.35, 0, .6)) + SE_Fire(wp + float3(.35, 0, -.6))) * .25);
                float4 ffd = SE_FireField(wp);   // fb/firelook checkpoint 2b: the arrival field (its window round the view)
                half3 dbgBurn = 0;   // the debug overlay's (hex burn, field burn, cover)
                UNITY_BRANCH if (fireG.r + fireG.g + fireG.b > .004h || (ffd.w > 0 && ffd.x < .4))
                {
                    float2 fw = float2(SE_Noise(wp.xz * .9 + 1.7), SE_Noise(wp.xz * .9 - 3.1)) - .5;
                    float3 fq = wp + float3(fw.x, 0, fw.y) * .9;
                    half4 ragged = (half4)((SE_Fire(fq + float3(.55, 0, .32)) + SE_Fire(fq + float3(-.55, 0, -.32)) + SE_Fire(fq + float3(-.32, 0, .55)) + SE_Fire(fq + float3(.32, 0, -.55))) * .25);
                    fireG = lerp(fireG, ragged, smoothstep(.004h, .06h, fireG.r + fireG.g + fireG.b));
                    // visfix 2026-12-19: scorched earth by stage (r: 1 fresh ash, .55 scrub, .2 young forest; GroundField)
                    half an = (half)SE_NoiseRound(wp.xz * 3.7 + 9.1) * .6h + (half)SE_NoiseRound(wp.xz * 11.0 - 2.3) * .4h;
                    half fine = (half)SE_NoiseRound(wp.xz * 31.0 + 4.7);
                    // a clear, ragged border where the fire stopped, with a band of singed, browned grass just outside it
                    half edgeN = (an - .5h) * .30h + (fine - .5h) * .08h;
                    half burnt = smoothstep(.13h, .27h, fireG.r + edgeN) * (1.0h - apron);
                    half fringe = smoothstep(.03h, .13h, fireG.r + edgeN) * (1.0h - burnt) * (1.0h - apron);
                    // fb/firelook checkpoint 2b: where the arrival field covers, the burn ends at the front's own contour (ragged a
                    // little by fine noise), singed just ahead of it; its age says how fresh the ash is
                    // (the coordinator: "the burnt edge is blocky ... the field's texel grid showing"): smoothed on the time itself (a
                    // B-spline, SECommon) and warped a little per pixel, so the edge, its bays and islands are natural curves
                    // (only near the line: deep in the black and far ahead the four-tap reads the same, at half the cost)
                    UNITY_BRANCH if (ffd.w > 0 && ffd.x > -.6) ffd = SE_FireFieldSmooth(wp + float3(SE_Noise(wp.xz * 6.3 + 2.1) - .5, 0, SE_Noise(wp.xz * 6.3 - 4.4) - .5) * .07);
                    half cover = (half)ffd.w;
                    float fdist = ffd.x + (fine - .5h) * .025 + (an - .5h) * .035 + ((half)SE_NoiseRound(wp.xz * 23.0 + 1.9) - .5h) * .02;
                    half ageF = (half)max(ffd.y, 0);
                    UNITY_BRANCH if (cover > .001h)
                    {
                        // into the black over a short, uneven run (not a cut), and a narrow singed rim ahead, .06 to .26 wide
                        half burntF = (half)smoothstep(.02, -.03 - .05 * an, fdist) * (1.0h - apron);
                        half rimW = .06h + .2h * smoothstep(.25h, .75h, (half)SE_Noise(wp.xz * 1.6 + 7.3));
                        half fringeF = (half)(1 - smoothstep(0, rimW, fdist)) * (1.0h - burntF) * (1.0h - apron) * .8h;
                        dbgBurn = half3(burnt, burntF, cover);
                        burnt = lerp(burnt, burntF, cover); fringe = lerp(fringe, fringeF, cover);
                    }
                    albedo = lerp(albedo, lerp(albedo * half3(.56h, .51h, .45h), half3(.25h, .185h, .085h), .45h), fringe * .85h);   // fb/firelook: singed yellow-brown, not orange
                    // fresh: charcoal-black patches and grey-white ash drifts; cooling with age to a dull grey-brown, and in
                    // the scrub stage the first green shoots through it
                    half fresh = smoothstep(.62h, .92h, fireG.r);
                    fresh = lerp(fresh, lerp(1.0h, fresh, smoothstep(120.0h, 300.0h, ageF)), cover);   // checkpoint 2b: fresh char for minutes after the front
                    // fb/firelook: fewer, duller drifts (from the operational zoom the white drifts read as camouflage blotches)
                    // fb/firelook checkpoint 2 (the coordinator: "the pale cloudy mottling reads as fog shadow ... charcoal black-brown
                    // with fine ash streaks, little contrast"): fine wind-laid streaks, not blotches (lit orange by the fire they read
                    // as orange smears)
                    half streak = (half)SE_Noise(float2(dot(wp.xz, float2(.8, .6)) * 2.6, dot(wp.xz, float2(-.6, .8)) * 15.0) + 3.7);
                    half drift = smoothstep(.74h, .9h, streak * .75h + an * .25h) * .6h * lerp(1.0h, .45h, smoothstep(5.0h, 12.0h, (half)distance(_WorldSpaceCameraPos.xyz, wp)));
                    half3 charcoal = half3(.03h, .025h, .021h) * lerp(.8h, 1.2h, fine);
                    half3 greyAsh = half3(.19h, .18h, .17h) * lerp(.85h, 1.1h, fine);
                    half3 whiteAsh = half3(.2h, .19h, .18h) * lerp(.9h, 1.1h, fine);
                    half3 ashCol = lerp(charcoal, greyAsh, smoothstep(.3h, .7h, an) * .14h);   // fb/firelook: mostly char (grey blotches read as camouflage)
                    ashCol = lerp(ashCol, whiteAsh, drift * (.45h + .55h * fresh));
                    ashCol = lerp(lerp(greyAsh, earth * half3(.46h, .43h, .39h), .5h), ashCol, .3h + .7h * fresh);   // fb/firelook: grey ash, not tan
                    half sprout = (1.0h - fresh) * smoothstep(.56h, .74h, fine * .55h + (1.0h - an) * .45h);
                    ashCol = lerp(ashCol, albedo * half3(.85h, 1.05h, .75h), sprout * .65h);
                    albedo = lerp(albedo, ashCol * lerp(.8h, 1.2h, clod), burnt * .95h);
                    albedo = lerp(albedo, half3(.13h, .09h, .045h), burnt * (1.0h - burnt) * 1.6h);   // the half-burnt rim: scorched brown, not grey-green
                    half litterK = smoothstep(.05h, .5h, fireG.b) * (1.0h - apron) * smoothstep(.42h, .7h, an);
                    albedo = lerp(albedo, earth * half3(.42h, .39h, .35h) * lerp(.7h, 1.2h, clod), litterK * .55h);   // fb/firelook: dark litter
                    // embers (g: the blaze only): dark fissures in the char and a few small coals under a live blaze
                    // never a wash over the hex (visfix: the old crack mask covered most of the ground)
                    half flick = (half)SE_Noise(wp.xz * 5.3 + _Time.y * float2(.35, .8)) * .6h + (half)SE_Noise(wp.xz * 13.0 - _Time.y * float2(.9, .4)) * .4h;
                    half crackN = (half)SE_Noise(wp.xz * 8.3 + 1.7) * .7h + (half)SE_Noise(wp.xz * 21.0 - 5.1) * .3h;
                    // short broken cracks in scattered patches of the char, not long contour lines across the hex
                    half crackPatch = smoothstep(.55h, .75h, (half)SE_Noise(wp.xz * 1.9 + 3.3)) * smoothstep(.35h, .6h, fine);
                    half cracks = smoothstep(.93h, .99h, 1.0h - abs(crackN - .5h) * 2.0h) * (1.0h - drift) * crackPatch;
                    albedo = lerp(albedo, albedo * .45h, cracks * burnt);   // the cracks are dark fissures in the char, not glowing
                    // user 2026-12-19 (smoulder looked like lava): no glowing crack web; only sparse small coals, and only under a
                    // live blaze (g is the blaze alone now: smouldering ash is dark), so the glow stays at the flame line
                    half coalPts = smoothstep(.975h, .995h, fine) * smoothstep(.45h, .2h, an);   // fb/firelook: fewer, smaller coals
                    // checkpoint 2b: where the field covers, the coals and the black under the blaze follow the front (fading over the
                    // seconds after it passed), not the whole burning hex
                    half blazeK = lerp(saturate(fireG.g * 1.5h), (half)(1 - smoothstep(4, 40, ageF)) * (half)saturate(ffd.z * 1.5), cover);
                    emberGlow = lerp(fireG.g, (half)ffd.z * (half)(1 - smoothstep(3, 25, ageF)), cover) * coalPts * .45h * (.45h + flick * .9h) * burnt;
                    albedo = lerp(albedo, half3(.02h, .015h, .012h), blazeK * .6h * burnt);
                    // fb/firelook (fire item 4): the burn front. A thin, ragged glowing line where the blaze meets unburnt ground
                    // (the outer edge of the blaze, not its burnt-out back), singed dark just behind it; and on freshly burnt
                    // ground a few dim smoulder spots breathing in the ash (g's weak smoulder glow, GroundField SmoulderGlow)
                    UNITY_BRANCH if (_SE_BurnFront.x > .5)
                    {
                        half bn = fireG.g + (an - .5h) * .14h;   // a broad wobble only (the fine noise broke it into a glowing lace)
                        // narrow: the tent-filtered blaze fades over most of a hex, so a wide g window lit a whole hex-wide ring
                        // a line a pixel or two wide wherever the field crosses the front value (a g window widened into orange rivers
                        // across slowly varying blaze), faded out with distance where it can only alias
                        half bw = max((half)fwidth(bn) * 1.3h, .004h);
                        half band = 1.0h - smoothstep(bw * .35h, bw, abs(bn - .115h));
                        // fb/firelook step 4: close in only; from the operational zoom the front's flames carry the line (the
                        // coordinator: "thin orange squiggles on the ground at operational zoom")
                        band *= 1.0h - smoothstep(6.0h, 11.0h, (half)distance(_WorldSpaceCameraPos.xyz, wp));
                        // only beside live flames (the fire light map), and broken into short drifting runs of embers: a whole
                        // contour round a burnt-out patch read as a glowing map border
                        half nearFire = saturate(dot(SE_FireLight(wp, half3(0, 1, 0)), half3(1, 1, 1)) * 3.0h);
                        band *= nearFire * smoothstep(.38h, .62h, (half)SE_Noise(wp.xz * 1.7 + _Time.y * .15));
                        band *= (1.0h - smoothstep(.5h, .8h, fireG.r)) * (1.0h - apron) * smoothstep(.2h, .5h, fireG.g * 4.0h);
                        band *= _SE_FrontRect.w > .5 ? 0.0h : 1.0h;   // fb/firelook checkpoint 2: the front line map draws the edge (no squiggles)
                        albedo = lerp(albedo, half3(.05h, .035h, .025h), saturate(band * 1.6h) * .7h);
                        half sm = saturate(fireG.g * 9.0h) * (1.0h - smoothstep(.13h, .26h, fireG.g)) * smoothstep(.55h, .85h, fireG.r);
                        // small, sparse and broken (not round orange dots): a fine cell masked by a patchy coarse one
                        half spot = smoothstep(.972h, .995h, (half)SE_NoiseRound(wp.xz * 31.0 + 2.9)) * smoothstep(.45h, .7h, (half)SE_Noise(wp.xz * 4.1 + 7.7)) * sm;
                        half breathe = .55h + .45h * (half)sin(_Time.y * 1.3 + an * 23.0);
                        emberGlow = max(emberGlow, (band * (.35h + flick * .9h) * .25h + spot * breathe * .2h) * (half)_SE_BurnFront.y);
                    }
                    // fb/firelook checkpoint 2: the front line under the baked strips, one continuous glowing edge along the
                    // flames' foot (about half a flame's height wide), black right behind it
                    // (the line wanders a little in and out, so it is a ragged burning edge and never a drawn hexagon)
                    // (checkpoint 2b: the field's contour, ragged a little, so it is a burning edge and never a drawn hexagon)
                    UNITY_BRANCH if (cover > .01h && ffd.z > .01 && fdist > -.4 && fdist < .05)
                    {
                        half fd = 1.0h - smoothstep(7.0h, 11.0h, (half)distance(_WorldSpaceCameraPos.xyz, wp));
                        half heatF = (half)saturate(ffd.z);
                        // black right behind the flames (the ash still to cool), the ground just ahead lit by them (the light map)
                        albedo = lerp(albedo, half3(.018h, .014h, .012h), (half)smoothstep(.0, -.03, fdist) * (half)(1 - smoothstep(.15, .4, -fdist)) * heatF * .8h * cover * (1.0h - apron));
                        UNITY_BRANCH if (fd > .001h)
                        {
                        half emb = (half)SE_Noise(wp.xz * 9.0 + _Time.y * float2(.12, .3)) * .6h + (half)SE_Noise(wp.xz * 23.0 - _Time.y * float2(.35, .2)) * .4h;
                        // a bed of embers along the foot, about half a flame's height deep, broken where the noise is low; behind it
                        // a few coals dying over the seconds after the front passed
                        // (2026-12-30, the coordinator: at night "salmon pink ... a broad flat ribbon where no flame stands"): narrower
                        // at night, and only where the markers' flames stand (SE_FrontFlame): full under a full flame, broken into
                        // embers under a low one, nothing where none stands, so it is a glow under the flames, not a painted border
                        half nightF = (half)saturate(_SE_TimeOfDay.y);
                        // its leading edge comes up over a second as the front passes (by the field's age), not with the distance alone:
                        // where the field is nearly level (a pocket or a bay burning out at once) a whole patch lit up in one frame
                        half core = (half)(smoothstep(lerp(-.075, -.05, (float)nightF), lerp(-.02, -.013, (float)nightF), fdist) * (1 - smoothstep(.004, .035, fdist)) * smoothstep(-.5, .35, ffd.y));
                        half flameM = SE_FrontFlame(wp);
                        core *= lerp(smoothstep(.56h, .8h, emb) * 1.3h * smoothstep(.02h, .15h, flameM), 1.0h, smoothstep(.35h, .75h, flameM));
                        half coals = (half)(1 - smoothstep(.5, 6, ageF)) * (half)step(fdist, 0) * smoothstep(.62h, .8h, emb);
                        // (the embers' brightness by the flame standing there, which rises and falls over a second: by the field's heat, which
                        // steps from cell to cell and as a hex catches, a patch went from red to pale yellow in one frame)
                        half heatC = lerp(.5h, 1.0h, smoothstep(.35h, 1.0h, flameM));
                        frontGlow = (core * (.35h + .65h * smoothstep(.28h, .72h, emb)) * .6h * heatC + coals * .1h * heatF) * cover * fd * (1.0h - apron) * (half)(_SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1);
                        }
                    }
                }
                half woodland = saturate((i.color.g - i.color.r) * 7.0h);
                albedo = lerp(albedo, earth * half3(.82h, .93h, .73h), woodland * nearDetail * .26h * (1.0h - apron));
                // foliage round 2: the woods (ChunkMeshJob.WoodAt; foliage2 only). fb/forestfloor (2026-12-26, user: "when really
                // zoomed out the ground cover in forests is too high contrast to the grass ... it doesn't need to be dark green or
                // brown"): the near-black canopy mass this laid over every wood from the operational zoom out (and the turned
                // groves' brown and red) is gone, since the trees themselves mark the forest at every zoom (specks past the far
                // band). What is left is a gentle leaf-litter floor close in: a little darker and yellower under the trees,
                // more in a dense core, fading out by the operational zoom so from high up a wood's ground matches the grass
                // around it. WoodAt's soft support blends it into the open ground (no hex outline). Burnt, felled and shelled
                // woods lose it.
                UNITY_BRANCH if (_Foliage2Ground > .5 && i.wood.r > .004h)
                {
                    half fw = saturate(i.wood.r) * (1.0h - apron) * (1.0h - steep * .5h);
                    half gone = saturate((fireG.r + fireG.b) * 3.0h + scar * 1.2h);
                    fw *= (1.0h - gone) * (1.0h - smoothstep(12.0h, 40.0h, (half)camDist));
                    half3 litter = half3(.93h, .92h, .80h) * (1.0h - (half)i.wood.g * .05h);
                    // leaf litter drifts in patches (the clump field), so the floor is not one flat tint
                    litter = lerp(litter, litter * half3(1.04h, .98h, .88h), saturate(clump * 1.6h - .5h));
                    albedo *= lerp(half3(1, 1, 1), litter, fw);
                    // fixall (forests faint at overview zoom): past the strategic zoom, where the trees are specks, a wood's ground
                    // takes the canopy's texture instead: crowns and gaps as lighter and darker mottling round the same tone (no
                    // darker hue: the user turned the dark ground cover down), and a touch richer green, so a wood reads as
                    // woodland against the smooth grass
                    half fo = saturate(i.wood.r * 2.4h) * (1.0h - apron) * (1.0h - gone) * smoothstep(55.0h, 100.0h, (half)camDist);   // overview only: no cost at the battle and middle zooms
                    if (fo > .004h)
                    {
                        half cn = (half)SE_Noise(wp.xz * 2.6 + 3.3) * .6h + (half)SE_Noise(wp.xz * 6.1 - 1.9) * .4h;
                        cn = smoothstep(.28h, .72h, cn);   // crowns and gaps, not a soft wash
                        half lumF = dot(albedo, half3(.30h, .59h, .11h));
                        half3 rich = lerp(half3(lumF, lumF, lumF), albedo, 1.12h);
                        albedo = lerp(albedo, rich * (1.0h + (cn - .5h) * .7h), fo);
                    }
                }
                // blightatmo (2026-12-22): ground the Mire's slick has held goes grey and dead, ragged at its edge, and
                // recovers once it is clear (Horde/MireCorruption.cs, SECommon SE_Corruption: one texture read, 0 outside the Blight)
                half rot = (half)SE_Corruption(wp);
                UNITY_BRANCH if (rot > .004h)
                {
                    half rn = (half)SE_Noise(wp.xz * 2.9 + 4.1) * .65h + (half)SE_Noise(wp.xz * 13.0 - 1.7) * .35h;
                    half rotK = smoothstep(.12h, .62h, rot + (rn - .5h) * .38h) * (1.0h - apron);
                    half lum = dot(albedo, half3(.30h, .59h, .11h));
                    half3 dead = lerp(half3(lum, lum, lum) * half3(.78h, .77h, .74h), earth * half3(.40h, .39h, .37h), .3h + .3h * rn);
                    albedo = lerp(albedo, dead, rotK * .92h * (half)(_SE_BlightParams.y > 0 ? _SE_BlightParams.y : 1));   // y: fb/tidemass, fainter after the crowd
                }
                half damp =smoothstep(.60h, .85h, m2) * vegetated * .5h;
                // ground under falling rain is wet at once (regional rain, WeatherField); the server's wetness builds up slowly
                half wet = saturate(max(max(max(_SE_Wetness, gf.b), SE_WeatherAt(wp.xz).g * .85h), wetBiome) + damp * .35h);
                // beach lane (2026-12-23): the wet band at the waterline is in the vertex colour now (ChunkMeshJob.CoastShade),
                // on both sides of the drawn waterline. Darkened here, it stopped dead at the first vertex under the water
                // (vertex alpha 0, no shoreWet), and the shallow bed beyond, seen through clear water, is pale sand: the
                // band read as a dark, straight-sided strip along every wide beach, with the triangles' teeth on its water side.
                // shoreWet still lends the wet sand its glint (below)
                // surface weather (world: weather pass 2026-12-12, SEWeatherSurface.hlsl): wet darkening by porosity,
                // puddles in level hollows with rain rings, lying snow; replaces the flat 18 % darkening
                // fb/terrainlook: hollows hold shade and crests catch the light (paving and the base slab stay even)
                albedo *= lerp(1.0h, SE_HollowShade(lie), landK * (1.0h - apron * .7h) * (1.0h - townPave * .5h));
                half3 swN = n;
                // R28: puddles fill and drain with the slow server wetness (gf.b) and marsh water, not the instant rain
                SESurfaceWeather sw = SE_SurfaceWeatherPool(albedo, swN, wp, wet, lerp(1.0h, .5h, saturate(steep + district * .3h + townPave * .5h)), 1.0h - steep, saturate(max(gf.b * 1.25h, wetBiome)));
                n = swN;
                wet = sw.wet;

                // fb/terrainlook: hillshade. Lowland slopes stay drivable (a few degrees), too gentle for the sun to show from above, so
                // the light sees the large-scale slope steepened (the material choice above still reads the true slope): sunward
                // faces brighten and the far sides shade. Strongest at the command zoom, about half close in (the 3D ground and
                // its shadows read there), fading out on steep ground (cliffs already shade) and on paving.
                half hs = (half)_SE_ReliefParams.y * landK * (1.0h - apron) * (1.0h - townPave) * (1.0h - smoothstep(.05h, .22h, 1.0h - n.y))
                    * lerp(.45h, 1.0h, smoothstep(6.0h, 30.0h, (half)camDist));
                n = normalize(half3(n.x * (1.0h + hs), n.y, n.z * (1.0h + hs)));
                half relief = lerp(grassLuma, rockLuma, steep);
                n = SE_Relief(wp, n, relief, .00012h + steep * .00050h);
                // Ground relief from the filtered gradients: broad hummocks everywhere on land, tussocks on grass and
                // grain close in, so the low sun catches the ground instead of a flat wash. Paving stays flat.
                half land = landK * (1.0h - apron) * (1.0h - max(townPave, district * .3h));
                half2 groundGrad = hummockGrad * .10h + tussockGrad * (.05h + grassy * (.08h + nearDetail * .10h)) * (1.0h - worn * .5h) + grainGrad * .12h + biomeGrad + swardGrad * .07h;
                n = normalize(n + half3(-groundGrad.x, 0, -groundGrad.y) * land * (1.0h - steep * .6h));
                UNITY_BRANCH if (nearOn)
                {
                    half3 grassNormal = UnpackNormal(SE_HexTiledGrad(TEXTURE2D_ARGS(_GrassNormal, sampler_GrassNormal), wp.xz * 7.0, .45, tdx * 7.0, tdy * 7.0));
                    n = normalize(n + half3(grassNormal.x, 0, grassNormal.y) * nearDetail * (1 - steep) * (1.0h - apron) * .10h);
                    half3 earthNormal = UnpackNormal(SE_HexTiledGrad(TEXTURE2D_ARGS(_EarthNormal, sampler_EarthNormal), wp.xz * 3.2, .5, tdx * 3.2, tdy * 3.2));
                    n = normalize(n + half3(earthNormal.x, 0, earthNormal.y) * nearDetail * max(max(scar, woodland), max(soilness, bare)) * .06h);
                }
                // Churned ground and crater walls catch the light instead of reading as smooth bowls.
                n = SE_Relief(wp, n, clod, (scar * .5h + soilness) * .012h * (.2h + nearDetail * .8h));

                half3 color = SE_Shade(albedo, wp, n, 0);
                // fb/treelook: past the tree shadow band (36 from the eye, where the crowns stop casting) the ground under a wood
                // keeps their shade: the crown field read toward the sun by the crown height takes out most of the direct light,
                // the field under the point a little of the sky (CanopyField.cs). Faded in across the band edge.
                UNITY_BRANCH if (_SE_CanopyParams.x > .5 && camDist > 30.0)
                {
                    float3 sunDir = _MainLightPosition.xyz;
                    float2 toSun = sunDir.xz / max(sunDir.y, .30) * _SE_CanopyParams.z;
                    half crown = SAMPLE_TEXTURE2D_LOD(_SE_CanopyTex, sampler_SE_GroundTex, SE_MapUV(wp + float3(toSun.x, 0, toSun.y)), 0).r;
                    half under = SAMPLE_TEXTURE2D_LOD(_SE_CanopyTex, sampler_SE_GroundTex, SE_MapUV(wp), 0).r;
                    half band = smoothstep(32.0h, 40.0h, (half)camDist) * (1.0h - apron);
                    half3 sky = albedo * SE_Ambient(n);
                    color -= max(color - sky, 0) * crown * (half)_SE_CanopyParams.y * band;
                    color *= 1.0h - under * (half)_SE_CanopyParams.w * band;
                }
                half3 viewDir = normalize(GetWorldSpaceViewDir(wp));
                Light sun = GetMainLight();
                half sheen = pow(saturate(dot(n, normalize(sun.direction + viewDir))), 24.0h) * wet * .015h;   // R28: damp, not glossy
                color += sun.color * sheen;
                color += SE_WetSheen(sw, n, wp);
                color += sun.color * pow(saturate(dot(n, normalize(sun.direction + viewDir))), 70.0h) * shoreWet * .07h * _SE_Glare;   // the wet sand catches the sun   // puddles mirror the sky and glint (SEWeatherSurface.hlsl)
                // fb/firelook (2026-12-30): at night the glows stay deep orange-red (the night grade turned them and the moonlit
                // ground under them salmon pink): a deeper ramp, the cool ground under them taken down, their saturation held as
                // FireStrip.shader holds the flames'
                half nightG = (half)saturate(_SE_TimeOfDay.y);
                half glowK = saturate((emberGlow + frontGlow) * 4.0h) * nightG;
                color *= 1.0h - glowK * .5h;
                half3 glowLo = lerp(half3(1.0h, .22h, .03h), half3(1.0h, .14h, .015h), nightG);
                color += glowLo * emberGlow * 1.8h;   // R1: the embers of a burning or smouldering hex
                color += lerp(glowLo, lerp(half3(1.0h, .5h, .13h), half3(1.0h, .32h, .05h), nightG), saturate(frontGlow * 2.0h - .5h)) * frontGlow * 1.3h;   // fb/firelook: the front line
                half lumG = dot(color, half3(.3h, .55h, .15h));
                color = max(lerp(lumG.xxx, color, 1.0h + .35h * glowK), 0);
                // fb/firelook checkpoint 2b: a debug overlay of the hex grid (_SE_DebugHexGrid, set from a script), to show the fire
                // front does not follow the hexes' edges
                UNITY_BRANCH if (_SE_DebugHexGrid > .5)
                {
                    float2 mp = float2(wp.x, -wp.z);
                    float cq = .57735027 * mp.x - mp.y / 3.0, cr = mp.y * (2.0 / 3.0), cs = -cq - cr;
                    float rq = round(cq), rr = round(cr), rs = round(cs);
                    float dq = abs(rq - cq), dr = abs(rr - cr), ds = abs(rs - cs);
                    if (dq > dr && dq > ds) rq = -rr - rs; else if (dr > ds) rr = -rq - rs;
                    float2 cen = float2(1.7320508 * (rq + rr * .5), 1.5 * rr);
                    float2 o = mp - cen;
                    float hn = max(abs(o.x), max(abs(o.x * .5 - o.y * .8660254), abs(o.x * .5 + o.y * .8660254)));
                    float lw = max(fwidth(hn) * 1.5, .006);
                    color = lerp(color, half3(.1h, .95h, 1.0h), (half)smoothstep(.866 - lw, .866, hn) * .85h);
                    if (_SE_DebugHexGrid > 1.5) color = half3(dbgBurn.x, dbgBurn.y, dbgBurn.z * .5h) * .6h + (half)smoothstep(.866 - lw, .866, hn) * .3h;   // 2: red the hexes' burn, green the field's, blue its cover
                }
                // cloud shadows: applied to the sun inside SE_Shade (weather fix 2026-12-13), so decals, units and buildings share them

                // Territory: a soft glowing line in the owner's team colour with a faint inward wash.
                // Thin and quiet up close, wider and clearer at strategic zoom. The distance field runs along
                // the hex sides (TerritoryField), so it is sampled unwarped: the outline stays a clean hexagon.
                if (territoryOn)
                {
                    half4 tt = SAMPLE_TEXTURE2D_LOD(_SE_TerritoryTex, sampler_SE_TerritoryTex, SE_MapUV(wp), 0);
                    if (tt.a > .004h && _SE_FirstPerson < .5)
                    {
                        float d = (tt.a - .5) * 2.0 * _SE_TerritoryParams.y;
                        float width = clamp(camDist * .0045, .045, .40);
                        half edge = 1.0h - smoothstep(0.0h, (half)width, (half)abs(d));
                        half inner = d > 0 ? (half)exp(-d / (width * 7.0)) : 0.0h;
                        half zoom = lerp(.30h, 1.0h, smoothstep(6.0h, 32.0h, (half)camDist));
                        half pulse = .88h + .12h * (half)sin(_Time.y * 1.3 - d * 2.0);
                        half3 team = SRGBToLinear(tt.rgb);
                        color = lerp(color, team * .55h, edge * .30h * zoom);
                        color += team * (edge * .32h * pulse + inner * .07h) * zoom;
                    }
                    // the ring of influence edge, drawn with the same glowing border line (no inward wash)
                    if (_SE_InfluenceParams.x > .001)
                    {
                        half inf = SAMPLE_TEXTURE2D_LOD(_SE_InfluenceTex, sampler_SE_TerritoryTex, SE_MapUV(wp), 0).r;
                        if (inf > .004h && inf < .996h)
                        {
                            float d = (inf - .5) * 2.0 * _SE_InfluenceParams.y;
                            float width = clamp(camDist * .0045, .045, .40);
                            half edge = 1.0h - smoothstep(0.0h, (half)width, (half)abs(d));
                            half zoom = lerp(.30h, 1.0h, smoothstep(6.0h, 32.0h, (half)camDist));
                            half pulse = .88h + .12h * (half)sin(_Time.y * 1.3 - d * 2.0);
                            half3 team = SRGBToLinear((half3)_SE_InfluenceColor.rgb);
                            half k = (half)saturate(_SE_InfluenceParams.x);
                            color = lerp(color, team * .55h, edge * .30h * zoom * k);
                            color += team * (edge * .32h * pulse) * zoom * k;
                        }
                    }
                }

                if (any(isnan(color)) || any(isinf(color))) color = albedo * .35h;
                color = clamp(color, 0, 4);
                return half4(SE_ApplyFog(color, wp, i.fogCoord), 1);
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
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; };
            float4 vert(Attributes v) : SV_POSITION
            {
                return SE_ShadowPositionCS(TransformObjectToWorld(v.positionOS), TransformObjectToWorldNormal(v.normalOS));
            }
            half4 frag() : SV_Target { return 0; }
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
            float4 vert(Attributes v) : SV_POSITION { return TransformObjectToHClip(v.positionOS); }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
