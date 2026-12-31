// fb/firelook (2026-12-29): the 3D flame tongue's shared parts (SE/FlameTongue: particle tongues; SE/FireBody: the
// persistent flame bodies): the noise, the teardrop profile, the varyings and the shading.
#ifndef SE_FLAME_TONGUE_INCLUDED
#define SE_FLAME_TONGUE_INCLUDED
#pragma target 4.5
#include "SECommon.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
struct SEParticle
{
    float4 posBirth;   // xyz start (world), w birth time
    float4 velLife;    // xyz start velocity (world), w lifetime
    float4 color0;     // rgb at birth, a opacity
    float4 color1;     // rgb at death, a kind
    float4 motion;     // size, grow, drag, rise
    float4 spin;       // rotation, spin, seed, heat
    float4 stretch;    // w flags: 16 a body tongue (the alpha flame body: cooler, more opaque, sooty top)
    float4 ground;
};
StructuredBuffer<SEParticle> _Particles;
float _SE_FxTime;
float4 _SE_FxRing;
float4 _SE_FxWrap;
float4 _SE_FxWind;
float _SE_SoftParticles;

float SE_TH31(float3 p) { p = frac(p * .1031); p += dot(p, p.zyx + 31.32); return frac((p.x + p.y) * p.z); }
float SE_TN3(float3 p)
{
    float3 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(lerp(SE_TH31(i), SE_TH31(i + float3(1, 0, 0)), f.x), lerp(SE_TH31(i + float3(0, 1, 0)), SE_TH31(i + float3(1, 1, 0)), f.x), f.y),
                lerp(lerp(SE_TH31(i + float3(0, 0, 1)), SE_TH31(i + float3(1, 0, 1)), f.x), lerp(SE_TH31(i + float3(0, 1, 1)), SE_TH31(i + 1), f.x), f.y), f.z);
}
// the teardrop's radius up its height (0 root .. 1 tip): a full rounded foot low down, tapering to a point
float SE_TProfile(float v)
{
    return sqrt(saturate(v * 7.0)) * pow(saturate(1 - v), 1.15) * (1 + .5 * (1 - v)) * .8;
}

struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
struct Varyings
{
    float4 positionCS : SV_POSITION;
    float3 positionWS : TEXCOORD0;
    float3 normalWS : TEXCOORD1;
    float4 data : TEXCOORD2;    // x height up the tongue, y life fraction, z seed, w 1 body
    float4 data2 : TEXCOORD3;   // x heat bias, y opacity, z tongue height, w fog
    float4 misc : TEXCOORD4;    // x the time scale of its motion (1 a particle tongue; slower for a big persistent body), y brightness
    float3 base : TEXCOORD5;    // the tongue's base (world): its licks are drawn from it
};

half4 fragTongue(Varyings i, float backK)
{
    float3 V = normalize(_WorldSpaceCameraPos - i.positionWS);
    float f = abs(dot(normalize(i.normalWS), V));
    float v = i.data.x, u = i.data.y, seed = i.data.z, H = max(i.data2.z, .02);
    float t = _SE_FxTime * i.misc.x;
    // licks: noise stretched up the flame and rising through it, domain-warped so it curls
    // (2026-12-30) from the tongue's base: the world position over a height that grows with the tongue slid the licks by
    // hundreds of cells a second (flashing); from the base they only scale with the flame
    float3 q = (i.positionWS - i.base) / H;
    float3 np = float3(q.x * 5.5, q.y * 1.3 - t * 2.6, q.z * 5.5) + seed * 1.7;
    np.xz += (SE_TN3(np * .45 + 7.3) - .5) * 2.2;
    float n = SE_TN3(np) * .5 + SE_TN3(np * 2.07 + 11.1) * .3 + SE_TN3(np * 4.3 + 3.7) * .2;
    n = .5 + (n - .5) * 1.35;   // the sum of octaves is flat: its contrast restored, so the top tears into separate licks
    float thick = pow(f, .9);
    float lift = saturate((u - .55) / .45) * .7;
    // eroded harder up the tongue, later in its life and toward its silhouette (the edges go first)
    float er = n + (1 - v) * 1.15 - .6 - v * .45 - u * .3 - (1 - thick) * .55;
    float cov = smoothstep(0, .5, er) * saturate(thick * 1.4);   // a soft edge (a steep cut showed the noise cells as jagged scales)
    cov *= smoothstep(lift, lift + .2, v) * (1 - smoothstep(.8, 1, u)) * smoothstep(0, .05, v);
    if (_SE_SoftParticles > .5)
    {
        float2 suv = i.positionCS.xy / _ScaledScreenParams.xy;
        float scene = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
        float me = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
        cov *= saturate((scene - me) / (H * .15));
    }
    cov *= backK;
    clip(cov - .004);
    float heat = saturate(thick * .78 * (1.05 - v) + (n - .5) * .5 + i.data2.x);
    float3 col = float3(1.5 * heat, 1.5 * heat * heat * heat, pow(heat, 6));
    // a body tongue's cooled top is soot: dark, and more opaque
    float soot = i.data.w * saturate((.3 - heat) * 4) * smoothstep(.35, .8, v);
    col *= 1 - soot * .85;
    float emis = _SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1;
    col = MixFog(col * emis * i.misc.y, i.data2.w);
    float alpha = cov * saturate(i.data2.y + soot * .3);
    return half4((half3)(col * cov), (half)alpha);
}
#endif
