// fb/grassgpu (2026-12-29): the blades of the GPU grass field (Rendering/GrassField.cs, GrassField.compute). Three lists drawn
// with one indirect draw each: 4, 2 and 1 segment blades (the blade mesh's vertices carry side and height along the blade).
// Each blade is a tapered quadratic Bezier from its root through a control point to its tip (lean, wind and trample are in
// the tip offset), turned toward the camera a little near and fully far, so no blade goes edge-on to nothing. Shading: its
// own normal rounded across the width and blended toward the ground's normal with distance (far blades shade as the ground
// does, so they fade into the terrain without a seam), darker at the root, a paler, drier tip, light through the blade when
// it is backlit, the ground's cloud shadow, ambient and effect lights per vertex, the sun's shadow per pixel, then fog.
Shader "SE/GrassBlade"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry-6" }

        HLSLINCLUDE
        #include "SECommon.hlsl"
        #include "SEGrass.hlsl"
        StructuredBuffer<SEBlade> _SE_Blades;
        float4 _SE_BladeList;   // x first slot of this list, y segments
        float4 _SE_BladeLook;   // x translucency, y root occlusion strength, z camera-facing near, w normal blend per lambda
        // the territory border and the ring of influence (Terrain.shader's globals): their glowing line is drawn over the
        // blades too, so the sward never hides a border
        TEXTURE2D(_SE_TerritoryTex); SAMPLER(sampler_SE_TerritoryTex);
        TEXTURE2D(_SE_InfluenceTex);
        float4 _SE_TerritoryParams, _SE_InfluenceParams, _SE_InfluenceColor;
        float _SE_FirstPerson;

        // Terrain.shader's border line at a blade's root, as color * w + rgb (its two lerps and glows folded together)
        half4 SE_BladeTerritory(float3 root)
        {
            half4 t = half4(0, 0, 0, 1);
            if (_SE_TerritoryParams.x < .5 || _SE_FirstPerson > .5) return t;
            float camDist = unity_OrthoParams.w > .5 ? unity_OrthoParams.y / .36 : SE_ViewDistance(root);
            float width = clamp(camDist * .0045, .045, .40);
            half zoom = lerp(.30h, 1.0h, smoothstep(6.0h, 32.0h, (half)camDist));
            float2 uv = SE_MapUV(root);
            half4 tt = SAMPLE_TEXTURE2D_LOD(_SE_TerritoryTex, sampler_SE_TerritoryTex, uv, 0);
            if (tt.a > .004h)
            {
                float d = (tt.a - .5) * 2.0 * _SE_TerritoryParams.y;
                half edge = 1.0h - smoothstep(0.0h, (half)width, (half)abs(d));
                half inner = d > 0 ? (half)exp(-d / (width * 7.0)) : 0.0h;
                half pulse = .88h + .12h * (half)sin(_Time.y * 1.3 - d * 2.0);
                half3 team = SRGBToLinear(tt.rgb);
                half k = edge * .30h * zoom;
                t = half4(team * .55h * k + team * (edge * .32h * pulse + inner * .07h) * zoom, 1.0h - k);
            }
            if (_SE_InfluenceParams.x > .001)
            {
                half inf = SAMPLE_TEXTURE2D_LOD(_SE_InfluenceTex, sampler_SE_TerritoryTex, uv, 0).r;
                if (inf > .004h && inf < .996h)
                {
                    float d = (inf - .5) * 2.0 * _SE_InfluenceParams.y;
                    half edge = 1.0h - smoothstep(0.0h, (half)width, (half)abs(d));
                    half pulse = .88h + .12h * (half)sin(_Time.y * 1.3 - d * 2.0);
                    half3 team = SRGBToLinear((half3)_SE_InfluenceColor.rgb);
                    half ks = (half)saturate(_SE_InfluenceParams.x);
                    half k = edge * .30h * zoom * ks;
                    t.rgb = t.rgb * (1.0h - k) + team * .55h * k + team * (edge * .32h * pulse) * zoom * ks;
                    t.a *= 1.0h - k;
                }
            }
            return t;
        }

        struct SEBladeVertex
        {
            float3 positionWS;
            half3 normalWS;
            float t;
            half3 albedo;
            half lambda;
            half trans;
            float3 root;
            half3 bladeN;    // the blade's own normal (toward the camera), before the ground blend
            half3 groundN;
            half kBlade;     // how much the blade's own facing shades it (1 near and upright, 0 far or pressed flat)
        };

        SEBladeVertex SE_BladeVertex(uint iid, float3 positionOS)
        {
            SEBladeVertex o;
            SEBlade b = _SE_Blades[(uint)_SE_BladeList.x + iid];
            float2 shape = SE_UnpackHalf2(b.shape);
            float2 tipXZ = SE_UnpackHalf2(b.tip);
            float2 form = SE_UnpackHalf2(b.form);
            float4 col = SE_UnpackUnorm4(b.color);
            float4 misc = SE_UnpackUnorm4(b.misc);
            uint flags = b.color >> 24;
            uint kind = flags & 15u;
            float aoRoot = (float)(flags >> 4) / 15.0;
            float H = shape.y;
            float t = positionOS.y, side = positionOS.x;
            float lam = misc.w * 8.0;
            float3 R = b.root;
            float tipY = sqrt(max(H * H - dot(tipXZ, tipXZ), H * H * .02));
            float3 P2 = R + float3(tipXZ.x, tipY, tipXZ.y);
            // the control point: up the blade's own height, a little way along its lean (more when flattened)
            float curl = form.y;
            float3 P1 = R + float3(tipXZ.x * curl, tipY * .92, tipXZ.y * curl);
            float u = 1.0 - t;
            float3 spine = u * u * R + 2.0 * u * t * P1 + t * t * P2;
            float3 T = normalize(2.0 * u * (P1 - R) + 2.0 * t * (P2 - P1) + float3(0, 1e-5, 0));
            // the width axis: the blade's own facing, turned toward the camera (fully past lambda 2, so far blades keep their width)
            float3 W = float3(cos(shape.x), 0, sin(shape.x));
            float3 V = _WorldSpaceCameraPos - R;
            float3 Wv = normalize(float3(-V.z, 0, V.x) + float3(1e-5, 0, 0));
            Wv *= dot(Wv, W) < 0 ? -1.0 : 1.0;
            float face = saturate(_SE_BladeLook.z + lam * .45);
            W = normalize(lerp(W, Wv, face));
            float width = form.x;
            bool flower = kind == 1u;
            float headFrom = _SE_BladeList.y > 3.5 ? .62 : .40;   // the 2 segment blade has one row to carry the head (at .5)
            float taper = flower ? (t > headFrom ? 2.6 : .45) : (1.0 - pow(saturate(t), 1.6));
            float3 p = spine + W * side * width * .5 * taper;
            o.positionWS = p;
            o.t = t;
            o.root = R;
            o.lambda = (half)lam;
            // the normal: across the blade and rounded, toward the camera, blended toward the ground with distance
            float3 nB = normalize(cross(T, W));
            float3 toCam = normalize(_WorldSpaceCameraPos - p);
            nB *= dot(nB, toCam) < 0 ? -1.0 : 1.0;
            nB = normalize(nB + W * side * .45 + float3(0, .15, 0));
            float3 gN = float3(misc.x * 2.0 - 1.0, 0, misc.y * 2.0 - 1.0);
            gN.y = sqrt(saturate(1.0 - dot(gN.xz, gN.xz)));
            float lie = saturate(length(tipXZ) / max(H, 1e-5));
            float kG = saturate(.18 + (1.0 - t) * .25 + lam * _SE_BladeLook.w + lie * lie * .6);
            o.normalWS = (half3)normalize(lerp(nB, gN, kG));
            o.bladeN = (half3)nB;
            o.groundN = (half3)gN;
            o.kBlade = (half)(saturate(1.0 - lam * .28) * (1.0 - lie * lie * .8));
            // the colour along the blade: occluded at the root, a paler and drier tip; far blades flatten toward the mean
            half3 c = SRGBToLinear((half3)col.rgb);
            half dry = (half)misc.z;
            half flat = (half)saturate(lam * .28);
            // (the shade sits low: where the sward is thin enough to see a blade's foot, a long dark foot reads as a stroke)
            half ao = lerp(1.0h - (half)aoRoot * (half)_SE_BladeLook.y, 1.0h, (half)smoothstep(0.0, .50, t));
            half grad = lerp((half)lerp(.90, 1.12, t), 1.0h, flat);
            half3 tipTint = lerp(half3(1.03h, 1.05h, .92h), half3(1.12h, 1.05h, .72h), dry);
            c *= grad * lerp(1.0h, lerp(half3(1, 1, 1), tipTint, (half)(t * t)), 1.0h - flat * .7h);
            c *= lerp(ao, 1.0h, flat);
            // a wildflower: a green stem under its head, near the sward's own shade (a darker one reads as a black speck)
            if (flower && t <= headFrom) c = half3(.080h, .135h, .040h) * grad;
            o.albedo = c;
            o.trans = (half)(_SE_BladeLook.x * (kind == 2u ? .6 : 1.0) * (1.0 - kG * .8));
            return o;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Cull Off ZWrite On ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 sun : TEXCOORD1;    // direct sun before its shadow
                half3 rest : TEXCOORD2;   // ambient, effect lights
                float fogCoord : TEXCOORD3;
                half4 territory : TEXCOORD4;   // the border line: color * w + rgb
            };

            Varyings vert(Attributes v, uint iid : SV_InstanceID)
            {
                Varyings o;
                SEBladeVertex b = SE_BladeVertex(iid, v.positionOS);
                o.positionWS = b.positionWS;
                o.positionCS = TransformWorldToHClip(b.positionWS);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                Light sun = GetMainLight();
                half3 n = b.normalWS;
                half3 L = (half3)sun.direction;
                // the ground's light, varied by the blade's own facing: its lit face brighter, its far face lit through
                // (about the ground's on average, so the field and the terrain beyond it match)
                half ndlB = dot(b.bladeN, L);
                // (a blade edge-on to the sun stays near the ground's light: the field reads as lit grass over shaded gaps,
                // not dark strokes over lit ground)
                half face = .86h + saturate(ndlB) * .50h + saturate(-ndlB) * .22h;
                half ndlG = dot(b.groundN, L);
                half groundDiff = saturate(ndlG) * .75h + saturate((ndlG + .35h) / 1.35h) * .25h;   // SE_Shade
                half diff = groundDiff * lerp(1.0h, face, b.kBlade);
                half3 toCam = (half3)normalize(_WorldSpaceCameraPos - b.positionWS);
                half back = saturate(dot(L, -toCam));
                half trans = back * back * back * b.trans * (half)(.35 + .65 * b.t) * saturate(L.y * 3.0h + .2h);
                half cloud = 1.0h - SE_CloudShadow(b.root);
                o.sun = b.albedo * sun.color * (diff + trans * half3(1.05h, 1.20h, .55h) * 1.8h) * cloud;
                half3 rest = SE_Ambient(n);
                if (_SE_FxLightCount > 0) rest += SE_FxLights(b.positionWS, n);
                o.rest = b.albedo * rest;
                o.territory = SE_BladeTerritory(b.root);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light ml = GetMainLight(shadowCoord);
                half3 color = i.rest + i.sun * (ml.shadowAttenuation * ml.distanceAttenuation);
                color = color * i.territory.a + i.territory.rgb;
                color = clamp(color, 0, 4);
                return half4(SE_ApplyFog(color, i.positionWS, i.fogCoord), 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            Cull Off ZWrite On ColorMask R
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            struct Attributes { float3 positionOS : POSITION; };
            float4 vert(Attributes v, uint iid : SV_InstanceID) : SV_POSITION
            {
                return TransformWorldToHClip(SE_BladeVertex(iid, v.positionOS).positionWS);
            }
            half4 frag() : SV_Target { return 0; }
            ENDHLSL
        }
    }
}
