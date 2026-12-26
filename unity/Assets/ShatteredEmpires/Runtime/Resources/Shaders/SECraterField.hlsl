// fb/craters (2026-12-26): shared noise for the crater field (CraterSplat.shader writes the mask, CraterGround.shader
// shades the ground from it). World-anchored, so neighbouring craters share one pattern and merge without seams.
#ifndef SE_CRATER_FIELD_INCLUDED
#define SE_CRATER_FIELD_INCLUDED

float CF_Hash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float2 CF_Hash2(float2 p)
{
    float h = CF_Hash(p);
    return float2(h, CF_Hash(p + h * 17.1 + 3.7));
}

float CF_Noise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3 - 2 * f);
    return lerp(lerp(CF_Hash(i), CF_Hash(i + float2(1, 0)), u.x), lerp(CF_Hash(i + float2(0, 1)), CF_Hash(i + float2(1, 1)), u.x), u.y);
}

float CF_Fbm(float2 p)
{
    return CF_Noise(p) * .55 + CF_Noise(p * 2.07 + 5.3) * .3 + CF_Noise(p * 4.3 + 1.7) * .15;
}

// Cells for broken slabs: x nearest distance, y second nearest, zw the nearest cell's id.
float4 CF_Voronoi(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float d1 = 8, d2 = 8;
    float2 id = i;
    for (int y = -1; y <= 1; y++)
    for (int x = -1; x <= 1; x++)
    {
        float2 g = float2(x, y);
        float2 r = g + CF_Hash2(i + g) * .9 + .05 - f;
        float d = dot(r, r);
        if (d < d1) { d2 = d1; d1 = d; id = i + g; }
        else if (d < d2) d2 = d;
    }
    return float4(sqrt(d1), sqrt(d2), id);
}

#endif
