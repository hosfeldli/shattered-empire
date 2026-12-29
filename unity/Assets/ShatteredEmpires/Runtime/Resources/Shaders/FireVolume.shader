// fb/firelook (2026-12-29, redirect B): a big fire near the camera as a raymarched volume (EffectsRenderer.FireVolumes).
// One box per fire (x, z -1..1 over its radius, y 0..1 over its height); its back faces are drawn, so the march works from
// outside and from inside the box. Along the view ray through the box, stopped at the scene depth (so roofs, walls and
// hulls cut it where they stand in front or inside), 12 jittered steps sample a flame density:
//   * a column rooted on the base, narrowing upward and leaning with the wind, split into tongues by rising, domain-warped
//     3D noise (the noise eats it harder toward the top, so it ends in separate licks, never a box edge);
//   * temperature from the density and the height (white-yellow deep in the low core, orange, deep red where it thins),
//     emitted through the blackbody ramp in linear light, and absorbed front to back (the near flame hides the far, and the
//     thin top lets the scene through);
//   * premultiplied over, scaled by the fire's intensity, its fade and the time-of-day fire grade (_SE_BurnFront.y).
Shader "SE/FireVolume"
{
    Properties { [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 8 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Name "FireVolume"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull Front
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "SECommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            struct SEFireVolume { float4 baseRadius; float4 params; };
            StructuredBuffer<SEFireVolume> _SE_FireVolumes;
            float _SE_FxTime;
            float4 _SE_FxWind;
            float _SE_SoftParticles;

            float VH31(float3 p) { p = frac(p * .1031); p += dot(p, p.zyx + 31.32); return frac((p.x + p.y) * p.z); }
            float VN3(float3 p)
            {
                float3 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(lerp(VH31(i), VH31(i + float3(1, 0, 0)), f.x), lerp(VH31(i + float3(0, 1, 0)), VH31(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(VH31(i + float3(0, 0, 1)), VH31(i + float3(1, 0, 1)), f.x), lerp(VH31(i + float3(0, 1, 1)), VH31(i + 1), f.x), f.y), f.z);
            }

            struct Attributes { float3 positionOS : POSITION; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                nointerpolation float4 baseRadius : TEXCOORD1;
                nointerpolation float4 params : TEXCOORD2;
            };

            Varyings vert(Attributes a, uint id : SV_InstanceID)
            {
                SEFireVolume fv = _SE_FireVolumes[id];
                Varyings o;
                float3 wp = fv.baseRadius.xyz + a.positionOS * float3(fv.baseRadius.w, fv.params.x, fv.baseRadius.w);
                o.positionWS = wp;
                o.positionCS = TransformWorldToHClip(wp);
                o.baseRadius = fv.baseRadius;
                o.params = fv.params;
                return o;
            }

            // the flame's density at a point of the box (x, z -1..1, y 0..1); heat out
            float Density(float3 p, float seed, float t, float2 lean, out float heat)
            {
                float y = p.y;
                float2 c = p.xz - lean * y * y;
                // a few roots across the base (the seats of the fire), merging into one column higher up
                float rad = length(c);
                float w = lerp(.85, .18, pow(y, .8));
                float3 q = float3(p.x * 2.2, y * 1.6 - t * .5, p.z * 2.2) + seed;   // slow: a big fire rolls heavily
                q.xz += (VN3(q * .6 + 4.1) - .5) * 1.8;
                float n = VN3(q) * .5 + VN3(q * 2.03 + 9.2) * .3 + VN3(q * 4.1 + 2.7) * .2;
                float shape = saturate(1 - rad / w);
                float d = shape * 1.5 + (n - .5) * 1.5 - y * .95 - .12;
                d = saturate(d * 2.4) * smoothstep(0, .06, y);
                heat = saturate(d * .72 + shape * .22 - y * .45 + (n - .5) * .3);
                return d;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 base = i.baseRadius.xyz;
                float3 scale = float3(i.baseRadius.w, max(i.params.x, 1e-3), i.baseRadius.w);
                float3 ro = (_WorldSpaceCameraPos - base) / scale;
                float3 rdW = normalize(i.positionWS - _WorldSpaceCameraPos);
                float3 rd = rdW / scale;
                // the ray through the box (slabs)
                float3 inv = 1 / (abs(rd) > 1e-6 ? rd : 1e-6);
                float3 t0 = (float3(-1, 0, -1) - ro) * inv, t1 = (float3(1, 1, 1) - ro) * inv;
                float3 tmin = min(t0, t1), tmax = max(t0, t1);
                float tn = max(max(max(tmin.x, tmin.y), tmin.z), 0);
                float tf = min(min(tmax.x, tmax.y), tmax.z);
                // stopped at the scene: t is in world distance units (rd's world length is 1 per t... rescaled below)
                float2 suv = i.positionCS.xy / _ScaledScreenParams.xy;
                if (_SE_SoftParticles > .5)
                {
                    float eye = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                    float3 fwd = -UNITY_MATRIX_V[2].xyz;
                    float sceneT = eye / max(dot(rdW, fwd), 1e-3);   // world distance along the ray (rd's t is world distance)
                    tf = min(tf, sceneT);
                }
                if (tf <= tn) discard;
                const int STEPS = 16;
                float dt = (tf - tn) / STEPS;
                float jit = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(.06711056, .00583715)))) * .5 + .25;   // a fixed, fine dither (a per-frame random start read as grain)
                float t = _SE_FxTime, seed = i.params.z;
                float2 lean = float2(_SE_FxWind.x, _SE_FxWind.z);
                float ll = length(lean);
                lean *= min(ll, 1.5) / max(ll, 1e-4) * .35;
                float3 col = 0;
                float trans = 1;
                // the step's world length: the box-space ray is ro + rd t with rd = world dir / scale, so t is world distance
                for (int k = 0; k < STEPS; k++)
                {
                    float tt = tn + (k + jit) * dt;
                    float3 p = ro + rd * tt;
                    float heat;
                    float d = Density(p, seed, t, lean, heat);
                    if (d > .002)
                    {
                        float sig = d * 9.0 / max(scale.y, .05) * .35;   // optical depth per world unit, by the fire's size
                        float a = 1 - exp(-sig * dt);
                        float h = heat;
                        float3 e = float3(1.5 * h, 1.5 * h * h * h, pow(h, 6));
                        col += trans * a * e;
                        trans *= 1 - a;
                        if (trans < .02) break;
                    }
                }
                float kv = i.params.y * i.params.w;
                float emis = _SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1;
                return half4((half3)(col * kv * emis), (half)((1 - trans) * kv * .85));
            }
            ENDHLSL
        }
    }
}
