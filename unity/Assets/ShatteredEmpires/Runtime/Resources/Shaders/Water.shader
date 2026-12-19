// Shared lake/sea and flowing-channel water. The mesh is clipped against terrain;
// vertex depth provides a restrained shore transition without foam on dry land.
Shader "SE/Water"
{
    Properties
    {
        _Horizon ("Ocean beyond map boundary", Float) = 0
        _OceanBounds ("Playable columns, rows, wrapping", Vector) = (64, 64, 0, 0)
        _RiverFar ("Chunk drawn over the coarse ground LOD", Float) = 0
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent-50" }
        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE _MAIN_LIGHT_SHADOWS_SCREEN
            #pragma multi_compile_fog
            #include "SECommon.hlsl"
            CBUFFER_START(UnityPerMaterial)
                float _Horizon;
                float4 _OceanBounds;
                float _RiverFar;
            CBUFFER_END
            float _SE_Rain;

            // uv0 (ChunkMeshJob.RiverLift): r a river ribbon vertex's lift over the coarse ground LOD (0..RiverLiftRange);
            // on a bank vertex gb its outward direction (Unity xz, packed 0..1) and a the ribbon's half width (0...4)
            struct Attributes { float3 positionOS : POSITION; half4 color : COLOR; float4 lift : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                half4 color : TEXCOORD1;
                float fogCoord : TEXCOORD2;
            };
            Varyings vert(Attributes v)
            {
                Varyings o;
                // G2 (2026-12-18): the coarse ground LOD has no carved channel and stood over the ribbon, leaving one
                // pale dash per hex; over the coarse LOD the ribbon rises by its packed lift and stays one unbroken line
                float3 positionOS = v.positionOS;
                positionOS.y += v.lift.r * .6 * _RiverFar;
                // far away a ribbon keeps at least ~3 px of width (a sub-pixel stream would rasterise as dashes too)
                if (v.lift.a > .001)
                {
                    float halfWidth = v.lift.a * .4;
                    float minimum = SE_ViewDistance(TransformObjectToWorld(positionOS)) * .0016;
                    float2 outward = normalize(v.lift.gb * 2.0 - 1.0 + 1e-5);
                    // 2026-12-19 (verification: far rivers read as wide, straight slabs): over the coarse ground a river is
                    // drawn at about a third of its wading width (never under the pixel minimum), a thin line at strategic zoom
                    float drawn = max(minimum, halfWidth * lerp(1.0, .35, _RiverFar));
                    positionOS.xz += outward * (drawn - halfWidth);
                }
                // ...and winds: every ribbon vertex (banks and middle line, whose across axis ChunkMeshJob packs too) moves
                // along the ribbon's across axis by a smooth vector field sampled at the ribbon's middle, so the bends are
                // continuous from hex to hex and the line stops following the hex rows. It rises a little more to stay
                // clear of the coarse ground it now crosses.
                if (_RiverFar > .5 && abs(v.lift.g - .5) + abs(v.lift.b - .5) > .01)
                {
                    float2 axis = normalize(v.lift.gb * 2.0 - 1.0 + 1e-5);
                    float2 middle = v.positionOS.xz - axis * v.lift.a * .4 + float2(unity_ObjectToWorld._m03, unity_ObjectToWorld._m23);
                    float2 field = float2(sin(middle.x * .83 + sin(middle.y * .61) * 1.4), sin(middle.y * .77 + sin(middle.x * .57 + 1.7) * 1.4)) * .30;
                    positionOS.xz += axis * dot(field, axis);
                    positionOS.y += .03;
                }
                o.positionWS = TransformObjectToWorld(positionOS);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.color = v.color;
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (_Horizon > .5)
                {
                    // Exact offset-grid domain, without drawing any tile boundaries.
                    // One continuous plane fills the outside, including concave corners.
                    float row = -i.positionWS.z * (2.0 / 3.0);
                    float column = i.positionWS.x * .577350269 - row * .5;
                    float3 cube = float3(column, row, -column - row);
                    float3 rounded = floor(cube + .5), error = abs(rounded - cube);
                    if (error.x > error.y && error.x > error.z) rounded.x = -rounded.y - rounded.z;
                    else if (error.y > error.z) rounded.y = -rounded.x - rounded.z;
                    int r = (int)rounded.y;
                    int q = (int)rounded.x + (r - (r & 1)) / 2;
                    // 2026-12-19 (verification: a thin zigzag line across open sea along the map's edge): positions interpolated
                    // over this 24,000-unit quad are a few pixels off, so the hole cut for the map missed the in-map sea's own
                    // hexes and the gap showed. The cut now stops a few pixels inside each edge hex: the deep, opaque in-map sea
                    // is drawn over that thin overlap, so no seam can open whichever way the error falls.
                    float3 e = cube - rounded;
                    float inner = max(abs(e.x - e.y), max(abs(e.y - e.z), abs(e.z - e.x)));   // 0 at a hex centre, 1 on its edge
                    float margin = saturate(SE_ViewDistance(i.positionWS) * .0045 / .866);
                    if (r >= 0 && r < (int)_OceanBounds.y && (_OceanBounds.z > .5 || q >= 0 && q < (int)_OceanBounds.x) && inner < 1.0 - margin) discard;
                }
                float physicalDepth = i.color.a * .9;
                clip(physicalDepth - .0005);
                half river = i.color.r;
                half coverage = river > .5h ? smoothstep(.005h, .11h, i.color.a) : smoothstep(.0005h, .012h, physicalDepth);
                half depth = saturate(physicalDepth * 3.5);
                depth = lerp(depth, max(depth, i.color.a * .5h), river);

                float2 p = i.positionWS.xz;
                float nearDetail = 1.0 - smoothstep(12.0, 65.0, SE_ViewDistance(i.positionWS));
                float t = _Time.y;
                float2 wind = normalize(_SE_Wind.xy + float2(.001, .001));
                // R36 (2026-12-18): the swell was a few fixed plane waves, which beat into a regular lattice across open
                // sea. Now the waves run on a slowly drifting, domain-warped plane (crests bend and never line up over
                // distance), a large-scale noise swells and calms them patch by patch, two value-noise normal layers at
                // incommensurate scales and headings break the remaining period, and the normal strength fades with
                // distance so no pattern can repeat across the strategic view.
                float viewDistance = SE_ViewDistance(i.positionWS);
                float2 warp = float2(SE_CloudNoise(p * .043 + t * .004), SE_CloudNoise(p * .043 + float2(17.3, 5.1) - t * .003)) * 2.0 - 1.0;
                float2 q = p + warp * 5.5;
                half swell = (half)lerp(.4, 1.3, SE_CloudNoise(p * .071 + float2(3.7, 11.9) + wind * t * .006));
                float2 gradient = float2(.8, .3) * cos(dot(q, float2(1.9, .8)) - t * .43)
                    + float2(-.25, .7) * cos(dot(q, float2(-.7, 2.1)) + t * .36)
                    + float2(.42, -.55) * cos(dot(q, float2(1.13, -1.47)) * 1.37 + t * .29);
                gradient *= swell;
                gradient += wind * cos(dot(q, wind) * 8.0 - t * 1.5) * nearDetail * .34;
                gradient += float2(.24, -.19) * sin(dot(q, float2(13.2, -8.7)) + t * 1.9) * nearDetail;
                {
                    // two value-noise slopes (finite differences), rotated 37 and -61 degrees, scales 1 : 2.618
                    float2 a = float2(p.x * .7986 - p.y * .6018, p.x * .6018 + p.y * .7986) * .83 + wind * t * .21;
                    float2 b = float2(p.x * .4848 + p.y * .8746, p.y * .4848 - p.x * .8746) * 2.173 - wind.yx * t * .34;
                    const float e = .35;
                    float na = SE_CloudNoise(a), nb = SE_CloudNoise(b);
                    float2 ga = float2(SE_CloudNoise(a + float2(e, 0)) - na, SE_CloudNoise(a + float2(0, e)) - na) / e;
                    float2 gb = float2(SE_CloudNoise(b + float2(e, 0)) - nb, SE_CloudNoise(b + float2(0, e)) - nb) / e;
                    // back to the map frame (inverse rotations), scaled by the chain rule
                    ga = float2(ga.x * .7986 + ga.y * .6018, -ga.x * .6018 + ga.y * .7986) * .83;
                    gb = float2(gb.x * .4848 - gb.y * .8746, gb.x * .8746 + gb.y * .4848) * 2.173;
                    gradient += (ga * .9 + gb * .35 * nearDetail) * swell;
                }
                gradient *= lerp(1.0, .35, smoothstep(25.0, 140.0, viewDistance));
                // weather (world pass 2026-12-12): gusts and storms roughen the water; gust fronts run downwind as darker
                // cat's-paws, storm cells whip up whitecaps; rain rings on the surface where it is raining
                half4 wx = SE_WeatherAt(p);
                half rough = saturate(min(_SE_Wind.z, 3.0) * .25h + _SE_Wind.w * .5h + wx.b * 1.2h);
                float paw = SE_CloudNoise(p * .35 - wind * t * (.8 + _SE_Wind.z * .3));
                gradient += wind * sin(dot(p, wind) * 15.0 - t * 3.1) * rough * (.25 + paw * .6);
                half3 n = normalize(half3(-gradient.x * .012 * (1.0 + rough), 1, -gradient.y * .012 * (1.0 + rough)));
                half ripple = SE_RainRipples(p, wx.g * (half)_SE_WxParams.y) * nearDetail;
                n = normalize(n + half3(ripple * .25h, 0, ripple * .18h));
                half3 view = normalize(GetWorldSpaceViewDir(i.positionWS));
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                half fresnel = .045h + .35h * pow(1.0h - saturate(dot(n, view)), 4.0h);
                // Absorption and a restrained sky reflection, in linear reflectance.
                half3 bed = lerp(half3(.09h, .115h, .10h), half3(.030h, .073h, .085h), depth);
                bed = lerp(bed, half3(.065h, .090h, .079h), river * .27h);
                half3 illumination = SE_Ambient(half3(0, 1, 0)) + sun.color * .6h * lerp(.65h, 1.0h, sun.shadowAttenuation);
                half skyVariation = .94h + .06h * SE_CloudNoise(p * .17 + wind * t * .008);
                half3 reflection = lerp(SE_Ambient(half3(0, 1, 0)) * half3(.72h, .88h, 1.08h), half3(.20h, .28h, .34h), .35h) * skyVariation;
                half spec = pow(saturate(dot(n, normalize(sun.direction + view))), 180.0h) * .34h * sun.shadowAttenuation;
                half3 color = lerp(bed * illumination, reflection, fresnel) + sun.color * spec * _SE_Glare;
                // whitecaps: broken foam on wave crests in strong wind and storms (open water, not rivers)
                // 0.8.1 polish: one octave of grid value noise, thresholded, drew square white blocks on the open sea at
                // operational zoom. Two octaves on rotated, skewed lattices break the grid; the crests are rarer and
                // softer, and they give way to the even foam tint from battle zoom outward (12..30, was 30..70).
                float2 pc = float2(p.x * .8 - p.y * .6, p.x * .6 + p.y * .8) * 2.3 + wind * t * .6;
                float2 pd = float2(p.x * .28 + p.y * .96, p.y * .28 - p.x * .96) * 4.1 - wind * t * .35;
                half crest = (half)smoothstep(.6, .88, SE_CloudNoise(pc) * .45 + SE_CloudNoise(pd) * .25 + paw * .3);
                half caps = crest * saturate((rough - .45h) * 2.2h) * (1.0h - river) * saturate(depth * 4.0h);
                half capFar = (half)smoothstep(12.0, 30.0, SE_ViewDistance(i.positionWS));
                caps = lerp(caps, saturate((rough - .45h) * 2.2h) * (1.0h - river) * .16h, capFar);
                color = lerp(color, illumination * half3(.78h, .82h, .85h), caps * .55h);
                color *= 1.0h - (half)paw * rough * .12h;   // cat's-paws darken the surface where the gust hits
                half alpha = coverage * lerp(.82h, 1.0h, saturate(depth * 3.0h));
                alpha = lerp(alpha, 1.0h, _Horizon);
                // The horizon is a very large quad. Clamped fog factors interpolated from
                // its remote vertices otherwise disagree with the finely tessellated sea.
                float fragmentFog = ComputeFogFactor(TransformWorldToHClip(i.positionWS).z);
                return half4(SE_ApplyFog(color, i.positionWS, fragmentFog), alpha);
            }
            ENDHLSL
        }
    }
}
