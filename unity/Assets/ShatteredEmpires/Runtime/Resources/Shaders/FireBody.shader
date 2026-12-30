// fb/firelook (2026-12-29): the persistent flame bodies (EffectsRenderer.FireBodies). Matched to real fire footage (the
// lead's comparison: crown fires, a burning convent, a car fire): fire is a sheet of flame, not a shape. Each instance is a
// soft column (a lathe closed at its root, wide at the fuel line, narrowing a little upward) that only bounds the flame; the
// flame inside it is cut from a noise field fixed in the WORLD, so neighbouring columns (the trees of a stand, the cells of
// a front, the seats of a building) read one ragged mass and the front one continuous band:
//   * the tempo is the fire-puffing law (f = 1.5 / sqrt(D) Hz, D the flame's drawn width in metres at the game's scale,
//     ~12 m a unit): a building seat pulses at about 1 Hz, a burning tree at ~.55 Hz, a front cell at ~.45 Hz. What the eye
//     sees of a real flame rises at a third of its gas speed, .6 x its height a puff (McCaffrey), every octave at that one
//     speed; the field is two layers half a puff apart, each re-seeded unseen, so the outline re-forms once a puff (a tree's
//     every ~1.8 s) while its licks are carried up. Phase and rise are integrated on the CPU (AdvanceBodies);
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
        #define FB_DEBUG_ENV 0
        #define FB_REGEN .5
        #define FB_DBG_NOFINE 0
        #define FB_DBG_NOADV 0
        #define FB_DBG_NOPHASE 0
        #include "SECommon.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        // baseH: xyz root (world), w height at full heat; params: x radius, y heat, z seed, w kind; anim: x how far the field
        // has risen (in its own cells, .6 of the flame's height each), y the phase in puffs, z the puff rate (Hz) - integrated
        // on the CPU (AdvanceBodies), so a flame that grows or dies back never jumps its field
        // anim.w: the field's cells a world unit across; shape: xy the axis a sheet or front runs along (world xz), z its
        // half-length along it (0: a round body), w flags (1 the field anchored in the world: fronts; 2 the top leans out
        // from the wall: facade sheets)
        struct SEFireBody { float4 baseH; float4 params; float4 anim; float4 shape; };
        StructuredBuffer<SEFireBody> _SE_FireBodies;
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
            float4 data2 : TEXCOORD3;   // x root height (world y), y flame height, z how far the field has risen (its cells), w fog
            float4 data3 : TEXCOORD4;   // x, y root xz, z the flame's radius, w the phase (puffs)
            float4 data4 : TEXCOORD5;   // xy the lean (world units of shift at the full height), z seed, w the field's cells a unit across
            float4 data5 : TEXCOORD6;   // xy the axis (world xz), z the drawn half-length along it, w flags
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
            SEFireBody ft = _SE_FireBodies[id];
            Varyings o = (Varyings)0;
            float seed = ft.params.z, heat = ft.params.y, kind = ft.params.w;
            float R = max(ft.params.x, .01), Hfull = max(ft.baseH.w, .02);
            // the puffing law (f = 1.5 / sqrt(D), D the drawn width in metres at ~12 m a unit), integrated on the CPU
            float phi = ft.anim.y;
            float ph = 6.2832 * phi;
            // the flame swells with each puff and surges on a slower swell of a few puffs
            float pulse = 1 + .09 * sin(ph) + .07 * sin(ph * .37 + seed * 1.7);
            float H = Hfull * (.35 + .65 * heat) * pulse;
            // the root cap's centre (uv.y -1) closes the hull
            bool cap = a.uv.y < 0;
            float v = cap ? 0 : a.uv.y;
            float grow = .75 + .25 * heat;
            float r = cap ? 0 : R * FBProfile(v) * grow;
            float th = a.uv.x * 6.2832 + frac(seed * .293) * 6.2832;
            float c = cos(th), s = sin(th);
            // a sheet or a front is the same volume stretched along its axis
            float2 ax = ft.shape.z > 0 ? ft.shape.xy : float2(1, 0);
            float Rt = ft.shape.z > 0 ? ft.shape.z * grow : R * grow;
            float3 A = float3(ax.x, 0, ax.y), N = float3(-ax.y, 0, ax.x);
            float3 wp = ft.baseH.xyz + A * (c * r * Rt / (R * grow)) + N * (s * r) + float3(0, v * H, 0);
            // the wind leans the column's upper part; a slow roll of the large octave bends it
            float3 wind = float3(_SE_FxWind.x, 0, _SE_FxWind.z);
            float wl = length(wind);
            wind *= min(wl, 1.5) / max(wl, 1e-4);
            // one lean for the whole flame (linear in height, so the volume stays an exact sheared ellipsoid): the wind and
            // a slow roll of the large octave
            float3 q = ft.baseH.xyz * 1.1 + float3(0, -phi * .3, 0);
            float3 roll = float3(FBN(q) - .5, 0, FBN(q + 19.3) - .5);
            float3 lean = (wind * .22 + roll * .35) * H;
            // a facade sheet's top leans out from the wall (its outward normal is the axis turned left)
            if (ft.shape.w > 1.5) lean += N * (.18 * H);
            wp += lean * v;
            o.positionWS = wp;
            o.normalWS = float3(c, .2 * v, s);
            o.positionCS = TransformWorldToHClip(wp);
            o.data = float4(v, heat * (.85 + .15 * pulse), ft.anim.z, kind);
            o.data2 = float4(ft.baseH.y, H, ft.anim.x, ComputeFogFactor(o.positionCS.z));
            o.data3 = float4(ft.baseH.x, ft.baseH.z, R * (.75 + .25 * heat), phi);
            o.data4 = float4(lean.x, lean.z, seed, ft.anim.w > 0 ? ft.anim.w : 1.6 / max(R, .06));
            o.data5 = float4(ax, Rt, ft.shape.w);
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
            // into the body's own axes (along, up, across), then the radii to 1
            float2 ax = i.data5.xy;
            o = float3(dot(o.xz, ax), o.y, o.z * ax.x - o.x * ax.y);
            d = float3(dot(d.xz, ax), d.y, d.z * ax.x - d.x * ax.y);
            float3 s = float3(1 / max(i.data5.z, .005), 1 / (H * FB_RY), 1 / R);
            o *= s; d *= s;
            float a = dot(d, d), b = dot(o, d), cc = dot(o, o) - 1;
            float disc = b * b - a * cc;
            if (disc <= 0) return float2(0, -1);
            float sq = sqrt(disc);
            return float2((-b - sq) / a, (-b + sq) / a);
        }

        // one layer of the flame field at an advected point (all its octaves ride the same advection, as small eddies ride on
        // the large ones): a slow horizontal warp, the large rolling octave, the octave that cuts the licks, and fine detail
        // near the camera only
        float FBField(float3 pa, float near)
        {
            pa.xz += (FBN(pa * .45 + 3.7) - .5) * 1.6;
            float nk = FBN(pa) * .6 + FBN(pa * float3(2.3, 2.0, 2.3) + 7.7) * .4;
            if (near > .01) nk += (FBN(pa * 5.3 + 2.1) - .5) * .12 * near;
            return nk;
        }

        half4 fragBody(Varyings i, float sideK)
        {
            float3 ro = _WorldSpaceCameraPos;
            float3 rd = normalize(i.positionWS - ro);
            float2 ch = FBChord(ro, rd, i);
            float H = max(i.data2.y, .02), R = max(i.data3.z, .005);
            float tIn = max(ch.x, 0), tOut = ch.y;
            // the flame stands on its root: the chord ends at the root plane, so the volume thins to nothing at its foot rather
            // than ending in a flat-cut bright base (the "cups" over raised seats)
            float root = i.data2.x;
            if (abs(rd.y) > 1e-5)
            {
                float tr = (root - ro.y) / rd.y;
                if (rd.y < 0) tOut = min(tOut, tr); else tIn = max(tIn, tr);
            }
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
            #if FB_DEBUG_ENV
            return half4(thick * float3(.6, .3, .1) + frac(i.data4.z * 7.31) * float3(0, .3, .5) * thick, thick * .8);
            #endif
            float off = i.data2.z, phi = i.data3.w, seed = i.data4.z;
            float kind = i.data.w;
            float dist = tIn + (tOut - tIn) * .5;
            float near = 1 - saturate((dist - 3) / 12);
            #if FB_DBG_NOFINE
            near = 0;
            #endif
            #if FB_DBG_NOADV
            off = 0;
            #endif
            #if FB_DBG_NOPHASE
            phi = .25;
            #endif
            // the field: world-anchored, streaked upward, and carried up through the flame at what the eye sees of a real flame
            // (.6 x its height a puff, every octave at that one speed). It is two layers of the same field half a puff apart,
            // each re-seeded while its weight is nothing (Neyret's regenerated advection): the large outline re-forms once a
            // puff while the licks in it are carried up, never re-forming between frames
            // a front's field is anchored in the world (one clock for all fronts), so neighbouring segments run on as one line
            bool worldField = i.data5.w > .5 && i.data5.w < 1.5;
            if (worldField) seed = 0;
            float phr = phi * FB_REGEN;
            float fa = frac(phr), wA = 1 - abs(2 * fa - 1), wB = 1 - wA;
            float sA = FBH(float3(floor(phr), seed, 1.7)) * 17, sB = FBH(float3(floor(phr + .5), seed, 4.1)) * 17 + 9;
            float wn = rsqrt(wA * wA + wB * wB);
            // two depths along the chord very near the camera (the licks parallax), one further out
            float n = 0, hgt = 0;
            int ns = near > .6 ? 2 : 1;
            [loop] for (int k = 0; k < ns; k++)
            {
                float3 p = ro + rd * lerp(tIn, tOut, ns == 1 ? .5 : (k == 0 ? .3 : .7));
                // the field's scale follows the flame's size, anchored on its root: across, about three of the large cells to its
                // width at full heat; up, one large cell to .6 of its height (the distance it rises in a puff), so a lick (the
                // second octave, ~.3 of the height) moves about a fifth of its own length between 8 fps frames and stays the same
                // lick. The rise (off) is counted in those cells, integrated on the CPU
                float sc = i.data4.w;
                float2 fxz = worldField ? p.xz : p.xz - i.data3.xy;
                float3 pa = float3(fxz.x * sc, (p.y - root) / (.6 * H) - off, fxz.y * sc);
                float nA = FBField(pa + float3(sA, sA * .73, sA * 1.31), near);
                float nB = FBField(pa + float3(sB, sB * .73, sB * 1.31), near);
                // the two layers' blend renormalised, so the contrast holds through the cross-fade
                n += ((wA * nA + wB * nB) - .5) * wn / ns;
                hgt += saturate((p.y - root) / H) / ns;
            }
            n = .5 + n * 2.0;
            float3 p = ro + rd * dist;
            // erosion grows with height: a solid bed low down, tongues through the body, detached pockets at the top
            float d = thick * .75 + (n - .5) * (1.2 + hgt * 1.2) + (1 - hgt) * .4 - hgt * hgt * 1.1 - .45;
            float cov = smoothstep(0, .22, d) * smoothstep(0, .3, thick);
            // no hard line where the flame meets the ground, nor at its root plane
            cov *= saturate((sceneT - tIn) / max(H * .1, .02));
            cov *= smoothstep(0, .08, (p.y - root) / H);
            // heat: hottest in the dense bed a little above the root (.1-.25 of the height), not at its foot
            float bed = exp2(-((hgt - .18) / .2) * ((hgt - .18) / .2));
            float heat = saturate(d * .8 + bed * .3 * thick) * (.55 + .45 * i.data.y);
            // deep red edges, saturated orange body, yellow-white only in the dense bed low down
            float3 col = lerp(float3(.36, .035, .004), float3(1.0, .25, .018), saturate(heat * 1.8));
            col = lerp(col, float3(1.0, .45, .07), saturate(heat * 2.2 - 1.45));
            col = lerp(col, float3(1.0, .76, .38), saturate(heat * 4 - 3.5) * saturate(1 - abs(hgt - .18) * 3.5));
            float emis = (.55 + 1.6 * saturate(heat * 1.6 - .3)) * (_SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1);
            // pockets cooling at the top run straight into dark smoke (a crown or a building; a smoulder hardly smokes)
            float smoky = kind > .5 && kind < 2.5 || abs(kind - 5) < .5 ? 1 : .25;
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
