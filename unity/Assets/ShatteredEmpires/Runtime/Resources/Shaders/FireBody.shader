// fb/firelook (2026-12-29): the persistent flame bodies (EffectsRenderer.FireBodies), reworked after the user's "the fire is
// way too fast and very cylindrical always" against the research (D:/Projects/se_scratch/research/reports/Fire speed and
// shape fixes.md). Each instance is a VOLUME: a closed lathe only bounds a sheared ellipsoid the fragment intersects
// (FBChord); the flame inside is cut from a noise field by an erosion threshold, so the noise, not the bound, owns the
// outline:
//   * tempo: the fire-puffing law (f = 1.5 / sqrt(D) Hz, D the drawn width in metres at ~12 m a unit). What the eye sees of a
//     real flame rises at a third of its gas speed, .6 of its height a puff (McCaffrey): the field's vertical cell is .6 of
//     the height and it rises one cell a puff, every octave on that one advection; it is two layers half a cycle apart,
//     each re-seeded while unseen (Neyret's regenerated advection, a cycle of two puffs), so the licks are carried up and
//     the outline re-forms slowly. Phase and rise are integrated on the CPU (AdvanceBodies), so nothing jumps as a fire grows;
//   * shape (-perf-off fireshape: the plain column): the bound is ~1.45x wider and 1.5x taller than the flame; the visible
//     flame is an envelope round a CURVED spine (the lean grows with height, 30-45 degrees in the wind, the root dragged a
//     little downwind) with its own profile per instance (centre .2-.4, reach .55-.9 of the height, field stretch); density
//     d = n - (thr0 + thr1 h^2) + k env from high-contrast 3D noise with domain warp; the top saw-tooths (it builds over a
//     puff and drops as its tip breaks away) and the main flame of each body buds ONE clump a puff from inside its top that
//     rises at the flame's own pace, shrinks and cools through dark red into soot - never a stream of short flames;
//   * colour by zone: yellow-white only in the bed below .4 of the height and in fresh clump cores, orange through the
//     body, dark red at the tips; held near LDR (<= ~1.5) for ACES; graded by the time-of-day fire scale (_SE_BurnFront.y);
//   * sheets and fronts (KeepSheet, KeepFront) are the same volume stretched along an axis; a front's field is anchored in
//     the world so neighbouring segments run on as one band; whatever stands in the fire ends the ray (scene depth).
Shader "SE/FireBody"
{
    Properties { [Enum(UnityEngine.Rendering.CompareFunction)] _ZTest ("ZTest", Float) = 4 }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        HLSLINCLUDE
        #pragma target 4.5
        #define FB_DEBUG_ENV 0
        #include "SECommon.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
        // baseH: xyz root (world), w height at full heat; params: x radius (across), y heat, z seed, w kind; anim: x how far
        // the field has risen (in its cells), y the phase in puffs, z the puff rate (Hz), w the field's cells a world unit
        // across; shape: xy the axis a sheet or front runs along (world xz), z its half-length along it (0: round), w flags
        // (1 the field anchored in the world: fronts; 2 the top leans out from the wall: facade sheets; 4 buds the body's clump)
        struct SEFireBody { float4 baseH; float4 params; float4 anim; float4 shape; };
        StructuredBuffer<SEFireBody> _SE_FireBodies;
        float4 _SE_FxWind;
        float _SE_SoftParticles;
        float _SE_FrontStripMix;   // fb/firelook checkpoint 2: how far the fronts are drawn as baked strips (FireStrips.cs)
        float _SE_FireShape;
        float4 _SE_TimeOfDay;   // Atmosphere: y the night weight
        TEXTURE3D(_SE_FireNoise); SAMPLER(sampler_SE_FireNoise);

        float FBH(float3 p) { p = frac(p * .1031); p += dot(p, p.zyx + 31.32); return frac((p.x + p.y) * p.z); }
        // tiling gradient noise (a 64^3 texture of 8 lattice cells: one tap, not eight hashes), ~.5 +- .2
        float FBT(float3 p) { return SAMPLE_TEXTURE3D_LOD(_SE_FireNoise, sampler_SE_FireNoise, p * .125, 0).r; }

        struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float3 positionWS : TEXCOORD0;
            float4 data : TEXCOORD1;    // x the clump's phase (0..1 a puff), y heat, z the visible top (x the height), w kind
            float4 data2 : TEXCOORD2;   // x root height (world y), y flame height, z how far the field has risen (its cells), w fog
            float4 data3 : TEXCOORD3;   // x, y root xz, z the flame's radius (across), w the phase (puffs)
            float4 data4 : TEXCOORD4;   // xy the lean at the flame's height (world xz), z seed, w the field's cells a unit across
            float4 data5 : TEXCOORD5;   // xy the axis (world xz), z the half-length along it, w flags
            float4 data6 : TEXCOORD6;   // x profile centre, y profile reach (x the height), z field stretch, w the bound's widening
        };

        // the bound: an ellipsoid centred .3 up its height, reaching .72 of it, sheared linearly by the lean
        #define FB_CY .3
        #define FB_RY .72
        float FBProfile(float v) { float e = (v - FB_CY) / FB_RY; return 1.06 * sqrt(saturate(1 - e * e)) + .02; }
        uint FBFlags(float w) { return (uint)(w + .5); }

        Varyings vertBody(Attributes a, uint id : SV_InstanceID)
        {
            SEFireBody ft = _SE_FireBodies[id];
            Varyings o = (Varyings)0;
            float seed = ft.params.z, heat = ft.params.y, kind = ft.params.w;
            float R0 = max(ft.params.x, .01), Hfull = max(ft.baseH.w, .02);
            bool shaped = _SE_FireShape > .5;
            uint flags = FBFlags(ft.shape.w);
            float phi = ft.anim.y;
            float h1 = frac(seed * .6180339), h2 = frac(seed * .4142136 + .3), h3 = frac(seed * .7320508 + .6), h4 = frac(seed * .2360680 + .1);
            // the saw-tooth top: the visible height builds over a puff and drops as its tip breaks away (the clump), on a
            // slower surge of a few puffs; the plain column swells on a sine
            float u = frac(phi + h4);
            float saw = u * (1 - smoothstep(.8, 1, u));
            float surge = .07 * sin(6.2832 * phi * .37 + seed * 1.7);
            float pulse = 1 + .09 * sin(6.2832 * phi) + surge;
            float topK = shaped ? .82 + .3 * saw + surge : 1;
            // the field and the bound follow the smooth height (a sawing field would stretch and snap); the plain column pulses
            float H = Hfull * (.35 + .65 * heat) * (shaped ? 1 : pulse);
            float grow = .75 + .25 * heat;
            float R = R0 * grow;
            float2 ax = ft.shape.z > 0 ? ft.shape.xy : float2(1, 0);
            float Rt = ft.shape.z > 0 ? ft.shape.z * grow : R;
            float wide = shaped ? 1.55 : 1;
            float Rb = R * wide, Rtb = ft.shape.z > 0 ? Rt + R * (wide - 1) : Rt * wide;
            float Hb = H * (shaped ? 1.5 : 1);
            // the root cap's centre (uv.y -1) closes the hull
            bool cap = a.uv.y < 0;
            float v = cap ? 0 : a.uv.y;
            float r = cap ? 0 : Rb * FBProfile(v);
            float th = a.uv.x * 6.2832 + frac(seed * .293) * 6.2832;
            float c = cos(th), s = sin(th);
            float3 A = float3(ax.x, 0, ax.y), N = float3(-ax.y, 0, ax.x);
            float3 wp = ft.baseH.xyz + A * (c * r * Rtb / Rb) + N * (s * r) + float3(0, v * Hb, 0);
            // the lean: the wind (small fires lean more, 30-45 degrees in a light wind) and a slow roll of the large octave
            float3 wind = float3(_SE_FxWind.x, 0, _SE_FxWind.z);
            float wl = length(wind);
            float3 q = ft.baseH.xyz * 1.1 + float3(0, -phi * .3, 0);
            float3 roll = float3(FBT(q) - .5, 0, FBT(q + 19.3) - .5) * 3;
            float3 lean;
            if (shaped) lean = (wind / max(wl, 1e-4) * saturate(wl) * lerp(.95, .6, saturate(R0 / .35)) + roll * .15) * H;
            else lean = (wind * (min(wl, 1.5) / max(wl, 1e-4)) * .22 + roll * .35) * H;
            // a facade sheet's top leans out from the wall (its outward normal is the axis turned left)
            if (flags & 2u) lean += N * (.18 * H);
            else if (flags & 1u) lean += N * (.08 * H);   // fb/firelook: a front leans out over the ground it is taking
            // the bound is sheared linearly a little past the curved spine, so it holds the flame and its clump
            wp.xz += lean.xz * (shaped ? 1.1 : 1) * (v * Hb / H);
            o.positionWS = wp;
            o.positionCS = TransformWorldToHClip(wp);
            o.data = float4(u, heat * (shaped ? 1 : .85 + .15 * pulse), topK, kind);
            o.data2 = float4(ft.baseH.y, H, ft.anim.x, ComputeFogFactor(o.positionCS.z));
            o.data3 = float4(ft.baseH.x, ft.baseH.z, R, phi);
            o.data4 = float4(lean.x, lean.z, seed, ft.anim.w > 0 ? ft.anim.w : 1.6 / max(R0, .06));
            o.data5 = float4(ax, Rt, ft.shape.w);
            o.data6 = float4(shaped ? .14 + .16 * h1 : .2 + .2 * h1, shaped ? .66 + .26 * h2 : .55 + .35 * h2, shaped ? .8 + .45 * h3 : 1, wide);
            return o;
        }

        // the view ray through the bound: entry and exit distances along the ray (from the camera)
        float2 FBChord(float3 ro, float3 rd, Varyings i)
        {
            float H = max(i.data2.y, .02), wide = i.data6.w;
            float Hb = H * (wide > 1.01 ? 1.5 : 1), Rb = max(i.data3.z, .005) * wide;
            float Rtb = i.data5.z + max(i.data3.z, .005) * (wide - 1);
            if (i.data5.w < .5 || FBFlags(i.data5.w) == 0) Rtb = Rb;
            float3 c = float3(i.data3.x, i.data2.x + Hb * FB_CY, i.data3.y);
            // into the unsheared, unit-sphere space: shear back by the lean (linear in height), turn to the body's own axes
            // (along, up, across), scale the radii to 1
            float2 L = i.data4.xy * (wide > 1.01 ? 1.1 : 1) / H;
            float3 o = ro - c, d = rd;
            o.xz -= L * (ro.y - i.data2.x); d.xz -= L * rd.y;
            float2 ax = i.data5.xy;
            o = float3(dot(o.xz, ax), o.y, o.z * ax.x - o.x * ax.y);
            d = float3(dot(d.xz, ax), d.y, d.z * ax.x - d.x * ax.y);
            float3 s = float3(1 / max(Rtb, .005), 1 / (Hb * FB_RY), 1 / Rb);
            o *= s; d *= s;
            float a = dot(d, d), b = dot(o, d), cc = dot(o, o) - 1;
            float disc = b * b - a * cc;
            if (disc <= 0) return float2(0, -1);
            float sq = sqrt(disc);
            return float2((-b - sq) / a, (-b + sq) / a);
        }

        // one layer of the flame field at an advected point (all its octaves ride the same advection, as small eddies ride on
        // the large ones): a domain warp (about half a radius across, a third up), the large rolling octave, the octave that
        // cuts the licks, and fine detail near the camera only
        float FBField(float3 pa, float near)
        {
            float3 w = float3(FBT(pa * .45 + 3.7), FBT(pa * .45 + 11.3), FBT(pa * .45 + 23.1)) - .5;
            pa += w * float3(3.0, 1.0, 3.0);
            float nk = FBT(pa) * .6 + FBT(pa * float3(2.3, 2.0, 2.3) + 7.7) * .4;
            if (near > .01) nk += (FBT(pa * 5.3 + 2.1) - .5) * .15 * near;
            return nk;
        }

        half4 fragBody(Varyings i)
        {
            float3 ro = _WorldSpaceCameraPos;
            float3 rd = normalize(i.positionWS - ro);
            float2 ch = FBChord(ro, rd, i);
            float H = max(i.data2.y, .02), R = max(i.data3.z, .005), wide = i.data6.w;
            bool shaped = wide > 1.01;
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
            // thickness through the bound (1 through its axis): only gates the opacity at the bound's own outline
            float thick = saturate((tOut - tIn) / (2 * R * wide));
            #if FB_DEBUG_ENV
            return half4(thick * float3(.6, .3, .1) + frac(i.data4.z * 7.31) * float3(0, .3, .5) * thick, thick * .8);
            #endif
            float off = i.data2.z, phi = i.data3.w, seed = i.data4.z;
            float kind = i.data.w;
            uint flags = FBFlags(i.data5.w);
            float dist = tIn + (tOut - tIn) * .5;
            float near = 1 - saturate((dist - 3) / 12);
            // out at operational range a flame is a few dozen pixels: its tongues sharpen and its clump (a round ball there) goes
            float far = saturate((dist - 5) / 7);
            // the field: carried up through the flame at what the eye sees of a real flame (.6 of its height a puff, every
            // octave at that one speed), two layers of it half a cycle apart, each re-seeded while its weight is nothing
            // (a cycle of two puffs), the blend renormalised so its contrast holds; a front's is anchored in the world
            bool worldField = (flags & 1u) != 0;
            float fseed = worldField ? 0 : seed;
            float phr = phi * .5;
            float fa = frac(phr), wA = 1 - abs(2 * fa - 1), wB = 1 - wA;
            float sA = FBH(float3(floor(phr), fseed, 1.7)) * 17, sB = FBH(float3(floor(phr + .5), fseed, 4.1)) * 17 + 9;
            float wn = rsqrt(wA * wA + wB * wB);
            float cy = i.data6.x, ry = i.data6.y, stretch = i.data6.z, topK = i.data.z, u = i.data.x;
            float2 ax = i.data5.xy, Lt = i.data4.xy;
            bool sheet = i.data5.z > 0 && (flags & 3u) != 0;
            bool clump = shaped && (flags & 4u) != 0;
            float d = -1, hv = 0, hgt = 0, clumpHeat = 0, clumpSoot = 0, env = 0, nv = 0;
            // two depths along the chord very near the camera (the licks parallax), one further out; the two close up as the one
            // takes over (2026-12-30: they switched at one distance, a hard line across the flames that swept over them with the zoom)
            int ns = near > .6 ? 2 : 1;
            float apart = .2 * saturate((near - .6) / .15);
            [loop] for (int k = 0; k < ns; k++)
            {
                float3 p = ro + rd * lerp(tIn, tOut, ns == 1 ? .5 : (k == 0 ? .5 - apart : .5 + apart));
                float hh = (p.y - root) / H;
                // across, about three large cells to the flame's width; up, one to .6 of its height (times its stretch)
                float sc = i.data4.w;
                float2 fxz = worldField ? p.xz : p.xz - i.data3.xy;
                float3 pa = float3(fxz.x * sc, hh / (.6 * stretch) - off, fxz.y * sc);
                float nA = FBField(pa + float3(sA, sA * .73, sA * 1.31), near);
                float nB = FBField(pa + float3(sB, sB * .73, sB * 1.31), near);
                float n = ((wA * nA + wB * nB) - .5) * wn + .5;
                float dk;
                if (shaped)
                {
                    // high contrast, then the erosion threshold against an envelope round the curved spine
                    n = saturate((n - .5) * lerp(1.6, 2.4, far) + .5);
                    float hvk = hh / topK;
                    // fb/firelook step 4: a front's line rises and falls along its length in tongues of their own heights (in the
                    // world, so neighbouring segments continue them), each licking up and dying back over several seconds
                    if (worldField)
                    {
                        float tq = FBT(float3(p.x * 4.6, phi * .1, p.z * 4.6)) * .6 + FBT(float3(p.x * 11.0 + 3.1, phi * .17 + 5.3, p.z * 11.0)) * .4;
                        hvk /= .42 + 1.0 * smoothstep(.3, .85, tq);   // a continuous bed under the tongues
                    }
                    float hk = saturate(hvk);
                    // the puffing wave: necks and bulges (and a sideways kink) carried up with the field, one bulge a puff,
                    // so the body never stands as a column
                    float yv = hh / (.6 * stretch) - off;
                    float2 kink = float2(FBT(float3(seed * 5.1, yv * .7, 1.3)), FBT(float3(seed * 5.1 + 3.7, yv * .7, 6.1))) - .5;
                    float vari = FBT(float3(seed * 3.3 + 9.1, yv, 4.7)) - .5;
                    float2 sp = i.data3.xy + Lt * (.1 + .9 * pow(max(hh, 0), 1.5)) + kink * R * 1.2 * (.2 + hk);
                    float2 rel = p.xz - sp;
                    float along = dot(rel, ax), across = rel.y * ax.x - rel.x * ax.y;
                    // a teardrop round the widest point: rounded below, tapering straight to the tip above
                    float e = (hvk - cy) / ry;
                    float w = e < 0 ? sqrt(saturate(1 - e * e)) : pow(saturate(1 - e), 1.15);
                    float Rv = R * .9 * w * clamp(1 + vari * 1.2 * (.4 + .6 * hk), .55, 1.3);
                    // fb/firelook step 4: a front keeps its length up its height (its tongues make its top) and is flat along it
                    // (a fourth-power end), so neighbouring segments join into one line with no gap at their seams
                    float Rtv = sheet ? i.data5.z * (worldField ? 1.05 : saturate(1 - .3 * hvk)) * smoothstep(-.1, .3, w) : Rv;
                    float al2 = along * along / max(Rtv * Rtv, 1e-6);
                    float qq = across * across / max(Rv * Rv, 1e-6) + (worldField ? al2 * al2 : al2);
                    float envk = 1 - min(qq, 3);
                    // solid in the bed, the noise biting deeper with height until only tongues are left at the top
                    dk = envk + (n - .5) * (.6 + 1.3 * hk) - (.08 + .5 * hk * hk);
                    // the body's clump: the tip that broke away at the last drop, rising .6 of the height a puff, shrinking to
                    // half and cooling into soot
                    if (clump)
                    {
                        float hc = .9 + .5 * u;
                        float2 cxz = i.data3.xy + Lt * (.1 + .9 * pow(hc, 1.5));
                        float rc = R * (.5 - .25 * u) * (.6 + .4 * sqrt(saturate(1 - ((.62 - cy) / ry) * ((.62 - cy) / ry))));
                        float3 dc3 = float3(p.x - cxz.x, (p.y - root - hc * H) / 1.7, p.z - cxz.y);
                        float ec = 1 - dot(dc3, dc3) / max(rc * rc, 1e-6);
                        float dc = (n - .5) * .9 + ec * .9 - .12 - .6 * u - .8 * far;
                        if (dc > dk) { dk = dc; clumpHeat = max(clumpHeat, saturate(ec) * (1 - u)); }
                        clumpSoot = max(clumpSoot, saturate(ec + .3) * smoothstep(.35, .9, u));
                    }
                    hv += saturate(hvk) / ns;
                    env += envk / ns;
                    nv += n / ns;
                }
                else
                {
                    // the plain column (-perf-off fireshape): erosion growing with height through the bound
                    n = .5 + (n - .5) * 2.0;
                    float hk = saturate(hh);
                    dk = thick * .75 + (n - .5) * (1.2 + hk * 1.2) + (1 - hk) * .4 - hk * hk * 1.1 - .45;
                    hv += hk / ns;
                }
                d = k == 0 ? dk : (d + dk) * .5;
                hgt += saturate(hh) / ns;
            }
            float3 p = ro + rd * dist;
            float cov = smoothstep(0, shaped ? lerp(.2, .09, far) : .22, d) * smoothstep(0, shaped ? .15 : .3, thick);
            // no hard line where the flame meets the ground, nor at its root plane
            // (a front's softer: a low flame on a slope was cut off along the line where the rising ground passed through it)
            cov *= saturate((sceneT - tIn) / max(H * (worldField ? .35 : .1), .02));
            cov *= smoothstep(0, .08, (p.y - root) / H);
            float3 col; float emis, heat;
            if (shaped)
            {
                // colour by zone: yellow-white only in the bed below .4 of the height (and in a fresh clump's core), orange
                // through the body, dark red at the tips; held near LDR for ACES (<= ~1.5)
                // the field's own streaks run through the colour too (brighter sheets, duller gaps), so no part is a flat fill
                float core = saturate(d * 1.1);
                float zone = 1 - smoothstep(.1, .95, hv);
                // fb/firelook step 4: a low fire is a smaller flame, hardly a cooler one (the front's and the crowns' low levels
                // drew dull salmon blobs at night)
                heat = max(core * (.3 + .7 * zone) * (.8 + .2 * i.data.y) * (.72 + .5 * nv), clumpHeat * .8);
                col = lerp(float3(.25, .02, .003), float3(.85, .16, .015), saturate(heat / .3));
                col = lerp(col, float3(1.0, .36, .04), saturate((heat - .3) / .25));
                col = lerp(col, float3(1.0, .60, .16), saturate((heat - .55) / .25));
                col = lerp(col, float3(1.0, .82, .50), saturate((heat - .82) / .18) * max(saturate(1 - hv / .3), saturate(clumpHeat * 2 - 1)));
                // the night grade cools and greys the frame (saturation -18, white balance -14): the flame is pushed back
                // to a deep orange against it, its tips darker, so it does not read pale peach in the dark
                float nightK = saturate(_SE_TimeOfDay.y);
                col.g *= 1 - .1 * nightK * (1 - heat * .5);
                float lumC = dot(col, float3(.3, .55, .15));
                col = max(lerp(lumC.xxx, col, 1 + .3 * nightK), 0);
                emis = lerp(.45, .3, nightK) + .95 * heat;
            }
            else
            {
                float bed = exp2(-((hgt - .18) / .2) * ((hgt - .18) / .2));
                heat = saturate(d * .8 + bed * .3 * thick) * (.55 + .45 * i.data.y);
                col = lerp(float3(.36, .035, .004), float3(1.0, .25, .018), saturate(heat * 1.8));
                col = lerp(col, float3(1.0, .45, .07), saturate(heat * 2.2 - 1.45));
                col = lerp(col, float3(1.0, .76, .38), saturate(heat * 4 - 3.5) * saturate(1 - abs(hgt - .18) * 3.5));
                emis = .55 + 1.6 * saturate(heat * 1.6 - .3);
            }
            emis *= _SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1;
            // the tips and the cooling clump run straight into dark smoke (a crown, a building or a facade; a smoulder or
            // the grass hardly smokes)
            float smoky = kind > .5 && kind < 2.5 || abs(kind - 5) < .5 ? 1 : abs(kind - 6) < .5 ? .6 : .25;   // fb/firelook: a forest front's tips smoke too
            float soot = smoky * thick * (smoothstep(-.35, -.02, d) * (1 - cov) * smoothstep(shaped ? .7 : .45, shaped ? 1.05 : .9, hv) + clumpSoot * (1 - cov));
            float alpha = cov * (.45 + .45 * saturate(d * 2.5)) + soot * .3;   // fb/firelook: the night showed through the body
            float3 rgb = MixFog(col * emis, i.data2.w) * cov;
            if (abs(kind - 6) < .5) { float vf = 1 - _SE_FrontStripMix; rgb *= vf; alpha *= vf; }   // the strips take over at combat zoom
            return half4((half3)rgb, (half)alpha);
        }
        ENDHLSL

        Pass
        {
            // one pass over the closed bounding hull's near side: each pixel once, the volume worked out per pixel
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
            half4 fragBack(Varyings i) : SV_Target { return fragBody(i); }
            ENDHLSL
        }
    }
}
