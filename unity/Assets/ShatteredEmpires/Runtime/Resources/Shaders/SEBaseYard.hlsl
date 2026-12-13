#ifndef SE_BASE_YARD_INCLUDED
#define SE_BASE_YARD_INCLUDED

// base-art 2026-12-13: weathered military-yard ground for held player bases (SE/GroundOverlay).
// CityRenderer flags the draped quads of a held base by adding bits to their surface kind (uv1.x):
//   16 yard (weather it), 32 lane (uv0.x runs across a road band, 0 at one edge, 1 at the other),
//   64 edge (uv0.x is a radial ramp across the foundation rim: 1 inside, 0 outside).
// The low four bits stay the SurfaceKind (0 plain paint, 1 concrete, 5 asphalt, 10 soil).
// Everything is procedural in world space (ALU only, no textures): poured slabs with sealed expansion joints and
// per-slab tone, hairline cracks, patched asphalt, oil stains and drips, tyre smears, broad grime, chipped and faded
// paint, kerbed roads with polished wheel paths, and a foundation rim that breaks up into gravel and dirt.

float SEY_Hash(float2 p)
{
    float3 p3 = frac(float3(p.xyx) * .1031);
    p3 += dot(p3, p3.yzx + 33.33);
    return frac((p3.x + p3.y) * p3.z);
}

float SEY_Noise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3.0 - 2.0 * f);
    return lerp(lerp(SEY_Hash(i), SEY_Hash(i + float2(1, 0)), u.x),
                lerp(SEY_Hash(i + float2(0, 1)), SEY_Hash(i + 1.0), u.x), u.y);
}

float SEY_Fbm(float2 p) { return SEY_Noise(p) * .5 + SEY_Noise(p * 2.03 + 17.1) * .3 + SEY_Noise(p * 4.11 + 5.3) * .2; }

// An antialiased line of half-width w (world units) at distance d; fades to its average coverage when sub-pixel.
half SEY_Line(float d, float w, float fw)
{
    float k = 1.0 - smoothstep(w - fw * .5, w + fw * .5, d);
    return (half)(k * saturate(2.0 * w / fw + .15));
}

// A meandering hairline along the iso-line noise == .5 (width w in world units).
half SEY_Crack(float2 p, float scale, float w, float fw)
{
    float c = SEY_Noise(p * scale);
    float g = scale * 1.3;                           // typical world gradient of the value noise near its .5 level
    return SEY_Line(abs(c - .5) / g, w, fw);
}

// Dark rubber smears along one heading: a pair of tyre tracks stretched along dir.
half SEY_Tyres(float2 p, float2 dir, float fw)
{
    float2 r = float2(dot(p, dir), dot(p, float2(-dir.y, dir.x)));
    float a = SEY_Noise(float2(r.x * 1.6, r.y * 34.0));
    float b = SEY_Noise(float2(r.x * .9 + 7.0, r.y * 11.0));
    return (half)(smoothstep(.60, .78, a) * smoothstep(.35, .70, b) * saturate(.02 / fw));
}

static const half3 SEY_Dirt = half3(.37h, .335h, .28h);
static const half3 SEY_Tar = half3(.20h, .20h, .195h);
static const half3 SEY_Oil = half3(.115h, .11h, .105h);
static const half3 SEY_Bare = half3(.46h, .455h, .43h);   // the concrete under chipped paint

// Weather a yard pixel. albedo is the vertex colour (sRGB, before decoding); height and gloss feed relief and spec.
half3 SE_BaseYard(half3 albedo, float3 wp, uint surface, float2 uv, inout half height, inout half gloss)
{
    uint kind = surface & 15u;
    bool lane = (surface & 32u) != 0u;
    bool edge = (surface & 64u) != 0u;
    float2 p = wp.xz;
    float fw = max(max(fwidth(p.x), fwidth(p.y)), 1e-5);
    float near = saturate(.03 / fw);   // fine detail fades out at strategic zoom

    // broad grime and wash-out, shared by every yard surface so pads, roads and slab read as one weathered ground
    float g = SEY_Fbm(p * .45 + 3.7);
    float g2 = SEY_Noise(p * 2.3 + 11.0);
    half3 c = albedo;

    if (edge)
    {
        // the foundation rim breaks up into gravel, dirt and broken slab instead of ending in a hard circle
        float t = uv.x;
        float cover = t + (SEY_Fbm(p * 1.5 + 2.0) - .5) * .70 + (SEY_Noise(p * 9.0) - .5) * .16;
        clip(cover - .28);
        float chunk = SEY_Hash(floor(p / .055));
        half slab = (half)max(smoothstep(.56, .64, cover), step(.75, chunk) * step(.40, cover));
        half3 gravel = half3(.50h, .47h, .41h) * (half)(.86 + .18 * SEY_Noise(p * 11.0) + .22 * (SEY_Noise(p * 140.0) - .5) * near);
        gravel = lerp(gravel, half3(.42h, .39h, .33h), (half)smoothstep(.40, .30, cover) * .5h);   // trodden dirt at the break
        c = lerp(gravel, c, slab);
        height = lerp(height * .7h, height, slab);
        if (slab < .5h) { gloss = .05h; }
        kind = slab > .5h ? 1u : 10u;
    }

    if (kind == 1u)
    {
        // poured slabs (a 5 x 5 m panel grid) with sealed expansion joints, every slab its own tone and stains
        const float S = .26;
        float2 q = p / S;
        float2 cell = floor(q), f = frac(q);
        float h = SEY_Hash(cell), h2 = SEY_Hash(cell + 31.7), h3 = SEY_Hash(cell + 77.1);
        float edgeD = min(min(f.x, 1 - f.x), min(f.y, 1 - f.y)) * S;
        c *= (half)(.93 + h * .11);
        c *= lerp(half3(1, 1, 1), half3(1.04h, 1.0h, .93h), (half)h2 * .5h);          // some slabs yellowed, some cool
        c *= (half)lerp(.92, 1.0, smoothstep(0.0, .03, edgeD));                       // dirt along the joints
        // patched slabs: dark tar repairs, a few whole panels and some odd rectangles across the grid
        float2 pq = p / .43 + .27;
        float2 pc = floor(pq), pf = frac(pq);
        float ph = SEY_Hash(pc + 5.5);
        float2 lo = float2(SEY_Hash(pc + 1.1), SEY_Hash(pc + 2.2)) * .45, hi = lo + .25 + float2(SEY_Hash(pc + 3.3), SEY_Hash(pc + 4.4)) * .30;
        half patch = (half)(step(ph, .07) * step(lo.x, pf.x) * step(pf.x, hi.x) * step(lo.y, pf.y) * step(pf.y, hi.y));
        patch = max(patch, (half)(step(.985, h) * step(.012, edgeD)));
        half3 tar = SEY_Tar * (half)(.85 + .3 * SEY_Noise(p * 23.0));
        c = lerp(c, lerp(c, tar, .55h) * (half)(.9 + .2 * SEY_Noise(p * 23.0)), patch * .55h);
        // hairline cracks in some slabs, and spalled corners
        half crack = SEY_Crack(p + h * 9.0, 6.3, .0010, fw) * (half)step(h3, .35) * (half)near;
        
        c *= 1.0h - crack * .28h * (1.0h - patch);
        // sealed joints
        half joint = SEY_Line(edgeD, .0016, fw);
        c = lerp(c, c * half3(.74h, .73h, .71h), joint * (1.0h - patch * .6h));
        height -= joint * .8h + crack * .5h;
        // oil: broad stains where vehicles stand and a scatter of drips
        float o = SEY_Fbm(p * 2.6 + 41.0);
        half stain = (half)(smoothstep(.70, .82, o) * smoothstep(.40, .60, SEY_Noise(p * .7 + 3.0)));
        half drip = (half)(smoothstep(.80, .86, SEY_Noise(p * 15.0 + 9.0)) * smoothstep(.45, .7, o) * near);
        c = lerp(c, lerp(c, SEY_Oil, .6h) * (half)(.9 + .3 * g2), stain * .55h + drip * .30h);
        gloss = max(gloss, stain * .35h);
        // tyre smears in three traffic headings, each in its own regions
        half3 w3 = half3(SEY_Noise(p * .5 + 1.0), SEY_Noise(p * .5 + 8.0), SEY_Noise(p * .5 + 15.0));
        w3 = saturate((w3 - .45h) * 4.0h);
        half tyre = SEY_Tyres(p, float2(1, 0), fw) * w3.x + SEY_Tyres(p, float2(.5, .866), fw) * w3.y + SEY_Tyres(p, float2(-.5, .866), fw) * w3.z;
        if (lane)
        {
            // a kerbed road: raised kerb stones with a dark gutter, wheel paths polished dark, oil down the middle
            float x = uv.x;
            float k = min(x, 1 - x);
            half kerb = (half)smoothstep(.075, .065, k);
            half gutter = (half)(smoothstep(.06, .075, k) * smoothstep(.10, .085, k));
            float wheel = exp(-pow((x - .27) / .07, 2)) + exp(-pow((x - .73) / .07, 2));
            c *= 1.0h - (half)wheel * .18h;
            c = lerp(c, c * .45h, (half)exp(-pow((x - .5) / .06, 2)) * (half)smoothstep(.4, .7, SEY_Noise(p * 6.0)) * .6h);
            c = lerp(c, half3(.56h, .55h, .52h) * (half)(.9 + h * .15), kerb);
            c *= 1.0h - gutter * .45h;
            height += kerb * .6h - gutter * .4h;
            tyre *= 1.0h - kerb;
        }
        c *= 1.0h - min(tyre, 1.0h) * .16h;
    }
    else if (kind == 5u)
    {
        // asphalt: oxidised grey mottling, tar-sealed cracks, darker fresh patches, polished wheel paths
        c *= (half)lerp(.86, 1.14, SEY_Fbm(p * 1.8 + 6.0));
        c = lerp(c, half3(.40h, .395h, .38h), (half)smoothstep(.55, .80, g) * .35h);
        half crack = SEY_Crack(p, 4.7, .0011, fw) * (half)smoothstep(.45, .65, g2) * (half)near;
        
        c = lerp(c, SEY_Oil, crack * .45h);
        float2 pq = p / .37 + .61;
        float2 pc = floor(pq), pf = frac(pq);
        float2 lo = float2(SEY_Hash(pc + 1.7), SEY_Hash(pc + 2.9)) * .5, hi = lo + .2 + float2(SEY_Hash(pc + 3.1), SEY_Hash(pc + 4.3)) * .3;
        half patch = (half)(step(SEY_Hash(pc + 8.8), .12) * step(lo.x, pf.x) * step(pf.x, hi.x) * step(lo.y, pf.y) * step(pf.y, hi.y));
        c = lerp(c, c * .78h, patch * .8h);
        if (lane)
        {
            float x = uv.x;
            float wheel = exp(-pow((x - .25) / .08, 2)) + exp(-pow((x - .75) / .08, 2));
            c *= 1.0h - (half)wheel * .12h;
            c = lerp(c, SEY_Oil, (half)exp(-pow((x - .5) / .05, 2)) * (half)smoothstep(.45, .75, SEY_Noise(p * 5.0)) * .45h);
            // edges crumble into the verge
            half crumble = (half)smoothstep(.05, .0, min(x, 1 - x) + (SEY_Noise(p * 30.0) - .5) * .04);
            c = lerp(c, half3(.42h, .40h, .36h), crumble * .7h);
        }
        gloss = max(gloss, (half)smoothstep(.7, .9, g2) * .12h);
        height -= crack * .6h;
    }
    else if (kind == 0u)
    {
        // stencilled paint: faded toward the concrete, chipped through, scuffed where wheels cross
        c = lerp(c, SEY_Bare, .30h);
        half chip = (half)smoothstep(.36, .30, SEY_Fbm(p * 11.0 + 2.0)) * (half)(.4 + .6 * near);
        half scuff = (half)smoothstep(.55, .75, SEY_Noise(float2(p.x * 3.0, p.y * 40.0))) * .5h;
        c = lerp(c, SEY_Bare * (half)(.85 + .2 * g2), saturate(chip + scuff * (half)near));
    }
    else if (kind == 10u)
    {
        c *= (half)(.80 + .40 * SEY_Noise(p * 31.0));
    }

    // grime: broad darker, browner washes and paler sun-bleached areas over everything
    c *= (half)lerp(.82, 1.05, g);
    c = lerp(c, SEY_Dirt * (half)(.9 + .2 * g2), (half)smoothstep(.42, .18, g) * .38h);
    return c;
}

#endif
