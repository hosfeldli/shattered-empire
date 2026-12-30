// The Mire's heap and its body carpet (mirevol lane, 2026-12-20; the user: "the mire needs to be volumetric when dense,
// growing vertically in dense spots with more creatures clambering over each other", and "it looks too liquidy").
// Shared by SE/MireSlick (the heap surface) and SE/MireWorm (the Worm's hide). The heap height has a C# twin in
// MireHeap.cs (the creatures stand on the same surface): keep the two in step.
//
// Heap: each hex's height comes from its creatures, rising smoothly with density (a thin hex stays at the ground, one
// layer ~4 m, three layers ~7 m) plus the server's pile height (layers over the first and the structure it climbs);
// the hexes are blended over the triangular dual lattice, then broken into mounds and towers by a slow lump noise that
// is strongest where the mass is tallest, so dense ground reads as heaps of bodies, not a level pool.
// Carpet: the surface is drawn as bodies, two layers of crawling, twitching, elongated chitin shells with legs and ember
// eyes over dark matte crevices, at about a creature's size (1.3-1.7 m); detail fades to its average under ~2 px a body.
#ifndef SE_MIRE_HEAP_INCLUDED
#define SE_MIRE_HEAP_INCLUDED

TEXTURE2D(_MirePrev);
TEXTURE2D(_MireNext);
float _MireBlend;
float4 _MireGrid, _MireParams;   // (W, H, period, wrap); (fuse, cap x layers, time, cap)
// fb/tidemass (2026-12-29): 1 = the slick is a film of corrupted ground under the crowd of creatures (MireCrowd), a few
// centimetres high, no heap, no banks, fusing from a third of the fuse; 0 = the heap of tar as before (-perf-off tidecrowd).
// MireHeap.cs Surface(film) is the CPU twin.
float _SE_MireFilm;

static const float MIRE_M = 1.0 / 25.0;        // world units a metre (WorldScale.MetresPerUnit)
static const float MIRE_HEAP_MAX = 7.5;        // metres a hex's heap tends to (MireHeap.cs HeapMax)

float MireHash(float2 p) { p = frac(p * float2(123.34, 456.21)); p += dot(p, p + 45.32); return frac(p.x * p.y); }
float MireNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3 - 2 * f);
    return lerp(lerp(MireHash(i), MireHash(i + float2(1, 0)), u.x), lerp(MireHash(i + float2(0, 1)), MireHash(i + float2(1, 1)), u.x), u.y);
}
float MireFbm(float2 p) { return MireNoise(p) * .55 + MireNoise(p * 2.13 + 7.1) * .3 + MireNoise(p * 4.37 + 3.3) * .15; }
// value noise with its analytic gradient: (value, d/dp.x, d/dp.y) (mirepolish: the body clumps' normals, no extra taps)
float3 MireNoiseD(float2 p)
{
    float2 i = floor(p), f = frac(p);
    float2 u = f * f * (3 - 2 * f), du = 6 * f * (1 - f);
    float a = MireHash(i), b = MireHash(i + float2(1, 0)), c = MireHash(i + float2(0, 1)), d = MireHash(i + float2(1, 1));
    float k1 = b - a, k2 = c - a, k3 = a - b - c + d;
    return float3(a + k1 * u.x + k2 * u.y + k3 * u.x * u.y, du * float2(k1 + k3 * u.y, k2 + k3 * u.x));
}

/// metres of heap a hex of `mass` creatures with `pile` metres of server pile stands (MireHeap.cs HexHeap)
float MireHexHeap(float mass, float pile)
{
    float fuse = _MireParams.x, cap = max(1, _MireParams.w);
    float k = saturate((mass - fuse * .6) / (fuse * 1.4));
    return k * MIRE_HEAP_MAX * (1 - exp(-mass / cap * .85)) + pile;
}

// creatures, heap (m) and burning (0/1) of one hex (offset q, r), blended between the two targets
float3 MireHex(int q, int r)
{
    int w = (int)_MireGrid.x, h = (int)_MireGrid.y;
    if (r < 0 || r >= h) return 0;
    if (_MireGrid.w > .5) q = ((q % w) + w) % w;
    else if (q < 0 || q >= w) return 0;
    float4 a = LOAD_TEXTURE2D_LOD(_MirePrev, int2(q, r), 0);
    float4 b = LOAD_TEXTURE2D_LOD(_MireNext, int2(q, r), 0);
    float k = _MireParams.y;
    float ma = a.r * a.r * k, mb = b.r * b.r * k;
    float mass = lerp(ma, mb, _MireBlend);
    float pile = lerp(a.g, b.g, _MireBlend) * 25.5;       // decimetres / 10 = metres
    uint meta = (uint)round(b.b * 255.0);
    float fire = (meta & 8u) != 0u ? 1.0 : 0.0;
    return float3(mass, MireHexHeap(mass, pile) * (1 - fire), fire);
}

// axial (qa, r) -> offset q
int MireOffsetQ(int qa, int r) { return qa + ((r - (r & 1)) >> 1); }

// the field at a map position: barycentric over the three nearest hex centres (the triangular dual lattice)
float3 MireField(float2 m)
{
    float r = m.y / 1.5;
    float qa = m.x / 1.7320508 - r * .5;
    float a0 = floor(qa), b0 = floor(r), fa = qa - a0, fb = r - b0;
    int ia = (int)a0, ib = (int)b0;
    float3 o;
    if (fa + fb < 1)
    {
        o = MireHex(MireOffsetQ(ia, ib), ib) * (1 - fa - fb)
          + MireHex(MireOffsetQ(ia + 1, ib), ib) * fa
          + MireHex(MireOffsetQ(ia, ib + 1), ib + 1) * fb;
    }
    else
    {
        o = MireHex(MireOffsetQ(ia + 1, ib + 1), ib + 1) * (fa + fb - 1)
          + MireHex(MireOffsetQ(ia + 1, ib), ib) * (1 - fb)
          + MireHex(MireOffsetQ(ia, ib + 1), ib + 1) * (1 - fa);
    }
    return o;
}

/// the mounds: 0..1, two octaves drifting slowly (the heap churns as the bodies climb) (MireHeap.cs Lump)
float MireLump(float2 m, float t)
{
    return MireNoise(m * 1.55 + float2(t * .031, -t * .023)) * .65 + MireNoise(m * 3.7 + float2(5.2 - t * .05, 5.2 + t * .04)) * .35;
}

/// a heap of H metres broken into mounds and towers where it is tall (MireHeap.cs Shape)
float MireHeapShape(float H, float n) { return H * lerp(1, .3 + 1.6 * n * n, saturate(H / 3)); }

// how fused a point is (0 loose bodies .. 1 one mass), with a noisy edge (merging, pinching blobs)
float MireFused(float3 f, float2 m, float t)
{
    float fuse = _MireParams.x * (_SE_MireFilm > .5 ? .35 : 1);
    float edge = (MireFbm(m * 2.3 + float2(t * .07, -t * .05)) - .5) * fuse * .9;
    return saturate((f.x + edge - fuse * .8) / (fuse * .9)) * (1 - f.z);
}

// ------------------------------------------------------------------ obstacles (mirepile, 2026-12-20)
// MireObstacles.cs: a signed distance field of what stands in the Mire (trees, walls, buildings) round the camera's
// focus: per cell (distance m, negative inside; the obstacle's height m), RGFloat, point-loaded and blended here exactly
// as MireObstacles.Sample does. _MireObstRect = (centre map x, centre map z, cell size, cells a side; 0 = none).
TEXTURE2D(_MireObst);
float4 _MireObstRect;

float2 MireObstSample(float2 m, out float fade)
{
    fade = 0;
    float n = _MireObstRect.w;
    if (n < 1) return float2(99, 0);
    float dx = m.x - _MireObstRect.x;
    if (_MireGrid.w > .5) dx -= _MireGrid.z * round(dx / _MireGrid.z);
    float u = dx / _MireObstRect.z + n * .5 - .5, v = (m.y - _MireObstRect.y) / _MireObstRect.z + n * .5 - .5;
    float edge = min(min(u, v), min(n - 1 - u, n - 1 - v));
    fade = saturate(edge / (n * .06));
    if (fade <= 0) return float2(99, 0);
    int iu = (int)floor(u), iv = (int)floor(v);
    float fu = u - iu, fv = v - iv;
    int N1 = (int)n - 1;
    int iu1 = min(iu + 1, N1), iv1 = min(iv + 1, N1);
    iu = max(iu, 0); iv = max(iv, 0);
    float2 a = LOAD_TEXTURE2D_LOD(_MireObst, int2(iu, iv), 0).rg, b = LOAD_TEXTURE2D_LOD(_MireObst, int2(iu1, iv), 0).rg;
    float2 c = LOAD_TEXTURE2D_LOD(_MireObst, int2(iu, iv1), 0).rg, d = LOAD_TEXTURE2D_LOD(_MireObst, int2(iu1, iv1), 0).rg;
    return lerp(lerp(a, b, fu), lerp(c, d, fu), fv);
}

/// the drift against an obstacle, metres (MireHeap.cs Bank): the surface rises toward it by 1.5-5.5 m (denser: more,
/// reaching further out) but never past 70 % of its height; deeper than a metre inside a footprint the heap sinks to a
/// 0.3 m skin, so a building taller than the heap stands out of the drift instead of under a slab
float MireBank(float2 ob, float fade, float dens, float fusedSmooth, float heap)
{
    float reach = 4 + 5 * dens;
    float k = saturate(1 - max(ob.x, 0) / reach);
    float hgt = min(max(0, ob.y * .7 - heap), 1.5 + 4 * dens);
    float sink = smoothstep(1, 3, -ob.x) * fade * saturate((ob.y - heap) / 3);
    return hgt * k * k * (3 - 2 * k) * fade * fusedSmooth * (1 - sink) - max(0, heap - .3) * sink;
}

// ------------------------------------------------------------------ the Mire's moves (miremoves, 2026-12-22)
// The tells and the moves on the heap (server mireMoves.js; MireMoves.cs sets these per frame, MireHeap.cs MireMoveSet
// is the CPU twin: keep in step). Per move i: _MireMoveA = (source x, z, target x, z) in map units; _MireMoveB = (kind 0
// flank / 1 breach / 2 lunge / 3 volley, phase 0 tell / 1 acting / 2 after, progress through the phase 0..1, a breach
// pile's height toward its crest 0..1). Metres of lift; boost = how fused the move makes bare ground (the lunge's arm).
float4 _MireMoveA[4], _MireMoveB[4];
float _MireMoveN;

float MireDx(float a, float b) { float d = b - a; if (_MireGrid.w > .5) d -= _MireGrid.z * round(d / _MireGrid.z); return d; }

float MireMoveOne(float4 A, float4 B, float2 m, float t, inout float boost)
{
    float kind = B.x, ph = B.y, k = saturate(B.z), prog = saturate(B.w);
    float2 p = float2(MireDx(A.x, m.x), m.y - A.y);
    float2 st = float2(MireDx(A.x, A.z), A.w - A.y);
    float L = max(length(st), 1e-3);
    float2 d = st / L;
    if (kind < .5)
    {
        // flank: ripples running toward the weak side and the whole mass leaning that way (the tell), held while it swings
        float f = exp(-dot(p, p) / 90.0);
        float a = ph < .5 ? smoothstep(0, 1, k) : 1 - .55 * k;
        float along = dot(p, d);
        float wave = sin(along * 2.4 - t * 7.5) * .5 + .5;
        return a * f * (1.8 * wave + 1.5 * clamp(along / 6, -1, 1));
    }
    if (kind < 1.5)
    {
        float r = length(p);
        if (ph < 1.5)
        {
            // breach: a mound that rises toward its crest and writhes
            float g = exp(-r * r / 3.2);
            float writhe = .65 + .35 * sin(atan2(p.y, p.x) * 3 + t * 5.5 + r * 2);
            float grow = ph < .5 ? k * .5 : .5 + .5 * prog;
            return g * (2 + 6 * grow) * writhe;
        }
        // crested: a surge rolls out over the line toward where it lands
        float s = dot(p, d), w = p.x * d.y - p.y * d.x;
        return 3.5 * exp(-(s - k * (L + 2)) * (s - k * (L + 2)) / 1.5) * exp(-w * w / 4) * (1 - k);
    }
    if (kind < 2.5)
    {
        float s = clamp(dot(p, d), 0, L);
        float2 e = p - d * s;
        float w2 = dot(e, e);
        if (ph < .5)
        {
            // lunge tell: the slick bulges and stretches toward the target
            float reach = L * .45 * smoothstep(0, 1, k);
            float sr = clamp(dot(p, d), 0, reach);
            float2 q = p - d * sr;
            return exp(-dot(q, q) / .5) * (1.5 + 3 * k) * (.85 + .15 * sin(t * 14));
        }
        // the arm: shoots out to the target in the first half second, its tip a knot of bodies, then sinks into the pool
        float head = saturate(k * 2.2) * L;
        float arm = step(s, head) * exp(-w2 / .08);
        boost = max(boost, arm * (1 - saturate(k * 1.6 - .6)));
        float dh = s - head;
        return arm * 1.2 + exp(-(dh * dh + w2) / .35) * 3.5 * (1 - k);
    }
    // volley: the pile coils (a tightening twist), then slumps as the globs fly
    float r = length(p);
    float g = exp(-r * r / 1.4);
    if (ph < .5) return g * k * (2.5 + 1.8 * sin(atan2(p.y, p.x) * 3 + t * 9));
    return -2 * g * (1 - k);
}

float MireMoveLift(float2 m, float t, inout float boost)
{
    float lift = 0;
    int n = (int)_MireMoveN;
    [loop] for (int i = 0; i < 4; i++) { if (i >= n) break; lift += MireMoveOne(_MireMoveA[i], _MireMoveB[i], m, t, boost); }
    return lift;
}

// ------------------------------------------------------------------ the Mire's wounds (blightfx, 2026-12-22)
// MireWounds.cs sets these per frame; MireWounds.cs MireWoundSet is the CPU twin of MireWoundOne: keep in step.
// Heap wounds (_MireWoundN.x of them): A = (x, z, radius map units, strength 0..1), B = (kind 0 crater / 1 lane /
// 2 collapse / 3 heave, progress 0..1, vx, vz: a lane's direction times its length). Metres of lift; the holes multiply
// the fusing (fusedMul: 0 = no slick, the ground shows). Shading wounds (_MireWoundN.y): A = (x, z, radius, strength),
// B = (kind 0 scorch / 1 hit flash, scorch: fresh 0..1 / flash: colour 0 mg, 1 cannon, 2 flame, 3 rifle).
float4 _MireWoundA[16], _MireWoundB[16], _MireShadeA[16], _MireShadeB[16];
float4 _MireWoundN;

float MireWoundOne(float4 A, float4 B, float2 m, inout float fusedMul)
{
    float2 p = float2(MireDx(A.x, m.x), m.y - A.y);
    float r = max(A.z, 1e-3), s = A.w, kind = B.x, k = B.y;
    if (kind < .5)
    {
        // crater: the hole opens at once, holds, then the slick closes in from the rim; bodies piled on the rim
        float dd = length(p) / r;
        if (dd > 2.2) return 0;
        float h = smoothstep(0, .05, k) * (1 - smoothstep(.3, 1, k));
        if (h > .01) fusedMul *= smoothstep(.55, 1.02, dd / h);
        float rim = (dd - h * 1.02 - .18) / .3;
        return s * (2.6 * (1 - k) + .5) * exp(-rim * rim) * smoothstep(0, .04, k);
    }
    if (kind < 1.5)
    {
        // lane: a channel, banks of bodies stacked either side
        float L = max(length(B.zw), 1e-3);
        float2 dir = B.zw / L;
        float along = dot(p, dir);
        if (along < -.4 || along > L + .4) return 0;
        float w = abs(p.x * dir.y - p.y * dir.x) / r;
        if (w > 2.4) return 0;
        float taper = saturate(min(along + .15, L - along) / .45);
        fusedMul *= 1 - s * taper * (1 - smoothstep(.45, 1, w));
        float bank = (w - 1.3) / .38;
        return s * taper * 2.4 * exp(-bank * bank);
    }
    if (kind < 2.5)
    {
        // collapse: the middle sags and a ring of bodies spills outward
        float dd = length(p) / r;
        if (dd > 2.6) return 0;
        float ring = (dd - (.3 + 1.2 * k)) / .32;
        float sag = sin(PI * min(k * 1.7, 1)) * exp(-dd * dd / .3);
        return s * ((1 - k) * 3.4 * exp(-ring * ring) - 3 * sag);
    }
    // heave: the ground lifting in a broken ring (the Worm about to burst out)
    float dd = length(p) / r;
    if (dd > 1.8) return 0;
    float ring = (dd - .72) / .24;
    float broken = .65 + .35 * sin(atan2(p.y, p.x) * 9 + r * 31);
    return s * 3.2 * exp(-ring * ring) * broken;
}

float MireWoundHeap(float2 m, inout float fusedMul)
{
    float lift = 0;
    int n = (int)_MireWoundN.x;
    [loop] for (int i = 0; i < 16; i++) { if (i >= n) break; lift += MireWoundOne(_MireWoundA[i], _MireWoundB[i], m, fusedMul); }
    return lift;
}

/// the shading wounds at a map point: returns how charred (0..1); emis = the embers of fresh scorch and the hit flashes
float MireWoundShade(float2 m, float t, out float3 emis, out float steam)
{
    emis = 0; steam = 0;
    float charred = 0;
    int n = (int)_MireWoundN.y;
    [loop] for (int i = 0; i < 16; i++)
    {
        if (i >= n) break;
        float4 A = _MireShadeA[i], B = _MireShadeB[i];
        float2 p = float2(MireDx(A.x, m.x), m.y - A.y);
        float dd = length(p) / max(A.z, 1e-3);
        if (dd > 1.6) continue;
        if (B.x < .5)
        {
            // scorch: a charred black patch with a ragged edge; fresh, embers glow in its cracks
            float nz = MireFbm(m * 5.3 + A.xy * 3.1);
            float c = A.w * (1 - smoothstep(.62, 1.0, dd + (nz - .5) * .45));
            charred = max(charred, c);
            // (captures: wide bright bands read as orange cartoon blobs; thin dim veins of embers instead)
            // mirepolish (2026-12-23): one iso-line of a smooth noise drew long closed loops over a wide scorch (a contour map).
            // Now the cracks are domain-warped (crooked, crackled), broken into short dashes and kept only in scattered
            // patches, a third as bright and deep red where they fade, so a scorch reads as charred ground with embers
            float2 wq = m * 7.3 + A.xy * 2.3;
            float2 warp = float2(MireNoise(wq), MireNoise(wq + 5.7)) - .5;
            float cracks = saturate(1 - abs(MireNoise(m * 21.7 + warp * 3.1 + A.xy) - .5) * 18);
            cracks *= smoothstep(.5, .78, MireNoise(m * 5.9 + A.yx * 1.7 + 11.3));      // patches, not a net over the whole scorch
            cracks *= smoothstep(.25, .6, MireNoise(m * 58.3 + warp * 7));               // dashes, not lines
            float flick = .7 + .3 * sin(t * 6.3 + nz * 13);
            float hot = B.y * B.y * B.y;
            emis += lerp(float3(.55, .07, .01), float3(1, .3, .05), hot) * cracks * c * hot * .32 * flick;
            steam = max(steam, c * (1 - B.y));
        }
        else
        {
            // a hit flash: hot white-yellow for machine guns, orange for cannon and shells, red-orange flame, pale for rifles
            float3 col = B.y < .5 ? float3(1, .7, .35) * 1.6 : B.y < 1.5 ? float3(1, .5, .18) * 2.4 : B.y < 2.5 ? float3(1, .35, .07) * 2 : float3(1, .85, .65) * .9;
            // mirepolish (2026-12-23): a wide soft disc read as a spotlight on the slick, not a round landing; now a small hot
            // splash (broken by noise into spatter) with a faint glow round it, so each hit reads as fire landing on bodies
            float spat = smoothstep(.35, .7, MireNoise(m * 90 + A.xy * 13 + t * 3));
            // fb/polishfx (2026-12-28): the splash still overexposed into small white glowing discs on the dark tar (Mire reveal,
            // trailer ma10): under half the heat, a tighter hot core and no broad glow. -perf-off mirelight: as before
            if (_SE_PolishOff.x < .5) emis += col * A.w * (exp(-dd * dd * 40) * .75 * (.5 + .5 * spat) + exp(-dd * dd * 9) * spat * .18);
            else emis += col * A.w * (exp(-dd * dd * 22) * 1.6 * (.55 + .45 * spat) + exp(-dd * dd * 5) * spat * .45 + exp(-dd * dd * 2.5) * .08);
        }
    }
    return charred;
}

// the heap's height above the ground at a map position (world units) and how fused it is
float MireHeight(float2 m, float t, out float fused, out float3 f)
{
    f = MireField(m);
    float boost = 0, lift = 0, wmul = 1, wlift = 0;
    [branch] if (_MireMoveN > .5) lift = MireMoveLift(m, t, boost);
    [branch] if (_MireWoundN.x > .5) wlift = MireWoundHeap(m, wmul);
    fused = max(MireFused(f, m, t), boost) * wmul;
    float H = MireHeapShape(f.y, MireLump(m, t));
    float dens = saturate(f.x / max(1, _MireParams.w * 2));
    // the mass churns: quicker and deeper where it is thick (bodies shoving over each other)
    float heave = (MireNoise(m * 2.3 + float2(t * .8, t * .55)) - .5) * (.25 + .7 * dens) * fused;
    float smooth = smoothstep(0, .35, fused);
    [branch] if (_SE_MireFilm > .5)
    {
        // fb/tidemass: a film on the ground; the moves' tells and the wounds still raise it a little
        float film = .06 * fused + heave * .08;
        if (lift != 0) film = max(film + lift * smooth * .5, .02 * fused);
        if (wlift != 0) film = max(film + wlift * smooth * .25, 0);
        return film * MIRE_M;
    }
    // never below the ground (a vertex sunk under it dragged whole triangles of the fused surface under the terrain);
    // unfused ground is clipped in the fragment instead, and a fused one rides half a metre up
    float heap = H * smooth + .35 * fused + heave + .5 * saturate(fused * 3);
    // banked up against trees, walls and buildings (a drift)
    if (fused > 0)
    {
        float ofade;
        float2 ob = MireObstSample(m, ofade);
        heap += MireBank(ob, ofade, dens, smooth, heap);
    }
    // the Mire's moves: the tells and the moves on the slick (never under a thin skin)
    if (lift != 0) heap = max(heap + lift * smoothstep(0, .35, fused), .2 * fused);
    // the wounds: rims, banks, spills and heaves (blightfx)
    if (wlift != 0) heap = max(heap + wlift * smooth, 0);
    return heap * MIRE_M;
}

// ------------------------------------------------------------------ the body carpet

float2 MireH2(float2 p) { return frac(sin(float2(dot(p, float2(127.1, 311.7)), dot(p, float2(269.5, 183.3)))) * 43758.5453); }

// One layer of bodies in cells of `size` metres at p (metres): each cell holds a shell crawling in its own direction in
// fits and starts, heading swinging, legs stepping. Returns (height 0..1, gradient in metres (x, y), cell random);
// eye = ember eyes on its head.
float4 MireCarpetLayer(float2 p, float size, float t, float agit, float seed, out float eye)
{
    float2 q = p / size, ip = floor(q);
    float best = 0; float2 bestG = 0; float bestR = 0;
    eye = 0;
    [unroll] for (int j = -1; j <= 1; j++)
    [unroll] for (int i = -1; i <= 1; i++)
    {
        float2 c = ip + float2(i, j);
        float2 h = MireH2(c + seed);
        float a = h.x * 6.2832 + sin(t * (1.7 + 2.5 * agit) + h.y * 9) * (.25 + .5 * agit);
        float2 dir = float2(cos(a), sin(a)), side = float2(-dir.y, dir.x);
        // crawl: forward in fits and starts (a jerk every few frames), with a scrabbling jitter
        float jt = floor(t * (5 + 7 * h.y) * (.5 + agit));
        float2 jit = (MireH2(c + jt + seed) - .5) * .1 * agit;
        float cr = frac(t * (.35 + .45 * h.y) * (.6 + 1.2 * agit) + h.y * 3.1);
        float2 ctr = c + .5 + (h - .5) * .45 + dir * (cr - .5) * .4 + jit;
        float2 d = q - ctr;
        float2 l = float2(dot(d, dir), dot(d, side));
        // each body its own size and build (broad beetles, narrow crawlers)
        float2 ax = float2(.6, .3) * (.75 + .5 * h.x) * float2(1, .8 + .4 * frac(h.y * 7.3));
        float2 e = l / ax;
        float r2 = dot(e, e);
        // the cell recycles: the body sinks under the others at the ends of its crawl
        float life = .55 + .45 * saturate(min(cr, 1 - cr) * 6);
        float shell = saturate(1 - r2);
        float hgt = sqrt(shell) * life;
        float2 gl = shell > 1e-3 ? -e / ax / sqrt(shell) * life : 0;
        // hard-edged chitin: banded plates, the split between the wing cases down the back, the neck groove behind the head
        float plates = .85 + .15 * cos(l.x * 30);
        float split = saturate(1 - abs(l.y) / .03) * step(l.x, ax.x * .45);
        float neck = saturate(1 - abs(l.x - ax.x * .5) / .035);
        hgt *= plates * (1 - .4 * split) * (1 - .35 * neck);
        hgt = hgt > 0 ? .12 + hgt * .88 : 0;   // a shell stands proud of the crevice (a hard edge, not a soft blob)
        // legs: three pairs off the flanks, stepping (alternate pairs)
        [unroll] for (int k = 0; k < 3; k++)
        {
            float stp = sin(t * (9 + 10 * agit) + k * 2.1 + h.y * 6);
            float lx = (k - 1) * .2 + stp * .06;
            float bar = saturate(1 - abs(l.x - lx - abs(l.y) * .35) / .035) * step(.24, abs(l.y)) * step(abs(l.y), .5);
            float lh = bar * .35 * life;
            if (lh > hgt) { hgt = lh; gl = float2(0, sign(l.y) * -1.5); }
        }
        if (hgt > best)
        {
            best = hgt; bestR = h.y;
            float2 g = dir * gl.x + side * gl.y;      // back to q space
            bestG = g / size;
            float2 ey = l - float2(ax.x * .83, 0);
            eye = h.x > .45 ? saturate(1 - (abs(abs(ey.y) - .08) + abs(ey.x)) / .045) * shell : 0;
        }
    }
    return float4(best, bestG, bestR);
}

// Two layers of bodies, the upper one over the lower; px = cells a pixel (fades the detail out); returns (height 0..1,
// gradient (metres), detail kept 0..1); glow = eyes
float4 MireCarpet(float2 p, float t, float agit, out float glow, out float rnd)
{
    float2 fw = fwidth(p);
    float px = max(fw.x, fw.y) / 1.5;
    float keep = saturate(1.6 - px * 2.2);
    glow = 0; rnd = .5;
    // too far for a body a few pixels across: the average, and none of the cell work
    [branch] if (keep < .02) return float4(.45, 0, 0, 0);
    float e0, e1;
    float4 a = MireCarpetLayer(p, 1.7, t, agit, 0, e0);
    float4 o = a; glow = e0;
    // the upper layer of shells over shells, only near enough to tell apart
    [branch] if (keep > .35)
    {
        float4 b = MireCarpetLayer(p + 3.7, 1.3, t * 1.13, agit, 17.3, e1);
        b.x = b.x * .95 + .08 * step(.01, b.x);
        if (b.x > a.x) { o = b; glow = e1; }
    }
    glow *= keep;
    rnd = o.w;
    return float4(lerp(.45, o.x, keep), o.yz * keep, keep);
}

// ------------------------------------------------------------------ the tar (mire2, 2026-12-28)
// The user: the slick should be "living, glossy, viscous", not leaf shells. A thick tar surface in metres (p): broad
// swells that heave, ropy folds that creep along the flow (pahoehoe: slow and heavy, never water ripples), and bubbles
// that swell, pop and leave a widening ring with a breath of ember from under the crust. Analytic gradients (no extra
// evaluations); the small detail fades out by pixel size like the carpet did. Returns (height 0..1, gradient (metres),
// detail kept 0..1); glow = the bubbles' ember as they pop; rnd = the bubble cell's random.
float4 MireTar(float2 p, float t, float agit, float2 flow, out float glow, out float rnd)
{
    float2 fw = fwidth(p);
    float px = max(fw.x, fw.y);
    float keep = saturate(1.5 - px * .9);
    glow = 0; rnd = .5;
    // broad swells (8 m), heaving slowly
    float3 sw = MireNoiseD(p * .125 + float2(t * .021, -t * .017));
    float h = sw.x * .45;
    float2 g = sw.yz * .125 * .45;
    [branch] if (keep < .02) return float4(.45 + (h - .22) * .6, g, 0);
    // folds across the flow: a slow creep, warped so they wrinkle and rope instead of lining up
    float fs = length(flow);
    float2 fd = fs > .04 ? flow / fs : normalize(float2(.6, .8) + (sw.yz - .5) * .8);
    float3 wn = MireNoiseD(p * .31 + 5.3);
    float lam = 2.6, k = 6.2832 / lam;
    float ph = dot(p, fd) * k + wn.x * 5.0 - t * (.25 + .35 * agit);
    float sf = sin(ph), cf = cos(ph);
    float fold = (.5 + .5 * sf);
    fold = fold * fold;                                  // narrow ropes, broad troughs
    float2 dph = fd * k + wn.yz * .31 * 5.0;
    float2 gf = (.5 + .5 * sf) * cf * dph;               // d(fold)/dp
    // in patches where the swell is high, and gone before they shrink to a few pixels (at command view a whole field of
    // warped ropes read as fingerprint contours, mire2 screenshot review)
    float foldK = .2 * saturate(1.15 - px * 2.6) * saturate(sw.x * 1.8 - .25) * (.55 + .45 * saturate(fs * 2.5 + .3));
    h += fold * foldK; g += gf * foldK;
    // bubbles in 2.4 m cells: one swells for most of its cycle, pops, and its ring spreads and fades
    float2 q = p / 2.4, ip = floor(q);
    float bubK = keep * saturate(1.4 - px * 1.6);
    [branch] if (bubK > .02)
    {
        [unroll] for (int j = 0; j <= 1; j++)
        [unroll] for (int i = 0; i <= 1; i++)
        {
            float2 cc = floor(q + float2(i, j) - .5);
            float2 hh = MireH2(cc + 31.7);
            float period = 3.5 + 4.0 * hh.y;
            float life = frac(t / period + hh.x);
            float2 ctr = cc + .25 + hh * .5;
            float2 d = (q - ctr) * 2.4;                  // metres
            float r2 = dot(d, d);
            float rad = .25 + .45 * hh.x;
            if (life < .86)
            {
                // swelling: a glossy dome
                float rr = rad * (.25 + .75 * smoothstep(0, .86, life));
                float dome = saturate(1 - r2 / (rr * rr));
                float dh = sqrt(dome) * .42 * bubK;
                if (dome > 0) { h += dh; g += -d / (rr * rr) / max(sqrt(dome), .05) * .42 * bubK; }
            }
            else
            {
                // popped: a ring spreading out, a breath of ember at the centre
                float u = (life - .86) / .14;
                float rr = rad * (.6 + 2.2 * u), dist = sqrt(r2);
                float w = .12 + .1 * u;
                float ring = saturate(1 - abs(dist - rr) / w) * (1 - u);
                h += ring * .16 * bubK;
                g += (dist > 1e-3 ? d / dist : 0) * -sign(dist - rr) / w * (1 - u) * .16 * bubK * step(.001, ring);
                float pop = saturate(1 - dist / (rad * .8)) * (1 - u) * (1 - u);
                if (pop > glow) { glow = pop; rnd = hh.y; }
            }
        }
    }
    glow *= bubK;
    return float4(saturate(h), g, keep);
}
#endif
