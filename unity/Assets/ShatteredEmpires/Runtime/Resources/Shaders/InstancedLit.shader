// Procedurally instanced lit geometry: units, building modules, trees, props, craters. Per-instance
// transform and colour come from a StructuredBuffer (one GPU upload per batch per change), drawn
// with Graphics.RenderMeshPrimitives. No GameObject per instance.
Shader "SE/InstancedLit"
{
    Properties
    {
        _Gloss ("Gloss", Range(0, 1)) = 0.1
        _Surface ("Surface", Float) = 0
        _Wind ("Wind", Float) = 0
        _Cull ("Cull", Float) = 2
        _LeavesTex ("Leafy branch cutout", 2D) = "white" {}
        _Skinned ("Skinned (bone animation texture)", Float) = 0
        _SE_UpperMask ("Upper-body bone mask (skinned blends)", Float) = 0
        _ZTest ("ZTest (forward pass; 4 = LessEqual, 8 = Always for map markers)", Float) = 4
        _KeepLens ("Never fade at the body cam's lens (unit materials)", Float) = 0
        _SE_Build ("Construction reveal (CityRenderer.Construction.cs build materials)", Float) = 0
        _SE_Wreck ("Burnt-out vehicle (WarzoneRenderer.UnitWrecks.cs wreck material: 2 blackened, 1 the first pass)", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull [_Cull]

        HLSLINCLUDE
        #include "SECommon.hlsl"
        #include "SESurfaces.hlsl"
        #include "SEMaterials.hlsl"   // artaudit 2026-12-23: the master-material library
        #include "SEBuildingBurn.hlsl"   // fb/buildingfire: the burning buildings near the view
        struct SEInstance
        {
            float4 row0;   // object-to-world 3x4 rows
            float4 row1;
            float4 row2;
            float4 color;  // rgb albedo, a = emission
        };
        StructuredBuffer<SEInstance> _Instances;
        // GPU culling (client-perf, Runtime/Rendering/GpuCulling.cs): an indirect draw reads its instances through the
        // visible-index list written by SECull.compute (x = 1: use it, y = this list's first element); otherwise id as is
        StructuredBuffer<uint> _SE_Visible;
        float4 _SE_VisibleParams;
        uint SE_InstanceIndex(uint id) { return _SE_VisibleParams.x > .5 ? _SE_Visible[(uint)_SE_VisibleParams.y + id] : id; }
        float4 _SE_ImageOffset;   // x: world-wrap image shift for this draw
        float _Gloss;
        float _Surface;
        float _Wind;
        TEXTURE2D(_LeavesTex); SAMPLER(sampler_LeavesTex);
        float _KeepLens;
        // fb/construct (CityRenderer.Construction.cs): on the build copies of the city materials, an instance colour alpha of
        // 1000 + raw * 128 + (clip + 2) carries a structure under construction: x the reveal height (clip, world y relative to
        // the instance origin, -2..14) and y how raw it still is (0..1, raw concrete and timber forms over the paint)
        float _SE_Build;
        // fb/terrainlook (2026-12-28, WarzoneRenderer.UnitWrecks.cs): 1 on the wreck material, a live vehicle model drawn burnt out
        float _SE_Wreck;
        float2 SE_BuildDecode(uint id, inout float4 c)
        {
            if (_SE_Build < .5 || c.a < 999) return float2(1e9, 0);
            float code = c.a - 1000, hi = floor(code / 16);
            c.a = 0;
            return float2(_Instances[SE_InstanceIndex(id)].row1.w + (code - hi * 16) - 2, saturate(hi / 8));
        }
        // bodycam3 (2026-12-23, GameBootstrap.BodyCamControl): _SE_FirstPerson is 1 while the body cam is open, and
        // _SE_BodyCamFill its ambient fill (0 otherwise; a camera on a hull or a helmet shows shadowed faces close up)
        float _SE_FirstPerson;
        float _SE_BodyCamFill;
        float _SE_Tactical;   // trailer pass 4: 0..1 the tactical-zoom team rim (-perf-off tactical)
        float _SE_Soldier2;   // trailer pass 4: close soldiers' material detail on (1) or off (-perf-off soldier2)

        // Skinned soldiers (tools/blender/build_soldiers.py): every vertex is rigid to one bone (uv0.x);
        // _SE_AnimTex row f holds, per bone, the 3x4 skinning matrix of baked frame f in three texels.
        // The instance colour's alpha carries 2 + frame (fractional frames interpolate).
        Texture2D<float4> _SE_AnimTex;
        float _Skinned;
        // bodycam3: with the body cam open, world geometry (walls, rubble, props; never the unit materials, _KeepLens, nor
        // skinned soldiers) within about a metre of the lens dithers away, so a mounted camera brushing a wall or a ruin sees
        // past it instead of into it; leaves within a few metres (the old InstancedLit foliage copy)
        // bodycam4: interleaved gradient noise, re-seeded every frame (Jimenez 2014): a fine, even dither with no visible
        // cells; frame to frame it shimmers instead of standing as a screen door, so a fading leaf or wall reads as a soft fade
        float SE_LensNoise(float2 pixel)
        {
            float2 p = floor(pixel) + 5.588238 * fmod(floor(_Time.y * 60), 64);
            return frac(52.9829189 * frac(dot(p, float2(.06711056, .00583715))));
        }
        void SE_LensClip(float3 positionWS, float4 positionCS)
        {
            if (_SE_FirstPerson < .5 || _KeepLens > .5 || _Skinned > .5) return;
            // bodycam4: only what is right at the lens (leaves within ~.5 m, solid by ~1.4 m; walls within ~15 cm, solid by ~60 cm)
            float2 r = _Wind > .5 ? float2(.02, .035) : float2(.006, .018);
            float k = smoothstep(0, 1, saturate((distance(positionWS, _WorldSpaceCameraPos) - r.x) / r.y));
            clip(k - SE_LensNoise(positionCS.xy) * .999 - .0005);
        }
        float3x4 SE_BoneMatrix(int bone, int frame)
        {
            int x = bone * 3;
            return float3x4(_SE_AnimTex.Load(int3(x, frame, 0)), _SE_AnimTex.Load(int3(x + 1, frame, 0)), _SE_AnimTex.Load(int3(x + 2, frame, 0)));
        }
        // Two-pose blends (docs/art/ANIMATION.md §4, 2026-12-12): when the instance colour's g is negative, r is the
        // tint packed as R8*65536 + G8*256 + B8, -g is 2 + frame B, and b is B's weight over the whole body (0..1) or,
        // as 2 + weight, over the upper-body bones only (_SE_UpperMask, from the bake). The legacy encoding is unchanged.
        float _SE_UpperMask;
        float3x4 SE_FrameMatrix(int bone, float frame)
        {
            int f0 = (int)floor(frame); float t = frame - f0;
            return SE_BoneMatrix(bone, f0) * (1 - t) + SE_BoneMatrix(bone, f0 + 1) * t;
        }
        // Smooth skinning (art, 2026-12-12, tools/blender/se_skin.py): uv0.y = 0 keeps the vertex rigid to bone uv0.x;
        // otherwise floor(uv0.y) - 1 is a second bone and frac(uv0.y) its weight (<= .5), blended linearly with the first.
        void SE_Skin(float frame, float2 bone, inout float3 p, inout float3 n)
        {
            float3x4 m = SE_FrameMatrix((int)(bone.x + .5), frame);
            if (bone.y >= 1)
            {
                float w2 = frac(bone.y);
                m = m * (1 - w2) + SE_FrameMatrix((int)bone.y - 1, frame) * w2;
            }
            p = mul(m, float4(p, 1));
            n = mul((float3x3)m, n);
        }
        float3x4 SE_PoseBlend(int b, float frameA, float frameB, float wb)
        {
            bool upperOnly = wb >= 1.5;
            float w = saturate(upperOnly ? wb - 2 : wb);
            if (upperOnly && ((((uint)(_SE_UpperMask + .5)) >> (uint)b) & 1u) == 0u) w = 0;
            float3x4 m = SE_FrameMatrix(b, frameA);
            if (w > 0) m = m * (1 - w) + SE_FrameMatrix(b, frameB) * w;
            return m;
        }
        void SE_SkinBlend(float frameA, float frameB, float wb, float2 bone, inout float3 p, inout float3 n)
        {
            float3x4 m = SE_PoseBlend((int)(bone.x + .5), frameA, frameB, wb);
            if (bone.y >= 1)
            {
                float w2 = frac(bone.y);
                m = m * (1 - w2) + SE_PoseBlend((int)bone.y - 1, frameA, frameB, wb) * w2;
            }
            p = mul(m, float4(p, 1));
            n = mul((float3x3)m, n);
        }

        // Per-man variety (art 2026-12-13, docs/art/ANIMATION.md §4b, tools/blender/se_soldier.py VARIANT). The seed is the
        // man's height-to-build ratio, which AddRigged snaps to 1/2000 steps, so it is stable under any rotation and needs no
        // extra instance data. A skinned vertex's colour alpha below 1 carries a code = mode * 32 + bit: mode 0 shows the
        // part when the bit is set, 1 hides it, 2 turns the uniform to skin (rolled sleeves), 3 stubble, 4 alternate kit
        // colour. A hidden part collapses to its bone's origin (zero-area triangles).
        uint SE_Hash(uint h) { h = h * 747796405u + 2891336453u; h = ((h >> ((h >> 28u) + 4u)) ^ h) * 277803737u; return (h >> 22u) ^ h; }
        uint SE_ManSeed(uint id)
        {
            SEInstance inst = _Instances[SE_InstanceIndex(id)];
            float sx = length(float3(inst.row0.x, inst.row1.x, inst.row2.x)), sy = length(float3(inst.row0.y, inst.row1.y, inst.row2.y));
            return SE_Hash((uint)floor(sy / max(sx, 1e-6) * 2000.0));
        }
        float SE_ManRandom(uint seed, uint k) { return (SE_Hash(seed + k * 2654435769u) & 65535u) / 65536.0; }
        // odds of each bit: no glasses (hide), goggles, rolled sleeves, grenade pouches, no bedroll (hide), stubble, scarf,
        // no knee pads (hide), ranger-green pouches
        static const float SE_VariantOdds[9] = { .6, .35, .35, .5, .4, .45, .3, .2, .4 };
        // returns the mode (0-4, 7 = no code) and whether its bit is set for this man; collapses hidden parts
        uint SE_Variant(uint id, float alpha, inout float3 positionOS, out bool on, out uint seed)
        {
            on = false; seed = 0;
            if (_Skinned < .5 || alpha > .998) return 7u;
            uint code = (uint)(alpha * 255 + .5), mode = code >> 5, bit = code & 31u;
            seed = SE_ManSeed(id);
            on = SE_ManRandom(seed, bit + 1u) < SE_VariantOdds[min(bit, 8u)];
            if (mode == 0u && !on || mode == 1u && on) positionOS = 0;
            return mode;
        }

        void SE_InstanceTransform(uint id, float3 positionOS, float3 normalOS, float2 uv, out float3 positionWS, out float3 normalWS, out float4 color)
        {
            SEInstance inst = _Instances[SE_InstanceIndex(id)];
            float4 instanceColor = inst.color;
            if (_Skinned > .5 && instanceColor.a >= 1.5)
            {
                if (instanceColor.g < 0)
                {
                    uint packed = (uint)(instanceColor.r + .5);
                    SE_SkinBlend(instanceColor.a - 2, -instanceColor.g - 2, instanceColor.b, uv, positionOS, normalOS);
                    instanceColor.rgb = float3((packed >> 16) & 255u, (packed >> 8) & 255u, packed & 255u) / 255.0;
                }
                else SE_Skin(instanceColor.a - 2, uv, positionOS, normalOS);
                instanceColor.a = 0;
            }
            float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
            positionWS = mul(m, float4(positionOS, 1.0)) + float3(_SE_ImageOffset.x, 0, 0);
            if (_Wind > 0.5)
            {
                float h = max(0.0, positionOS.y);
                float phase = dot(float2(inst.row0.w, inst.row2.w), float2(.74, 1.21));
                float2 wind = _SE_Wind.xy / max(.15, length(_SE_Wind.xy));
                // gust fronts (weather pass, 2026-12-12): bands of stronger wind roll downwind across the field, so
                // neighbouring trees bow together and the wave visibly travels; their strength follows the eased gust
                // (_SE_Wind.w, stronger in storms)
                float along = dot(positionWS.xz, wind);
                float front = .5 + .5 * sin(along * .32 - _Time.y * (1.1 + min(_SE_Wind.z, 3) * .45) + sin(dot(positionWS.xz, float2(-wind.y, wind.x)) * .11) * 1.7);
                front *= front;
                float gust = (.5 + .45 * sin(_Time.y * .63 + phase * .37)) * .55 + front * lerp(.35, 1.25, saturate(_SE_Wind.w));
                float sway = sin(_Time.y * 1.8 + phase) * .7 + sin(_Time.y * 3.7 + phase * 1.43) * .3;
                float weight = _Wind > 1.5 ? h * .9 : h * h;
                float bend = weight * (.006 + min(_SE_Wind.z, 3) * .012) * (gust + sway * .36);
                positionWS.xz += bend * wind;
            }
            // non-uniform scale: normals use the inverse transpose of the 3x3 part, which is the
            // cofactor matrix (rows r1×r2, r2×r0, r0×r1) up to the determinant's scale
            float3x3 m3 = (float3x3)m;
            float3x3 cof = float3x3(cross(m3[1], m3[2]), cross(m3[2], m3[0]), cross(m3[0], m3[1]));
            float3 transformedNormal = mul(cof, normalOS);
            normalWS = transformedNormal * rsqrt(max(dot(transformedNormal, transformedNormal), 1e-12));
            if (_Wind > 1.5) normalWS = normalize(lerp(normalWS, float3(0, 1, 0), .65));
            color = instanceColor;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            AlphaToMask On
            ZTest [_ZTest]
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fog

            // Texture atlas (art, 2026-12-12; ModelLibrary SEM2, tools/blender/se_atlas.py): uv1.y = layer + 1 of the global
            // _SE_UnitAtlas array (0 = the vertex-colour path, every SEM1 model), uv2 = atlas coordinates. RGB is the baked
            // albedo in vertex-colour space (paint, camouflage, AO, grime, wear, stencils); A is the team mask, where the
            // instance colour (the team colour for atlas models) multiplies the paint. The vertex colour still multiplies.
            TEXTURE2D_ARRAY(_SE_UnitAtlas); SAMPLER(sampler_SE_UnitAtlas);
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; float2 uv : TEXCOORD0; float2 surface : TEXCOORD1; float2 atlasUV : TEXCOORD2; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;
                float fogCoord : TEXCOORD3;
                float3 materialPos : TEXCOORD4;
                half3 materialNormal : TEXCOORD5;
                nointerpolation uint surface : TEXCOORD6;
                float2 uv : TEXCOORD7;
                float2 atlasUV : TEXCOORD8;
                nointerpolation half4 team : TEXCOORD9;   // rgb team colour, a = atlas layer + 1 (0: no atlas)
                nointerpolation float atlasTile : TEXCOORD10;   // tiling mode: tile index of a 4 x 4 grid, -1 = unique UVs
                nointerpolation half4 fireI : TEXCOORD11;   // visfix: vegetation fire state at the instance's root (one per tree)
                nointerpolation float2 build : TEXCOORD12;   // fb/construct: reveal height (world y), rawness (SE_BuildDecode)
            };

            Varyings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                Varyings o;
                float3 p, n; float4 c;
                bool varOn; uint seed;
                uint varMode = SE_Variant(instanceID, v.vcolor.a, v.positionOS, varOn, seed);
                SE_InstanceTransform(instanceID, v.positionOS, v.normalOS, v.uv, p, n, c);
                // Tread scrolling hook (world round 3, art request): an instance whose colour alpha is -1 or below carries
                // its track travel, travel = -(a + 1) in model units (emission 0). Tread faces (surface 14, the tread band)
                // scroll their link pattern by it along uv.y (model units along the run). Send travel modulo a multiple of
                // the link pitch (.045), e.g. 7.2, to keep float precision.
                float treadTravel = 0;
                if (c.a <= -1) { treadTravel = -c.a - 1; c.a = 0; }
                o.build = SE_BuildDecode(instanceID, c);
                o.positionWS = p;
                o.normalWS = n;
                // visfix follow-up (2026-12-19): the fire state is read once per tree at its root. Sampled per pixel, the
                // hex-sized texels of _SE_FireTex cut a crown on a hex border into square tan and black blocks.
                o.fireI = 0;
                if (_Wind > .5)
                {
                    SEInstance fi = _Instances[SE_InstanceIndex(instanceID)];
                    o.fireI = (half4)SE_FireOwn(float3(fi.row0.w + _SE_ImageOffset.x, fi.row1.w, fi.row2.w));
                    // blightatmo: r (the fire's ash, unused by trees) carries the Mire's corruption at the root (SECommon SE_CorruptionOwn)
                    o.fireI.r = (half)SE_CorruptionOwn(float3(fi.row0.w + _SE_ImageOffset.x, fi.row1.w, fi.row2.w));
                    o.fireI.a = SE_FieldChar(float3(fi.row0.w + _SE_ImageOffset.x, fi.row1.w, fi.row2.w), o.fireI.a);   // fb/firelook checkpoint 2b: charred as the front passes
                }
                // vertex colour tints parts of a mesh (windows, tracks, roofs); white keeps the instance colour
                // Bark keeps its own warm albedo rather than inheriting a green canopy tint.
                half3 tint = v.surface.x == 13 || _Wind > .5 && v.vcolor.r > v.vcolor.g * 1.15 ? half3(1, 1, 1) : c.rgb;
                // atlas vertices: the paint comes from the atlas, the instance colour only reaches the team-masked texels
                bool atlas = v.surface.y > .5;
                o.team = half4(c.rgb, atlas ? (half)v.surface.y : 0);
                o.atlasUV = v.atlasUV;
                // tiling mode (art 2026-12-12, for buildings): an atlas vertex with uv0.y <= -1 repeats tile (-uv0.y - 1) of
                // its layer, a 4 x 4 grid of 256 px tiles (8 px gutters), at atlasUV in repeats; uv0 is free on unskinned models
                o.atlasTile = atlas && _Skinned < .5 && v.uv.y < -.5 ? -v.uv.y - 1 : -1;
                if (atlas) tint = half3(1, 1, 1);
                o.color = half4(tint * v.vcolor.rgb, c.a * v.vcolor.a);
                if (varMode != 7u || _Skinned > .5 && atlas && c.a <= 0)
                {
                    // per-man look on skinned soldiers: skin tone, uniform wear and camouflage placement, variant parts
                    if (varMode == 7u) seed = SE_ManSeed(instanceID);
                    float r = SE_ManRandom(seed, 20u);
                    half3 tone = r < .22 ? half3(1.07h, 1.07h, 1.09h) : r < .42 ? half3(1, 1, 1) : r < .6 ? half3(.9h, .85h, .8h)
                        : r < .76 ? half3(.76h, .69h, .62h) : r < .9 ? half3(.56h, .48h, .42h) : half3(.4h, .33h, .29h);
                    if (v.surface.x == 13) o.color.rgb *= tone;
                    if (varMode == 2u && varOn)
                    {
                        // rolled sleeve: bare forearm (the baked uniform AO kept, skin colour, skin material)
                        o.color.rgb = half3(.80h, .62h, .48h) * tone * saturate(v.vcolor.r / .93h);
                        atlas = false; o.team.a = 0; v.surface.x = 13;
                    }
                    else if (varMode == 3u && varOn) o.color.rgb *= half3(.78h, .74h, .72h);
                    else if (varMode == 4u && varOn) o.color.rgb *= half3(.66h, .8h, .8h);
                    if (atlas && v.atlasUV.x < .5)
                    {
                        // the uniform: faded or fresh, the camouflage mirrored and moved per man
                        o.color.rgb *= (half)(.9 + .17 * SE_ManRandom(seed, 21u));
                        if (SE_ManRandom(seed, 22u) < .5) o.atlasUV.x = .5 - o.atlasUV.x;
                        if (SE_ManRandom(seed, 23u) < .5) o.atlasUV.y += .5;
                    }
                }
                o.positionCS = TransformWorldToHClip(p);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                SEInstance inst = _Instances[SE_InstanceIndex(instanceID)];
                float3 s = float3(length(float3(inst.row0.x, inst.row1.x, inst.row2.x)),
                    length(float3(inst.row0.y, inst.row1.y, inst.row2.y)), length(float3(inst.row0.z, inst.row1.z, inst.row2.z)));
                o.materialPos = v.positionOS * s;
                o.materialNormal = v.normalOS;
                o.surface = (uint)max(v.surface.x, _Surface);
                o.uv = v.uv;
                if (o.surface == 14u) o.uv.y += treadTravel;
                return o;
            }

            half4 frag(Varyings i, FRONT_FACE_TYPE face : FRONT_FACE_SEMANTIC) : SV_Target
            {
                SE_LensClip(i.positionWS, i.positionCS);
                float buildBelow = i.build.x - i.positionWS.y;   // fb/construct: how far under the working edge (1e9 off)
                clip(buildBelow);
                float3 suppliedNormal = i.normalWS;
                half3 n = suppliedNormal * rsqrt(max(dot(suppliedNormal, suppliedNormal), 1e-8));
                bool buildInside = _SE_Build > .5 && !IS_FRONT_VFACE(face, true, false);
                if (buildInside) n = -n;   // the inside of an unfinished wall
                half3 albedo = i.color.rgb;
                half photoVariation = 1.0h;
                half smoothness = _Gloss;
                half coverage = 1;
                bool atlased = i.team.a > .5h;
                // 2026-12-19: burning woods char (GroundField _SE_FireTex: a = char 0..1 while the hex burns, g = blaze)
                half4 fireV = 0;
                if (_Wind > .5) fireV = i.fireI;
                if (atlased)
                {
                    half4 paint;
                    if (i.atlasTile >= 0)
                    {
                        // repeat inside the tile's inner 240 px; gradients from the unwrapped coordinates (no seam at the wrap)
                        float t = floor(i.atlasTile + .5);
                        float2 cell = float2(fmod(t, 4), floor(t / 4));
                        const float inner = 240.0 / 1024.0, gutter = 8.0 / 1024.0;
                        float2 uvT = cell * .25 + gutter + frac(i.atlasUV) * inner;
                        paint = SAMPLE_TEXTURE2D_ARRAY_GRAD(_SE_UnitAtlas, sampler_SE_UnitAtlas, uvT, i.team.a - 1,
                            ddx(i.atlasUV) * inner, ddy(i.atlasUV) * inner);
                    }
                    else paint = SAMPLE_TEXTURE2D_ARRAY(_SE_UnitAtlas, sampler_SE_UnitAtlas, i.atlasUV, i.team.a - 1);
                    albedo *= paint.rgb * (_SE_Wreck > .5 ? half3(1, 1, 1) : lerp(half3(1, 1, 1), i.team.rgb, paint.a));   // a wreck's markings burnt off too
                }
                if (i.surface == 12u)
                {
                    half4 leaf = SAMPLE_TEXTURE2D(_LeavesTex, sampler_LeavesTex, i.uv);
                    clip(leaf.a - .35h - fireV.a * .3h - fireV.r * .12h);   // a charring crown thins out (and a dying one, blightatmo)
                    coverage = leaf.a;
                    albedo *= .72h + saturate(leaf.rgb) * 1.15h;
                }
                else if (i.surface == 13u) smoothness = .14h;
                else if (i.surface == 14u)
                {
                    // tread band (world round 3): steel links with raised grousers and pins, scrolling with the track
                    // travel (vert); the grouser tops are worn bright, the gaps hold dirt. Mip-safe: the pattern fades to
                    // its mean once a link is under about two pixels.
                    float pitch = .045;
                    float ph = frac(i.uv.y / pitch);
                    float blur = saturate(fwidth(i.uv.y) / pitch * 1.5);
                    half grouser = (half)lerp(smoothstep(.02, .10, ph) * (1 - smoothstep(.46, .56, ph)), .5, blur);
                    half pin = (half)((1 - smoothstep(.0, .05, abs(ph - .78))) * (1 - blur));
                    albedo *= lerp(.50h, 1.05h, grouser) * (1.0h - pin * .3h);
                    smoothness = lerp(.06h, .30h, grouser);
                    n = SE_Relief(i.positionWS, n, grouser, .0005h);
                }
                else if (i.surface == 6u || i.surface == 8u)
                {
                    half2 material = SE_UnitMaterial(i.materialPos,i.materialNormal,i.surface);
                    albedo *= clamp(.88h + material.x * .65h,.88h,1.15h);
                    smoothness = lerp(.025h,.24h,1.0h - material.y);
                    n = SE_Relief(i.positionWS,n,material.x,i.surface == 8u ? .000035h : .00012h);
                }
                // artaudit 2026-12-23: wood (surface 15, the master-material library) has procedural grain, no surface map layer
                else if (i.surface == SE_SURFACE_WOOD) SE_MasterWood(i.materialPos, i.materialNormal, albedo, smoothness);
                // fb/fxweak: broken brick rubble (surface 16, no surface map layer)
                else if (i.surface == SE_SURFACE_BRICKRUBBLE) { half relief; SE_BrickRubble(i.materialPos, i.materialNormal, albedo, smoothness, relief); n = SE_Relief(i.positionWS, n, relief, .0006h); }
                else if (i.surface != 0u)
                {
                    half4 surface = SE_Surface(i.materialPos, i.materialNormal, i.surface);
                    smoothness = surface.b;
                    if (SE_HasPhoto(i.surface))
                    {
                        half3 photo = SE_Architecture(i.materialPos, i.materialNormal, i.surface);
                        half luminance = dot(photo, half3(.25h, .60h, .15h));
                        half average = i.surface == 1u ? .32h : i.surface == 2u ? .13h : i.surface == 3u ? .25h : .15h;
                        photoVariation = clamp(luminance / average, i.surface == 2u ? .60h : .82h, i.surface == 2u ? 1.42h : 1.20h);
                        n = SE_Relief(i.positionWS, n, luminance, i.surface == 2u ? .0007h : .0003h);
                    }
                    else
                    {
                        albedo *= (0.58h + surface.r * 0.53h) * (1.0h - surface.a * 0.15h);
                        n = SE_Relief(i.positionWS, n, surface.g, i.surface == 8u ? .00035h : .0015h);
                    }
                }
                // trailer pass 4 (user: "close soldiers look toy-like"): within ~20 m of the lens a soldier's cloth takes the
                // fabric photo at a finer weave with real relief and a dead-matte response, webbing and gloves alike; skin a soft
                // sheen with a faint warmth; hard kit (helmet shells, plates) goes matte. Faded out by distance and skipped past it,
                // so at tactical and strategic zoom it costs one branch.
                UNITY_BRANCH if (_Skinned > .5 && _SE_Soldier2 > .5)
                {
                    float vd = distance(i.positionWS, _WorldSpaceCameraPos);
                    half k = (half)saturate(1.4 - vd * 1.6);
                    UNITY_BRANCH if (k > .001h)
                    {
                        if (i.surface == 8u)
                        {
                            half2 m2 = SE_UnitMaterial(i.materialPos * 2.6, i.materialNormal, 8u);
                            albedo *= lerp(1.0h, .84h + m2.x * .36h, k);
                            smoothness = lerp(smoothness, .02h + m2.y * .04h, k);
                            n = SE_Relief(i.positionWS, n, m2.x, .00011h * k);
                        }
                        else if (i.surface == 13u)
                        {
                            smoothness = lerp(smoothness, .3h, k);
                            albedo *= lerp(half3(1, 1, 1), half3(1.05h, .99h, .95h), k);
                        }
                        else if (i.surface == 6u) smoothness = lerp(smoothness, .07h, k);
                        else if (i.surface == 7u) smoothness = lerp(smoothness, .05h, k);
                    }
                }
                bool vegetation = _Wind > .5;
                if (vegetation) smoothness = 0;
                // artaudit 2026-12-23: one lighting response and wear per material class for every world asset (SEMaterials.hlsl)
                else SE_MasterMaterial(i.surface == SE_SURFACE_BRICKRUBBLE ? 2u : i.surface, i.materialPos, i.positionWS, n, albedo, smoothness);
                UNITY_BRANCH if (_SE_Build > .5 && i.build.x < 1e8)
                {
                    // fb/construct: raw structure under its paint, timber formwork boards at the working edge, a dark wet pour line
                    // along it and dim, unfinished insides (CityRenderer.Construction.cs)
                    half raw = (half)i.build.y;
                    half grain = (half)(.92 + .08 * sin(i.positionWS.x * 900.0 + i.positionWS.z * 700.0 + sin(i.positionWS.y * 2100.0)));
                    albedo = lerp(albedo, half3(.60h, .59h, .56h) * grain * (.85h + .15h * saturate(albedo.r + albedo.g)), raw * .6h);
                    bool wall = abs(suppliedNormal.y) < .6 * length(suppliedNormal);
                    if (raw > .01h && buildBelow < .022 && !wall) albedo *= .82h;   // the top of the pour: wet
                    if (raw > .01h && buildBelow < .022 && wall)
                    {
                        float plank = frac(i.positionWS.y / .0055);
                        half seam = (half)smoothstep(.0, .12, plank) * (half)(1 - smoothstep(.88, 1.0, plank));
                        albedo = lerp(albedo, half3(.55h, .43h, .29h) * (.72h + .28h * seam) * grain, saturate(raw * 2.0h));
                        smoothness = .05h;
                    }
                    if (buildBelow < .0025) albedo *= .55h;
                    if (buildInside) albedo *= .4h;
                }
                // fb/terrainlook: a burnt-out vehicle from its live model. The paint is gone to soot and rust in patches (two
                // noise scales over the hull, in its own space so the pattern stays on the wreck), grey ash lies on the upper
                // faces, and a little faded paint survives low down where the fire did not reach; matte. The instance colour
                // carries how charred it is (the vertex tint of non-atlas parts is replaced, so it multiplies once).
                half wreckGlow = 0;
                UNITY_BRANCH if (_SE_Wreck > 1.5)
                {
                    // fb/wrecks (2026-12-28; user: a wreck must never be mistaken for a working vehicle): blackened metal, not
                    // the camouflage-sized soot and rust blobs of the first pass, which read as paint. Soot over the upper hull,
                    // streaking down its sides from the hatches and decks; rust-orange where the fire cooked the paint off
                    // (patches on the sides and low down); grey ash on the decks; nothing of the paint, light panels or markings
                    // left. The instance colour's alpha carries the heat (1 burning, about .35 smouldering): glowing patches low
                    // in the hull, flickering (added after the lighting).
                    float3 mp = i.materialPos * 34.0;
                    half nA = (half)SE_CloudNoise(mp.xz + mp.y * float2(.7, -.4));
                    half nB = (half)SE_CloudNoise(mp.zy * 2.3 + mp.x * float2(.3, .6) + 7.1);
                    half nC = (half)SE_CloudNoise(mp.xy * 6.1 + mp.z * float2(-.5, .4) + 3.3);
                    half hgt = saturate((half)i.materialPos.y / .12h);
                    half streak = (half)SE_CloudNoise(float2((i.materialPos.x + i.materialPos.z) * 70.0, i.materialPos.y * 9.0) + 5.7);
                    half side = 1.0h - saturate(abs(n.y) * 1.4h);
                    half3 soot = half3(.070h, .064h, .058h) * (.75h + nC * .6h);   // (sRGB-valued, as every albedo here)
                    half3 rust = lerp(half3(.27h, .125h, .055h), half3(.46h, .22h, .08h), nC);
                    half rustK = smoothstep(.38h, .62h, nA * .4h + nB * .3h + nC * .3h) * (.4h + side * .6h) * (1.0h - smoothstep(.5h, .95h, hgt) * .65h);
                    rustK *= 1.0h - smoothstep(.45h, .8h, streak) * side;   // soot streaks run down through the rust
                    half3 burnt = lerp(soot, rust, rustK);
                    half up = saturate(n.y);
                    burnt = lerp(burnt, half3(.36h, .345h, .33h) * (.8h + nC * .4h), up * up * smoothstep(.5h, .78h, nB) * .55h);
                    albedo = burnt * i.team.rgb;
                    smoothness = .02h;
                    half heat = saturate((half)i.color.a);
                    UNITY_BRANCH if (heat > .01h)
                    {
                        half flick = .6h + .4h * (half)sin(_Time.y * 5.3 + i.positionWS.x * 40.0 + i.positionWS.z * 31.0 + nA * 6.0);
                        // fb/firelook: sparser, smaller (broad bands of glow striped the hull like planks)
                        wreckGlow = heat * smoothstep(.7h, .86h, nA * .5h + nC * .5h) * (1.0h - hgt * .75h) * flick * .75h;
                    }
                }
                else if (_SE_Wreck > .5)
                {
                    float3 mp = i.materialPos * 34.0;
                    half nA = (half)SE_CloudNoise(mp.xz + mp.y * float2(.7, -.4));
                    half nB = (half)SE_CloudNoise(mp.zy * 2.3 + mp.x * float2(.3, .6) + 7.1);
                    half nC = (half)SE_CloudNoise(mp.xy * 6.1 + mp.z * float2(-.5, .4) + 3.3);
                    half lum = dot(albedo, half3(.30h, .59h, .11h));
                    half3 soot = half3(.032h, .029h, .026h) * (.8h + nC * .5h);
                    half3 rust = half3(.17h, .085h, .042h) * (.72h + nC * .56h);
                    half3 burnt = lerp(soot, rust, smoothstep(.38h, .70h, nA * .7h + nB * .3h));
                    half up = saturate(n.y);
                    burnt = lerp(burnt, half3(.20h, .19h, .18h) * (.85h + nC * .3h), up * up * smoothstep(.42h, .72h, nB) * .7h);
                    half low = 1.0h - saturate((half)i.materialPos.y / .045h);
                    half3 faded = lerp(half3(lum, lum, lum), albedo, .4h) * .62h;
                    albedo = lerp(burnt, faded, low * smoothstep(.45h, .75h, nB) * .65h) * i.team.rgb;
                    smoothness = .03h;
                }
                // fb/firelook (2026-12-29, redirect C: the burning object itself burns): a building, prop or hull standing in a
                // fire (the fire light map's raw strength here, SE_FireHeat: it falls off from each fire's seat, so the burn
                // spreads out from where the fire is as it grows) chars to charcoal in ragged patches and soot streaks, and
                // its windows glow deep orange from the fire inside. Spatial, from the live fires: no per-object material or
                // state. Off with -perf-off burnfront.
                half burnGlow = 0;
                half3 burnTint = half3(1.0h, .26h, .035h);
                half breachLit = 0;   // fb/buildingfire: a roof hole's fire lighting the tiles round it (as light, on the albedo)
                half ownLit = 0;      // fb/buildingfire: a burning building's walls lit by its own fire (night)
                // fb/buildingfire (2026-12-29, item 6): a building with a fire record (EffectsRenderer.BurnSurface.cs) burns from
                // the window its fire started in: the char front spreads from there over the fire's life (broad patches by a
                // low-frequency noise threshold in the model's own space, a scorched-brown margin ahead of it, no thin bands
                // left between patches to catch the fire light), and the windows of the rooms the fire has reached go dark and
                // glow a deep orange from inside, brightest on the upper floors, with a slow beat and the fire moving behind
                // them. Their city light goes out. Off with -perf-off bldsurface (then the fire light's burn below, as before).
                half cityEmit = 1;
                SEBldBurn bb;
                bb.charField = -1; bb.glow = 0; bb.upper = 0; bb.heat = 0; bb.near = 0; bb.breach = 9; bb.fade = 0;
                UNITY_BRANCH if (!vegetation && _Skinned < .5 && _SE_Wreck < .5 && _SE_BldBurnCount > .5)
                {
                    bb = SE_BldBurn(i.positionWS);
                    UNITY_BRANCH if (bb.near > .5h)
                    {
                        float3 mp = i.materialPos;
                        half bn = (half)SE_CloudNoise(mp.xz * 3.2 + mp.y * float2(1.3, -.9)) * .65h + (half)SE_CloudNoise(mp.zy * 7.5 + mp.x * float2(.6, 1.1) + 4.1) * .35h;
                        // fb/buildingfire rework (the review: a gutted block read evenly black, then glowing vein lines): the char
                        // never covers a whole building. Broad patches by a low-frequency noise (the fire's reach only biases
                        // them, capped, so unburnt facade stays between them, more of it low down and far from the origin); the
                        // char darkens the building's own surface (its panels, bricks and frames still read through it) toward a
                        // sooty brown-black, pale grey ash on the roofs; a scorched-brown margin round each patch. No cracks or
                        // lines: the only glow on the walls is a few small ember spots in the deepest char while it burns.
                        half reachK = (half)min(saturate(bb.charField), .42h);   // (.62, then .5, left a gutted block one even black)
                        half climb = (bb.upper - .5h) * .12h;   // the fire climbs: the upper floors char first
                        // (the review: walls and roof one even black, and a hard arc where the char stopped) about half of the
                        // building's surface chars even near the fire's seat, patchy, and the patches thin out raggedly toward the
                        // edge of the burn (bb.fade) rather than stopping at a circle
                        // (photos of burning houses: even fully involved, most of a wall keeps its paint; it chars round the
                        // flames, the frames and over the openings, SootStreak) the walls char less than the roof
                        half roof = saturate(n.y * 1.4h - .3h);
                        half burn = reachK * .5h + (bn - .5h) * 1.1h + climb - (1.0h - bb.fade) * .75h - (1.0h - roof) * .08h;
                        half charK = smoothstep(.12h, .42h, burn);
                        half stain = smoothstep(-.12h, .12h, burn) * (1.0h - charK);
                        albedo = lerp(albedo, albedo * half3(.55h, .47h, .4h), stain * .55h);
                        half ashN = (half)SE_CloudNoise(mp.xz * 6.0 + mp.y * float2(2.3, -1.9) + 7.7);
                        half3 sooty = albedo * half3(.3h, .27h, .24h) + half3(.02h, .017h, .015h);
                        half3 ash = half3(.36h, .35h, .33h) * (.8h + .4h * bn);
                        // (the review: the front building's walls and roof one even black) real char is uneven: the deepest soot
                        // near where the fire started and over the openings (SootStreak), further off heat-browned and rusted
                        // patches and pale grey ash, on the walls as well as the roof
                        half deep = saturate(bb.charField * 1.8h);
                        half rustN = (half)SE_CloudNoise(mp.xz * 4.1 + mp.y * float2(-1.4, 2.2) + 2.9);
                        half3 rust = half3(.25h, .13h, .065h) * (.8h + .4h * bn);
                        half3 charCol = lerp(sooty, rust, smoothstep(.55h, .8h, rustN) * (1.0h - deep) * .55h);
                        half ashK = roof * smoothstep(.45h, .75h, ashN) * .8h + (1.0h - roof) * smoothstep(.5h, .8h, ashN) * .45h;
                        charCol = lerp(charCol, ash * 1.2h, ashK * (1.0h - deep * .5h) * (_SE_BldInteriorOff < .5 ? 1.0h : 0));
                        albedo = lerp(albedo, charCol, charK);
                        smoothness *= 1.0h - charK;
                        half emberN = (half)SE_CloudNoise(mp.xz * 19.0 + mp.y * float2(-3.1, 2.7) + 1.3);
                        half slowE = .6h + .4h * (half)sin(_Time.y * (.9 + 1.3 * frac(emberN * 13.0)) + bn * 9.0);
                        burnGlow += (_SE_BldInteriorOff < .5 ? 1.0h : 0) * smoothstep(.45h, .65h, burn) * smoothstep(.83h, .93h, emberN) * bb.heat * slowE * .45h;
                        // (the review: a roof flame lay on the slope like a sticker) the hole it burns through, under the flames:
                        // ragged (its edge wanders .75-1.25 of its radius), near-black inside with the fire showing only in a few
                        // gaps between the fallen boards, a thin broken rim of burning board ends, a charred margin, and the tiles
                        // just round it lit by the fire (breachLit, as light on the albedo). (rework7: a glowing hole and its light
                        // out to 2.5 radii read as a soft orange disc painted on the roof)
                        UNITY_BRANCH if (bb.breach < 2.0h)
                        {
                            half roofK = saturate(n.y * 2.5h - .5h);
                            // (rework8: a smooth black blot with an orange halo) its edge torn at two scales, the debris inside
                            // not one black, the rim a few short glowing ends, the margin charred unevenly, and its light on the
                            // tiles a broken flicker close round it, faint by day (the sun drowns it)
                            half rag = (half)SE_CloudNoise(mp.xz * 11.0 + mp.y * float2(1.7, -2.3) + 9.1);
                            half rag2 = (half)SE_CloudNoise(mp.xz * 37.0 + mp.y * float2(-1.1, 2.9) + 1.7);
                            half dd = bb.breach / (.72h + .5h * rag + .24h * (rag2 - .5h));
                            half hole = (1.0h - smoothstep(.9h, .97h, dd)) * roofK;
                            half rimN = (half)SE_CloudNoise(mp.xz * 27.0 + mp.y * float2(-2.1, 1.3) + 3.3);
                            half rim = smoothstep(.86h, .96h, dd) * (1.0h - smoothstep(.97h, 1.05h, dd)) * roofK * smoothstep(.5h, .75h, rimN);
                            half scorch = (1.0h - smoothstep(.95h, 1.2h + .5h * rag2, dd)) * roofK;
                            albedo = lerp(albedo, albedo * half3(.3h, .26h, .23h) + half3(.012h, .01h, .008h), scorch * .85h);
                            albedo = lerp(albedo, half3(.03h, .024h, .02h) * (.6h + .8h * rag2), hole);
                            smoothness *= 1.0h - scorch;
                            // (rework8 review: the glow in the gaps read as big smooth tan blobs, peach at night) only small embers show
                            // between the fallen boards, clustered where they lie thinnest; the fire itself is the flamelets above
                            half gap = (half)SE_CloudNoise(mp.xz * 88.0 + float2(_Time.y * .04, -_Time.y * .06) + 5.5);
                            half gapL = (half)SE_CloudNoise(mp.xz * 23.0 + mp.y * float2(.9, -1.3) + 2.2);
                            half flickB = .75h + .25h * (half)sin(_Time.y * 2.1 + rag * 11.0);
                            burnGlow += bb.heat * (hole * smoothstep(.74h, .9h, gap) * smoothstep(.45h, .7h, gapL) * .4h * flickB + rim * .4h * (.8h + .2h * flickB));
                            burnTint = lerp(burnTint, half3(1.0h, .28h, .045h), hole);
                            breachLit = bb.heat * roofK * (1.0h - hole) * saturate(1.0h - (dd - .95h) / .35h) * smoothstep(.3h, .7h, rimN)
                                * (half)lerp(.2, 1.0, saturate(_SE_BurnFront.w));
                        }
                        // slow: ~.3 Hz and ~.13 Hz swells (a room fire's beat behind a window, not a flicker)
                        half beat = .78h + .14h * (half)sin(_Time.y * 1.9 + mp.x * 5.0 + mp.z * 3.0) + .08h * (half)sin(_Time.y * .83 + mp.y * 7.0);
                        half lit = bb.glow;
                        cityEmit = 1.0h - saturate(lit * 3.0h + charK);
                        // (rework10 night review: the walls round a burning building's own flames stayed nearly unlit) its fire lights
                        // it: brightest round the rooms on fire and the upper floors the flames pour from, at the rooms' slow beat, less
                        // on the soot; only in the dark (by day the sun drowns it); as light on the surface, not a tint
                        ownLit = lit * (.45h + .55h * bb.upper) * beat * (1.0h - charK * .45h) * (half)saturate(_SE_BurnFront.w) * (i.surface == 9u ? 0.0h : 1.0h);
                        if (i.surface == 9u)
                        {
                            albedo *= lerp(1.0h, .08h, saturate(lit * 2.0h + charK));   // the glass goes dark; the light is the fire inside
                            // the room behind: fire rolling along the ceiling (brighter, moving slowly up and across), darker
                            // smoke-filled pockets, each window on its own slow swell (world-space cells a window wide)
                            float3 wp = i.positionWS;
                            half inner = (half)SE_CloudNoise(float2(wp.x + wp.z, wp.y) * 140.0 + float2(_Time.y * .12, -_Time.y * .3));
                            half pocket = (half)SE_CloudNoise(float2(wp.x - wp.z, wp.y) * 60.0 + float2(3.7, -_Time.y * .17));
                            float3 cell = floor(wp * 30.0);
                            half own = (half)frac(sin(dot(cell, float3(12.9898, 78.233, 37.719))) * 43758.5453);
                            half swell = .65h + .35h * (half)sin(_Time.y * (.5 + own * .7) + own * 40.0);
                            half upright = saturate(1.0h - abs(n.y) * 2.4h);   // not the skylights, nor the glass on a roof slope (a glowing line along the ridge)
                            // (held well under the clip: a bright one read as a flat pale-peach rectangle; each window its own
                            // strength, some only a dull red behind the smoke; up close the room behind it, BurnWindow, covers it)
                            half winK = .3h + .7h * own * own;
                            burnGlow = lit * upright * (.4h + .6h * bb.upper) * beat * swell * winK * (.6h + .5h * inner) * (.6h + .4h * smoothstep(.2h, .8h, pocket)) * 1.05h;
                            burnTint = half3(1.0h, .2h, .025h);   // deeper than the embers: a room on fire seen through smoke
                        }
                    }
                }
                UNITY_BRANCH if (bb.near < .5h && !vegetation && _Skinned < .5 && _SE_Wreck < .5 && i.surface != 6u && i.surface != 8u && _SE_BurnFront.x > .5)
                {
                    half fk = SE_FireHeat(i.positionWS);
                    UNITY_BRANCH if (fk > .12h)
                    {
                        // the lead's nine changes (from real structure fires): char spreads from the fire by a noise threshold in
                        // the model's own space (it stays on the building as it is), soot streaks running up the walls, no glowing
                        // veins; the windows glow a deep orange from inside with a slow flicker, at the fire's own tempo
                        float3 mp = i.materialPos;
                        half bn = (half)SE_CloudNoise(mp.xz * 9.0 + mp.y * float2(2.1, -1.7)) * .6h + (half)SE_CloudNoise(mp.xy * 23.0 + mp.z * float2(.7, 1.3) + 5.3) * .4h;
                        half streak = (half)SE_CloudNoise(float2((mp.x + mp.z) * 31.0, mp.y * 4.0) + 2.3);   // soot streaks: stretched up the wall
                        // fb/buildingfire (rework9 review: a building outside every burn record, a re-raised one standing in the last
                        // one's rubble fire, went one flat black with a hard circular edge where the light map's heat crossed the
                        // threshold, and soft orange ovals on it): the char patchy with a ragged edge, the surface's own texture kept
                        // under the soot, pale ash on the roofs, the embers small and sparse
                        half burn = fk + (bn - .5h) * .75h + (streak - .5h) * .18h * (1.0h - saturate(n.y));
                        half charK = smoothstep(.42h, .62h, burn) * .92h;
                        half3 sootC = albedo * half3(.3h, .27h, .24h) + half3(.02h, .017h, .015h);
                        half3 charCol = lerp(sootC, half3(.3h, .29h, .27h) * (.8h + .4h * bn), saturate(n.y * 1.4h - .3h) * smoothstep(.55h, .8h, bn) * .7h);   // ash on the roofs
                        albedo = lerp(albedo, charCol, charK);
                        half slow = .75h + .15h * (half)sin(_Time.y * 5.6 + mp.x * 3.0) + .1h * (half)sin(_Time.y * 3.1 + mp.z * 4.0);   // ~.5-.9 Hz
                        if (i.surface == 9u)
                        {
                            albedo *= .4h;   // the glass goes dark; the light is the fire inside
                            // fb/buildingfire (rework8 review: a burning car's windows were flat orange panes) the fire behind the
                            // glass uneven, as BurnWindow's rooms: brighter tongues rolling up, darker smoke-filled pockets
                            // (rework10: at 1.15 they clipped to flat cream panes, by night most of all) held under the clip: deep orange
                            float3 gp = i.positionWS;
                            half inner = (half)SE_CloudNoise(float2(gp.x + gp.z, gp.y) * 140.0 + float2(_Time.y * .12, -_Time.y * .3));
                            half pocket = (half)SE_CloudNoise(float2(gp.x - gp.z, gp.y) * 60.0 + float2(3.7, -_Time.y * .17));
                            burnGlow = smoothstep(.28h, .5h, fk) * .72h * slow * (.35h + .75h * inner) * (.45h + .55h * smoothstep(.25h, .75h, pocket));
                        }
                        half emberF = (half)SE_CloudNoise(mp.xz * 19.0 + mp.y * float2(-3.1, 2.7) + 1.3);
                        burnGlow += charK * smoothstep(.62h, .8h, burn) * smoothstep(.84h, .94h, emberF) * .35h * slow;   // a few small embers in the worst char
                    }
                }
                half ember = 0;
                UNITY_BRANCH if (vegetation && fireV.a > .01h)
                {
                    // scorched brown first, then charcoal black, with embers glowing in a canopy that is still burning
                    // visfix follow-up (2026-12-19: burning crowns read as flat orange cut-outs): every stage multiplies the
                    // textured foliage colour, so leaf detail and lighting stay; green -> dry brown -> near-black char
                    half ch = fireV.a;
                    half3 scorched = albedo * half3(.68h, .50h, .34h) + dot(albedo, half3(.30h, .59h, .11h)) * half3(.10h, .06h, .02h);
                    albedo = lerp(albedo, scorched, saturate(ch * 2.2h));
                    // flame2 pass 2: char keeps a little more of the leaf colour so a charred crown still shows its light and shade
                    // fb/firelook: charcoal grey keeping the detail, ash on the upper side, some crowns rust-brown (not black cut-outs)
                    half lumC = dot(albedo, half3(.30h, .59h, .11h));
                    half rustK = smoothstep(.55h, .75h, (half)SE_CloudNoise(i.positionWS.xz * .7 + 3.1));
                    half3 charc = lerp(lumC * half3(.5h, .48h, .46h) + half3(.09h, .085h, .08h), half3(.3h, .15h, .07h) + lumC * half3(.3h, .18h, .1h), rustK);
                    charc += saturate(n.y) * half3(.06h, .06h, .058h);
                    albedo = lerp(albedo, charc, saturate(ch * 1.6h - .45h));
                    half flick = .5h + .5h * (half)sin(_Time.y * 7.0 + i.positionWS.x * 13.0 + i.positionWS.z * 9.0);
                    // embers: small, soft glowing specks in the crown (a smooth interference field, no square cells), never a
                    // fill over the whole tree
                    float3 sp = i.positionWS * 31.0;
                    half field = (half)(sin(sp.x + sin(sp.z * .83) * 2.1) * sin(sp.y * 1.17 + sin(sp.x * .71) * 2.3) * sin(sp.z * .93 + sp.y * .41));
                    // flame2 pass 2: the old .55-.85 band lit whole leaf cards into tan blotches on the black crown; only the
                    // field's peaks glow now, at a fifth of the area, and the burning flames (EffectsRenderer.Wildfire) carry the fire
                    half spot = smoothstep(.82h, .95h, field);
                    ember = fireV.g * saturate(ch * 3.0h) * spot * (.25h + .45h * flick);
                }
                // blightatmo (2026-12-22): a tree standing where the Mire's slick has held dies back to grey (MireCorruption)
                UNITY_BRANCH if (vegetation && fireV.r > .01h)
                {
                    half lum = dot(albedo, half3(.30h, .59h, .11h));
                    albedo = lerp(albedo, half3(lum, lum, lum) * half3(.72h, .70h, .66h), saturate(fireV.r * 1.3h) * .9h);
                }
                // surface weather (world: weather pass 2026-12-12, SEWeatherSurface.hlsl): rain-dark, glossier materials
                // and snow on roofs, hulls and canopies; no puddles on models. Only where the regional weather is live.
                // trailer 0.17: never on the body cam man's own arms and weapon (within a hand's reach of the lens): snow
                // settled the rifle into a white blob filling the bottom of the frame in winter
                bool ownKit = _Skinned > .5 && _SE_FirstPerson > .5 && distance(i.positionWS, _WorldSpaceCameraPos) < .12;
                if (_SE_WxParams.z > .5 && !ownKit)
                {
                    half metal = i.surface == 6u || i.surface == 8u ? 1.0h : 0.0h;
                    half3 preWx = albedo;
                    SESurfaceWeather sw = SE_SurfaceWeather(albedo, n, i.positionWS, _SE_Wetness, vegetation ? .3h : lerp(.55h, .15h, metal), 0);
                    // fb/polishfx (item 25): snow on models a cooler, deeper white (flat .8 cream read as white polygons under a
                    // bright winter sky), and units on the move hold half as much of it (they read as pale toys)
                    if (_SE_PolishOff.z < .5 && sw.snow > .001h)
                    {
                        bool unitLike = _Skinned > .5 || i.team.a > .5;
                        albedo = lerp(albedo, preWx, sw.snow * (unitLike ? .5h : 0.0h));
                        albedo = lerp(albedo, albedo * half3(.84h, .88h, .95h), sw.snow);
                    }
                    smoothness = max(smoothness, (half)sw.gloss * (vegetation ? .3h : 1.0h));
                }
                // trailer 0.17: his own rifle a darker gunmetal (the light grey kit read as a white toy filling the frame's foot)
                if (ownKit) albedo *= .6h;
                half3 color = SE_Shade(SRGBToLinear(saturate(albedo)) * photoVariation, i.positionWS, n, vegetation || _SE_Wreck > 1.5 ? 0 : i.color.a * _SE_CityPower * cityEmit);
                color += half3(1.0h, .30h, .05h) * wreckGlow * 1.8h;   // fb/wrecks: the fire still glowing in a burning hull
                color += burnTint * burnGlow * (half)(_SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1);   // fb/firelook: a burning building's windows and embers, deep orange
                color += SRGBToLinear(saturate(albedo)) * half3(1.0h, .45h, .13h) * breachLit * breachLit * .9h;   // the roof round a hole lit by its fire
                color += SRGBToLinear(saturate(albedo)) * half3(1.0h, .34h, .08h) * ownLit * .75h;   // its walls by its own fire (night)
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                if (_Wind > .5)
                    color += SRGBToLinear(saturate(albedo)) * sun.color * .08h * saturate(dot(-n, sun.direction)) * sun.shadowAttenuation;
                color += half3(1.0h, .30h, .05h) * ember * .5h;   // embers in a burning crown (vegetation clamps at 1 below)
                // lighting pass (2026-12-22): leaves pass a fire's light through and round the crown, so canopies near a
                // fire or a blast take an orange tint on top of the light SE_Shade already gave them
                if (vegetation && _SE_FxLightCount > 0) color += SRGBToLinear(saturate(albedo)) * SE_FxLights(i.positionWS, half3(0, 1, 0)) * 1.4h + SE_FxLights(i.positionWS, n) * .025h;
                if (i.surface == 9u)
                {
                    half fresnel = pow(1.0h - saturate(dot(n, viewDir)), 4.0h);
                    color += lerp(half3(0.05h, 0.07h, 0.09h), SE_Ambient(reflect(-viewDir, n)), fresnel) * 0.23h;
                }
                // visual fidelity pass (0.8.0): energy-normalised sun highlight with Fresnel plus sky reflection at
                // grazing angles (SECommon.hlsl), and a cool rim on troop and vehicle materials for readability
                if (!vegetation && _SE_Wreck < 1.5) color += SE_Specular(n, viewDir, sun, smoothness, sun.shadowAttenuation);
                // bodycam3: the body cam's ambient fill, so a wall, rubble or a hull side in shade shows its texture up close
                // (0 outside the body cam)
                // and the camera man's own arms and weapon (skinned, within a hand's reach of the lens: squad-mates are never
                // drawn that close) an extra fill and a soft key from above, so the receiver, optic and handguard read as forms
                half nearFill = _Skinned > .5 && _SE_FirstPerson > .5 ? (half)(.55 * (1 - saturate((distance(i.positionWS, _WorldSpaceCameraPos) - .012) / .02))) : 0;
                half fill = (half)_SE_BodyCamFill + nearFill;
                // trailer 0.17: the fill's ambient capped, so under a bright winter sky over snow (ambient far above 1) the
                // camera man's own rifle and the trench walls are not washed out to white; dusk and summer are untouched
                half3 fillAmb = SE_Ambient(n); fillAmb *= min(1.0h, .45h / max(max(fillAmb.r, max(fillAmb.g, fillAmb.b)), .01h));
                if (fill > 0) color += SRGBToLinear(saturate(albedo)) * photoVariation * (fillAmb * fill * (vegetation ? .4h : 1.0h) + (ownKit ? .5h : 1.0h) * nearFill * .35h * saturate(n.y * .5h + .5h));
                // lighting pass (2026-12-22): units a touch brighter than the land, with a soft sky fill on the side away from
                // the (now stronger) sun so a squad seen against the light still reads
                // fb/wrecks: not on a wreck (_SE_Wreck 2): no unit lift, rim or team rim, so a dead hull sits dark in the land
                if ((i.surface == 6u || i.surface == 8u) && _SE_Wreck < 1.5)
                {
                    color = color * max((half)_SE_UnitLift, 1.0h) + SRGBToLinear(saturate(albedo)) * SE_Ambient(n) * .3h + SE_UnitRim(n, viewDir, i.positionWS);
                    color = SE_UnitNightLift(color, SRGBToLinear(saturate(albedo)), n, viewDir);   // daynight: units read at night
                    // trailer pass 4 tactical: a thin rim of the team's colour round troops and vehicles between combat and
                    // tactical zoom, so a side reads without the rings and a squad stands off the grass as a silhouette
                    UNITY_BRANCH if (_SE_Tactical > .01)
                    {
                        half rim = pow(1.0h - saturate(dot(n, viewDir)), 3.5h) * saturate(1.0h - n.y * 1.2h);   // the sides, not the deck
                        half3 tc = SRGBToLinear(saturate(i.team.rgb)); tc = saturate((tc - min(tc.r, min(tc.g, tc.b)) * .85h) / max(max(tc.r, max(tc.g, tc.b)), .02h));   // the pure hue
                        color += tc * rim * (half)(_SE_Tactical * .9) * (half)saturate(sun.shadowAttenuation * .5 + .6);
                    }
                }
                // Tiny cutout geometry must never introduce invalid HDR values into the
                // bloom pyramid. Vegetation is diffuse and cannot become an emissive flare.
                if (any(isnan(color)) || any(isinf(color))) color = SRGBToLinear(saturate(albedo)) * .35h;
                color = clamp(color, 0, vegetation ? 1.0h : 12.0h);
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
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; float2 uv : TEXCOORD0; float2 surface : TEXCOORD1; };
            struct DepthVaryings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; nointerpolation uint surface : TEXCOORD1; float3 positionWS : TEXCOORD2; nointerpolation float buildY : TEXCOORD3; };
            DepthVaryings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                float3 p, n; float4 c; bool varOn; uint seed;
                SE_Variant(instanceID, v.vcolor.a, v.positionOS, varOn, seed);
                SE_InstanceTransform(instanceID, v.positionOS, v.normalOS, v.uv, p, n, c);
                DepthVaryings o; o.positionCS = SE_ShadowPositionCS(p, n); o.uv = v.uv; o.surface = (uint)v.surface.x; o.positionWS = p; o.buildY = SE_BuildDecode(instanceID, c).x; return o;
            }
            half4 frag(DepthVaryings i) : SV_Target { clip(i.buildY - i.positionWS.y); if (i.surface == 12u) clip(SAMPLE_TEXTURE2D(_LeavesTex, sampler_LeavesTex, i.uv).a - .35h); return 0; }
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
            struct DepthVaryings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; nointerpolation uint surface : TEXCOORD1; float3 positionWS : TEXCOORD2; nointerpolation float buildY : TEXCOORD3; };
            DepthVaryings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                float3 p, n; float4 c; bool varOn; uint seed;
                SE_Variant(instanceID, v.vcolor.a, v.positionOS, varOn, seed);
                SE_InstanceTransform(instanceID, v.positionOS, v.normalOS, v.uv, p, n, c);
                DepthVaryings o; o.positionCS = TransformWorldToHClip(p); o.uv = v.uv; o.surface = (uint)v.surface.x; o.positionWS = p; o.buildY = SE_BuildDecode(instanceID, c).x; return o;
            }
            half4 frag(DepthVaryings i) : SV_Target { SE_LensClip(i.positionWS, i.positionCS); clip(i.buildY - i.positionWS.y); if (i.surface == 12u) clip(SAMPLE_TEXTURE2D(_LeavesTex, sampler_LeavesTex, i.uv).a - .35h); return 0; }
            ENDHLSL
        }
    }
}
