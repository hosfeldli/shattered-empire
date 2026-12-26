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
    /// - A base's gravel apron widens with its tier (fb/baseclean 2026-12-24: the decorative perimeter ring of sandbags,
    ///   barriers and bastion walls is gone; the server's city wall is the only perimeter, CityRenderer.Walls.cs).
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

        static readonly float3 BarrierConcrete = new float3(.60f, .59f, .55f);
        static readonly float3 Gravel = new float3(.43f, .41f, .37f);

        /// <summary>The gravel apron round a held base's foundation and the rubble of its destroyed wall pieces.</summary>
        void BasePerimeter(ObjectiveSite site, BaseParcel[] lots, float2 origin, float foundation, int tier, float3 team, float memory)
        {
            // ruins pass 3 (2026-12-23, user: "add better walls to cities for when their defenses are upgraded"): the
            // perimeter upgrade (server site.defenseLevel 1..3, actionBases 'defenses') raises the wall too, not only
            // the turrets: whichever of the base tier and the perimeter level is higher sets the wall
            tier = Mathf.Clamp(Mathf.Max(tier, site.DefenseLevel), 1, 3);
            float apron = tier == 1 ? 0f : tier == 2 ? .26f : .40f;
            // the apron: packed gravel outside the slab, so a higher tier reads as a larger footprint
            // (fb/baseground: in the compound scheme the hardstand itself widens with the tier, CityRenderer.BaseGround.cs)
            if (apron > 0 && !Scheme) GroundBand(origin, foundation + .06f, foundation + .10f + apron, -.0054f, Gravel * memory, Yard(SurfaceKind.Concrete, EdgeBit));
            // fb/citywalls: the wall is the server's (city_wall / city_gate pieces laid by the perimeter, CityRenderer.Walls.cs):
            // no perimeter, no wall
            WallRubble(site, origin, memory);   // fb/citywalls2: the rubble of destroyed wall pieces
        }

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
            if (ConstructionOn) return;   // fb/construct: an upgrade's scaffold is the generic site's (CityRenderer.Construction.cs)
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
