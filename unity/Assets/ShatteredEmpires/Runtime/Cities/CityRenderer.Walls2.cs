using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// The city wall as a modern military perimeter (fb/defpass3, 2026-12-28; user: the defpass2 walls "don't look realistic
    /// enough and are too castle-y looking": no merlons, towers with castle tops or banners).
    /// <list type="bullet">
    /// <item><b>Level 1, earth-filled barrier:</b> a line of HESCO-style mesh cells (tan liner, dark steel mesh frame at every
    /// cell joint, the earth fill showing on top) with concertina wire along the top; sangars at the ends (a double cell with a
    /// sandbag parapet, a firing port and a tin roof on posts).</item>
    /// <item><b>Level 2, precast blast wall:</b> T-wall panels on their inverted-T feet with a visible joint between every
    /// panel, a lifting loop on each, rust runs and grime by panel, the team's paint on the top of every other panel (a dashed
    /// team line from above); concrete guard posts at the ends (firing ports, a flat roof with the team's roof panel and
    /// sandbags on its edge).</item>
    /// <item><b>Level 3, reinforced blast wall:</b> taller, thicker panels with concertina wire on top; steel guard towers at
    /// the ends (four legs, a cab with a window band, a team roof panel) and floodlights on poles.</item>
    /// <item><b>Gates:</b> reinforced columns with hazard striping (earth cells at level 1), the steel sliding leaves
    /// (CityRenderer.Gates.cs, unitexit), a guard booth on the inside with a team roof panel, a raised barrier arm, a lamp on
    /// each column from level 2, the jersey-block chicane on the approach.</item>
    /// <item><b>Damage in three steps:</b> chipped (soot, spalled and cracked panels, loops and wire gone in places, earth cells
    /// scuffed), breached (panels toppled outward with rebar at their feet, burst cells spilling their fill, guard-post roofs
    /// knocked askew), wrecked (most panels down or snapped off at stumps, the posts and towers thrown down).</item>
    /// </list>
    /// Composed into the cell like the old pieces (no per-frame work, about the same instance count). -perf-off walls2 draws
    /// the pre-defpass2 wall.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        static readonly float[] WallH2 = { .115f, .165f, .215f }, WallT2 = { .07f, .09f, .11f };
        static readonly float3 WallFooting = new float3(.40f, .39f, .36f), EarthBank = new float3(.33f, .29f, .23f);
        static readonly float3 HazardYellow = new float3(.86f, .66f, .12f), HazardDark = new float3(.12f, .12f, .11f), SlitDark = new float3(.07f, .07f, .07f);
        static readonly float3 WallSoot = new float3(.13f, .12f, .11f), LampWarm = new float3(1f, .78f, .42f);
        // fb/defpass3: the perimeter's materials
        static readonly float3 HescoLiner = new float3(.62f, .56f, .43f), HescoMesh = new float3(.27f, .27f, .25f), HescoFill = new float3(.45f, .38f, .28f);
        static readonly float3 WireSteel = new float3(.58f, .58f, .56f), PostSteel = new float3(.36f, .38f, .38f), TinRoof = new float3(.46f, .48f, .47f);
        static readonly float3 BagTan = new float3(.60f, .55f, .42f), PanelRust = new float3(.44f, .30f, .20f), BarrierRed = new float3(.72f, .16f, .12f);

        static bool Walls2 => !PerfFlags.OffWalls2;

        /// <summary>A wall piece's thickness at a level (the gate leaves slide clear of it).</summary>
        static float WallThick(int li) => Walls2 ? WallT2[li] : WallT[li];
        static float WallHigh(int li) => Walls2 ? WallH2[li] : WallH[li];
        /// <summary>A gate column's height and width at a level (WallGate, CityRenderer.Gates.cs GateLeaves).</summary>
        static float GatePierH(int li) => Walls2 ? (li == 0 ? .14f : li == 1 ? .2f : .25f) : (li == 0 ? .11f : li == 1 ? .16f : .25f);
        static float GatePierW(int li) => Walls2 ? (li == 0 ? .09f : li == 1 ? .1f : .12f) : (li == 0 ? .065f : li == 1 ? .085f : .125f);

        static quaternion Lean(float bearing, float outward, float roll = 0f)
            => math.mul(quaternion.RotateY(MapSpace.Yaw(bearing)), math.mul(quaternion.RotateX(outward), quaternion.RotateZ(roll)));

        /// <summary>Broken concrete heaped at a point: three tilted slabs across a span w, the biggest up to h tall.</summary>
        void Chunks(float2 at, float a, float w, float h, int seed, float memory)
        {
            for (int j = 0; j < 3; j++)
            {
                var p = at + Tan(a) * ((j - 1f) * w * .3f + (Hash(seed, j) - .5f) * w * .15f) + Polar(a) * ((Hash(seed, j + 3) - .5f) * .04f);
                float s = 1f - .25f * j;
                PutRot(Part.Concrete, new float3(p.x, Ground(p.x, p.y) - .006f, p.y), Lean(a + (Hash(seed, j + 6) - .5f) * 1.6f, (Hash(seed, j + 9) - .5f) * .9f, (Hash(seed, j + 12) - .5f) * .7f),
                    new float3(w * .38f * s, h * s, w * .26f * s), RubbleConcrete * memory * (.84f + .14f * Hash(seed, j + 15)));
            }
        }

        /// <summary>A finished wall piece (WallPiece hands over after its construction forms): earth cells, blast wall or
        /// reinforced blast wall by level, with its end posts.</summary>
        void WallPiece2(float2 origin, float r, float mid, float half, int level, int band, float3 stone, float3 team, int seed, int wallSite, float memory)
        {
            int li = level - 1;
            float h = WallH2[li], t = WallT2[li];
            bool brokenLo = BreachAt(wallSite, mid - half), brokenHi = BreachAt(wallSite, mid + half);
            if (level == 1) HescoRun(origin, r, mid, half, h, t, band, seed, brokenLo, brokenHi, memory);
            else BlastWallRun(origin, r, mid, half, li, h, t, band, stone, team, seed, brokenLo, brokenHi, memory);
            // the ends: a sangar (1), a concrete guard post (2), a steel guard tower with a floodlight (3)
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .014f;
                if (e < 0 ? brokenLo : brokenHi) { PostStump(at, a, y, li, stone, seed + e * 7, memory); continue; }
                if (level == 1) Sangar(at, a, y, band, seed + e * 31, memory, team);
                else if (level == 2) GuardPost(at, a, y, band, stone, team, seed + e * 31, memory);
                else GuardTower(origin, r, at, a, y, band, stone, team, seed + e * 31, memory);
            }
        }

        /// <summary>Level 1: earth-filled mesh cells in a line, concertina wire on top.</summary>
        void HescoRun(float2 origin, float r, float mid, float half, float h, float t, int band, int seed, bool brokenLo, bool brokenHi, float memory)
        {
            float cellH = h * .9f;
            int count = Mathf.Max(1, Mathf.CeilToInt(2f * half * r / .075f));
            float cw = 2f * half * r / count;
            var liner = HescoLiner * memory;
            for (int k = 0; k < count; k++)
            {
                float a = mid - half + (k + .5f) / count * 2f * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .01f;
                if (k == 0 && brokenLo || k == count - 1 && brokenHi)
                {
                    BrokenEnd(origin, r, a, k == 0 ? -1f : 1f, cw, cellH, t, y, liner, 0, seed + k * 13, memory);
                    continue;
                }
                // a burst cell (breached and wrecked): slumped to half height, its fill spilled out in front
                bool burst = band >= 2 && Hash(seed, k + 200) < (band == 2 ? .3f : .6f);
                float ch = cellH * (burst ? .45f + .15f * Hash(seed, k + 201) : 1f);
                float3 tone = liner * (.92f + .1f * Hash(seed, k + 202)) * (band >= 1 ? .95f : 1f);
                Put(Part.Box, new float3(at.x, y, at.y), a + (Hash(seed, k + 203) - .5f) * .03f, new float3(cw * .97f, ch, t), tone);
                Put(Part.Box, new float3(at.x, y + ch - .004f, at.y), a, new float3(cw * .9f, .006f, t * .9f), HescoFill * memory * (.9f + .1f * Hash(seed, k + 204)));
                // the steel mesh frame at the joint (outer face) and a mid strap
                var joint = origin + Polar(a - cw * .5f / r) * (r + t * .5f + .001f);
                Put(Part.Box, new float3(joint.x, y, joint.y), a, new float3(.006f, ch + .004f, .004f), HescoMesh * memory);
                var strap = origin + Polar(a) * (r + t * .5f + .001f);
                Put(Part.Box, new float3(strap.x, y + ch * .48f, strap.y), a, new float3(cw * .96f, .004f, .003f), HescoMesh * memory);
                if (burst)
                {
                    var spill = origin + Polar(a + (Hash(seed, k + 205) - .5f) * cw / r) * (r + t * .5f + .035f);
                    Put(Part.RubbleA, new float3(spill.x, Ground(spill.x, spill.y) - .006f, spill.y), a + Hash(seed, k + 206) * 6.28f, new float3(cw * 1.1f, .03f, .07f), HescoFill * memory * .95f);
                }
                // concertina along the top (some lost to the fighting)
                if (!burst && (k & 1) == 0 && !(band >= 1 && Hash(seed, k + 207) < .25f * band))
                {
                    float run = math.min(2, count - k) * cw;
                    var w = origin + Polar(a + (run - cw) * .5f / r) * r;
                    Put(Part.Wire, new float3(w.x, y + ch - .002f, w.y), a + (run - cw) * .5f / r, new float3(run * .98f, .045f, .05f), WireSteel * memory);
                }
                // chipped and worse: scorched liners
                if (band >= 1 && Hash(seed, k * 3 + 160) < .25f + .2f * band)
                {
                    var sf = origin + Polar(a) * (r + t * .5f + .002f);
                    Put(Part.Box, new float3(sf.x, y + ch * .2f, sf.y), a, new float3(cw * .8f, ch * (.4f + .3f * Hash(seed, k + 163)), .003f), math.lerp(WallSoot, liner, .35f));
                }
            }
            // trodden earth along the outer foot
            EarthFoot(origin, r + t * .5f + .03f, mid, half, seed, memory);
        }

        /// <summary>Levels 2 and 3: precast T-wall panels on inverted-T feet, a joint between every panel.</summary>
        void BlastWallRun(float2 origin, float r, float mid, float half, int li, float h, float t, int band, float3 stone, float3 team, int seed, bool brokenLo, bool brokenHi, float memory)
        {
            float pw = li == 2 ? .075f : .068f, stem = li == 2 ? .032f : .026f;
            int count = Mathf.Max(1, Mathf.CeilToInt(2f * half * r / pw));
            float cw = 2f * half * r / count;
            for (int k = 0; k < count; k++)
            {
                float a = mid - half + (k + .5f) / count * 2f * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                float3 face = stone * (.9f + .1f * Hash(seed, k + 50));
                if (k == 0 && brokenLo || k == count - 1 && brokenHi)
                {
                    BrokenEnd(origin, r, a, k == 0 ? -1f : 1f, cw, h, stem * 1.3f, y, face, li, seed + k * 13, memory);
                    continue;
                }
                // damage: toppled outward (breached, wrecked) or snapped off at a stump (wrecked)
                float roll = Hash(seed, k + 210);
                bool toppled = band >= 2 && roll < (band == 2 ? .28f : .5f);
                bool stump = !toppled && band >= 3 && roll < .75f;
                // the inverted-T foot (both sides), proud of the panel
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(cw * .965f, .02f + .004f * li, t), face * .92f, Lift);
                if (toppled)
                {
                    // the panel lying out on the field side, its foot left in the line with bars out of the break
                    var lay = origin + Polar(a + (Hash(seed, k + 211) - .5f) * .3f * cw / r) * (r + t * .3f);
                    PutRot(Part.Concrete, new float3(lay.x, Ground(lay.x, lay.y) - .004f, lay.y), Lean(a + (Hash(seed, k + 212) - .5f) * .5f, 1.45f + .1f * Hash(seed, k + 213)), new float3(cw * .92f, h * .95f, stem), face * .88f);
                    for (int s = 0; s < 2; s++)
                    {
                        var bar = at + Tan(a) * ((s - .5f) * cw * .4f);
                        PutRot(Part.Box, new float3(bar.x, y + .02f, bar.y), Lean(a, .6f + .5f * Hash(seed, k * 3 + s + 214)), new float3(.0035f, .03f + .01f * li, .0035f), RebarRust * memory);
                    }
                    if (Hash(seed, k + 215) < .5f) Chunks(at + Polar(a) * (t * .5f + .03f), a, cw * .8f, .025f + .01f * li, seed + k * 7 + 216, memory);
                    continue;
                }
                float sh = stump ? h * (.3f + .2f * Hash(seed, k + 217)) : h;
                // the stem: slightly tapered (a thicker lower half), its top bevel
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(cw * .94f, sh * .55f, stem * 1.18f), face, Lift);
                Put(Part.Concrete, new float3(at.x, y + sh * .55f, at.y), a, new float3(cw * .94f, sh * .45f, stem), face * .97f, Lift);
                if (stump)
                {
                    Put(Part.Box, new float3(at.x, y + sh - .002f, at.y), a, new float3(cw * .8f, .005f, stem * .9f), BreakFace * memory);
                    for (int s = 0; s < 2; s++)
                    {
                        var bar = at + Tan(a) * ((s - .5f) * cw * .4f);
                        PutRot(Part.Box, new float3(bar.x, y + sh - .004f, bar.y), Lean(a + (Hash(seed, k + 75 + s) - .5f) * 2.4f, .1f + .35f * Hash(seed, k + 70 + s)), new float3(.0035f, .035f + .012f * li, .0035f), RebarRust * memory);
                    }
                    if (Hash(seed, k + 218) < .6f) Chunks(origin + Polar(a) * (r + t * .5f + .04f), a, cw * .9f, .03f + .01f * li, seed + k * 7 + 32, memory);
                    continue;
                }
                // the top: every other panel carries the team's paint (a dashed team line along the wall from above), the
                // rest a lifting loop; a rust run down from the loop on some, grime at the foot
                bool painted = (k & 1) == 0 && !(band >= 1 && Hash(seed, k + 219) < .3f * band);
                if (painted) Put(Part.Box, new float3(at.x, y + sh - .001f, at.y), a, new float3(cw * .92f, .006f, stem + .002f), team, .12f);
                else if (!(band >= 1 && Hash(seed, k + 220) < .3f * band))
                    Put(Part.Box, new float3(at.x, y + sh, at.y), a, new float3(.012f, .009f, .004f), RebarRust * memory * .8f);
                var outF = origin + Polar(a) * (r + stem * .5f + .0012f);
                if (Hash(seed, k + 221) < .3f)
                    Put(Part.Box, new float3(outF.x + Tan(a).x * cw * .2f, y + sh * .55f, outF.y + Tan(a).y * cw * .2f), a, new float3(.005f, sh * .42f, .002f), PanelRust * memory);
                Put(Part.Box, new float3(outF.x, y + .02f, outF.y), a, new float3(cw * .93f, sh * .16f, .002f), Grime * memory);
                // level 3: concertina wire along the top
                if (li == 2 && (k % 3) == 0 && !(band >= 1 && Hash(seed, k + 222) < .3f * band))
                {
                    float run = math.min(3, count - k) * cw;
                    var w = origin + Polar(a + (run - cw) * .5f / r) * r;
                    Put(Part.Wire, new float3(w.x, y + sh + .002f, w.y), a + (run - cw) * .5f / r, new float3(run * .98f, .045f, .05f), WireSteel * memory);
                }
                // chipped and worse: soot up the outer face, spalled chips with bared rebar
                if (band >= 1 && Hash(seed, k * 3 + 160) < .3f + .2f * band)
                    Put(Part.Box, new float3(outF.x, y + sh * .25f, outF.y), a, new float3(cw * .85f, sh * (.45f + .3f * Hash(seed, k + 163)), .0025f), math.lerp(WallSoot, face, .3f) * memory);
                if (band >= 1 && Hash(seed, k * 5 + 170) < .25f + .2f * band)
                {
                    float py = sh * (.35f + .4f * Hash(seed, k + 172));
                    float pz = .016f + .008f * band;
                    Put(Part.Box, new float3(outF.x, y + py, outF.y), a, new float3(pz, pz * .7f, .004f), Spall * memory, SpallLift);
                    if (band >= 2) Put(Part.Box, new float3(outF.x, y + py + pz * .25f, outF.y), a, new float3(pz * 1.05f, .0035f, .005f), RebarRust * memory);
                }
            }
            EarthFoot(origin, r + t * .5f + .03f, mid, half, seed, memory);
        }

        /// <summary>Trodden earth along the outer foot of a run.</summary>
        void EarthFoot(float2 origin, float rr, float mid, float half, int seed, float memory)
        {
            int n = Mathf.Max(1, Mathf.CeilToInt(2f * half * rr / .2f));
            float chord = 2f * half * rr / n;
            for (int k = 0; k < n; k++)
            {
                float a = mid - half + (k + .5f) / n * 2f * half;
                var p = origin + Polar(a) * rr;
                if (OverWater(p)) continue;
                Put(Part.Box, new float3(p.x, Ground(p.x, p.y) - .007f, p.y), a, new float3(chord * 1.01f, .011f, .07f), EarthBank * memory * (.9f + .1f * Hash(seed, k + 51)));
            }
        }

        /// <summary>The stump of an end post at a breach.</summary>
        void PostStump(float2 at, float a, float y, int li, float3 stone, int seed, float memory)
        {
            float w = .1f + .02f * li, hs = .05f + .02f * li;
            Put(Part.Concrete, new float3(at.x, y, at.y), a + .08f, new float3(w, hs, w * .9f), (li == 0 ? HescoLiner : stone) * memory * .9f, Lift);
            Put(Part.Box, new float3(at.x, y + hs - .002f, at.y), a + .08f, new float3(w * .8f, .005f, w * .75f), (li == 0 ? HescoFill : BreakFace) * memory);
            for (int s = 0; s < 3; s++)
            {
                var bar = at + Tan(a) * ((s - 1f) * w * .25f);
                PutRot(Part.Box, new float3(bar.x, y + hs - .004f, bar.y), Lean(a + (Hash(seed, s + 120) - .5f) * 2.6f, .15f + .45f * Hash(seed, s + 130)), new float3(.0035f, .04f, .0035f), RebarRust * memory);
            }
            Chunks(at + Polar(a) * .07f, a, w * 1.2f, .03f, seed + 228, memory);
        }

        /// <summary>Level 1 end: a sangar of earth cells, a sandbag parapet with a firing port, a tin roof on posts.</summary>
        void Sangar(float2 at, float a, float y, int band, int seed, float memory, float3 team)
        {
            float w = .13f, hh = .12f;
            var liner = HescoLiner * memory;
            Put(Part.Box, new float3(at.x, y, at.y), a, new float3(w, hh, w), liner * .96f);
            Put(Part.Box, new float3(at.x, y + hh - .004f, at.y), a, new float3(w * .92f, .006f, w * .92f), HescoFill * memory);
            for (int s = -1; s <= 1; s += 2)
            {
                var f = at + Tan(a) * (s * w * .5f + s * .001f);
                Put(Part.Box, new float3(f.x, y, f.y), a, new float3(.004f, hh + .003f, w * .98f), HescoMesh * memory);
            }
            // the sandbag parapet round three sides, a port in the front
            for (int s = 0; s < 4; s++)
            {
                if (s == 2) continue;   // the rear (inside) is open
                float sa = a + s * math.PI * .5f;
                var p = at + Polar(sa) * (w * .42f);
                bool port = s == 0;
                Put(Part.Box, new float3(p.x, y + hh, p.y), sa, new float3(w * .9f, .028f, .022f), BagTan * memory * (.94f + .08f * Hash(seed, s)));
                if (!port) Put(Part.Box, new float3(p.x, y + hh + .028f, p.y), sa, new float3(w * .85f, .022f, .02f), BagTan * memory * .92f);
                else
                {
                    var pf = at + Polar(sa) * (w * .42f + .011f);
                    Put(Part.Box, new float3(pf.x, y + hh + .03f, pf.y), sa, new float3(w * .3f, .016f, .002f), SlitDark * memory);
                }
            }
            if (band >= 2) { Chunks(at + Polar(a) * .1f, a, .1f, .03f, seed + 9, memory); return; }
            // the tin roof on four posts, the team's square painted on it
            for (int c = 0; c < 4; c++)
            {
                var p = at + Polar(a + math.PI * .25f + c * math.PI * .5f) * (w * .5f);
                Put(Part.Box, new float3(p.x, y + hh, p.y), a, new float3(.006f, .07f, .006f), PostSteel * memory);
            }
            Put(Part.Box, new float3(at.x, y + hh + .07f, at.y), a + .04f, new float3(w * 1.12f, .006f, w * 1.1f), TinRoof * memory);
            Put(Part.Box, new float3(at.x, y + hh + .076f, at.y), a + .04f, new float3(w * .5f, .002f, w * .5f), team, .12f);
        }

        /// <summary>Level 2 end: a concrete guard post: firing ports on three faces, a flat roof with the team panel, bags on its edge.</summary>
        void GuardPost(float2 at, float a, float y, int band, float3 stone, float3 team, int seed, float memory)
        {
            float w = .135f, hh = .19f;
            bool down = band >= 3 && Hash(seed, 1) < .6f;
            float body = hh * (down ? .5f : 1f);
            Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(w * 1.18f, .03f, w * 1.18f), WallFooting * memory, Lift);
            Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(w, body, w), stone * .95f, Lift);
            for (int s = 0; s < 4; s++)
            {
                if (s == 2) continue;
                float sa = a + s * math.PI * .5f;
                var f = at + Polar(sa) * (w * .5f + .0015f);
                Put(Part.Box, new float3(f.x, y + body * .66f, f.y), sa, new float3(w * .5f, .018f, .003f), SlitDark * memory);
                Put(Part.Box, new float3(f.x, y + body * .66f + .018f, f.y), sa, new float3(w * .6f, .006f, .012f), stone * .85f, Lift);   // its hood
            }
            var door = at + Polar(a + math.PI) * (w * .5f + .0015f);
            Put(Part.Box, new float3(door.x, y, door.y), a + math.PI, new float3(.04f, .07f, .003f), GateSteel * memory * .7f);
            if (down) { Put(Part.Box, new float3(at.x, y + body - .002f, at.y), a, new float3(w * .85f, .005f, w * .85f), BreakFace * memory); Chunks(at + Polar(a) * .12f, a, .14f, .04f, seed + 5, memory); return; }
            // the roof slab (knocked askew when breached), the team panel, sandbags along its front edge, a lamp
            if (band == 2) PutRot(Part.Concrete, new float3(at.x, y + body, at.y), Lean(a + .3f, .18f, .12f), new float3(w * 1.2f, .022f, w * 1.2f), stone * .85f);
            else
            {
                Put(Part.Concrete, new float3(at.x, y + body, at.y), a, new float3(w * 1.2f, .022f, w * 1.2f), stone * .88f, Lift);
                Put(Part.Box, new float3(at.x, y + body + .022f, at.y), a, new float3(w * .62f, .003f, w * .62f), team, .12f);
                var bag = at + Polar(a) * (w * .48f);
                Put(Part.Box, new float3(bag.x, y + body + .022f, bag.y), a, new float3(w * 1.05f, .02f, .022f), BagTan * memory);
                var lamp = at + Polar(a) * (w * .62f);
                Put(Part.Box, new float3(lamp.x, y + body + .01f, lamp.y), a, new float3(.016f, .012f, .012f), LampWarm * memory, band >= 1 ? 0f : .6f);
            }
            if (band >= 1) { var sf = at + Polar(a) * (w * .5f + .002f); Put(Part.Box, new float3(sf.x, y + body * .2f, sf.y), a, new float3(w * .8f, body * .5f, .003f), math.lerp(WallSoot, stone, .3f) * memory); }
        }

        /// <summary>Level 3 end: a steel guard tower on four legs, a cab with a window band and the team roof panel, a floodlight pole.</summary>
        void GuardTower(float2 origin, float r, float2 at, float a, float y, int band, float3 stone, float3 team, int seed, float memory)
        {
            float w = .13f, legs = .2f, cab = .075f;
            Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(w * 1.25f, .03f, w * 1.25f), WallFooting * memory, Lift);
            var steel = PostSteel * memory;
            bool down = band >= 3 && Hash(seed, 1) < .6f;
            if (down)
            {
                // thrown down: the cab lying beside the footing, a leg standing
                var fall = origin + Polar(a + .7f * w / r) * (r + w * 1.1f);
                PutRot(Part.Box, new float3(fall.x, Ground(fall.x, fall.y) - .006f, fall.y), Lean(a + .6f, 1.2f, .3f), new float3(w, cab, w), steel * .8f);
                Put(Part.Box, new float3(at.x, y, at.y), a, new float3(.01f, legs * .6f, .01f), steel);
                Chunks(at + Polar(a) * .08f, a, .14f, .035f, seed + 228, memory);
                return;
            }
            for (int c = 0; c < 4; c++)
            {
                var p = at + Polar(a + math.PI * .25f + c * math.PI * .5f) * (w * .42f);
                Put(Part.Box, new float3(p.x, y, p.y), a, new float3(.011f, legs, .011f), steel);
            }
            Put(Part.Box, new float3(at.x, y + legs * .45f, at.y), a, new float3(w * .62f, .006f, w * .62f), steel * .9f);   // the brace deck
            // the cab: walls of steel plate, a dark window band all round, a sandbagged sill on the field side
            float cy = y + legs;
            Put(Part.Box, new float3(at.x, cy, at.y), a + (band == 2 ? .12f : 0f), new float3(w, cab, w), stone * .82f, Lift);
            Put(Part.Box, new float3(at.x, cy + cab * .45f, at.y), a, new float3(w * 1.01f, cab * .32f, w * 1.01f), SlitDark * memory);
            var sill = at + Polar(a) * (w * .5f + .012f);
            Put(Part.Box, new float3(sill.x, cy, sill.y), a, new float3(w * .95f, .022f, .022f), BagTan * memory);
            // the roof: an overhanging slab, the team panel, a floodlight on the field side
            Put(Part.Box, new float3(at.x, cy + cab, at.y), a, new float3(w * 1.22f, .012f, w * 1.22f), TinRoof * memory);
            if (band < 2) Put(Part.Box, new float3(at.x, cy + cab + .012f, at.y), a, new float3(w * .66f, .003f, w * .66f), team, .12f);
            var lamp = at + Polar(a) * (w * .52f);
            Put(Part.Box, new float3(lamp.x, cy + cab + .012f, lamp.y), a, new float3(.022f, .016f, .014f), LampWarm * memory, band >= 1 ? 0f : .8f);
            // a floodlight pole on the inside
            var pole = origin + Polar(a) * (r - .12f);
            if (!OverWater(pole))
            {
                float py = Ground(pole.x, pole.y) - .01f;
                Put(Part.Box, new float3(pole.x, py, pole.y), a, new float3(.008f, .3f, .008f), steel);
                Put(Part.Box, new float3(pole.x, py + .3f, pole.y), a, new float3(.05f, .016f, .02f), steel * .9f);
                Put(Part.Box, new float3(pole.x, py + .296f, pole.y), a, new float3(.044f, .006f, .016f), LampWarm * memory, band >= 2 ? 0f : .9f);
            }
            if (band >= 1) { var sf = at + Polar(a) * (w * .5f + .002f); Put(Part.Box, new float3(sf.x, cy, sf.y), a, new float3(w * .7f, cab * .6f, .003f), math.lerp(WallSoot, stone, .3f) * memory); }
        }

        /// <summary>A gate (WallGate hands over): reinforced columns with hazard striping, a guard booth, a raised barrier arm,
        /// lamps and the chicane. The sliding leaves are CityRenderer.Gates.cs.</summary>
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
                float ph = pierH * (band >= 3 ? .6f : 1f);
                var mouthDir = -e;
                var mouth = origin + Polar(a + mouthDir * (pierW * .5f + .002f) / r) * r;
                if (li == 0)
                {
                    // earth cells stacked two high, a hazard board on the mouth face
                    Put(Part.Box, new float3(at.x, y, at.y), a, new float3(pierW, ph, pierW * 1.1f), HescoLiner * memory * .97f);
                    Put(Part.Box, new float3(at.x, y + ph * .5f, at.y), a, new float3(pierW * 1.01f, .004f, pierW * 1.11f), HescoMesh * memory);
                    Put(Part.Box, new float3(at.x, y + ph - .004f, at.y), a, new float3(pierW * .92f, .006f, pierW), HescoFill * memory);
                }
                else
                {
                    Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(pierW * 1.25f, .035f, pierW * 1.3f), footing, Lift);
                    Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(pierW, ph, pierW), stone * .95f, Lift);
                    Put(Part.Concrete, new float3(at.x, y + ph, at.y), a, new float3(pierW * 1.06f, .014f, pierW * 1.06f), team, .1f);   // a painted cap
                }
                // hazard striping down the mouth face, alternating yellow and black
                int stripes = li == 0 ? 4 : 6;
                for (int s = 0; s < stripes; s++)
                    Put(Part.Box, new float3(mouth.x, y + .02f + s * ph * .8f / stripes, mouth.y), a, new float3(.004f, ph * .8f / stripes, pierW * .72f), (s & 1) == 0 ? HazardYellow * memory : HazardDark * memory, (s & 1) == 0 ? .12f : 0f);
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
                // a lamp on each column from level 2
                if (li >= 1 && band < 3)
                {
                    var lamp = origin + Polar(a + mouthDir * (pierW * .3f) / r) * (r + pierW * .3f);
                    Put(Part.Box, new float3(lamp.x, y + ph + .014f, lamp.y), a, new float3(.018f, .014f, .018f), LampWarm * memory, band >= 2 ? 0f : .75f);
                }
                // the chicane: two angled jersey blocks out on the approach, clear of the mouth
                for (int j = 0; j < 2; j++)
                {
                    float off = (pierW * (.2f + .9f * j)) / r;
                    var blk = origin + Polar(a + e * off) * (r + .17f + .1f * j);
                    if (OverWater(blk)) continue;
                    float gy = Ground(blk.x, blk.y) - .01f, by = .045f + .008f * li;
                    float ba = a + e * (.55f + .15f * j);
                    Put(Part.Concrete, new float3(blk.x, gy, blk.y), ba, new float3(.11f, .016f, .04f), BarrierConcrete * memory * .92f, Lift);
                    Put(Part.Concrete, new float3(blk.x, gy + .016f, blk.y), ba, new float3(.108f, by - .016f, .022f), BarrierConcrete * memory * .97f, Lift);
                    Put(Part.Box, new float3(blk.x, gy + by * .55f, blk.y), ba, new float3(.04f, .012f, .0235f), HazardYellow * memory * .9f, .08f);
                }
                if (band >= 1)
                {
                    var outF = origin + Polar(a) * (r + pierW * .5f + .003f);
                    Put(Part.Box, new float3(outF.x, y + ph * .1f, outF.y), a, new float3(pierW * .9f, ph * (.3f + .2f * band), .004f), math.lerp(WallSoot, stone, .3f) * memory);
                    if (band >= 2) Chunks(origin + Polar(a + e * (pierW * .6f) / r) * (r + pierW * .7f), a, pierW * 1.1f, .03f + .01f * li, seed + e * 5 + 210, memory);
                }
            }
            // the guard booth on the inside beside the low-bearing column, the barrier arm raised on the other
            if (band < 3)
            {
                float ba = mid - half - (GatePierW(li) * .5f + .07f) / r;
                var booth = origin + Polar(ba) * (r - WallT2[li] * .5f - .07f);
                if (!OverWater(booth))
                {
                    float by = Ground(booth.x, booth.y) - .008f, bw = .085f, bh = .085f;
                    Put(Part.Concrete, new float3(booth.x, by, booth.y), ba, new float3(bw, bh, bw), stone * .92f, Lift);
                    Put(Part.Box, new float3(booth.x, by + bh * .52f, booth.y), ba, new float3(bw * 1.01f, bh * .3f, bw * 1.01f), SlitDark * memory);
                    Put(Part.Box, new float3(booth.x, by + bh, booth.y), ba, new float3(bw * 1.25f, .01f, bw * 1.25f), TinRoof * memory);
                    Put(Part.Box, new float3(booth.x, by + bh + .01f, booth.y), ba, new float3(bw * .62f, .003f, bw * .62f), team, .12f);
                }
                float aa = mid + half + (GatePierW(li) * .5f + .02f) / r;
                var post = origin + Polar(aa) * (r - WallT2[li] * .5f - .05f);
                if (!OverWater(post))
                {
                    float py = Ground(post.x, post.y) - .008f;
                    Put(Part.Box, new float3(post.x, py, post.y), aa, new float3(.022f, .05f, .022f), HazardYellow * memory * .9f);
                    // the arm, raised: pivoting at the post's top, red and white
                    var up = math.mul(quaternion.RotateY(MapSpace.Yaw(aa)), quaternion.RotateZ(-.35f));
                    PutRot(Part.Box, new float3(post.x, py + .045f, post.y), up, new float3(.007f, .2f, .007f), White * memory * .9f);
                    PutRot(Part.Box, new float3(post.x, py + .045f, post.y), up, new float3(.0075f, .07f, .0075f), BarrierRed * memory);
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
        }
    }
}
