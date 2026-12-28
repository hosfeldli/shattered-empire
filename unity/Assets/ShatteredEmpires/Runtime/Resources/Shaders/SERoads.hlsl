#ifndef SE_ROADS_INCLUDED
#define SE_ROADS_INCLUDED

// roads art 2026-12-13: country roads and bridge decks (SE/GroundOverlay), in the stylised-realism look of the base yards.
// CityRenderer.Streets flags the draped quads of a road outside town by adding bits to the surface kind (uv1.x):
//   128 road band: uv0.x runs across the band (0 at one edge, 1 at the other); a = |1 - 2 uv.x| is 0 on the centre line
//       and 1 at the band's edge;
//   256 verge band: the band is twice the carriageway's width (carriageway edge at a = .5) and holds the gravel shoulder,
//       the grass verge and, beside a paved road, the ditch; past them it frays into the terrain;
//   512 ruined: a stretch the server reports destroyed (road edge cond 0), cratered and broken up;
//   1024 disc: a junction patch, where uv0.x is a radial ramp (1 at the centre, 0 at the rim): a = 1 - uv.x, no ruts;
//   2048 deck: a bridge deck (timber planks on a dirt road's bridge; on a paved one asphalt with an expansion joint).
// The low four bits stay the SurfaceKind: 10 soil (dirt tracks), 11 rock (fb/infra: gravel roads), 5 asphalt (paved roads), 0 paint.
// Everything is procedural in world space (ALU plus the shared battle-damage and ground-state maps): rutted dirt with a
// grassy crown, puddles and loose stones; oxidised, cracked and patched asphalt with polished wheel paths, potholes and
// crumbling edges; grass verges; damp ditches; shell damage from the battle mask (churn breaks the surface into slabs
// and mud, scorch blackens it). Grass that grows through the road is the terrain itself, shown by clipping the overlay.

TEXTURE2D(_SE_DamageTex); SAMPLER(sampler_SE_DamageTex);
float _SE_DamageOn;

static const half3 SER_Gravel = half3(.50h, .48h, .43h);
static const half3 SER_Mud = half3(.27h, .235h, .19h);
static const half3 SER_Char = half3(.085h, .075h, .065h);
static const half3 SER_Ditch = half3(.33h, .32h, .27h);

float SER_Bump(float x) { return exp(-x * x); }
// how much of a ditch at depth d (0 rim, 1 far rim) stays wet earth rather than turf: most in the bottom
float bowl0(float d) { return sin(d * 3.14159) * .25; }

// Voronoi-ish cell distance (F1) and the cell's hash: broken slabs, stones, pothole centres.
float2 SER_Cells(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float best = 8.0, id = 0;
    for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            float2 g = float2(x, y);
            float h = SEY_Hash(i + g);
            float2 o = float2(h, SEY_Hash(i + g + 13.7));
            float d = length(g + o - f);
            if (d < best) { best = d; id = h; }
        }
    return float2(best, id);
}

// A dirt track's holes: the grassy crown between the ruts and, on a ruined stretch, the churned gaps (the terrain shows).
// The verge band beneath tests the same pattern, so a hole in the carriageway is a hole through both layers.
bool SER_DirtHole(float2 p, float c, half churn, bool ruined)
{
    float crown = 1.0 - smoothstep(.20, .34, c);
    float tuft = SEY_Noise(p * 38.0) * .6 + SEY_Noise(p * 11.0) * .4;
    if (crown > .05 && tuft > lerp(.80, .34, crown) - churn * .3) return true;
    return ruined && SEY_Noise(p * 9.0) < churn * .5;
}

// roads pass (2026-12-23): 1 restores the old dirt track look (PerfFlags roadfix, before shots)
float _SE_RoadsOld;

// How far a dirt track's edge wanders in or out (verge coordinate), along its length: the same at a point for both bands.
float SER_TrackWobble(float2 p) { return (SEY_Noise(p * 1.4 + 2.0) - .5) * .16 + (SEY_Noise(p * 4.3 + 7.0) - .5) * .05; }

// Weather a road pixel. albedo is the vertex colour (sRGB); height and gloss feed relief and spec. May clip.
half3 SE_Road(half3 albedo, float3 wp, uint surface, float2 uv, inout half height, inout half gloss)
{
    uint kind = surface & 15u;
    bool verge = (surface & 256u) != 0u;
    bool ruined = (surface & 512u) != 0u;
    bool disc = (surface & 1024u) != 0u;
    bool deck = (surface & 2048u) != 0u;
    bool paved = kind == 5u;
    bool oldLook = _SE_RoadsOld > .5;
    float2 p = wp.xz;
    float fw = max(max(fwidth(p.x), fwidth(p.y)), 1e-5);
    float near = saturate(.025 / fw);   // fine detail fades out at operational zoom and beyond
    float a = disc ? saturate(1.0 - uv.x) : abs(1.0 - 2.0 * uv.x);
    // a carriageway's coordinate (0 centre, 1 edge) wherever the pixel is: the verge band is twice as wide
    float c = verge ? a * 2.0 : a;

    // battle damage: the GPU-stamped mask (churn, scorch; heals in minutes) and the server's shelled ground (lasting)
    half2 dmg = 0;
    if (_SE_DamageOn > .5) dmg = (half2)SAMPLE_TEXTURE2D_LOD(_SE_DamageTex, sampler_SE_DamageTex, SE_MapUV(wp), 0).rg;
    half4 gs = (half4)SE_Ground(wp);
    float g = SEY_Fbm(p * .55 + 3.1);
    float g2 = SEY_Noise(p * 3.1 + 9.0);
    float fine = SEY_Noise(p * 160.0);
    half churn = saturate(dmg.r * 1.4h + gs.g * .7h + (ruined ? .85h : 0.0h));
    churn = (half)smoothstep(.12, .75, churn + (g2 - .5) * .25);
    half scorch = (half)smoothstep(.10, .60, dmg.g + (g - .5) * .2);
    half wet = saturate(max(gs.b, (half)_SE_Wetness));
    // the ragged line where the surface gives way: jittered by broad and fine noise, so no edge runs straight
    float jag = (SEY_Noise(p * 23.0) - .5) * .16 + (SEY_Noise(p * 71.0) - .5) * .06 * near;
    half3 col = albedo;

    if (deck)
    {
        if (!paved)
        {
            // timber decking: planks laid across, each its own tone, dark gaps; two lines of running boards for the wheels
            float t = uv.y * 7.0;
            float plank = floor(t), f = frac(t);
            float h = SEY_Hash(float2(plank, floor(p.x * 3.0) + floor(p.y * 3.0) * 7.0));
            col = half3(.44h, .35h, .25h) * (half)(.78 + .32 * h) * (half)(.9 + .2 * SEY_Noise(float2(t * 3.0, c * 40.0)));
            half gap = SEY_Line(min(f, 1.0 - f) / 7.0 * .07, .0012, fw);
            col *= 1.0h - gap * .55h;
            float run = abs(c - .5);
            half board = (half)(1.0 - smoothstep(.13, .16, run));
            col = lerp(col, half3(.47h, .40h, .30h) * (half)(.85 + .2 * SEY_Noise(float2(p.x * 9.0, p.y * 9.0))), board);
            col = lerp(col, col * .75h, (half)smoothstep(.75, .95, c));   // weathered, darker toward the kerb beams
            height -= gap * .8h;
            gloss = .04h;
        }
        else
        {
            col *= (half)lerp(.88, 1.10, SEY_Fbm(p * 2.2 + 4.0));
            float wheel = SER_Bump((c - .52) / .16);
            col *= 1.0h - (half)wheel * .10h;
            gloss = .08h;
        }
        if (ruined)
        {
            // a damaged span: planks shot through (the stringers and the river show), asphalt holed and cracked to the slab
            if (!paved && SEY_Hash(float2(floor(uv.y * 7.0), floor(p.x * 3.0) + floor(p.y * 3.0) * 7.0) + 3.3) < .22 && SEY_Noise(p * 40.0) > .35) clip(-1);
            half holed = (half)smoothstep(.62, .72, SEY_Fbm(p * 9.0 + 5.0));
            col = lerp(col, paved ? half3(.30h, .29h, .27h) : SER_Char * 1.6h, holed * .8h);
            height -= holed;
        }
        col = lerp(col, SER_Char * (half)(1.0 + g2), scorch * .65h);
        return col;
    }

    if (verge)
    {
        // the strip beside the carriageway: gravel shoulder, grass verge, and beside a paved road a damp ditch
        float v = a + jag * .5;
        if (paved)
        {
            if (v > .93) clip(-1);
            // grass: the verge is the terrain's own turf, shown through, with gravel spilled onto it from the shoulder
            float spill = SEY_Noise(p * 40.0) * .6 + SEY_Noise(p * 9.0) * .4;
            bool grass = v > .60 && v < .76 && spill < lerp(.75, .35, saturate((v - .60) / .14));
            if (grass) clip(-1);
            half3 gravel = SER_Gravel * (half)(.86 + .22 * SEY_Noise(p * 13.0) + .26 * (fine - .5) * near);
            gravel = lerp(gravel, half3(.40h, .36h, .30h), (half)smoothstep(.45, .70, v) * .45h);   // dirtier further out
            col = gravel;
            height = (half)(.9 + .25 * fine * near);
            if (v >= .76)
            {
                // the ditch: damp dark soil and rank weeds, standing water in the low runs after rain
                float d = saturate((v - .76) / .17);
                // weeds and turf grow over much of it: the terrain shows through in clumps
                if (SEY_Noise(p * 26.0) * .6 + SEY_Noise(p * 5.0) * .4 > .42 + bowl0(d) * 1.4) clip(-1);
                float bowl = sin(d * 3.14159);
                half3 ditch = SER_Ditch * (half)(.85 + .3 * SEY_Noise(p * 17.0)) * (half)(1.0 - bowl * .15);
                half weed = (half)smoothstep(.55, .75, SEY_Noise(p * 52.0) * .6 + SEY_Noise(p * 7.0) * .4);
                ditch = lerp(ditch, half3(.29h, .29h, .23h), weed * .5h);
                half pool = (half)(smoothstep(.62, .70, SEY_Fbm(p * 1.3 + 8.0)) * bowl) * saturate(.35h + wet);
                ditch = lerp(ditch, half3(.12h, .13h, .12h), pool * .8h);
                gloss = max(gloss, pool * .7h);
                col = ditch;
                height = (half)(1.0 - bowl * .6);
                if (d > .85 && SEY_Noise(p * 30.0) > .5) clip(-1);
            }
        }
        else if (!oldLook)
        {
            // roads pass (2026-12-23): a dirt track's edge is trampled turf, not a pale band: the track's width wanders
            // (SER_TrackWobble), the trodden margin is darker earth with grass through it, and the fray into the turf is a
            // broad dither at range (fine noise only where it resolves), so the edge is soft at every zoom
            float wob = SER_TrackWobble(p);
            float edge = .60 + wob;
            if (v > edge + .10) clip(-1);
            if (c < 1.0 && SER_DirtHole(p, c, churn, ruined)) clip(-1);
            float thin = saturate((v - (edge - .16)) / .26);
            float fray = lerp(SEY_Noise(p * 6.5) * .6 + SEY_Noise(p * 2.3) * .4, SEY_Noise(p * 30.0) * .6 + SEY_Noise(p * 7.0) * .4, near);
            if (fray < thin * .95) clip(-1);
            col = lerp(albedo * .86h, half3(.31h, .31h, .23h), .45h + (half)thin * .25h) * (half)(.88 + .22 * fine * near + .14 * g2);
            height = (half)(.85 + .2 * fine * near);
        }
        else
        {
            // a dirt track's edge: trampled dust and gravel, thinning into the grass
            if (v > .70) clip(-1);
            if (c < 1.0 && SER_DirtHole(p, c, churn, ruined)) clip(-1);
            float thin = saturate((v - .50) / .20);
            if (SEY_Noise(p * 34.0) * .7 + SEY_Noise(p * 8.0) * .3 < thin * .9) clip(-1);
            col = lerp(albedo * 1.08h, SER_Gravel * .92h, .35h) * (half)(.85 + .3 * fine * near + .1 * g2);
            height = (half)(.9 + .2 * fine * near);
        }
        // shell damage tears the verge into mud and scorch like the carriageway
        col = lerp(col, SER_Mud * (half)(.8 + .5 * g2), churn * .7h);
        col = lerp(col, SER_Char, scorch * .5h);
        return col;
    }

    if (kind == 0u)
    {
        // painted centre dashes: worn, chipped through to the asphalt, gone where the road is churned
        half chip = (half)smoothstep(.40, .30, SEY_Fbm(p * 13.0 + 2.0)) * (half)(.4 + .6 * near);
        if (chip > .5h || churn > .4h) clip(-1);
        col = lerp(col, half3(.36h, .36h, .35h), .45h + (half)g2 * .2h);
        return col;
    }

    // ---- the carriageway
    float e = c + jag;
    if (paved)
    {
        // oxidised asphalt: broad mottling, sun-bleached and darker resealed lengths
        col *= (half)lerp(.84, 1.12, SEY_Fbm(p * 1.6 + 6.0));
        col = lerp(col, half3(.42h, .415h, .40h), (half)smoothstep(.55, .80, g) * .35h);
        col = lerp(col, col * .72h, (half)smoothstep(.62, .78, SEY_Fbm(p * .9 + 21.0)) * .55h);
        // polished wheel paths (darker, a little glossy) and an oil line down each lane
        float wheel = disc ? 0.0 : SER_Bump((c - .30) / .11) + SER_Bump((c - .72) / .11);
        col *= 1.0h - (half)wheel * .10h;
        gloss = max(gloss, (half)wheel * .10h);
        // cracking: long cracks along the edges and the wheel paths, alligator cracking where the paths are worn
        half crack = SEY_Crack(p, 5.3, .0010, fw) * (half)smoothstep(.40, .62, g2);
        half alligator = (half)(SER_Cells(p * 55.0).x < .09) * (half)smoothstep(.55, .75, SEY_Noise(p * 4.0)) * (half)(wheel * .8 + smoothstep(.65, .95, c));
        crack = max(crack, alligator * (half)near) * (half)near;
        col = lerp(col, SEY_Oil, crack * .5h);
        height -= crack * .6h;
        // patches: darker rectangles of fresh tar laid across the lane
        float2 pq = p / .29 + .37;
        float2 pc = floor(pq), pf = frac(pq);
        float2 lo = float2(SEY_Hash(pc + 1.7), SEY_Hash(pc + 2.9)) * .5, hi = lo + .18 + float2(SEY_Hash(pc + 3.1), SEY_Hash(pc + 4.3)) * .3;
        half patch = (half)(step(SEY_Hash(pc + 8.8), .16) * step(lo.x, pf.x) * step(pf.x, hi.x) * step(lo.y, pf.y) * step(pf.y, hi.y));
        col = lerp(col, half3(.19h, .19h, .19h) * (half)(.9 + .2 * fine), patch * .75h);
        // potholes in the wheel paths: dark bowls, wet after rain, more of them on a shelled road
        float2 ph = SER_Cells(p * 21.0);
        half pothole = (half)(1.0 - smoothstep(.14, .19, ph.x + (fine - .5) * .05)) * (half)step(ph.y, .10 + churn * .5) * (half)saturate(wheel + .25);
        col = lerp(col, lerp(SER_Mud * .8h, half3(.10h, .10h, .10h), wet * .8h), pothole);
        gloss = max(gloss, pothole * wet * .8h);
        height -= pothole * 1.2h;
        // the edge crumbles into the gravel shoulder beneath (the verge band shows through)
        if (!disc && e > .93) clip(-1);
        half crumble = (half)smoothstep(.80, .93, e);
        col = lerp(col, lerp(col, SER_Gravel * .85h, .6h), crumble);
        // dust blown in along the edges
        col = lerp(col, half3(.47h, .44h, .38h), (half)smoothstep(.62, .95, c) * (half)smoothstep(.40, .70, SEY_Noise(p * 6.0)) * .35h);
        // shelling: the surface breaks into slabs with mud between, craters gouged through
        if (churn > .01h)
        {
            float2 slab = SER_Cells(p * 34.0);
            half broken = (half)smoothstep(.55, .25, slab.x + (1.0 - churn) * .9);
            half3 mud = SER_Mud * (half)(.75 + .5 * SEY_Noise(p * 25.0));
            col = lerp(col, col * (half)(.75 + .35 * slab.y), churn * .5h);
            col = lerp(col, mud, broken);
            height -= broken * 1.0h;
            gloss = lerp(gloss, wet * .5h, broken);
            if (ruined && SEY_Noise(p * 11.0) * .7 + slab.y * .3 < churn * .45) clip(-1);
        }
    }
    else if (kind == 11u)
    {
        // fb/infra: a gravel road (the Infrastructure tool's middle quality, surface kind Rock): a graded, cambered bed of
        // crushed stone, no ruts and no grassy crown, a clean edge settling into the verge
        float2 st = SER_Cells(p * 110.0);
        half stone = (half)(1.0 - smoothstep(.10, .24, st.x)) * (half)near;
        col *= (half)(.90 + .16 * SEY_Noise(p * 9.0) + .20 * (fine - .5) * near);
        col = lerp(col, SER_Gravel * (half)(.85 + .4 * st.y), stone * .6h);
        height = (half)(1.0 - c * c * .4) + stone * .3h;
        float wob = SER_TrackWobble(p) * .4;
        if (!disc && e > .93 + wob) clip(-1);
        col = lerp(col, col * half3(.84h, .84h, .78h), (half)smoothstep(.70, .93 + wob, e) * .5h);
        col = lerp(col, SER_Mud * (half)(.75 + .5 * SEY_Noise(p * 25.0)), churn * .7h);
        height -= churn * (half)SEY_Noise(p * 20.0) * .8h;
        if (ruined && SER_DirtHole(p, 1.0, churn, true)) clip(-1);
    }
    else
    {
        // dirt or gravel track: two ruts worn by wheels, a raised crown between them with grass through it
        col *= (half)(.86 + .22 * SEY_Noise(p * 9.0) + .22 * (fine - .5) * near);
        float rut = disc ? 0.0 : SER_Bump((c - .52) / .13);
        float crown = disc ? 0.0 : 1.0 - smoothstep(.20, .34, c);
        half3 rutCol = albedo * half3(.74h, .72h, .70h) * (half)(.9 + .2 * SEY_Noise(float2(p.x * 40.0, p.y * 40.0)));
        col = lerp(col, rutCol, (half)rut * .85h);
        height = (half)(1.0 - rut * .9 + crown * .2);
        // the crown's grass is the terrain showing through, in tufts that thin out toward the ruts
        if (!disc && SER_DirtHole(p, c, churn, false)) clip(-1);
        // loose stones and gravel on the crown and the edges
        float2 st = SER_Cells(p * 90.0);
        half stone = (half)(1.0 - smoothstep(.12, .20, st.x)) * (half)step(st.y, .25) * (half)near * (half)(1.0 - rut);
        col = lerp(col, SER_Gravel * (half)(.8 + .5 * st.y), stone * .8h);
        height += stone * .5h;
        // puddles lying in the ruts (always a few; many after rain)
        half puddle = (half)(smoothstep(.60, .68, SEY_Fbm(p * 2.1 + 17.0) + wet * .15) * rut);
        col = lerp(col, lerp(SER_Mud, half3(.16h, .17h, .17h), .6h), puddle * .85h);
        gloss = max(gloss, puddle * .75h);
        height = lerp(height, .2h, puddle);
        if (!oldLook)
        {
            // roads pass (2026-12-23): worn earth, not tape: broad damp and dusty lengths, the ruts darker and wetter, grass
            // creeping in from the margins; the edge wanders with the verge's (same SER_TrackWobble), so the width varies
            col *= (half)lerp(.80, 1.10, SEY_Fbm(p * .7 + 11.0));
            col = lerp(col, col * half3(.80h, .82h, .74h), (half)rut * .45h);
            float wob = SER_TrackWobble(p);
            if (!disc && e > .86 + wob * 2.0) clip(-1);
            col = lerp(col, half3(.33h, .33h, .25h), (half)smoothstep(.55, .86 + wob * 2.0, e) * .55h);
        }
        else
        {
        // the edge: ragged, into the trampled verge beneath
        if (!disc && e > .90) clip(-1);
        col = lerp(col, col * 1.08h, (half)smoothstep(.70, .90, e) * .5h);
        }
        // shelling churns the track to mud; a ruined stretch is mostly gone
        col = lerp(col, SER_Mud * (half)(.75 + .5 * SEY_Noise(p * 25.0)), churn * .75h);
        height -= churn * (half)SEY_Noise(p * 20.0) * .8h;
        if (ruined && SER_DirtHole(p, 1.0, churn, true)) clip(-1);
    }
    col = lerp(col, SER_Char * (half)(.9 + .4 * g2), scorch * .6h);
    col = lerp(col, col * .78h, wet * .5h);   // rain darkens the road
    gloss = max(gloss, wet * (paved ? .25h : .15h));
    return col;
}

#endif
