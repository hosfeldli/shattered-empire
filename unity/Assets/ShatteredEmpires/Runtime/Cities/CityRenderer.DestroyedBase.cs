using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Destroyed bases (2026-12-23, user: "Don't have ruins appear when you destroy a player's base, just leave it as a
    /// destroyed base"). A base whose headquarters fell (server actionGame.loseBuilding: site.razedAt, wire `razed`) is
    /// no longer drawn as a ruined city. The wrecked headquarters (the HQ model's destroyed stage s3, at the tier that
    /// fell) stands on its pad; the compound's slab, roads and socket pads stay, scorched and cratered; each lost
    /// facility is its burnt-out shell on its parcel (HistoricalFacility); the perimeter line is broken rubble. Calm:
    /// a few ground sectors and kit parts, no fires or debris speckle. A generated ruined city (never settled) is
    /// unchanged. Once a headquarters stands there again the site is a held base and draws as one.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        static readonly float3 RazedSoot = new float3(.30f, .29f, .27f);
        static readonly float3 RazedAsh = new float3(.40f, .385f, .36f);

        /// <summary>The wrecked headquarters on its pad (ComposeOldWorld, the site's own tile).</summary>
        void DestroyedHeadquarters(in ObjectiveSite site)
        {
            int seed = DistrictPlanner.StableHash(Seed, site.Tile, 49);
            float yaw = site.Parcels != null && site.Parcels.Length > 0 ? site.Parcels[0].Yaw : Hash(seed, 5) * 6.283f;
            if (site.Parcels != null) foreach (var p in site.Parcels) if (p.Id == 0) { yaw = p.Yaw; break; }
            float tint = site.Memory ? .69f : 1f;
            var c = new Ctx
            {
                X = site.X, Z = site.Z, Yaw = yaw, Seed = seed, Tint = new float3(tint * .94f), Civ = new float3(.5f),
                Era = 1, Level = 1, Kind = DistrictKind.Civic, FixedGround = true, GroundY = BuildingDatum(site.X, site.Z, yaw),
            };
            string key = StagedKey("town", site.RazedTier);
            if (key != null && ModelLibrary.Get("Bld_" + key + "_s3") != null)
                PutStaged(key, 3, new float3(c.X, c.GroundY, c.Z), c.Yaw, new float3(1), c.Tint);
            else
            {
                Module(c, Part.Broken, -.05f, -.08f, new float3(.46f, .30f, .40f), new float3(.86f));
                Module(c, Part.CollapseB, .18f, .2f, new float3(.42f, .16f, .32f), new float3(.82f), .3f);
            }
            // scorch under and round the wreck; a burnt-out vehicle on the forecourt
            var at = new float2(site.X, site.Z);
            if (!OverWater(at))
            {
                GroundSector(at, 0, .50f, 0, 2 * math.PI, -.0026f, RazedSoot * tint, Yard(SurfaceKind.Soil));
                GroundSector(at, .50f, .62f, 0, 2 * math.PI, -.0025f, RazedAsh * tint, Yard(SurfaceKind.Soil));
            }
            Module(c, Part.CarWreck, .38f, .46f, new float3(.13f), new float3(.42f, .39f, .36f) * tint, Hash(seed, 9) * 6.28f);
            // a captured base without a new headquarters yet flies its new owner's flag on the wreck's forecourt
            if (site.Owner >= 0) { var f = c; f.Civ = CivColor(site.Owner).xyz; Flag(f, -.31f, .40f, .48f); }
        }

        /// <summary>
        /// The destroyed compound's ground (ComposeBasePresentationSteps for a razed site): the slab and hub plaza, darker
        /// and blast-marked, every socket pad kept as a bare scorched pad (no team paint, no lamps), shell craters, and the
        /// perimeter line as broken rubble with the odd toppled barrier.
        /// </summary>
        void DestroyedBaseGround(in ObjectiveSite site, BaseParcel[] lots)
        {
            var origin = new float2(site.X, site.Z);
            int seed = DistrictPlanner.StableHash(Seed, site.Id, 983);
            float memory = site.Memory ? .62f : 1f;
            float foundation = FoundationRadius(origin, lots);
            GroundSector(origin, 0, foundation - .14f, 0, 2 * math.PI, -.0050f, FoundationConcrete * .90f * memory, Yard(SurfaceKind.Concrete));
            GroundBand(origin, foundation - .40f, foundation + .16f, -.0049f, FoundationConcrete * .88f * memory, Yard(SurfaceKind.Concrete, EdgeBit));
            GroundSector(origin, 0, .92f, 0, 2 * math.PI, -.0035f, FoundationConcrete * .84f * memory, Yard(SurfaceKind.Concrete));

            // the pads: bare, dirty concrete with a dull kerb; a lost facility's pad is charred (its shell stands on it)
            foreach (var lot in lots)
            {
                var center = new float2(lot.X, lot.Z);
                float w = lot.Width > .1f ? lot.Width : .95f, d = lot.Depth > .1f ? lot.Depth : .88f;
                bool lost = !string.IsNullOrEmpty(lot.PreviousType);
                // (review of the first captures: a pad a shade off the slab did not read; the kerb is a dark, broken line)
                GroundRoundRect(center, lot.Yaw, w + .08f, d + .08f, .14f, -.0030f, (lost ? math.lerp(PadConcrete, RazedSoot, .45f) : PadConcrete * .84f) * memory, Yard(SurfaceKind.Concrete));
                GroundRoundOutline(center, lot.Yaw, w + .08f, d + .08f, .14f, .03f, -.0026f, KerbConcrete * .50f * memory, Yard(SurfaceKind.Concrete), .12f);
                if (lost && !OverWater(center))
                    GroundSector(center, 0, .42f, 0, 2 * math.PI, -.0022f, RazedSoot * memory, Yard(SurfaceKind.Soil));
            }

            // blast scorch where the headquarters burned: broken arcs of soot round its pad, and fire-blackened patches
            // across the slab (a few overlapping discs each, so no patch is a clean circle)
            for (int k = 0; k < 3; k++)
            {
                float a0 = Hash(seed, 100 + k) * 6.283f, span = .9f + Hash(seed, 110 + k) * .9f;
                GroundSector(origin, .60f, .80f + Hash(seed, 120 + k) * .2f, a0, a0 + span, -.0024f + k * .00005f, RazedSoot * (.95f + .1f * Hash(seed, 130 + k)) * memory, Yard(SurfaceKind.Soil), 10);
            }
            for (int k = 0; k < 6; k++)
            {
                float a = Hash(seed, 140 + k) * 6.283f, r = 1.0f + Hash(seed, 150 + k) * math.max(.2f, foundation - 1.5f);
                var p = origin + Polar(a) * r;
                if (OverWater(p)) continue;
                for (int j = 0; j < 3; j++)
                {
                    var q = p + Polar(a + j * 2.1f + Hash(seed, 160 + k * 3 + j)) * (j == 0 ? 0 : .09f + .06f * Hash(seed, 170 + k * 3 + j));
                    GroundSector(q, 0, (j == 0 ? .2f : .12f) + .08f * Hash(seed, 180 + k * 3 + j), 0, 2 * math.PI, -.0016f + j * .00005f,
                        math.lerp(RazedSoot, RazedAsh, .35f * j) * memory, Yard(SurfaceKind.Soil), 12);
                }
            }

            // shell craters across the slab: churned soil, a dark bowl, pale ejecta (as on a shelled square)
            for (int k = 0; k < 7; k++)
            {
                float a = Hash(seed, 10 + k) * 6.283f, r = .95f + Hash(seed, 20 + k) * math.max(.2f, foundation - 1.3f);
                var p = origin + Polar(a) * r;
                if (OverWater(p) || RoadCurve.RoadDistance(world, p, out _, out _) < .05f) continue;
                float s = 1.5f + Hash(seed, 30 + k) * .7f;
                GroundSector(p, 0, .10f * s, 0, 2 * math.PI, -.0011f, new float3(.47f, .44f, .39f) * memory, Yard(SurfaceKind.Soil));
                GroundSector(p, 0, .066f * s, 0, 2 * math.PI, -.0010f, new float3(.29f, .27f, .24f) * memory, Yard(SurfaceKind.Soil));
                GroundSector(p, 0, .032f * s, 0, 2 * math.PI, -.0009f, new float3(.19f, .18f, .16f) * memory, Yard(SurfaceKind.Soil));
            }

            // the perimeter: what is left of the wall line, heaps of broken masonry and bags in short runs, with gaps
            float radius = foundation + .16f;
            float turn = Hash(seed, 1) * 6.283f;
            const int Stations = 14;
            for (int k = 0; k < Stations; k++)
            {
                if (Hash(seed, 40 + k) < .3f) continue;   // breached
                float a = turn + k * (2f * math.PI / Stations) + (Hash(seed, 50 + k) - .5f) * .2f;
                var p = origin + Polar(a) * radius;
                if (OverWater(p) || RoadCurve.RoadDistance(world, p, out _, out _) < .14f) continue;
                var c = new Ctx { X = p.x, Z = p.y, Yaw = a, Seed = seed + k * 131, Tint = new float3(memory), Civ = new float3(.5f),
                    Era = 1, Level = 1, Kind = DistrictKind.Industrial, FixedGround = true, GroundY = Ground(p.x, p.y) - .01f };
                float len = .22f + Hash(seed, 60 + k) * .16f;
                Module(c, Part.CollapseB, 0, 0, new float3(len, .05f, .08f), new float3(.62f, .58f, .52f), 1.5708f);
                if (Hash(seed, 70 + k) < .45f)   // a toppled barrier block
                    ModuleRot(c, Part.Concrete, .06f, (Hash(seed, 80 + k) - .5f) * .12f, new float3(.10f, .05f, .035f), BarrierConcrete * .9f,
                        1.2f, Hash(seed, 90 + k) * .4f, Hash(seed, 95 + k) * 6f);
                GroundSector(p, 0, .12f, 0, 2 * math.PI, -.0012f, new float3(.50f, .46f, .40f) * memory, Yard(SurfaceKind.Soil));
            }
        }

        /// <summary>A destroyed base's parcel: the lost facility's burnt-out shell, or nothing on a pad that never held one.</summary>
        void DestroyedBaseParcel(in BaseParcel parcel)
        {
            if (string.IsNullOrEmpty(parcel.PreviousType) || parcel.PreviousType == "town") return;
            int seed = DistrictPlanner.StableHash(Seed, parcel.Id, 733);
            var c = new Ctx { X = parcel.X, Z = parcel.Z, Yaw = parcel.Yaw, Seed = seed, Tint = new float3(.9f), Civ = new float3(.5f), Era = 1, Level = 1,
                Kind = DistrictKind.Industrial, FixedGround = true, GroundY = Ground(parcel.X, parcel.Z) - .01f };
            if (!HistoricalFacility(c, parcel.PreviousType))
            {
                Module(c, Part.CollapseB, 0, -.05f, new float3(.52f, .2f, .44f), new float3(.86f));
                Module(c, Part.CollapseB, .2f, .22f, new float3(.3f, .12f, .26f), new float3(.82f), 1.1f);
            }
        }
    }
}
