using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// The ruin of a "fort" (fb/nooutpost, 2026-12-24: the buildable Outpost left the game; the user asked for Field Repair
    /// in its place). "fort" stays the ruin art of Military Installation sites and of an older replay's destroyed outposts:
    /// the fort model's destroyed stage (s3) on a scorched yard, where the action RTS otherwise draws no ruins.
    /// Presentation only.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>A destroyed outpost on tile t: its tier's destroyed stage on a scorched yard (action RTS only).</summary>
        bool OutpostRuin(int t)
        {
            if (!Ruins.TryGetValue(t, out var ruin) || (ruin.Type != "fort" && ruin.Type != "outpost") || hasBuildingAt(t)) return false;
            var s = new float4(world.Grid.CenterX(t), world.Grid.CenterZ(t), 0, 1);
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
