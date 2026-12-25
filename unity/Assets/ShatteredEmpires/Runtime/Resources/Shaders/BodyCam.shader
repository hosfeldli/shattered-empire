// Body cam footage (2026-12-23, Effects/BodyCamPost.cs): the frame as helmet or body-cam footage, after URP's post.
// _SE_BodyCam: x static, y black, z blur, w whiteout; _SE_BodyCam2: x glitch, y time, z exposure, w shake;
// _SE_BodyCam3: xy the sun's viewport position, z sun glare 0..1 (the sun in or near the frame), w the scene-brightness
// change the sensor has not yet caught up with (BodyCam.cs auto-exposure).
// _SE_BodyCam4 (trailer pass 3): x the tank gunner's sight 0..1 (BodyCam.GunnerSight), y the gun's jolt 0..1 just after it
// fires, z the sight's slewing (a little smear while the turret traverses).
// The gunner's sight: an undistorted narrow optic, the round eyepiece with a dark tube beyond it, and an illuminated
// reticle: the aiming chevron, a broken horizontal line with lead ticks and a range ladder under the chevron.
// bodycam2 (2026-12-23, user: "like real helmet-cam combat footage, not fog"): an action camera's look. A wide lens with
// strong barrel distortion and a little lateral colour toward the edges, the camera's own sharpening, 4:2:0 chroma and a
// faint macroblock step of a compressed stream, fine luma grain; graded in display space with a punchy S-curve that keeps
// a lifted black floor (no crushed shadows), natural, slightly warm colour (no grey-green cast), a soft highlight shoulder
// and a veil of glare when the lens faces the sun.
Shader "SE/BodyCam"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off ZTest Always Cull Off Blend Off
        Pass
        {
            Name "BodyCam"
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float4 _SE_BodyCam;
            float4 _SE_BodyCam2;
            float4 _SE_BodyCam3;
            float4 _SE_BodyCam4;
            float4 _SE_BodyCam5;   // trailer pass 4 lens: x on, y turn blur -1..1 (screen x), z corner softness, w lens dirt

            // distance from p to the segment a-b
            float Seg(float2 p, float2 a, float2 b) { float2 pa = p - a, ba = b - a; float h = saturate(dot(pa, ba) / dot(ba, ba)); return length(pa - ba * h); }
            // the reticle's coverage at p (height units, the frame's centre at 0), lines w wide, a pixel of antialiasing
            float Reticle(float2 p, float w, float aa)
            {
                float d = 1e3;
                d = min(d, Seg(p, float2(0, 0), float2(-.026, -.024)));          // the chevron
                d = min(d, Seg(p, float2(0, 0), float2(.026, -.024)));
                float ax = abs(p.x);
                d = min(d, max(abs(p.y), max(.05 - ax, ax - .34)));               // the horizontal line, broken round the chevron
                float k = round(p.x / .034), tx = abs(p.x - k * .034);            // lead ticks on it, every third one longer
                float big = step(.5, frac(abs(k) / 3 + .01) < .1 ? 1 : 0);
                if (abs(k) >= 2 && abs(k) <= 10) d = min(d, max(tx, abs(p.y + .006 + big * .004) - (.006 + big * .004)));
                d = min(d, max(abs(p.x), max(p.y + .25, -.05 - p.y)));            // the range ladder under the chevron
                float ry = -.05 - p.y, j = round(ry / .04), ty = abs(ry - j * .04);
                if (j >= 1 && j <= 5) d = min(d, max(ty, ax - (.03 - j * .004)));
                return saturate(1 - (d - w) / aa);
            }

            float3 Tap(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, saturate(uv), 0).rgb; }
            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
            float Luma(float3 c) { return dot(c, float3(.2126, .7152, .0722)); }
            float VNoise(float2 p) { float2 i = floor(p), f = frac(p); f = f * f * (3 - 2 * f);
                return lerp(lerp(Hash(i), Hash(i + float2(1, 0)), f.x), lerp(Hash(i + float2(0, 1)), Hash(i + 1), f.x), f.y); }
            // trailer pass 4: the dirt on the lens (smudges of a few sizes, a couple of wipe streaks, fine specks), 0..1;
            // fixed to the lens, so it only shows where something bright lights it from behind
            float LensDirt(float2 uv)
            {
                float a = _ScreenParams.x / _ScreenParams.y; float2 p = uv * float2(a, 1);
                float d = smoothstep(.55, .9, VNoise(p * 3.1 + 7.3)) * .6 + smoothstep(.62, .92, VNoise(p * 7.7 + 1.9)) * .35;
                float streak = smoothstep(.75, .95, VNoise(float2(p.x * 1.4 + p.y * 2.6, p.y * 18 - p.x * 9) + 4.1)) * .35;
                float speck = step(.985, Hash(floor(p * 160))) * .5;
                return saturate(d + streak + speck) * (.35 + .65 * saturate(length(uv - .5) * 1.6));
            }

            // the lens: barrel distortion in aspect-true radius (1 at the corners), normalised so the corners stay put and
            // the middle is magnified (BodyCam.Fov is widened to match)
            static const float K = .26;
            float Radius2(float2 c) { float a = _ScreenParams.x / _ScreenParams.y; float2 q = c * float2(a, 1); return dot(q, q) / ((a * a + 1) * .25); }
            float2 Lens(float2 uv, out float r2) { float2 c = uv - .5; r2 = Radius2(c); return .5 + c * (1 + K * r2) / (1 + K); }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float2 px = 1 / _ScreenParams.xy;
                float t = _SE_BodyCam2.y;
                float glitch = _SE_BodyCam2.x;
                // tearing: a few horizontal bands slip sideways while the feed glitches
                float tick = floor(t * 24);
                float band = floor(uv.y * 22);
                float slip = Hash(float2(band, tick)) - .5;
                uv.x += slip * .07 * glitch * step(1 - glitch * .7, Hash(float2(band * 1.7 + 3, tick)));
                float sight = saturate(_SE_BodyCam4.x);
                float r2;
                float2 uvD = lerp(Lens(uv, r2), uv, sight);   // the sight's optic is undistorted
                float2 d = uvD - .5;
                // lateral colour: red and blue a few pixels apart toward the corners, none in the middle
                float ca = .0004 + .0042 * r2 * r2;
                float3 col = float3(Tap(.5 + d * (1 + ca)).r, Tap(uvD).g, Tap(.5 + d * (1 - ca)).b);
                // the camera's sharpening (an unsharp mask a pixel and a bit wide); a close blast smears the frame instead
                float blur = saturate(_SE_BodyCam.z);
                blur = saturate(blur + _SE_BodyCam4.y * .6 * sight);
                float2 rad = px * 1.25 + blur * .0045 + float2(_SE_BodyCam4.z * .004 * sight, 0);
                float3 soft = (Tap(uvD + float2(rad.x, 0)) + Tap(uvD - float2(rad.x, 0)) + Tap(uvD + float2(0, rad.y)) + Tap(uvD - float2(0, rad.y))) * .25;
                col = max(col + (col - soft) * (.65 * (1 - saturate(blur * 2)) - blur), 0);
                // trailer pass 4 lens: a whip of motion blur along a fast turn, and the corners falling a little out of focus
                // (a shallow depth of field at the lens's edge)
                [branch] if (_SE_BodyCam5.x > .5 && sight < .5)
                {
                    float tb = _SE_BodyCam5.y;
                    [branch] if (abs(tb) > .03)
                    {
                        float3 acc = 0;
                        [unroll] for (int k = -3; k <= 3; k++) acc += Tap(uvD + float2(tb * .009 * k / 3.0, 0));
                        col = lerp(col, acc / 7, min(.6, abs(tb)));
                    }
                    float es = saturate(r2 * 1.3 - .3) * _SE_BodyCam5.z;
                    [branch] if (es > .01)
                    {
                        float rr = .0035 * es;
                        float3 dof = (Tap(uvD + float2(rr, rr)) + Tap(uvD + float2(-rr, rr)) + Tap(uvD + float2(rr, -rr)) + Tap(uvD - float2(rr, rr))) * .25;
                        col = lerp(col, dof, saturate(es * 1.4));
                    }
                }
                // the stream: chroma at a quarter resolution (4 px blocks) and a faint 16 px macroblock step in luma
                float2 pix = uv * _ScreenParams.xy;
                float rb;
                float3 c4 = Tap(Lens((floor(pix / 4) + .5) * 4 * px, rb));
                float l16 = Luma(Tap(Lens((floor(pix / 16) + .5) * 16 * px, rb)));
                float l = Luma(col);
                col = l + lerp(col - l, c4 - Luma(c4), .55);
                col += (l16 - l) * .045;
                // exposure: the lagging auto-exposure, times the brightness change it has not caught up with
                col = max(col, 0) * _SE_BodyCam2.z * _SE_BodyCam3.w;
                // trailer pass 4 lens dirt: lit from behind by what is bright round it (a blast, a fire, the sun), so it flares
                // up with each explosion and is gone in the shade
                [branch] if (_SE_BodyCam5.x > .5 && _SE_BodyCam5.w > .01 && sight < .5)
                {
                    float3 b = (Tap(uvD + float2(.06, 0)) + Tap(uvD - float2(.06, 0)) + Tap(uvD + float2(0, .08)) + Tap(uvD - float2(0, .08)) + Tap(uvD)) * .2
                        * _SE_BodyCam2.z * _SE_BodyCam3.w;
                    float hot = saturate((Luma(b) - .55) * 1.6);
                    col += LensDirt(uv) * hot * b * _SE_BodyCam5.w * 1.4;
                }
                // a soft highlight shoulder (no hard clip in a blown sky)
                col = lerp(col, .78 + .22 * (1 - exp(-max(col - .78, 0) / .22)), step(.78, col));
                // ---- the grade, in display space
                float3 g = pow(saturate(col), 1 / 2.2);
                float3 s = g * g * (3 - 2 * g);
                // bodycam3: the S-curve only above the mid-tones (it crushed a backlit ruin to black), a higher black floor and a
                // broader shadow lift
                g = lerp(g, s, .42 * smoothstep(.12, .5, g));  // punchy contrast in the light
                g = .035 + g * .965;                           // a black floor: shadows keep their detail
                g += .09 * pow(saturate(1 - g * 2.5), 2);      // and a lift in the shadows (backlit walls and men keep their texture)
                float lg = Luma(g);
                g = lerp(lg.xxx, g, 1.04);                     // natural saturation
                g *= float3(1.01, 1.0, .985);                  // a little warm
                g += float3(.01, .004, -.006) * smoothstep(.55, 1, lg);   // warmer highlights
                // glare: a veil and a bloom round the sun when the lens faces it
                float glare = saturate(_SE_BodyCam3.z);
                float2 sv = (uvD - _SE_BodyCam3.xy) * float2(_ScreenParams.x / _ScreenParams.y, 1);
                float sd2 = dot(sv, sv);
                g += float3(1, .9, .74) * glare * (.07 + .55 * exp(-sd2 * 22) + .25 * exp(-sd2 * 260));
                // grain: fine luma noise, re-rolled every frame, a little heavier in the shadows
                float n = Hash(floor(pix) + frac(t * 37.1) * 311) - .5;
                g += n * (.022 + .03 * (1 - saturate(lg * 1.5)));
                // trailer pass 4: a faint colour in the grain (film, not a sensor's flat luma noise)
                if (_SE_BodyCam5.x > .5) g += (float3(Hash(floor(pix) + t * 13.7), Hash(floor(pix) + t * 7.3 + 5), Hash(floor(pix) + t * 3.1 + 9)) - .5) * .012;
                // lens shading toward the corners
                g *= 1 - .2 * r2 * r2;
                // the gunner's sight: the eyepiece (a dark tube outside its circle, a soft vignette inside) and the reticle
                if (sight > .001)
                {
                    float asp = _ScreenParams.x / _ScreenParams.y;
                    float2 q = (input.texcoord - .5) * float2(asp, 1);
                    float rr = length(q);
                    float tube = smoothstep(.455, .475, rr);
                    float inner = 1 - .35 * smoothstep(.3, .46, rr);
                    float3 sg = g * inner * float3(.97, 1, .98);
                    float ret = Reticle(q, .55 / _ScreenParams.y, 1.1 / _ScreenParams.y);
                    float glow = Reticle(q, 2.2 / _ScreenParams.y, 3.5 / _ScreenParams.y) * .35;
                    float3 lit = float3(1, .46, .12);
                    sg = lerp(sg, sg * .4, glow);                    // a dark halo keeps the lines legible on snow
                    sg = lerp(sg, lit * (1.1 + _SE_BodyCam4.y * .6), ret);
                    sg = lerp(sg, float3(.012, .012, .014) + g * .015, tube);
                    g = lerp(g, sg, sight);
                }
                // whiteout: a blast too close for the sensor
                g = lerp(g, float3(1, 1, .97), saturate(_SE_BodyCam.w));
                // static: the feed taking over or dying (coarse snow with rolling scan lines)
                float st = saturate(_SE_BodyCam.x);
                float snow = Hash(floor(input.texcoord * _ScreenParams.xy / 2) + tick * 13.1);
                float lines = step(.55, frac(uv.y * 160 + t * 31)) * .12;
                g = lerp(g, (snow * .85 + lines).xxx, st * .9);
                g *= 1 - saturate(_SE_BodyCam.y);
                return half4(pow(saturate(g), 2.2), 1);
            }
            ENDHLSL
        }
    }
}
