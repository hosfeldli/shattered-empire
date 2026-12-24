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
    /// what the server blocks with. The look follows the wall's level, the perimeter's progression:
    /// 1 a barrier line (concrete jersey barriers with wire in front), 2 sandbag walls (three courses on timber posts),
    /// 3 concrete walls (the authored wall section, or a cast wall with a coping). A gate stands open between two piers
    /// (a striped boom at level 1, heaped sandbag piers at 2, a gatehouse with a lintel at 3). Unfinished pieces show
    /// their footing, damaged ones lose sections to rubble; a destroyed piece leaves its gap (a breach).
    /// The pieces replace the old decorative ring (BasePerimeter), so no perimeter means no wall.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        void WallPiece(in BuildingRecord b)
        {
            if (b.Id >= 0) DamageEmitters.Remove(b.Id);
            Stacks.Remove(b.Id);
            composing = b.Id;
            float memory = b.Memory ? .6f : 1f;
            int band = StructureStore.DamageBand(b.Hp);
            float dmg = band == 0 ? 1f : band == 1 ? .95f : band == 2 ? .90f : .84f;
            var origin = new float2(world.Grid.NearX(b.WallCx, b.X), b.WallCz);
            float r = b.WallRadius, half = b.WallHalf, mid = b.WallAngle;
            if (r <= 0 || half <= 0) return;
            int level = Mathf.Clamp(b.Level, 1, 3);
            var civ = CivColor(b.Owner).xyz;
            float3 stone = BarrierConcrete * memory * dmg;
            var team = math.lerp(civ, new float3(.5f, .5f, .47f), .25f) * memory;
            bool gate = b.Type == "city_gate";
            int seed = DistrictPlanner.StableHash(Seed, b.Id, b.Tile);

            if (!b.Done)
            {
                // the footing: a gravel strip with marker stakes, the laid part growing with the work
                float laid = Mathf.Clamp01(b.Progress / 100f);
                int n = Mathf.Max(2, Mathf.CeilToInt(2f * half * r / .1f));
                for (int k = 0; k < n; k++)
                {
                    float a = mid - half + (k + .5f) / n * 2f * half;
                    var at = origin + Polar(a) * r;
                    if (OverWater(at)) continue;
                    float y = Ground(at.x, at.y) - .008f;
                    Put(Part.Box, new float3(at.x, y, at.y), a, new float3(2f * half * r / n * 1.02f, .006f, .12f), Gravel * memory);
                    if ((float)k / n < laid) Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(2f * half * r / n * .98f, .02f + .02f * level, .06f), stone * .92f);
                    else if (k % 3 == 0) Put(Part.Box, new float3(at.x, y, at.y), a, new float3(.008f, .05f, .008f), new float3(.86f, .55f, .2f) * memory);
                }
                return;
            }

            if (gate) { WallGate(origin, r, mid, half, level, stone, team, memory); return; }

            float step = level == 1 ? .11f : level == 2 ? .07f : .25f;
            int count = Mathf.Max(1, Mathf.CeilToInt(2f * half * r / step));
            float chord = 2f * half * r / count;
            bool authored = level >= 3 && AuthoredMesh(Part.DefWall, null) != null;
            var bag = Sandbags * memory * dmg;
            var timber = new float3(.36f, .27f, .18f) * memory;
            for (int k = 0; k < count; k++)
            {
                float a = mid - half + (k + .5f) / count * 2f * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .01f;
                // heavy damage: a section here and there knocked down to rubble (the piece still stands and still blocks)
                if (band >= 2 && Hash(seed, k) < (band == 2 ? .18f : .34f))
                {
                    Put(Part.CollapseB, new float3(at.x, y, at.y), a, new float3(chord * 1.2f, .035f + .01f * level, .09f), new float3(.6f, .58f, .53f) * memory);
                    continue;
                }
                if (level == 1)
                {
                    // jersey barriers: a broad foot and a narrow upper face, a hair's gap between blocks; wire on the outer side
                    float tone = .93f + .07f * Hash(seed, k + 50);
                    Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(chord * .95f, .02f, .065f), stone * tone);
                    Put(Part.Concrete, new float3(at.x, y + .02f, at.y), a, new float3(chord * .95f, .036f, .038f), stone * tone * .97f);
                    var wire = origin + Polar(a) * (r + .1f);
                    if (k % 2 == 0 && !OverWater(wire)) Put(Part.Wire, new float3(wire.x, Ground(wire.x, wire.y) - .01f, wire.y), a, new float3(chord * 2.05f, .05f, .06f), new float3(.80f, .78f, .74f) * memory);
                }
                else if (level == 2)
                {
                    // sandbag walls: three courses laid in a bond, a timber post every few bags
                    for (int row = 0; row < 3; row++)
                    {
                        float shade = .92f + .08f * Hash(seed + row, k);
                        Put(Part.Sandbag, new float3(at.x, y + row * .026f, at.y), a + (row % 2 == 0 ? .02f : -.02f), new float3(chord * 1.04f, .028f, .075f - row * .01f), bag * shade);
                    }
                    if (k % 4 == 0)
                    {
                        var post = origin + Polar(a) * (r - .045f);
                        Put(Part.Box, new float3(post.x, y, post.y), a, new float3(.014f, .1f, .014f), timber);
                    }
                }
                else
                {
                    if (authored) Put(Part.DefWall, new float3(at.x, y - .005f, at.y), a, new float3(chord / .25f, 1.15f, 1.3f), new float3(memory * dmg));
                    else
                    {
                        Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(chord * .99f, .14f, .07f), stone);
                        Put(Part.Concrete, new float3(at.x, y + .14f, at.y), a, new float3(chord * .99f, .012f, .085f), stone * .9f);
                    }
                }
            }
            // the joints: a pilaster at each end of a sandbag piece, a buttress tower at each end of a concrete piece
            for (int e = -1; e <= 1; e += 2)
            {
                if (level < 2) break;
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                if (level == 2) Put(Part.Box, new float3(at.x, y, at.y), a, new float3(.03f, .11f, .03f), timber);
                else
                {
                    Put(Part.Concrete, new float3(at.x, y, at.y), a + math.PI * .25f, new float3(.12f, .19f, .12f), stone * .96f);
                    Put(Part.Concrete, new float3(at.x, y + .19f, at.y), a + math.PI * .25f, new float3(.135f, .014f, .135f), stone * .86f);
                    Put(Part.Box, new float3(at.x, y + .204f, at.y), a, new float3(.022f, .022f, .022f), team, .5f);
                }
            }
        }

        /// <summary>A gate: two piers at the ends of its arc and the opening between them (friendly troops pass, hostiles
        /// are turned back at it by the server). Level 1 a striped boom raised beside its post, 2 heaped sandbag piers with a
        /// team plate, 3 a concrete gatehouse whose lintel spans the opening.</summary>
        void WallGate(float2 origin, float r, float mid, float half, int level, float3 stone, float3 team, float memory)
        {
            float pierH = level == 1 ? .07f : level == 2 ? .12f : .22f, pierW = level == 3 ? .11f : .07f;
            var bag = Sandbags * memory;
            for (int e = -1; e <= 1; e += 2)
            {
                float a = mid + e * half;
                var at = origin + Polar(a) * r;
                if (OverWater(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                if (level == 1)
                {
                    Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(.08f, .05f, .06f), stone);
                    if (e < 0)
                    {
                        // the boom post and its boom, raised: laid up along the wall line from the post
                        Put(Part.Box, new float3(at.x, y + .05f, at.y), a, new float3(.014f, .05f, .014f), new float3(.85f, .84f, .80f) * memory);
                        var arm = origin + Polar(a - .5f * half) * (r + .03f);
                        Put(Part.Box, new float3(arm.x, y + .095f, arm.y), a, new float3(half * r * .95f, .008f, .008f), new float3(.82f, .16f, .12f) * memory);
                    }
                }
                else if (level == 2)
                {
                    for (int row = 0; row < 4; row++) Put(Part.Sandbag, new float3(at.x, y + row * .026f, at.y), a + row * .3f, new float3(pierW * (1.2f - row * .1f), .028f, pierW), bag * (.94f + .02f * row));
                    Put(Part.Box, new float3(at.x, y + .105f, at.y), a, new float3(.05f, .03f, .006f), team, .15f);
                }
                else
                {
                    Put(Part.Concrete, new float3(at.x, y, at.y), a + math.PI * .25f, new float3(pierW, pierH, pierW), stone * .95f);
                    Put(Part.Concrete, new float3(at.x, y + pierH, at.y), a + math.PI * .25f, new float3(pierW * 1.15f, .016f, pierW * 1.15f), stone * .86f);
                    Put(Part.Box, new float3(at.x, y + pierH + .016f, at.y), a, new float3(.022f, .022f, .022f), team, .6f);
                }
            }
            if (level < 3) return;
            // the gatehouse lintel across the opening, a team plate on its outer face
            var top = origin + Polar(mid) * r;
            if (OverWater(top)) return;
            float ty = math.max(Ground((origin + Polar(mid - half) * r).x, (origin + Polar(mid - half) * r).y), Ground((origin + Polar(mid + half) * r).x, (origin + Polar(mid + half) * r).y)) - .012f;
            Put(Part.Concrete, new float3(top.x, ty + pierH - .04f, top.y), mid, new float3(2f * half * r + .08f, .04f, .08f), stone * .9f);
            var plate = origin + Polar(mid) * (r + .045f);
            Put(Part.Box, new float3(plate.x, ty + pierH - .035f, plate.y), mid, new float3(.09f, .028f, .006f), team, .2f);
        }
    }
}
