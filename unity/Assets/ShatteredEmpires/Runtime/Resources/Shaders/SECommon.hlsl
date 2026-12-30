#ifndef SE_COMMON_INCLUDED
#define SE_COMMON_INCLUDED
// Shared lighting for Shattered Empires' URP shaders: main light with shadows, additional lights,
// spherical-harmonics ambient, distance fog, and a soft fog-of-war field.

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// fog of war: R8 texture covering one world period (x) by the map depth (z); 1 = visible
TEXTURE2D(_SE_FogTex); SAMPLER(sampler_SE_FogTex);
float4 _SE_FogParams;   // x = 1/period, y = 1/depth, z = enabled (0/1), w = explored-dim strength

// map texture coordinates of a Unity world position (Unity z is the map's z mirrored; see MapSpace)
float2 SE_MapUV(float3 positionWS) { return float2(positionWS.x * _SE_FogParams.x, -positionWS.z * _SE_FogParams.y); }

float SE_Visibility(float3 positionWS)
{
    if (_SE_FogParams.z < 0.5) return 1.0;
    return SAMPLE_TEXTURE2D_LOD(_SE_FogTex, sampler_SE_FogTex, SE_MapUV(positionWS), 0).r;
}

// per-hex ground state: r = developed city ground, g = shelled ground (no-man's land),
// b = rain-wet ground, a = crater density
TEXTURE2D(_SE_GroundTex); SAMPLER(sampler_SE_GroundTex);
float4 SE_Ground(float3 positionWS) { return SAMPLE_TEXTURE2D_LOD(_SE_GroundTex, sampler_SE_GroundTex, SE_MapUV(positionWS), 0); }
// fb/terrainlook (2026-12-28, Landscape/ReliefField.cs): the lie of the land per hex, r = the hex's height less its surround over
// about two hexes, g = over about six (world units, negative in a hollow; 0 on water). _SE_ReliefParams: x on (0: unset or
// -perf-off relief), y hillshade, z hollow shade, w height tint. Uses the ground texture's sampler: only for shaders that
// sample SE_Ground too (Terrain, GroundOverlay through SERoads), or the unused sampler is stripped and the pass fails.
TEXTURE2D(_SE_ReliefTex);
float4 _SE_ReliefParams;
half2 SE_LieOfLand(float3 positionWS)
{
    return _SE_ReliefParams.x < .5 ? half2(0, 0) : (half2)SAMPLE_TEXTURE2D_LOD(_SE_ReliefTex, sampler_SE_GroundTex, SE_MapUV(positionWS), 0).rg;
}
// Hollows hold shade, crests catch a little more light: the albedo factor for the lie of the land (1 with the relief off).
half SE_HollowShade(half2 lie)
{
    half c = lie.x * .55h + lie.y * .45h;
    return 1.0h + clamp(c * .95h, -.17h, .07h) * (half)_SE_ReliefParams.z;
}
// per-hex wildfire state (GroundField, feedback 2026-12-18 R1): r = burnt ash, g = burning now, b = felled timber / litter
TEXTURE2D(_SE_FireTex);
float4 SE_Fire(float3 positionWS) { return SAMPLE_TEXTURE2D_LOD(_SE_FireTex, sampler_SE_GroundTex, SE_MapUV(positionWS), 0); }
// the same with the fire texture's own sampler, for shaders that never sample the ground texture (InstancedLit's tree
// char, 2026-12-19): borrowing sampler_SE_GroundTex there fails to compile, and the pass then draws nothing
SAMPLER(sampler_SE_FireTex);
float4 SE_FireOwn(float3 positionWS) { return SAMPLE_TEXTURE2D_LOD(_SE_FireTex, sampler_SE_FireTex, SE_MapUV(positionWS), 0); }
// fb/firelook checkpoint 2b: the fire's ARRIVAL FIELD (EffectsRenderer.FireFront.cs, FireField.cs), a window of cells round
// the view in world xz (_SE_FrontRect: xy corner, z 1 / texel x, w 1 / texel z, 0 when not live; _SE_FrontInfo.xy its texels,
// z the cells per texel): r the seconds to the front clamped to +-5 (burnt negative), g the front's heat, b the seconds since
// it passed (negative ahead). Returns x the signed distance to the front (units, < 0 burnt), y the seconds since it passed, z
// the heat, w how far the window covers (0 outside it, fading over its last 16 texels). Four loads, no sampler.
TEXTURE2D(_SE_FrontTex);
float4 _SE_FrontRect;
float4 _SE_FrontInfo;
float4 SE_FireField(float3 wp)
{
    if (_SE_FrontRect.w <= 0) return float4(9, -8, 0, 0);
    float2 q = (wp.xz - _SE_FrontRect.xy) * _SE_FrontRect.zw - .5;
    float2 n = _SE_FrontInfo.xy - 2;
    if (any(q < 0) || any(q > n)) return float4(9, -8, 0, 0);
    int2 c = (int2)floor(q); float2 f = q - c;
    float4 a = LOAD_TEXTURE2D_LOD(_SE_FrontTex, c, 0), b = LOAD_TEXTURE2D_LOD(_SE_FrontTex, int2(c.x + 1, c.y), 0);
    float4 d = LOAD_TEXTURE2D_LOD(_SE_FrontTex, int2(c.x, c.y + 1), 0), e = LOAD_TEXTURE2D_LOD(_SE_FrontTex, c + 1, 0);
    float4 v = lerp(lerp(a, b, f.x), lerp(d, e, f.x), f.y);
    float2 g = float2(lerp(b.x - a.x, e.x - d.x, f.y) * _SE_FrontRect.z, lerp(d.x - a.x, e.x - b.x, f.x) * _SE_FrontRect.w);
    float edge = min(min(q.x, q.y), min(n.x - q.x, n.y - q.y));
    return float4(v.x / max(length(g), 1e-3), v.z, v.y, saturate(edge / 16));
}
// the same, smoothed: a quadratic B-spline over 3x3 texels on the time itself (nine loads), so the burn's edge, its bays and its
// islands are curves wherever the times say little (a front held for minutes, an island), never the cells' stair steps
float4 SE_FireFieldSmooth(float3 wp)
{
    if (_SE_FrontRect.w <= 0) return float4(9, -8, 0, 0);
    float2 q = (wp.xz - _SE_FrontRect.xy) * _SE_FrontRect.zw - .5;
    float2 n = _SE_FrontInfo.xy - 2;
    if (any(q < 1) || any(q > n - 1)) return SE_FireField(wp);
    int2 c = (int2)round(q); float2 t = q - c;
    float2 w0 = .5 * (.5 - t) * (.5 - t), w1 = .75 - t * t, w2 = .5 * (.5 + t) * (.5 + t);
    float2 d0 = t - .5, d1 = -2 * t, d2 = t + .5;
    float4 v = 0; float2 g = 0;
    [unroll] for (int j = -1; j <= 1; j++)
    {
        float wy = j < 0 ? w0.y : (j == 0 ? w1.y : w2.y), dy = j < 0 ? d0.y : (j == 0 ? d1.y : d2.y);
        [unroll] for (int i = -1; i <= 1; i++)
        {
            float wx = i < 0 ? w0.x : (i == 0 ? w1.x : w2.x), dx = i < 0 ? d0.x : (i == 0 ? d1.x : d2.x);
            float4 s = LOAD_TEXTURE2D_LOD(_SE_FrontTex, c + int2(i, j), 0);
            v += s * (wx * wy);
            g += s.x * float2(dx * wy, wx * dy);
        }
    }
    g *= _SE_FrontRect.zw;
    float edge = min(min(q.x, q.y), min(n.x - q.x, n.y - q.y));
    return float4(v.x / max(length(g), 1e-3), v.z, v.y, saturate(edge / 16));
}
// a tree's char (the fire texture's a) where the field covers: green until the front reaches it, charred over the ~35 s after;
// back to the hex's own value minutes later (the burnt hex's snags)
half SE_FieldChar(float3 wp, half hexChar)
{
    float4 ff = SE_FireField(wp);
    if (ff.w <= 0) return hexChar;
    float c = ff.x < 0 ? smoothstep(0, 35, ff.y) : 0;
    return (half)lerp(hexChar, c, ff.w * (1 - smoothstep(150, 220, ff.y)));
}
// fb/firelook (2026-12-29): x 1 = the burn front look (the terrain's glowing front line and smoulder spots), y the fire's
// emissive for the time of day (as Billboard's _SE_FireGrade.y), z 1 = the crown burn-away and ember-speckled trunks, 2 = the glowing line climbing a burning plant too
// (Foliage.shader). 0 when unset: the look before. Set by Atmosphere.
float4 _SE_BurnFront;
// blightatmo (2026-12-22): corruption of the land (Horde/MireCorruption.cs). r = how long the Mire's slick has held the hex
// (0 clean .. 1 dead grey ground and trees), one texel per hex in map UV; _SE_BlightParams.x 1 while a Blight match draws
// it, 0 everywhere else (both helpers return 0 without a texture read). No sampler of its own: SE_Corruption borrows the
// ground texture's (Terrain), SE_CorruptionOwn the fire texture's (InstancedLit, which never samples the ground texture).
TEXTURE2D(_SE_BlightTex);
float4 _SE_BlightParams;
float SE_Corruption(float3 positionWS) { return _SE_BlightParams.x < .5 ? 0 : SAMPLE_TEXTURE2D_LOD(_SE_BlightTex, sampler_SE_GroundTex, SE_MapUV(positionWS), 0).r; }
float SE_CorruptionOwn(float3 positionWS) { return _SE_BlightParams.x < .5 ? 0 : SAMPLE_TEXTURE2D_LOD(_SE_BlightTex, sampler_SE_FireTex, SE_MapUV(positionWS), 0).r; }

// drifting cloud shadows: x = cover (0..1), y = wind x, z = wind z, w = speed
float4 _SE_Clouds;
float4 _SE_Wind; // world-space x/z vector, z strength, w gust 0..1 (Atmosphere)
float _SE_Wetness;   // camera-local rain wetness (Atmosphere); regional wetness is in the weather field
float _SE_Glare;
float _SE_CityPower;
half4 _SE_AmbientSky, _SE_AmbientEquator, _SE_AmbientGround;
float4 _SE_Haze;
half4 _SE_HazeColor;
// How much further back the telephoto match camera stands than the zoom distance (ViewLod.cs; 0 otherwise).
// Detail fades measured from the eye subtract it, so they follow the zoom as with the old camera.
float _SE_EyeOffset;
float SE_ViewDistance(float3 positionWS) { return max(distance(_WorldSpaceCameraPos, positionWS) - _SE_EyeOffset, 0.0); }
half3 SE_Ambient(half3 n)
{
    return n.y >= 0 ? lerp(_SE_AmbientEquator.rgb, _SE_AmbientSky.rgb, n.y)
        : lerp(_SE_AmbientEquator.rgb, _SE_AmbientGround.rgb, -n.y);
}
float SE_CloudNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3 - 2 * f);
    float a = frac(sin(dot(i, float2(127.1, 311.7))) * 43758.5);
    float b = frac(sin(dot(i + float2(1, 0), float2(127.1, 311.7))) * 43758.5);
    float c = frac(sin(dot(i + float2(0, 1), float2(127.1, 311.7))) * 43758.5);
    float d = frac(sin(dot(i + float2(1, 1), float2(127.1, 311.7))) * 43758.5);
    return lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}
// ---- regional weather (WeatherField.cs): one texel per 8x8-hex weather cell, r cloud, g rain, b storm,
// a wetness; the previous and the latest server snapshot, blended along the wind between updates
TEXTURE2D(_SE_WxPrev); SAMPLER(sampler_SE_WxPrev);
TEXTURE2D(_SE_WxNext);
float4 _SE_WxParams;    // x = blend prev->next, y = visual intensity (player setting), z = enabled, w = time (s)
float4 _SE_WxScale;     // xy: world (x, -z) -> weather uv
float4 _SE_WxAdvect;    // xy: prev uv offset, zw: next uv offset (wind advection between snapshots)
float4 _SE_Strikes[4];  // lightning strikes (StormClouds.cs): xyz world position, w start time (_SE_WxParams.w clock)
float4 _SE_StrikeAmp;   // strength of each strike (0 = none)
#define SE_CLOUD_BASE 17.0

half4 SE_WeatherAt(float2 xzWS)
{
    if (_SE_WxParams.z < 0.5) return 0;
    float2 uv = float2(xzWS.x, -xzWS.y) * _SE_WxScale.xy;
    half4 a = SAMPLE_TEXTURE2D_LOD(_SE_WxPrev, sampler_SE_WxPrev, uv + _SE_WxAdvect.xy, 0);
    half4 b = SAMPLE_TEXTURE2D_LOD(_SE_WxNext, sampler_SE_WxPrev, uv + _SE_WxAdvect.zw, 0);
    return lerp(a, b, (half)_SE_WxParams.x);
}

// The second weather pair (WeatherField.cs, same blend and advection): r fog, g cold (snow falls above .5),
// b lying snow cover, a unused.
TEXTURE2D(_SE_WxPrev2);
TEXTURE2D(_SE_WxNext2);
half4 SE_WeatherAt2(float2 xzWS)
{
    if (_SE_WxParams.z < 0.5) return 0;
    float2 uv = float2(xzWS.x, -xzWS.y) * _SE_WxScale.xy;
    half4 a = SAMPLE_TEXTURE2D_LOD(_SE_WxPrev2, sampler_SE_WxPrev, uv + _SE_WxAdvect.xy, 0);
    half4 b = SAMPLE_TEXTURE2D_LOD(_SE_WxNext2, sampler_SE_WxPrev, uv + _SE_WxAdvect.zw, 0);
    return lerp(a, b, (half)_SE_WxParams.x);
}

// ---- storm systems (StormSystems.cs; server weather.js systemProfile): up to four, two vectors each, Unity world
// [2i]   xy centre (world x, z), z radius, w intensity (0..1, already eased between snapshots)
// [2i+1] x kind (0 squall line, 1 hurricane), y spin (+1 counter-clockwise from above), z heading (radians, Unity xz), w seed
float4 _SE_WxSys[8];
float4 _SE_WxSysN;      // x count, y wrap (0/1), z period, w unused
TEXTURE2D(_SE_CloudNoiseTex); SAMPLER(sampler_SE_CloudNoiseTex);   // tileable cloud noise (StormSky.cs)
#define SE_SKY_Y 20.0   // the storm cloud deck (StormSky)

float2 SE_SysRel(float2 xzWS, float4 a)
{
    float2 rel = xzWS - a.xy;
    if (_SE_WxSysN.y > 0.5) rel.x -= _SE_WxSysN.z * round(rel.x / _SE_WxSysN.z);
    return rel;
}

// One system's (cloud, storm, rain) at an offset from its centre, Unity world: the server's profile (axisymmetric
// hurricane, bowed squall line) plus, for hurricanes, the rotating spiral bands (arms 0..1, also returned).
half3 SE_SysProfile(float2 rel, float4 a, float4 b, float time, out half arms)
{
    arms = 0;
    float R = a.z, s = a.w;
    if (s <= 0.001 || R <= 0) return 0;
    if (b.x > 0.5)
    {
        float r = length(rel), k = r / R;
        if (k > 1.1) return 0;
        float rm = 0.2 * R;
        float eye = smoothstep(0.3 * rm, 0.55 * rm, r);
        float wall = exp(-((r - rm) / (0.42 * rm)) * ((r - rm) / (0.42 * rm)));
        float bands = smoothstep(0.9 * rm, 1.6 * rm, r) * (1 - smoothstep(0.55, 1.0, k));
        float shield = 1 - smoothstep(0.35, 1.05, k);
        float th = atan2(rel.y, rel.x);
        float spiral = 0.5 + 0.5 * cos(2 * b.y * th + 5.0 * log(max(r, 1e-3) / rm) - time * 0.06 + b.w);
        arms = (half)(spiral * spiral * bands);
        float grow = saturate(0.35 + s);
        return half3(eye * saturate(max(wall, 0.32 * bands + 0.62 * shield)) * grow,
            eye * saturate(wall + 0.22 * bands) * s,
            eye * saturate(wall * 0.95 + 0.3 * bands + 0.2 * shield) * saturate(s * 1.2));
    }
    // squall line: map heading h (z south) is Unity heading -h; along the line (u), along the motion (v)
    float2 f = float2(cos(b.z), sin(b.z));
    float u = dot(rel, float2(-f.y, f.x)) / R, v = dot(rel, f);
    if (abs(u) > 1.05 || v > 0.3 * R || v < -0.95 * R) return 0;
    float lat = 1 - smoothstep(0.62, 1.0, abs(u));
    float e = v - (0.2 * R * (1 - u * u) - 0.08 * R);
    float conv = exp(-((e + 0.07 * R) / (0.075 * R)) * ((e + 0.07 * R) / (0.075 * R)));
    float shelf = exp(-((e - 0.01 * R) / (0.035 * R)) * ((e - 0.01 * R) / (0.035 * R)));
    float trail = e < 0 ? exp(e / (0.45 * R)) * smoothstep(0.02 * R, -0.04 * R, e) : 0;
    return half3(lat * saturate(conv + shelf * 0.7 + trail * 0.72) * saturate(0.35 + s), lat * conv * s, lat * saturate(conv * 0.95 + trail * 0.75) * s);
}

// All live systems at a point (strongest of each): x cloud, y storm, z rain, w spiral bands.
half4 SE_SystemsAt(float2 xzWS)
{
    half4 o = 0;
    int n = (int)_SE_WxSysN.x;
    [loop] for (int i = 0; i < n && i < 4; i++)
    {
        half arms;
        half3 p = SE_SysProfile(SE_SysRel(xzWS, _SE_WxSys[2 * i]), _SE_WxSys[2 * i], _SE_WxSys[2 * i + 1], _SE_WxParams.w, arms);
        o = max(o, half4(p, arms));
    }
    return o;
}

// How much heavy cloud and storm overhead darken this point (0..1): the weather is read where the sun ray
// through this point meets the cloud base, so the shade sits under the storm clouds as drawn.
half SE_StormShade(float3 positionWS)
{
    if (_SE_WxParams.z < 0.5 || _SE_WxParams.y <= 0.001) return 0;
    float3 L = _MainLightPosition.xyz;
    float lift = max(SE_CLOUD_BASE - positionWS.y, 0.0) / max(L.y, 0.35);
    float2 p = positionWS.xz + L.xz * lift;
    half4 w = SE_WeatherAt(p);
    half cover = smoothstep(0.42h, 0.95h, w.r) * 0.42h + w.b * 0.62h + w.g * 0.12h;
    // storm systems: the shadow of their cloud deck (spiral bands included), broken up like the clouds
    if (_SE_WxSysN.x > 0.5)
    {
        float2 ps = positionWS.xz + L.xz * (max(SE_SKY_Y - positionWS.y, 0.0) / max(L.y, 0.35));
        half4 sys = SE_SystemsAt(ps);
        if (sys.x > 0.004h)
        {
            half n2 = SAMPLE_TEXTURE2D_LOD(_SE_CloudNoiseTex, sampler_SE_CloudNoiseTex, ps * 0.011, 1).r;
            half body = saturate(max(sys.x, sys.w * 0.9h) * (0.7h + 0.6h * n2));
            cover = max(cover, body * 0.62h + sys.y * 0.38h);
        }
    }
    if (cover <= 0.004h) return 0;
    float n = SE_CloudNoise(p * 0.05 - _SE_Clouds.yz * 1.1);
    return saturate(cover * (0.72h + 0.56h * (half)n)) * (half)_SE_WxParams.y;
}

// Local light from recent lightning strikes (a few hexes around each).
half SE_StrikeLight(float3 positionWS)
{
    if (_SE_WxParams.z < 0.5) return 0;
    half f = 0;
    [unroll] for (int i = 0; i < 4; i++)
    {
        float age = _SE_WxParams.w - _SE_Strikes[i].w;
        float amp = _SE_StrikeAmp[i];
        if (amp <= 0 || age < 0 || age > 0.7) continue;
        float2 d = positionWS.xz - _SE_Strikes[i].xz;
        float k = saturate(1.0 - dot(d, d) * (1.0 / (24.0 * 24.0)));
        // a real flash is a dim leader, then two to four return strokes ~60-120 ms apart, each a sharp spike
        // with a short afterglow; the stroke times vary per strike (seeded by its slot and start time)
        float seed = frac(_SE_Strikes[i].w * 0.6180339 + i * 0.37);
        float t1 = 0.05 + seed * 0.03, t2 = t1 + 0.07 + seed * 0.06, t3 = t2 + 0.09 + frac(seed * 7.3) * 0.08;
        float strokes = 0.25 * saturate(age * 25.0) * exp(-age * 9.0)
            + (age >= t1 ? exp(-(age - t1) * 30.0) : 0)
            + (age >= t2 ? 0.75 * exp(-(age - t2) * 34.0) : 0)
            + (seed > 0.35 && age >= t3 ? 0.55 * exp(-(age - t3) * 26.0) : 0);
        f += (half)(amp * k * k * strokes * 1.4);
    }
    return f * (half)_SE_WxParams.y;
}

// Drifting cloud shadows (weather fix 2026-12-13: "no indication of clouds"). With the regional weather live, the
// shadow is the cloud deck's own fair-weather/overcast field (StormSky.shader, background layer) read where the sun
// ray through this point meets the deck (SE_SKY_Y): the same noise texture, scale, warp and drift, so at strategic
// zoom every visible cloud sits over its shadow, and close in the same shadows still drift across the ground. Broken
// cloud gives crisp moving patches; overcast an almost even shade with brighter gaps. Returns how much direct sun
// is blocked (0..~.8): SE_Shade applies it to the main light only, so ambient light stays.
// Cost: one weather fetch pair, then three noise fetches only where there is cloud.
half SE_CloudShadow(float3 positionWS)
{
    if (_SE_WxParams.z > 0.5)
    {
        float3 L = _MainLightPosition.xyz;
        float2 ps = positionWS.xz + L.xz * (max(SE_SKY_Y - positionWS.y, 0.0) / max(L.y, 0.35));
        half4 wxs = SE_WeatherAt(ps);
        // R2: never below the biome's floor of fair-weather cloud (_SE_Clouds.w; StormSky draws the same floor overhead)
        half cover = max(saturate((wxs.r - 0.05h) * 1.6h), (half)_SE_Clouds.w) * 0.82h;   // StormSky.shader bgCov
        if (cover <= 0.01h) return 0;
        float2 uv = ps * 0.0105 - _SE_Clouds.yz * 0.23;
        float t = _SE_WxParams.w;
        half4 w = SAMPLE_TEXTURE2D_LOD(_SE_CloudNoiseTex, sampler_SE_CloudNoiseTex, uv * 0.31 + 0.21, 2);
        float2 q = uv + (w.rg - 0.5h) * 0.2;
        half4 a = SAMPLE_TEXTURE2D_LOD(_SE_CloudNoiseTex, sampler_SE_CloudNoiseTex, q, 1);
        half4 b = SAMPLE_TEXTURE2D_LOD(_SE_CloudNoiseTex, sampler_SE_CloudNoiseTex, q * 2.73 + float2(t * 0.011, -t * 0.007), 2);
        half n = (a.r * 0.45h + a.b * 0.55h) * 0.6h + (b.b * 0.55h + b.g * 0.45h) * 0.26h + 0.07h;
        half body = smoothstep(1.0h - cover, 1.0h - cover + 0.3h, n) * smoothstep(0.0h, 0.12h, cover);
        // under storms SE_StormShade already darkens everything: the cloud pattern stays, weaker
        return body * 0.8h * (1.0h - wxs.b * 0.75h) * (half)_SE_WxParams.y;   // 0.8.1: weaker under storms (was .5)
    }
    // the menu and replays without a weather field: the camera's cover, value noise
    float c = max(_SE_Clouds.x, _SE_Clouds.w);
    if (c <= 0.01) return 0;
    float2 p = positionWS.xz * 0.045 - _SE_Clouds.yz;
    float nn = SE_CloudNoise(p) * 0.6 + SE_CloudNoise(p * 2.3 + 7.1) * 0.4;
    return smoothstep(1.0 - c * 0.85, 1.05 - c * 0.6, nn) * 0.8;
}

// wet ground, puddles, rain ripples and snow cover (SE_SurfaceWeather, SE_WetSheen)
#include "SEWeatherSurface.hlsl"

// Light from effects (lighting pass, 2026-12-22): explosions, muzzle flashes and fires, chosen on the CPU each frame
// (EffectsRenderer.Lights.cs: capped by the effects setting, prioritised by size and distance from the view) and
// summed here, so every SE_Shade surface (ground, trees, units, buildings, decals, the Mire) is lit by every chosen
// light. URP's forward path gives an instanced batch only its few per-object lights for the whole batch; this does not.
// A wrapped diffuse so trunks and canopies facing away from a fire still catch some of its colour. One uniform loop,
// skipped entirely when no light is live.
float _SE_FxLightCount;
// fb/polishfx (2026-12-28) kill switches (Atmosphere, from PerfFlags; 1 = the old look): x mirelight, y foam, z wintertone, w flamecards
float4 _SE_PolishOff;
float4 _SE_FxLightPos[32];    // xyz world position, w = 1 / range^2
half4 _SE_FxLightColor[32];    // rgb linear colour x intensity
half3 SE_FxLights(float3 positionWS, half3 normalWS)
{
    half3 sum = 0;
    int n = (int)_SE_FxLightCount;
    [loop] for (int k = 0; k < n; k++)
    {
        float3 d = _SE_FxLightPos[k].xyz - positionWS;
        float d2 = dot(d, d);
        float f = d2 * _SE_FxLightPos[k].w;
        if (f < 1.0)
        {
            half fade = (half)saturate(1.0 - f * f);
            half ndl = saturate((half)dot(normalWS, (half3)(d * rsqrt(max(d2, 1e-6)))) * .7h + .3h);
            #if defined(SE_FX_SOFT_CORE)
            // fb/polishfx (2026-12-28): on the Mire every effect light is an area source about a metre across (1 / (d² + .25),
            // half strength): units wading in the tide fire their flashes inside its surface, and even the softer core still
            // burnt small white discs into the dark tar. Now a warm glow at most twice the light's colour. -perf-off mirelight
            if (_SE_PolishOff.x < .5) sum += _SE_FxLightColor[k].rgb * (fade * fade * .5h / (half)(d2 + .25)) * ndl;
            else sum += _SE_FxLightColor[k].rgb * (fade * fade / (half)max(d2, SE_FX_SOFT_CORE)) * ndl;
            #else
            sum += _SE_FxLightColor[k].rgb * (fade * fade / (half)max(d2, .012)) * ndl;
            #endif
        }
    }
    return sum;
}

// fb/firelook (2026-12-29): the fire light map (EffectsRenderer.FireLightMap.cs): all fires near the view splatted top-down
// into a small texture (r: the summed fx-light falloff), a window in world xz (_SE_FireLightRect: xy its corner, z 1 / its
// size, w 1 while live), lit in the fire's colour (_SE_FireLightColor rgb, w the particle clock for the flicker). Bilinear by
// four loads (no sampler slot). 0 when off.
TEXTURE2D(_SE_FireLightTex);
float4 _SE_FireLightRect;
float4 _SE_FireLightColor;
// fb/firelook (redirect C): the light map's raw strength at a point (0 away from every fire .. under 1 in the flames; no
// colour, no flicker): how hard a fire burns right here, for things that char and glow where they burn (InstancedLit)
half SE_FireHeat(float3 positionWS)
{
    if (_SE_FireLightRect.w < .5) return 0;
    float2 uv = (positionWS.xz - _SE_FireLightRect.xy) * _SE_FireLightRect.z;
    if (any(uv <= 0) || any(uv >= 1)) return 0;
    float2 q = uv * 128.0 - .5;
    int2 c = (int2)floor(q);
    float2 f = q - c;
    int2 c1 = min(c + 1, 127); c = max(c, 0);
    return (half)lerp(lerp(LOAD_TEXTURE2D(_SE_FireLightTex, c).r, LOAD_TEXTURE2D(_SE_FireLightTex, int2(c1.x, c.y)).r, f.x),
                      lerp(LOAD_TEXTURE2D(_SE_FireLightTex, int2(c.x, c1.y)).r, LOAD_TEXTURE2D(_SE_FireLightTex, c1).r, f.x), f.y);
}
half3 SE_FireLight(float3 positionWS, half3 normalWS)
{
    if (_SE_FireLightRect.w < .5) return 0;
    float2 uv = (positionWS.xz - _SE_FireLightRect.xy) * _SE_FireLightRect.z;
    if (any(uv <= 0) || any(uv >= 1)) return 0;
    float2 q = uv * 128.0 - .5;
    int2 c = (int2)floor(q);
    float2 f = q - c;
    int2 c1 = min(c + 1, 127); c = max(c, 0);
    float k = lerp(lerp(LOAD_TEXTURE2D(_SE_FireLightTex, c).r, LOAD_TEXTURE2D(_SE_FireLightTex, int2(c1.x, c.y)).r, f.x),
                   lerp(LOAD_TEXTURE2D(_SE_FireLightTex, int2(c.x, c1.y)).r, LOAD_TEXTURE2D(_SE_FireLightTex, c1).r, f.x), f.y);
    float2 e = min(uv, 1 - uv);
    k *= saturate(min(e.x, e.y) * 14.0);
    // the flames' flicker, varying across the fire
    float t = _SE_FireLightColor.w;
    // fb/firelook: at the flames' own slow tempo (about half a pulse to a pulse a second), not a fast flicker
    k *= .78 + .14 * sin(t * 3.6 + positionWS.x * 1.7 + positionWS.z * .9) + .08 * sin(t * 5.9 + positionWS.z * 2.3);
    // the fires are low: lit from beside and above (as the fx lights' wrapped .7 ndl + .3)
    half facing = saturate(normalWS.y * .4h + .6h);
    return (half3)_SE_FireLightColor.rgb * (half)k * facing;
}

half3 SE_Shade(half3 albedo, float3 positionWS, half3 normalWS, half emission)
{
    // The caller supplies linear reflectance, including decoded colour textures.
    float4 shadowCoord = TransformWorldToShadowCoord(positionWS);
    Light mainLight = GetMainLight(shadowCoord);
    half ndl = saturate(dot(normalWS, mainLight.direction));
    // wrapped diffuse keeps shadowed faces readable at strategic zoom
    half wrapDiffuse = saturate((dot(normalWS, mainLight.direction) + 0.35h) / 1.35h);
    half3 light = mainLight.color * (ndl * 0.75h + wrapDiffuse * 0.25h) * (mainLight.shadowAttenuation * mainLight.distanceAttenuation);
    light *= 1.0h - SE_CloudShadow(positionWS);   // drifting cloud shadows dim the sun only (weather fix 2026-12-13)
    #if defined(_ADDITIONAL_LIGHTS)
    uint count = GetAdditionalLightsCount();
    LIGHT_LOOP_BEGIN(count)
        Light l = GetAdditionalLight(lightIndex, positionWS);
        light += l.color * saturate(dot(normalWS, l.direction)) * l.distanceAttenuation;
    LIGHT_LOOP_END
    #endif
    if (_SE_FxLightCount > 0) light += SE_FxLights(positionWS, normalWS);
    light += SE_FireLight(positionWS, normalWS);   // fb/firelook: the fire light map
    half3 ambient = SE_Ambient(normalWS);
    half3 color = albedo * (light + ambient) + albedo * emission;
    return color;
}

float4 _SE_ShroudLit;   // the shroud's sunlit colour (Shroud.cs); w unused
float _SE_ShroudOn;     // 1 while unexplored ground is shrouded

// Forward scattering toward the sun for haze and fog (ALU only): broad and narrow lobes, weaker under cloud.
half3 SE_SunScatter(float3 positionWS)
{
    float3 v = normalize(positionWS - _WorldSpaceCameraPos);
    half s = (half)saturate(dot(v, _MainLightPosition.xyz));
    half s2 = s * s, s4 = s2 * s2, s8 = s4 * s4;
    half lobe = s8 * .10h + s8 * s8 * s8 * .14h;
    return _MainLightColor.rgb * half3(1.0h, .86h, .66h) * lobe * (1.0h - (half)_SE_Clouds.x * .8h) * (half)_SE_Glare;
}

// MixFog with the fog colour lit by the sun glow.
half3 SE_MixFog(half3 color, float fogCoord, half3 glow)
{
    #if defined(FOG_LINEAR) || defined(FOG_EXP) || defined(FOG_EXP2)
    return MixFogColor(color, (half3)(unity_FogColor.rgb + glow), (half)fogCoord);
    #else
    return color;
    #endif
}

// Specular response of the instanced world (units, buildings, props; SE/InstancedLit): normalised Blinn-Phong
// sun highlight with Schlick Fresnel, and the sky reflected at grazing angles so hulls, roofs and glazing catch the
// light along their edges instead of reading as flat colour. ALU only: no textures, no per-instance data.
half3 SE_Specular(half3 n, half3 v, Light sun, half smoothness, half shadow)
{
    half nv = saturate(dot(n, v));
    half3 h = SafeNormalize(sun.direction + v);
    half nh = saturate(dot(n, h)), nl = saturate(dot(n, sun.direction));
    half e = exp2(smoothness * 9.0h + 2.0h);
    half fresnelH = .04h + .96h * pow(1.0h - saturate(dot(h, v)), 5.0h);
    half spec = pow(nh, e) * (e + 8.0h) * (1.0h / 25.13h) * fresnelH * nl * shadow;
    half fresnel = .04h + .96h * pow(1.0h - nv, 5.0h);
    half3 sky = SE_Ambient(reflect(-v, n));
    return sun.color * spec * (half)_SE_Glare + sky * fresnel * lerp(.12h, .55h, smoothness);
}

// A cool sky rim on troops and vehicles so they separate from the ground at operational zoom (strongest there,
// gone in the low close view where the models carry themselves).
float _SE_UnitLift;   // lighting pass (2026-12-22): troop and vehicle materials x this (Atmosphere, by time of day; >= 1)
// daynight follow-up (2026-12-23): a unit-only moonlit lift at dusk and night (Atmosphere: x strength 0..1, yzw the moon's
// linear colour). The land stays dark blue; troop and vehicle materials get a floor of cool ambient, a top light and a rim
// that outlines them against the ground, so a squad reads at tactical zoom in the dark.
float4 _SE_UnitNight;
// worldart 2026-12-23: smoke at night. Without it a dark plume's albedo times the weak night light read as a black hole.
// The smoke's colour lightens toward grey and takes a moonlit floor (gamma space, as the particle colours), and its thin
// edges catch the moon, so a plume reads dark grey-blue with lit edges. 0 by day (_SE_UnitNight.x is the night weight).
half3 SE_SmokeNight(half3 color, half3 albedo, half rim)
{
    half k = (half)_SE_UnitNight.x;
    if (k <= 0.0h) return color;
    half3 moon = sqrt(max((half3)_SE_UnitNight.yzw, 0.0h));
    half3 tint = lerp(albedo, half3(.5h, .5h, .5h), .55h);
    color = max(color, tint * moon * (.72h * k));
    return color + tint * moon * rim * (.55h * k);
}
half3 SE_UnitNightLift(half3 color, half3 albedoLinear, half3 n, half3 v)
{
    half k = (half)_SE_UnitNight.x;
    if (k <= 0.0h) return color;
    half3 moon = (half3)_SE_UnitNight.yzw;
    half up = saturate(n.y);
    half rim = pow(1.0h - saturate(dot(n, v)), 2.5h);
    color = max(color, albedoLinear * moon * (.5h * k));                       // a floor of moonlit ambient on the unit
    color += albedoLinear * moon * up * (.45h * k);                            // light from the sky above
    color += moon * rim * (.35h + .65h * up) * (.5h * k);                      // a cool rim against the dark ground
    return color;
}

half3 SE_UnitRim(half3 n, half3 v, float3 positionWS)
{
    half rim = pow(1.0h - saturate(dot(n, v)), 3.0h);
    half up = saturate(n.y * .5h + .6h);
    half zoom = (half)smoothstep(1.5, 6.0, SE_ViewDistance(positionWS));
    return _SE_AmbientSky.rgb * rim * up * zoom * .22h;
}

// Ground fog banks (weather pass, 2026-12-12): the server's fog channel (SE_WeatherAt2.r: humid, calm air over wet
// ground, rivers and coasts) pools below a ceiling set from the ground height at the view (Atmosphere), so it fills
// valleys and river bottoms while hills and ridges stand clear. Banks are broken into drifting lobes by two octaves of
// noise moving with the integrated wind, thicken with distance through the layer, and are held thinner at strategic
// zoom so units stay readable. Two texture fetches and two noise lookups, only where fog is present.
float4 _SE_FogBank;   // x ceiling (world y), y layer thickness (world units), z strength (0..1, player weather setting), w unused
// R2 (feedback 2026-12-18): standing valley mist. Low ground below the map's lowland ceiling carries the biome's mist even
// in dry weather; it fades out over the thickness above it, so basins and river bottoms are misty and the hills clear.
float4 _SE_Valley;    // x ceiling (world y), y fade thickness (world units), z mist amount 0..1 (Atmosphere, per biome), w unused
half3 SE_FogBank(half3 color, float3 positionWS, float range, half3 glow)
{
    if (_SE_WxParams.z < 0.5 || _SE_FogBank.z <= 0.001) return color;
    half fog = SE_WeatherAt2(positionWS.xz).r;
    half valley = (half)saturate((_SE_Valley.x - positionWS.y) / max(_SE_Valley.y, 0.1) + 0.3);
    fog = max(fog, (half)_SE_Valley.z * valley * valley);
    if (fog <= 0.02h) return color;
    float ceiling = _SE_FogBank.x + fog * _SE_FogBank.y * 0.6;
    float below = (ceiling - positionWS.y) / max(_SE_FogBank.y, 0.1);
    if (below <= -0.25) return color;
    float2 p = positionWS.xz * 0.09 - _SE_Clouds.yz * 2.2;
    float lobes = SE_CloudNoise(p) * 0.65 + SE_CloudNoise(p * 2.7 + 3.1) * 0.35;
    half depth = (half)saturate(below + 0.25 + (lobes - 0.5) * 0.9);
    half thick = (half)saturate(range * 0.035 + 0.2);
    half zoom = (half)lerp(1.0, 0.45, saturate((SE_ViewDistance(positionWS) - 40.0) / 120.0));
    half amount = saturate(fog * 1.3h) * depth * depth * thick * zoom * (half)_SE_FogBank.z * 0.85h;
    half3 fogColor = _SE_HazeColor.rgb * 1.08h + _SE_AmbientSky.rgb * 0.18h + glow * 0.7h;
    return lerp(color, fogColor, amount);
}

half3 SE_ApplyFog(half3 color, float3 positionWS, float fogCoord)
{
    // regional weather: ground, water, units and buildings under heavy cloud and storms are darker, cooler and
    // flatter; recent lightning lights them for an instant (WeatherField / StormClouds)
    if (_SE_WxParams.z > 0.5)
    {
        half shade = SE_StormShade(positionWS);
        half lum = dot(color, half3(0.3h, 0.59h, 0.11h));
        // 0.8.1 polish: storms read close to night at battle zoom (with the overcast sun and grading on top), so
        // the shade takes at most 30 % of the light (was 55 %) and keeps a cool, flat storm grade
        color = lerp(color, lum * half3(0.86h, 0.92h, 1.04h), shade * 0.4h) * (1.0h - shade * 0.3h);
        color += color * SE_StrikeLight(positionWS) * 2.2h;
    }
    // organic edges: the per-hex fog texture is read through a noise warp, so no hexagon outlines show
    float2 warp = float2(SE_CloudNoise(positionWS.xz * .55), SE_CloudNoise(positionWS.xz * .55 + 17.3)) - .5;
    float3 warped = positionWS + float3(warp.x, 0, warp.y) * .75;
    // the bilinear per-hex visibility gets a soft rim (a little under a hex wide): line of sight reads at a glance
    // without a hard black-and-white cut
    float4 fogSample = _SE_FogParams.z < 0.5 ? float4(1, 1, 0, 1) : SAMPLE_TEXTURE2D_LOD(_SE_FogTex, sampler_SE_FogTex, SE_MapUV(warped), 0);
    half vis = smoothstep(0.2h, 0.8h, (half)fogSample.r);
    // 0.8.1 Halo Wars fog (user: "remove total fog of war and just leave the map greyed out with the most recent map
    // available under the unknown area"): there is no cloud bank any more. Everything outside sight is the same map,
    // greyed: most colour gone, a cool slate tint, darker but readable. Ground seen before (fog G, its last-known
    // state) keeps a little more light and colour than never-seen ground (its match-start state), so scouted land
    // still reads at a glance. _SE_FogParams.w scales the whole grade (FogField.UnseenDim, 1 = full).
    half seen = smoothstep(0.3h, 0.7h, (half)fogSample.g);
    half grey = dot(color, half3(0.3h, 0.59h, 0.11h));
    half3 slate = grey.xxx * half3(0.80h, 0.88h, 1.0h);
    half3 dimmed = lerp(color, slate, lerp(0.86h, 0.74h, seen)) * lerp(0.34h, 0.45h, seen);
    dimmed = lerp(color, dimmed, (half)_SE_FogParams.w);
    // a faint dark seam just outside the edge of sight
    half seam = smoothstep(0.0h, 0.35h, vis) * (1.0h - smoothstep(0.35h, 0.8h, vis));
    color = lerp(dimmed, color, vis) * (1.0h - seam * 0.12h * (_SE_FogParams.z > 0.5 ? 1.0h : 0.0h));
    float range = distance(_WorldSpaceCameraPos, positionWS);
    half lowMist = exp(-max(0.0, positionWS.y - .5) * .32);
    half haze = (1.0h - exp(-max(0.0, range - _SE_Haze.y) * _SE_Haze.x)) * lowMist * .16h;
    // Aerial perspective (visual fidelity pass, 0.8.0): looking toward the sun the distant haze and fog glow warm
    // with forward-scattered light, matching the sky shader's sun glow; away from the sun they stay cool.
    half3 glow = SE_SunScatter(positionWS);
    color = SE_FogBank(color, positionWS, range, glow);
    return SE_MixFog(lerp(color, _SE_HazeColor.rgb + glow * .5h, haze), fogCoord, glow);
}

// clamp shadow casters to the near plane (URP's shadow caster convention)
float4 SE_ShadowClamp(float4 positionCS)
{
    #if UNITY_REVERSED_Z
    positionCS.z = min(positionCS.z, UNITY_NEAR_CLIP_VALUE);
    #else
    positionCS.z = max(positionCS.z, UNITY_NEAR_CLIP_VALUE);
    #endif
    return positionCS;
}

float3 _LightDirection;
float3 _LightPosition;

float4 SE_ShadowPositionCS(float3 positionWS, float3 normalWS)
{
    #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    float3 lightDir = normalize(_LightPosition - positionWS);
    #else
    float3 lightDir = _LightDirection;
    #endif
    return SE_ShadowClamp(TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDir)));
}

#endif
