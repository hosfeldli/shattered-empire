#ifndef SE_MATERIALS_INCLUDED
#define SE_MATERIALS_INCLUDED

// Master-material library (artaudit, 2026-12-23; docs/art/ART_BIBLE.md §5, Runtime/Rendering/MasterMaterials.cs).
// One lighting response per material class for every world asset drawn with SE/InstancedLit, whether it came from a
// bought pack's photo, a Blender model or code-built geometry: the roughness range, the brightness band the albedo is
// held in (structures stay below the units and the effects), the grime that climbs a wall from the ground and the dust
// that settles on its tops. Units (ARMOR 6, FABRIC 8 under the unit lift), foliage, skin and tread keep their own paths.
//
// _SE_Master[kind]:   x smoothness min, y smoothness max, z grime strength (lower band), w top-dust strength
// _SE_MasterB[kind]:  x albedo luminance floor, y albedo luminance ceiling (soft knee), z macro stain strength, w unused
// PLAIN (0) is left alone: it carries markers, rings, decals and emissive parts as well as props.
// _SE_MasterOn:       x 1 while the library is live (-perf-off master turns it off for before/after captures)
float4 _SE_Master[16];
float4 _SE_MasterB[16];
float4 _SE_MasterOn;

#define SE_SURFACE_WOOD 15u

bool SE_MasterApplies(uint kind)
{
    return _SE_MasterOn.x > .5 && kind != 0u && kind != 6u && kind != 8u && kind != 12u && kind != 13u && kind != 14u;
}

// Value noise in world space (two octaves): large soft stains that keep generated walls and pack textures from
// repeating the same flat value. ALU only.
half SE_MasterNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3 - 2 * f);
    float a = frac(sin(dot(i, float2(127.1, 311.7))) * 43758.55);
    float b = frac(sin(dot(i + float2(1, 0), float2(127.1, 311.7))) * 43758.55);
    float c = frac(sin(dot(i + float2(0, 1), float2(127.1, 311.7))) * 43758.55);
    float d = frac(sin(dot(i + float2(1, 1), float2(127.1, 311.7))) * 43758.55);
    return (half)lerp(lerp(a, b, u.x), lerp(c, d, u.x), u.y);
}

// Wood (surface 15, new with the library): grain along the board's longest local axis, rings and knots broken by
// noise, warm-neutral weathered timber. Called before the shared response.
void SE_MasterWood(float3 materialPos, half3 materialNormal, inout half3 albedo, inout half smoothness)
{
    float3 n = abs(materialNormal);
    // the grain runs along x on faces that look along z or y, along z on faces that look along x
    float along = n.x > max(n.y, n.z) ? materialPos.z : materialPos.x;
    float across = n.y >= max(n.x, n.z) ? materialPos.z : materialPos.y;
    float warp = SE_MasterNoise(float2(along * 40.0, across * 9.0)) * 2.2;
    half grain = (half)(.5 + .5 * sin(across * 520.0 + warp * 3.1));
    half streak = SE_MasterNoise(float2(along * 6.0, across * 180.0));
    albedo *= lerp(.80h, 1.06h, grain * .55h + streak * .45h);
    smoothness = lerp(.10h, .22h, streak);
}

// The shared response: smoothness into the class's range, the albedo held in its brightness band (a soft knee, hue
// kept), grime rising from the ground, dust on the tops and broad stains. materialPos is the model-space position in
// world units (InstancedLit: positionOS x instance scale), so the grime band is a fixed height whatever the model's
// scale: about 1.6 m (.065 units) at full strength, fading out by 3 m.
void SE_MasterMaterial(uint kind, float3 materialPos, float3 positionWS, half3 n, inout half3 albedo, inout half smoothness)
{
    if (!SE_MasterApplies(kind)) return;
    uint k = min(kind, 15u);
    float4 m = _SE_Master[k], b = _SE_MasterB[k];
    smoothness = clamp(smoothness, (half)m.x, (half)m.y);
    half lum = dot(albedo, half3(.299h, .587h, .114h));
    // soft ceiling: above 80% of the ceiling the value is compressed toward it; a floor lifts crushed blacks
    half ceil = (half)b.y, knee = ceil * .8h;
    half target = lum > knee ? knee + (ceil - knee) * (1.0h - exp(-(lum - knee) / max(ceil - knee, .01h))) : lum;
    target = max(target, (half)b.x);
    albedo *= target / max(lum, .002h);
    // broad stains (world space, about 6 m and 1.5 m), stronger on walls than on roofs
    half stain = SE_MasterNoise(positionWS.xz * 4.0 + positionWS.y * 3.0) * .65h + SE_MasterNoise(positionWS.xz * 17.0 - positionWS.y * 9.0) * .35h;
    albedo *= 1.0h - (half)b.z * (stain - .5h);
    // grime from the ground: darker and toward the soil colour, broken by the stain noise so it is never a ruled line
    half wall = 1.0h - saturate(n.y * 1.4h);
    half low = (half)(1.0 - smoothstep(.02, .12, materialPos.y + (stain - .5) * .04));
    half grime = low * (half)m.z * wall;   // walls only: yard pads, roads and roofs lie flat and take the dust instead
    albedo = lerp(albedo, albedo * half3(.62h, .56h, .48h), grime);
    smoothness *= 1.0h - grime * .5h;
    // dust on the tops: up-facing faces pale a little toward a dry dust colour
    half top = saturate(n.y * 2.0h - 1.2h) * (half)m.w * (.6h + .4h * stain);
    albedo = lerp(albedo, half3(.58h, .54h, .47h) * (.7h + .3h * lum / max(ceil, .05h)), top);
    smoothness *= 1.0h - top * .6h;
}

#endif
