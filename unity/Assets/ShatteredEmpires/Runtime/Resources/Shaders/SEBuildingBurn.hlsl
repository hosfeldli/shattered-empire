// fb/buildingfire (2026-12-29): the burning buildings near the view (EffectsRenderer.BurnSurface.cs), for InstancedLit.
// Per building: where its fire started (the window it broke out of, Unity world), how far the char has spread from there by now
// (charReach, grows over the fire's life and stays when it is out), how hot it is now, how far through the rooms the fire
// has got (glowReach: the windows inside it glow), its ground and roof heights (the upper floors burn brightest) and the holes
// the fire has burned through its roof (a ragged dark hole with a glowing rim under the roof flames, the tiles round it lit).
#ifndef SE_BUILDING_BURN_INCLUDED
#define SE_BUILDING_BURN_INCLUDED

float4 _SE_BldBurnA[16];   // xyz the fire's origin, w charReach
float4 _SE_BldBurnB[16];   // x heat 0..1, y glowReach, z ground y, w roof y
float4 _SE_BldBurnC[16];   // the main hole through the roof: xyz its middle on the roof, w its radius (0: none)
float4 _SE_BldBurnD[16];   // a second hole (the whole roof burning), as C
float4 _SE_BldBurnE[16];   // the building's footprint: xyz its middle on the ground, w its radius (all of it is this record's)
float _SE_BldBurnCount;
float _SE_BldInteriorOff;   // 1 with -perf-off bldinterior: no ash patches or glowing cracks in the char

struct SEBldBurn
{
    half charField;   // > 0 inside the char front (1 - d / reach, so it is ragged once noise is added); -1 when none
    half glow;        // heat inside the rooms the fire has reached
    half upper;       // 0 at the ground, 1 at the roof
    half heat;        // the building's fire now
    half near;        // 1 when this point is on a recorded burning building at all
    half breach;      // the distance (across) to the nearest roof hole over its radius; 9 when none
    half fade;        // 1 well inside a building's burn, falling to 0 at its edge (the char thins out there, no hard arc)
};

// the distance across to one hole over its radius, if this point is at its height on the roof
float SE_BldHole(float3 positionWS, float4 c)
{
    if (c.w <= 0) return 9;
    float3 e = positionWS - c.xyz;
    if (abs(e.y) > c.w * .9 + .05) return 9;
    return length(e.xz) / c.w;
}

SEBldBurn SE_BldBurn(float3 positionWS)
{
    SEBldBurn o;
    o.charField = -1; o.glow = 0; o.upper = 0; o.heat = 0; o.near = 0; o.breach = 9; o.fade = 0;
    int count = (int)_SE_BldBurnCount;
    [loop] for (int k = 0; k < count; k++)
    {
        float4 a = _SE_BldBurnA[k], b = _SE_BldBurnB[k];
        float3 d3 = positionWS - a.xyz;
        float dh = length(d3.xz);
        float lim = max(a.w, b.y) + .08;
        if (positionWS.y > b.w + .06 || positionWS.y < b.z - .02) continue;
        // (rework10) anywhere on the building is the record's, so the fire light map's char never paints the rest of it
        float4 e = _SE_BldBurnE[k];
        float2 de = positionWS.xz - e.xz;
        if (dot(de, de) < e.w * e.w) o.near = 1;
        if (dh > lim) continue;
        o.fade = max(o.fade, (half)saturate((lim - dh) / max(lim * .45, .06)));
        // the char climbs: a point above the origin is reached sooner than one beside or below it
        float d = length(float2(dh, d3.y * (d3.y > 0 ? .55 : 1.6)));
        half cf = (half)(1 - d / max(a.w, 1e-3));
        if (cf > o.charField) o.charField = cf;
        half up = (half)saturate((positionWS.y - b.z) / max(b.w - b.z, .02));
        half g = (half)(b.x * saturate((b.y - d) / max(b.y * .25, .015) + .3));
        if (g > o.glow) { o.glow = g; o.upper = up; }
        o.heat = max(o.heat, (half)b.x);
        o.near = 1;
        o.breach = (half)min((float)o.breach, min(SE_BldHole(positionWS, _SE_BldBurnC[k]), SE_BldHole(positionWS, _SE_BldBurnD[k])));
    }
    return o;
}

#endif
