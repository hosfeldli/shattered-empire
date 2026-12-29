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
//   * a VOLUME: the mesh only bounds an ellipsoid the fragment intersects (see FBChord), so it thins at every outline;
//     whatever stands in the fire ends the ray (scene depth), so a trunk or a hull shows dark against the flame behind it.
Shader "SE/FireBody"
{
    Properties { [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4 }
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
            float4 data3 : TEXCOORD4;   // x, y root xz, z the flame's radius, w unused
            float4 data4 : TEXCOORD5;   // xy the lean (world units of shift at the full height), zw unused
        };

        // The flame is a VOLUME, not a shell: an ellipsoid (centre a third up the flame, so it is widest low and narrows to
        // its tip; its lower part sinks into the ground) sheared by the lean. The lathe mesh only bounds it (its radius at
        // each height is the ellipsoid's, a little larger); each pixel intersects the view ray with the ellipsoid and samples
        // the world-fixed field along the chord, so the flame thins to nothing at every silhouette (no rim, no ring) and
        // moves with true parallax as the camera turns.
        #define FB_CY .3
        #define FB_RY .7
        float FBProfile(float v) { float e = (v - FB_CY) / FB_RY; return 1.06 * sqrt(saturate(1 - e * e)) + .02; }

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
            // one lean for the whole flame (linear in height, so the volume stays an exact sheared ellipsoid): the wind and
            // a slow roll of the large octave
            float3 q = ft.baseH.xyz * 1.1 + float3(0, -t * f * 1.2, 0);
            float3 roll = float3(FBN(q) - .5, 0, FBN(q + 19.3) - .5);
            float3 lean = (wind * .22 + roll * .35) * H;
            wp += lean * v;
            o.positionWS = wp;
            o.normalWS = float3(c, .2 * v, s);
            o.positionCS = TransformWorldToHClip(wp);
            o.data = float4(v, heat * (.85 + .15 * pulse), f, kind);
            o.data2 = float4(ft.baseH.y, H, H * f * 1.1, ComputeFogFactor(o.positionCS.z));
            o.data3 = float4(ft.baseH.x, ft.baseH.z, R * (.75 + .25 * heat), 0);
            o.data4 = float4(lean.x, lean.z, 0, 0);
            return o;
        }

        // the view ray through the flame's ellipsoid: entry and exit distances along the ray (from the camera)
        float2 FBChord(float3 ro, float3 rd, Varyings i)
        {
            float H = max(i.data2.y, .02), R = max(i.data3.z, .005);
            float3 c = float3(i.data3.x, i.data2.x + H * FB_CY, i.data3.y);
            // into the unsheared, unit-sphere space: shear back by the lean (linear in height), scale the radii to 1
            float2 L = i.data4.xy / H;
            float3 o = ro - c, d = rd;
            o.xz -= L * (ro.y - i.data2.x); d.xz -= L * rd.y;
            float3 s = float3(1 / R, 1 / (H * FB_RY), 1 / R);
            o *= s; d *= s;
            float a = dot(d, d), b = dot(o, d), cc = dot(o, o) - 1;
            float disc = b * b - a * cc;
            if (disc <= 0) return float2(0, -1);
            float sq = sqrt(disc);
            return float2((-b - sq) / a, (-b + sq) / a);
        }

        half4 fragBody(Varyings i, float sideK)
        {
            float3 ro = _WorldSpaceCameraPos;
            float3 rd = normalize(i.positionWS - ro);
            float2 ch = FBChord(ro, rd, i);
            float H = max(i.data2.y, .02), R = max(i.data3.z, .005);
            float tIn = max(ch.x, 0), tOut = ch.y;
            // the ground and whatever stands in the fire end the ray
            float sceneT = 1e6;
            if (_SE_SoftParticles > .5)
            {
                float2 suv = i.positionCS.xy / _ScaledScreenParams.xy;
                float eye = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                float3 fwd = -UNITY_MATRIX_V[2].xyz;
                sceneT = eye / max(dot(rd, fwd), 1e-3);
                tOut = min(tOut, sceneT);
            }
            if (tOut <= tIn) return 0;
            // thickness: the chord through the volume against the flame's own width (1 through its axis, 0 at the outline)
            float thick = saturate((tOut - tIn) / (2 * R));
            float t = _SE_FxTime;
            float rise = i.data2.z;
            float kind = i.data.w;
            float dist = tIn + (tOut - tIn) * .5;
            float near = 1 - saturate((dist - 3) / 12);
            // the world-fixed field, streaked upward (vertical striations) and rising through the flame, taken at two depths
            // along the chord (the near third and the far third), so the flame has depth and its licks parallax
            // two samples near the camera, one (mid-chord) further out where the flame is small on screen
            float n = 0, hgt = 0;
            int ns = near > .01 ? 2 : 1;
            [loop] for (int k = 0; k < ns; k++)
            {
                float3 p = ro + rd * lerp(tIn, tOut, ns == 1 ? .5 : (k == 0 ? .3 : .7));
                // the field's scale follows the flame's size (a big flame has big licks), anchored in the world
                float sc = 1.6 / max(R, .06);
                float3 pa = float3(p.x * sc, (p.y - t * rise) * sc * .42, p.z * sc);
                pa.xz += (FBN(pa * .45 + 3.7) - .5) * 1.6;
                float nk = FBN(pa) * .6 + FBN(float3(pa.x * 2.3, pa.y * 2.0 - t * rise * sc * .3, pa.z * 2.3) + 7.7) * .4;
                // fine detail only near the camera
                nk += (FBN(pa * 5.3 + 2.1) - .5) * .2 * near;
                n += nk / ns;
                hgt += saturate((p.y - i.data2.x) / H) / ns;
            }
            n = .5 + (n - .5) * 2.0;
            float3 p = ro + rd * dist;
            // the density: a solid bed at the root, eroded harder the higher it goes; the tops tear into pockets
            // erosion grows with height: a solid bed at the root, tongues through the body, detached pockets at the top
            float d = thick * .75 + (n - .5) * (1.2 + hgt * 1.2) + (1 - hgt) * .4 - hgt * hgt * 1.1 - .45;
            float cov = smoothstep(0, .22, d) * smoothstep(0, .3, thick);
            // no hard line where the flame meets the ground
            cov *= saturate((sceneT - tIn) / max(H * .1, .02));
            // heat: hottest in the dense core near the root
            float heat = saturate(d * .8 + (1 - hgt) * (1 - hgt) * .3 * thick) * (.55 + .45 * i.data.y);
            // deep red edges, saturated orange body, yellow-white only in the dense core low down
            float3 col = lerp(float3(.36, .035, .004), float3(1.0, .25, .018), saturate(heat * 1.8));
            col = lerp(col, float3(1.0, .45, .07), saturate(heat * 2.2 - 1.45));
            col = lerp(col, float3(1.0, .76, .38), saturate(heat * 4 - 3.5) * saturate(1 - hgt * 2.5));
            float emis = (.55 + 1.6 * saturate(heat * 1.6 - .3)) * (_SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1);
            // pockets cooling at the top run straight into dark smoke (a crown or a building; a smoulder hardly smokes)
            float smoky = kind > .5 && kind < 2.5 ? 1 : .25;
            float soot = smoky * smoothstep(-.35, -.02, d) * (1 - cov) * smoothstep(.45, .9, hgt) * thick;
            float alpha = cov * (.35 + .45 * saturate(d * 2.5)) + soot * .3;
            float3 rgb = MixFog(col * emis, i.data2.w) * cov;
            return half4((half3)(rgb * sideK), (half)(alpha * sideK));
        }
        ENDHLSL

        Pass
        {
            // one pass over the bounding hull's near side (the hull is open at its root, so only the faces a ray enters by cover the
            // whole flame): each pixel once, the volume worked out per pixel
            Name "BodyVolume"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            Cull Back
            ZTest [_ZTest]
            HLSLPROGRAM
            #pragma vertex vertBody
            #pragma fragment fragBack
            #pragma multi_compile_fog
            half4 fragBack(Varyings i) : SV_Target { return fragBody(i, 1); }
            ENDHLSL
        }
    }
}
