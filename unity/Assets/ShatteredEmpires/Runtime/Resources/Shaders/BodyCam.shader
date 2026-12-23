// Body cam footage (2026-12-23, Effects/BodyCamPost.cs): the frame as helmet or body-cam footage, after URP's post.
// _SE_BodyCam: x static, y black, z blur, w whiteout; _SE_BodyCam2: x glitch, y time, z exposure, w shake.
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

            float3 Tap(float2 uv) { return SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, saturate(uv), 0).rgb; }
            float Hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }

            half4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;
                float t = _SE_BodyCam2.y;
                float glitch = _SE_BodyCam2.x;
                // tearing: a few horizontal bands slip sideways while the feed glitches
                float tick = floor(t * 24);
                float band = floor(uv.y * 22);
                float slip = Hash(float2(band, tick)) - .5;
                uv.x += slip * .07 * glitch * step(1 - glitch * .7, Hash(float2(band * 1.7 + 3, tick)));
                // a wide lens: barrel distortion normalised so the corners stay on screen
                float2 c = uv - .5;
                float r2 = dot(c, c);
                float2 d = c * (1 + .16 * r2) / (1 + .16 * .5);
                float2 uvD = d + .5;
                // colour fringing toward the edges
                float ca = .0015 + r2 * .007;
                float3 col = float3(Tap(.5 + d * (1 + ca)).r, Tap(uvD).g, Tap(.5 + d * (1 - ca)).b);
                // a small, slightly soft sensor; a close blast smears it
                float blur = .0008 + _SE_BodyCam.z * .0045;
                float3 soft = Tap(uvD + float2(blur, 0)) + Tap(uvD - float2(blur, 0)) + Tap(uvD + float2(0, blur * 1.7)) + Tap(uvD - float2(0, blur * 1.7));
                col = lerp(col, soft * .25, saturate(.3 + _SE_BodyCam.z));
                // exposure (lagging auto-exposure), then the footage grade: crushed blacks, hard contrast, washed colour, a green cast
                col *= _SE_BodyCam2.z * 1.12;
                // units and effects 2026-12-23: a shadow lift (a small sensor's wide latitude), so backlit soldiers, vehicles and
                // walls keep their detail instead of going to black silhouettes against the sky
                col = pow(max(col, 0), .74) * .94 + .025;
                col = col / (1 + col * .35);
                float luma = dot(col, float3(.299, .587, .114));
                col = lerp(luma.xxx, col, .6);
                col = saturate((col - .45) * 1.1 + .45 + .012);   // contrasty, the blacks crushed but not to pure black
                col *= float3(.95, 1.02, .93);
                // sensor noise, heavier in the shadows, re-rolled every frame
                float n = Hash(floor(input.texcoord * _ScreenParams.xy) + frac(t * 37.1) * 311) - .5;
                col += n * (.035 + .08 * (1 - saturate(luma * 1.6)));
                // vignette
                col *= saturate(1.08 - r2 * 1.5);
                // whiteout: a blast too close for the sensor
                col = lerp(col, float3(1, 1, .96), saturate(_SE_BodyCam.w));
                // static: the feed taking over or dying (coarse snow with rolling scan lines)
                float st = saturate(_SE_BodyCam.x);
                float snow = Hash(floor(input.texcoord * _ScreenParams.xy / 2) + tick * 13.1);
                float lines = step(.55, frac(uv.y * 160 + t * 31)) * .12;
                col = lerp(col, (snow * .85 + lines).xxx, st * .9);
                col *= 1 - saturate(_SE_BodyCam.y);
                return half4(col, 1);
            }
            ENDHLSL
        }
    }
}
