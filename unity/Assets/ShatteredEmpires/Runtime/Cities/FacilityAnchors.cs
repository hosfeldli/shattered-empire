using System.Collections.Generic;
using Unity.Mathematics;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/readable (2026-12-23, user: "the upgrade icons on buildings need to be done correctly as well"): where each
    /// facility model carries its rank badge, the screen-facing level badge drawn by UnitRenderer.RankBadges.cs. It replaced
    /// the flat roof plaques, which faced the building's yaw, lay on ridges and sloped roofs and overlapped roof details.
    /// <para>
    /// <see cref="RankBadge"/> is the per-model anchor: model key (the staged model's name, as in Bld_&lt;key&gt;_s0) to a
    /// point in the model's recipe frame (map units, before the building's yaw: x right, y up from the slab, z toward the
    /// front). The badge's bottom edge sits on that point and the badge stands up the screen from it, so put the anchor
    /// just above the highest roof detail. A model without an entry gets an automatic anchor: above the middle of its roof
    /// at the roof's highest point (CityRenderer.RankAnchorOf). The art lanes move a badge by adding or editing an entry
    /// here; nothing else needs to change.
    /// </para>
    /// <see cref="Placed"/> is filled while the cells compose (building id to the anchor's map position). The renderer
    /// reads each building's live level from the structure store every frame, so the badge always shows the true level.
    /// </summary>
    public static class FacilityAnchors
    {
        /// <summary>Per-model rank badge anchors (recipe frame, map units). Empty entries fall back to the automatic anchor.</summary>
        public static readonly Dictionary<string, float3> RankBadge = new Dictionary<string, float3>
        {
            // e.g. ["motor_works"] = new float3(0f, .62f, .1f),
            // base kit (2026-12-30): over the main roof, not up at the height of the control tower or the service tower
            ["airfield"] = new float3(-.10f, .47f, -.29f),      // the hangar's roof sign
            ["missile_silo"] = new float3(.39f, .36f, .17f),    // the control bunker, clear of the missile's way up
        };

        /// <summary>Building id to the badge anchor's map position (x, y, z), recorded when the building's cell is composed.</summary>
        public static readonly Dictionary<int, float3> Placed = new Dictionary<int, float3>();

        /// <summary>Clears the recorded anchors (a new match or a reload of the world).</summary>
        public static void Reset() => Placed.Clear();
    }
}
