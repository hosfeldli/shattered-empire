// fb/firelook (2026-12-29), the step-3 A/B of the fire research (D:/Projects/se_scratch/research/reports/Fire speed and
// shape fixes.md): the same flame bodies as FireBody.shader (the same _SE_FireBodies buffer, places, sizes, heat, lean and
// size-correct puff phase) drawn instead as BAKED cards, so the only difference between the two sides is where the shape comes
// from. Each sub-flame is one card:
//   * a loop of a simulated flame (Unity Labs' CC0 sequences, 8 x 8 frames of 128 x 256: r heat, a coverage), each card at its
//     own frame and mirrored by its seed, played on the body's own puff phase (anim.y, integrated on the CPU) so a card's
//     tempo follows f = 1.5 / sqrt(D) exactly as the volume's does; two frames blended along their optical flow
//     (tools/blender/build_flame_flow.py), never cross-dissolved;
//   * locked to the flame's axis: it turns only about the vertical to face the camera and is sheared by the same curved lean
//     as the volume, so it never shows a face to a camera looking down; past ~50 degrees of pitch it tilts toward the camera
//     (no top-view bake in the CC0 sets) and fades a little as it nears top-down;
//   * depth-tested (trunks, walls and hulls hide it) and soft against the ground; premultiplied over, the same colour by zone
//     and night hold as the volume.
Shader "SE/FireCards"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Name "FireCards"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            ZTest LEqual
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vertCard
            #pragma fragment fragCard
            #pragma multi_compile_fog
            #include "SECommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            struct SEFireBody { float4 baseH; float4 params; float4 anim; float4 shape; };
            StructuredBuffer<SEFireBody> _SE_FireBodies;
            float4 _SE_FxWind;
            float _SE_SoftParticles;
            float4 _SE_TimeOfDay;
            // x atlas frames a puff, y the card's height (x the flame height), z its width (x the height), w the flow on
            float4 _SE_CardParams;
            TEXTURE2D(_SE_CardAtlas); SAMPLER(sampler_SE_CardAtlas);
            TEXTURE2D(_SE_CardFlow); SAMPLER(sampler_SE_CardFlow);
            TEXTURE3D(_SE_FireNoise); SAMPLER(sampler_SE_FireNoise);
            #define SE_CARD_FLOW_RANGE .16
            float FCT(float3 p) { return SAMPLE_TEXTURE3D_LOD(_SE_FireNoise, sampler_SE_FireNoise, p * .125, 0).r; }

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 data : TEXCOORD1;    // x frame (0..64), y heat, z seed, w fog
                float4 data2 : TEXCOORD2;   // x view depth, y root-plane fade height (world), z kind, w fade
            };

            Varyings vertCard(Attributes a, uint id : SV_InstanceID)
            {
                SEFireBody ft = _SE_FireBodies[id];
                Varyings o = (Varyings)0;
                float seed = ft.params.z, heat = ft.params.y, kind = ft.params.w;
                float R0 = max(ft.params.x, .01), Hfull = max(ft.baseH.w, .02);
                float H = Hfull * (.35 + .65 * heat);
                float R = R0 * (.75 + .25 * heat);
                // the same lean as the volume: the wind (small fires lean more) and a slow roll of the large octave
                float phi = ft.anim.y;
                float3 wind = float3(_SE_FxWind.x, 0, _SE_FxWind.z);
                float wl = length(wind);
                float3 q = ft.baseH.xyz * 1.1 + float3(0, -phi * .3, 0);
                float3 roll = float3(FCT(q) - .5, 0, FCT(q + 19.3) - .5) * 3;
                float3 lean = (wind / max(wl, 1e-4) * saturate(wl) * lerp(.95, .6, saturate(R0 / .35)) + roll * .15) * H;
                // the card: as tall as the flame and its tips, as wide as its foot (a sheet or front: its length)
                // as tall as the volume's visible flame (its envelope tops out near .8-1 of H), so the A/B compares like with like
                float Hc = H * _SE_CardParams.y * .8 * (.85 + .3 * frac(seed * .37));
                float Wc = ft.shape.z > 0 ? 2 * ft.shape.z * (.75 + .25 * heat) + R : clamp(2.6 * R, .4 * H, _SE_CardParams.z * H);
                float3 root = ft.baseH.xyz;
                float3 toCam = _WorldSpaceCameraPos - root;
                float3 view = normalize(toCam);
                float2 side2 = normalize(float2(-toCam.z, toCam.x) + 1e-5);
                float3 right = float3(side2.x, 0, side2.y);
                // looking down past ~50 degrees, the card tips toward the camera so it keeps its height on screen
                float down = saturate(view.y);
                float tilt = smoothstep(.72, .97, down) * .75;
                float3 camUp = normalize(cross(right, view));   // in the card plane, perpendicular to the view
                float3 up = normalize(lerp(float3(0, 1, 0), camUp, tilt));
                float v = a.uv.y, u = a.uv.x;
                // the sims carry their own curl: the body's lean at .6
                float3 wp = root + right * ((u - .5) * Wc) + up * (v * Hc) + float3(lean.x, 0, lean.z) * (.6 * Hc / H) * (.1 * v + .9 * pow(v, 1.5));
                o.positionCS = TransformWorldToHClip(wp);
                o.uv = float2(u, v);
                float fr = frac(phi * _SE_CardParams.x / 64 + frac(seed * .6180339)) * 64;
                o.data = float4(fr, heat, seed, ComputeFogFactor(o.positionCS.z));
                o.data2 = float4(-TransformWorldToView(wp).z, H * .08, kind, 1 - smoothstep(.93, 1, down) * .5);
                return o;
            }

            half4 fragCard(Varyings i) : SV_Target
            {
                float2 uv = clamp(i.uv, .004, .996);
                float seed = i.data.z;
                if (frac(seed * .173) > .5) uv.x = 1 - uv.x;
                float fr = i.data.x, f0 = floor(fr), fb = fr - f0, f1 = fmod(f0 + 1, 64);
                float2 cell0 = float2(fmod(f0, 8), floor(f0 / 8)), cell1 = float2(fmod(f1, 8), floor(f1 / 8));
                float2 uv0 = uv, uv1 = uv;
                if (_SE_CardParams.w > .5)
                {
                    float2 dv = ((float2)SAMPLE_TEXTURE2D_LOD(_SE_CardFlow, sampler_SE_CardFlow, (cell0 + uv) / 8, 0).rg - .5) * (2 * SE_CARD_FLOW_RANGE);
                    uv0 = clamp(uv - dv * fb, .004, .996);
                    uv1 = clamp(uv + dv * (1 - fb), .004, .996);
                }
                half4 s0 = SAMPLE_TEXTURE2D(_SE_CardAtlas, sampler_SE_CardAtlas, (cell0 + uv0) / 8);
                half4 s1 = SAMPLE_TEXTURE2D(_SE_CardAtlas, sampler_SE_CardAtlas, (cell1 + uv1) / 8);
                half4 fs = lerp(s0, s1, (half)fb);
                float cover = fs.a;
                // soft where the card meets the ground or whatever stands in the fire
                if (_SE_SoftParticles > .5)
                {
                    float2 suv = i.positionCS.xy / _ScaledScreenParams.xy;
                    float eye = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                    cover *= saturate((eye - i.data2.x) / max(i.data2.y, .015));
                }
                // the sims' emitters are flat-bottomed: their foot is torn away raggedly, never cut straight
                cover *= smoothstep(0, .14, i.uv.y - .03 + (FCT(float3(i.uv.x * 3 + seed * 7.1, 2.3, seed)) - .5) * .1) * i.data2.w;
                if (cover < .003) discard;
                // colour by zone, as the volume: the sim's own heat, cooling toward the tips
                float hv = i.uv.y;
                float zone = 1 - smoothstep(.1, .95, hv);
                // the CC0 sims' heat is saturated through most of the body: spread it so only the thick core runs yellow
                float heat = pow(saturate(fs.r), 1.7) * (.4 + .6 * zone) * (.6 + .4 * i.data.y);
                float3 col = lerp(float3(.25, .02, .003), float3(.85, .16, .015), saturate(heat / .3));
                col = lerp(col, float3(1.0, .36, .04), saturate((heat - .3) / .25));
                col = lerp(col, float3(1.0, .60, .16), saturate((heat - .55) / .25));
                col = lerp(col, float3(1.0, .82, .50), saturate((heat - .88) / .12) * saturate(1 - hv / .22));
                float nightK = saturate(_SE_TimeOfDay.y);
                col.g *= 1 - .1 * nightK * (1 - heat * .5);
                float lumC = dot(col, float3(.3, .55, .15));
                col = max(lerp(lumC.xxx, col, 1 + .3 * nightK), 0);
                float emis = (lerp(.45, .3, nightK) + .95 * heat) * (_SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1);
                float alpha = cover * (.4 + .45 * saturate(heat * 2.2));
                float3 rgb = MixFog(col * emis, i.data.w) * cover;
                return half4((half3)rgb, (half)alpha);
            }
            ENDHLSL
        }
    }
}
