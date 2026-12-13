// GPU precipitation (weather pass 2026-12-12; zoom fix 2026-12-13; Effects/Precipitation.cs). One procedural draw, no
// buffers and no CPU work per drop: every drop's position comes from an integer hash of its index, its zoom level and
// the time.
// Zoom (weather fix, 2026-12-13): the drops live in two world-anchored tiles of nested zoom levels (tile width 3 x 2^L
// around the view focus; level L and L+1), cross-faded by the fractional zoom level, so the number of streaks on screen
// stays about the same at every zoom and no drop slides or pops while zooming (a level keeps its drops, seeds and tile
// as it passes from the outer slot to the inner one). Every drop sits in a slab over the ground at the focus, well
// below the eye; drops near the eye fade out (never a streak across the lens), streaks are ~1.1 px wide, at most ~2 %
// of the screen height long and faint. Rain streaks are gone past zoom ~50 (the curtains under the cells, the storm
// shade and wet ground carry it at strategic zoom); snow thins out a little later.
// A drop falls only where the regional weather has precipitation at its column (SE_WeatherAt .g), so rain hangs under
// the rain cells and storm cores; where it is cold (SE_WeatherAt2 .g) the same drops become slow fluttering flakes.
// Drops under the terrain are hidden by the depth test.
Shader "SE/Precipitation"
{
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent+10" }
        Pass
        {
            Name "Precipitation"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #include "SECommon.hlsl"

            float4 _SE_PrecipBox;      // xyz focus (world; y = eased ground height at the focus), w zoom distance D
            float4 _SE_PrecipParams;   // x unused, y density 0..1 (intensity), z time, w drops per level slot
            float4 _SE_PrecipLook;     // x streak alpha, y snow alpha, z rain length scale, w unused
            float4 _SE_PrecipLevel;    // x level L (integer), y blend f 0..1 toward L+1, z tile width per 2^L, w slab height per 2^L

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;      // x across (-1..1), y along (0..1)
                half4 color : TEXCOORD1;
                half snow : TEXCOORD2;
            };

            uint Pcg(uint v)
            {
                uint s = v * 747796405u + 2891336453u;
                uint w = ((s >> ((s >> 28u) + 4u)) ^ s) * 277803737u;
                return (w >> 22u) ^ w;
            }
            float U01(uint v) { return (Pcg(v) >> 8) * (1.0 / 16777216.0); }

            Varyings Hidden() { Varyings o = (Varyings)0; o.positionCS = float4(0, 0, -2, 1); return o; }

            Varyings vert(uint vid : SV_VertexID)
            {
                Varyings o = (Varyings)0;
                uint id = vid / 6u, corner = vid % 6u;
                uint perSlot = (uint)_SE_PrecipParams.w;
                uint slot = id >= perSlot ? 1u : 0u;
                uint local = id - slot * perSlot;
                int level = (int)_SE_PrecipLevel.x + (int)slot;
                // the slot's share of the cross-fade: the inner level fades out as the zoom reaches the outer one
                float slotAlpha = slot == 0u ? 1.0 - _SE_PrecipLevel.y : _SE_PrecipLevel.y;
                if (slotAlpha <= 0.002) return Hidden();
                float scale = exp2((float)level);
                float B = _SE_PrecipLevel.z * scale, H = _SE_PrecipLevel.w * scale;
                uint seed = Pcg(local * 7u + (uint)(level + 16) * 0x9E3779B9u);
                float h1 = U01(seed), h2 = U01(seed + 1u), h3 = U01(seed + 2u), h4 = U01(seed + 3u), h5 = U01(seed + 4u);
                float D = _SE_PrecipBox.w, t = _SE_PrecipParams.z;
                // the drop's column, anchored to the world and re-imaged into the tile around the focus
                float2 col = float2(h1, h2) * B;
                col += B * round((_SE_PrecipBox.xz - col) / B);
                float2 rel = col - _SE_PrecipBox.xz;
                half edgeFade = (half)(1.0 - smoothstep(0.38 * B, 0.5 * B, max(abs(rel.x), abs(rel.y))));
                if (edgeFade <= 0.0h) return Hidden();
                half4 w = SE_WeatherAt(col);
                half4 w2 = SE_WeatherAt2(col);
                half amount = saturate(max(w.g, w.b * .8h) * 1.3h);
                half snow = smoothstep(.4h, .6h, w2.g);
                // thin the drops by the local precipitation and the player's density; the rest collapse to nothing
                if (h4 > amount * _SE_PrecipParams.y || amount < .02h) return Hidden();
                // strategic zoom: rain streaks are gone by ~50 (curtains, shade and wet ground carry it), snow by ~75
                half zoomFade = (half)lerp(1.0 - smoothstep(22.0, 50.0, D), 1.0 - smoothstep(30.0, 75.0, D), snow);
                if (zoomFade <= 0.0h) return Hidden();
                float fallSpeed = lerp(9.0, 1.1, snow) * (.85 + h5 * .3);
                // wind slant, capped (storm winds would otherwise lay the rain almost flat): at most ~35 degrees
                float windLen = length(_SE_Wind.xy);
                float2 windDir = windLen > 1e-3 ? _SE_Wind.xy / windLen : float2(0, 0);
                float drift = lerp(min(windLen * .1, .7) * fallSpeed, min(windLen * .12, 1.0), snow) * (1.0 + _SE_Wind.w * .4);
                float2 wind = windDir * drift;
                float phase = frac(t * fallSpeed / H + h3);
                // the slab: from a little under the focus ground up to H over it
                float y = _SE_PrecipBox.y + H * (.8 - phase);
                float fallen = phase * H / fallSpeed;                 // seconds since this drop entered the slab
                float3 p = float3(col.x, y, col.y);
                p.xz += wind * (fallen - .5 * H / fallSpeed);         // drift downwind while falling
                p.xz += snow * float2(sin(t * 1.7 + h1 * 40.0), cos(t * 1.3 + h2 * 40.0)) * (.12 * min(scale, 4.0));
                float3 vel = float3(wind.x, -fallSpeed, wind.y);
                float viewDist = SE_ViewDistance(p);
                // never on the lens: drops nearer the eye than ~half the zoom distance fade out, and nothing high in the slab
                // (above ~.5 D over the ground) is drawn, so close in the rain stays a veil over the ground, not on the screen
                half nearFade = (half)smoothstep(.3 * D, .6 * D, viewDist);
                half highFade = (half)(1.0 - smoothstep(.3 * D, .5 * D, y - _SE_PrecipBox.y));
                half farFade = (half)(1.0 - smoothstep(1.8 * D, 2.6 * D, viewDist));
                half fade = nearFade * highFade * farFade * edgeFade * zoomFade * (half)slotAlpha;
                if (fade <= .003h) return Hidden();
                float len = .03 * _SE_PrecipLook.z * fallSpeed;
                float3 top = p - normalize(vel) * len, bottom = p;
                float4 c0 = TransformWorldToHClip(top), c1 = TransformWorldToHClip(bottom);
                if (c1.w <= 1e-3 || c0.w <= 1e-3) return Hidden();
                float2 s0 = c0.xy / c0.w, s1 = c1.xy / c1.w;
                float2 dir = (s1 - s0) * _ScreenParams.xy * .5;
                float dl = length(dir);
                dir = dl > 1e-4 ? dir / dl : float2(0, -1);
                // streak length in screen terms: 3 px .. ~2 % of the screen height; the top end is moved along the
                // screen direction, so a drop close in never draws a long bar
                float maxPx = _ScreenParams.y * .02, px = clamp(dl, 3.0, maxPx);
                float2 perp = float2(-dir.y, dir.x);
                float widthPx = lerp(.55, 1.0, snow);            // half width: ~1.1 px streaks, flakes sized below
                if (snow > .5)
                {
                    float pxWorld = max(viewDist * .0011, 1e-5);
                    widthPx = clamp(.016 / pxWorld, .9, 1.8);
                    c0 = c1; dir = float2(0, 1); perp = float2(1, 0); px = 0;
                }
                float2 corners[6] = { float2(-1, 0), float2(1, 0), float2(1, 1), float2(-1, 0), float2(1, 1), float2(-1, 1) };
                float2 k = corners[corner];
                float4 c = c1;
                // k.y 1 = the bottom (leading) end at the drop; k.y 0 = px back along the streak
                float2 off = perp * k.x * widthPx - dir * (1.0 - k.y) * px;
                if (snow > .5) off = perp * k.x * widthPx + float2(0, 1) * (k.y - .5) * 2.0 * widthPx;
                c.xy += off / _ScreenParams.xy * 2.0 * c.w;
                o.positionCS = c;
                o.uv = k;
                half edge = (half)(saturate(phase * 8.0) * saturate((1.0 - phase) * 6.0));
                half alpha = lerp((half)_SE_PrecipLook.x, (half)_SE_PrecipLook.y, snow) * edge * fade * (.55h + amount * .45h);
                // lit like the haze: storm cells darken the drops, lightning flashes them white
                half shade = SE_StormShade(p);
                half3 lit = lerp(_SE_HazeColor.rgb * 1.15h + _SE_AmbientSky.rgb * .25h, half3(.95h, .96h, 1.0h), snow) * (1.0h - shade * .45h);
                lit += SE_StrikeLight(p) * .8h;
                o.color = half4(lit, alpha);
                o.snow = snow;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half across = 1.0h - abs((half)i.uv.x);
                half a = i.color.a;
                if (i.snow > .5h)
                {
                    half2 q = half2(i.uv.x, i.uv.y * 2.0h - 1.0h);
                    a *= saturate(1.0h - dot(q, q));
                }
                else a *= across * (half)saturate(i.uv.y * 2.5);
                return half4(i.color.rgb, a);
            }
            ENDHLSL
        }
    }
}
