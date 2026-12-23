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
        /// <summary>
        /// Ruins pass 3 (2026-12-23, review: "the plaza is a huge, bright, flat paved disc with nothing on it ... an empty
        /// circle with ruins around the edge"). An unclaimed compound's old square, inside its ring road, gets what a
        /// shelled town square holds: rubble drifts spilling over the flags, shell craters and scorch, a burnt car or two by
        /// the kerb, a few collapsed market stalls and a broken fountain or monument. The terrain shader breaks the flagstones
        /// up into patches and darkens them (Terrain.shader, the abandoned-compound branch). Everything is instanced kit
        /// parts and ground sectors in the compound's record, so the cache replays it.
        /// </summary>
        void RuinPlaza(in ObjectiveSite site)
        {
            if (site.Headquarters != 0 && site.Owner >= 0) return;   // a held base keeps its clean hub
            var origin = new float2(site.X, site.Z);
            int seed = DistrictPlanner.StableHash(Seed, site.Id, 977);
            float turn = Hash(seed, 1) * 6.283f;
            Ctx At(float2 p, int salt) => new Ctx { X = p.x, Z = p.y, Yaw = Hash(seed, 300 + salt) * 6.283f, Seed = seed + salt * 131,
                Tint = new float3(1), Civ = new float3(.5f), Era = 1, Level = 1, Kind = DistrictKind.Industrial,
                FixedGround = true, GroundY = Ground(p.x, p.y) - .006f };
            // six stations round the square, between the central ruin and the ring road
            for (int k = 0; k < 6; k++)
            {
                float a = turn + k * 1.047f + (Hash(seed, 10 + k) - .5f) * .5f;
                float r = .36f + Hash(seed, 20 + k) * .16f;
                var p = origin + Polar(a) * r;
                if (OverWater(p)) continue;
                var c = At(p, k);
                int what = (k + (int)(Hash(seed, 2) * 6)) % 6;
                switch (what)
                {
                    case 0:   // a rubble drift: a low heap with brick dust thrown across the flags
                    case 3:
                        Module(c, Part.CollapseB, 0, 0, new float3(.20f, .055f, .15f), new float3(.80f, .77f, .72f), Hash(seed, 40 + k) * 6.28f);
                        for (int j = 0; j < 3; j++)
                        {
                            var q = p + Polar(a + 1.6f * j) * (.04f + .05f * j);
                            GroundSector(q, 0, .07f + .03f * Hash(seed, 50 + k * 3 + j), 0, 2 * math.PI, -.0011f + j * .0001f,
                                new float3(.50f, .46f, .40f) * (.9f + Hash(seed, 60 + k * 3 + j) * .12f), Yard(SurfaceKind.Soil));
                        }
                        break;
                    case 1:   // shell craters: churned soil, a dark scorched bowl and pale ejecta round the lip
                    case 4:
                        GroundSector(p, 0, .095f, 0, 2 * math.PI, -.0011f, new float3(.47f, .44f, .39f), Yard(SurfaceKind.Soil));
                        GroundSector(p, 0, .062f, 0, 2 * math.PI, -.0010f, new float3(.30f, .28f, .25f), Yard(SurfaceKind.Soil));
                        GroundSector(p, 0, .030f, 0, 2 * math.PI, -.0009f, new float3(.20f, .19f, .17f), Yard(SurfaceKind.Soil));
                        // a long scorch smear from the blast
                        var s = p + Polar(a + 2.2f) * .09f;
                        GroundSector(s, 0, .06f, 0, 2 * math.PI, -.00105f, new float3(.27f, .25f, .23f), Yard(SurfaceKind.Soil));
                        break;
                    case 2:   // collapsed market stalls: timber frames, tarps faded and fallen in
                        for (int j = 0; j < 3; j++)
                        {
                            float x = -.11f + j * .11f, z = (j % 2) * .05f;
                            var tarp = math.lerp(Tarp(seed + j * 7), new float3(.45f, .42f, .37f), .45f);
                            Module(c, Part.Box, x, z, new float3(.075f, .035f, .06f), Timber(seed + j) * .7f);
                            if (j == 1) ModuleRot(c, Part.Roof, x, z, new float3(.09f, .03f, .075f), tarp, .35f, .2f, 0, .02f);
                            else Module(c, Part.Roof, x, z, new float3(.09f, .03f, .075f), tarp, 0, .035f);
                        }
                        Module(c, Part.CollapseB, .02f, -.08f, new float3(.12f, .03f, .08f), new float3(.62f, .52f, .42f), .6f);
                        break;
                    default:   // the square's centrepiece: a dry, broken fountain or a toppled monument
                        var stone = new float3(.52f, .50f, .46f);
                        if (Hash(seed, 3) < .5f)
                        {
                            Module(c, Part.Cylinder, 0, 0, new float3(.17f, .025f, .17f), stone * .9f);
                            Module(c, Part.Cylinder, 0, 0, new float3(.14f, .006f, .14f), new float3(.30f, .29f, .26f), 0, .024f);   // dry silt in the basin
                            Module(c, Part.Cylinder, 0, 0, new float3(.035f, .07f, .035f), stone);
                            Module(c, Part.Box, .07f, .05f, new float3(.05f, .02f, .03f), stone * .85f, .7f);   // a fallen basin stone
                        }
                        else
                        {
                            Module(c, Part.Box, 0, 0, new float3(.09f, .05f, .09f), stone * .92f);
                            Module(c, Part.Cylinder, 0, 0, new float3(.035f, .07f, .035f), stone, 0, .05f);   // the broken shaft
                            ModuleRot(c, Part.Cylinder, .09f, .04f, new float3(.032f, .11f, .032f), stone * .95f, 1.5708f, 0, .4f);   // the toppled top
                        }
                        GroundSector(p, 0, .10f, 0, 2 * math.PI, -.0011f, new float3(.45f, .42f, .37f), Yard(SurfaceKind.Soil));
                        break;
                }
            }
            // a burnt-out car or two by the inner kerb
            for (int k = 0; k < 2; k++)
            {
                if (k == 1 && Hash(seed, 70) < .5f) break;
                float a = turn + .52f + k * 2.6f;
                var p = origin + Polar(a) * .56f;
                if (OverWater(p)) continue;
                var c = At(p, 20 + k);
                Module(c, Part.CarWreck, 0, 0, new float3(.13f), new float3(.52f, .47f, .42f), a + 1.5708f + (Hash(seed, 71 + k) - .5f) * .8f);
                GroundSector(p, 0, .07f, 0, 2 * math.PI, -.0011f, new float3(.30f, .28f, .25f), Yard(SurfaceKind.Soil));
            }
        }
    }
}
