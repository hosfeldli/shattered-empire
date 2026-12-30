// Particles for combat and weather, drawn from a pooled StructuredBuffer in one call per blend mode.
// Kinds (extra.w): 0 soft puff (smoke, dust, fireballs), 1 flame (rising, flickering, white-hot core),
// 2 flat ring on the ground (shockwaves, dust rings), 3 streak stretched along extra.xyz (tracers,
// rain, sparks), 4 fire ribbon along extra.xyz (flame2: the flamethrower stream), 5 blast sprite (explosions lane: a simulated
// fireball / smoke flipbook with six-way sun lighting and blackbody emission). Procedural except the flipbooks.
Shader "SE/Billboard"
{
    Properties
    {
        [Enum(UnityEngine.Rendering.BlendMode)] _SrcBlend ("Src", Float) = 5
        [Enum(UnityEngine.Rendering.BlendMode)] _DstBlend ("Dst", Float) = 10
    }
    SubShader
    {
        Tags { "RenderType" = "Transparent" "RenderPipeline" = "UniversalPipeline" "Queue" = "Transparent" }
        Pass
        {
            Name "Particles"
            Tags { "LightMode" = "UniversalForward" }
            Blend [_SrcBlend] [_DstBlend]
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #include "SECommon.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            // Particle core (world round 3, 2026-12-12): each particle is written once at birth into a GPU ring and
            // never touched again; its motion, growth, spin, colour and fade are worked out here in closed form
            // from its age (EffectsRenderer.ParticleRing).
            struct SEParticle
            {
                float4 posBirth;   // xyz start (world), w birth time
                float4 velLife;    // xyz start velocity (world), w lifetime
                float4 color0;     // rgb at birth, a opacity
                float4 color1;     // rgb at death, a kind
                float4 motion;     // size, grow, drag, rise
                float4 spin;       // rotation, spin, seed, heat
                float4 stretch;    // xyz stretch (world), w flags: 1 stretch with velocity, 2 bounce, 4 smoke, 8 flipbook flame (R6)
                float4 ground;     // x floor y for a bouncing chunk; kind 5: y frame (< 0: play through life, the curve
                                   // exponent -y; >= 0: hold that frame, evolving slowly), z ground y under it (soft fade), w pivot
                                   // (the frame's v at the particle centre) + 2 when upright
            };
            StructuredBuffer<SEParticle> _Particles;
            // a particle as drawn this frame (evaluated from its record and age)
            struct SEDrawParticle
            {
                float4 position;   // xyz centre, w size
                float4 color;      // rgb, a opacity
                float4 shape;      // x rotation, y unused, z noise seed, w heat (emissive boost)
                float4 extra;      // xyz stretch vector (world), w kind
            };
            float4 _SE_ImageOffset;
            float _SE_SoftParticles;    // 1 while the camera depth texture is available (Shroud.Active)
            // R6 (feedback 2026-12-18): the flame flipbook, 8 x 8 looping frames of heat (r) and shape (a), EffectsRenderer.FlameAtlas
            TEXTURE2D(_SE_FlameAtlas); SAMPLER(sampler_SE_FlameAtlas);
            // explosions lane (2026-12-22): the blast flipbook (EffectsRenderer.BlastAtlas: tools/blender/build_explosion_flipbook.py),
            // 8 x 8 frames played once: r/g/b the smoke lit from screen right / left / above, a coverage; the heat atlas the fire's emission
            TEXTURE2D(_SE_BlastAtlas); SAMPLER(sampler_SE_BlastAtlas);
            TEXTURE2D(_SE_BlastHeat); SAMPLER(sampler_SE_BlastHeat);
            float _SE_FxTime;           // the particle clock
            float4 _SE_FxRing;          // x ring tail slot, y ring capacity
            float4 _SE_FxWrap;          // x camera x, y map period, z 1 on a wrapping map
            float4 _SE_FxWind;          // xyz wind (world)
            float _SE_SmokeLight;       // trailer pass 4 smokelight: 1 fires light the smoke from inside and the sun rims it harder
            float4 _SE_FxLimits;        // x the largest screen height fraction a smoke puff may cover; y 1 = lit smoke with self-shadow
            float _SE_FlameLook;        // fb/flames: 1 layered flames (turbulent flipbook, cooling sooty tips, billowing ribbons); 0 the old look (-perf-off flames)
            float _DstBlend;            // the material's blend: 1 (One) additive, 10 (OneMinusSrcAlpha) alpha blended
            // fb/firelook (2026-12-29): x 1 = the fire graded for ACES (a near-LDR body, HDR only in the additive core, white only
            // at the root), y the fire's emissive scale for the time of day (Atmosphere: night exposure no longer blows fires
            // out), z 1 = the flame flipbook blended along its motion vectors (_SE_FlameFlow), w 1 = smoke lit from below by the
            // fire under it (a negative heat on a smoke particle). All 0 when unset: the look before.
            float4 _SE_FireGrade;
            // the flipbook's optical flow (tools/blender/build_flame_flow.py): per frame, where each texel moves by the next
            // frame (rg = .5 + d / (2 * range), frame-uv units), the same 8 x 8 layout as the atlas
            TEXTURE2D(_SE_FlameFlow); SAMPLER(sampler_SE_FlameFlow);
            #define SE_FLOW_RANGE .16
            float4 _SE_FlameProc;       // fb/firelook: x 1 procedural flame tongues (default), 0 the flipbook
            // the graded blackbody ramp (sRGB-ish, linearised at the end): deep red at the thin cool edges, orange through the
            // body, yellow where it is thick, near-white only at the hot root (root 1 there, 0 from ~60% up the tongue)
            half3 SE_FireRamp(float heat, float root)
            {
                half3 c = lerp(half3(.30h, .03h, .005h), half3(.90h, .25h, .03h), (half)saturate(heat * 2.0));
                c = lerp(c, half3(1, .52h, .11h), (half)saturate(heat * 2.2 - .85));
                c = lerp(c, half3(1, .80h, .48h), (half)(saturate(heat * 3.0 - 1.95) * root));
                return c;
            }

            // Displacement and velocity under drag k and constant acceleration a over time t (exact for v' = a - k v).
            void SE_DragMotion(float3 v0, float3 a, float k, float t, out float3 offset, out float3 vel)
            {
                k = max(k, 1e-3);
                float e = exp(-k * t);
                float k1 = (1 - e) / k;          // integral of e^-k tau
                float k2 = (t - k1) / k;         // its integral
                offset = v0 * k1 + a * k2;
                vel = v0 * e + a * k1;
            }

            // Where a particle is at age t, and how fast it moves, size and rotation included.
            void SE_ParticleState(SEParticle p, float t, out float3 pos, out float3 vel, out float size, out float rot)
            {
                float life = p.velLife.w, u = saturate(t / life);
                float flags = p.stretch.w;
                bool bounce = fmod(flags, 4) >= 2;
                bool smoke = fmod(flags, 8) >= 4;
                bool puff = p.color1.a < .5 || p.color1.a > 4.5;   // blast sprites billow like puffs
                float3 a = float3(0, p.motion.w, 0);
                if (smoke)
                {
                    // buoyancy fades as the smoke cools (mean of the fading lift so far), wind shear carries the
                    // older, higher smoke faster
                    a.y *= 1 - .5 * u;
                    a += _SE_FxWind.xyz * (.035 + .06 * saturate(t * .12));
                }
                float3 offset;
                SE_DragMotion(p.velLife.xyz, a, p.motion.z, t, offset, vel);
                pos = p.posBirth.xyz + offset;
                float spinTime = puff ? t - .4 * t * t / life : 0;
                if (bounce)
                {
                    // debris: a ballistic arc to the floor (lift ignores the light drag), one dull bounce that skids,
                    // then it lies still until it fades
                    float g = min(p.motion.w, -.05), floorY = p.ground.x;
                    float vy = p.velLife.y, dy = max(p.posBirth.y - floorY, 0);
                    float t1 = (-vy - sqrt(max(vy * vy - 2 * g * dy, 0))) / g;
                    if (t > t1)
                    {
                        float3 o1, v1;
                        SE_DragMotion(p.velLife.xyz, float3(0, g, 0), p.motion.z, t1, o1, v1);
                        float impact = vy + g * t1;
                        float vy2 = impact < -.2 ? -.1 * impact : 0;   // units-and-effects 2026-12-23: a short thud, then it stops
                        float t2 = -2 * vy2 / g;
                        float s = min(t - t1, t2);
                        pos = float3(p.posBirth.x + o1.x + v1.x * .22 * s, floorY + vy2 * s + .5 * g * s * s, p.posBirth.z + o1.z + v1.z * .22 * s);
                        vel = t - t1 < t2 ? float3(v1.x * .22, vy2 + g * s, v1.z * .22) : 0;
                        spinTime = t1 + .4 * s;
                    }
                    pos.y = max(pos.y, floorY);
                }
                else if (smoke)
                {
                    // slow eddies (a curl of the seed and age) make neighbouring puffs roll apart
                    float s0 = p.spin.z, e = s0 + t * .9;
                    float3 eddy = float3(sin(e * 1.7) - sin(s0 * 1.7), .4 * (sin(e * 1.3 + 1) - sin(s0 * 1.3 + 1)), cos(e * 1.1) - cos(s0 * 1.1));
                    // units-and-effects 2026-12-23: blast smoke only spreads sideways (a vertical eddy read as bobbing, floating puffs)
                    if (p.color1.a > 4.5) eddy *= float3(.35, 0, .35);
                    pos += eddy * p.motion.x * .25;
                }
                // billows spread fast, then slowly
                size = max(.002, p.motion.x + p.motion.y * (puff ? 1.7 * t - .7 * t * t / life : t));
                rot = p.spin.x + p.spin.y * spinTime;
            }

            struct Attributes { float3 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                half4 color : TEXCOORD1;
                float4 shape : TEXCOORD2;
                float kind : TEXCOORD3;
                float fogCoord : TEXCOORD4;
                float3 positionWS : TEXCOORD5;
                float4 blast : TEXCOORD6;     // kind 5: x frame, y mirrored, z ground y (soft fade), w soft fade height
                float4 light6 : TEXCOORD7;    // kind 5: six-way sun weights right, left, top, bottom
                float2 light6b : TEXCOORD8;   // kind 5: front, back
            };

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                uint slot = ((uint)_SE_FxRing.x + id) % (uint)max(_SE_FxRing.y, 1);
                SEParticle rec = _Particles[slot];
                Varyings o = (Varyings)0;
                float age = _SE_FxTime - rec.posBirth.w;
                if (age < 0 || age >= rec.velLife.w)
                {
                    // a slot that died out of order (or not yet born): a degenerate triangle, clipped away
                    o.positionCS = float4(0, 0, -2, 1);
                    return o;
                }
                float u = age / rec.velLife.w;
                float3 pos, vel; float size, rot;
                SE_ParticleState(rec, age, pos, vel, size, rot);
                float kind = rec.color1.a;
                // the nearest image of the particle on a wrapping map
                if (_SE_FxWrap.z > .5) pos.x += _SE_FxWrap.y * round((_SE_FxWrap.x - pos.x) / _SE_FxWrap.y);
                float fade = kind > 1.5 && kind < 2.5 ? 1 - u : u < .1 ? u / .1 : 1 - smoothstep(.4, 1, u);
                // a blast plays from its first frame at once (no fade-in) and holds its density longer
                if (kind > 4.5) fade = rec.ground.y < 0 ? (u < .015 ? u / .015 : 1 - smoothstep(.6, 1, u)) : (u < .08 ? u / .08 : 1 - smoothstep(.45, 1, u));
                // the old per-particle record, rebuilt: position + size, colour, shape (rot, -, seed, heat), extra (stretch, kind)
                SEDrawParticle p;
                p.position = float4(pos, size);
                p.color = float4(lerp(rec.color0.rgb, rec.color1.rgb, u), rec.color0.a * fade);
                p.shape = float4(rot, rec.stretch.w >= 8 ? 1 : 0, rec.spin.z, rec.spin.w * (1 - u));   // y: flipbook flame (R6)
                p.extra = float4(fmod(rec.stretch.w, 2) >= 1 ? vel * .04 : rec.stretch.xyz, kind);
                float3 centre = p.position.xyz + float3(_SE_ImageOffset.x, 0, 0);
                // overdraw limits (smoke puffs only): a puff may not cover more than a tier's share of the screen
                // height, and fades as the camera moves into it
                if ((kind < .5 || kind > 4.5) && p.shape.w <= 0)
                {
                    float dist = length(_WorldSpaceCameraPos - centre);
                    float pixel = (unity_OrthoParams.w > .5 ? 2.0 : 2.0 * dist) / max(abs(UNITY_MATRIX_P._m11) * _ScreenParams.y, 1e-4);
                    float cap = _SE_FxLimits.x * _ScreenParams.y * pixel;
                    p.position.w = min(p.position.w, cap);
                    // (a blast billow is big and meant to be flown through at the closest zoom: it thins much later)
                    if (unity_OrthoParams.w < .5) p.color.a *= kind > 4.5 ? saturate(dist / max(p.position.w * 1.1, 1e-3) - .15)
                                                                          : saturate(dist / max(p.position.w * 2.5, 1e-3) - .4);
                }
                float3 world;
                if (kind > 1.5 && kind < 2.5)
                {
                    // flat on the ground
                    world = centre + float3(v.positionOS.x, 0, v.positionOS.y) * p.position.w;
                }
                else if (kind > 2.5 && kind < 4.5)   // streaks and ribbons (kind 5, the blast sprite, below)
                {
                    // a streak along the stretch vector, facing the camera across it
                    float3 axis = p.extra.xyz;
                    float len = max(length(axis), 1e-4);
                    float3 dir = axis / len;
                    float3 toCam = normalize(_WorldSpaceCameraPos - centre);
                    // never thinner than about a pixel and a half: sub-pixel tracers shimmered and vanished between
                    // frames; a widened streak gives up opacity in proportion, so it is not brighter, only stable
                    float dist = length(_WorldSpaceCameraPos - centre);
                    float pixel = (unity_OrthoParams.w > .5 ? 2.0 : 2.0 * dist) / max(abs(UNITY_MATRIX_P._m11) * _ScreenParams.y, 1e-4);
                    float halfWidth = max(p.position.w, pixel * .75);
                    p.color.a *= p.position.w / halfWidth;
                    float3 side = normalize(cross(dir, toCam)) * halfWidth;
                    world = centre + dir * (v.positionOS.y * len) + side * v.positionOS.x;
                }
                else if (kind > 4.5)
                {
                    // a blast sprite: upright (a fireball or plume standing on its ground pivot, leaning back toward the camera
                    // so the high RTS view does not flatten it) or free (a drifting smoke billow, spinning); pivoted at the
                    // frame's v given in ground.w, mirrored at random by its seed
                    float pivotV = frac(rec.ground.w * .5) * 2;   // the pivot (w is pivot + 2 when upright)
                    bool upright = rec.ground.w >= 2;
                    float rr = upright ? 0 : rec.spin.x;   // units-and-effects 2026-12-23: a free billow keeps its birth angle (spinning smoke popped and swam)
                    float s, c;
                    sincos(rr, s, c);
                    float3 right = UNITY_MATRIX_V[0].xyz;
                    float3 up = upright ? normalize(float3(0, 1, 0) + UNITY_MATRIX_V[1].xyz * .6) : UNITY_MATRIX_V[1].xyz;
                    float3 sx = right * c + up * s, sy = -right * s + up * c;
                    // the frame plays (ground.y < 0: frame = u^-y over the 64) or holds (from frame ground.y, 7 frames over its
                    // life); the flipbook crops each played frame to a window that grows with the blast (.24 of the full
                    // frame at the first, all of it at the last: build_explosion_flipbook.py window), so the quad grows with it
                    // and the sprite keeps one world scale through the whole play
                    bool playing = rec.ground.y < 0;
                    float frame = playing ? pow(u, -rec.ground.y) * 63 : min(63, rec.ground.y + u * 7);
                    float window = playing || upright ? .24 + .76 * pow(frame / 63, .85) : 1;   // an upright held frame (a fireball lobe) keeps the scale too
                    float2 q = float2(v.positionOS.x, v.positionOS.y + .5 - pivotV) * (p.position.w * window);
                    world = centre + sx * q.x + sy * q.y;
                    // six-way lighting: the sun's direction in the sprite's frame, squared into weights that sum to one
                    float3 toCam = normalize(_WorldSpaceCameraPos - centre);
                    float3 sun = normalize(_MainLightPosition.xyz);
                    float lx = dot(sun, sx), ly = dot(sun, sy), lz = dot(sun, toCam);
                    bool mirror = frac(p.shape.z * .173) > .5;
                    if (mirror) lx = -lx;
                    o.light6 = float4(lx > 0 ? lx * lx : 0, lx < 0 ? lx * lx : 0, ly > 0 ? ly * ly : 0, ly < 0 ? ly * ly : 0);
                    o.light6b = float2(lz > 0 ? lz * lz : 0, lz < 0 ? lz * lz : 0);
                    // y: mirrored + 2 when upright (a free billow fades its lower edge itself: it has no ground to stand on)
                    o.blast = float4(frame, (mirror ? 1 : 0) + (upright ? 2 : 0), rec.ground.z, max(p.position.w * window * (upright ? .18 : .7), .01));   // a free billow fades over most of its height (a sharp level line showed)
                }
                else
                {
                    float s, c;
                    sincos(p.shape.x, s, c);
                    float2 q = float2(v.positionOS.x * c - v.positionOS.y * s, v.positionOS.x * s + v.positionOS.y * c) * p.position.w;
                    // flames stay upright and taller than wide
                    // visfix 2026-12-19: a flipbook tongue is 1.35 tall (its own frames carry the shape; at 1.7 close-up tongues
                    // stretched into columns)
                    // flame2: the simulated flipbook's frames are 1 : 2, so its tongue is .7 wide and 1.4 tall
                    if (kind > 0.5) q = p.shape.y > .5 || _SE_FlameProc.x > .5 ? float2(v.positionOS.x * .7, (v.positionOS.y + .5) * 1.4) * p.position.w
                                                       : float2(v.positionOS.x * .72, (v.positionOS.y + .5) * 1.7) * p.position.w;   // battle feel: fuller (was .52 x 2.15, candle cones)
                    // a flipbook tongue right in front of the lens shrinks (at the closest zoom it filled the frame as a column)
                    if (kind > 0.5 && p.shape.y > .5) q *= .45 + .55 * saturate(distance(centre, _WorldSpaceCameraPos) / 3.0);
                    float3 right = UNITY_MATRIX_V[0].xyz;
                    // fb/jank (jank list 3): flames lean back toward the camera like the blast sprites do; standing bolt
                    // upright, the high RTS view foreshortened burning HQs into flat sheets of flame cards
                    float3 up = kind > 0.5 ? normalize(float3(0, 1, 0) + UNITY_MATRIX_V[1].xyz * .6) : UNITY_MATRIX_V[1].xyz;
                    // fb/polishfx (jank 3): a flipbook tongue leans a little its own way (a crowd of tongues stood in parallel,
                    // one row of cards over a ruin) and carries its size to the fragment for a soft foot in the rubble
                    if (kind > 0.5 && kind < 1.5 && p.shape.y > .5 && _SE_PolishOff.w < .5)
                    {
                        float roll = (frac(p.shape.z * .531) - .5) * .32, sr, cr;
                        sincos(roll, sr, cr);
                        float3 r2 = right * cr + up * sr, u2 = up * cr - right * sr;
                        right = r2; up = u2;
                        o.blast.w = p.position.w;
                    }
                    world = centre + right * q.x + up * q.y;
                    // fb/firelook: the wind across the view leans a procedural tongue (blast.x; unused by flames)
                    if (kind > 0.5 && kind < 1.5) o.blast.x = clamp(dot(float3(_SE_Wind.x, 0, _SE_Wind.y), right), -1, 1) * saturate(_SE_Wind.z * .6 + .2);
                }
                o.positionWS = world;
                o.positionCS = TransformWorldToHClip(world);
                o.uv = v.uv;
                o.color = p.color;
                o.shape = p.shape;
                o.kind = kind;
                o.fogCoord = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            float hash(float2 p) { return frac(sin(dot(p, float2(12.9898, 78.233))) * 43758.5453); }
            float noise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3 - 2 * f);
                return lerp(lerp(hash(i), hash(i + float2(1, 0)), u.x), lerp(hash(i + float2(0, 1)), hash(i + float2(1, 1)), u.x), u.y);
            }
            float fbm(float2 p) { return noise(p) * 0.55 + noise(p * 2.1) * 0.3 + noise(p * 4.3) * 0.15; }

            // ---------------------------------------------------------------- fb/firelook (2026-12-29) procedural flame: begin
            // User: "the flames are just looking worse and worse, is there any way to use the shader implementation?" Every
            // flame tongue (wildfire, buildings, wrecks, burning men, napalm, the flamer's landing fire) is drawn from noise
            // here instead of the baked flipbook (_SE_FlameProc.x; -perf-off flameproc: the flipbook). Per tongue (its seed):
            //   * a turbulence field rising faster than the flame warps a second, finer FBM (domain warping), so the body
            //     boils and curls instead of sliding;
            //   * a teardrop (a broad rounded root tapering to a point) leaned by the wind and a slow sway, more at its tip;
            //   * the noise erodes the teardrop harder the higher it goes, so the edges are ragged and the tips tear off into
            //     separate licks that rise and vanish (no card edge, no repeating loop);
            //   * heat from the eroded density, hottest low in the core and cooling with height: the blackbody ramp
            //     (SE_FireRamp: deep red edges, orange, yellow core, near-white only at the very root).
            // Speed, scale and sway differ per seed so no two tongues match. Returns x heat, y coverage, z hot air.
            float SE_PHash(float2 p)
            {
                float3 p3 = frac(float3(p.xyx) * .1031);
                p3 += dot(p3, p3.yzx + 33.33);
                return frac((p3.x + p3.y) * p3.z);
            }
            float SE_PNoise(float2 p)
            {
                float2 i = floor(p), f = frac(p);
                float2 u = f * f * (3 - 2 * f);
                return lerp(lerp(SE_PHash(i), SE_PHash(i + float2(1, 0)), u.x), lerp(SE_PHash(i + float2(0, 1)), SE_PHash(i + float2(1, 1)), u.x), u.y);
            }
            float SE_PFbm(float2 p) { return SE_PNoise(p) * .5 + SE_PNoise(p * 2.03 + 1.7) * .3 + SE_PNoise(p * 4.01 - 3.1) * .2; }
            float3 SE_ProcFlame(float2 uv, float seed, float lean)
            {
                float t = fmod(_Time.y, 900.0) * .45;   // small arguments keep the hash exact (a long match made it blocky); fb/firelook: slower (the user: "flames don't move that fast")
                float sp = 1.35 + frac(seed * .13) * .8;                  // its rise
                float sc = .85 + frac(seed * .71) * .35;                  // its grain
                float y = uv.y * 1.28;   // the tongue ends well below the card's top
                float sway = (SE_PNoise(float2(seed * 3.1, t * .7 + uv.y * .9)) - .5) * .3 + lean * .3;
                float x = uv.x - .5 - sway * uv.y * uv.y;
                // the turbulence (domain warp) is shared by the slices below
                float2 p0 = float2(x * 4.6, y * 2.6) * sc + seed * 7.13;
                float2 w = float2(SE_PFbm(p0 * .9 + float2(0, -t * sp * 1.6)), SE_PFbm(p0 * .9 + float2(5.2, -t * sp * 1.6 + 3.7))) - .5;
                // user: "their fire still looks like flat sprites". The tongue is a volume, not a picture on the card: a soft
                // cylinder of fire fixed in the world, sliced along the view (three slices, front to back; one on the lower
                // tiers). Each slice reads the flame's noise at its own depth from a world-fixed field (two noise planes
                // crossing at right angles, in the world's horizontal frame), so as the camera orbits the silhouette changes
                // and the slices slide past each other (parallax) instead of the card turning rigidly with the view; the
                // radius from the flame's axis gives it a thick, hot core and density falling off toward its silhouette.
                float2 rgt = normalize(UNITY_MATRIX_V[0].xz + float2(1e-5, 0)), fwd = float2(-rgt.y, rgt.x);
                float sig = .26 * (1 - .75 * y * y) * (.7 + .3 * smoothstep(0, .3, y)) + .02;
                float xw = x + w.x * .6 * y;
                int slices = _SE_FlameProc.y > 1.5 ? 3 : 1;
                float trans = 1, heatSum = 0, cover = 0;
                [loop] for (int k = 0; k < slices; k++)
                {
                    float d = slices == 1 ? 0 : (k - 1) * .2;
                    float2 r = rgt * xw + fwd * d;   // the sample's world-horizontal offset from the flame's axis
                    float2 pa = float2(r.x * 4.6, y * 2.6) * sc + seed * 7.13, pb = float2(r.y * 4.6, y * 2.6) * sc + seed * 3.71;
                    float n = .5 * (SE_PFbm(pa * 1.7 + w * 1.9 + float2(0, -t * sp * 2.1)) + SE_PFbm(pb * 1.7 + w * 1.9 + float2(3.3, -t * sp * 2.1)));
                    n = n * .8 + SE_PNoise(p0 * 5.1 + w * 2.3 + float2(k * 1.7, -t * sp * 3.4)) * .2;
                    n = .5 + (n - .5) * 1.35;   // the average of two planes is flatter than one: its contrast restored
                    float rad = sqrt(xw * xw + d * d) / sig;
                    float shape = exp(-rad * rad) * smoothstep(0, .18, y + (n - .5) * .08);
                    // erosion: the noise eats more the higher it goes, so the edges tear and the top breaks into licks
                    float dens = saturate((shape * 1.2 - y * 1.15 + (n - .5) * (.75 + 1.1 * y)) * 2.0);
                    // heat: from the eroded density, cooling with height, the noise's lobes hotter than its troughs
                    float h = saturate(dens * .92 * (1 - .5 * y) * (.45 + .9 * n) + shape * shape * shape * saturate(1 - y * 2.2) * .38);
                    // no cold, dark-red wisps standing above the fire: what has cooled has gone
                    float c = smoothstep(0, .6, dens) * smoothstep(.05, .25, h) * (slices == 1 ? 1 : .6);
                    heatSum += h * c * trans; cover += c * trans; trans *= 1 - c;
                }
                // where the slices overlap (the core) the flame is thicker and hotter; thin at its silhouette
                float heat = saturate(heatSum / max(cover, 1e-3) * (.82 + .35 * cover));
                return float3(heat, saturate(cover), 0);
            }
            // ---------------------------------------------------------------- fb/firelook procedural flame: end

            // explosions lane: one frame of the blast flipbooks (frame k at column k % 8, row k / 8 from the top of the image)
            float2 BlastUV(float frame, float2 uv) { return (float2(fmod(frame, 8), 7 - floor(frame / 8)) + uv) / 8; }

            // a blast sprite (kind 5): simulated smoke lit six ways by the sun and the sky, the fire inside it glowing through
            // a blackbody ramp (white-yellow where it is thickest and youngest, deep red at the torn edges as it cools), soft
            // against the ground by height (the camera has no depth texture) and by depth when it does
            half4 BlastFrag(Varyings i)
            {
                float2 uv = clamp(i.uv, .004, .996);
                if (fmod(i.blast.y, 2) > .5) uv.x = 1 - uv.x;
                float f0 = floor(i.blast.x), fb = i.blast.x - f0, f1 = min(f0 + 1, 63);
                half4 s = lerp(SAMPLE_TEXTURE2D(_SE_BlastAtlas, sampler_SE_BlastAtlas, BlastUV(f0, uv)),
                               SAMPLE_TEXTURE2D(_SE_BlastAtlas, sampler_SE_BlastAtlas, BlastUV(f1, uv)), (half)fb);
                half h = lerp(SAMPLE_TEXTURE2D(_SE_BlastHeat, sampler_SE_BlastHeat, BlastUV(f0, uv)).r,
                              SAMPLE_TEXTURE2D(_SE_BlastHeat, sampler_SE_BlastHeat, BlastUV(f1, uv)).r, (half)fb);
                half avg = (s.r + s.g + s.b) * (1.0h / 3.0h);
                // the side facing the sun lit by its bake, the far side by light through the thin edges
                half back = pow(saturate(1 - s.a), .6h) * 1.5h + avg * .2h;
                half lit = s.r * i.light6.x + s.g * i.light6.y + s.b * i.light6.z + avg * .32h * i.light6.w + avg * 1.05h * i.light6b.x + back * i.light6b.y;
                half3 sun = _MainLightColor.rgb * lit * (1 - SE_CloudShadow(i.positionWS));
                half3 sky = SE_Ambient(half3(0, 1, 0)) * (.45h + .55h * avg);
                half3 smoke = i.color.rgb * (sky * .9h + sun * .95h);
                smoke = SE_SmokeNight(smoke, i.color.rgb, (half)pow(saturate(1 - s.a), 1.5h));
                // the fire: the heat atlas scaled by the particle's remaining heat (it cools over its life)
                half heat = (half)i.shape.w;
                // fb/firelook: fire smoke glowing from below (a negative heat: the fire under it lights its belly, warm and
                // strongest low in the sprite and where the billow is thick); it carries no fire of its own
                half under = (half)(_SE_FireGrade.w > .5 && heat < 0 ? -heat : 0);
                heat = max(heat, 0);
                // the smoke bake's light and shade carry the billows: the fire glows through them unevenly, brightest in the
                // thick, lit lobes (a uniform glow read as a flat cut-out)
                half detail = saturate(avg * 1.6h);
                // and a slow boiling noise (per sprite, drifting with the frame) breaks up the young fireball, which the sim bakes
                // as one evenly hot dome
                half boil = (half)fbm(uv * 4.5 + i.shape.z * .37 + float2(0, -i.blast.x * .06));
                half e = saturate(h * sqrt(sqrt(h)) * heat * .42h) * (.62h + .38h * detail) * (.55h + .7h * boil);   // no heat (a smoke billow): no fire
                half3 fire = lerp(half3(.28h, .025h, .004h), half3(1, .3h, .03h), saturate(e * 2.2h));
                fire = lerp(fire, half3(1, .64h, .2h), saturate(e * 2.4h - .75h));
                fire = lerp(fire, half3(1, .93h, .72h), saturate(e * 2.6h - 1.7h));
                half glow = saturate(e * 2.6h);
                half3 rgb = lerp(SRGBToLinear(saturate(smoke)), SRGBToLinear(fire) * (1 + heat * .5h) * (.55h + .6h * detail), glow);
                if (under > 0)
                {
                    half low = (half)pow(saturate(1 - i.uv.y * 1.25), 1.6);
                    rgb += half3(1, .34h, .07h) * (under * low * (.35h + .65h * saturate(avg * 1.4h)) * (half)max(_SE_FireGrade.y, .2) * .9h);
                }
                // thin edges thinner (the 64-voxel sim's coverage ends in a hard rim), and a soft foot on the frame's cut
                half a = pow(saturate(max(s.a, glow * .85h)), 1.35h) * i.color.a * smoothstep(0, .07, i.uv.y);
                // a playing fireball past its first dome: its narrow burning stem thins out (a mushroom read as a warhead, and
                // a shell's base is the dirt plume and the surge round it)
                if (i.blast.y > 1.5) a *= lerp(1, .3 + .7 * smoothstep(.04, .34, i.uv.y), saturate((i.blast.x - 7) / 8));
                // the frame's other edges: a held smoke frame can reach the top and sides of its window
                a *= smoothstep(0, .1, i.uv.x) * smoothstep(1, .9, i.uv.x) * smoothstep(1, .86, i.uv.y);
                // soft against the ground: fade the sprite out over its lowest metres
                a *= saturate((i.positionWS.y - i.blast.z) / i.blast.w);
                // a free billow: the flipbook frame is cut flat at its ground line, so soften that edge
                if (i.blast.y < 1.5) a *= smoothstep(0, .3, i.uv.y);
                if (_SE_SoftParticles > .5)
                {
                    float2 suv = GetNormalizedScreenSpaceUV(i.positionCS);
                    float scene = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                    float here = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                    // fixall: a free billow fades into the ground over a depth that grows with it (a fireball on a slope met
                    // the ground in a straight line: a camera-facing card cuts a planar slope along one)
                    a *= saturate((scene - here) / (i.blast.y < 1.5 ? clamp(i.blast.w * .6, .08, .3) : .08));
                }
                return half4(SE_MixFog(rgb, i.fogCoord, SE_SunScatter(i.positionWS)), saturate(a));
            }

            half4 frag(Varyings i) : SV_Target
            {
                if (i.kind > 4.5) return BlastFrag(i);
                float2 d = i.uv * 2 - 1;
                float t = _Time.y;
                half3 color;
                half a;
                float fireRoot = -1;   // fb/firelook: >= 0 on a graded fire fragment (1 at the tongue's root)
                float3 procCol = -1;   // fb/firelook: >= 0 on a procedural tongue (its linear colour)
                bool procFlame = _SE_FlameProc.x > .5;   // fb/firelook: every tongue procedural (the flipbook branch's foot, soot and soft depth kept)
                if (i.kind > 0.5 && i.kind < 1.5 && (i.shape.y > .5 || procFlame))
                {
                    // R6 flipbook flame: two neighbouring frames of the baked 8 x 8 loop blended, each particle at its own
                    // rate and phase; the same heat ramp as the procedural tongue, a soft root glow, soft against the ground
                    // flame2 2026-12-20: the atlas is a simulated fire (tools/blender/build_flame_flipbook.py: Mantaflow, the flame
                    // field projected through the volume; r heat, g the hot air around it, a coverage), 128 x 256 frames. Each
                    // particle mirrors it at random so neighbouring tongues never repeat, and the colour is a blackbody ramp:
                    // deep red at the thin torn edges, orange and yellow in the body, white-hot only where the flame is thick
                    float rate = 16 + frac(i.shape.z * .37) * 10;
                    float fr = frac(t * rate / 64 + frac(i.shape.z * .61)) * 64;
                    float f0 = floor(fr), fb = fr - f0, f1 = fmod(f0 + 1, 64);
                    float2 uv = clamp(i.uv, .005, .995);
                    bool look = _SE_FlameLook > .5, body = _DstBlend > 5;
                    if (look)
                    {
                        // fb/flames: turbulence on top of the simulation: scrolling noise bends the tongue, more toward its tips,
                        // so neighbouring tongues on the same frame never sway alike
                        float2 nq = float2(i.uv.x * 2.3 + i.shape.z, i.uv.y * 1.7 - t * (2.2 + frac(i.shape.z * .29) * 1.4));
                        float2 bend = float2(noise(nq), noise(nq + 7.3)) - .5;
                        uv = clamp(uv + bend * float2(.15, .07) * i.uv.y, .005, .995);
                    }
                    if (frac(i.shape.z * .173) > .5) uv.x = 1 - uv.x;
                    float2 cell0 = float2(fmod(f0, 8), floor(f0 / 8)), cell1 = float2(fmod(f1, 8), floor(f1 / 8));
                    float2 uv0 = uv, uv1 = uv;
                    // fb/firelook: blended along the motion vectors instead of a crossfade (the cross-dissolve read as a
                    // strobing double image at 16-26 frames a second): frame f0 carried forward by fb of its flow, f1 pulled
                    // back by the rest. The flow is in frame space, which is where uv already is (mirrored or not).
                    if (_SE_FireGrade.z > .5 && !procFlame)
                    {
                        float2 dv = ((float2)SAMPLE_TEXTURE2D(_SE_FlameFlow, sampler_SE_FlameFlow, (cell0 + uv) / 8).rg - .5) * (2 * SE_FLOW_RANGE);
                        uv0 = clamp(uv - dv * fb, .005, .995);
                        uv1 = clamp(uv + dv * (1 - fb), .005, .995);
                    }
                    half4 fs;
                    if (procFlame) { float3 pf = SE_ProcFlame(i.uv, i.shape.z, i.blast.x); fs = half4((half)pf.x, (half)pf.z, 0, (half)pf.y); }   // fb/firelook
                    else
                    {
                    half4 s0 = SAMPLE_TEXTURE2D(_SE_FlameAtlas, sampler_SE_FlameAtlas, (cell0 + uv0) / 8);
                    half4 s1 = SAMPLE_TEXTURE2D(_SE_FlameAtlas, sampler_SE_FlameAtlas, (cell1 + uv1) / 8);
                    fs = lerp(s0, s1, (half)fb);
                    }
                    float heat = saturate(fs.r * (1.05 + i.shape.w * .25));   // a2 shots: the bodies read dim and see-through
                    // fb/flames: hot at the root, cooling toward the tips, and a fast flicker per tongue
                    if (look) heat = saturate(heat * lerp(1.12, .8, saturate(i.uv.y * 1.1)) * (.9 + .1 * sin(t * 23.0 + i.shape.z * 5.0)));
                    if (_SE_FireGrade.x > .5)
                    {
                        fireRoot = saturate(1 - i.uv.y * 1.65);
                        color = SE_FireRamp(heat, fireRoot) * lerp(i.color.rgb, 1, .35) * (.92 + .15 * heat);
                    }
                    else
                    {
                    color = lerp(half3(.30, .025, .004), half3(.95, .26, .025), saturate(heat * 2.2));
                    color = lerp(color, half3(1, .58, .12), saturate(heat * 2.4 - .7));
                    color = lerp(color, half3(1, .9, .62), saturate(heat * 2.6 - 1.75));
                    color *= i.color.rgb * (.9 + .35 * heat);
                    }
                    // fb/firelook: the procedural tongue's colour is a luminous blackbody of its heat, in linear light (1.5h, 1.5h^3,
                    // h^6: deep red at the torn edges, orange, a yellow-white core), tinted a little by the particle
                    if (procFlame) procCol = float3(1.5 * heat, 1.5 * heat * heat * heat, pow(heat, 6)) * lerp(i.color.rgb, 1, .6) * .85;
                    // the hot air: a faint halo only right around the tongue (never a glow disc on the ground)
                    half halo = fs.g * (1 - fs.a) * .22;
                    color = lerp(color, half3(1, .4, .08) * i.color.rgb, saturate(halo * 2));
                    a = saturate(fs.a * 1.45 + halo) * i.color.a;
                    if (look && body)
                    {
                        // the alpha-blended body: a solid flame mass whose thin, cool tips turn to soot and smoke, and no halo glow
                        // (the additive core carries the glow)
                        half soot = (half)(saturate((i.uv.y - .6) * 2.2) * saturate(1 - heat * 2.6));
                        color = lerp(color, half3(.07h, .05h, .04h), soot * .6h);
                        if (procFlame) procCol = lerp(procCol, float3(.006, .004, .003), soot * .6);   // fb/firelook
                        a = saturate(fs.a * 1.35) * i.color.a * (1 - .25 * soot);
                    }
                    // fb/polishfx (jank 3): no straight card edges. The tongue's foot and sides fade over a ragged edge (the
                    // bent frame clipped at the quad showed as a ruled line), and a big building fire blends into the rubble
                    // over a depth range that grows with its size (a .05 range cut it along the ruin's faces like a sheet)
                    float softRange = .05;
                    if (i.blast.w > 0)
                    {
                        half rag = (half)noise(float2(i.uv.x * 6 + i.shape.z * 3.1, t * 1.7));
                        a *= smoothstep(0, .14, i.uv.y + (rag - .5) * .1) * smoothstep(0, .1, i.uv.x) * smoothstep(1, .9, i.uv.x);
                        softRange = max(.05, i.blast.w * .4);
                    }
                    if (_SE_SoftParticles > .5)
                    {
                        float2 suv = GetNormalizedScreenSpaceUV(i.positionCS);
                        float scene = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                        float here = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                        a *= saturate((scene - here) / softRange);
                    }
                }
                else if (i.kind > 0.5 && i.kind < 1.5)
                {
                    // flame: distorted upward-scrolling noise inside a teardrop, hot core to sooty tips
                    float2 uv = i.uv;
                    float speed = 1.25 + frac(i.shape.z * .13) * .7;
                    float2 q = float2(uv.x * 4.3 + i.shape.z, uv.y * 2.7 - t * speed);
                    float curl = fbm(q * .64 + float2(t * .18, -t * .28));
                    float n = fbm(q + float2(curl * 1.3, curl * .5));
                    float center = .5 + sin(uv.y * 6.0 - t * speed + i.shape.z) * uv.y * .10;
                    // battle feel (2026-12-12): a fuller, softer tongue (it read as orange shards from the high camera)
                    float width = lerp(.47, .06, uv.y * uv.y);
                    float body = 1 - smoothstep(width * .08, width, abs(uv.x - center) + (n - .48) * .24);
                    body *= smoothstep(0.0, .035, uv.y) * (1 - smoothstep(.48 + n * .42, .97, uv.y));
                    body *= smoothstep(.20, .62, n + (1 - uv.y) * .25);
                    float heat = saturate((1 - uv.y) * .85 + n * .40);
                    color = lerp(half3(.34, .018, .002), half3(1, .31, .018), saturate(heat * 1.4));
                    color = lerp(color, half3(1, .72, .24), saturate(heat * 2 - 1.2));
                    color *= .85 + i.shape.w * .25;
                    // a soft glow around the root, so a fire lights the air around it instead of ending in hard edges
                    float glow = saturate(1 - length(float2((uv.x - .5) * 2.4, (uv.y - .18) * 2.2))) * .5 * smoothstep(0, .2, uv.y);
                    color = lerp(half3(1, .45, .08), color, saturate(body * 3));
                    a = saturate(body + glow * glow) * i.color.a;
                    color *= i.color.rgb;
                    if (_SE_FireGrade.x > .5) fireRoot = saturate(1 - uv.y * 1.65);
                }
                else if (i.kind > 1.5 && i.kind < 2.5)
                {
                    // ring: a sharp leading edge with a soft trail inside
                    float r = length(d);
                    float edge = smoothstep(0.78, 0.96, r) * (1 - smoothstep(0.96, 1.0, r));
                    float trail = smoothstep(0.3, 0.95, r) * (1 - smoothstep(0.95, 1.0, r)) * 0.35;
                    float n = noise(float2(atan2(d.y, d.x) * 6, t + i.shape.z));
                    a = (edge + trail) * (0.7 + 0.3 * n) * i.color.a;
                    color = i.color.rgb * (1 + i.shape.w);
                    // fb/jank (2026-12-27): a dust ring is lit like the ground it skims (sky ambient and the sun's height), not
                    // drawn at its raw colour: unlit, a pale dust ring read as a white disc on sunlit grass. Hot rings stay unlit.
                    if (i.shape.w <= 0)
                        color *= clamp(SE_Ambient(half3(0, 1, 0)) * .8 + _MainLightColor.rgb * saturate(normalize(_MainLightPosition.xyz).y) * .55, .08, 1.0);
                }
                else if (i.kind > 3.5 && i.kind < 4.5)
                {
                    // flame2 pass 2: a fire ribbon (kind 4), one segment of a flamethrower stream laid along the stretch
                    // vector: a turbulent edge torn by noise scrolling down the stream, white-yellow at its axis, the
                    // particle colour (orange to deep red) out to the edge, soft ends so the segments overlap into one stream
                    float roll = fbm(float2(d.x * 1.3 + i.shape.z, d.y * 2.2 - t * 7.0));
                    float fine = fbm(float2(d.x * 3.1 - i.shape.z, d.y * 4.7 - t * 11.0));
                    float r = abs(d.x) + (roll - .5) * .95 + (fine - .5) * .4;
                    float body = 1 - smoothstep(.35, 1.0, r);
                    if (_SE_FlameLook > .5)
                    {
                        // fb/flames: billowing, not a tube: big slow lobes rolling down the stream swell and pinch its width,
                        // and its outer edge tears into separate tufts
                        float lobe = fbm(float2(d.x * .8 + i.shape.z * 1.7, d.y * 1.3 - t * 4.3));
                        r = abs(d.x) * (.8 + (lobe - .5) * 1.1) + (roll - .5) * 1.15 + (fine - .5) * .55;
                        body = (1 - smoothstep(.3, 1.0, r)) * smoothstep(.05, .35, fine + (1 - abs(d.x)) * .5);
                    }
                    // fb/buildingfire rework (the research report: noise advected along the stream at the jet's speed, not
                    // rising): a jet laid by FlamerJet2 carries its place along the stream (shape.x, in its segment's
                    // half-lengths) and the fuel's speed (shape.z - 1000, the same units a second), so its tears ride down the
                    // stream at the jet's own speed and run on from one segment into the next instead of scrolling in each card
                    float sFlow = 0;
                    if (i.shape.z >= 1000)
                    {
                        sFlow = d.y + i.shape.x - fmod(t, 600.0) * (i.shape.z - 1000);
                        roll = fbm(float2(d.x * 1.3, sFlow * 1.1));
                        fine = fbm(float2(d.x * 3.1 + 5.2, sFlow * 2.35));
                        float lobe2 = fbm(float2(d.x * .8 + 2.7, sFlow * .65));
                        r = abs(d.x) * (.8 + (lobe2 - .5) * 1.1) + (roll - .5) * 1.15 + (fine - .5) * .55;
                        body = (1 - smoothstep(.3, 1.0, r)) * smoothstep(.05, .35, fine + (1 - abs(d.x)) * .5);
                    }
                    float ends = smoothstep(-1.0, -.55, d.y) * (1 - smoothstep(.55, 1.0, d.y));
                    if (_SE_FireGrade.x > .5) ends *= 1 - smoothstep(.62, .97, abs(d.x));   // fb/firelook: no straight card edge along the stream
                    if (i.shape.z >= 1000 && i.shape.y > .5)
                    {
                        // fb/buildingfire (rework7: the stream's wide last segment and its torn pieces ended in a straight cut, a
                        // hard rectangle): a segment flagged frayed (FlamerJet2: the stream's front, a torn piece; stretch.w 8)
                        // has its ends rounded (the corners go first) and torn by the flowing noise, so it fades out in ragged
                        // tufts and the stream's end is a frayed billow, never a card's edge. (Every segment so: the stream
                        // beaded where the overlapping ends met.)
                        float endN = fbm(float2(d.x * 2.3 + 7.1, sFlow * 1.7 + 3.9));
                        float eR = abs(d.y) + d.x * d.x * .45 + (endN - .5) * .8;
                        ends = (1 - smoothstep(.25, .9, eR)) * (1 - smoothstep(.6, .95, abs(d.x)));
                    }
                    a = body * ends * i.color.a;
                    half hot = (half)saturate(.95 - r * 2.2);
                    color = lerp(i.color.rgb, half3(1.0h, .88h, .55h), hot * hot * .85h) * (1 + i.shape.w);
                    // the alpha-blended body's ragged outer fringe darkens toward soot (real fuel fire smokes at its edges)
                    if (_SE_FlameLook > .5 && _DstBlend > 5) color = lerp(color, half3(.16h, .07h, .03h), (half)(saturate((r - .5) * 2.2) * .55));
                    if (_SE_FireGrade.x > .5) fireRoot = hot;
                    if (procFlame)
                    {
                        // fb/firelook: the stream from the same procedural fire: a warped noise tears its sides into licks and
                        // its colour is the blackbody ramp of its heat (the particle's colour still cools it down the jet)
                        float wn = SE_PFbm(i.shape.z >= 1000 ? float2(d.x * 2.1 + 3.3, sFlow * 1.3) : float2(d.x * 2.1 + i.shape.z * 3.0, d.y * 2.6 - fmod(t, 900.0) * 8.5));
                        a *= smoothstep(.12, .45, body * 1.05 + (wn - .5) * .9);
                        float ph = saturate(body * (1.12 - r * .75) * (.8 + wn * .45));
                        color = SE_FireRamp(ph, hot) * lerp(i.color.rgb, 1, .45) * (1 + i.shape.w * .5);
                        if (_DstBlend > 5) color = lerp(color, half3(.14h, .065h, .03h), (half)(saturate((r - .55) * 2.4) * .5));
                    }
                }
                else if (i.kind > 2.5)
                {
                    // streak: bright core along its length, soft sides
                    float side = 1 - smoothstep(0.0, 1.0, abs(d.x));
                    float along = smoothstep(-1.0, -0.6, d.y) * (1 - smoothstep(0.6, 1.0, d.y));
                    a = side * side * along * i.color.a;
                    color = i.color.rgb * (1 + i.shape.w);
                }
                else
                {
                    // puff: a lit volume rather than a flat disc. The noise is domain-warped and drifts, so the
                    // billows roll and churn; a sphere normal perturbed by that noise is lit by the real sun
                    // (wrapped diffuse, a shadowed far side, ambient from the sky) with a bright silver rim when
                    // the sun is behind the smoke. Puffs fade where they meet the ground (soft particles).
                    float r = length(d);
                    float2 warp = float2(fbm(d * 1.6 + i.shape.z + t * .07), fbm(d * 1.6 - i.shape.z + 3.1 - t * .05)) - .5;
                    float n = fbm(d * 2.2 + warp * 1.4 + i.shape.z + float2(0, -t * 0.15));
                    float edge = 1 - smoothstep(.10, .98, r + (n - .5) * .42);
                    float fine = fbm(d * 5.8 + warp * 2.0 + i.shape.z * 1.3);
                    edge *= .70 + .30 * fine;
                    if (i.shape.w > 0)
                        color = i.color.rgb * (1 + i.shape.w * (1 - r));
                    else
                    {
                        float bulge = sqrt(saturate(1 - r * r));
                        float3 nv = normalize(float3(d.x + (n - .5) * .9, d.y + (fine - .5) * .7, bulge * 1.2 + .15));
                        float3 nw = normalize(UNITY_MATRIX_V[0].xyz * nv.x + UNITY_MATRIX_V[1].xyz * nv.y + UNITY_MATRIX_V[2].xyz * nv.z);
                        float3 sun = normalize(_MainLightPosition.xyz);
                        float wrapped = pow(saturate(dot(nw, sun) * .5 + .5), 1.6);
                        float3 view = normalize(_WorldSpaceCameraPos - i.positionWS);
                        float behind = pow(saturate(dot(-view, sun)), 6) * (1 - edge) * 2.2 * (1 + _SE_SmokeLight * .7);     // forward scattering at thin edges
                        // lit smoke (particle core, High/Ultra): self-shadowing. The billow density one step toward
                        // the sun, across the puff, darkens the side the light must cross first, so a column reads
                        // as a rounded volume with a sunlit flank instead of evenly shaded cut-outs
                        float self = 1;
                        if (_SE_FxLimits.y > .5)
                        {
                            float2 sun2 = float2(dot(sun, UNITY_MATRIX_V[0].xyz), dot(sun, UNITY_MATRIX_V[1].xyz));
                            float toward = fbm((d + sun2 * .32) * 2.2 + warp * 1.4 + i.shape.z + float2(0, -t * 0.15));
                            float core = saturate(1 - length(d + sun2 * .45));
                            self = lerp(.5, 1.08, saturate(.55 + (n - toward) * 2.4 - core * .3));
                        }
                        half3 light = SE_Ambient(nw) * .85 + _MainLightColor.rgb * (wrapped * .85 * self + behind) * (1 - SE_CloudShadow(i.positionWS));
                        // fb/buildingfire (rework10 night review: the smoke over a burning building read as a dark hole over its fire)
                        // at night the fire light map lights the smoke over the flames from below (the column leans off it downwind)
                        light += SE_FireLight(i.positionWS, half3(0, -1, 0)) * (half)(3.5 * saturate(_SE_BurnFront.w));
                        if (_SE_FxLightCount > 0) light += SE_FxLights(i.positionWS, _SE_SmokeLight > .5 ? normalize(nw - half3(0, .8, 0)) : nw) * (half)lerp(.35, 1.1, _SE_SmokeLight);   // trailer pass 4: lit from inside and below (one light sum, as before)   // lighting pass: fires and blasts light the smoke over them
                        color = i.color.rgb * clamp(light, .18, 1.6) * (.86 + (n - .5) * .28);
                        color = SE_SmokeNight(color, i.color.rgb, (half)(saturate(r * r * 1.15) * (.6 + .4 * fine)));
                    }
                    a = i.color.a * edge;
                    if (_SE_SoftParticles > .5)
                    {
                        float2 suv = GetNormalizedScreenSpaceUV(i.positionCS);
                        float scene = LinearEyeDepth(SampleSceneDepth(suv), _ZBufferParams);
                        float here = LinearEyeDepth(i.positionCS.z, _ZBufferParams);
                        a *= saturate((scene - here) / .07);
                    }
                }
                float emis = 1 + min(i.shape.w, 2);
                // fb/firelook: graded fire under ACES. The alpha-blended body stays near LDR (it is the flame's colour, not its
                // light), the additive core keeps its HDR only toward the root (bloom from the base, orange tips), and the
                // whole fire is held at one brightness through the day (_SE_FireGrade.y undoes the night exposure lift)
                if (fireRoot >= 0)
                    emis = (_DstBlend > 5 ? min(emis, 1.2) : 1 + min(i.shape.w, 1.6) * lerp(.35, 1, fireRoot)) * _SE_FireGrade.y;
                // fb/firelook: a procedural tongue is already linear (the additive core pass adds a softer copy of it)
                half3 outRgb = procCol.x >= 0 ? (half3)(procCol * (_DstBlend > 5 ? 1.0 : .75) * _SE_FireGrade.y) : SRGBToLinear(saturate(color)) * emis;
                return half4(SE_MixFog(outRgb, i.fogCoord, SE_SunScatter(i.positionWS)), saturate(a));   // fog lit toward the sun, as on the ground
            }
            ENDHLSL
        }
    }
}
