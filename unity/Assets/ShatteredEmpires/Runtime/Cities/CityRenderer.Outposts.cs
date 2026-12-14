using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Outposts as mini-bases (outpost art, 0.8.1; user: "improve the outpost designs since they are supposed to be
    /// mini-bases"). The fort model grows with the outpost's tier (Bld_fort, Bld_fort_t2, Bld_fort_t3; CityRenderer.Defenses
    /// / StagedModels). Around it this file lays the compound in the held base's ground language (SEBaseYard flag bits):
    /// <list type="bullet">
    /// <item>a trodden gravel apron out to the plot ring (tier 2+) with a ragged edge, weathered concrete under the walls,
    /// and a ring track round them, like the base's ring road;</item>
    /// <item>each plot facility (Materials Processor, Energy Generator, Barracks on an outpost plot) gets a lane from the
    /// ring track instead of a gravel path to the nearest base, and no town parking lots;</item>
    /// <item>a destroyed outpost (the server leaves a "fort" ruin) keeps its tier's destroyed stage (s3) on a scorched
    /// yard, where the action RTS otherwise draws no ruins.</item>
    /// </list>
    /// Presentation only: no footprint, collision or gameplay data changes. Ground pieces are draped quads in the cell's
    /// street mesh, rebuilt with the cell (the outpost's level and the plot's own record dirty them).
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>Where each outpost was last drawn, by tile: map x, z, yaw and its tier (for its ruin).</summary>
        readonly Dictionary<int, float4> outpostSpots = new Dictionary<int, float4>();

        const float OutpostRing = .76f, OutpostRingHalf = .05f;

        /// <summary>The compound ground of an outpost of the given tier, centred at p.</summary>
        void OutpostYard(in BuildingRecord b, float2 p, int level)
        {
            if (OverWater(p)) return;
            float m = b.Memory ? .62f : 1f;
            const float Tau = 2 * math.PI;
            // trodden gravel and dirt to the plot ring (tier 2+: room for the plots), its rim broken into the grass
            float apron = level >= 2 ? 1.9f : 1.08f;
            var gravel = YardGravel * .84f * m;
            GroundSector(p, 0, apron - .34f, 0, Tau, -.0047f, gravel, Yard(SurfaceKind.Soil));
            GroundBand(p, apron - .46f, apron + .12f, -.0046f, gravel, Yard(SurfaceKind.Soil, EdgeBit));
            // weathered concrete under the walls, breaking up before the ring track
            var slab = FoundationConcrete * .94f * m;
            GroundSector(p, 0, .52f, 0, Tau, -.0040f, slab, Yard(SurfaceKind.Concrete));
            GroundBand(p, .44f, .70f, -.0039f, slab, Yard(SurfaceKind.Concrete, EdgeBit));
            // the ring track round the walls: gravel at tier 1, a concrete lane with wheel paths from tier 2
            if (level >= 2) GroundBand(p, OutpostRing - OutpostRingHalf, OutpostRing + OutpostRingHalf, -.0036f, CausewayConcrete * m, Yard(SurfaceKind.Concrete, LaneBit));
            else GroundBand(p, OutpostRing - OutpostRingHalf * .8f, OutpostRing + OutpostRingHalf * .8f, -.0036f, PathGravel * .9f * m, SurfaceKind.Soil);
        }

        /// <summary>A plot facility's lane from its outpost's ring track; false when its outpost is not known here.</summary>
        bool OutpostPlotLane(in BuildingRecord b, float2 p)
        {
            if (!structures.Buildings.TryGetValue(b.OutpostId, out var fort) || !fort.HasPosition) return false;
            var f = outpostSpots.TryGetValue(fort.Tile, out var spot) ? spot.xy : new float2(fort.X, fort.Z);
            f.x = world.Grid.NearX(f.x, p.x);
            var dir = math.normalizesafe(p - f);
            float length = math.distance(p, f);
            var start = f + dir * (OutpostRing - OutpostRingHalf * .5f);
            var end = p - dir * .40f;
            float run = math.distance(start, end);
            if (run < .02f || math.dot(end - start, dir) <= 0) return true;
            float m = b.Memory ? .62f : 1f;
            bool paved = fort.Level >= 2;
            var color = paved ? CausewayConcrete * m : PathGravel * .9f * m;
            var kind = paved ? Yard(SurfaceKind.Concrete, LaneBit) : SurfaceKind.Soil;
            var side = new float2(-dir.y, dir.x);
            int pieces = Mathf.Clamp(Mathf.CeilToInt(run / .2f), 1, 16);
            for (int k = 0; k < pieces; k++)
            {
                var a = math.lerp(start, end, k / (float)pieces);
                var c = math.lerp(start, end, (k + 1) / (float)pieces);
                if (OverWater(a) || OverWater(c)) continue;
                RoadStrip(a, c, side, side, -.042f, .042f, float.NegativeInfinity, -.0036f, color, kind);
            }
            // a worn gravel forecourt where the lane meets the facility
            GroundSector(end, 0, .16f, 0, 2 * math.PI, -.0041f, YardGravel * .8f * m, Yard(SurfaceKind.Soil));
            return true;
        }

        /// <summary>A destroyed outpost on tile t: its tier's destroyed stage on a scorched yard (action RTS only).</summary>
        bool OutpostRuin(int t)
        {
            if (!Ruins.TryGetValue(t, out var ruin) || (ruin.Type != "fort" && ruin.Type != "outpost") || hasBuildingAt(t)) return false;
            if (!outpostSpots.TryGetValue(t, out var s)) s = new float4(world.Grid.CenterX(t), world.Grid.CenterZ(t), 0, 1);
            string key = StagedKey("fort", (int)s.w);
            if (key == null || ModelLibrary.Get("Bld_" + key + "_s3") == null) return false;
            var p = s.xy;
            if (OverWater(p)) return false;
            PutStaged(key, 3, new float3(p.x, DefenseDatum(p.x, p.y, .3f), p.y), s.z, new float3(1), new float3(.94f));
            var ash = new float3(.33f, .31f, .28f);
            GroundSector(p, 0, .62f, 0, 2 * math.PI, -.0047f, ash, Yard(SurfaceKind.Soil));
            GroundBand(p, .5f, .95f, -.0046f, ash, Yard(SurfaceKind.Soil, EdgeBit));
            return true;
        }
    }
}
