#ifndef SE_WEATHER_SURFACE_INCLUDED
#define SE_WEATHER_SURFACE_INCLUDED
// Surface weather (weather pass, 2026-12-12): what rain and snow do to the ground and to lit materials.
// Included by SECommon.hlsl after SE_WeatherAt / SE_WeatherAt2 and SE_CloudNoise. ALU plus the two weather fetches
// the caller usually already has; no extra textures.
//   wet      darkens porous surfaces (soil a lot, rock and concrete less, metal hardly) and raises their gloss
//   puddles  pool in flat, low spots of wet ground (noise-shaped, fill as the ground stays wet), mirror the sky
//   ripples  rings on puddles while rain is falling there (procedural cells, two per pixel)
//   snow     lying snow cover (server snow cover, SE_WeatherAt2.b) on up-facing surfaces, with soft broken edges;
//            fresh falling snow (cold and precipitation) dusts surfaces a little even before cover builds

struct SESurfaceWeather
{
    half wet;      // 0..1 after snow
    half puddle;   // 0..1
    half snow;     // 0..1
    half gloss;    // extra smoothness to add for wet/puddled surfaces
};

// Rain ripples: expanding rings in a grid of cells, each with its own phase (two offset grids so rings overlap).
half SE_RainRipples(float2 xz, half rain)
{
    if (rain <= 0.02h) return 0;
    half r = 0;
    [unroll] for (int k = 0; k < 2; k++)
    {
        float2 p = xz * 3.1 + k * float2(0.37, 0.71);
        float2 c = floor(p);
        float h = frac(sin(dot(c, float2(12.9898, 78.233)) + k * 3.7) * 43758.5453);
        float2 centre = c + 0.25 + 0.5 * float2(h, frac(h * 7.13));
        float t = frac(_Time.y * 1.1 + h);
        float d = length(p - centre);
        float ring = saturate(1.0 - abs(d - t * 0.5) * 14.0) * (1.0 - t);
        r += (half)ring;
    }
    return saturate(r) * saturate(rain * 1.5h);
}

// porosity: 1 soil and grass, ~.5 rock and concrete, ~.15 metal. flatness: 1 on open level ground where puddles can
// form, 0 on surfaces that cannot hold water (walls, roofs, vehicles). baseWet: wetness the caller already knows
// (server wet ground, camera rain); the regional rain at this point is added here.
SESurfaceWeather SE_SurfaceWeather(inout half3 albedo, inout half3 n, float3 positionWS, half baseWet, half porosity, half flatness)
{
    SESurfaceWeather o;
    o.wet = 0; o.puddle = 0; o.snow = 0; o.gloss = 0;
    half4 w = SE_WeatherAt(positionWS.xz);
    half4 w2 = SE_WeatherAt2(positionWS.xz);
    half intensity = _SE_WxParams.z > 0.5 ? (half)_SE_WxParams.y : 1.0h;
    half rainHere = w.g;
    half cold = w2.g;
    half wet = saturate(max(baseWet, rainHere * 0.85h * (1.0h - cold)));

    // snow: lying cover, plus a light dusting while it is falling; only up-facing surfaces hold it
    half noise = (half)(SE_CloudNoise(positionWS.xz * 1.7) * 0.6 + SE_CloudNoise(positionWS.xz * 5.3 + 4.1) * 0.4);
    half cover = saturate(w2.b * 1.4h + cold * rainHere * 0.35h) * intensity;
    half facing = smoothstep(0.45h, 0.85h, n.y + (noise - 0.5h) * 0.35h);
    half snow = saturate(smoothstep(0.15h, 0.75h, cover + (noise - 0.5h) * 0.45h) * facing);
    o.snow = snow;
    wet *= 1.0h - snow;

    // wet darkening and gloss by porosity
    albedo *= 1.0h - wet * lerp(0.08h, 0.38h, porosity);
    o.gloss = wet * lerp(0.25h, 0.5h, porosity);

    // puddles: flat low spots of thoroughly wet ground
    half low = (half)(SE_CloudNoise(positionWS.xz * 0.55 + 11.3) * 0.7 + SE_CloudNoise(positionWS.xz * 1.9 - 3.7) * 0.3);
    half level = smoothstep(0.92h, 0.985h, n.y) * flatness;
    half puddle = smoothstep(0.68h - wet * 0.22h, 0.74h - wet * 0.22h, low) * smoothstep(0.45h, 0.85h, wet) * level * intensity;
    o.puddle = puddle;
    albedo = lerp(albedo, albedo * 0.45h, puddle);
    // puddles are level water: the normal flattens, rain rings disturb it
    half ripple = SE_RainRipples(positionWS.xz, rainHere * (1.0h - cold) * intensity);
    n = normalize(lerp(n, half3(0, 1, 0), puddle * 0.9h));
    n = normalize(n + half3(ripple * 0.35h, 0, ripple * 0.25h) * puddle);
    o.gloss = max(o.gloss, puddle * 0.9h);

    // snow over everything else: bright, cool, a little blue in the hollows
    half3 snowColour = lerp(half3(0.62h, 0.66h, 0.74h), half3(0.80h, 0.82h, 0.86h), noise);
    albedo = lerp(albedo, snowColour, snow);
    n = normalize(lerp(n, half3(0, 1, 0), snow * 0.5h));
    o.gloss *= 1.0h - snow;
    o.wet = wet;
    return o;
}

// The highlight of a wet or puddled surface: the sun glinting off water and the sky reflected at a glancing angle.
half3 SE_WetSheen(SESurfaceWeather sw, half3 n, float3 positionWS)
{
    if (sw.gloss <= 0.01h) return 0;
    half3 v = normalize(GetWorldSpaceViewDir(positionWS));
    Light sun = GetMainLight();
    half e = lerp(40.0h, 400.0h, saturate(sw.puddle));
    half spec = pow(saturate(dot(n, normalize(sun.direction + v))), e) * (e + 8.0h) * (1.0h / 25.13h);
    half fresnel = 0.02h + 0.98h * pow(1.0h - saturate(dot(n, v)), 5.0h);
    return sun.color * spec * sw.gloss * 0.06h + SE_Ambient(reflect(-v, n)) * fresnel * sw.gloss * 0.35h;
}
#endif
