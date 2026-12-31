// Foliage lane (2026-12-22): trees, shrubs, grass and rocks, procedurally instanced like SE/InstancedLit (the same
// instance buffer, GPU-cull visible list and image offset), but with its own shading so the vegetation can be tuned without
// touching units, buildings or the terrain:
//   - leaf cards: alpha-to-coverage on a SHARPENED alpha ((a - cutoff) / fwidth(a)), so edges are one smooth pixel wide at
//     every distance. The old raw alpha-to-coverage over the .35 clip dithered every soft leaf edge and every blurred mip
//     into a 4-sample screen-door pattern: the "grainy up close" speckle on canopies (a foliage grain source, fixed here).
//     The atlas mips keep their coverage (TextureImporter: mipMapsPreserveCoverage, cutoff .35, Editor/FoliageImport.cs);
//   - crowns light as one leafy mass (card normals from the Blender crown volume), with wrapped diffuse, a soft sun
//     transmission through the leaves, and the crown's own sun shadow sampled a little toward the sun, so a crown does not
//     shadow itself into salt-and-pepper (its inner shade is baked into the vertex colour instead);
//   - colour: instance tint (species, season, biome, stand drift) x baked crown occlusion x painted leaf detail, plus a
//     slow per-tree and per-branch hue and value drift; the trunk darkens into the ground (contact occlusion);
//   - wind: the shared globals (_SE_Wind: direction, strength, gust) bend the tree as before, and leaf cards flutter;
//   - rocks (_Rock = 1): the terrain's own rock photo (TerrainAtlas quadrant 2, as Terrain.shader's slope rock), triplanar
//     in world space at the terrain's scale and at a finer detail scale, weathered paler on top and dusty at the foot.
// Burning woods char and glow exactly as in InstancedLit (_SE_FireTex read once per tree at its root).
// foliage2 (2026-12-23, tools/blender/build_foliage2.py; off with -perf-off foliage2):
//   - _Foliage2 = 1 (trees and shrubs on FoliageAtlas2): bark is the painted bark strip (furrowed, or birch for pale bark)
//     with its relief; leaves vary clump by clump in value (and in hue on turned autumn crowns, gold to russet); the sun
//     through the leaves is warmer and stronger at the crown's thin edges, a soft sky rim lifts the clump outlines, and a
//     faint waxy sheen catches on the lit side;
//   - _Grass = 1 (grass patches on GrassAtlas, SE_Grass*): each card picks its atlas cell per instance (lush, dry, forest
//     floor or wildflower row; the instance alpha is its class and flower chance), the terrain's own worn-patch, tussock
//     and dry fields (the _GroundNoise / _GroundDetail reads of Terrain.shader, at the root) thin, raise and dry it, so the
//     grass follows the ground photo; tufts shrink to nothing with eye distance (calm at the battle zoom), bow in the
//     wind with their tips, and are tinted by the ground colour under them (flowers keep their own).
// foliage round 2 (2026-12-23, user: "the grass can definitely be much more lush and the trees can definitely look much better"):
//   - canopy depth: the F2 models carry ambient occlusion in vertex alpha (deep in the crown, under the clumps, at a bush's
//     foot); it takes most of the sky light and part of the sun there, cooled toward blue, so a crown has a lit shell and a
//     shaded heart instead of one flat green; a firmer terminator on the crown's own normals models the masses;
//   - colour: wider per-tree value and hue (yellow-green to blue-green, a few olive trees), per-clump value, paler
//     yellow-green new growth on the sunlit tops, translucency strongest at the thin outer shell;
//   - shrubs: the instance alpha picks a variant (white or yellow or pink blossom, red-leaved), blossom flecks on the outer shell;
//   - wind: each clump of a tree or shrub sways on its own phase and period on top of the tree's bend and the leaf flutter.
Shader "SE/Foliage"
{
    Properties
    {
        _Wind ("Wind (1 trees and shrubs, 2 grass)", Float) = 1
        _Cull ("Cull", Float) = 0
        _LeavesTex ("Leaf atlas (alpha cutout)", 2D) = "white" {}
        _Cutoff ("Alpha cutoff (matches the importer's coverage reference)", Float) = 0.35
        _LeafMean ("Mean linear leaf detail of the atlas (build_trees.py prints it)", Float) = 0.25
        _Rock ("Rock (triplanar terrain rock, no cutout)", Float) = 0
        _RockTex ("Rock photo (TerrainAtlas)", 2D) = "grey" {}
        _Foliage2 ("Foliage 2 (FoliageAtlas2: bark strips, clump colour, crown light)", Float) = 0
        _Grass ("Grass patches (GrassAtlas cells, ground fields, distance shrink)", Float) = 0
        _GroundNoise ("Ground noise (as Terrain)", 2D) = "gray" {}
        _GroundDetail ("Ground detail (as Terrain)", 2D) = "gray" {}
        _Broadleaf ("Broadleaf 3 (edge-on card fade, soft crown terminator; fb/broadleaf)", Float) = 0
        // fb/treepass (FoliageSprays.cs): the leaf sprays of the F4 trees and bushes
        _TreePass ("Leaf sprays (FoliageAtlas3 top left: small leaves with their own normals)", Float) = 0
        _LeafNTex ("Leaf spray normal xy, thinness (FoliageLeafN)", 2D) = "bump" {}
        _TPLeaf ("Sprays: crown normal, leaf normal, leaf detail, edge-on erosion", Vector) = (1, .85, .85, .72)
        _TPLight ("Sprays: wrap, sun left in the heart, shadow lift (tree heights), scatter", Vector) = (.30, .22, .14, .045)
        _TPAmbLow ("Sprays: sky light in the heart, w tone far away", Vector) = (.62, .66, .52, .70)
        _TPAmbHigh ("Sprays: sky light on the shell, w tone close by", Vector) = (1.05, 1.08, .96, .88)
        _TPThru ("Sprays: colour of light through a leaf, w toward a low sun", Vector) = (1.10, 1.06, .42, .45)
        _TPMisc ("Sprays: light from behind, ground bounce, rim, sheen", Vector) = (.40, .26, .25, .02)
    }
    SubShader
    {
        Tags { "RenderType" = "TransparentCutout" "RenderPipeline" = "UniversalPipeline" "Queue" = "AlphaTest" }
        Cull [_Cull]

        HLSLINCLUDE
        #include "SECommon.hlsl"
        #include "SESurfaces.hlsl"
        struct SEInstance
        {
            float4 row0;
            float4 row1;
            float4 row2;
            float4 color;
        };
        StructuredBuffer<SEInstance> _Instances;
        StructuredBuffer<uint> _SE_Visible;
        float4 _SE_VisibleParams;
        // fb/treelook: a visible-list entry carries the LOD crossfade in its high byte (SECull.compute Append)
        uint SE_InstanceIndex(uint id) { return _SE_VisibleParams.x > .5 ? (_SE_Visible[(uint)_SE_VisibleParams.y + id] & 0x00FFFFFFu) : id; }
        float4 _SE_ImageOffset;
        #include "SETreeLook.hlsl"
        float _Wind, _Cutoff, _LeafMean, _Rock, _Foliage2, _Grass;
        float _SE_FirstPerson;   // bodycam2: 1 while the body cam is open (GameBootstrap.BodyCamControl)
        // ---------------------------------------------------------------- fb/broadleaf (2026-12-29)
        // The F3 broadleaf crowns (oak, broadleaf, poplar, birch, bushes: build_foliage2.py branch_tree / bush3) light from the
        // whole crown's envelope and carry ray-cast crown occlusion; two shader terms go with them (_Broadleaf = 1, off with
        // -perf-off broadleaf), on broadleaf leaf cards only (the atlas's left half: the spruce fronds on the right are untouched):
        //   - a leaf card seen nearly edge-on dissolves (by its TRUE plane, from the screen derivatives of the position, not its
        //     crown lighting normal), so no flat card ever shows as a streak; a static dither, the same in the depth pass;
        //   - a softer terminator on the crown normals (the occlusion now models the depth, so the wrap can open up).
        float _Broadleaf;
        bool SE_BroadleafCard(float2 uv) { return _Broadleaf > .5 && uv.x < .5; }
        // call in uniform control flow: the card's true plane normal (world), from the derivatives of its position
        float3 SE_CardPlane(float3 positionWS) { return cross(ddy(positionWS), ddx(positionWS)); }
        void SE_EdgeOnClip(float3 cardPlane, float3 positionWS, float2 pixel)
        {
            float l2 = dot(cardPlane, cardPlane);
            if (l2 < 1e-20) return;
            float facing = abs(dot(cardPlane * rsqrt(l2), normalize(_WorldSpaceCameraPos - positionWS)));
            float keep = smoothstep(.07, .27, facing);
            float2 p = floor(pixel);
            clip(keep - frac(52.9829189 * frac(dot(p, float2(.06711056, .00583715)))) * .999 - .0005);
        }
        // ---------------------------------------------------------------- end fb/broadleaf
        // ---------------------------------------------------------------- fb/treepass (2026-12-30)
        // The F4 trees and bushes (tools/blender/build_trees4.py): a card is a branchlet of a few hundred small leaves
        // (leaf_sprays.py), its cell in the top left quarter of FoliageAtlas3. What goes with it (_TreePass = 1, off with
        // -perf-off treepass; the pines, ferns, bark and F3 cards are untouched):
        //   - every leaf has its own tilt (FoliageLeafN), laid on the crown's normal along the card's uv axes;
        //   - the shade is one term, the crown occlusion in the vertex alpha; leaves in the shade are lit by the sky, by the sun
        //     the ground throws back and by the sun scattered through the crown, so a shaded side is green, not black;
        //   - a card seen edge-on loses its leaves one after another (every leaf has its own alpha, .6-1, and the cutoff rises)
        //     instead of dissolving into dots.
        float _TreePass;
        float4 _TPLeaf, _TPLight, _TPAmbLow, _TPAmbHigh, _TPThru, _TPMisc;
        TEXTURE2D(_LeafNTex); SAMPLER(sampler_LeafNTex);
        #define SE_SPRAY_MEAN .196h   // the mean linear leaf colour of the spray cells (build_trees4.py prints it)
        bool SE_SprayCard(float2 uv) { return _TreePass > .5 && uv.x < .5 && uv.y > .5; }
        // how much the cutoff rises on a card seen edge-on (cardPlane: SE_CardPlane)
        half SE_SprayEdge(float3 cardPlane, float3 positionWS)
        {
            float l2 = dot(cardPlane, cardPlane);
            if (l2 < 1e-20) return 0;
            half facing = (half)abs(dot(cardPlane * rsqrt(l2), normalize(_WorldSpaceCameraPos - positionWS)));
            return (half)_TPLeaf.w * (1.0h - smoothstep(.10h, .46h, facing));
        }
        bool SE_SpraySet(float set) { return set < .5 || set > 1.5; }   // the impostor sets baked from F4 models (TreeImpostors: every one but the fir)
        // a bare tree's or bush's cards show the winter twigs of their branchlet (build_trees4.py TWIGS: cell 0, the birch's cell 1)
        float2 SE_TwigUV(float2 uv) { return float2(uv.x > .25 && uv.y < .75 ? .15625 : 0.0, .34375) + frac(uv * 4.0) * .15625; }
        half3 SE_TwigColor(float2 twigUV) { return twigUV.x > .15625 ? half3(.39h, .345h, .335h) : half3(.435h, .405h, .37h); }   // sRGB
        // woods lie darker than the meadow they stand in, the more so from afar, where the gaps between the leaves are no longer drawn
        half SE_SprayTone(float3 positionWS, half ao)
        {
            half far = (half)smoothstep(1.5, 9.0, distance(_WorldSpaceCameraPos, positionWS));
            return lerp((half)_TPAmbHigh.w, (half)_TPAmbLow.w, far) * lerp(lerp(.80h, .40h, far), 1.0h, ao);
        }
        half SE_SprayDiffuse(half nl, half ao) { return saturate((nl + (half)_TPLight.x) / (1.0h + (half)_TPLight.x)) * lerp((half)_TPLight.y, 1.0h, ao); }
        // sky light on a leaf, and the sunlit ground's light on the undersides (nc: the crown's own normal)
        half3 SE_SprayAmbient(half3 ambient, half3 nc, half ao, half3 sunColor, half sunY)
        {
            half under = saturate(.4h - nc.y * .6h) * (half)_TPMisc.y;
            return ambient * lerp((half3)_TPAmbLow.rgb, (half3)_TPAmbHigh.rgb, ao) + half3(.16h, .20h, .045h) * sunColor * (saturate(sunY) * under);
        }
        // the sun through the leaves (from behind, toward a low sun, and scattered inside the crown), the sky rim, a faint sheen
        half3 SE_SprayGlow(half3 albedo, half3 n, half3 nc, half3 viewDir, half3 ambient, half3 sunColor, half3 sunDir, half ao, half thin, half lit)
        {
            half back = saturate(-dot(nc, sunDir)), low = saturate(-dot(viewDir, sunDir));
            half through = (back * (half)_TPMisc.x + low * low * low * (half)_TPThru.w) * lerp(.35h, 1.0h, thin) * lerp(.5h, 1.0h, ao) * lerp(.45h, 1.0h, lit);
            half scatter = (half)_TPLight.w * lerp(.45h, 1.0h, ao) * lerp(.6h, 1.0h, lit);
            half3 c = albedo * (half3)_TPThru.rgb * sunColor * (through + scatter);
            half rim = 1.0h - saturate(dot(n, viewDir));
            c += albedo * ambient * (rim * rim * rim * (half)_TPMisc.z);
            half nh = saturate(dot(n, normalize(sunDir + viewDir)));
            return c + sunColor * (pow(nh, 20.0h) * (half)_TPMisc.w * lit * saturate(dot(n, sunDir) * 2.0h));
        }
        // ---------------------------------------------------------------- end fb/treepass
        TEXTURE2D(_GroundNoise); SAMPLER(sampler_GroundNoise);
        TEXTURE2D(_GroundDetail); SAMPLER(sampler_GroundDetail);
        TEXTURE2D(_LeavesTex); SAMPLER(sampler_LeavesTex);
        TEXTURE2D(_RockTex); SAMPLER(sampler_RockTex);
        float4 _RockTex_TexelSize;

        // ---------------------------------------------------------------- fb/treepass: snow on crowns and bushes
        // A plant carries snow where the ground round it does: its place's lying-snow weight comes in the instance alpha (whole
        // steps of 1/16 above the shrub variant, or below the bare trees' -1; ChunkMeshJob.WithSnow) and is held against the same
        // macro field as Terrain.shader's lying snow. 0..1 at the root.
        half SE_PlantSnow(float3 rootWS, float a)
        {
            float w = (a < -.5 ? floor(-a - .999) : floor(a + .001)) / 16.0;
            if (_TreePass < .5 || w < .03 || w > 1.5) return 0;
            float inv = _SE_FogParams.x, f = inv > 1e-5 ? max(1.0, round(.0105 / inv)) * inv : .0105;
            float4 m = SAMPLE_TEXTURE2D_LOD(_GroundNoise, sampler_GroundNoise, rootWS.xz * f + float2(.13, .71), 0);
            float field = m.r * .55 + m.b * .30, thresh = lerp(.80, .26, w);
            return (half)(smoothstep(thresh - .09, thresh + .05, field) * smoothstep(0, .25, w));
        }
        half SE_PlantVariant(half a) { return a < 0 ? a : frac(a + .001h); }
        // the cover itself: soft and white on what faces the sky, broken along its edge, thin in the crown's hollows
        half3 SE_SnowOn(half3 albedo, half up, half ao, half paint, half amount, float3 positionWS)
        {
            float3 q = positionWS * 23.0;
            half lump = (half)(sin(q.x + sin(q.z * 1.3) * 1.7) * sin(q.z * .9 + q.y * 1.4) * .5 + .5);
            half k = smoothstep(.36h, .80h, up * .85h + (ao - .5h) * .40h + (lump - .5h) * .16h + (paint - .6h) * .16h) * amount;
            return lerp(albedo, lerp(half3(.60h, .66h, .75h), half3(.82h, .85h, .89h), saturate(up * .6h + lump * .5h)), k * .92h);
        }
        // ---------------------------------------------------------------- end fb/treepass

        float SE_NHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }

        // ---------------------------------------------------------------- fb/firelook (2026-12-29) crown burn: begin
        // Kept apart from the rest of the foliage look (lane treelook edits this shader too): two functions and three hook
        // lines in frag marked fb/firelook. _SE_BurnFront.z (SECommon) switches it (-perf-off crownburn).
        // A burning tree's crown burns away from the bottom up in ragged holes (a world-space noise against the char's
        // progress), the leaves at each hole's edge glowing as a thin rim while the hex blazes and left as black, curled edges
        // once it is out; its trunk and boughs char black with ember speckles that breathe while it burns.
        float SE_FireLookNoise(float3 p)
        {
            float3 i = floor(p), f = frac(p);
            f = f * f * (3 - 2 * f);
            float2 o = float2(i.z * 17.13, i.z * 3.71);
            float a = lerp(lerp(SE_NHash(i.xy + o), SE_NHash(i.xy + o + float2(1, 0)), f.x), lerp(SE_NHash(i.xy + o + float2(0, 1)), SE_NHash(i.xy + o + float2(1, 1)), f.x), f.y);
            o += float2(17.13, 3.71);
            float b = lerp(lerp(SE_NHash(i.xy + o), SE_NHash(i.xy + o + float2(1, 0)), f.x), lerp(SE_NHash(i.xy + o + float2(0, 1)), SE_NHash(i.xy + o + float2(1, 1)), f.x), f.y);
            return lerp(a, b, f.z);
        }
        // the leaf's burn: > 0 burnt away (clip it), rim 0..1 on the burning edge. charA: the hex's char 0..1 (GroundField a),
        // h: the leaf's height in the crown 0..1
        half SE_CrownBurn(float3 wp, half h, half charA, out half rim)
        {
            rim = 0;
            if (_SE_BurnFront.z < .5 || charA <= .02h) return -1;
            half n = (half)(SE_FireLookNoise(wp * 38.0) * .65 + SE_FireLookNoise(wp * 97.0 + 5.3) * .35);
            half field = n * .7h + saturate(h) * .3h;   // the lower crown goes first
            // fb/firelook step 4: the crown keeps its leaves while its flame burns (EffectsRenderer.FrontBodies: char 0-.65);
            // they fall away only as the flame dies, and a burnt-out crown keeps a ragged black third (no bare poles)
            half progress = saturate((charA - .66h) * 3.0h) * .74h;
            half d = progress - field;
            rim = 1.0h - smoothstep(0.0h, .045h, -d);
            return d;
        }
        // a charring trunk or bough: black char with ember speckles (blaze: the hex burning now)
        half SE_TrunkEmbers(float3 wp, half charA, half blaze, inout half3 albedo)
        {
            if (_SE_BurnFront.z < .5 || charA <= .02h) return 0;
            // charcoal keeping the bark's detail (a flat black read as a cut-out)
            albedo = lerp(albedo, albedo * .3h + half3(.022h, .019h, .017h), saturate(charA * 1.4h - .2h) * .9h);
            half sp = (half)SE_FireLookNoise(wp * float3(140.0, 60.0, 140.0));
            half breathe = .5h + .5h * (half)sin(_Time.y * 2.3 + sp * 31.0);
            return blaze * saturate(charA * 2.0h) * smoothstep(.72h, .86h, sp) * (.35h + .65h * breathe);
        }
        // ---------------------------------------------------------------- fb/firelook crown burn: end
        // bodycam2: with the body cam open, a tree's or shrub's leaves and twigs within a few metres of the lens dither away
        // (a bush beside the man filled the whole frame); its shadow stays. Rocks are left alone
        // bodycam4: interleaved gradient noise, re-seeded every frame (Jimenez 2014): a fine, even dither with no visible
        // cells; frame to frame it shimmers instead of standing as a screen door, so a fading leaf or wall reads as a soft fade
        float SE_LensNoise(float2 pixel)
        {
            float2 p = floor(pixel) + 5.588238 * fmod(floor(_Time.y * 60), 64);
            return frac(52.9829189 * frac(dot(p, float2(.06711056, .00583715))));
        }
        void SE_LensClip(float3 positionWS, float4 positionCS)
        {
            if (_SE_FirstPerson < .5 || _Rock > .5) return;
            // bodycam4: only leaves right at the lens (gone within ~.5 m, whole past ~1.6 m; bodycam3 faded whole canopies to 3.25 m)
            float k = smoothstep(0, 1, saturate((distance(positionWS, _WorldSpaceCameraPos) - .02) / .042));
            clip(k - SE_LensNoise(positionCS.xy) * .999 - .0005);
        }

        // ---------------------------------------------------------------- fb/forestdrive pushers (2026-12-29)
        // Heavy hulls driving through a wood shove the trees, shrubs and grass beside them aside; they spring back as the hull
        // drives on (GameBootstrap.ForestDrive.cs uploads up to 16 a frame; strength eases out when one leaves). Kept in this
        // block only: SE_PushOffset is the whole API (a merge with treelook's pusher input replaces these three declarations).
        float4 _SE_Pushers[16];   // xy: Unity-space xz of a hull, z: reach (world units), w: strength 0..1
        float _SE_PusherCount;
        // which way, and how hard (0..~1), the plant rooted at rootXZ (base image, Unity space) is pushed
        float2 SE_PushOffset(float2 rootXZ)
        {
            float2 o = 0;
            int n = (int)min(_SE_PusherCount, 16.0);
            for (int k = 0; k < n; k++)
            {
                float4 q = _SE_Pushers[k];
                float2 d = rootXZ - q.xy;
                float r = length(d), f = saturate(1.0 - r / max(q.z, 1e-3));
                o += d / max(r, 1e-3) * (f * f * q.w);
            }
            return o;
        }
        // ---------------------------------------------------------------- end fb/forestdrive pushers
        // ---------------------------------------------------------------- fb/treepass: burnt out, going over, pressed flat
        // a plant's char 0..1. What burnt out stays black when the fire's own fields have faded, and what the front never reached inside a
        // burnt-out hex burns over the half minute after it (instance alpha past 50: 1100 + the second it catches, ChunkMeshJob.Burnt)
        // returns x: how much it burns right now (0..~.7, in place of the hex's blaze), y: its char (EffectsRenderer.TreeFires.PlantFire is the
        // same sum on the CPU, for the crown flames and the captures' count)
        half SE_BurnHot(float age, half blaze) { return (half)smoothstep(.4, 2.2, age) * max(1.0h - (half)smoothstep(34, 44, age), saturate(blaze * 3.0h) * .6h) * .7h; }
        half2 SE_PlantFire(float3 rootWS, half2 hex, float a)
        {
            if (_TreePass < .5) return half2(hex.x, SE_FieldChar(rootWS, hex.y));
            float4 ff = SE_FireField(rootWS);
            float w = ff.w * (1 - smoothstep(150, 220, ff.y)), age = ff.x < 0 ? ff.y : -1;
            half2 o = lerp(half2(smoothstep(.15h, .30h, hex.x) * .7h, hex.y), half2(SE_BurnHot(age, hex.x), smoothstep(0, 35, age)), (half)w);
            if (abs(a) < 50) return o;
            float late = _Time.y - (floor(abs(a)) - 1100);
            half c = (half)smoothstep(0, 34, late);
            return c > o.y ? half2(SE_BurnHot(late, hex.x), c) : o;
        }
        // The fire's own line, climbing through a plant from its foot to its top as it chars (user: "it doesn't look like the trees are catching on
        // fire, they just become dead"): green ahead of it, scorched brown just before it, a glowing edge where it eats, black behind it. So no
        // leaf is black before the fire has gone over it. p: a place held to the plant, h: its height in the plant 0..1, ch: the plant's char.
        // Returns this place's own char; glow.x: the edge's strength, glow.y: 1 at its hottest
        half SE_BurnLine(float3 p, half h, half ch, half hot, out half2 glow)
        {
            half n1 = (half)SE_FireLookNoise(p * 14.0), n2 = (half)SE_FireLookNoise(p * 47.0 + 9.1);
            half d = 1.5h * sqrt(ch) - .12h - saturate(h) * .68h - (n1 * .62h + n2 * .38h) * .42h;
            glow.y = 1.0h - smoothstep(.0h, .06h, abs(d - .01h));
            glow.x = saturate(hot * 1.43h) * smoothstep(-.06h, -.005h, d) * (1.0h - smoothstep(.01h, .15h, d)) * (.5h + .8h * n2);
            half lc = d < 0 ? .3h * saturate(1.0h + d * 3.3h) * saturate(ch * 25.0h) : .3h + d * 2.2h;
            return max(saturate(lc), smoothstep(.8h, 1.0h, ch));
        }
        // the lit leaf under the glow goes dark (sunlight on it washed the edge out to a pale yellow by day), and the orange is held against the
        // night grade, which greys it to cream (as FireStrip.shader does for the flames)
        float4 _SE_TimeOfDay;
        half3 SE_BurnGlow(half3 lit, half2 glow, half k)
        {
            half3 c = lerp(half3(.85h, .12h, .012h), half3(1.15h, .40h, .055h), glow.y);
            half l = dot(c, half3(.3h, .55h, .15h));
            c = max(lerp(l.xxx, c, 1.0h + .25h * (half)saturate(_SE_TimeOfDay.y)), 0);
            return lit * (1.0h - .75h * saturate(glow.x * 1.3h)) + c * (glow.x * k);
        }
        // needles hold on better than leaves: a burnt fir keeps a ragged third (its cards lie right of the leaf cells in the atlas)
        half SE_BurnChar(float2 uv, half ch) { return _TreePass > .5 && uv.x > .5 ? min(ch, .92h) : ch; }
        // charred bark: charcoal grey with the bark's own light and shade, ash on what faces up; never a black cut-out
        half3 SE_CharBark(half detail, half up) { return half3(.046h, .042h, .039h) * clamp(detail, .5h, 1.7h) + saturate(up) * half3(.030h, .030h, .029h); }
        // the same for the depth and shadow passes: read only while something burns or this one burnt out
        float SE_DepthChar(float3 rootWS, float a)
        {
            if (_TreePass < .5 || _Rock > .5 || _Wind > 1.5) return 0;
            if (abs(a) < 50 && _SE_FrontRect.w <= 0) return 0;
            return SE_PlantFire(rootWS, half2(0, (half)SE_FireOwn(rootWS).a), a).y;
        }
        // a bush right under a hull (0..1): pressed flat by the time the hull's middle is over it, when CrushShrubs flattens it for good
        float SE_PushPress(float2 rootXZ)
        {
            float o = 0;
            int n = (int)min(_SE_PusherCount, 16.0);
            for (int k = 0; k < n; k++)
            {
                float4 q = _SE_Pushers[k];
                float hull = q.z - .38;
                o = max(o, q.w * (1.0 - smoothstep(hull * .95 + .02, hull + .28, length(rootXZ - q.xy))));
            }
            return o;
        }
        // ---------------------------------------------------------------- end fb/treepass

        // The instance transform and the wind (InstancedLit's bend, unchanged, so grass, shrubs and trees still bow
        // together in a gust front), plus a leaf flutter on the cards of trees and shrubs.
        void SE_NatureTransform(uint id, float3 positionOS, float3 normalOS, bool leaf, out float3 positionWS, out float3 normalWS,
            out float4 color, out float3 rootWS, out float3 scale)
        {
            SEInstance inst = _Instances[SE_InstanceIndex(id)];
            float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
            positionOS = SE_TreeShape(inst, positionOS, leaf, _Wind > .5 && _Wind < 1.5 && _Rock < .5 && _Foliage2 > .5);   // fb/treelook
            rootWS = float3(inst.row0.w + _SE_ImageOffset.x, inst.row1.w, inst.row2.w);
            scale = float3(length(float3(inst.row0.x, inst.row1.x, inst.row2.x)),
                length(float3(inst.row0.y, inst.row1.y, inst.row2.y)), length(float3(inst.row0.z, inst.row1.z, inst.row2.z)));
            positionWS = mul(m, float4(positionOS, 1.0)) + float3(_SE_ImageOffset.x, 0, 0);
            float upright = _TreePass > .5 ? saturate(inst.row1.y / max(scale.y, 1e-4)) : 1.0;   // fb/treepass: a tree that lies no longer sways or leans
            if (_Wind > 0.5 && _Rock < .5)
            {
                float h = max(0.0, positionOS.y);
                float phase = dot(float2(inst.row0.w, inst.row2.w), float2(.74, 1.21));
                float2 wind = _SE_Wind.xy / max(.15, length(_SE_Wind.xy));
                float along = dot(positionWS.xz, wind);
                float front = .5 + .5 * sin(along * .32 - _Time.y * (1.1 + min(_SE_Wind.z, 3) * .45) + sin(dot(positionWS.xz, float2(-wind.y, wind.x)) * .11) * 1.7);
                front *= front;
                float gust = (.5 + .45 * sin(_Time.y * .63 + phase * .37)) * .55 + front * lerp(.35, 1.25, saturate(_SE_Wind.w));
                float sway = sin(_Time.y * 1.8 + phase) * .7 + sin(_Time.y * 3.7 + phase * 1.43) * .3;
                float weight = _Wind > 1.5 ? h * .9 : h * h;
                weight *= upright;   // fb/treepass
                float bend = weight * (.006 + min(_SE_Wind.z, 3) * .012) * (gust + sway * .36);
                positionWS.xz += bend * wind;
                if (leaf && _Wind < 1.5 && _Foliage2 > .5)
                {
                    // foliage round 2: the clump sways on its own (phase and period from its place in the crown), more the further
                    // it reaches from the trunk; along the wind with a little across it and a slight lift
                    float rr = length(positionOS.xz);
                    float3 cl = floor(positionOS * 6.0);
                    float cph = dot(cl, float3(1.7, 3.1, 2.3)) + phase;
                    float bs = sin(_Time.y * (1.5 + frac(cph * .13) * .9) + cph);
                    float bs2 = sin(_Time.y * (2.6 + frac(cph * .29) * .8) + cph * 1.7);
                    float bamp = (.010 + min(_SE_Wind.z, 3) * .009) * rr * scale.y * (.5 + .5 * gust) * upright;
                    positionWS.xz += (wind * (bs * .6 + .3) + float2(-wind.y, wind.x) * bs2 * .35) * bamp;
                    positionWS.y += bs2 * bamp * .25;
                }
                if (leaf && _Wind < 1.5)
                {
                    // leaf flutter: each card corner on its own phase, a few centimetres, stronger in a gust and up the crown
                    float ph = dot(positionOS, float3(37.1, 23.7, 29.3)) + phase;
                    float t = _Time.y * (4.2 + min(_SE_Wind.z, 3) * .9);
                    float amp = (.0012 + min(_SE_Wind.z, 3) * .0011) * (.45 + .55 * gust) * saturate(h * 1.4 + .2) * scale.y * lerp(.35, 1.0, upright);
                    positionWS += float3(sin(t + ph) + wind.x * .6, sin(t * 1.31 + ph * 1.7) * .5, cos(t * .87 + ph * .6) + wind.y * .6) * amp;
                }
                // fb/treelook: blasts and pushing vehicles lean the tree (SETreeLook.hlsl)
                float drop;
                float2 lean = SE_TreeFxLean(rootWS, drop);
                positionWS.xz += lean * weight * scale.y * .9;
                positionWS.y -= drop * weight * scale.y * .3;
            }
            if (_Rock < .5 && _SE_PusherCount > .5)
            {
                // fb/forestdrive: leaned away from a hull pushing past (up to about 30 degrees at the crown), shortened to keep its length
                float2 po = SE_PushOffset(rootWS.xz - float2(_SE_ImageOffset.x, 0));
                float hh = saturate(positionOS.y), lean = hh * hh * .55 * scale.y * upright;
                float press = 0;   // fb/treepass: a bush goes down under the hull
                UNITY_BRANCH if (_SE_ImpParams.w > .5) { if (scale.y > .4 * scale.x) press = SE_PushPress(rootWS.xz - float2(_SE_ImageOffset.x, 0)); lean *= scale.y > .4 * scale.x ? 1.0 - press : 0.0; }
                positionWS.xz += po * lean;
                positionWS.y -= dot(po, po) * lean * hh * .35;
                positionWS = rootWS + (positionWS - rootWS) * lerp(float3(1, 1, 1), float3(1.2, .2, 1.2), press);
            }
            float3x3 m3 = (float3x3)m;
            float3x3 cof = float3x3(cross(m3[1], m3[2]), cross(m3[2], m3[0]), cross(m3[0], m3[1]));
            float3 transformedNormal = mul(cof, normalOS);
            normalWS = transformedNormal * rsqrt(max(dot(transformedNormal, transformedNormal), 1e-12));
            if (_Wind > 1.5) normalWS = normalize(lerp(normalWS, float3(0, 1, 0), .65));
            color = inst.color;
        }

        // Leaf coverage: the plain cutout for the depth and shadow passes
        half SE_LeafAlpha(float2 uv) { return SAMPLE_TEXTURE2D(_LeavesTex, sampler_LeavesTex, uv).a; }

        // ---------------------------------------------------------------- foliage2 grass (_Grass = 1)
        float SE_GrassHash(float2 p) { return frac(sin(dot(p, float2(41.7, 289.3))) * 23758.5453); }
        float SE_GrassPeriod(float f) { float inv = _SE_FogParams.x; return inv > 1e-5 ? max(1.0, round(f / inv)) * inv : f; }
        struct SEGrass
        {
            float3 positionOS;   // the card corner, shrunk toward its root
            float2 cell;         // atlas cell (column, row) of this card
            float tip;           // 0 at the root, 1 at the tip (wind weight, shading)
            float height;        // the card's height after the shrink (object units)
            half3 tint;          // sRGB ground tint, dried where the ground is dry
            half flower;         // 1: a wildflower card (own colour)
        };

        // The grass card of instance id: which cell it shows, how big it is (the ground fields and the eye distance), its tint.
        SEGrass SE_GrassSetup(uint id, float3 positionOS, float3 normalOS, float4 vcolor, float2 uv, uint surface)
        {
            SEGrass g;
            SEInstance inst = _Instances[SE_InstanceIndex(id)];
            float3 root = float3(inst.row0.w + _SE_ImageOffset.x, inst.row1.w, inst.row2.w);
            float3 baseOS = float3(normalOS.x, 0, normalOS.z);
            float cardH = max(normalOS.y, 1e-4);
            float cardId = floor(uv.x * .5);
            float r0 = vcolor.a;
            float r1 = SE_GrassHash(root.xz * 7.31 + cardId * 1.37 + r0);
            float r2 = SE_GrassHash(root.zx * 3.17 + cardId * .71 + r0 * 3.1);
            float cls = floor(inst.color.a + .001), flowers = frac(inst.color.a + .001) * 2.0;
            // the terrain's fields at the root (Terrain.shader: macro dry, meso clump and patch, cover -> sparse / worn)
            float2 xz = root.xz;
            float4 macA = SAMPLE_TEXTURE2D_LOD(_GroundNoise, sampler_GroundNoise, xz * SE_GrassPeriod(.0105) + float2(.13, .71), 0);
            float dry = smoothstep(.30, .82, macA.r * .62 + macA.b * .38 + (root.y - .9) * .18);
            float4 mesA = SAMPLE_TEXTURE2D_LOD(_GroundDetail, sampler_GroundDetail, xz * SE_GrassPeriod(.30) + float2(.31, .17), 0);
            float4 mesB = SAMPLE_TEXTURE2D_LOD(_GroundDetail, sampler_GroundDetail, float2(-xz.y, xz.x) * SE_GrassPeriod(.21) + float2(.73, .41), 0);
            float wM = smoothstep(.30, .70, macA.b);
            float clump = lerp(mesA.r, mesB.r, wM), patch = lerp(mesA.g, mesB.g, wM);
            float cover = patch + (dry - .5) * .26 + (macA.g - .5) * .10 + (clump - .5) * .12 - .09;   // round 2b: fewer worn patches (Terrain.shader's _Foliage2Ground shift)
            float sparse = smoothstep(.60, .80, cover), worn = smoothstep(.76, .86, cover);
            // which tufts grow: fewer on sparse ground, none on the worn patches, the tussocks fullest
            float keep = r0 > saturate(sparse * .42 + worn * .95 - clump * .30 + .03) ? 1.0 : 0.0;   // round 2b: a fuller carpet (was .55 / .25 / .08)
            bool flowerCard = surface == 15u;
            if (flowerCard) keep = r0 < flowers * (1.0 - sparse) ? 1.0 : 0.0;
            // the row: 3 lush, 2 dry and seeding, 1 wildflowers, 0 forest floor (classes: 0 meadow, 1 dry grassland, 2 woodland)
            float pDry = cls > .5 && cls < 1.5 ? .72 : .14;
            pDry = saturate(pDry + dry * .45 - (cls > 1.5 ? .3 : 0));
            float row = r1 < pDry ? 2.0 : 3.0;
            if (cls > 1.5 && r2 < .42 && cardId < 999.5) row = 0.0;   // round 2b: the lawn cards (ids from 1000) stay grass; a fern or herb leaf lying flat reads as litter
            if (flowerCard) row = 1.0;
            g.cell = float2(floor(frac(r2 * 7.13) * 3.999), row);
            // size: tussocks taller, dry ground lower; shrink to the root with eye distance (gone by the battle zoom's edge)
            float eye = SE_ViewDistance(root);
            float fade = 1.0 - smoothstep(3.3, 6.6, eye);   // shrinks into the terrain's sward (Terrain.shader, foliage round 2) by the tactical zoom's edge (no speckle)
            float k = keep * fade * (.66 + clump * .62) * (1.0 - dry * .18) * lerp(.78, 1.24, r1);   // round 2b: more height variation
            if (row == 0.0) k *= 1.25;   // ferns stand a little taller than the grass
            g.positionOS = baseOS + (positionOS - baseOS) * k;
            g.tip = saturate(positionOS.y / cardH);
            g.height = cardH * k;
            // tint: the ground colour (instance), the terrain's own drift from lush to olive to straw (as Terrain's hue)
            half3 lushT = half3(.88h, 1.04h, .93h), oliveT = half3(1.0h, 1.0h, .84h), dryT = half3(1.14h, 1.05h, .78h);
            half dh = (half)dry;
            half3 hue = dh < .5h ? lerp(lushT, oliveT, dh * 2.0h) : lerp(oliveT, dryT, dh * 2.0h - 1.0h);
            g.tint = (half3)inst.color.rgb * lerp(half3(1, 1, 1), hue, .8h) * lerp(1.0h, (half)lerp(.88, 1.10, clump), .6h);
            // foliage round 2 (lush): a fuller green than the bare ground (the sward's own push, Terrain.shader), drifting tuft to
            // tuft between a deep and a fresh green so the carpet has colour variation, not one tint
            half3 lushMul = lerp(half3(.86h, 1.05h, .76h), half3(1.03h, 1.10h, .83h), (half)r2) * lerp(1.0h, .94h, (half)dry);   // round 2b: greener
            g.tint *= cls > .5 && cls < 1.5 ? lerp(half3(1, 1, 1), lushMul, .35h) : lushMul;   // dry grassland and straw on snow stay pale
            if (row == 0.0) g.tint *= half3(.84h, .86h, .80h);   // round 2b: ferns and herbs a deeper, quieter green than the grass (no lime leaves)
            g.flower = flowerCard ? 1.0h : 0.0h;
            return g;
        }

        // the grass card's corner in the world, its tip bowed by the wind (the shared gust front, InstancedLit's phase)
        float3 SE_GrassWorld(uint id, SEGrass g, out float3 rootWS)
        {
            SEInstance inst = _Instances[SE_InstanceIndex(id)];
            float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
            rootWS = float3(inst.row0.w + _SE_ImageOffset.x, inst.row1.w, inst.row2.w);
            float3 p = mul(m, float4(g.positionOS, 1.0)) + float3(_SE_ImageOffset.x, 0, 0);
            float phase = dot(rootWS.xz, float2(.74, 1.21));
            float2 wind = _SE_Wind.xy / max(.15, length(_SE_Wind.xy));
            float along = dot(p.xz, wind);
            float front = .5 + .5 * sin(along * .9 - _Time.y * (1.3 + min(_SE_Wind.z, 3) * .5) + sin(dot(p.xz, float2(-wind.y, wind.x)) * .3) * 1.7);
            front *= front;
            float gust = (.5 + .45 * sin(_Time.y * .63 + phase * .37)) * .45 + front * lerp(.5, 1.3, saturate(_SE_Wind.w));
            float sway = sin(_Time.y * 2.3 + phase * 3.1) * .6 + sin(_Time.y * 4.1 + phase * 5.3) * .25;
            float bend = g.tip * g.tip * g.height * (.10 + min(_SE_Wind.z, 3) * .14) * (gust + sway * .45);
            p.xz += bend * wind;
            p.y -= bend * bend / max(g.height, 1e-4) * .5;
            if (_SE_PusherCount > .5)
            {
                // fb/forestdrive: flattened under and beside a hull, standing up again behind it
                float2 po = SE_PushOffset(rootWS.xz - float2(_SE_ImageOffset.x, 0));
                float k = g.tip * g.height;
                p.xz += po * k * .9;
                p.y -= min(dot(po, po), 1.0) * k * .7;
            }
            return p;
        }

        float2 SE_GrassUV(float2 uv, float2 cell) { float2 local = float2(uv.x - floor(uv.x * .5) * 2.0, uv.y); return (cell + clamp(local, .004, .996)) * .25; }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            AlphaToMask On
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fog

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; float2 uv : TEXCOORD0; float2 surface : TEXCOORD1; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;          // rgb sRGB albedo (tint x vertex colour), a = ground contact (0 at the foot)
                float fogCoord : TEXCOORD3;
                float3 objectPos : TEXCOORD4;     // object space x instance scale (bark detail)
                nointerpolation uint surface : TEXCOORD5;
                float2 uv : TEXCOORD6;
                nointerpolation half4 fireI : TEXCOORD7;
                nointerpolation half4 vary : TEXCOORD8;   // per tree: x value drift, y hue drift, z crown height (world), w unused
                float3 rootWS : TEXCOORD9;
                nointerpolation float4 grassCell : TEXCOORD10;   // foliage2 grass: xy atlas cell, z flower
                float2 grassTip : TEXCOORD11;                     // x: 0 at the root, 1 at the tip
                float4 impUV : TEXCOORD12;                        // fb/treelook impostor: frames B and C (A is uv)
                nointerpolation float4 impW : TEXCOORD13;         // impostor: xyz frame weights, w array slice
                nointerpolation float4 impX : TEXCOORD14;         // impostor: object x axis (world); w: the LOD crossfade (every surface)
                nointerpolation float3 impZ : TEXCOORD15;         // impostor: object z axis (world)
            };

            Varyings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                Varyings o;
                uint surface = (uint)v.surface.x;
                float3 p, n, root, s; float4 c;
                o.grassCell = 0; o.grassTip = 0;
                o.impUV = 0; o.impW = 0; o.impX = float4(0, 0, 0, SE_InstanceFade(instanceID)); o.impZ = 0;
                UNITY_BRANCH if (surface == 16u)
                {
                    // fb/treelook: an impostor quad (SETreeLook.hlsl), placed and bent like the tree it stands for
                    SEImp imp = SE_ImpostorSetup(instanceID, v.positionOS.xy);
                    SE_NatureTransform(instanceID, imp.positionOS, imp.viewOS, false, p, n, c, root, s);
                    o.positionWS = p; o.rootWS = root;
                    o.normalWS = (half3)normalize(_WorldSpaceCameraPos - p);
                    o.fireI = (half4)SE_FireOwn(root); o.fireI.r = (half)SE_CorruptionOwn(root);
                    o.fireI.ga = SE_PlantFire(root, o.fireI.ga, c.a);   // fb/firelook checkpoint 2b: charred as the front passes, not by hex; fb/treepass: and burning
                    o.color = half4((half3)c.rgb, 1);
                    o.vary = half4((half)SE_NHash(root.xz * 3.17), (half)SE_NHash(root.zx * 5.31 + 1.7), (half)s.y, (half)c.a);
                    o.positionCS = TransformWorldToHClip(p);
                    o.fogCoord = ComputeFogFactor(o.positionCS.z);
                    o.objectPos = 0; o.surface = surface; o.uv = imp.uvA;
                    o.impUV = imp.uvBC; o.impW = imp.w; o.impX.xyz = imp.rx; o.impZ = imp.rz;
                    o.grassTip.x = SE_PlantSnow(root, c.a);   // fb/treepass
                    return o;
                }
                UNITY_BRANCH if (_Grass > .5)
                {
                    SEGrass g = SE_GrassSetup(instanceID, v.positionOS, v.normalOS, v.vcolor, v.uv, surface);
                    p = SE_GrassWorld(instanceID, g, root);
                    o.positionWS = p; o.rootWS = root;
                    o.normalWS = half3(0, 1, 0);
                    o.fireI = (half4)SE_FireOwn(root); o.fireI.r = (half)SE_CorruptionOwn(root);
                    // the card darkens toward its root (it stands in its own shade); flowers keep their colour
                    o.color = half4(g.flower > .5h ? half3(1, 1, 1) : g.tint, 1);
                    o.color.rgb *= (half)lerp(.76, 1.0, g.tip) * (half)lerp(.90, 1.0, v.vcolor.r) * 1.06h;
                    o.vary = half4((half)SE_NHash(root.xz * 3.17), (half)SE_NHash(root.zx * 5.31 + 1.7), (half)g.height, 0);
                    o.grassCell = float4(g.cell, g.flower, 0); o.grassTip = float2(g.tip, 0);
                    o.positionCS = TransformWorldToHClip(p);
                    o.fogCoord = ComputeFogFactor(o.positionCS.z);
                    o.objectPos = 0; o.surface = surface; o.uv = v.uv;
                    return o;
                }
                // fb/treepass: a bare tree's branchlet cards show their winter twigs (surface 17) instead of collapsing
                if (surface == 12u && _Wind < 1.5 && SE_SprayCard(v.uv) && _Instances[SE_InstanceIndex(instanceID)].color.a < -.5) { surface = 17u; v.uv = SE_TwigUV(v.uv); }
                SE_NatureTransform(instanceID, v.positionOS, v.normalOS, surface == 12u, p, n, c, root, s);
                o.positionWS = p; o.normalWS = n; o.rootWS = root;
                o.fireI = _Rock < .5 ? (half4)SE_FireOwn(root) : 0;
                // blightatmo (as InstancedLit): r, the fire's ash (unused here), carries the Mire's corruption at the root
                if (_Rock < .5) o.fireI.r = (half)SE_CorruptionOwn(root);
                if (_Rock < .5) o.fireI.ga = SE_PlantFire(root, o.fireI.ga, c.a);   // fb/firelook checkpoint 2b: charred as the front passes, not by hex; fb/treepass: and burning
                // bark keeps its own warm albedo rather than inheriting a green canopy tint (as InstancedLit)
                bool bark = _Rock < .5 && (surface == 13u || surface != 12u && v.vcolor.r > v.vcolor.g * 1.15);   // 13: bark (build_trees.py)
                half3 tint = bark ? half3(1, 1, 1) : surface == 17u ? SE_TwigColor(v.uv) : (half3)c.rgb;
                // ground contact: the foot of a trunk, shrub stem or rock darkens into the soil over its first metre or so
                half foot = _Wind > 1.5 ? 1.0h : (half)saturate(v.positionOS.y * s.y / max(.0001, (_Rock > .5 ? .09 : .06) * max(s.y, .05)) + .08);
                o.color = half4(tint * (half3)v.vcolor.rgb, foot);
                float hv = SE_NHash(root.xz * 3.17), hh = SE_NHash(root.zx * 5.31 + 1.7);
                o.vary = half4((half)hv, (half)hh, (half)(s.y), (half)c.a);   // w: the instance alpha (shrub variant, foliage round 2)
                o.grassTip = float2(_Rock < .5 && _Wind < 1.5 ? SE_PlantSnow(root, c.a) : 0, _Foliage2 > .5 ? v.vcolor.a : 1.0);    // x: fb/treepass, the snow it carries; y: the model's canopy occlusion (F2 vertex alpha)
                o.positionCS = TransformWorldToHClip(p);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                o.objectPos = v.positionOS * s;
                o.impUV = float4(v.positionOS * s.y + root, 0);   // fb/treepass: where the crown burn reads its noise: held to the plant, so holes do not swim in the wind or as it falls
                o.surface = surface;
                o.uv = v.uv;
                return o;
            }

            half3 SE_RockPhoto(float2 uv)
            {
                // TerrainAtlas quadrant 2 (Terrain.shader SurfacePhoto: layer 2 = lower left), explicit gradients at the repeat
                float2 inset = max(_RockTex_TexelSize.xy * 3.0, 0.003);
                float2 span = 0.5 - inset * 2.0;
                float2 coord = inset + frac(uv) * span;
                return SAMPLE_TEXTURE2D_GRAD(_RockTex, sampler_RockTex, coord, ddx(uv) * span, ddy(uv) * span).rgb;
            }

            half3 SE_RockTriplanar(float3 wp, half3 n, float k)
            {
                half3 w = pow(abs(n), 4);
                w /= max(dot(w, half3(1, 1, 1)), .001h);
                return SE_RockPhoto(wp.zy * k) * w.x + SE_RockPhoto(wp.xz * k + .31) * w.y + SE_RockPhoto(wp.xy * k + .67) * w.z;
            }

            // fb/treelook: an impostor pixel, lit like the crown (the leaf model of the frag below, from the baked normal and occlusion)
            half4 SE_ImpostorShade(Varyings i)
            {
                half4 data;
                // fb/treepass: a burnt crown gives way to the bare one of its own kind (the same frames), as the leaves do close in
                float4 iw = i.impW;
                half gone = _TreePass > .5 && _SE_BurnFront.z > .5 && SE_SpraySet(iw.w) ? saturate((i.fireI.a - .70h) * 4.0h) : 0;
                if (gone > .96h) iw.w = _SE_ImpParams.y;
                half4 acc = SE_ImpostorSample(i.uv, i.impUV, iw, data);
                UNITY_BRANCH if (gone > .03h && gone <= .96h && _SE_ImpParams.y != iw.w)
                {
                    half4 data2;
                    iw.w = _SE_ImpParams.y;
                    acc = lerp(acc, SE_ImpostorSample(i.uv, i.impUV, iw, data2), gone);
                    data = lerp(data, data2, gone);
                }
                half cov = SE_ImpostorCoverage(acc.a);
                clip(cov - .02h);
                half3 baked = acc.rgb / max(acc.a, .02h);
                half leafK = saturate((data.b - .375h) * 8.0h);
                half ao = lerp(1.0h, saturate(data.b * 2.0h - 1.0h), leafK);
                float3 nOS = SE_OctDec(data.rg * 2.0 - 1.0);
                float3 ry = cross(i.impZ, i.impX.xyz);
                half3 n = (half3)normalize(i.impX.xyz * nOS.x + ry * nOS.y + i.impZ * nOS.z);
                // the tint on the leaves (bark keeps its own colour), then the per-tree value and hue drift of the crowns
                half3 albedo = SRGBToLinear(saturate(baked * lerp(half3(1, 1, 1), i.color.rgb, leafK)));
                half value = .84h + i.vary.x * .28h;
                half3 hue = lerp(half3(1.09h, 1.03h, .82h), half3(.91h, 1.0h, 1.09h), saturate(i.vary.y * 1.1h + .07h));
                if (_TreePass > .5 && SE_SpraySet(i.impW.w)) hue = lerp(half3(1.04h, 1.01h, .88h), half3(.90h, 1.0h, .99h), i.vary.y) * SE_SprayTone(i.positionWS, ao);   // fb/treepass
                else if (i.vary.y > .86h) hue *= half3(1.08h, 1.02h, .80h);
                albedo *= lerp(half3(1, 1, 1), value * hue, leafK);
                half4 fireV = i.fireI;
                UNITY_BRANCH if (i.grassTip.x > .01h) albedo = SE_SnowOn(albedo, n.y, ao, .6h, (half)i.grassTip.x * lerp(.75h, 1.0h, leafK) * saturate(1.0h - fireV.a * 3.0h), i.positionWS);   // fb/treepass
                half2 burnGlow = 0;   // fb/treepass: the fire's line climbing the crown
                UNITY_BRANCH if (fireV.a > .002h)
                {
                    half ch = fireV.a;
                    if (_TreePass > .5 && _SE_BurnFront.z > 1.5) ch = SE_BurnLine(i.positionWS, (half)((i.positionWS.y - i.rootWS.y) / max(i.vary.z, .05)), fireV.a, fireV.g, burnGlow);
                    half3 scorched = albedo * half3(.68h, .50h, .34h) + dot(albedo, half3(.30h, .59h, .11h)) * half3(.10h, .06h, .02h);
                    if (_TreePass > .5)
                    {
                        // fb/treepass: the mesh's own charcoal (frag below), so a burnt wood keeps its colour from near to far, and its thinned crown
                        albedo = lerp(albedo, scorched, saturate(ch * 2.2h));
                        half lumC = dot(albedo, half3(.30h, .59h, .11h));
                        half rustK = smoothstep(.55h, .75h, (half)SE_CloudNoise(i.positionWS.xz * .7 + 3.1)) * leafK;
                        half3 charc = lerp(lumC * half3(.55h, .52h, .5h) + half3(.022h, .02h, .018h), half3(.09h, .035h, .012h) + lumC * half3(.4h, .25h, .15h), rustK);
                        charc = lerp(SE_CharBark(lumC * 6.0h, n.y), charc + saturate(n.y) * half3(.018h, .018h, .017h), leafK);
                        albedo = lerp(albedo, charc, saturate(ch * 2.0h - .6h));
                        if (_SE_BurnFront.z > .5) cov *= 1.0h - leafK * (.08h * ch + (SE_SpraySet(i.impW.w) ? 0.0h : .50h) * saturate((fireV.a - .66h) * 3.0h)) - (1.0h - leafK) * .30h * gone;
                    }
                    else
                    {
                    albedo = lerp(albedo, scorched, saturate(ch * 2.2h));
                    albedo = lerp(albedo, albedo * .22h + .004h, saturate(ch * 1.6h - .45h));
                    }
                }
                UNITY_BRANCH if (fireV.r > .01h)
                {
                    half lum = dot(albedo, half3(.30h, .59h, .11h));
                    albedo = lerp(albedo, half3(lum, lum, lum) * half3(.72h, .70h, .66h), saturate(fireV.r * 1.3h) * .9h);
                }
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half lit = sun.shadowAttenuation * sun.distanceAttenuation * (1.0h - SE_CloudShadow(i.positionWS));
                half nl = dot(n, sun.direction);
                half diffuse = lerp(saturate(nl) * .75h + saturate((nl + .35h) / 1.35h) * .25h, saturate((nl + .30h) / 1.30h) * lerp(.42h, 1.0h, ao), leafK);
                if (_Broadleaf > .5 && abs(i.impW.w - 1.0) > .5)   // fb/broadleaf: the soft crown terminator (every set but the fir)
                    diffuse = lerp(saturate(nl) * .75h + saturate((nl + .35h) / 1.35h) * .25h, saturate((nl + .52h) / 1.52h) * lerp(.40h, 1.0h, ao), leafK);
                bool spray = _TreePass > .5 && SE_SpraySet(i.impW.w);   // fb/treepass: a set baked from an F4 model
                if (spray) diffuse = lerp(diffuse, SE_SprayDiffuse(nl, ao), leafK);
                half3 light = sun.color * diffuse * lit;
                if (_SE_FxLightCount > 0) light += SE_FxLights(i.positionWS, n) + SE_FxLights(i.positionWS, half3(0, 1, 0)) * 1.4h * leafK;
                half3 ambient = SE_Ambient(n) * lerp(half3(1, 1, 1), lerp(half3(.22h, .26h, .32h), half3(1.04h, 1.04h, 1.0h), ao), leafK);
                if (spray) ambient = lerp(ambient * half3(1.45h, 1.25h, .90h) + half3(.10h, .10h, .05h) * sun.color * saturate(sun.direction.y), SE_SprayAmbient(SE_Ambient(n), n, ao, sun.color, sun.direction.y), leafK);
                half3 color = albedo * (light + ambient);
                half3 viewDir = (half3)normalize(GetWorldSpaceViewDir(i.positionWS));
                if (spray) color += SE_SprayGlow(albedo, n, n, viewDir, ambient, sun.color, sun.direction, ao, .55h, lit) * leafK;
                else
                {
                half back = saturate(dot(-viewDir, sun.direction));
                color += albedo * half3(1.18h, 1.16h, .58h) * sun.color * (saturate(-nl) * .30h + pow(back, 4.0h) * .62h) * (.55h + .45h * ao) * lit * leafK;
                color += albedo * ambient * pow(1.0h - saturate(dot(n, viewDir)), 3.0h) * .55h * leafK;
                }
                if (any(isnan(color)) || any(isinf(color))) color = albedo * .35h;
                color = clamp(color, 0, 1.0h);
                color = SE_BurnGlow(color, burnGlow, lerp(.6h, 1.0h, leafK) * (half)_SE_BurnFront.y);   // fb/treepass
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), saturate(cov));
            }

            half4 frag(Varyings i) : SV_Target
            {
                SE_LensClip(i.positionWS, i.positionCS);
                SE_FadeClip(i.impX.w, i.positionCS.xy);   // fb/treelook: the LOD crossfade
                if (_Wind > .5 && _Wind < 1.5 && _Rock < .5) SE_CanopyCut(i.rootWS, i.vary.z, i.surface != 13u, i.positionCS.xy);   // fb/treelook: crowns hiding a selected unit (groundfix: per tree)
                UNITY_BRANCH if (i.surface == 16u) return SE_ImpostorShade(i);
                half3 n = (half3)normalize(i.normalWS);
                bool rock = _Rock > .5;
                bool leaf = i.surface == 12u;
                half coverage = 1;
                half4 fireV = rock ? 0 : i.fireI;
                half crownRim = 0, trunkEmber = 0;   // fb/firelook crown burn
                // fb/treepass: this leaf's own char (the fire's line climbs through the plant) and the line's glow
                half chL = fireV.a; half2 burnGlow = 0;
                UNITY_BRANCH if (_TreePass > .5 && !rock && _Grass < .5 && _Wind < 1.5 && fireV.a > .002h && _SE_BurnFront.z > 1.5)
                    chL = SE_BurnLine(i.impUV.xyz, (half)(i.objectPos.y / max(i.vary.z, .05)), fireV.a, fireV.g, burnGlow);
                half3 albedoS = saturate(i.color.rgb);     // sRGB-space tint x vertex colour
                half3 albedo = SRGBToLinear(albedoS);      // linear from here on
                half3 detail = 1;
                // sampled and differentiated outside the branches (gradients stay defined in uniform control flow)
                bool grass = _Grass > .5;
                bool v2 = _Foliage2 > .5;
                // foliage2 grass: the card's cell (explicit gradients: uv.x jumps between cards, not within one)
                float2 tuv = grass ? SE_GrassUV(i.uv, i.grassCell.xy) : i.uv;
                half4 tex = SAMPLE_TEXTURE2D_GRAD(_LeavesTex, sampler_LeavesTex, tuv, ddx(i.uv) * (grass ? .25 : 1.0), ddy(i.uv) * (grass ? .25 : 1.0));
                half alphaWidth = max((half)fwidth(tex.a), .0001h);
                float3 cardPlane = SE_CardPlane(i.positionWS);   // fb/broadleaf (differentiated here, used on the leaf cards below)
                // fb/treepass: a leaf spray's own normals, along the card's uv axes (from the screen derivatives of position and uv)
                bool spray = leaf && _Wind < 1.5 && SE_SprayCard(i.uv);
                half3 nc = n;
                half thin = .5h;
                float3 dpx = ddx(i.positionWS), dpy = ddy(i.positionWS);
                float2 dux = ddx(i.uv), duy = ddy(i.uv);
                // (leaves smaller than about two pixels: their normals have averaged out, so the sample is left away)
                bool twig = i.surface == 17u;   // a bare tree's twigs
                // where a crown has burnt away its branchlets' twigs stay, charred, the most of them (a snag, not a pole)
                UNITY_BRANCH if (spray && fireV.a > .66h)
                {
                    half burnRim;
                    if (SE_CrownBurn(i.impUV.xyz, (half)(i.objectPos.y / max(i.vary.z, .05)), fireV.a, burnRim) > 0)
                    {
                        clip(.60 - SE_FireLookNoise(i.impUV.xyz * 13.0 + 2.7));
                        float2 tw = SE_TwigUV(i.uv);
                        tex = SAMPLE_TEXTURE2D_GRAD(_LeavesTex, sampler_LeavesTex, tw, dux * .625, duy * .625);
                        alphaWidth = (half)clamp(sqrt(max(dot(dux, dux), dot(duy, duy))) * 900.0, .05, .7);
                        albedoS = SE_TwigColor(tw); albedo = SRGBToLinear(albedoS);
                        leaf = false; spray = false; twig = true;
                    }
                }
                half leafN = spray ? (half)saturate(2.83 - .4166 * log2(max(max(dot(dux, dux), dot(duy, duy)) * 4194304.0, 1.0))) : 0;   // full to mip 2.2, gone at 3.4 of the 1024 map
                UNITY_BRANCH if (leafN > .02h)
                {
                    half3 ln = SAMPLE_TEXTURE2D_GRAD(_LeafNTex, sampler_LeafNTex, i.uv * 2.0 - float2(0, 1), dux * 2.0, duy * 2.0).rgb;
                    thin = lerp(.5h, ln.b, leafN);
                    float s = dux.x * duy.y - duy.x * dux.y < 0 ? -1.0 : 1.0;
                    float3 tu = (dpx * duy.y - dpy * dux.y) * s, tv = (dpy * dux.x - dpx * duy.x) * s;
                    tu *= rsqrt(max(dot(tu, tu), 1e-20)); tv *= rsqrt(max(dot(tv, tv), 1e-20));
                    n = (half3)normalize(nc * _TPLeaf.x + (tu * (ln.r * 2.0 - 1.0) + tv * (ln.g * 2.0 - 1.0)) * (_TPLeaf.y * leafN));
                }
                float3 bloomP = i.objectPos / max(i.vary.z, .05) * 46.0;                 // shrub blossom cells (below), differentiated here
                half bloomFar = smoothstep(.45h, .95h, (half)length(fwidth(bloomP)));
                // foliage2 bark: the painted strip (u wraps by girth, v along the limb; birch for pale bark), explicit gradients
                bool barkV2 = v2 && !rock && i.surface == 13u;
                half3 barkTex = 1;
                UNITY_BRANCH if (barkV2)
                {
                    bool birchBark = dot(i.color.rgb, half3(.3h, .59h, .11h)) > .62h;
                    float2 buv = float2(((birchBark ? 1440.0 : 1344.0) + 2.0 + frac(i.uv.x) * 92.0) / 2048.0, (2.0 + frac(i.uv.y) * 1020.0) / 2048.0);
                    barkTex = SAMPLE_TEXTURE2D_GRAD(_LeavesTex, sampler_LeavesTex, buv, ddx(i.uv) * float2(92.0 / 2048.0, .498), ddy(i.uv) * float2(92.0 / 2048.0, .498)).rgb * 4.59h;   // stored at half in sRGB: x 2^2.2 in linear
                }
                if (grass)
                {
                    half a = (tex.a - (half)_Cutoff - fireV.a * .3h) / alphaWidth + .5h;
                    clip(a - .02h);
                    coverage = saturate(a);
                    // tufts: the ground tint x the painted blades over their mean; flowers: their own colour (a little muted)
                    detail = i.grassCell.z > .5 ? tex.rgb / max(albedo, .02h) * .85h : tex.rgb / max((half)_LeafMean, .02h) * .5h + .5h * dot(tex.rgb, half3(.3h, .59h, .11h)) / max((half)_LeafMean, .02h);
                }
                else if (leaf)
                {
                    // sharpened alpha-to-coverage (see the header): a one-pixel ramp at the cutoff, never a dither
                    half cut = (half)_Cutoff + chL * (_SE_BurnFront.z > .5 ? .1h : .3h) + fireV.r * .12h;   // a charring crown thins out (and a dying one, blightatmo)
                    if (spray) cut += SE_SprayEdge(cardPlane, i.positionWS);   // fb/treepass
                    half a = (tex.a - cut) / alphaWidth + .5h;
                    clip(a - .02h);
                    clip(-SE_CrownBurn(_TreePass > .5 ? i.impUV.xyz : i.positionWS, (half)(i.objectPos.y / max(i.vary.z, .05)), SE_BurnChar(i.uv, fireV.a), crownRim));   // fb/firelook: burnt away
                    coverage = saturate(a);
                    if (!spray && SE_BroadleafCard(i.uv) && _Wind < 1.5) SE_EdgeOnClip(cardPlane, i.positionWS, i.positionCS.xy);   // fb/broadleaf
                    // the painted leaf light and shade, eased a quarter toward flat: at the tactical zoom a full-contrast card
                    // reads as dark speckle between the leaves (stylized realism: quiet crowns, the silhouette and light carry them)
                    detail = lerp(1.0h, tex.rgb / max((half)_LeafMean, .02h), .55h);   // trees2: eased 45% toward flat (calm at the tactical zoom; the clump value structure carries the form)
                    if (spray) detail = lerp(1.0h, tex.rgb / SE_SPRAY_MEAN, (half)_TPLeaf.z);   // fb/treepass: small leaves carry their full light and shade
                    // a slow drift over the crown (branch to branch) and per tree, so a canopy is never one flat green
                    float3 q = i.positionWS * 9.0;
                    half patch = (half)(sin(q.x + sin(q.z * 1.3) * 1.7) * sin(q.z * .9 + q.y * 1.4) * .5 + .5);
                    half value = .90h + i.vary.x * .16h + (patch - .5h) * .14h;
                    half3 hue = lerp(half3(1.04h, 1.0h, .90h), half3(.95h, 1.0h, 1.06h), saturate(i.vary.y * .8h + patch * .4h));
                    if (v2)
                    {
                        // foliage round 2: trees differ more from each other (value, yellow-green to blue-green, a few olive)
                        value = .84h + i.vary.x * .28h + (patch - .5h) * .12h;
                        hue = lerp(half3(1.09h, 1.03h, .82h), half3(.91h, 1.0h, 1.09h), saturate(i.vary.y * 1.1h - .05h + patch * .25h));
                        if (spray) hue = lerp(half3(1.04h, 1.01h, .88h), half3(.90h, 1.0h, .99h), saturate(i.vary.y * 1.0h + (patch - .5h) * .30h)) * SE_SprayTone(i.positionWS, (half)i.grassTip.y);   // fb/treepass: yellow-green to a deep green, never blue
                        else if (i.vary.y > .86h) hue *= half3(1.08h, 1.02h, .80h);
                    }
                    detail *= value * hue;
                    if (v2)
                    {
                        // foliage2: clump by clump (a coarse cell of the crown in object space) a little lighter or darker; a
                        // turned autumn crown (warm tint) runs from gold to russet across its clumps, a few still green
                        float3 cc = floor(i.objectPos / max(i.vary.z, .05) * 7.0);
                        half ch = patch;   // fb/treepass: no blocks on the sprays, a slow drift from bough to bough
                        UNITY_BRANCH if (!spray) ch = (half)SE_NHash(cc.xz * 1.7 + cc.y * 3.3 + i.vary.x * 9.0);
                        detail *= .86h + ch * .26h;
                        // new growth: the sunlit top of the crown paler and yellower
                        half ao2 = (half)i.grassTip.y;
                        half tops = saturate((spray ? nc.y : n.y) * 1.4h - .25h) * ao2 * ao2;
                        detail *= lerp(half3(1, 1, 1), half3(1.14h, 1.13h, .82h), tops * .38h);
                        // shrubs (instance alpha, ChunkMeshJob.ShrubColor): blossom flecks on the outer shell, or red leaves
                        half variant = SE_PlantVariant(i.vary.w);   // fb/treepass: without the snow steps
                        UNITY_BRANCH if (variant > .05h)
                        {
                            if (variant > .7h) detail *= half3(1.30h, .78h, .74h);   // red-leaved (dogwood, barberry)
                            else
                            {
                                // round 2b: round blossoms (a dot in each chosen cell, not the cell's square), softer white, and
                                // faded to a faint overall tint where the cells get smaller than a pixel or two (no speckle further out)
                                float3 bp = bloomP;
                                float3 bq = floor(bp);
                                half dotK = 1.0h - smoothstep(.26h, .44h, (half)length(frac(bp) - .5));
                                half far = bloomFar;
                                half fleck = step(.82h, (half)SE_NHash(bq.xz * 1.31 + bq.y * 7.7)) * dotK * smoothstep(.45h, .75h, ao2);
                                fleck = lerp(fleck, .10h * smoothstep(.45h, .75h, ao2), far);
                                half3 bloom = variant < .3h ? half3(.84h, .82h, .76h) : variant < .5h ? half3(.92h, .76h, .16h) : half3(.80h, .46h, .66h);
                                detail = lerp(detail, bloom / max(albedo, .03h), fleck * (spray ? .55h : .80h));
                            }
                        }
                        half warmT = saturate((i.color.r - i.color.g * 1.05h) * 6.0h);
                        detail *= lerp(half3(1, 1, 1), lerp(half3(1.10h, .82h, .70h), half3(.92h, 1.10h, 1.12h), ch), warmT * .55h);
                    }
                }
                else if (twig)
                {
                    // fb/treepass: winter twigs, cut like the leaves (the mips keep their share of the card), a little lighter at the tips
                    half a = (tex.a - (half)_Cutoff - chL * .08h - SE_SprayEdge(cardPlane, i.positionWS) * .5h) / alphaWidth + .5h;
                    clip(a - .02h);
                    coverage = saturate(a);
                    detail = lerp(1.0h, tex.rgb / SE_SPRAY_MEAN, .7h) * (.82h + i.vary.x * .30h) * lerp(.72h, 1.06h, (half)i.grassTip.y);
                }
                else if (rock)
                {
                    // the terrain's rock at the terrain's scale (cliffs and boulders share tone and grain), and a finer detail
                    half3 macro = SE_RockTriplanar(i.positionWS, n, .73);
                    half3 fine = SE_RockTriplanar(i.positionWS, n, 4.1);
                    half lm = dot(macro, half3(.3h, .5h, .2h)), lf = dot(fine, half3(.3h, .5h, .2h));
                    half3 photo = macro * clamp(lf / max(lm * .9h + .02h, .02h), .55h, 1.6h);
                    // the photo carries its own tone; the instance tint (biome rock colour) leads
                    detail = clamp(photo / max(dot(photo, half3(.3h, .5h, .2h)), .03h), .6h, 1.5h) * (half)(lerp(.62, 1.30, saturate(dot(photo, half3(.3h, .5h, .2h)) * 2.4)));
                    // weathered paler on top, lichen-dusty on the upward faces, damper and darker at the foot
                    detail *= 1.0h + saturate(n.y) * .12h;
                    n = SE_Relief(i.positionWS, n, lf, .0035h);
                }
                else if (barkV2)
                {
                    detail = barkTex;
                    n = SE_Relief(i.positionWS, n, dot(barkTex, half3(.3h, .59h, .11h)), .00045h);
                }
                else if (_Wind > .5 && !grass && (i.surface == 13u || i.color.r > i.color.g * 1.1h))
                {
                    // bark: fine vertical furrows in object space, a little lichen green on the shaded side
                    float3 op = i.objectPos * 160.0;
                    half furrow = (half)(sin(atan2(op.z, op.x) * 9.0 + sin(op.y * .35) * 1.5) * .5 + .5);
                    detail = lerp(.80h, 1.10h, furrow);
                    n = SE_Relief(i.positionWS, n, furrow, .00025h);
                }
                albedo *= detail;
                // ground contact: soil-dark at the foot
                half foot = i.color.a;
                if (!grass) albedo *= lerp(rock ? .55h : .42h, 1.0h, smoothstep(0.0h, 1.0h, foot));
                UNITY_BRANCH if (!rock && !grass && i.grassTip.x > .01h)   // fb/treepass: snow on the crown, the limbs and the bushes
                    albedo = SE_SnowOn(albedo, spray || twig ? nc.y : n.y, leaf ? (half)i.grassTip.y : .5h, spray ? dot(tex.rgb, half3(.3h, .59h, .11h)) / SE_SPRAY_MEAN * .6h : .6h,
                        (half)i.grassTip.x * (spray ? 1.0h : twig ? .60h : .85h) * saturate(1.0h - fireV.a * 3.0h), i.positionWS);
                half ember = 0;
                UNITY_BRANCH if (!rock && (fireV.a > .002h || fireV.g > .01h))
                {
                    half ch = chL;
                    half3 scorched = albedo * half3(.68h, .50h, .34h) + dot(albedo, half3(.30h, .59h, .11h)) * half3(.10h, .06h, .02h);
                    // fb/firelook: a crown scorches while its hex blazes (it stayed green under the flames until the char caught up)
                    // (fb/treepass: only as its own fire comes up it, not with the hex)
                    albedo = lerp(albedo, scorched, saturate(max(ch * 2.2h, fireV.g * (_SE_BurnFront.z > .5 && (_TreePass < .5 || _Wind > 1.5) ? 1.1h : 0.0h))));
                    // fb/firelook (the lead, from a burnt stand's photo): charcoal grey-black keeping the leaf and bark detail, ash
                    // grey on the lit side, and some crowns scorched rust-brown rather than black; never a pure-black cut-out
                    half lumC = dot(albedo, half3(.30h, .59h, .11h));
                    half rustK = smoothstep(.55h, .75h, (half)SE_CloudNoise(i.positionWS.xz * .7 + 3.1)) * (leaf ? 1.0h : 0.0h);
                    half3 charc = lerp(lumC * half3(.55h, .52h, .5h) + half3(.022h, .02h, .018h), half3(.09h, .035h, .012h) + lumC * half3(.4h, .25h, .15h), rustK);
                    charc += saturate(n.y) * half3(.018h, .018h, .017h);   // ash on the lit, upper side
                    albedo = lerp(albedo, charc, saturate(ch * 2.0h - .6h));   // fb/firelook: brown first, black as the flame burns down
                    half flick = .5h + .5h * (half)sin(_Time.y * 7.0 + i.positionWS.x * 13.0 + i.positionWS.z * 9.0);
                    float3 sp = i.positionWS * 31.0;
                    half field = (half)(sin(sp.x + sin(sp.z * .83) * 2.1) * sin(sp.y * 1.17 + sin(sp.x * .71) * 2.3) * sin(sp.z * .93 + sp.y * .41));
                    ember = fireV.g * saturate(ch * 3.0h) * smoothstep(.82h, .95h, field) * (.25h + .45h * flick);
                    if (!leaf && !grass) trunkEmber = SE_TrunkEmbers(i.positionWS, ch, fireV.g, albedo);   // fb/firelook
                    if (!leaf && _TreePass > .5) albedo = lerp(albedo, SE_CharBark(dot(detail, half3(.30h, .59h, .11h)), n.y), saturate(ch * 2.0h - 1.0h) * .8h);   // fb/treepass
                    if (leaf) albedo = lerp(albedo, half3(.02h, .014h, .01h), crownRim * (1.0h - saturate(fireV.g * 3.0h)) * .85h);   // fb/firelook: black curled edges once out

                }
                // blightatmo (as InstancedLit): a tree standing where the Mire's slick has held dies back to grey
                UNITY_BRANCH if (!rock && fireV.r > .01h)
                {
                    half lum = dot(albedo, half3(.30h, .59h, .11h));
                    albedo = lerp(albedo, half3(lum, lum, lum) * half3(.72h, .70h, .66h), saturate(fireV.r * 1.3h) * .9h);
                }
                half smoothness = 0;
                if (_SE_WxParams.z > .5)
                {
                    half3 a2 = LinearToSRGB(albedo);
                    SESurfaceWeather sw = SE_SurfaceWeather(a2, n, i.positionWS, _SE_Wetness, rock ? .5h : .3h, 0);
                    albedo = SRGBToLinear(saturate(a2));
                    smoothness = (half)sw.gloss * (rock ? .8h : .3h);
                }

                // lighting (SE_Shade's model, with the foliage terms)
                float3 shadowAt = i.positionWS + (spray ? _MainLightPosition.xyz * (_TPLight.z * i.vary.z) : 0);   // fb/treepass: lifted further, and one shadow sample instead of two
                Light sun = GetMainLight(TransformWorldToShadowCoord(shadowAt));
                half shadow = sun.shadowAttenuation;
                UNITY_BRANCH if (leaf && _Wind < 1.5 && !spray)
                {
                    // the crown's own shadow, sampled toward the sun by a fraction of the tree: the shade of other trees and
                    // buildings stays, the crown no longer shadows itself into a speckle (baked crown occlusion does that)
                    float3 lifted = i.positionWS + sun.direction * (.10 * i.vary.z);
                    shadow = GetMainLight(TransformWorldToShadowCoord(lifted)).shadowAttenuation;
                }
                half lit = shadow * sun.distanceAttenuation * (1.0h - SE_CloudShadow(i.positionWS));
                half nl = dot(n, sun.direction);
                half diffuse = leaf ? saturate((nl + .55h) / 1.55h) : saturate(nl) * .75h + saturate((nl + .35h) / 1.35h) * .25h;
                half canopyAO = leaf && v2 ? (half)i.grassTip.y : 1.0h;
                if (leaf && v2) diffuse = saturate((nl + .30h) / 1.30h) * lerp(.42h, 1.0h, canopyAO);   // foliage round 2: the shaded heart gets less sun
                if (leaf && v2 && SE_BroadleafCard(i.uv)) diffuse = saturate((nl + .52h) / 1.52h) * lerp(.40h, 1.0h, canopyAO);   // fb/broadleaf: soft terminator
                if (spray) diffuse = SE_SprayDiffuse(nl, canopyAO);   // fb/treepass
                if (grass) diffuse = lerp(.74h, 1.0h, saturate(nl)) * lerp(.90h, 1.0h, (half)i.grassTip.x);   // blades face every way; the tips catch more
                half3 light = sun.color * diffuse * lit;
                #if defined(_ADDITIONAL_LIGHTS)
                uint count = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(count)
                    Light l = GetAdditionalLight(lightIndex, i.positionWS);
                    light += l.color * saturate(dot(n, l.direction) * (leaf ? .6h : 1.0h) + (leaf ? .4h : 0.0h)) * l.distanceAttenuation;
                LIGHT_LOOP_END
                #endif
                // effect lights (fires, blasts, muzzle flashes: SECommon SE_FxLights, as SE_Shade); crowns pass the light through
                // and round them, as InstancedLit's lighting pass
                if (_SE_FxLightCount > 0) light += SE_FxLights(i.positionWS, n) + (leaf ? SE_FxLights(i.positionWS, half3(0, 1, 0)) * 1.4h : 0);
                light += SE_FireLight(i.positionWS, leaf ? half3(0, 1, 0) : n) * (leaf ? 1.6h : 1.0h);   // fb/firelook: the fire light map (crowns pass it through)
                half3 ambient = SE_Ambient(n);
                if (leaf && v2) ambient *= lerp(half3(.22h, .26h, .32h), half3(1.04h, 1.04h, 1.0h), canopyAO);   // foliage round 2: canopy occlusion, cool in the shade
                if (spray) ambient = SE_SprayAmbient(SE_Ambient(n), nc, canopyAO, sun.color, sun.direction.y);   // fb/treepass
                else if ((barkV2 || twig) && _TreePass > .5) ambient = ambient * half3(1.45h, 1.25h, .90h) + half3(.10h, .10h, .05h) * sun.color * saturate(sun.direction.y);   // fb/treepass: bark in the shade stays brown (light off the ground and the leaves)
                half3 color = albedo * (light + ambient);
                half3 viewDir = (half3)normalize(GetWorldSpaceViewDir(i.positionWS));
                if (grass)
                {
                    // the sun through the blade tips when it is low behind them
                    half back = saturate(dot(-viewDir, sun.direction));
                    color += albedo * half3(1.10h, 1.15h, .65h) * sun.color * (pow(back, 4.0h) * .55h + .08h) * (half)i.grassTip.x * lit;
                }
                else if (spray) color += SE_SprayGlow(albedo, n, nc, viewDir, ambient, sun.color, sun.direction, canopyAO, thin, lit);   // fb/treepass
                else if (leaf && v2)
                {
                    // foliage2: the sun through the leaves, warmer, strongest at the crown's thin outer leaves (their baked value
                    // is high) and toward a low sun behind the tree; a soft sky rim on the clump outlines; a faint waxy sheen
                    half back = saturate(dot(-viewDir, sun.direction));
                    half thin = canopyAO;   // foliage round 2: the thin outer shell (high occlusion value) lets the most light through
                    half through = (saturate(-nl) * .30h + pow(back, 4.0h) * .62h) * (.55h + .45h * thin);
                    color += albedo * half3(1.18h, 1.16h, .58h) * sun.color * through * lit;
                    half rim = pow(1.0h - saturate(dot(n, viewDir)), 3.0h);
                    color += albedo * ambient * rim * .55h;
                    half3 hv = normalize(sun.direction + viewDir);
                    color += sun.color * pow(saturate(dot(n, hv)), 24.0h) * .035h * lit * saturate(nl * 2.0h);
                }
                else if (leaf || _Wind > .5 && !rock)
                {
                    // sun through the leaves: a soft glow on the far side of the crown and toward a low sun behind it
                    half back = saturate(dot(-viewDir, sun.direction));
                    half through = saturate(-nl) * .22h + pow(back, 6.0h) * .45h;
                    color += albedo * half3(1.05h, 1.12h, .70h) * sun.color * through * lit;
                }
                else color += SE_Specular(n, viewDir, sun, max(smoothness, rock ? .16h : 0), lit);
                color += half3(1.0h, .30h, .05h) * ember * .5h;
                if (any(isnan(color)) || any(isinf(color))) color = albedo * .35h;
                color = clamp(color, 0, rock ? 4.0h : 1.0h);
                // fb/firelook: the burning rim of the crown's holes and the trunk's embers glow past the clamp (HDR, held to one
                // brightness through the day by _SE_BurnFront.y)
                color += half3(1.0h, .3h, .05h) * ((half)saturate(fireV.g * 3.0h) * crownRim * (_TreePass > .5 && _SE_BurnFront.z > 1.5 ? .15h : .1h) + trunkEmber * 1.0h) * (half)_SE_BurnFront.y;
                if (_TreePass > .5) color = SE_BurnGlow(color, burnGlow, (leaf || twig ? 1.0h : .6h) * (half)_SE_BurnFront.y);   // fb/treepass: the edge that eats up through the plant
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), coverage);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }
            ZWrite On ZTest LEqual ColorMask 0 Cull [_Cull]
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 surface : TEXCOORD1; };
            struct DepthVaryings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; nointerpolation uint surface : TEXCOORD1; nointerpolation float4 rootS : TEXCOORD2; float4 burn : TEXCOORD3; };   // rootS: groundfix (canopy cut); burn: fb/treepass, crown burn (noise place, char)
            DepthVaryings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                float3 p, n, root, s; float4 c;
                DepthVaryings o;
                o.rootS = 0; o.burn = 0;
                if ((uint)v.surface.x == 16u || SE_FadeIncoming(instanceID)) { o.positionCS = float4(2, 2, 2, 1); o.uv = 0; o.surface = 0; return o; }   // fb/treelook
                SE_NatureTransform(instanceID, v.positionOS, v.normalOS, (uint)v.surface.x == 12u, p, n, c, root, s);
                if (_TreePass > .5 && _Rock < .5 && _Wind < 1.5 && (uint)v.surface.x == 13u) n = 0;   // fb/treepass: no normal bias on trunk and limbs (it is wider than a twig, turned them inside out and gave a bare crown a solid shadow)
                o.positionCS = SE_ShadowPositionCS(p, n); o.uv = v.uv; o.surface = (uint)v.surface.x; o.rootS = float4(root, s.y);
                if (o.surface == 12u) o.burn = float4(v.positionOS * s.y + root, SE_DepthChar(root, c.a));   // fb/treepass
                return o;
            }
            half4 frag(DepthVaryings i) : SV_Target
            {
                if (i.surface == 12u) clip(SE_LeafAlpha(i.uv) - (half)_Cutoff);
                UNITY_BRANCH if (i.burn.w > .66) { half rim; clip(-SE_CrownBurn(i.burn.xyz, (half)((i.burn.y - i.rootS.y) / max(i.rootS.w, .05)), SE_BurnChar(i.uv, (half)i.burn.w), rim)); }   // fb/treepass: burnt-away leaves cast no shadow
                // groundfix: a crown thinned over a selected unit casts the thinned shadow (SETreeLook.hlsl SE_CanopyCut)
                if (_Wind > .5 && _Wind < 1.5 && _Rock < .5) SE_CanopyCut(i.rootS.xyz, i.rootS.w, i.surface != 13u, i.positionCS.xy);
                return 0;
            }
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
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; float2 uv : TEXCOORD0; float2 surface : TEXCOORD1; };
            struct DepthVaryings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; nointerpolation uint surface : TEXCOORD1; nointerpolation float2 cell : TEXCOORD2; float3 positionWS : TEXCOORD3;
                float4 impUV : TEXCOORD4; nointerpolation float4 impW : TEXCOORD5; nointerpolation float fade : TEXCOORD6; nointerpolation float4 rootS : TEXCOORD7; };   // fb/treelook; rootS groundfix (canopy cut)
            DepthVaryings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                float3 p, n, root, s; float4 c;
                DepthVaryings o;
                o.impUV = 0; o.impW = 0; o.fade = SE_InstanceFade(instanceID); o.rootS = 0;
                UNITY_BRANCH if ((uint)v.surface.x == 16u)
                {
                    SEImp imp = SE_ImpostorSetup(instanceID, v.positionOS.xy);
                    SE_NatureTransform(instanceID, imp.positionOS, imp.viewOS, false, p, n, c, root, s);
                    o.positionCS = TransformWorldToHClip(p); o.uv = imp.uvA; o.surface = 16u; o.cell = 0; o.positionWS = p; o.impUV = imp.uvBC; o.impW = imp.w; o.rootS = float4(root, s.y);
                    if (SE_SpraySet(imp.w.w) && SE_DepthChar(root, c.a) > .9) o.impW.w = _SE_ImpParams.y;   // fb/treepass: burnt bare
                    return o;
                }
                UNITY_BRANCH if (_Grass > .5)
                {
                    SEGrass g = SE_GrassSetup(instanceID, v.positionOS, v.normalOS, v.vcolor, v.uv, (uint)v.surface.x);
                    p = SE_GrassWorld(instanceID, g, root);
                    o.positionCS = TransformWorldToHClip(p); o.uv = v.uv; o.surface = 14u; o.cell = g.cell; o.positionWS = p; return o;
                }
                SE_NatureTransform(instanceID, v.positionOS, v.normalOS, (uint)v.surface.x == 12u, p, n, c, root, s);
                o.positionCS = TransformWorldToHClip(p); o.uv = v.uv; o.surface = (uint)v.surface.x; o.cell = 0; o.positionWS = p; o.rootS = float4(root, s.y);
                if (o.surface == 12u) o.impUV = float4(v.positionOS * s.y + root, SE_DepthChar(root, c.a));   // fb/treepass: crown burn (noise place, char)
                return o;
            }
            half4 frag(DepthVaryings i) : SV_Target
            {
                SE_LensClip(i.positionWS, i.positionCS);
                float3 cardPlane = SE_CardPlane(i.positionWS);   // fb/broadleaf
                SE_FadeClip(i.fade, i.positionCS.xy);   // fb/treelook
                if (_Wind > .5 && _Wind < 1.5 && _Rock < .5) SE_CanopyCut(i.rootS.xyz, i.rootS.w, i.surface != 13u, i.positionCS.xy);
                UNITY_BRANCH if (i.surface == 16u) { half4 data; clip(SE_ImpostorCoverage(SE_ImpostorSample(i.uv, i.impUV, i.impW, data).a) - .02h); return 0; }
                if (i.surface == 14u) clip(SAMPLE_TEXTURE2D_GRAD(_LeavesTex, sampler_LeavesTex, SE_GrassUV(i.uv, i.cell), ddx(i.uv) * .25, ddy(i.uv) * .25).a - (half)_Cutoff);
                else if (i.surface == 12u)
                {
                    bool spray = _Wind < 1.5 && SE_SprayCard(i.uv);   // fb/treepass
                    clip(SE_LeafAlpha(i.uv) - (half)_Cutoff - (spray ? SE_SprayEdge(cardPlane, i.positionWS) : 0));
                    if (!spray && SE_BroadleafCard(i.uv) && _Wind < 1.5) SE_EdgeOnClip(cardPlane, i.positionWS, i.positionCS.xy);   // fb/broadleaf (as the forward pass)
                    UNITY_BRANCH if (i.impUV.w > .66) { half rim; clip(-SE_CrownBurn(i.impUV.xyz, (half)((i.impUV.y - i.rootS.y) / max(i.rootS.w, .05)), SE_BurnChar(i.uv, (half)i.impUV.w), rim)); }   // fb/treepass
                }
                return 0;
            }
            ENDHLSL
        }

        // fb/treelook: the impostor bake (TreeImpostors.cs draws the model once per frame of the 8 x 8 hemi-octahedral grid,
        // straight into its cell of the atlas: no camera, no matrices). Target 0: sRGB albedo (vertex colour x painted leaf or
        // bark, before the instance tint) + coverage; target 1: octahedral object-space normal, and in b the leaf mask with the
        // crown occlusion (bark .25, leaves .5 + occlusion / 2). Never drawn by URP (its own light mode).
        Pass
        {
            Name "SEImpostorBake"
            Tags { "LightMode" = "SEImpostorBake" }
            ZWrite On ZTest LEqual Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            float4 _SE_BakeDir, _SE_BakeRight, _SE_BakeUp;   // the frame's view direction (toward the camera) and its basis
            float4 _SE_BakeCell;    // xy frame cell, z frames per side, w clip-space y sign
            float4 _SE_BakeShape;   // xyz bounds centre, w radius
            float _SE_BakeBare;     // 1: the bare variant (no leaf cards)
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; float2 uv : TEXCOORD0; float2 surface : TEXCOORD1; };
            struct BakeV { float4 positionCS : SV_POSITION; float3 n : TEXCOORD0; half4 vcolor : TEXCOORD1; float2 uv : TEXCOORD2; nointerpolation uint surface : TEXCOORD3; };
            struct BakeOut { half4 c0 : SV_Target0; half4 c1 : SV_Target1; };
            BakeV vert(Attributes v)
            {
                BakeV o;
                o.surface = (uint)v.surface.x;
                o.n = v.normalOS; o.vcolor = (half4)v.vcolor; o.uv = v.uv;
                float3 d = v.positionOS - _SE_BakeShape.xyz;
                float R = _SE_BakeShape.w, N = _SE_BakeCell.z;
                float2 uv = (_SE_BakeCell.xy + .5 + float2(dot(d, _SE_BakeRight.xyz), dot(d, _SE_BakeUp.xyz)) / (2.0 * R)) / N;
                float z = .5 + dot(d, _SE_BakeDir.xyz) / (2.0 * R) * .98;   // nearer the camera: larger (reversed Z)
                #if !UNITY_REVERSED_Z
                z = 1.0 - z;
                #endif
                o.positionCS = float4(uv.x * 2.0 - 1.0, (uv.y * 2.0 - 1.0) * _SE_BakeCell.w, z, 1.0);
                if (_SE_BakeBare > .5 && o.surface == 12u)
                {
                    if (SE_SprayCard(v.uv)) { o.surface = 17u; o.uv = SE_TwigUV(v.uv); o.vcolor.rgb = SE_TwigColor(o.uv); }   // fb/treepass: the winter twigs
                    else o.positionCS = float4(2, 2, 2, 1);
                }
                return o;
            }
            BakeOut frag(BakeV i)
            {
                bool leaf = i.surface == 12u;
                half4 tex = SAMPLE_TEXTURE2D(_LeavesTex, sampler_LeavesTex, i.uv);
                if (leaf || i.surface == 17u) clip(tex.a - (half)_Cutoff);
                half3 lin = SRGBToLinear(saturate(i.vcolor.rgb));
                if (i.surface == 17u) lin *= lerp(1.0h, tex.rgb / SE_SPRAY_MEAN, .7h) * lerp(.72h, 1.06h, i.vcolor.a);   // fb/treepass
                else if (leaf && SE_SprayCard(i.uv)) lin *= lerp(1.0h, tex.rgb / SE_SPRAY_MEAN, (half)_TPLeaf.z);   // fb/treepass
                else if (leaf) lin *= lerp(1.0h, tex.rgb / max((half)_LeafMean, .02h), .55h);
                else if (_Foliage2 > .5 && i.surface == 13u)
                {
                    bool birchBark = dot(i.vcolor.rgb, half3(.3h, .59h, .11h)) > .62h;
                    float2 buv = float2(((birchBark ? 1440.0 : 1344.0) + 2.0 + frac(i.uv.x) * 92.0) / 2048.0, (2.0 + frac(i.uv.y) * 1020.0) / 2048.0);
                    lin *= SAMPLE_TEXTURE2D_LOD(_LeavesTex, sampler_LeavesTex, buv, 2).rgb * 4.59h;
                }
                BakeOut o;
                o.c0 = half4(LinearToSRGB(saturate(lin)), 1);
                float3 n = normalize(i.n);
                half ao = _Foliage2 > .5 ? i.vcolor.a : 1.0h;
                o.c1 = half4((half2)(SE_OctEnc(n) * .5 + .5), leaf ? .5h + .5h * saturate(ao) : .25h, 1);
                return o;
            }
            ENDHLSL
        }
    }
}
