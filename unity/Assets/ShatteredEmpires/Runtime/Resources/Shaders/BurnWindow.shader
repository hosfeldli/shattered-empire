// fb/buildingfire rework (2026-12-29; the research report's "gutted interior" row: glow and small flames seen only through the
// openings, the frames occluding them, as Uncharted 3 made a wall burn from the inside): the room behind a burning window
// (EffectsRenderer.BurnSurface.cs DrawBurnWindows). One instanced quad lies on each opening's glass, a hair in front of it,
// depth-tested, so the window bars, the reveal and anything in front hide it; it draws the room behind the glass by ray
// casting a box (interior mapping: a back wall at the room's depth, side walls a little wider than the opening, a floor under
// the sill and a ceiling over the head), so the room shifts behind the frame as the camera moves. By the room's stage:
//   0 growth: dark smoke banking down from the ceiling with a hot orange layer glowing under it and a small flame at the
//     fire's seat on the floor;
//   1 flaming: the room full of fire, tongues rising off the floor up the walls and a rolling layer under the ceiling,
//     yellow-white low, orange, dull red at the tips;
//   2 burnt out: a charred dark room, ember speckle breathing on the floor and the lower walls, now and then one or two small
//     flames that die back, all cooling as it ages.
// Every noise octave is advected at one speed (a window flame's ~.29 units a second, each window its own ±12 % rate and
// seed). Emissive, held at one brightness day and night (the fire grade, _SE_BurnFront.y); fogged; fades out between 35 and
// 60 units from the camera, where InstancedLit's window glow carries on alone.
Shader "SE/BurnWindow"
{
    Properties { }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-70" }
        Pass
        {
            Name "Room"
            Tags { "LightMode" = "SRPDefaultUnlit" }
            Blend One OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            // a: xyz the glass centre (world), w half width; b: x, z outward normal (world), y half height, w stage + progress;
            // c: x seed, y the building's heat, z rate, w room depth
            struct SEWin { float4 a; float4 b; float4 c; };
            StructuredBuffer<SEWin> _SE_BurnWin;
            float4 _SE_BurnFront;

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 local : TEXCOORD1;                       // on the glass: across, up (world units from its centre)
                nointerpolation float4 frame : TEXCOORD2;       // xz outward normal, y half height, w half width
                nointerpolation float4 data : TEXCOORD3;        // x seed, y stage + progress, z rate, w depth
                nointerpolation float2 more : TEXCOORD4;        // x heat, y distance fade
                float fogCoord : TEXCOORD5;
            };

            float BWHash(float2 p) { p = frac(p * float2(.1031, .1030)); p += dot(p, p.yx + 33.33); return frac((p.x + p.y) * p.x); }
            float BWNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                f = f * f * (3 - 2 * f);
                return lerp(lerp(BWHash(i), BWHash(i + float2(1, 0)), f.x), lerp(BWHash(i + float2(0, 1)), BWHash(i + 1), f.x), f.y);
            }
            // the fire's colour by its heat: dull red, orange, yellow, near-white only where it is hottest (kept near LDR)
            float3 BWRamp(float h)
            {
                float3 c = lerp(float3(.28, .03, .005), float3(.95, .28, .03), saturate(h * 2.0));
                c = lerp(c, float3(1, .58, .14), saturate(h * 2.2 - .9));
                return lerp(c, float3(1, .84, .55), saturate(h * 3.0 - 2.1));
            }

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                SEWin w = _SE_BurnWin[id];
                float3 n = normalize(float3(w.b.x, 0, w.b.y) + 1e-5);
                float3 t = float3(-n.z, 0, n.x);
                float2 l = float2(v.uv.x * w.a.w, v.uv.y * w.b.z);
                float3 wp = w.a.xyz + t * l.x + float3(0, l.y, 0) + n * .0015;
                Varyings o;
                o.positionCS = TransformWorldToHClip(wp);
                o.positionWS = wp;
                o.local = l;
                o.frame = float4(n.x, w.b.z, n.z, w.a.w);
                o.data = float4(w.c.x, w.b.w, w.c.z, w.c.w);
                float dist = distance(_WorldSpaceCameraPos, wp);
                o.more = float2(w.c.y, 1 - saturate((dist - 35) / 25));
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 n = float3(i.frame.x, 0, i.frame.z), tg = float3(-n.z, 0, n.x);
                float halfH = i.frame.y, halfW = i.frame.w;
                float seed = i.data.x, stage = floor(i.data.y), prog = frac(i.data.y), rate = i.data.z, D = i.data.w;
                float alive = saturate(i.more.x * 1.4);   // the building's fire now: a room dims as the fire goes out
                float time = _Time.y * rate + seed * 3.7;
                // the ray into the room, in the window's frame (x across, y up, z out of the wall)
                float3 V = normalize(i.positionWS - _WorldSpaceCameraPos);
                float vx = dot(V, tg), vy = V.y, vz = min(dot(V, n), -.08);
                float W = halfW * 1.3 + .008, floorY = -halfH * 1.4, ceilY = halfH * 1.15;
                float2 o2 = i.local;
                float tb = D / -vz;
                float tx = abs(vx) > 1e-4 ? ((vx > 0 ? W : -W) - o2.x) / vx : 1e5;
                float ty = abs(vy) > 1e-4 ? ((vy > 0 ? ceilY : floorY) - o2.y) / vy : 1e5;
                float th = max(min(tb, min(tx, ty)), 0);
                float3 h = float3(o2.x + vx * th, o2.y + vy * th, vz * th);
                bool onFloor = ty <= min(tb, tx) && vy < 0, onCeil = ty <= min(tb, tx) && vy > 0;
                float yy = saturate((h.y - floorY) / (ceilY - floorY));   // 0 the floor .. 1 the ceiling
                float deep = saturate(-h.z / D);
                // the wall coordinate unfolded round the room (back and sides continue), for the rising fire
                float uu = h.x + sign(h.x) * max(0, -h.z - D * .02) * (abs(h.x) > W * .98 ? 1 : 0);
                float rise = .29;   // a window flame's visible rise (units a second, the research report)
                float s = 1 / max(halfH, .02);
                float3 col = 0;
                if (stage < .5)
                {
                    // growth: smoke banking down from the ceiling, a hot layer glowing orange under it, the seat of the fire low
                    float bank = ceilY - (ceilY - floorY) * (.25 + .6 * prog);
                    float sn = BWNoise(float2(uu * s * 2.2 + seed, (h.y - time * .06) * s * 1.6)) * .6 + BWNoise(float2(uu * s * 5 - seed, (h.y - time * .06) * s * 3.4)) * .4;
                    float smoke = saturate(smoothstep(bank - halfH * .4, bank + halfH * .3, h.y + (sn - .5) * halfH * .6));
                    float hot = prog * smoothstep(.45, 1, yy) * (.45 + .55 * sn) * (.75 + .25 * sin(time * 1.7 + seed));
                    float x0 = (frac(seed * .37) - .5) * W * 1.2;
                    float seatN = BWNoise(float2(h.x * s * 3 + seed, (h.y - time * rise) * s * 2.5));
                    float seat = prog * saturate(1 - abs(h.x - x0) / (W * .35)) * saturate(seatN * 1.4 - yy * 1.6 - .05) * (onFloor ? .4 : 1);
                    float3 room = float3(.03, .025, .02) * (1 - .5 * deep);
                    col = lerp(room, float3(.07, .06, .052), smoke);
                    col += BWRamp(.35 + .3 * hot) * hot * .65 * (1 - .5 * smoke);
                    col += BWRamp(.5 + seat) * seat * 1.0 * (1 - .6 * smoke);
                    col *= lerp(.3, 1, alive);
                }
                else if (stage < 1.5)
                {
                    // flaming: tongues off the floor up the walls (every octave carried up at one speed), a rolling layer under
                    // the ceiling; brightest low, the tips dull red
                    float a1 = BWNoise(float2(uu * s * 2.1 + seed, (h.y - time * rise) * s * 1.3));
                    float a2 = BWNoise(float2(uu * s * 4.6 - seed, (h.y - time * rise) * s * 2.9));
                    float f = a1 * .62 + a2 * .38;
                    float tongue = saturate((f * 1.35 - yy * .9 + .12) * 2.6);
                    float roll = smoothstep(.55, .95, yy) * (.55 + .45 * BWNoise(float2(h.x * s * 2.5 + time * .15, h.z * s * 6 - time * rise * s)));
                    // the floor a patchy bed of burning debris, not a lit plane (from above the camera sees mostly floor)
                    float bedN = BWNoise(float2(h.x * s * 4 + seed, h.z * s * 7 + time * .3));
                    float bed = onFloor ? smoothstep(.35, .85, bedN) * .7 : 0;
                    float heat = max(max(tongue * (1.05 - .55 * yy), roll * .75), bed) * (.5 + .35 * prog);   // a room seen through smoke: deep orange, yellow only in the hottest tongues
                    // smoke rolling through the room: dark pockets drifting up and out, so no window is one even glow
                    float smk = BWNoise(float2(uu * s * 1.3 + seed * 2.1, (h.y - time * .1) * s * 1.2)) * .65 + BWNoise(float2(uu * s * 3.1 - seed, (h.y - time * .1) * s * 2.6)) * .35;
                    float clear = .3 + .7 * smoothstep(.3, .7, smk);
                    col = (BWRamp(heat) * (.2 + .95 * heat) * clear + float3(.035, .01, .002) * (1 - deep)) * lerp(.12, 1, alive);
                }
                else
                {
                    // burnt out: charred dark, ember speckle breathing on the floor and low walls, now and then a small flame
                    float cool = (1 - .75 * prog) * saturate(.35 + i.more.x);
                    float2 ec = onFloor ? float2(h.x, h.z) * s * 9 : float2(uu, h.y) * s * 9;
                    float speck = BWNoise(ec + seed) * .7 + BWNoise(ec * 2.3 - seed) * .3;
                    float breathe = .55 + .45 * sin(_Time.y * (.6 + 1.2 * BWHash(floor(ec * .5) + seed)) + speck * 9);
                    float low = onFloor ? 1 : saturate(1.4 - yy * 2.2);
                    float ember = smoothstep(.68, .86, speck) * low * breathe * cool;
                    float on = smoothstep(.55, .8, BWNoise(float2(_Time.y * .05 * rate + seed, seed * .7))) * cool;
                    float x0 = (frac(seed * .53) - .5) * W;
                    float fn = BWNoise(float2(h.x * s * 3 + seed, (h.y - time * rise) * s * 2.2));
                    float flame = on * saturate(1 - abs(h.x - x0) / (W * .3)) * saturate(fn * 1.5 - yy * 2.2 + .1);
                    col = float3(.022, .019, .017) * (1 - .4 * deep) * (.8 + .4 * speck);
                    col += float3(1, .2, .03) * ember * .55;
                    col += BWRamp(.45 + flame * .6) * flame * .9;
                }
                // the reveal: darker toward the room's edges and depth (the window frame's shade on the room)
                float edge = saturate(min(W - abs(h.x), min(ceilY - h.y, h.y - floorY)) / (halfW * .35));
                col *= .3 + .7 * edge;
                col *= _SE_BurnFront.y > 0 ? _SE_BurnFront.y : 1;
                // (rework10 night review: the rooms read a pale cream by night) the night grade takes a quarter of the frame's
                // saturation: pushed that much further from grey first, so a room on fire stays orange
                float lum = dot(col, float3(.3, .59, .11));
                col = max(0, lum + (col - lum) * (1 + .5 * saturate(_SE_BurnFront.w)));
                col = MixFog(col, i.fogCoord);
                float alpha = i.more.y;
                return half4((half3)(col * alpha), (half)alpha);
            }
            ENDHLSL
        }
    }
}
