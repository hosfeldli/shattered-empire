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
    /// gate is an opening between two concrete piers (steel leaves swung open from level 2, crenellated gatehouse piers at level 3). A piece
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
            float3 stone = BarrierConcrete * memory * dmg;
            var team = math.lerp(civ, new float3(.5f, .5f, .47f), .25f) * memory;
            bool gate = b.Type == "city_gate";
            int seed = DistrictPlanner.StableHash(Seed, b.Id, b.Tile);
            float h = WallH[li], t = WallT[li];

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
            bool authored = level >= 3 && AuthoredMesh(Part.DefWall, null) != null;
            for (int k = 0; k < count; k++)
            {
                float a = mid - half + (k + .5f) / count * 2f * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .01f;
                float tone = .93f + .07f * Hash(seed, k + 50);
                // heavy damage: chunks knocked out of the top, debris and bared rebar at the foot (the piece still blocks)
                float bite = band >= 2 && Hash(seed, k) < (band == 2 ? .22f : .4f) ? (band == 2 ? .45f : .7f) * (.7f + .3f * Hash(seed, k + 9)) : 0f;
                float sh = h * (1f - bite);
                if (authored && bite == 0f) Put(Part.DefWall, new float3(at.x, y - .005f, at.y), a, new float3(chordW / .25f, 1.15f, 1.3f), new float3(memory * dmg));
                else
                {
                    // a cast panel with a coping (alternate panels a shade apart, so the joints read)
                    Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(chordW * .985f, sh, t), stone * tone);
                    if (bite == 0f) Put(Part.Concrete, new float3(at.x, y + sh, at.y), a, new float3(chordW * .985f, .012f, t + .016f), stone * tone * .88f);
                    if (level == 3 && bite == 0f && k % 2 == 0)   // a parapet: low merlons on the coping
                        Put(Part.Concrete, new float3(at.x, y + sh + .012f, at.y), a, new float3(chordW * .5f, .022f, t * .55f), stone * tone * .9f);
                }
                if (bite > 0f)
                {
                    var foot = origin + Polar(a + (Hash(seed, k + 30) - .5f) * chordW / r) * (r + (Hash(seed, k + 31) < .5f ? 1 : -1) * (t * .5f + .03f));
                    Put(Hash(seed, k + 32) < .5f ? Part.CollapseB : Part.RubbleC, new float3(foot.x, Ground(foot.x, foot.y) - .008f, foot.y), a + Hash(seed, k + 33) * 3f,
                        new float3(chordW * .7f, .03f + .02f * li, .07f), RubbleConcrete * memory);
                    Put(Part.Box, new float3(at.x, y + sh, at.y), a + .3f, new float3(.005f, .04f, .005f), Rebar * memory);
                }
                // cracks on both faces once it is damaged at all
                if (band >= 1 && Hash(seed, k + 60) < .35f + .2f * band)
                    for (int s = -1; s <= 1; s += 2)
                    {
                        var face = origin + Polar(a + (Hash(seed, k + 61 + s) - .5f) * chordW * .6f / r) * (r + s * (t * .5f + .001f));
                        Put(Part.Box, new float3(face.x, y + sh * .15f, face.y), a + (Hash(seed, k + 63) - .5f) * .8f, new float3(.004f, sh * .7f, .003f), WallCrack * memory);
                    }
                // level 1: a slim pilaster at each panel joint
                if (level == 1 && k > 0)
                {
                    var joint = origin + Polar(mid - half + (float)k / count * 2f * half) * r;
                    Put(Part.Concrete, new float3(joint.x, y, joint.y), a, new float3(.018f, sh + .006f, t + .012f), stone * .9f);
                }
            }
            // the ends: a concrete post at level 1, a square tower from level 2 (taller, capped and crenellated at 3)
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                if (level == 1) { Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(.05f, h + .015f, t + .02f), stone * .92f); continue; }
                float th = TowerH[li] * (band >= 3 ? .7f : 1f), tw = TowerW[li];
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(tw, th, tw), stone * .95f);
                Put(Part.Concrete, new float3(at.x, y + th, at.y), a, new float3(tw * 1.12f, .016f, tw * 1.12f), stone * .84f);
                if (level == 3)
                {
                    for (int m = 0; m < 4; m++)
                    {
                        var c = at + Polar(a + m * math.PI * .5f + math.PI * .25f) * tw * .42f;
                        Put(Part.Concrete, new float3(c.x, y + th + .016f, c.y), a, new float3(tw * .22f, .024f, tw * .22f), stone * .88f);
                    }
                    Put(Part.Box, new float3(at.x, y + th + .016f, at.y), a, new float3(.026f, .026f, .026f), team, .5f);
                }
                else Put(Part.Box, new float3(at.x, y + th + .016f, at.y), a, new float3(.02f, .02f, .02f), team, .3f);
            }
        }

        /// <summary>A gate: two concrete piers at the ends of its arc and the opening between them (friendly troops pass,
        /// hostiles are refused by the server's navigation). Level 1 plain piers, 2 taller piers with steel leaves swung open
        /// against the inside of the wall, 3 a gatehouse: crenellated tower piers with team plates.</summary>
        void WallGate(float2 origin, float r, float mid, float half, int li, float3 stone, float3 team, float memory)
        {
            float pierH = li == 0 ? .11f : li == 1 ? .16f : .25f, pierW = li == 0 ? .065f : li == 1 ? .085f : .125f;
            var steel = new float3(.30f, .32f, .33f) * memory;
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(pierW, pierH, pierW), stone * .95f);
                Put(Part.Concrete, new float3(at.x, y + pierH, at.y), a, new float3(pierW * 1.15f, .016f, pierW * 1.15f), stone * .86f);
                Put(Part.Box, new float3(at.x, y + pierH + .016f, at.y), a, new float3(.022f, .022f, .022f), team, .5f);
                if (li >= 1)
                {
                    // a steel leaf hinged on the pier, swung open flat against the inside of the wall beside it
                    float leaf = math.min(half * r * .9f, .32f);
                    var along = origin + Polar(a + e * (pierW * .5f + leaf * .5f) / r) * (r - WallT[li] * .5f - .012f);
                    Put(Part.Box, new float3(along.x, Ground(along.x, along.y) - .006f, along.y), a, new float3(leaf, pierH * .7f, .008f), steel);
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
                    Put(Part.Concrete, new float3(m.x, y, m.y), a, new float3(pierW * .26f, .03f, pierW * .26f), stone * .9f);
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
                int n = Mathf.Max(3, Mathf.CeilToInt(2f * half * r / .09f));
                for (int k = 0; k < n; k++)
                {
                    float a = mid - half + (k + Hash(seed, k)) / n * 2f * half;
                    float off = (Hash(seed, k + 100) - .5f) * (WallT[li] + .16f);
                    var at = origin + Polar(a) * (r + off);
                    if (OverWater(at)) continue;
                    float y = Ground(at.x, at.y) - .006f;
                    // dust: a pale, flat skirt under the heap
                    if (k % 2 == 0) Put(Part.Box, new float3(at.x, y - .002f, at.y), a + Hash(seed, k + 200) * 3f, new float3(.15f, .004f, .12f + WallT[li]), new float3(.70f, .67f, .61f) * memory);
                    // the heap itself
                    Put(Hash(seed, k + 300) < .5f ? Part.CollapseB : Part.RubbleC, new float3(at.x, y, at.y), a + Hash(seed, k + 301) * 6.28f,
                        new float3(.09f + .04f * Hash(seed, k + 302), .028f + .012f * li, .07f + .03f * Hash(seed, k + 303)), RubbleConcrete * memory * (.9f + .1f * Hash(seed, k + 304)));
                    // a broken slab lying tilted on it
                    if (Hash(seed, k + 400) < .7f)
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
            }
        }
    }
}
