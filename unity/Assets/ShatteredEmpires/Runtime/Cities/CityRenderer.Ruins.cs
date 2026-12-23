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

        /// <summary>
        /// Ruins pass 2 (2026-12-22, coordinator: "rubble and debris around ruins ... so it sits in the world"): dust and
        /// scorch on the ground round a ruin, a few soft overlapping discs at a module's local position (lx, lz, radius r in
        /// the recipe's frame): one charred patch where the fire was and settled brick dust thrown past the plot edge. Ground
        /// sectors join the cell's ground batches (no extra draw calls).
        /// </summary>
        void RuinGround(in Ctx c, float lx, float lz, float r)
        {
            float k = S(c);
            math.sincos(c.Yaw, out float sn, out float cs);
            lx *= k; lz *= k; r *= k * .7f;   // after2 review: full-size discs read as grey puddles round every ruin
            float x = c.X + lx * cs + lz * sn, z = c.Z - lx * sn + lz * cs;
            for (int j = 0; j < 4; j++)
            {
                float a = Hash(c.Seed, 900 + j) * 6.283f, d = j == 0 ? r * .15f : r * (.35f + Hash(c.Seed, 910 + j) * .45f);
                var at = new float2(x + math.sin(a) * d, z + math.cos(a) * d);
                if (OverWater(at)) continue;
                float rad = r * (j == 0 ? .5f : .26f + Hash(c.Seed, 920 + j) * .22f);
                var col = j == 0 ? new float3(.37f, .34f, .30f) : new float3(.56f, .51f, .43f) * (.9f + Hash(c.Seed, 930 + j) * .12f);
                GroundSector(at, 0, rad, 0, 2 * math.PI, -.0012f + j * .0001f, col, Yard(SurfaceKind.Soil));
            }
        }

        /// <summary>A burnt-out car hulk beside a ruin, now and then (ruins pass 2: sparingly, a few per city).</summary>
        void RuinWreck(in Ctx c, float lx, float lz, int salt, float chance)
        {
            if (Hash(c.Seed, 950 + salt) >= chance) return;
            Module(c, Part.CarWreck, lx, lz, new float3(.13f), new float3(.52f, .47f, .42f), Hash(c.Seed, 960 + salt) * 6.28f);
        }
    }
}
