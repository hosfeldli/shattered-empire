using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// R23 (feedback 2026-12-18): base and defence upgrades read at a glance.
    /// - The headquarters grows HqTierGrowth taller per base tier (was 10%).
    /// - A base's perimeter steps up with its tier: a sandbag line at tier 1, concrete barriers on a gravel apron
    ///   at tier 2, bastion walls with corner bastions on a wider apron at tier 3. The perimeter breaks for the
    ///   compound's roads, the map roads, water and buildings standing on its line.
    /// - Defences from level 2 carry a level badge (a team plate on a post with one gold chevron bar per level),
    ///   in addition to the levelled turret head and blast ring.
    /// - A structural upgrade under way (econ <c>bu</c>, seen by everyone) stands in scaffolding that rises in
    ///   quarters; the bootstrap flashes the building when the level or tier lands (StructureStore.Upgraded).
    /// All of it is cell-baked instances (no per-frame cost); the base compound records it with the rest of the
    /// presentation (CityRenderer.BaseCache.cs, keyed on tier and perimeter level).
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>How much taller the headquarters stands per base tier above the first.</summary>
        const float HqTierGrowth = .18f;
        static float HqTierScale(int tier) => 1f + HqTierGrowth * (Mathf.Clamp(tier, 1, 3) - 1);

        static readonly float3 Sandbags = new float3(.55f, .50f, .38f);
        static readonly float3 BarrierConcrete = new float3(.60f, .59f, .55f);
        static readonly float3 Gravel = new float3(.43f, .41f, .37f);

        /// <summary>The tiered perimeter round a held base's foundation (see the class summary).</summary>
        void BasePerimeter(ObjectiveSite site, BaseParcel[] lots, float2 origin, float foundation, int tier, float3 team, float memory)
        {
            // ruins pass 3 (2026-12-23, user: "add better walls to cities for when their defenses are upgraded"): the
            // perimeter upgrade (server site.defenseLevel 1..3, actionBases 'defenses') raises the wall too, not only
            // the turrets: whichever of the base tier and the perimeter level is higher sets the wall
            tier = Mathf.Clamp(Mathf.Max(tier, site.DefenseLevel), 1, 3);
            float apron = tier == 1 ? 0f : tier == 2 ? .26f : .40f;
            float radius = foundation + .16f + apron * .75f;
            // the apron: packed gravel outside the slab, so a higher tier reads as a larger footprint
            if (apron > 0) GroundBand(origin, foundation + .06f, foundation + .10f + apron, -.0054f, Gravel * memory, Yard(SurfaceKind.Concrete, EdgeBit));
            // fb/citywalls: the wall is the server's now (city_wall / city_gate pieces laid by the perimeter, CityRenderer.Walls.cs):
            // no perimeter, no wall. The decorative ring below stays for reference only.
            WallRubble(site, origin, memory);   // fb/citywalls2: the rubble of destroyed wall pieces
            if (!LegacyPerimeterRing) return;

            RoadCurve.CompoundLanes.TryGetValue(site.Id, out var lanes);
            // buildings standing on the perimeter line (perimeter turrets, field works) keep it open round them
            blockers.Clear();
            foreach (var b in structures.Buildings.Values)
            {
                if (!b.HasPosition || b.Slot > 0) continue;   // socket buildings stand inside the slab
                var p = new float2(world.Grid.NearX(b.X, origin.x), b.Z);
                float d = math.distance(p, origin);
                if (d > radius - .5f && d < radius + .5f) blockers.Add(p);
            }
            bool Open(float2 p)
            {
                if (OverWater(p) || RoadCurve.RoadDistance(world, p, out _, out _) < .08f) return true;
                foreach (var q in blockers) if (math.distancesq(p, q) < .3f * .3f) return true;
                if (lanes == null) return false;
                foreach (var lane in lanes)
                    for (int k = 0; k + 1 < lane.Points.Length; k++)
                    {
                        var a = lane.Points[k]; var dd = lane.Points[k + 1] - a;
                        float t = math.saturate(math.dot(p - a, dd) / math.max(1e-6f, math.lengthsq(dd)));
                        if (math.distance(p, a + dd * t) < lane.Half + .12f) return true;
                    }
                return false;
            }

            float circumference = 2f * math.PI * radius;
            float step = tier == 1 ? .085f : tier == 2 ? .12f : .26f;
            int count = Mathf.Clamp(Mathf.FloorToInt(circumference / step), 24, 220);
            float chord = circumference / count;
            var stone = BarrierConcrete * memory;
            var brick = new float3(.50f, .38f, .32f) * memory;
            bool authoredWall = tier >= 3 && AuthoredMesh(Part.DefWall, null) != null;
            bool wasOpen = true;
            for (int k = 0; k <= count; k++)
            {
                float a = (k + .5f) / count * 2f * math.PI;
                var at = origin + Polar(a) * radius;
                bool open = k == count || Open(at);
                // gates where a road crosses the line: a pair of piers (tier 2) or gate towers (tier 3) at both ends
                // of every gap the roads leave
                if (tier >= 2 && open != wasOpen && k > 0)
                {
                    float ga = (open ? k - .5f : k + .5f) / count * 2f * math.PI - (open ? 1 : -1) * chord * .5f / radius;
                    var gp = origin + Polar(ga) * radius;
                    if (!OverWater(gp))
                    {
                        float gy = Ground(gp.x, gp.y) - .01f;
                        if (tier == 2) Put(Part.Brick, new float3(gp.x, gy, gp.y), ga, new float3(.05f, .1f, .06f), brick * .95f);
                        else
                        {
                            Put(Part.Concrete, new float3(gp.x, gy, gp.y), ga, new float3(.11f, .24f, .11f), stone * .94f);
                            Put(Part.Concrete, new float3(gp.x, gy + .24f, gp.y), ga, new float3(.13f, .016f, .13f), stone * .86f);
                        }
                    }
                }
                wasOpen = open;
                if (k == count) break;
                // the bag line is a field work: short runs with gaps, not a ring
                if (tier == 1 && k % 6 == 5) continue;
                if (open) continue;
                float y = Ground(at.x, at.y) - .01f;
                // a piece facing outwards: its width runs along the circle
                if (tier == 1)
                {
                    // sandbags, and every fourth bay a barricade of rubble and broken masonry heaped across the line
                    var bag = Sandbags * (.92f + .08f * ((k * 7) % 3)) * memory;
                    if (k % 4 == 2) Put(Part.CollapseB, new float3(at.x, y, at.y), a, new float3(chord * 1.3f, .045f, .07f), new float3(.62f, .58f, .52f) * memory);
                    else
                    {
                        Put(Part.Sandbag, new float3(at.x, y, at.y), a, new float3(chord * 1.02f, .03f, .045f), bag);
                        if (k % 2 == 0) Put(Part.Sandbag, new float3(at.x, y + .026f, at.y), a + .05f, new float3(chord * .9f, .026f, .04f), bag * .95f);
                    }
                }
                else if (tier == 2)
                {
                    // a brick town wall on a concrete footing with a coping, its pieces overlapped so the line runs
                    // smooth round the curve
                    Put(Part.Brick, new float3(at.x, y, at.y), a, new float3(chord * 1.06f, .075f, .035f), brick * (.94f + .06f * ((k * 5) % 3)));
                    Put(Part.Concrete, new float3(at.x, y + .075f, at.y), a, new float3(chord * 1.06f, .008f, .045f), stone * .9f);
                }
                else
                {
                    if (authoredWall) Put(Part.DefWall, new float3(at.x, y - .005f, at.y), a, new float3(chord / .25f, 1.15f, 1.3f), new float3(memory));
                    else
                    {
                        Put(Part.Concrete, new float3(at.x, y, at.y), a, new float3(chord * .98f, .13f, .05f), stone);
                        Put(Part.Concrete, new float3(at.x, y + .13f, at.y), a, new float3(chord * .98f, .012f, .06f), stone * .9f);
                    }
                }
            }
            if (tier < 3) return;
            // corner bastions: angled concrete blocks standing out from the wall, a team beacon on each; at the top
            // perimeter level (ruins pass 3) they rise into watchtowers with a roofed lookout
            for (int k = 0; k < 6; k++)
            {
                float a = k * math.PI / 3f + math.PI / 6f;
                var at = origin + Polar(a) * (radius + .06f);
                if (Open(at)) continue;
                float y = Ground(at.x, at.y) - .012f;
                float h = site.DefenseLevel >= 3 ? .30f : .17f;
                Put(Part.Concrete, new float3(at.x, y, at.y), a + math.PI * .25f, new float3(.22f, h, .22f), stone * .96f);
                Put(Part.Concrete, new float3(at.x, y + h, at.y), a + math.PI * .25f, new float3(.24f, .015f, .24f), stone * .88f);
                if (site.DefenseLevel >= 3)
                    Put(Part.Roof, new float3(at.x, y + h + .015f, at.y), a + math.PI * .25f, new float3(.2f, .07f, .2f), new float3(.33f, .34f, .35f) * memory);
                Put(Part.Box, new float3(at.x, y + h + .015f, at.y), a, new float3(.025f, .03f, .025f), team * memory, .6f);
            }
        }
        readonly List<float2> blockers = new List<float2>();
        /// <summary>fb/citywalls: draw the old decorative ring (before walls were real buildings); off.</summary>
        static readonly bool LegacyPerimeterRing = false;

        /// <summary>
        /// A defence's level badge from level 2: a post beside the emplacement carrying a team plate with one gold bar
        /// per level, flat on top so it reads from the strategic camera.
        /// </summary>
        void LevelBadge(in Ctx c, int level, float reach)
        {
            if (level < 2) return;
            math.sincos(c.Yaw, out float sn, out float cs);
            float lx = -reach * .85f - .04f, lz = -reach * .55f;
            float x = c.X + lx * cs + lz * sn, z = c.Z - lx * sn + lz * cs;
            float y = Ground(x, z) - .01f;
            Put(Part.Box, new float3(x, y, z), c.Yaw, new float3(.012f, .085f, .012f), new float3(.32f, .31f, .29f) * c.Tint);
            Put(Part.Box, new float3(x, y + .085f, z), c.Yaw, new float3(.075f, .008f, .062f), math.lerp(c.Civ, new float3(.2f), .35f) * c.Tint, .2f);
            for (int k = 0; k < level; k++)
            {
                float bz = (k - (level - 1) * .5f) * .018f;
                Put(Part.Box, new float3(x + bz * sn, y + .093f, z + bz * cs), c.Yaw, new float3(.058f, .004f, .009f), new float3(1f, .80f, .34f) * c.Tint, .55f);
            }
        }

        /// <summary>
        /// Scaffolding round a building whose level or tier is being raised: corner poles and rails climbing in
        /// quarters (stage 1..4), braces on the front, hazard tape at the foot and a flood lamp on top.
        /// </summary>
        void UpgradeScaffold(float2 at, float yaw, float half, float height, int stage, float3 team, float memory)
        {
            stage = Mathf.Clamp(stage, 1, 4);
            math.sincos(yaw, out float sn, out float cs);
            var forward = new float2(sn, cs); var right = new float2(cs, -sn);
            var steel = new float3(.52f, .50f, .46f) * memory;
            var timber = new float3(.55f, .44f, .30f) * memory;
            float top = height * (.35f + .65f * stage / 4f);
            float ground = Ground(at.x, at.y) - .01f;
            for (int k = 0; k < 4; k++)
            {
                var corner = at + right * ((k & 1) == 0 ? -half : half) + forward * ((k & 2) == 0 ? -half : half);
                Put(Part.Box, new float3(corner.x, Ground(corner.x, corner.y) - .01f, corner.y), yaw, new float3(.01f, top, .01f), steel);
            }
            // rails on all four sides, one ring per quarter reached, planks on the front
            int rings = stage + 1;
            for (int r = 1; r <= rings; r++)
            {
                float h = ground + top * r / rings;
                for (int s = 0; s < 4; s++)
                {
                    float a = yaw + s * math.PI * .5f;
                    var side = at + new float2(math.sin(a), math.cos(a)) * half;
                    Put(Part.Box, new float3(side.x, h - .005f, side.y), a, new float3(half * 2f, .006f, .008f), steel);
                }
                var plank = at + forward * (half + .015f);
                Put(Part.Box, new float3(plank.x, h - .004f, plank.y), yaw, new float3(half * 1.9f, .005f, .03f), timber);
            }
            // a cross brace on the front, hazard tape round the foot, a lamp and the team pennant on top
            var front = at + forward * half;
            Put(Part.Box, new float3(front.x, ground + top * .1f, front.y), yaw + .0f, new float3(half * 2f, .006f, .006f), steel * .9f);
            for (int s = 0; s < 4; s++)
            {
                float a = yaw + s * math.PI * .5f;
                var side = at + new float2(math.sin(a), math.cos(a)) * (half + .05f);
                Put(Part.Box, new float3(side.x, ground + .02f, side.y), a, new float3(half * 2f + .1f, .008f, .004f), Hazard * memory, .2f);
            }
            var lamp = at - right * half - forward * half;
            Put(Part.Box, new float3(lamp.x, ground + top, lamp.y), yaw, new float3(.022f, .014f, .022f), new float3(1f, .9f, .65f), .9f * memory);
            var pennant = at + right * half + forward * half;
            Put(Part.Box, new float3(pennant.x, ground + top, pennant.y), yaw, new float3(.004f, .05f, .03f), team * memory, .3f);
        }
    }
}
