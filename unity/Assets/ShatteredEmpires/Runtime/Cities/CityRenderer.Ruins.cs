using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Ruins overhaul (2026-12-22, user: "do an overhaul of the ruins so that they are scaled better to the game"). The
    /// destroyed state of a facility on a held base: the server records the loss (actionGame.loseBuilding: site.history
    /// and a ruin on the parcel's tile), but a held compound drew a clean socket, so a building simply vanished in its
    /// dust burst. Now its burnt-out shell (the staged model's destroyed stage s3, else the historical recipe) stands on
    /// the parcel, scorched, until something is built there again (the ruin is skipped while a building occupies the
    /// tile, construction sites included). An unclaimed compound already draws its parcels' history (HistoricalBlock).
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        bool FacilityRuin(int t)
        {
            if (!Ruins.TryGetValue(t, out var ruin) || string.IsNullOrEmpty(ruin.Type) || hasBuildingAt(t)) return false;
            if (ruin.Type == "town" || ruin.Type == "fort" || ruin.Type == "outpost") return false;
            foreach (var site in objectiveByTile.Values)
            {
                if (site.Parcels == null || site.Headquarters == 0 || site.Owner < 0) continue;
                foreach (var p in site.Parcels)
                {
                    if (p.Tile != t || p.Id == 0) continue;
                    int seed = DistrictPlanner.StableHash(Seed, p.Id, 733);
                    // a facility on a ring parcel faces outward when it trains troops (actionBases.exitsOutward): the
                    // ruin keeps the parcel's own heading, which is close enough for a burnt-out shell
                    var c = new Ctx { X = p.X, Z = p.Z, Yaw = p.Yaw, Seed = seed, Tint = new float3(.9f), Civ = new float3(.5f), Era = 1, Level = 1,
                        Kind = DistrictKind.Industrial, FixedGround = true, GroundY = Ground(p.X, p.Z) - .01f };
                    if (!HistoricalFacility(c, ruin.Type))
                    {
                        Module(c, Part.CollapseB, 0, -.05f, new float3(.52f, .2f, .44f), new float3(.86f));
                        Module(c, Part.CollapseB, .2f, .22f, new float3(.3f, .12f, .26f), new float3(.82f), 1.1f);
                    }
                    // scorched ground round the shell
                    var ash = new float3(.34f, .32f, .29f);
                    var at = new float2(p.X, p.Z);
                    if (!OverWater(at)) GroundSector(at, 0, .5f, 0, 2 * math.PI, -.0044f, ash, Yard(SurfaceKind.Soil));
                    return true;
                }
            }
            return false;
        }
    }
}
