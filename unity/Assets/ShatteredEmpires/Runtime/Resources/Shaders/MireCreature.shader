// The Mire's creatures (R7 R8 R21 R56; MireBodies.cs): hunched chitinous things on four clawed limbs, spined backs
// with ember cracks, ember eye slits. One procedural instanced draw per level of detail; every pose comes from a vertex
// animation texture (VAT) baked in Blender (tools/blender/build_mire.py: MireVat0/1.bytes), read by SV_VertexID:
//   _MireVat      RGBAHalf, width = vertices, row 2f = object-space positions of frame f, row 2f+1 its normals
//   _MireClips[c] (first frame, frames, fps, loop) for clips 0 run, 1 wade, 2 climb, 3 rise, 4 slump, 5 thrown
//   _MireVatInfo  (vertices, frames, has VAT)
// Without a VAT the rest pose bobs procedurally. With _Impostor = 1 the mesh is a quad (x -1..1, y 0..1) and the
// creature is drawn as a camera-facing silhouette: body, spines, legs and two ember eyes, lit as a rough sphere.
// Instance record (HordeInstance, 64 bytes):
//   posYaw  xyz feet (world), w Unity yaw
//   motion  x scale (world units a metre of model), y clip, z clip start time, w seed
//   events  x playback rate, y glow, z pitch (+ nose up, radians), w roll
//   extra   x spin rate (rad/s, thrown bodies), y spin start time (thrown) or hit flash 0..1 (x = 0), z agitation 0..1
//           (2026-12-20: writhe, shudder, jerks), w blightfx (2026-12-22): > 0 burning (0..1: flames on the body, charring),
//           < 0 a husk (-1 charred black .. -.3 a tar-dark corpse)
Shader "SE/MireCreature"
{
    Properties
    {
        _Impostor ("Impostor quad", Float) = 0
        _Gloss ("Chitin gloss", Range(0, 1)) = .5
        _Ember ("Ember colour", Color) = (1, .36, .07, 1)
        _Strain ("Strain accent (rgb, a strength)", Color) = (0, 0, 0, 0)
    }
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" "Queue" = "Geometry" }
        Cull Back

        HLSLINCLUDE
        // fb/polishfx: the creatures in the tide take the slick's soft effect-light core too (no hot discs on their backs); .012 keeps the old core under -perf-off mirelight
        #define SE_FX_SOFT_CORE .012
        #include "SECommon.hlsl"
        struct HordeInstance { float4 posYaw; float4 motion; float4 events; float4 extra; };
        StructuredBuffer<HordeInstance> _Horde;
        Texture2D<float4> _MireVat;
        float4 _MireVatInfo;
        float4 _MireClips[6];
        float _HordeTime, _Impostor, _Gloss;
        float _SE_MireWet;   // trailer pass 4 (-perf-off mirewet)
        float4 _Ember;
        float4 _Strain;   // fb/tidemass: a strain's own accent (eyes, seams and an outline rim); a = 0 for the mass

        float3 MC_RotX(float3 p, float a) { float s, c; sincos(a, s, c); return float3(p.x, p.y * c - p.z * s, p.y * s + p.z * c); }
        float3 MC_RotY(float3 p, float a) { float s, c; sincos(a, s, c); return float3(p.x * c + p.z * s, p.y, -p.x * s + p.z * c); }
        float3 MC_RotZ(float3 p, float a) { float s, c; sincos(a, s, c); return float3(p.x * c - p.y * s, p.x * s + p.y * c, p.z); }
        float3 MC_Pose(float3 p, float pitch, float roll, float yaw)
        {
            return MC_RotY(MC_RotX(MC_RotZ(p, roll), -pitch), yaw);
        }

        // the posed object-space vertex from the VAT (frames blended), or the rest pose with a procedural bob
        void MC_Animate(uint vid, HordeInstance h, inout float3 p, inout float3 n)
        {
            float T = _HordeTime;
            if (_MireVatInfo.z > .5 && vid < (uint)_MireVatInfo.x)
            {
                int c = clamp((int)round(h.motion.y), 0, 5);
                float4 ci = _MireClips[c];
                float frames = max(ci.y, 1);
                float f = max(0, T - h.motion.z) * ci.z * max(h.events.x, 0);
                float f0, f1, k;
                if (ci.w > .5)
                {
                    f = fmod(f + frac(h.motion.w * .618) * frames, frames);
                    f0 = floor(f); f1 = fmod(f0 + 1, frames); k = f - f0;
                }
                else
                {
                    f = min(f, frames - 1);
                    f0 = floor(f); f1 = min(f0 + 1, frames - 1); k = f - f0;
                }
                int r0 = (int)(ci.x + f0) * 2, r1 = (int)(ci.x + f1) * 2;
                float3 p0 = _MireVat.Load(int3(vid, r0, 0)).xyz, p1 = _MireVat.Load(int3(vid, r1, 0)).xyz;
                float3 n0 = _MireVat.Load(int3(vid, r0 + 1, 0)).xyz, n1 = _MireVat.Load(int3(vid, r1 + 1, 0)).xyz;
                p = lerp(p0, p1, k);
                n = lerp(n0, n1, k);
            }
            else
            {
                float a = T * 9 * max(h.events.x, .2) + h.motion.w * 6.2832;
                p.y += .03 * sin(a * 2) * saturate(p.y * 2);
                p.z += .05 * sin(a + p.x * 4) * saturate(.4 - p.y);
            }
        }

        void MC_Vertex(uint id, uint vid, float3 p, float3 n, float4 vcolor, out float3 positionWS, out float3 normalWS, out float glow, out float3 albedo)
        {
            HordeInstance h = _Horde[id];
            float T = _HordeTime;
            float scale = h.motion.x;
            float yaw = h.posYaw.w, pitch = h.events.z, roll = h.events.w;
            // thrown: tumbling about the body's centre
            if (h.extra.x != 0) { float s = (T - h.extra.y) * h.extra.x; pitch += s; roll += s * .37; }
            if (_Impostor > .5)
            {
                // a camera-facing quad: x across the view, y up (the silhouette is drawn in the fragment shader)
                float3 right = UNITY_MATRIX_V[0].xyz;
                right = normalize(float3(right.x, 0, right.z) + float3(1e-4, 0, 0));
                // leaning halfway toward the camera's up, so a steep RTS camera does not see the quad edge-on
                float3 up = normalize(float3(0, 1, 0) + UNITY_MATRIX_V[1].xyz);
                positionWS = h.posYaw.xyz + (right * p.x * .85 + up * p.y * 1.25) * scale;
                // agitated: the silhouette jitters side to side and hops
                float jph = T * 23 + h.motion.w * 6.2832;
                positionWS += (right * sin(jph) * .08 + float3(0, 1, 0) * max(0, sin(jph * .61)) * .1) * scale * h.extra.z;
                normalWS = normalize(float3(UNITY_MATRIX_V[2].x, 0, UNITY_MATRIX_V[2].z) + float3(1e-4, 0, 0));   // toward the camera (view row 2 = -forward)
                glow = 0; albedo = float3(.085, .058, .042);   // mirepolish: the chitin colour (MC_Chitin)
                return;
            }
            MC_Animate(vid, h, p, n);
            // 2026-12-20 (mirevol): agitation (extra.z, 0..1, denser = more): the body writhes in a travelling S-bend, shudders
            // and twitches its whole frame in jerks, on top of the clip, so a heap of them never sits still
            float agit = h.extra.z;
            if (agit > 0)
            {
                float ph = T * (24 + 14 * frac(h.motion.w * .37)) + h.motion.w * 6.2832;
                p.x += sin(ph * .45 + p.z * 7) * .07 * agit * saturate(p.y * 2 + .3);
                p.y += sin(ph + p.x * 11 + p.z * 5) * .03 * agit;
                float tw = sin(ph * .37) * sin(ph * .23 + 1.7);
                yaw += tw * .35 * agit; pitch += sin(ph * .41) * sin(ph * .17) * .2 * agit; roll += sin(ph * .29 + 2.1) * .18 * agit;
            }
            float3 centre = float3(0, .6, 0);
            p = MC_Pose(p - centre, pitch, roll, yaw) + centre;
            n = MC_Pose(n, pitch, roll, yaw);
            positionWS = h.posYaw.xyz + p * scale;
            normalWS = normalize(n + 1e-5);
            // the model's ember mask covers its whole crackled back; only its hottest cores glow now (and the cracks' own
            // orange paint is darkened), so a body reads dark chitin with ember eyes and seams, not an orange beetle
            float mask = saturate(1 - vcolor.a);
            glow = mask * mask * mask * h.events.y;
            // mirepolish (2026-12-23): the model's vertex colour is a near-black (~.04, ~.003 linear) carrying its baked occlusion;
            // read it as that shade over a dark red-brown chitin a value lighter than the slick, so a body reads on the mass
            albedo = lerp(float3(.085, .058, .042) * saturate(vcolor.rgb * 22), float3(.022, .016, .013), mask * .8);
            // blightfx: burning bodies char as they burn; husks are charred black or tar-dark
            float charK = h.extra.w < 0 ? -h.extra.w : saturate(h.extra.w) * .65;
            albedo = lerp(albedo, float3(.012, .01, .009), charK);
        }

        // blightfx: (heat 0..1 burning, flash 0..1 a hit landing) for the fragment
        float2 MC_Fx(HordeInstance h, float3 p)
        {
            float heat = h.extra.w > 0 ? saturate(h.extra.w) : 0;
            float flash = h.extra.x == 0 ? saturate(h.extra.y) : 0;
            return float2(heat, flash);
        }

        // the impostor silhouette at quad uv (x -1..1, y 0..1); facing = the creature's forward across the view (-1..1);
        // returns coverage 0/1 and, through glow, its eyes
        float MC_Silhouette(float2 uv, float facing, float seed, float t, out float glow, out float3 n)
        {
            float side = abs(facing);
            float len = lerp(.48, .8, side);
            float2 b = (uv - float2(0, .62)) / float2(len, .3);
            float body = dot(b, b);
            float fx = facing >= 0 ? 1 : -1;
            float2 hd = (uv - float2(fx * len * .95 * side, .55)) / float2(.2, .16);
            float head = dot(hd, hd);
            // spines: a saw along the back
            float saw = max(0, 1 - abs(frac(uv.x * 5 + seed) - .5) * 4) * .16 * step(abs(uv.x), len * .8);
            float back = .62 + .3 * sqrt(saturate(1 - (uv.x / len) * (uv.x / len))) + saw;
            float spines = uv.y < back && uv.y > .6 ? 1 : 0;
            // four limbs, stepping
            float legs = 0;
            [unroll] for (int k = 0; k < 4; k++)
            {
                float lx = (k < 2 ? .62 : -.55) * len * (k % 2 == 0 ? 1 : .8) * fx + sin(t * 9 + k * 1.7 + seed * 6) * .06 * side;
                legs = max(legs, step(abs(uv.x - lx), .065) * step(uv.y, .62));
            }
            float cover = max(max(step(body, 1), step(head, 1)), max(spines, legs));
            float2 e = uv - float2(fx * len * (.95 * side + .08), .58);
            glow = (step(abs(e.y), .025) * step(abs(abs(e.x) - .05 * (1 - side * .7)), .03)) * (head < 1 ? 1 : 0);
            glow = max(glow, spines * step(.12, saw) * .3);   // ember between the spines (reads at a distance)
            n = normalize(float3(b.x * .8, b.y, .6));
            return cover;
        }

        // the impostor's facing for the fragment: the forward direction projected on the camera's right
        float MC_Facing(float yaw)
        {
            float3 fwd = float3(sin(yaw), 0, cos(yaw));
            return dot(fwd, normalize(float3(UNITY_MATRIX_V[0].x, 0, UNITY_MATRIX_V[0].z) + float3(1e-4, 0, 0)));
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

            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half3 normalWS : TEXCOORD1;
                half4 color : TEXCOORD2;       // rgb linear albedo, a glow
                float fogCoord : TEXCOORD3;
                float4 imp : TEXCOORD4;        // impostor: quad uv, facing, seed
                half3 fx : TEXCOORD5;          // blightfx: heat, hit flash, height on the body (0 feet .. 1 back)
            };

            Varyings vert(Attributes v, uint instanceID : SV_InstanceID, uint vertexID : SV_VertexID)
            {
                Varyings o;
                float3 p, n, albedo; float g;
                MC_Vertex(instanceID, vertexID, v.positionOS, v.normalOS, v.vcolor, p, n, g, albedo);
                HordeInstance h = _Horde[instanceID];
                o.positionWS = p; o.normalWS = n; o.color = half4(albedo, g);
                o.imp = float4(v.positionOS.xy, MC_Facing(h.posYaw.w), h.motion.w);
                o.fx = half3(MC_Fx(h, p), saturate(v.positionOS.y * 1.4));
                o.positionCS = TransformWorldToHClip(p);
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half3 n = normalize((float3)i.normalWS);
                half glow = i.color.a;
                half3 albedo = i.color.rgb;
                half3 viewDir = normalize(GetWorldSpaceViewDir(i.positionWS));
                if (_Impostor > .5)
                {
                    float eg; float3 sn;
                    float cover = MC_Silhouette(i.imp.xy, i.imp.z, i.imp.w, _HordeTime, eg, sn);
                    clip(cover - .5);
                    float3 right = normalize(float3(UNITY_MATRIX_V[0].x, 0, UNITY_MATRIX_V[0].z) + float3(1e-4, 0, 0));
                    n = normalize(right * sn.x + float3(0, 1, 0) * sn.y + viewDir * sn.z);
                    glow = eg;
                }
                // mirepolish (2026-12-23; "every enemy doesn't feel like a real enemy"): a creature must read against the dark
                // slick it crawls on, so its chitin is a value lighter and a little redder than the slick's olive (the slick is
                // lit the same way: SE/MireSlick), the sun catches its back and a rim of sky and sun outlines it
                half heat = i.fx.x;
                half3 color = SE_Shade(albedo, i.positionWS, n, 0);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                // chitin, not wet tar (2026-12-20, "too liquidy"): a broad highlight that catches the sun on the back and
                // shoulders, and a rim so bodies part from each other and from the slick in a heap
                color += SE_Specular(n, viewDir, sun, (half)_Gloss, sun.shadowAttenuation) * .85h;
                half nv = saturate(dot(n, viewDir));
                half rim = pow(1.0h - nv, 2.6h);
                half backlit = (half)saturate(dot(-viewDir, sun.direction) * .5 + .5);
                half3 rimC = _SE_AmbientSky.rgb * .3h + sun.color * (half3(.2h, .15h, .11h) * (.35h + .65h * backlit)) * sun.shadowAttenuation;
                color += rimC * rim * saturate(n.y * .6h + .6h) * (half)(1 - saturate(heat * 1.5));
                // ember: the eyes and the cracks smoulder and flicker (the back's cracks dimmer, so a body reads as a dark
                // shape with ember eyes and seams, not an orange blotch)
                half flicker = .8h + .2h * (half)sin(_HordeTime * 7.0 + i.positionWS.x * 40.0 + i.positionWS.z * 31.0);
                half3 emis = (half3)_Ember.rgb * glow * 1.8h * flicker;
                // blightfx: a burning body is wrapped in flame (tongues over its back and upper flanks, flickering hard);
                // mirepolish: the underside stays a charred silhouette, the flame is deep orange-red, and the sum is held under
                // a ceiling with its hue kept, so a front of many bodies burning together stays orange-red with dark shapes in
                // it instead of washing out to a pale flame colour
                if (heat > 0)
                {
                    half lick = (half)saturate(.5 + .5 * sin(_HordeTime * 23.0 + i.positionWS.x * 90.0 + i.positionWS.y * 140.0));
                    half lick2 = (half)saturate(.5 + .5 * sin(_HordeTime * 31.0 - i.positionWS.z * 120.0 + i.positionWS.x * 50.0));
                    half up = saturate(i.fx.z * 1.3h - .12h);
                    half tongue = saturate(up * (.35h + .5h * lick + .35h * lick2) - .12h);
                    emis += lerp(half3(.8h, .1h, .015h), half3(1.3h, .36h, .05h), tongue) * heat * tongue * 1.6h;
                }
                half peak = max(emis.r, 1e-3h);
                emis *= min(1.0h, 1.6h / peak);
                emis.g = min(emis.g, emis.r * .36h);
                emis.b = min(emis.b, emis.r * .08h);
                // fb/tidemass (2026-12-29; the user: "special units are hard to distinguish"): a strain's eyes, seams and sac burn
                // in its own colour (not the mass's ember) and a coloured rim outlines its silhouette, so in a dense horde each
                // one reads at a glance by colour as well as by its shape and size
                half sk = (half)_Strain.a;
                emis = lerp(emis, (half3)_Strain.rgb * glow * 1.7h * flicker, sk);
                color += emis;
                color += (half3)_Strain.rgb * sk * pow(1.0h - nv, 3.2h) * .8h;
                // a hit: its cracks flare and a brief warm rim (trailer pass 4: the flat .6 sheen lit a dark body into a pale
                // cream ghost at the lens; -perf-off mirewet keeps it)
                if (_SE_MireWet > .5)
                {
                    color += (half3)_Ember.rgb * glow * i.fx.y * 2.5h + half3(1.0h, .45h, .15h) * i.fx.y * (.05h + rim * .3h);
                    // close up: a wet chitin glint (a tight highlight over the broad one) and the eyes bright enough to bloom
                    half kc = (half)saturate(1.6 - distance(i.positionWS, _WorldSpaceCameraPos) * .5);
                    color += SE_Specular(n, viewDir, sun, .92h, sun.shadowAttenuation) * kc * .7h;
                    color += (half3)_Ember.rgb * glow * kc * 1.6h * flicker;
                }
                else color += half3(1.0h, .55h, .22h) * i.fx.y * .6h;   // a hit: a brief warm sheen (3x pale washed the bodies out to cream)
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
            struct V2F { float4 positionCS : SV_POSITION; float4 imp : TEXCOORD0; };
            V2F vert(Attributes v, uint instanceID : SV_InstanceID, uint vertexID : SV_VertexID)
            {
                float3 p, n, albedo; float g;
                MC_Vertex(instanceID, vertexID, v.positionOS, v.normalOS, v.vcolor, p, n, g, albedo);
                V2F o;
                o.positionCS = SE_ShadowPositionCS(p, n);
                o.imp = float4(v.positionOS.xy, MC_Facing(_Horde[instanceID].posYaw.w), _Horde[instanceID].motion.w);
                return o;
            }
            half4 frag(V2F i) : SV_Target
            {
                if (_Impostor > .5) { float eg; float3 sn; clip(MC_Silhouette(i.imp.xy, i.imp.z, i.imp.w, _HordeTime, eg, sn) - .5); }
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
            struct Attributes { float3 positionOS : POSITION; float3 normalOS : NORMAL; float4 vcolor : COLOR; };
            struct V2F { float4 positionCS : SV_POSITION; float4 imp : TEXCOORD0; };
            V2F vert(Attributes v, uint instanceID : SV_InstanceID, uint vertexID : SV_VertexID)
            {
                float3 p, n, albedo; float g;
                MC_Vertex(instanceID, vertexID, v.positionOS, v.normalOS, v.vcolor, p, n, g, albedo);
                V2F o;
                o.positionCS = TransformWorldToHClip(p);
                o.imp = float4(v.positionOS.xy, MC_Facing(_Horde[instanceID].posYaw.w), _Horde[instanceID].motion.w);
                return o;
            }
            half4 frag(V2F i) : SV_Target
            {
                if (_Impostor > .5) { float eg; float3 sn; clip(MC_Silhouette(i.imp.xy, i.imp.z, i.imp.w, _HordeTime, eg, sn) - .5); }
                return 0;
            }
            ENDHLSL
        }
    }
}
