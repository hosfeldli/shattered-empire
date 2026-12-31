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
    /// a few ground sectors and kit parts, no fires or debris speckle. Once a headquarters stands there again the site is
    /// a held base and draws as one.
    /// allruins (2026-12-23, user: "Replace all ruins with the destroyed base visual and remove the old ruins"): every
    /// ruin draws this way. A ruined city of the map (a base site that never had a headquarters) is a destroyed compound
    /// too, its wreck's tier from the city's kind and size (DestroyedTier), its pads seeded with burnt shells and rubble
    /// (DestroyedBaseParcel); a small site (energy, radar, depot...) is its facility's wreck on a scorched yard
    /// (DestroyedSmallSite). The old town ruin kit (ruined houses, halls, frames, yards) is gone.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        static readonly float3 RazedSoot = new float3(.30f, .29f, .27f);
        static readonly float3 RazedAsh = new float3(.40f, .385f, .36f);

        /// <summary>A base site drawn as a destroyed compound: no headquarters stands there (a ruined city of the map, or a
        /// base whose headquarters fell). Client-only: the rules still read the site's kind, tier and history.</summary>
        internal static bool DestroyedLook(in ObjectiveSite s) => s.IsBase && s.Headquarters == 0;

        /// <summary>The tier of a destroyed compound's wrecked headquarters: the tier that fell, else (a ruined city that
        /// never held one) by the city's kind and parcel ring, seeded so neighbouring towns of a kind differ.</summary>
        internal static int DestroyedTier(in ObjectiveSite s)
        {
            if (s.Razed) return math.clamp(s.RazedTier, 1, 3);
            int t = s.Kind switch { "metro" => 3, "industrial" or "military" or "coastal" or "research" => 2, _ => 1 };
            if (s.Parcels != null && s.Parcels.Length > 10) t++;
            uint h = (uint)DistrictPlanner.StableHash(17, s.Tile, 991);
            if (t < 3 && (h & 7) < 2) t++;   // a quarter of them one step up
            return math.clamp(math.max(t, s.Tier), 1, 3);
        }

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
            string key = StagedKey("town", DestroyedTier(site));
            if (key != null && ModelLibrary.Get("Bld_" + key + "_s3") != null)
                PutStaged(key, 3, new float3(c.X, c.GroundY, c.Z), c.Yaw, new float3(1), c.Tint);
            else
            {
                Module(c, Part.RubbleC, -.05f, -.08f, new float3(.46f, .22f, .40f), new float3(.86f));
                Module(c, Part.CollapseB, .18f, .2f, new float3(.42f, .16f, .32f), new float3(.82f), .3f);
            }
            // scorch under and round the wreck
            var at = new float2(site.X, site.Z);
            if (!OverWater(at))
            {
                GroundSector(at, 0, .50f, 0, 2 * math.PI, -.0026f, RazedSoot * tint, Yard(SurfaceKind.Soil));
                GroundSector(at, .50f, .62f, 0, 2 * math.PI, -.0025f, RazedAsh * tint, Yard(SurfaceKind.Soil));
            }
            // a captured base without a new headquarters yet flies its new owner's flag on the wreck's forecourt
            if (site.Owner >= 0) { var f = c; f.Civ = CivColor(site.Owner).xyz; Flag(f, -.31f, .40f, .48f); }
        }

        /// <summary>
        /// The destroyed compound's ground (ComposeBasePresentationSteps for a razed site): the ground the base had (2026-12-30,
        /// user: "Why does the ground texture change?": the gravel hardstand, plaza, lots and lanes of BaseHardstandSteps, not
        /// the old concrete slab), its lots worn (no team paint, no lamps), with soot, shell craters, and the perimeter line as
        /// broken rubble with the odd toppled barrier on top.
        /// </summary>
        System.Collections.Generic.IEnumerator<bool> DestroyedBaseGroundSteps(ObjectiveSite site, BaseParcel[] lots, float2[] nodes)
        {
            var origin = new float2(site.X, site.Z);
            int seed = DistrictPlanner.StableHash(Seed, site.Id, 983);
            float memory = site.Memory ? .62f : 1f;
            float foundation = FoundationRadius(origin, lots);
            int fallen = DestroyedTier(site), slots = 3 + (fallen - 1) * 2;   // the lots its tier had open (server: 3 / 5 / 7)
            if (Scheme) { var hardstand = BaseHardstandSteps(site, origin, nodes, foundation, fallen, default, 0f, memory, false); while (hardstand.MoveNext()) yield return false; }
            else
            {
            GroundSector(origin, 0, foundation - .14f, 0, 2 * math.PI, -.0050f, FoundationConcrete * .90f * memory, Yard(SurfaceKind.Concrete));
            GroundBand(origin, foundation - .40f, foundation + .16f, -.0049f, FoundationConcrete * .88f * memory, Yard(SurfaceKind.Concrete, EdgeBit));
            GroundSector(origin, 0, .92f, 0, 2 * math.PI, -.0035f, FoundationConcrete * .84f * memory, Yard(SurfaceKind.Concrete));
            }

            // the pads: bare, dirty concrete with a dull kerb; a lost facility's pad is charred (its shell stands on it)
            var order = (BaseParcel[])lots.Clone();
            System.Array.Sort(order, (a, b) => a.Tier != b.Tier ? a.Tier.CompareTo(b.Tier) : a.Id.CompareTo(b.Id));
            for (int i = 0; i < lots.Length; i++)
            {
                var lot = lots[i];
                if (ComposeOverBudget) yield return false;
                var center = new float2(lot.X, lot.Z);
                float w = lot.Width > .1f ? lot.Width : .95f, d = lot.Depth > .1f ? lot.Depth : .88f;
                bool lost = ParcelWreck(site, lot) != null;
                if (Scheme)
                {
                    float alt = (i % 2) * .0002f;
                    int rank = 0; while (rank < order.Length && order[rank].Id != lot.Id) rank++;
                    if (!lost && rank >= slots) { if (rank < 7) LockedSocketV2(center, lot.Yaw, w, d, 0, memory, alt); continue; }
                    DockingSpoke(origin, nodes[i], 0f, new float3(.5f), false, 0f, memory);
                    GroundRoundRect(center, lot.Yaw, w + .02f, d + .02f, .14f, -.0030f - alt, ApronConcrete * (lost ? .80f : .92f) * memory, Yard2(SurfaceKind.Concrete));
                    GroundRoundOutline(center, lot.Yaw, w + .02f, d + .02f, .14f, .040f, -.0026f - alt, PaintWhite * .72f * memory, Yard2(SurfaceKind.Plain), .12f);   // what is left of its painted edge
                    if (lost && !OverWater(center)) GroundSector(center, 0, .42f, 0, 2 * math.PI, -.0022f, RazedSoot * memory, Yard2(SurfaceKind.Soil));
                    continue;
                }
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
                GroundSector(origin, HqApron - .02f, HqApron + .06f + Hash(seed, 120 + k) * .16f, a0, a0 + span, -.0024f + k * .00005f, RazedSoot * (.95f + .1f * Hash(seed, 130 + k)) * memory, Yard(SurfaceKind.Soil), 10);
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

        /// <summary>What a destroyed compound's parcel holds: the facility lost there (its history), else for a ruined city
        /// that never held a base a seeded burnt shell from the city's kind ("rubble" for a heap), or null for a bare pad.</summary>
        string ParcelWreck(in ObjectiveSite site, in BaseParcel parcel)
        {
            if (!string.IsNullOrEmpty(parcel.PreviousType)) return parcel.PreviousType == "town" ? "rubble" : parcel.PreviousType;
            if (site.Razed) return null;   // a fallen base's empty pads stay bare
            float h = Hash(DistrictPlanner.StableHash(Seed, parcel.Id, 737), 1);
            if (h >= .62f) return null;
            if (h >= .44f) return "rubble";
            string[] pool = site.Kind switch
            {
                "metro" => MetroWrecks, "industrial" => IndustrialWrecks, "military" => MilitaryWrecks,
                "coastal" => CoastalWrecks, "research" => ResearchWrecks, _ => TownWrecks,
            };
            return pool[(int)(Hash(DistrictPlanner.StableHash(Seed, parcel.Id, 739), 2) * pool.Length) % pool.Length];
        }
        static readonly string[] TownWrecks = { "depot", "barracks", "repair_point", "guard_post", "power_plant" };
        static readonly string[] MetroWrecks = { "advanced_lab", "power_plant", "depot", "barracks", "motor_works" };
        static readonly string[] IndustrialWrecks = { "motor_works", "power_plant", "depot", "heavy_weapons" };
        static readonly string[] MilitaryWrecks = { "barracks", "bunker", "artillery_post", "heavy_weapons", "fort" };
        static readonly string[] CoastalWrecks = { "depot", "motor_works", "power_plant", "aa_battery" };
        static readonly string[] ResearchWrecks = { "advanced_lab", "sensor_post", "power_plant", "missile_silo" };

        /// <summary>A destroyed compound's parcel: the burnt-out shell standing on it (ParcelWreck), a rubble heap, or a bare pad.</summary>
        void DestroyedBaseParcel(in BaseParcel parcel, in ObjectiveSite site)
        {
            string wreck = ParcelWreck(site, parcel);
            if (wreck == null) return;
            int seed = DistrictPlanner.StableHash(Seed, parcel.Id, 733);
            var c = new Ctx { X = parcel.X, Z = parcel.Z, Yaw = parcel.Yaw, Seed = seed, Tint = new float3(site.Memory ? .62f : .9f), Civ = new float3(.5f), Era = 1, Level = 1,
                Kind = DistrictKind.Industrial, FixedGround = true, GroundY = Ground(parcel.X, parcel.Z) - .01f };
            if (wreck == "rubble" || !HistoricalFacility(c, wreck)) RubbleHeap(c);
        }

        /// <summary>A heap of broken masonry where a building stood (two or three rubble mounds, seeded).</summary>
        void RubbleHeap(in Ctx c)
        {
            float turn = Hash(c.Seed, 3) * 6.283f;
            Module(c, Part.CollapseB, 0, -.05f, new float3(.50f + Hash(c.Seed, 4) * .1f, .18f, .42f), new float3(.86f), turn);
            Module(c, Hash(c.Seed, 5) < .5f ? Part.RubbleA : Part.RubbleC, .2f, .22f, new float3(.3f, .12f, .26f), new float3(.82f), turn + 1.1f);
            if (Hash(c.Seed, 6) < .5f) Module(c, Part.RubbleA, -.24f, .2f, new float3(.22f, .09f, .2f), new float3(.78f), turn + 2.3f);
        }

        /// <summary>
        /// A small objective site (energy, radar, supply, defense, repair: no compound) as a destroyed post: its facility's
        /// wreck (a staged model's destroyed stage) on a scorched, cratered yard with a short broken rubble ring, sized to
        /// the site's radius and seeded per site; the owner's flag when held.
        /// </summary>
        void DestroyedSmallSite(in ObjectiveSite site)
        {
            int seed = DistrictPlanner.StableHash(Seed, site.Tile, 47);
            float yaw = Hash(seed, 5) * 6.283f;
            float tint = site.Memory ? .69f : 1f;
            float scale = math.clamp(site.Radius > .1f ? site.Radius / .91f : 1f, .8f, 1.3f);
            var at = new float2(site.X, site.Z);
            var c = new Ctx
            {
                X = site.X, Z = site.Z, Yaw = yaw, Seed = seed, Tint = new float3(tint * .94f), Civ = CivColor(site.Owner).xyz,
                Era = 1, Level = 1, Kind = DistrictKind.Industrial, FixedGround = true, GroundY = BuildingDatum(site.X, site.Z, yaw), Scale = scale,
            };
            if (!OverWater(at))
            {
                GroundSector(at, 0, .44f * scale, 0, 2 * math.PI, -.0026f, RazedSoot * tint, Yard(SurfaceKind.Soil), 12);
                GroundSector(at, .44f * scale, .56f * scale, 0, 2 * math.PI, -.0025f, RazedAsh * tint, Yard(SurfaceKind.Soil), 12);
            }
            string type = site.Kind switch
            {
                "radar" => "sensor_post", "energy" => "power_plant", "defense" => "bunker",
                "repair" => "repair_point", "supply" => "depot", _ => "depot",
            };
            string key = StagedKey(type, 1);
            if (key != null && ModelLibrary.Get("Bld_" + key + "_s3") != null)
                PutStaged(key, 3, new float3(c.X, c.GroundY, c.Z), yaw, new float3(.8f * scale), c.Tint);
            else RubbleHeap(c);
            // a few heaps round the yard edge, with gaps, and a crater or two
            int heaps = 3 + (int)(Hash(seed, 7) * 3);
            for (int k = 0; k < heaps; k++)
            {
                float a = yaw + k * (2f * math.PI / heaps) + (Hash(seed, 60 + k) - .5f) * .5f;
                var p = at + Polar(a) * (.50f + Hash(seed, 70 + k) * .08f) * scale;
                if (OverWater(p) || RoadCurve.RoadDistance(world, p, out _, out _) < .1f) continue;
                var r = new Ctx { X = p.x, Z = p.y, Yaw = a, Seed = seed + k * 131, Tint = new float3(tint), Civ = new float3(.5f),
                    Era = 1, Level = 1, Kind = DistrictKind.Industrial, FixedGround = true, GroundY = Ground(p.x, p.y) - .01f };
                Module(r, k % 2 == 0 ? Part.CollapseB : Part.RubbleA, 0, 0, new float3(.18f + Hash(seed, 80 + k) * .1f, .05f, .08f), new float3(.62f, .58f, .52f), 1.5708f);
            }
            for (int k = 0; k < 2; k++)
            {
                var p = at + Polar(Hash(seed, 90 + k) * 6.283f) * (.25f + Hash(seed, 95 + k) * .25f) * scale;
                if (OverWater(p) || Hash(seed, 99 + k) < .35f) continue;
                GroundSector(p, 0, .10f, 0, 2 * math.PI, -.0011f, new float3(.47f, .44f, .39f) * tint, Yard(SurfaceKind.Soil));
                GroundSector(p, 0, .055f, 0, 2 * math.PI, -.0010f, new float3(.22f, .21f, .19f) * tint, Yard(SurfaceKind.Soil));
            }
            if (Hash(seed, 9) < .45f) Module(c, Part.CarWreck, .40f, .30f, new float3(.13f), new float3(.42f, .39f, .36f) * tint, Hash(seed, 10) * 6.28f);
            if (site.Owner >= 0) Flag(c, -.30f, .30f, .42f);
        }

        /// <summary>A ruin record outside the action game (the menu's legacy world): the lost building's wreck (its staged
        /// destroyed stage) on a scorched patch, else a rubble heap.</summary>
        void RuinTile(int t, float cx, float cz, string type)
        {
            int seed = DistrictPlanner.StableHash(Seed, t, 51);
            float yaw = Hash(seed, 5) * 6.283f;
            var c = new Ctx { X = cx, Z = cz, Yaw = yaw, Seed = seed, Tint = new float3(.9f), Civ = new float3(.5f), Era = 1, Level = 1,
                Kind = DistrictKind.Industrial, FixedGround = true, GroundY = Ground(cx, cz) - .01f };
            var at = new float2(cx, cz);
            if (!OverWater(at)) GroundSector(at, 0, .48f, 0, 2 * math.PI, -.0026f, RazedSoot, Yard(SurfaceKind.Soil), 12);
            string kind = type == "base" ? "town" : type == "outpost" ? "fort" : type;
            string key = StagedKey(kind ?? "", 1);
            if (key != null && ModelLibrary.Get("Bld_" + key + "_s3") != null)
                PutStaged(key, 3, new float3(cx, c.GroundY, cz), yaw, new float3(kind == "town" ? .9f / HqScale : 1f), c.Tint);   // (a lone ruin has no plaza: at its old size)
            else RubbleHeap(c);
        }
    }
}
