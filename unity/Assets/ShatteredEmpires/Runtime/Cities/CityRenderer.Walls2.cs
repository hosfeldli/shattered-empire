using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/defpass2 (2026-12-28, user: walls and gates "need a definite improvement" that reads from the command camera): the
    /// city wall as a fortification, not a kerb.
    /// <list type="bullet">
    /// <item><b>Profile:</b> a dark poured footing proud of both faces, a battered body (a thick lower course, the upper course
    /// set back), a coping with a drip line, and from level 2 a rampart walk filled in behind it, so from above the wall is a
    /// wide band (pale walkway, the darker parapet on its outer edge) instead of a thin grey line. Merlons from level 2 (two a
    /// panel at level 3), counterforts on the inside at level 1, ribs on the outer face at every panel joint, a team band
    /// along the outer face and a strip of trodden earth along its foot.</item>
    /// <item><b>Towers:</b> square towers with a footing, dark firing slits, an overhanging roof slab and a team banner on the
    /// outer face; level 3 a taller tower with a projecting fighting top, corner merlons and a lamp.</item>
    /// <item><b>Gates:</b> gate towers (larger piers on a footing), yellow-and-black hazard bands down the mouth faces, a team
    /// banner on each outer face, a lamp over the mouth, a concrete chicane of angled blocks on the approach, and the sliding
    /// leaves (CityRenderer.Gates.cs) plated in steel so they read as shut.</item>
    /// <item><b>Damage, three steps</b> that read at command zoom: chipped (soot scorches across the top and faces, merlons
    /// knocked off, spalls), breached (deep bites with the walkway fallen in as a tilted slab, rubble cones both sides, rebar),
    /// wrecked (most of the wall bitten down, upper courses leaning out, tower tops thrown down, burnt ground both sides).</item>
    /// </list>
    /// Composed into the cell like the old pieces (no per-frame work), about the same instance count (the tie holes and per-face
    /// cracks went). -perf-off walls2 (or defpass2) draws the old wall.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        static readonly float[] WallH2 = { .115f, .165f, .215f }, WallT2 = { .07f, .09f, .11f };
        static readonly float[] TowerH2 = { 0f, .25f, .33f }, TowerW2 = { 0f, .13f, .17f };
        static readonly float3 WallFooting = new float3(.40f, .39f, .36f), WalkTop = new float3(.70f, .68f, .62f), EarthBank = new float3(.33f, .29f, .23f);
        static readonly float3 HazardYellow = new float3(.86f, .66f, .12f), HazardDark = new float3(.12f, .12f, .11f), SlitDark = new float3(.07f, .07f, .07f);
        static readonly float3 Soot = new float3(.13f, .12f, .11f), BurntGround = new float3(.16f, .14f, .12f), LampWarm = new float3(1f, .78f, .42f);

        static bool Walls2 => !PerfFlags.OffWalls2;

        /// <summary>A wall piece's thickness at a level (the gate leaves slide clear of it).</summary>
        static float WallThick(int li) => Walls2 ? WallT2[li] : WallT[li];
        static float WallHigh(int li) => Walls2 ? WallH2[li] : WallH[li];
        /// <summary>A gate pier's height and width at a level (WallGate, CityRenderer.Gates.cs GateLeaves).</summary>
        static float GatePierH(int li) => Walls2 ? (li == 0 ? .15f : li == 1 ? .22f : .31f) : (li == 0 ? .11f : li == 1 ? .16f : .25f);
        static float GatePierW(int li) => Walls2 ? (li == 0 ? .09f : li == 1 ? .12f : .16f) : (li == 0 ? .065f : li == 1 ? .085f : .125f);

        static quaternion Lean(float bearing, float outward, float roll = 0f)
            => math.mul(quaternion.RotateY(MapSpace.Yaw(bearing)), math.mul(quaternion.RotateX(outward), quaternion.RotateZ(roll)));

        /// <summary>A finished wall piece, the defpass2 profile (WallPiece hands over after its construction forms).</summary>
        void WallPiece2(float2 origin, float r, float mid, float half, int level, int band, float3 stone, float3 team, int seed, int wallSite, float memory)
        {
            int li = level - 1;
            float h = WallH2[li], t = WallT2[li];
            float step = level == 3 ? .25f : .16f;
            int count = Mathf.Max(1, Mathf.CeilToInt(2f * half * r / step));
            float chordW = 2f * half * r / count;
            bool brokenLo = BreachAt(wallSite, mid - half), brokenHi = BreachAt(wallSite, mid + half);
            float tLow = t * 1.12f, tUp = t * .86f, walkH = h * .66f, walkT = t * .8f;
            var footing = WallFooting * memory;
            for (int k = 0; k < count; k++)
            {
                float a = mid - half + (k + .5f) / count * 2f * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                float3 face = stone * (.95f + .05f * Hash(seed, k + 50));
                // trodden earth along the outer foot (every panel, also beside a broken end)
                var bank = origin + Polar(a) * (r + tLow * .5f + .035f);
                Put(Part.Box, new float3(bank.x, Ground(bank.x, bank.y) - .007f, bank.y), a, new float3(chordW * 1.01f, .011f, .075f), EarthBank * memory * (.9f + .1f * Hash(seed, k + 51)));
                if (k == 0 && brokenLo || k == count - 1 && brokenHi)
                {
                    BrokenEnd(origin, r, a, k == 0 ? -1f : 1f, chordW, h, t, y, face, li, seed + k * 13, memory);
                    continue;
                }
                // damage: a bite out of the top (breached and wrecked), a lean on the upper course (wrecked)
                float bite = band >= 2 && Hash(seed, k) < (band == 2 ? .35f : .6f) ? (band == 2 ? .45f : .7f) * (.7f + .3f * Hash(seed, k + 9)) : 0f;
                float sh = h * (1f - bite);
                bool lean = band >= 3 && bite == 0f && Hash(seed, k + 140) < .4f;
                // the footing, proud of both faces
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(chordW * .998f, h * .17f + .012f, tLow + .03f), footing * (.94f + .06f * Hash(seed, k + 52)), Lift);
                // the battered body: a thick lower course, the upper course set back toward the inside
                float lowH = math.min(sh, h * .58f);
                var lowAt = origin + Polar(a) * (r + (tLow - t) * .5f);
                Put(Part.Concrete, new float3(lowAt.x, y, lowAt.y), a, new float3(chordW * .985f, lowH, tLow), face, Lift);
                var upAt = origin + Polar(a) * (r - (t - tUp) * .5f);
                if (sh > lowH)
                {
                    if (lean) PutRot(Part.Concrete, new float3(upAt.x, y + lowH, upAt.y), Lean(a, .2f + .15f * Hash(seed, k + 141)), new float3(chordW * .97f, sh - lowH, tUp), face * .95f);
                    else Put(Part.Concrete, new float3(upAt.x, y + lowH, upAt.y), a, new float3(chordW * .985f, sh - lowH, tUp), face * .98f, Lift);
                }
                // the rampart walk behind the parapet (level 2+), or a counterfort on the inside (level 1)
                var walkAt = origin + Polar(a) * (r - t * .5f - walkT * .5f + .004f);
                if (level >= 2)
                {
                    if (bite == 0f)
                    {
                        Put(Part.Concrete, new float3(walkAt.x, y, walkAt.y), a, new float3(chordW * .99f, walkH, walkT), face * .9f, Lift);
                        Put(Part.Box, new float3(walkAt.x, y + walkH - .002f, walkAt.y), a, new float3(chordW * .99f, .006f, walkT * .96f), WalkTop * memory * (band >= 1 ? .92f : 1f));
                    }
                    else
                    {
                        // the walk fallen in: a slab tilted down into the yard, a cone of rubble under it
                        PutRot(Part.Concrete, new float3(walkAt.x, y + walkH * .25f, walkAt.y), Lean(a, -.45f - .25f * Hash(seed, k + 142)), new float3(chordW * .8f, walkT * .9f, .018f), face * .82f);
                        var inFoot = origin + Polar(a) * (r - t - walkT - .03f);
                        Put(Hash(seed, k + 143) < .5f ? Part.CollapseB : Part.RubbleC, new float3(inFoot.x, Ground(inFoot.x, inFoot.y) - .008f, inFoot.y), a + Hash(seed, k + 144) * 3f,
                            new float3(chordW * .75f, .04f + .02f * li, .09f), RubbleConcrete * memory * .92f);
                    }
                }
                else if (k % 2 == 0)
                {
                    var cf = origin + Polar(a) * (r - t * .5f - .018f);
                    Put(Part.Concrete, new float3(cf.x, y, cf.y), a, new float3(.026f, sh * .8f, .036f), face * .92f, Lift);
                }
                if (bite == 0f && !lean)
                {
                    // the coping, a dark drip line under it, merlons on the outer edge
                    Put(Part.Concrete, new float3(upAt.x, y + sh, upAt.y), a, new float3(chordW * .99f, .014f, tUp + .02f), face * 1.05f, Lift);
                    Put(Part.Box, new float3(upAt.x, y + sh - .004f, upAt.y), a, new float3(chordW * .99f, .004f, tUp + .008f), face * .5f);
                    if (level >= 2)
                    {
                        int merlons = level == 3 ? 2 : 1;
                        for (int m = 0; m < merlons; m++)
                        {
                            if (band >= 1 && Hash(seed, k * 4 + m + 150) < .25f * band) continue;   // knocked off
                            float u = merlons == 1 ? 0f : (m - .5f) * chordW * .5f;
                            var mp = origin + Polar(a + u / r) * (r + tUp * .18f);
                            Put(Part.Concrete, new float3(mp.x, y + sh + .014f, mp.y), a, new float3(chordW * (merlons == 1 ? .46f : .3f), .032f + .006f * li, tUp * .6f), face * 1.02f, Lift);
                        }
                    }
                }
                else if (bite > 0f)
                {
                    // the broken top: fresh broken concrete, rebar standing out, a heap at the outer foot
                    Put(Part.Box, new float3(upAt.x, y + sh - .002f, upAt.y), a, new float3(chordW * .7f, .006f, t * .85f), BreakFace * memory);
                    for (int s = 0; s < 3; s++)
                    {
                        var bar = at + Tan(a) * ((s - 1f) * chordW * .22f) + Polar(a) * ((s % 2 == 0 ? .2f : -.2f) * t);
                        PutRot(Part.Box, new float3(bar.x, y + sh - .004f, bar.y), Lean(a + (Hash(seed, k + 75 + s) - .5f) * 2.4f, .1f + .35f * Hash(seed, k + 70 + s)),
                            new float3(.0035f, .035f + .012f * li, .0035f), RebarRust * memory);
                    }
                    var foot = origin + Polar(a + (Hash(seed, k + 30) - .5f) * chordW / r) * (r + tLow * .5f + .05f);
                    Put(Hash(seed, k + 32) < .5f ? Part.CollapseB : Part.RubbleC, new float3(foot.x, Ground(foot.x, foot.y) - .008f, foot.y), a + Hash(seed, k + 33) * 3f,
                        new float3(chordW * .85f, .045f + .02f * li, .1f), RubbleConcrete * memory);
                }
                // the outer face: a rib at the panel joint, the team band along the top of the lower course, grime at the foot
                float outR = r + (tLow - t) * .5f + tLow * .5f;
                if (k > 0)
                {
                    var joint = origin + Polar(mid - half + (float)k / count * 2f * half) * (outR + .004f);
                    Put(Part.Concrete, new float3(joint.x, y, joint.y), a, new float3(.018f, lowH * .96f, .012f), face * .93f, Lift);
                }
                var fc = origin + Polar(a) * (outR + .0015f);
                if (level >= 2 && lowH >= h * .58f - .001f)
                    Put(Part.Box, new float3(fc.x, y + lowH - .02f, fc.y), a, new float3(chordW * .97f, .012f, .004f), math.lerp(team, face, .2f), .18f);
                Put(Part.Box, new float3(fc.x, y + h * .17f, fc.y), a, new float3(chordW * .985f, lowH * .22f, .003f), Grime * memory);
                // chipped and worse: soot scorched across the top and up the outer face, spalled chips with bared rebar
                if (band >= 1 && Hash(seed, k * 3 + 160) < .3f + .2f * band)
                {
                    float w = chordW * (.35f + .35f * Hash(seed, k + 161));
                    float u = (Hash(seed, k + 162) - .5f) * (chordW - w);
                    var top = origin + Polar(a + u / r) * r;
                    Put(Part.Box, new float3(top.x, y + sh + (bite == 0f && !lean ? .014f : 0f), top.y), a, new float3(w, .0035f, t * 1.02f), Soot * memory);
                    var sf = origin + Polar(a + u / r) * (outR + .0025f);
                    Put(Part.Box, new float3(sf.x, y + sh * .25f, sf.y), a, new float3(w * .8f, sh * (.45f + .3f * Hash(seed, k + 163)), .003f), math.lerp(Soot, face, .25f) * memory);
                }
                if (band >= 1 && Hash(seed, k * 5 + 170) < .25f + .2f * band)
                {
                    float px = (Hash(seed, k + 171) - .5f) * chordW * .6f, py = lowH * (.35f + .4f * Hash(seed, k + 172));
                    var sp = origin + Polar(a) * (outR + .003f) + Tan(a) * px;
                    float pw = .02f + .012f * Hash(seed, k + 173) + .006f * band;
                    Put(Part.Box, new float3(sp.x, y + py, sp.y), a, new float3(pw, pw * .65f, .005f), Spall * memory, SpallLift);
                    if (band >= 2) Put(Part.Box, new float3(sp.x, y + py + pw * .25f, sp.y), a, new float3(pw * 1.05f, .0035f, .006f), RebarRust * memory);
                }
                // wrecked: burnt ground both sides of the line
                if (band >= 3 && k % 2 == 0)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        var g = origin + Polar(a) * (r + s * (t + .09f));
                        Put(Part.Box, new float3(g.x, Ground(g.x, g.y) - .006f, g.y), a + Hash(seed, k + 180 + s), new float3(chordW * 1.3f, .009f, .12f), BurntGround * memory);
                    }
            }
            // the ends: a post (level 1), a square tower (2), a tall tower with a fighting top (3)
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .014f;
                float tw = level == 1 ? .075f : TowerW2[li], th = level == 1 ? h + .03f : TowerH2[li];
                if (e < 0 ? brokenLo : brokenHi)
                {
                    float stump = th * .38f;
                    Put(Part.Concrete, new float3(at.x, y, at.y), a + .08f, new float3(tw * .92f, stump, tw * .9f), stone * .9f, Lift);
                    Put(Part.Box, new float3(at.x, y + stump - .002f, at.y), a + .08f, new float3(tw * .8f, .005f, tw * .78f), BreakFace * memory);
                    for (int s = 0; s < 4; s++)
                    {
                        var bar = at + Tan(a) * ((s - 1.5f) * tw * .25f) + Polar(a) * ((s % 2 == 0 ? .25f : -.25f) * tw);
                        PutRot(Part.Box, new float3(bar.x, y + stump - .004f, bar.y), Lean(a + (Hash(seed, e * 7 + s + 120) - .5f) * 2.6f, .15f + .45f * Hash(seed, e * 7 + s + 130)),
                            new float3(.0035f, .04f + .015f * li, .0035f), RebarRust * memory);
                    }
                    continue;
                }
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(tw * 1.22f, .035f, tw * 1.22f), footing, Lift);
                if (level == 1)
                {
                    Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(tw, th, tw), stone * .93f, Lift);
                    Put(Part.Concrete, new float3(at.x, y + th, at.y), a, new float3(tw * 1.15f, .014f, tw * 1.15f), stone * .86f, Lift);
                    continue;
                }
                bool topple = band >= 3 && Hash(seed, e + 190) < .6f;
                float body = th * (topple ? .62f : band == 2 ? .9f : 1f);
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(tw, body, tw), stone * .95f, Lift);
                // firing slits on the outer face and the flanks, a team banner hung on the outer face
                var outF = origin + Polar(a) * (r + tw * .5f + .002f);
                for (int s = -1; s <= 1; s += 2)
                    Put(Part.Box, new float3(outF.x + Tan(a).x * s * tw * .26f, y + body * .62f, outF.y + Tan(a).y * s * tw * .26f), a, new float3(.012f, .03f, .004f), SlitDark * memory);
                if (!topple)
                {
                    Put(Part.Box, new float3(outF.x, y + body * .3f, outF.y), a, new float3(tw * .34f, body * .5f, .005f), team, .22f);
                    Put(Part.Box, new float3(outF.x, y + body * .3f - .006f, outF.y), a, new float3(tw * .38f, .008f, .006f), team * .6f, .1f);
                }
                if (topple)
                {
                    // the top thrown down beside the tower, its break fresh
                    Put(Part.Box, new float3(at.x, y + body - .002f, at.y), a, new float3(tw * .85f, .005f, tw * .85f), BreakFace * memory);
                    var fall = origin + Polar(a + e * (tw * 1.2f) / r) * (r + tw * .9f);
                    PutRot(Part.Concrete, new float3(fall.x, Ground(fall.x, fall.y) - .01f, fall.y), Lean(a + e * .7f, 1.25f), new float3(tw * 1.05f, th * .34f, tw * .95f), stone * .82f);
                    Put(Part.RubbleC, new float3(fall.x, Ground(fall.x, fall.y) - .008f, fall.y), a, new float3(tw * 1.4f, .05f, tw * 1.2f), RubbleConcrete * memory);
                    continue;
                }
                if (level == 2)
                {
                    Put(Part.Concrete, new float3(at.x, y + body, at.y), a, new float3(tw * 1.2f, .02f, tw * 1.2f), stone * .84f, Lift);
                    Put(Part.Box, new float3(at.x, y + body + .02f, at.y), a, new float3(.022f, .022f, .022f), team, .35f);
                }
                else
                {
                    // the fighting top: a projecting gallery, corner merlons, a lamp on the field side
                    Put(Part.Concrete, new float3(at.x, y + body, at.y), a, new float3(tw * 1.32f, .03f, tw * 1.32f), stone * .86f, Lift);
                    Put(Part.Box, new float3(at.x, y + body - .004f, at.y), a, new float3(tw * 1.3f, .004f, tw * 1.3f), stone * .45f);
                    for (int m = 0; m < 4; m++)
                    {
                        var c = at + Polar(a + m * math.PI * .5f + math.PI * .25f) * tw * .58f;
                        if (band >= 1 && Hash(seed, e * 5 + m + 195) < .3f * band) continue;
                        Put(Part.Concrete, new float3(c.x, y + body + .03f, c.y), a, new float3(tw * .3f, .034f, tw * .3f), stone * .9f, Lift);
                    }
                    var lamp = origin + Polar(a) * (r + tw * .5f);
                    Put(Part.Box, new float3(lamp.x, y + body + .03f, lamp.y), a, new float3(.016f, .016f, .016f), LampWarm * memory, band >= 2 ? 0f : .7f);
                    Put(Part.Box, new float3(at.x, y + body + .03f, at.y), a, new float3(.028f, .028f, .028f), team, .4f);
                }
            }
        }

        /// <summary>A gate, the defpass2 gate towers (WallGate hands over): footings, hazard bands, banners, a lamp and a chicane.</summary>
        void WallGate2(float2 origin, float r, float mid, float half, int li, float3 stone, float3 team, float memory, int band, int seed)
        {
            float pierH = GatePierH(li), pierW = GatePierW(li);
            var footing = WallFooting * memory;
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .014f;
                float ph = pierH * (band >= 3 ? .7f : 1f);
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(pierW * 1.25f, .04f, pierW * 1.3f), footing, Lift);
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(pierW, ph, pierW), stone * .95f, Lift);
                Put(Part.Concrete, new float3(at.x, y + ph, at.y), a, new float3(pierW * 1.18f, .02f, pierW * 1.18f), stone * .85f, Lift);
                // hazard bands down the mouth face (alternating yellow and black), the team stripe above them
                var mouthDir = -e;
                var mouth = origin + Polar(a + mouthDir * (pierW * .5f + .002f) / r) * r;
                for (int s = 0; s < 4; s++)
                    Put(Part.Box, new float3(mouth.x, y + .03f + s * ph * .1f, mouth.y), a, new float3(.004f, ph * .1f, pierW * .7f), (s & 1) == 0 ? HazardYellow * memory : HazardDark * memory, (s & 1) == 0 ? .12f : 0f);
                Put(Part.Box, new float3(mouth.x, y + .03f + ph * .45f, mouth.y), a, new float3(.004f, ph * .4f, pierW * .5f), team, .25f);
                // a team banner on the outer face, a lamp over the mouth
                var outF = origin + Polar(a) * (r + pierW * .5f + .003f);
                if (band < 3)
                {
                    Put(Part.Box, new float3(outF.x, y + ph * .28f, outF.y), a, new float3(pierW * .5f, ph * .58f, .005f), team, .22f);
                    Put(Part.Box, new float3(outF.x, y + ph * .28f - .008f, outF.y), a, new float3(pierW * .56f, .01f, .007f), team * .55f, .1f);
                }
                // -perf-off gates: the leaves composed here, standing open against the inside of the wall (as WallGate did)
                if (PerfFlags.OffGates)
                {
                    float leaf = math.min(half * r * .8f, .3f), lh = pierH * (li == 0 ? .62f : .72f);
                    var along = origin + Polar(a + e * (pierW * .5f + leaf * .5f) / r) * (r - WallT2[li] * .5f - .014f);
                    float gy = Ground(along.x, along.y) - .006f;
                    var gs = GateSteel * memory;
                    Put(Part.Box, new float3(along.x, gy + .008f, along.y), a, new float3(leaf, .012f, .01f), gs);
                    Put(Part.Box, new float3(along.x, gy + lh - .012f, along.y), a, new float3(leaf, .012f, .01f), gs);
                    Put(Part.Box, new float3(along.x, gy + .012f, along.y), a, new float3(leaf * .98f, lh - .02f, .004f), gs * .62f);
                    Put(Part.Box, new float3(along.x, gy + lh * .3f, along.y), a, new float3(leaf * .99f, .014f, .012f), HazardYellow * memory, .1f);
                }
                var lamp = origin + Polar(a + mouthDir * (pierW * .38f) / r) * (r + pierW * .38f);
                Put(Part.Box, new float3(lamp.x, y + ph + .02f, lamp.y), a, new float3(.018f, .018f, .018f), LampWarm * memory, band >= 2 ? 0f : .75f);
                // the chicane: two angled concrete blocks out on the approach, clear of the mouth
                for (int j = 0; j < 2; j++)
                {
                    float off = (pierW * (.2f + .9f * j)) / r;
                    var blk = origin + Polar(a + e * off) * (r + .17f + .1f * j);
                    if (OverWater(blk)) continue;
                    Put(Part.Concrete, new float3(blk.x, Ground(blk.x, blk.y) - .01f, blk.y), a + e * (.55f + .15f * j), new float3(.11f, .045f + .01f * li, .035f), BarrierConcrete * memory * .95f, Lift);
                    Put(Part.Box, new float3(blk.x, Ground(blk.x, blk.y) + .03f + .01f * li, blk.y), a + e * (.55f + .15f * j), new float3(.112f, .008f, .036f), HazardYellow * memory * .9f, .08f);
                }
                if (band >= 1)
                {
                    // scorched round the gate; wrecked, a heap at the pier's foot
                    Put(Part.Box, new float3(outF.x, y + ph * .1f, outF.y), a, new float3(pierW * .9f, ph * (.3f + .2f * band), .004f), math.lerp(Soot, stone, .3f) * memory);
                    if (band >= 2)
                    {
                        var foot = origin + Polar(a + e * (pierW * .6f) / r) * (r + pierW * .7f);
                        Put(Part.RubbleC, new float3(foot.x, Ground(foot.x, foot.y) - .008f, foot.y), a + Hash(seed, e + 210), new float3(pierW * 1.1f, .04f + .015f * li, pierW), RubbleConcrete * memory);
                    }
                }
            }
            // the threshold across the mouth, as before
            {
                int n = Mathf.Max(2, Mathf.CeilToInt(2f * half * r / .2f));
                float tt = WallT2[li];
                for (int k = 0; k < n; k++)
                {
                    float a = mid - half + (k + .5f) / n * 2f * half;
                    var at = origin + Polar(a) * r;
                    if (OverWater(at)) continue;
                    float chord = 2f * half * r / n, depth = tt + .07f;
                    var line = origin + Polar(a) * (r + depth * .5f - .01f);
                    var inner = origin + Polar(a) * (r - depth * .5f + .01f);
                    float g0 = Ground(at.x, at.y), gOut = Ground(line.x, line.y), gIn = Ground(inner.x, inner.y);
                    float lo = math.min(g0, math.min(gOut, gIn)), hi = math.max(g0, math.max(gOut, gIn));
                    Put(Part.Box, new float3(at.x, lo - .006f, at.y), a, new float3(chord * 1.01f, .012f + (hi - lo), depth), Sill * memory);
                    Put(Part.Box, new float3(line.x, hi - .002f, line.y), a, new float3(chord * 1.01f, .009f, .014f), Stripe * memory);
                    Put(Part.Box, new float3(inner.x, hi - .002f, inner.y), a, new float3(chord * 1.01f, .009f, .014f), Stripe * memory);
                    Put(Part.Box, new float3(at.x, hi - .002f, at.y), a, new float3(chord * 1.01f, .009f, .008f), GateSteel * memory * .6f);
                }
            }
            if (li < 2 || band >= 3) return;
            // level 3: crenellated gatehouse tops with a team plate (no lintel: the opening read as a bridge with one)
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .014f + pierH + .02f;
                for (int c = 0; c < 4; c++)
                {
                    float cx = (c & 1) == 0 ? -1f : 1f, cz = (c & 2) == 0 ? -1f : 1f;
                    var m = at + Tan(a) * (cx * pierW * .44f) + Polar(a) * (cz * pierW * .44f);
                    Put(Part.Concrete, new float3(m.x, y, m.y), a, new float3(pierW * .26f, .036f, pierW * .26f), stone * .9f, Lift);
                }
            }
        }
    }
}
