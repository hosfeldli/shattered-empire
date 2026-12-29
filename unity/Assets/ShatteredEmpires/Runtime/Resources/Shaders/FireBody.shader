// fb/firelook (2026-12-29): the persistent flame bodies (EffectsRenderer.FireBodies). Matched to real fire footage (the
// lead's comparison: crown fires, a burning convent, a car fire): fire is a sheet of flame, not a shape. Each instance is a
// soft column (an open lathe, wide at its root on the fuel line, narrowing a little upward) that only bounds the flame; the
// flame inside it is cut from a noise field fixed in the WORLD, so neighbouring columns (the trees of a stand, the cells of
// a front, the seats of a building) read one ragged mass and the front one continuous band:
//   * the tempo is the fire-puffing law (f ~ 1.68 / sqrt(D) Hz, D the flame's width in metres at the game's scale, ~12 m a
//     unit): a building seat pulses at about 1 Hz, a burning tree at ~.6 Hz, a front cell at ~.45 Hz; the field rises
//     through the flame at that rate (a lick climbs it in about a second) and the flame's height and light swell with it;
//   * one large, slow octave rolls the shape, a mid octave cuts the licks; fine detail only at the edges and near the camera;
//   * erosion grows with height: the root is a solid bed on the fuel line, the body tears upward into vertical streaks and
//     the tops break into detached pockets, which cool through dark red straight into dark smoke (crowns and buildings);
//   * colour: deep saturated orange through the body, yellow-white only in the dense core near the root, dark red at the
//     thin edges; emissive and semi-transparent (premultiplied), graded by the time-of-day fire scale (_SE_BurnFront.y);
//   * the far side is drawn full and the near side faint, so a trunk, a wall or a hull standing in the fire shows dark
//     against the bright flame behind it (backlit), the fire wrapping it rather than pasted over it.
Shader "SE/FireBody"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        HLSLINCLUDE
        #pragma target 4.5
        #include "SECommon.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        struct SEFireTongue { float4 baseH; float4 params; };
        StructuredBuffer<SEFireTongue> _SE_FireTongues;
        float _SE_FxTime;
        float4 _SE_FxWind;
        float _SE_SoftParticles;

        float FBH(float3 p) { p = frac(p * .1031); p += dot(p, p.zyx + 31.32); return frac((p.x + p.y) * p.z); }
        float FBN(float3 p)
        {
            float3 i = floor(p), f = frac(p);
            f = f * f * (3 - 2 * f);
            return lerp(lerp(lerp(FBH(i), FBH(i + float3(1, 0, 0)), f.x), lerp(FBH(i + float3(0, 1, 0)), FBH(i + float3(1, 1, 0)), f.x), f.y),
                        lerp(lerp(FBH(i + float3(0, 0, 1)), FBH(i + float3(1, 0, 1)), f.x), lerp(FBH(i + float3(0, 1, 1)), FBH(i + 1), f.x), f.y), f.z);
        }

        struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float3 normalWS : TEXCOORD1;
            float4 data : TEXCOORD2;    // x height fraction, y heat (with the pulse), z the pulse rate (Hz), w kind
            float4 data2 : TEXCOORD3;   // x root height (world y), y flame height, z rise (world units per second), w fog
        };

        // the column's radius up its height: full at the root, a little narrower at the top
        // closed at the tip (a rounded dome, so no open rim ever shows from the RTS camera above)
        float FBProfile(float v) { return (1 - .35 * v * v) * sqrt(saturate((1 - v) * 3.2)); }

        Varyings vertBody(Attributes a, uint id : SV_InstanceID)
        {
            SEFireTongue ft = _SE_FireTongues[id];
            Varyings o = (Varyings)0;
            float seed = ft.params.z, heat = ft.params.y, kind = ft.params.w;
            float R = max(ft.params.x, .01), Hfull = max(ft.baseH.w, .02);
            // the puffing law: D in metres at ~12 m a unit
            float D = max(2 * R * 12.0, .3);
            float f = 1.68 / sqrt(D);
            float t = _SE_FxTime;
            float ph = 6.2832 * f * t + seed;
            // the flame swells with each puff and surges on a slower swell of a few puffs
            float pulse = 1 + .09 * sin(ph) + .07 * sin(ph * .37 + seed * 1.7);
            float H = Hfull * (.35 + .65 * heat) * pulse;
            float r = R * FBProfile(a.uv.y) * (.75 + .25 * heat);
            float th = a.uv.x * 6.2832 + frac(seed * .293) * 6.2832;
            float c = cos(th), s = sin(th);
            float v = a.uv.y;
            float3 wp = ft.baseH.xyz + float3(c * r, v * H, s * r);
            // the wind leans the column's upper part; a slow roll of the large octave bends it
            float3 wind = float3(_SE_FxWind.x, 0, _SE_FxWind.z);
            float wl = length(wind);
            wind *= min(wl, 1.5) / max(wl, 1e-4);
            float3 q = wp * 1.1 + float3(0, -t * f * 1.2, 0);
            float3 roll = float3(FBN(q) - .5, 0, FBN(q + 19.3) - .5);
            wp += (wind * .3 + roll * .5) * H * v * v;
            o.positionWS = wp;
            o.normalWS = float3(c, .2 * v, s);
            o.positionCS = TransformWorldToHClip(wp);
            o.data = float4(v, heat * (.85 + .15 * pulse), f, kind);
            o.data2 = float4(ft.baseH.y, H, H * f * 1.1, ComputeFogFactor(o.positionCS.z));
            return o;
        }

        half4 fragBody(Varyings i, float sideK)
        {
            float3 V = normalize(_WorldSpaceCameraPos - i.positionWS);
            float3 N = normalize(i.normalWS);
            // soft at the silhouettes: the outline dissolves rather than drawing an edge
            float thick = smoothstep(.05, .75, saturate(abs(dot(N, V))));
            float H = max(i.data2.y, .02);
            float hgt = saturate((i.positionWS.y - i.data2.x) / H);
            float t = _SE_FxTime;
            float rise = i.data2.z;
            float kind = i.data.w;
            // the world-fixed field, streaked upward (vertical striations) and rising through the flame
            float3 p = i.positionWS;
            float3 pa = float3(p.x * 2.6, (p.y - t * rise) * .85, p.z * 2.6);
            pa.xz += (FBN(pa * .5 + 3.7) - .5) * 1.4;
            float n = FBN(pa) * .62 + FBN(float3(pa.x * 3.1, pa.y * 2.2 - t * rise * .6, pa.z * 3.1) + 7.7) * .38;
            float dist = distance(_WorldSpaceCameraPos, p);
            // fine detail only at the edges, and only near the camera
            float near = 1 - saturate((dist - 3) / 12);
            n += (FBN(pa * 7.3 + 2.1) - .5) * .18 * near;
            n = .5 + (n - .5) * 1.45;
            // the density: a solid bed at the root, eroded harder the higher it goes; the tops tear into pockets
            float d = thick * .7 + (n - .5) * 1.5 + (1 - hgt) * .45 - hgt * hgt * 1.25 - .32;
            d *= smoothstep(0, .025, hgt);
            float cov = smoothstep(0, .35, d) * thick;
            if (_SE_SoftParticles > .5)
            {
                float2 suv = i.positionCS.xy / _ScaledScreenParams.xy;
                float scene = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                float me = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                cov *= saturate((scene - me) / max(H * .08, .015));
            }
            // heat: hottest in the dense core near the root
            float heat = saturate(d * .7 + (1 - hgt) * .18 * thick) * (.5 + .4 * i.data.y);
            // deep red edges, saturated orange body, yellow-white only in the dense core low down
            float3 col = lerp(float3(.36, .035, .004), float3(1.0, .27, .02), saturate(heat * 1.8));
            col = lerp(col, float3(1.0, .52, .11), saturate(heat * 2.4 - 1.5));
            col = lerp(col, float3(1.0, .80, .45), saturate(heat * 4 - 3.4) * saturate(1 - hgt * 2));
            float emis = (.9 + 1.1 * saturate(heat * 2 - 1)) * (_SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1);
            // pockets cooling at the top run straight into dark smoke (a crown or a building; a smoulder hardly smokes)
            float smoky = kind > .5 && kind < 2.5 ? 1 : .25;
            float soot = smoky * smoothstep(-.35, -.02, d) * (1 - cov) * smoothstep(.45, .9, hgt) * thick;
            float alpha = cov * .55 + soot * .3;
            float3 rgb = MixFog(col * emis, i.data2.w) * cov;
            return half4((half3)(rgb * sideK), (half)(alpha * sideK));
        }
        ENDHLSL

        Pass
        {
            // the far side first, full: what stands in the fire shows dark against it
            Name "BodyBack"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Front
            HLSLPROGRAM
            #pragma vertex vertBody
            #pragma fragment fragBack
            #pragma multi_compile_fog
            half4 fragBack(Varyings i) : SV_Target { return fragBody(i, 1); }
            ENDHLSL
        }
        Pass
        {
            // the near side faint
            Name "BodyFront"
            Tags { "LightMode" = "UniversalForward" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            HLSLPROGRAM
            #pragma vertex vertBody
            #pragma fragment fragFront
            #pragma multi_compile_fog
            half4 fragFront(Varyings i) : SV_Target { return fragBody(i, .45); }
            ENDHLSL
        }
    }
}
