using SE.Core.Protocol;
using SE.Runtime.Rendering;
using SE.Core.World;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/citywalls (2026-12-23, user: "Have the walls around the cities be tied to building up the city perimeter and
    /// actually have it block hostiles"): a city wall piece (server city_wall / city_gate, cityWalls.js) drawn along its
    /// own arc (econ <c>wl</c>: the ring's centre and radius, the piece's bearing and half-span), so what stands on screen is
    /// what the server blocks with.
    /// fb/citywalls2 (user: "The sandbag wall shouldn't be a thing. Only concrete and when they're destroyed they should
    /// leave some rubble"): every level is cast concrete, rising in height and thickness with the level, with pilasters at
    /// level 1, square towers at the piece ends from level 2 and tall towers with a parapet and gatehouses at level 3. A
    /// gate is an opening between two concrete piers (framed steel leaves swung open, a sill with painted lines across the mouth, crenellated gatehouse piers at level 3). A piece
    /// under construction shows its concrete forms: plywood shuttering with rebar standing out of it, the poured wall rising
    /// inside with the work. Damage cracks the faces, then knocks chunks out of the top with debris at the foot. A destroyed
    /// piece leaves a heap of broken slabs, rebar and dust in its gap (<see cref="WallRubble"/>, from the site's
    /// <c>wallRubble</c>), which stays passable and goes when the piece is mended.
    /// The pieces replace the old decorative ring (BasePerimeter), so no perimeter means no wall.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        // per level 1..3: wall height, thickness, end-tower height and width
        static readonly float[] WallH = { .085f, .13f, .175f }, WallT = { .055f, .075f, .095f };
        static readonly float[] TowerH = { 0f, .18f, .25f }, TowerW = { 0f, .10f, .135f };
        static readonly float3 Formwork = new float3(.62f, .50f, .34f), Rebar = new float3(.30f, .22f, .18f), WallCrack = new float3(.20f, .20f, .19f);
        static readonly float3 RubbleConcrete = new float3(.58f, .56f, .52f);
        // fb/citywalls3: rust on bared rebar, the fresh grey of spalled concrete, base grime, form-tie holes, gate steel
        static readonly float3 RebarRust = new float3(.38f, .23f, .13f), Spall = new float3(.84f, .82f, .76f), Grime = new float3(.30f, .29f, .26f);
        // fb/citywalls4: a little self-light on the wall's concrete, so a backlit face reads as grey concrete and not black
        // (scaled by _SE_CityPower like every emission; walls are lit faces, not windows, so keep it small)
        const float Lift = .1f, SpallLift = .14f;
        static readonly float3 TieHole = new float3(.16f, .16f, .15f), GateSteel = new float3(.43f, .45f, .46f), Sill = new float3(.50f, .49f, .46f), Stripe = new float3(.78f, .62f, .16f);

        /// <summary>The tangent (along the ring) at bearing a.</summary>
        static float2 Tan(float a) => Polar(a + math.PI * .5f);

        /// <summary>A key of a site's wall rubble (CityRenderer.Action's dirty test, the base cache signature).</summary>
        static int RubbleSig(in ObjectiveSite s)
        {
            var a = s.WallRubble;
            if (a == null) return 0;
            int h = a.Length * 7919 + Mathf.RoundToInt(s.WallR * 1000f);
            for (int i = 0; i < a.Length; i++) h = h * 31 + Mathf.RoundToInt(a[i] * 1000f);
            return h;
        }

        void WallPiece(in BuildingRecord b)
        {
            if (b.Id >= 0) DamageEmitters.Remove(b.Id);
            Stacks.Remove(b.Id);
            composing = b.Id;
            float memory = b.Memory ? .6f : 1f;
            int band = StructureStore.DamageBand(b.Hp);
            float dmg = band == 0 ? 1f : band == 1 ? .96f : band == 2 ? .91f : .85f;
            var origin = new float2(world.Grid.NearX(b.WallCx, b.X), b.WallCz);
            float r = b.WallRadius, half = b.WallHalf, mid = b.WallAngle;
            if (r <= 0 || half <= 0) return;
            int level = Mathf.Clamp(b.Level, 1, 3), li = level - 1;
            var civ = CivColor(b.Owner).xyz;
            float3 stone = BarrierConcrete * memory * dmg * 1.18f;   // fb/citywalls3: a touch lighter, so shaded faces still read as concrete
            var team = math.lerp(civ, new float3(.5f, .5f, .47f), .25f) * memory;
            bool gate = b.Type == "city_gate";
            int seed = DistrictPlanner.StableHash(Seed, b.Id, b.Tile);
            float h = WallH[li], t = WallT[li];
            // the authored wall (CityRenderer.Walls2.cs), its forms and gates too; below is the box wall it replaced, kept for
            // -perf-off walls2 and for a build without the Wall_* models
            if (Walls2) { WallModules(b, origin, r, mid, half, level, band, gate, civ, memory, memory * dmg, seed); return; }

            if (!b.Done)
            {
                // the forms: a gravel strip, plywood shuttering both sides with rebar standing out, the poured wall rising
                // inside it with the work (a gate: its two piers' forms)
                float laid = Mathf.Clamp01(b.Progress / 100f);
                int n = Mathf.Max(2, Mathf.CeilToInt(2f * half * r / .12f));
                float chord = 2f * half * r / n;
                for (int k = 0; k < n; k++)
                {
                    if (gate && k > 0 && k < n - 1) continue;
                    float a = mid - half + (k + .5f) / n * 2f * half;
                    var at = origin + Polar(a) * r;
                    if (OverWater(at)) continue;
                    float y = Ground(at.x, at.y) - .008f;
                    Put(Part.Box, new float3(at.x, y, at.y), a, new float3(chord * 1.02f, .006f, t + .07f), Gravel * memory);
                    float pour = h * (.15f + .85f * laid) * (gate ? 1.2f : 1f);
                    Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(chord * .98f, pour, t), stone * .95f);
                    float formH = math.min(h * 1.1f, pour + .03f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        var face = origin + Polar(a) * (r + s * (t * .5f + .006f));
                        Put(Part.Box, new float3(face.x, y, face.y), a, new float3(chord * .96f, formH, .008f), Formwork * memory * (.92f + .08f * Hash(seed, k * 2 + s)));
                    }
                    // rebar above the pour, two bars a section
                    for (int s = 0; s < 2; s++)
                    {
                        var bar = origin + Polar(a + (s - .5f) * chord * .5f / r) * (r + (s - .5f) * t * .4f);
                        Put(Part.Box, new float3(bar.x, y + pour, bar.y), a, new float3(.005f, .035f, .005f), Rebar * memory);
                    }
                }
                return;
            }

            if (gate) { WallGate(origin, r, mid, half, li, stone, team, memory); return; }

            float step = level == 3 ? .25f : .16f;
            int count = Mathf.Max(1, Mathf.CeilToInt(2f * half * r / step));
            float chordW = 2f * half * r / count;
            // fb/fxweak: an end that meets a breach is broken off (BrokenEnd), not a clean panel and tower
            bool brokenLo = BreachAt(b.WallSite, mid - half), brokenHi = BreachAt(b.WallSite, mid + half);
            for (int k = 0; k < count; k++)
            {
                float a = mid - half + (k + .5f) / count * 2f * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .01f;
                // fb/citywalls3: the panels in the towers' tone (they read darker and plainer before)
                float tone = .95f + .05f * Hash(seed, k + 50);
                float3 face = stone * tone;
                if (k == 0 && brokenLo || k == count - 1 && brokenHi)
                {
                    BrokenEnd(origin, r, a, k == 0 ? -1f : 1f, chordW, h, t, y, face, li, seed + k * 13, memory);
                    continue;
                }
                // heavy damage: chunks knocked out of the top with a stepped, broken edge, debris and bared rebar
                float bite = band >= 2 && Hash(seed, k) < (band == 2 ? .3f : .5f) ? (band == 2 ? .4f : .65f) * (.7f + .3f * Hash(seed, k + 9)) : 0f;
                float sh = h * (1f - bite);
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(chordW * .985f, sh, t), face, Lift);
                if (bite == 0f)
                {
                    // the cap: a coping proud of both faces, a dark drip line under it
                    Put(Part.Concrete, new float3(at.x, y + sh, at.y), a, new float3(chordW * .99f, .013f, t + .018f), face * 1.04f, Lift);
                    Put(Part.Box, new float3(at.x, y + sh - .004f, at.y), a, new float3(chordW * .99f, .004f, t + .006f), face * .55f);
                    if (level == 3 && k % 2 == 0)   // a parapet: low merlons on the coping
                        Put(Part.Concrete, new float3(at.x, y + sh + .013f, at.y), a, new float3(chordW * .5f, .024f, t * .6f), face * .97f, Lift);
                }
                else
                {
                    // the broken edge: a stub of the lost top left standing on one side, rebar bared above the break
                    float side = Hash(seed, k + 34) < .5f ? -1f : 1f;
                    var stub = at + Tan(a) * (side * chordW * .3f);
                    Put(Part.Concrete, new float3(stub.x, y + sh, stub.y), a + .05f, new float3(chordW * .35f, (h - sh) * .55f, t * .92f), face * .97f, Lift);
                    Put(Part.Box, new float3(at.x, y + sh - .002f, at.y), a, new float3(chordW * .6f, .006f, t * .8f), BreakFace * memory);   // fb/fxweak: dusty broken concrete, not the glaring spall white
                    for (int s = 0; s < 4; s++)
                    {
                        var bar = at + Tan(a) * ((s - 1.5f) * chordW * .17f) + Polar(a) * ((s % 2 == 0 ? .25f : -.25f) * t);
                        var lean = math.mul(quaternion.RotateY(MapSpace.Yaw(a) + (Hash(seed, k + 75 + s) - .5f) * 2.4f), quaternion.RotateX(.08f + .3f * Hash(seed, k + 70 + s)));
                        PutRot(Part.Box, new float3(bar.x, y + sh - .004f, bar.y), lean, new float3(.0035f, .03f + .012f * li + .012f * Hash(seed, k + 80 + s), .0035f), RebarRust * memory);
                    }
                    var foot = origin + Polar(a + (Hash(seed, k + 30) - .5f) * chordW / r) * (r + (Hash(seed, k + 31) < .5f ? 1 : -1) * (t * .5f + .03f));
                    Put(Hash(seed, k + 32) < .5f ? Part.CollapseB : Part.RubbleC, new float3(foot.x, Ground(foot.x, foot.y) - .008f, foot.y), a + Hash(seed, k + 33) * 3f,
                        new float3(chordW * .7f, .035f + .02f * li, .08f), RubbleConcrete * memory);
                }
                // the panel joint: a dark recessed seam through the wall at the panel's start
                if (k > 0)
                {
                    var joint = origin + Polar(mid - half + (float)k / count * 2f * half) * r;
                    Put(Part.Box, new float3(joint.x, y, joint.y), a, new float3(.007f, math.min(sh, h) + .002f, t + .004f), face * .5f);
                    if (level == 1) Put(Part.Concrete, new float3(joint.x, y, joint.y), a, new float3(.02f, sh + .008f, t + .014f), face * .96f, Lift);   // a pilaster
                }
                for (int s = -1; s <= 1; s += 2)
                {
                    float off = r + s * (t * .5f + .0015f);
                    var fc = origin + Polar(a) * off;
                    // grime: a dark wash up the foot of each face
                    Put(Part.Box, new float3(fc.x, y, fc.y), a, new float3(chordW * .985f, sh * .24f, .003f), Grime * memory);
                    // form-tie holes: two columns, one row at level 1, two above
                    for (int row = 0; row < (level == 1 ? 1 : 2); row++)
                        for (int col = -1; col <= 1; col += 2)
                        {
                            float hy = level == 1 ? .55f : row == 0 ? .38f : .74f;
                            if (hy * h > sh - .01f) continue;
                            var hole = origin + Polar(a) * (off + s * .0005f) + Tan(a) * (col * chordW * .28f);
                            Put(Part.Box, new float3(hole.x, y + hy * h, hole.y), a, new float3(.005f, .005f, .003f), math.lerp(TieHole * memory, face, .35f));
                        }
                    // damage you can read: stepped cracks down the face, spalled patches with the rebar showing
                    if (band >= 1 && Hash(seed, k * 3 + s + 60) < .45f + .2f * band)
                    {
                        float cx = (Hash(seed, k + 61 + s) - .5f) * chordW * .5f, cy = sh * (.85f - .1f * Hash(seed, k + 62));
                        float drift = (Hash(seed, k + 63 + s) < .5f ? -1f : 1f) * chordW * .035f;
                        for (int seg = 0; seg < 6 && cy > .01f; seg++)
                        {
                            float len = sh * (.07f + .06f * Hash(seed, k * 7 + seg + 64 + s)), dx = drift + (Hash(seed, k * 7 + seg + 80 + s) - .5f) * chordW * .05f;
                            var v = origin + Polar(a) * (off + s * .001f) + Tan(a) * cx;
                            Put(Part.Box, new float3(v.x, y + math.max(0f, cy - len), v.y), a, new float3(.005f, math.min(len, cy), .003f), math.lerp(WallCrack * memory, face, .3f));
                            cy -= len;
                            var hz = origin + Polar(a) * (off + s * .001f) + Tan(a) * (cx + dx * .5f);
                            Put(Part.Box, new float3(hz.x, y + math.max(0f, cy), hz.y), a, new float3(math.abs(dx) + .0055f, .0055f, .003f), math.lerp(WallCrack * memory, face, .3f));
                            cx += dx;
                        }
                    }
                    if (band >= 1 && Hash(seed, k * 5 + s + 90) < .2f + .2f * band)
                    {
                        float px = (Hash(seed, k + 91 + s) - .5f) * chordW * .6f, py = sh * (.25f + .45f * Hash(seed, k + 92 + s));
                        var sp = origin + Polar(a) * (off + s * .001f) + Tan(a) * px;
                        // an irregular spall: three offset chips of rough, fresh grey, a bared bar across it when deep
                        float pw = .016f + .01f * Hash(seed, k + 93 + s) + .004f * band;
                        var sp2 = sp + Tan(a) * ((Hash(seed, k + 94 + s) - .5f) * pw);
                        var sp3 = sp - Tan(a) * ((Hash(seed, k + 95 + s) - .3f) * pw * .8f);
                        Put(Part.Box, new float3(sp.x, y + py, sp.y), a, new float3(pw, pw * .6f, .0045f), Spall * memory, SpallLift);
                        Put(Part.Box, new float3(sp2.x, y + py + pw * .3f, sp2.y), a, new float3(pw * .65f, pw * .55f, .0045f), Spall * memory * .95f, SpallLift);
                        Put(Part.Box, new float3(sp3.x, y + py - pw * .2f, sp3.y), a, new float3(pw * .5f, pw * .4f, .0042f), Spall * memory * .9f, SpallLift);
                        if (band >= 2)
                            Put(Part.Box, new float3(sp.x, y + py + pw * .25f, sp.y), a, new float3(pw * 1.05f, .0035f, .0055f), RebarRust * memory);
                    }
                }
            }
            // the ends: a concrete post at level 1, a square tower from level 2 (taller, capped and crenellated at 3)
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                // fb/fxweak: the tower or post at a breach went with the gap: a shattered stump with its rebar standing
                if (e < 0 ? brokenLo : brokenHi)
                {
                    float sw = level == 1 ? .05f : TowerW[li], stump = (level == 1 ? h + .015f : TowerH[li]) * .38f;
                    Put(Part.Concrete, new float3(at.x, y, at.y), a + .08f, new float3(sw * .92f, stump, sw * .9f), stone * .9f, Lift);
                    Put(Part.Box, new float3(at.x, y + stump - .002f, at.y), a + .08f, new float3(sw * .8f, .005f, sw * .78f), BreakFace * memory);
                    for (int s = 0; s < 4; s++)
                    {
                        var bar = at + Tan(a) * ((s - 1.5f) * sw * .25f) + Polar(a) * ((s % 2 == 0 ? .25f : -.25f) * sw);
                        var lean = math.mul(quaternion.RotateY(MapSpace.Yaw(a) + (Hash(seed, e * 7 + s + 120) - .5f) * 2.6f), quaternion.RotateX(.15f + .45f * Hash(seed, e * 7 + s + 130)));
                        PutRot(Part.Box, new float3(bar.x, y + stump - .004f, bar.y), lean, new float3(.0035f, .04f + .015f * li, .0035f), RebarRust * memory);
                    }
                    continue;
                }
                if (level == 1) { Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(.05f, h + .015f, t + .02f), stone * .92f, Lift); continue; }
                float th = TowerH[li] * (band >= 3 ? .7f : 1f), tw = TowerW[li];
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(tw, th, tw), stone * .95f, Lift);
                Put(Part.Concrete, new float3(at.x, y + th, at.y), a, new float3(tw * 1.12f, .016f, tw * 1.12f), stone * .84f, Lift);
                if (level == 3)
                {
                    for (int m = 0; m < 4; m++)
                    {
                        var c = at + Polar(a + m * math.PI * .5f + math.PI * .25f) * tw * .42f;
                        Put(Part.Concrete, new float3(c.x, y + th + .016f, c.y), a, new float3(tw * .22f, .024f, tw * .22f), stone * .88f, Lift);
                    }
                    Put(Part.Box, new float3(at.x, y + th + .016f, at.y), a, new float3(.026f, .026f, .026f), team, .5f);
                }
                else Put(Part.Box, new float3(at.x, y + th + .016f, at.y), a, new float3(.02f, .02f, .02f), team, .3f);
            }
        }

        static readonly float3 BreachSoot = new float3(.11f, .10f, .09f);
        // a fresh break in a blown wall: rough, dusty grey (the clean spall white with its lift glared at combat zoom)
        static readonly float3 BreakFace = new float3(.56f, .54f, .5f);

        static float AngleOff(float a, float b)
        {
            float d = (b - a) % (2f * math.PI);
            return d > math.PI ? d - 2f * math.PI : d < -math.PI ? d + 2f * math.PI : d;
        }

        /// <summary>fb/fxweak: the chunks holding the wall ends at each of a site's gaps, so their broken ends are drawn.</summary>
        void DirtyBreaches(in ObjectiveSite s)
        {
            var arcs = s.WallRubble;
            if (PerfFlags.OffFxWeak || arcs == null || s.WallR <= 0) return;
            for (int i = 0; i + 1 < arcs.Length; i += 2)
                for (int e = -1; e <= 1; e += 2)
                    for (float d = -.12f; d <= .121f; d += .12f)
                    {
                        float a = arcs[i] + e * (arcs[i + 1] + d);
                        float x = s.X + math.sin(a) * s.WallR, z = s.Z + math.cos(a) * s.WallR;
                        int t = world.Grid.TileAt(x, z);
                        if (t >= 0 && t < world.Grid.N) dirty.Add(world.ChunkOf(t));
                    }
        }

        /// <summary>fb/fxweak: true when one of the site's rubble gaps (wall pieces destroyed) ends at bearing <paramref name="edge"/>.</summary>
        bool BreachAt(int siteId, float edge, float tolerance = .02f)
        {
            if (PerfFlags.OffFxWeak) return false;
            foreach (var s in objectiveByTile.Values)
            {
                if (s.Id != siteId) continue;
                var arcs = s.WallRubble;
                if (arcs == null) return false;
                for (int i = 0; i + 1 < arcs.Length; i += 2)
                    if (math.abs(AngleOff(arcs[i] - arcs[i + 1], edge)) < tolerance || math.abs(AngleOff(arcs[i] + arcs[i + 1], edge)) < tolerance) return true;
                return false;
            }
            return false;
        }

        /// <summary>
        /// fb/fxweak (2026-12-25, user: a breached wall "should show broken ends, rubble spilled through the gap, exposed rebar
        /// or stone, dust and scorch"): the panel at a piece's end that meets a breach, broken off in steps down toward the gap
        /// (fresh grey spall on each break, rebar standing out of the tops and out of the broken face into the gap, soot up both
        /// faces, chunks at its foot). side: -1 when the gap lies toward lower bearings, +1 higher.
        /// </summary>
        void BrokenEnd(float2 origin, float r, float a, float side, float chordW, float h, float t, float y, float3 face, int li, int seed, float memory)
        {
            var tan = Tan(a);
            var at = origin + Polar(a) * r;
            float third = chordW / 3f;
            for (int j = 0; j < 3; j++)
            {
                // j = 0 farthest from the gap: 85 %, 55 %, 28 % of the wall's height, ragged
                float hj = h * (j == 0 ? .85f : j == 1 ? .55f : .28f) * (.9f + .2f * Hash(seed, j + 1));
                var c = at + tan * ((-.5f + (j + .5f) / 3f) * chordW * side);
                Put(Part.Concrete, new float3(c.x, y, c.y), a + (Hash(seed, j + 4) - .5f) * .06f, new float3(third * 1.02f, hj, t * (1f - .07f * j)), face * (.97f - .03f * j), Lift);
                Put(Part.Box, new float3(c.x, y + hj - .002f, c.y), a, new float3(third * .9f, .005f, t * .82f), BreakFace * memory);
                // rebar out of the break, bent over toward the gap
                for (int s = 0; s < 3; s++)
                {
                    var bar = c + tan * ((s - 1f) * third * .3f) + Polar(a) * ((s % 2 == 0 ? .22f : -.22f) * t);
                    var lean = math.mul(quaternion.RotateY(MapSpace.Yaw(a)), quaternion.RotateZ(-side * (.25f + .7f * Hash(seed, j * 5 + s + 20))));
                    PutRot(Part.Box, new float3(bar.x, y + hj - .004f, bar.y), lean, new float3(.0035f, .03f + .025f * Hash(seed, j * 5 + s + 30) + .01f * li, .0035f), RebarRust * memory);
                }
                // soot blown up both faces from the blast that opened the gap
                for (int s = -1; s <= 1; s += 2)
                {
                    var f = c + Polar(a) * (s * (t * (1f - .07f * j) * .5f + .0018f));
                    Put(Part.Box, new float3(f.x, y, f.y), a, new float3(third * 1.01f, hj * (.5f + .25f * j), .003f), math.lerp(BreachSoot, face, .25f + .1f * (2 - j)) * memory);
                }
            }
            // the broken face at the gap: a rough fresh slab with bars standing straight out of it into the opening
            var end = at + tan * (chordW * .5f * side);
            float hEnd = h * .28f;
            Put(Part.Box, new float3(end.x, y, end.y), a, new float3(.004f, hEnd, t * .9f), BreakFace * memory * .92f);
            for (int row = 0; row < 2; row++)
                for (int s = -1; s <= 1; s += 2)
                {
                    float len = .03f + .03f * Hash(seed, row * 2 + s + 40);
                    var bar = end + tan * (side * len * .5f) + Polar(a) * (s * t * .25f);
                    var droop = math.mul(quaternion.RotateY(MapSpace.Yaw(a)), quaternion.RotateZ(side * (.1f + .35f * Hash(seed, row * 2 + s + 50))));
                    PutRot(Part.Box, new float3(bar.x, y + hEnd * (.35f + .4f * row), bar.y), droop, new float3(len, .0035f, .0035f), RebarRust * memory);
                }
            // broken concrete fallen at its foot, into the gap and either side of the line
            for (int i = 0; i < 4; i++)
            {
                var foot = end + tan * (side * (.015f + .07f * Hash(seed, i + 60))) + Polar(a) * ((Hash(seed, i + 61) - .5f) * (t + .1f));
                Put(Hash(seed, i + 62) < .5f ? Part.CollapseB : Part.RubbleC, new float3(foot.x, Ground(foot.x, foot.y) - .008f, foot.y), a + Hash(seed, i + 63) * 6.28f,
                    new float3(.05f + .04f * Hash(seed, i + 64), .025f + .012f * li, .045f + .03f * Hash(seed, i + 65)), RubbleConcrete * memory * (.88f + .12f * Hash(seed, i + 66)));
            }
        }

        /// <summary>A gate: two concrete piers at the ends of its arc and the opening between them (friendly troops pass,
        /// hostiles are refused by the server's navigation). Level 1 plain piers, 2 taller piers; framed steel leaves swung open
        /// against the inside of the wall, 3 a gatehouse: crenellated tower piers with team plates.</summary>
        void WallGate(float2 origin, float r, float mid, float half, int li, float3 stone, float3 team, float memory)
        {
            float pierH = li == 0 ? .11f : li == 1 ? .16f : .25f, pierW = li == 0 ? .065f : li == 1 ? .085f : .125f;
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(pierW, pierH, pierW), stone * .95f, Lift);
                Put(Part.Concrete, new float3(at.x, y + pierH, at.y), a, new float3(pierW * 1.15f, .016f, pierW * 1.15f), stone * .86f, Lift);
                Put(Part.Box, new float3(at.x, y + pierH + .016f, at.y), a, new float3(.022f, .022f, .022f), team, .5f);
                // fb/citywalls3: a steel gate leaf hinged on the pier and swung open against the inside of the wall: a frame
                // of rails and stiles with bars between (a flat sheet read as more wall), lighter steel, every level.
                // fb/unitexit: the leaves are drawn every frame now, sliding shut and open (CityRenderer.Gates.cs); composed
                // here only with -perf-off gates
                if (PerfFlags.OffGates)
                {
                    float leaf = math.min(half * r * .8f, .3f), lh = pierH * (li == 0 ? .62f : .72f);
                    var along = origin + Polar(a + e * (pierW * .5f + leaf * .5f) / r) * (r - WallT[li] * .5f - .014f);
                    float gy = Ground(along.x, along.y) - .006f;
                    var gs = GateSteel * memory;
                    Put(Part.Box, new float3(along.x, gy + .008f, along.y), a, new float3(leaf, .012f, .01f), gs);
                    Put(Part.Box, new float3(along.x, gy + lh - .012f, along.y), a, new float3(leaf, .012f, .01f), gs);
                    Put(Part.Box, new float3(along.x, gy + lh * .5f, along.y), a, new float3(leaf, .007f, .008f), gs * .9f);
                    for (int bar = 0; bar <= 6; bar++)
                    {
                        float bx = (bar / 6f - .5f) * (leaf - .01f);
                        var bp = along + Tan(a) * bx;
                        bool stile = bar == 0 || bar == 6;
                        Put(Part.Box, new float3(bp.x, gy + .008f, bp.y), a, new float3(stile ? .012f : .005f, lh - .008f, stile ? .01f : .006f), gs * (stile ? 1f : .85f));
                    }
                }
                // a team stripe down the pier's opening face, so the mouth reads at tactical zoom
                var mouth = origin + Polar(a - e * (pierW * .5f + .002f) / r) * r;
                Put(Part.Box, new float3(mouth.x, y + pierH * .2f, mouth.y), a, new float3(.004f, pierH * .6f, pierW * .5f), team, .25f);
            }
            // the opening: a pale concrete threshold across the mouth with painted lines at its edges and a steel track down
            // its middle, so the gap reads as a way through and not a break in the wall (seated on its lowest ground, so it
            // never floats on a slope)
            {
                int n = Mathf.Max(2, Mathf.CeilToInt(2f * half * r / .2f));
                for (int k = 0; k < n; k++)
                {
                    float a = mid - half + (k + .5f) / n * 2f * half;
                    var at = origin + Polar(a) * r;
                    if (OverWater(at)) continue;
                    float chord = 2f * half * r / n, depth = WallT[li] + .05f;
                    var line = origin + Polar(a) * (r + depth * .5f - .01f);
                    var inner = origin + Polar(a) * (r - depth * .5f + .01f);
                    float g0 = Ground(at.x, at.y), gOut = Ground(line.x, line.y), gIn = Ground(inner.x, inner.y);
                    float lo = math.min(g0, math.min(gOut, gIn)), hi = math.max(g0, math.max(gOut, gIn));
                    Put(Part.Box, new float3(at.x, lo - .006f, at.y), a, new float3(chord * 1.01f, .012f + (hi - lo), depth), Sill * memory);
                    Put(Part.Box, new float3(line.x, hi - .002f, line.y), a, new float3(chord * 1.01f, .009f, .012f), Stripe * memory);
                    Put(Part.Box, new float3(inner.x, hi - .002f, inner.y), a, new float3(chord * 1.01f, .009f, .012f), Stripe * memory);
                    Put(Part.Box, new float3(at.x, hi - .002f, at.y), a, new float3(chord * 1.01f, .009f, .007f), GateSteel * memory * .6f);
                }
            }
            if (li < 2) return;
            // the gatehouse: crenellated tower piers with a team plate on each outer face (no lintel: a 1.4-wide opening
            // spanned at wall height read as a bridge)
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f + pierH + .016f;
                for (int c = 0; c < 4; c++)
                {
                    float cx = (c & 1) == 0 ? -1f : 1f, cz = (c & 2) == 0 ? -1f : 1f;
                    var tan = Polar(a + math.PI * .5f); var rad = Polar(a);
                    var m = at + tan * (cx * pierW * .42f) + rad * (cz * pierW * .42f);
                    Put(Part.Concrete, new float3(m.x, y, m.y), a, new float3(pierW * .26f, .03f, pierW * .26f), stone * .9f, Lift);
                }
                var plate = origin + Polar(a) * (r + pierW * .5f + .004f);
                Put(Part.Box, new float3(plate.x, y - pierH * .45f, plate.y), a, new float3(pierW * .6f, .035f, .006f), team, .2f);
            }
        }

        /// <summary>fb/citywalls2: the rubble of destroyed wall pieces (server site <c>wallRubble</c>: bearing and half-span
        /// pairs on the ring of radius <c>wallR</c>): low heaps of broken slabs lying tilted, bent rebar and a pale skirt of
        /// dust along the gap. Low enough to read as passable ground (the server keeps the breach open).</summary>
        void WallRubble(in ObjectiveSite site, float2 origin, float memory)
        {
            var arcs = site.WallRubble;
            float r = site.WallR;
            if (arcs == null || arcs.Length < 2 || r <= 0) return;
            int li = Mathf.Clamp(site.Wall, 1, 3) - 1;
            for (int i = 0; i + 1 < arcs.Length; i += 2)
            {
                float mid = arcs[i], half = arcs[i + 1];
                int seed = DistrictPlanner.StableHash(Seed, site.Id * 97 + i, 431);
                if (Walls2) { BreachModules(origin, r, mid, half, seed, memory); continue; }
                int n = Mathf.Max(3, Mathf.CeilToInt(2f * half * r / .09f));
                for (int k = 0; k < n; k++)
                {
                    float a = mid - half + (k + Hash(seed, k)) / n * 2f * half;
                    float off = (Hash(seed, k + 100) - .5f) * (WallT[li] + .16f);
                    var at = origin + Polar(a) * (r + off);
                    if (OverWater(at)) continue;
                    float y = Ground(at.x, at.y) - .006f;
                    // dust: a pale, flat skirt under the heap
                    if (k % 2 == 0) Put(Part.Box, new float3(at.x, y - .002f, at.y), a + Hash(seed, k + 200) * 3f, new float3(.15f, .004f, .12f + WallT[li]), (PerfFlags.OffFxWeak ? new float3(.70f, .67f, .61f) : new float3(.58f, .53f, .45f)) * memory);
                    // the heap itself
                    bool broken = !PerfFlags.OffRubble2;   // polishfx: a taller heap (the broken masonry model reads), slabs in pieces
                    Put(Hash(seed, k + 300) < .5f ? Part.CollapseB : Part.RubbleC, new float3(at.x, y, at.y), a + Hash(seed, k + 301) * 6.28f,
                        new float3(.09f + .04f * Hash(seed, k + 302), (.028f + .012f * li) * (broken ? 1.5f : 1f), .07f + .03f * Hash(seed, k + 303)), RubbleConcrete * memory * (.9f + .1f * Hash(seed, k + 304)));
                    if (broken && Hash(seed, k + 400) < .7f)
                    {
                        // two or three smaller broken pieces of the wall's face, each at its own angle, half sunk in the heap
                        int bits = Hash(seed, k + 406) < .5f ? 2 : 3;
                        for (int b = 0; b < bits; b++)
                        {
                            float hb = Hash(seed, k * 5 + b + 407);
                            var pa = at + Tan(a) * ((b - (bits - 1) * .5f) * .035f) + Polar(a) * ((hb - .5f) * .04f);
                            var rot = math.mul(quaternion.RotateY(MapSpace.Yaw(a + (hb - .5f) * 2.4f)), math.mul(quaternion.RotateX((Hash(seed, k * 5 + b + 408) - .5f) * 1.9f), quaternion.RotateZ((Hash(seed, k * 5 + b + 409) - .5f) * 1.4f)));
                            PutRot(Part.Concrete, new float3(pa.x, y + .004f + .008f * hb, pa.y), rot, new float3(.03f + .025f * hb, .011f + .005f * li, WallH[li] * (.18f + .12f * Hash(seed, k * 5 + b + 410))),
                                BarrierConcrete * memory * (.8f + .14f * hb));
                        }
                    }
                    // a broken slab lying tilted on it
                    else if (!broken && Hash(seed, k + 400) < .7f)
                    {
                        float yaw = a + (Hash(seed, k + 401) - .5f) * 1.6f;
                        var tilt = math.mul(quaternion.RotateY(MapSpace.Yaw(yaw)), math.mul(quaternion.RotateX((Hash(seed, k + 402) - .5f) * 1.2f), quaternion.RotateZ((Hash(seed, k + 403) - .5f) * .9f)));
                        PutRot(Part.Concrete, new float3(at.x, y + .006f, at.y), tilt, new float3(.06f + .04f * Hash(seed, k + 404), .014f + .006f * li, WallH[li] * .55f), BarrierConcrete * memory * (.86f + .1f * Hash(seed, k + 405)));
                    }
                    // rebar: two bent bars standing out of it
                    if (Hash(seed, k + 500) < .55f)
                        for (int s = 0; s < 2; s++)
                        {
                            var bar = at + Polar(a + s * 1.7f) * .02f;
                            var lean = math.mul(quaternion.RotateY(MapSpace.Yaw(a + s * 2.1f + Hash(seed, k + 501))), quaternion.RotateX(.5f + .5f * Hash(seed, k + 502 + s)));
                            PutRot(Part.Box, new float3(bar.x, y + .01f, bar.y), lean, new float3(.004f, .05f, .004f), Rebar * memory);
                        }
                }
                if (!PerfFlags.OffFxWeak) BreachSpill(origin, r, mid, half, li, seed, memory);
            }
        }

        /// <summary>
        /// fb/fxweak: what a blown wall throws through its gap. Whole panels fallen flat or propped on the heap (mostly outward,
        /// the way the blast pushed them), a fan of broken concrete spilled out both sides well past the wall's line, bars of
        /// rebar out of the slabs, and a darker skirt of dust and grit under it all (the soot and settling dust are ground decals,
        /// WarzoneRenderer's wall heap).
        /// </summary>
        void BreachSpill(float2 origin, float r, float mid, float half, int li, int seed, float memory)
        {
            float span = 2f * half * r;
            int panels = Mathf.Max(2, Mathf.RoundToInt(span / .14f));
            for (int k = 0; k < panels; k++)
            {
                float a = mid - half + (k + .2f + .6f * Hash(seed, k + 700)) / panels * 2f * half;
                float outward = Hash(seed, k + 701) < .7f ? 1f : -1f;
                var at = origin + Polar(a) * (r + outward * (.05f + .12f * Hash(seed, k + 702)));
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y);
                // a panel: fallen flat (or propped on the heap), its face up, broken across
                float yaw = a + (Hash(seed, k + 703) - .5f) * .9f;
                var tilt = math.mul(quaternion.RotateY(MapSpace.Yaw(yaw)), math.mul(quaternion.RotateX(outward * (1.35f + .25f * Hash(seed, k + 704))), quaternion.RotateZ((Hash(seed, k + 705) - .5f) * .35f)));
                float pw = .08f + .05f * Hash(seed, k + 706), ph = WallH[li] * (.55f + .3f * Hash(seed, k + 707));
                if (!PerfFlags.OffRubble2)
                {
                    // polishfx: the panel snapped into two or three shorter pieces, each settled at its own angle and
                    // propped on the next, instead of one big flat slab lying on the ground
                    int bits = Hash(seed, k + 720) < .5f ? 3 : 4;
                    float seg = ph / bits;
                    for (int b = 0; b < bits; b++)
                    {
                        float hb = Hash(seed, k * 4 + b + 721);
                        var pa = at + Polar(a) * (outward * seg * b * 1.06f) + Tan(a) * ((hb - .5f) * pw * .5f);
                        if (OverWater(pa)) continue;
                        var rot = math.mul(quaternion.RotateY(MapSpace.Yaw(yaw + (hb - .5f) * .7f)), math.mul(quaternion.RotateX(outward * (1.05f + .5f * Hash(seed, k * 4 + b + 722))), quaternion.RotateZ((Hash(seed, k * 4 + b + 723) - .5f) * .9f)));
                        PutRot(Part.Concrete, new float3(pa.x, Ground(pa.x, pa.y) - .004f + .01f * b * hb, pa.y), rot, new float3(pw * (.45f + .35f * hb), seg * (.7f + .2f * Hash(seed, k * 4 + b + 724)), WallT[li] * .4f),
                            math.lerp(BarrierConcrete, new float3(.42f, .38f, .33f), .45f + .1f * b) * memory * (.78f + .16f * hb));
                    }
                }
                else
                PutRot(Part.Concrete, new float3(at.x, y - .002f, at.y), tilt, new float3(pw, ph, WallT[li] * .5f), math.lerp(BarrierConcrete, new float3(.42f, .38f, .33f), .45f) * memory * (.8f + .14f * Hash(seed, k + 708)));   // dust- and soot-stained, not the clean wall face
                // the panel's rebar torn out along its broken edge
                for (int s = 0; s < 2; s++)
                {
                    var bar = at + Polar(a) * (outward * ph * .8f) + Tan(a) * ((s - .5f) * pw * .6f);
                    var lean = math.mul(quaternion.RotateY(MapSpace.Yaw(a + (Hash(seed, k * 3 + s + 710) - .5f) * 2f)), quaternion.RotateX(.6f + .6f * Hash(seed, k * 3 + s + 711)));
                    PutRot(Part.Box, new float3(bar.x, y + .004f, bar.y), lean, new float3(.0035f, .035f + .02f * Hash(seed, k * 3 + s + 712), .0035f), RebarRust * memory);
                }
            }
            // the spill: broken concrete fanned out through the gap, thicker in the middle and on the outside
            int spill = Mathf.Max(6, Mathf.RoundToInt(span / .045f));
            for (int k = 0; k < spill; k++)
            {
                float a = mid - half + Hash(seed, k + 800) * 2f * half;
                float centre = 1f - math.abs(a - mid) / math.max(half, 1e-3f);
                float reach = (.08f + .34f * Hash(seed, k + 801) * (.5f + .5f * centre)) * (Hash(seed, k + 802) < .68f ? 1f : -.7f);
                var at = origin + Polar(a) * (r + reach);
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .005f;
                float s = .035f + .045f * Hash(seed, k + 803) * (1f - math.abs(reach) * 1.4f);
                Put(Hash(seed, k + 804) < .5f ? Part.RubbleC : Part.CollapseB, new float3(at.x, y, at.y), Hash(seed, k + 805) * 6.28f,
                    new float3(s * 1.2f, s * .45f + .008f * li, s), RubbleConcrete * memory * (.8f + .18f * Hash(seed, k + 806)));
                // the dust and grit skirt the spill lies on: warm, darker than the paving, broken into patches
                if (k % 3 == 0)
                    Put(Part.Box, new float3(at.x, y - .001f, at.y), a + Hash(seed, k + 807) * 3f, new float3(.12f + .08f * Hash(seed, k + 808), .003f, .1f + .06f * Hash(seed, k + 809)),
                        new float3(.5f, .45f, .38f) * memory);
            }
        }
    }
}
