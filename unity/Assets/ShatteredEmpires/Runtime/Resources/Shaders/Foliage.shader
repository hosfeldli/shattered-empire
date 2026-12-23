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
        uint SE_InstanceIndex(uint id) { return _SE_VisibleParams.x > .5 ? _SE_Visible[(uint)_SE_VisibleParams.y + id] : id; }
        float4 _SE_ImageOffset;
        float _Wind, _Cutoff, _LeafMean, _Rock;
        float _SE_FirstPerson;   // bodycam2: 1 while the body cam is open (GameBootstrap.BodyCamControl)
        TEXTURE2D(_LeavesTex); SAMPLER(sampler_LeavesTex);
        TEXTURE2D(_RockTex); SAMPLER(sampler_RockTex);
        float4 _RockTex_TexelSize;

        float SE_NHash(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453); }
        // bodycam2: with the body cam open, a tree's or shrub's leaves and twigs within a few metres of the lens dither away
        // (a bush beside the man filled the whole frame); its shadow stays. Rocks are left alone
        void SE_LensClip(float3 positionWS, float4 positionCS)
        {
            if (_SE_FirstPerson < .5 || _Rock > .5) return;
            float k = saturate((distance(positionWS, _WorldSpaceCameraPos) - .055) / .075);   // bodycam3: gone within ~1.4 m, whole past ~3.25 m
            clip(k - SE_NHash(floor(positionCS.xy)) * .999 - .0005);
        }

        // The instance transform and the wind (InstancedLit's bend, unchanged, so grass, shrubs and trees still bow
        // together in a gust front), plus a leaf flutter on the cards of trees and shrubs.
        void SE_NatureTransform(uint id, float3 positionOS, float3 normalOS, bool leaf, out float3 positionWS, out float3 normalWS,
            out float4 color, out float3 rootWS, out float3 scale)
        {
            SEInstance inst = _Instances[SE_InstanceIndex(id)];
            float3x4 m = float3x4(inst.row0, inst.row1, inst.row2);
            rootWS = float3(inst.row0.w + _SE_ImageOffset.x, inst.row1.w, inst.row2.w);
            scale = float3(length(float3(inst.row0.x, inst.row1.x, inst.row2.x)),
                length(float3(inst.row0.y, inst.row1.y, inst.row2.y)), length(float3(inst.row0.z, inst.row1.z, inst.row2.z)));
            positionWS = mul(m, float4(positionOS, 1.0)) + float3(_SE_ImageOffset.x, 0, 0);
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
                float bend = weight * (.006 + min(_SE_Wind.z, 3) * .012) * (gust + sway * .36);
                positionWS.xz += bend * wind;
                if (leaf && _Wind < 1.5)
                {
                    // leaf flutter: each card corner on its own phase, a few centimetres, stronger in a gust and up the crown
                    float ph = dot(positionOS, float3(37.1, 23.7, 29.3)) + phase;
                    float t = _Time.y * (4.2 + min(_SE_Wind.z, 3) * .9);
                    float amp = (.0012 + min(_SE_Wind.z, 3) * .0011) * (.45 + .55 * gust) * saturate(h * 1.4 + .2) * scale.y;
                    positionWS += float3(sin(t + ph) + wind.x * .6, sin(t * 1.31 + ph * 1.7) * .5, cos(t * .87 + ph * .6) + wind.y * .6) * amp;
                }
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
            };

            Varyings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                Varyings o;
                uint surface = (uint)v.surface.x;
                float3 p, n, root, s; float4 c;
                SE_NatureTransform(instanceID, v.positionOS, v.normalOS, surface == 12u, p, n, c, root, s);
                o.positionWS = p; o.normalWS = n; o.rootWS = root;
                o.fireI = _Rock < .5 ? (half4)SE_FireOwn(root) : 0;
                // blightatmo (as InstancedLit): r, the fire's ash (unused here), carries the Mire's corruption at the root
                if (_Rock < .5) o.fireI.r = (half)SE_CorruptionOwn(root);
                // bark keeps its own warm albedo rather than inheriting a green canopy tint (as InstancedLit)
                bool bark = _Rock < .5 && (surface == 13u || surface != 12u && v.vcolor.r > v.vcolor.g * 1.15);   // 13: bark (build_trees.py)
                half3 tint = bark ? half3(1, 1, 1) : (half3)c.rgb;
                // ground contact: the foot of a trunk, shrub stem or rock darkens into the soil over its first metre or so
                half foot = _Wind > 1.5 ? 1.0h : (half)saturate(v.positionOS.y * s.y / max(.0001, (_Rock > .5 ? .09 : .06) * max(s.y, .05)) + .08);
                o.color = half4(tint * (half3)v.vcolor.rgb, foot);
                float hv = SE_NHash(root.xz * 3.17), hh = SE_NHash(root.zx * 5.31 + 1.7);
                o.vary = half4((half)hv, (half)hh, (half)(s.y), 0);
                o.positionCS = TransformWorldToHClip(p);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                o.objectPos = v.positionOS * s;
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

            half4 frag(Varyings i) : SV_Target
            {
                SE_LensClip(i.positionWS, i.positionCS);
                half3 n = (half3)normalize(i.normalWS);
                bool rock = _Rock > .5;
                bool leaf = i.surface == 12u;
                half coverage = 1;
                half4 fireV = rock ? 0 : i.fireI;
                half3 albedoS = saturate(i.color.rgb);     // sRGB-space tint x vertex colour
                half3 albedo = SRGBToLinear(albedoS);      // linear from here on
                half3 detail = 1;
                // sampled and differentiated outside the branches (gradients stay defined in uniform control flow)
                half4 tex = SAMPLE_TEXTURE2D(_LeavesTex, sampler_LeavesTex, i.uv);
                half alphaWidth = max((half)fwidth(tex.a), .0001h);
                if (leaf)
                {
                    // sharpened alpha-to-coverage (see the header): a one-pixel ramp at the cutoff, never a dither
                    half cut = (half)_Cutoff + fireV.a * .3h + fireV.r * .12h;   // a charring crown thins out (and a dying one, blightatmo)
                    half a = (tex.a - cut) / alphaWidth + .5h;
                    clip(a - .02h);
                    coverage = saturate(a);
                    // the painted leaf light and shade, eased a quarter toward flat: at the tactical zoom a full-contrast card
                    // reads as dark speckle between the leaves (stylized realism: quiet crowns, the silhouette and light carry them)
                    detail = lerp(1.0h, tex.rgb / max((half)_LeafMean, .02h), .55h);   // trees2: eased 45% toward flat (calm at the tactical zoom; the clump value structure carries the form)
                    // a slow drift over the crown (branch to branch) and per tree, so a canopy is never one flat green
                    float3 q = i.positionWS * 9.0;
                    half patch = (half)(sin(q.x + sin(q.z * 1.3) * 1.7) * sin(q.z * .9 + q.y * 1.4) * .5 + .5);
                    half value = .90h + i.vary.x * .16h + (patch - .5h) * .14h;
                    half3 hue = lerp(half3(1.04h, 1.0h, .90h), half3(.95h, 1.0h, 1.06h), saturate(i.vary.y * .8h + patch * .4h));
                    detail *= value * hue;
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
                else if (_Wind > .5 && (i.surface == 13u || i.color.r > i.color.g * 1.1h))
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
                albedo *= lerp(rock ? .55h : .42h, 1.0h, smoothstep(0.0h, 1.0h, foot));
                half ember = 0;
                UNITY_BRANCH if (!rock && fireV.a > .01h)
                {
                    half ch = fireV.a;
                    half3 scorched = albedo * half3(.68h, .50h, .34h) + dot(albedo, half3(.30h, .59h, .11h)) * half3(.10h, .06h, .02h);
                    albedo = lerp(albedo, scorched, saturate(ch * 2.2h));
                    albedo = lerp(albedo, albedo * .22h + .004h, saturate(ch * 1.6h - .45h));
                    half flick = .5h + .5h * (half)sin(_Time.y * 7.0 + i.positionWS.x * 13.0 + i.positionWS.z * 9.0);
                    float3 sp = i.positionWS * 31.0;
                    half field = (half)(sin(sp.x + sin(sp.z * .83) * 2.1) * sin(sp.y * 1.17 + sin(sp.x * .71) * 2.3) * sin(sp.z * .93 + sp.y * .41));
                    ember = fireV.g * saturate(ch * 3.0h) * smoothstep(.82h, .95h, field) * (.25h + .45h * flick);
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
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half shadow = sun.shadowAttenuation;
                if (leaf && _Wind < 1.5)
                {
                    // the crown's own shadow, sampled toward the sun by a fraction of the tree: the shade of other trees and
                    // buildings stays, the crown no longer shadows itself into a speckle (baked crown occlusion does that)
                    float3 lifted = i.positionWS + sun.direction * (.10 * i.vary.z);
                    shadow = GetMainLight(TransformWorldToShadowCoord(lifted)).shadowAttenuation;
                }
                half lit = shadow * sun.distanceAttenuation * (1.0h - SE_CloudShadow(i.positionWS));
                half nl = dot(n, sun.direction);
                half diffuse = leaf ? saturate((nl + .55h) / 1.55h) : saturate(nl) * .75h + saturate((nl + .35h) / 1.35h) * .25h;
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
                half3 ambient = SE_Ambient(n);
                half3 color = albedo * (light + ambient);
                half3 viewDir = (half3)normalize(GetWorldSpaceViewDir(i.positionWS));
                if (leaf || _Wind > .5 && !rock)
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
            struct DepthVaryings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; nointerpolation uint surface : TEXCOORD1; };
            DepthVaryings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                float3 p, n, root, s; float4 c;
                SE_NatureTransform(instanceID, v.positionOS, v.normalOS, (uint)v.surface.x == 12u, p, n, c, root, s);
                DepthVaryings o; o.positionCS = SE_ShadowPositionCS(p, n); o.uv = v.uv; o.surface = (uint)v.surface.x; return o;
            }
            half4 frag(DepthVaryings i) : SV_Target { if (i.surface == 12u) clip(SE_LeafAlpha(i.uv) - (half)_Cutoff); return 0; }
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
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 surface : TEXCOORD1; };
            struct DepthVaryings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; nointerpolation uint surface : TEXCOORD1; float3 positionWS : TEXCOORD2; };
            DepthVaryings vert(Attributes v, uint instanceID : SV_InstanceID)
            {
                float3 p, n, root, s; float4 c;
                SE_NatureTransform(instanceID, v.positionOS, v.normalOS, (uint)v.surface.x == 12u, p, n, c, root, s);
                DepthVaryings o; o.positionCS = TransformWorldToHClip(p); o.uv = v.uv; o.surface = (uint)v.surface.x; o.positionWS = p; return o;
            }
            half4 frag(DepthVaryings i) : SV_Target { SE_LensClip(i.positionWS, i.positionCS); if (i.surface == 12u) clip(SE_LeafAlpha(i.uv) - (half)_Cutoff); return 0; }
            ENDHLSL
        }
    }
}
