using System.Collections.Generic;
using System.Linq;
using SE.Core.Protocol;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    public sealed unsafe partial class CityRenderer
    {
        int ringBuildingRevision = -1;
        void InvalidateRingDistricts()
        {
            if (!ActionRts) return;
            // The compound's entrance roads are composed with the headquarters chunk but end on the edge
            // portals of the hexes around it, which can sit in neighbouring chunks: when one of those is
            // recomposed (explored, roads changed) the base is too, or its approach would stop short of
            // the half-street outside (or a stale approach would lead nowhere).
            if (dirty.Count > 0)
                foreach (var site in objectiveByTile.Values)
                {
                    if (!site.IsBase || site.Parcels == null) continue;
                    int home = world.ChunkOf(site.Tile);
                    if (dirty.Contains(home)) continue;
                    for (int ring = 0; ring < 4 && !dirty.Contains(home); ring++)   // out to the portals past CompoundSkipRadius
                        for (int k = 0; k < 12; k++)
                        {
                            float a = k * math.PI / 6, r = 1.6f + ring * .9f;
                            int tile = world.Grid.TileAt(site.X + math.sin(a) * r, site.Z + math.cos(a) * r);
                            if (tile >= 0 && dirty.Contains(world.ChunkOf(tile))) { dirty.Add(home); break; }
                        }
                }
            if (ringBuildingRevision == structures.Revision) return;
            ringBuildingRevision = structures.Revision;
            foreach (var site in objectiveByTile.Values)
                if (site.Parcels != null && site.Parcels.Any(p => dirty.Contains(world.ChunkOf(p.Tile))))
                    dirty.Add(world.ChunkOf(site.Tile));
        }
        readonly Dictionary<int, ResourcePickup> pickups = new Dictionary<int, ResourcePickup>();
        // B5 (client phase 3): SetPickups runs every frame; it allocated a set, a LINQ closure and an array each time
        readonly HashSet<int> pickupSeen = new HashSet<int>();
        readonly List<int> pickupGone = new List<int>();

        public void SetPickups(IEnumerable<ResourcePickup> records)
        {
            pickupSeen.Clear();
            foreach (var p in records) NotePickup(p);
            DropUnseenPickups();
        }

        /// <summary>The session's pickup table as it is (no boxed enumerator: the per-frame call binds here).</summary>
        public void SetPickups(Dictionary<int, ResourcePickup>.ValueCollection records)
        {
            pickupSeen.Clear();
            foreach (var p in records) NotePickup(p);
            DropUnseenPickups();
        }

        void NotePickup(in ResourcePickup p)
        {
            pickupSeen.Add(p.Id);
            if (!pickups.TryGetValue(p.Id, out var old) || old.Memory != p.Memory || PickupPieces(old) != PickupPieces(p) || old.Resource != p.Resource)
                dirty.Add(world.ChunkOf(p.Tile));
            pickups[p.Id] = p;
        }

        void DropUnseenPickups()
        {
            pickupGone.Clear();
            foreach (var kv in pickups) if (!pickupSeen.Contains(kv.Key)) pickupGone.Add(kv.Key);
            foreach (int id in pickupGone) { dirty.Add(world.ChunkOf(pickups[id].Tile)); pickups.Remove(id); }
            pickupGone.Clear();
        }

        /// <summary>Crates (materials) or cells (energy) drawn for a cache: by its full size, fewer as it is emptied.</summary>
        static int PickupPieces(in ResourcePickup p)
        {
            int full = p.Max >= 100 ? 3 : 2;
            if (p.Resource == "energy") full++;
            if (p.Max <= 0 || p.Amount >= p.Max) return full;
            return Mathf.Clamp(Mathf.CeilToInt(full * p.Amount / (float)p.Max), 1, full);
        }

        void MaterialsPickup(in ResourcePickup pickup)
        {
            float dim = pickup.Memory ? .56f : 1;
            var c = new Ctx { X = pickup.X, Z = pickup.Z, Yaw = Hash(pickup.Id, 5) * 1.3f, Seed = pickup.Id,
                Tint = new float3(dim), Civ = new float3(.5f), FixedGround = true, GroundY = Ground(pickup.X, pickup.Z), Era = 1, Level = 1 };
            // §38: a compact ground ring by type, baked with the cell like the crates (no per-frame cost):
            // materials an amber square, energy a cyan hexagon, so shape tells them apart as well as colour
            bool energy = pickup.Resource == "energy";
            PickupRing(new float2(pickup.X, pickup.Z), c.Yaw, energy ? 6 : 4, energy ? new float3(.30f, .80f, .92f) : new float3(.93f, .68f, .22f), dim);
            Module(c, Part.Siding, 0, 0, new float3(.25f, .018f, .19f), new float3(.46f, .40f, .29f));
            int count = PickupPieces(pickup);
            if (energy)
            {
                // energy: upright fuel cells with glowing cyan caps rather than crates
                for (int i = 0; i < count; i++)
                {
                    float x = (i - (count - 1) * .5f) * .07f;
                    Module(c, Part.Cylinder, x, 0, new float3(.055f, .10f, .055f), new float3(.30f, .36f, .40f), 0, .018f);
                    Module(c, Part.Cylinder, x, 0, new float3(.035f, .014f, .035f), new float3(.40f, .86f, .96f), 0, .118f, .5f);
                }
                return;
            }
            for (int i = 0; i < count; i++)
            {
                float x = i == 2 ? 0 : count == 1 ? 0 : (i - .5f) * .112f, lift = i == 2 ? .10f : .02f;
                Module(c, Part.Siding, x, 0, new float3(.105f, .078f, .145f), new float3(.56f, .46f, .29f), 0, lift);
                Module(c, Part.Siding, x, .074f, new float3(.011f, .074f, .006f), new float3(.79f, .73f, .54f), 0, lift);
                Module(c, Part.Siding, x, -.074f, new float3(.011f, .074f, .006f), new float3(.79f, .73f, .54f), 0, lift);
                Module(c, Part.Siding, x, 0, new float3(.011f, .004f, .15f), new float3(.79f, .73f, .54f), 0, lift + .079f);
            }
        }

        /// <summary>A thin draped polygon band (sides 4: a square, 6: a hexagon) around a pickup, in the cell's ground mesh.</summary>
        void PickupRing(float2 p, float yaw, int sides, float3 colour, float dim)
        {
            if (OverWater(p)) return;
            const float Outer = .205f, Inner = .178f;
            float turn = yaw + math.PI / sides;   // a flat side faces the crates' front
            for (int k = 0; k < sides; k++)
            {
                float a = turn + k * 2 * math.PI / sides, b = turn + (k + 1) * 2 * math.PI / sides;
                RoadStrip(p, p, Polar(a), Polar(b), Inner, Outer, float.NegativeInfinity, -.0012f, colour * dim, SurfaceKind.Plain);
            }
        }

        static float2 Catmull(float2 a, float2 b, float2 c, float2 d, float t)
            => .5f * (2 * b + (-a + c) * t + (2 * a - 5 * b + 4 * c - d) * t * t + (-a + 3 * b - 3 * c + d) * t * t * t);

        static float2 CatmullSide(float2 a, float2 b, float2 c, float2 d, float t)
        {
            var tangent = math.normalizesafe(.5f * ((-a + c) + 2 * (2 * a - 5 * b + 4 * c - d) * t + 3 * (-a + 3 * b - 3 * c + d) * t * t));
            return new float2(-tangent.y, tangent.x);
        }

        void CompoundStreet(float2 a, float2 b, float width = .235f, bool restored = true)
        {
            var dir = math.normalizesafe(b - a); var side = new float2(-dir.y, dir.x);
            CompoundStreet(a, b, side, side, width, restored);
        }

        void CompoundStreet(float2 a, float2 b, float2 sideA, float2 sideB, float width, bool restored, bool outerPavement = true)
        {
            float h = width * .5f;
            var pavement = new float3(.53f, .53f, .49f);
            // Paving occupies the verges only. A full-width concrete quad underneath
            // the asphalt intersects its independently sampled slope and creates wedges.
            RoadStrip(a, b, sideA, sideB, -h, h, float.NegativeInfinity, -.001f,
                restored ? new float3(.31f, .33f, .32f) : new float3(.37f, .36f, .32f), SurfaceKind.Asphalt);
            if (width < .20f) return; // A service apron joins the carriageway without curbs across its mouth.
            if (!restored) StreetWear(a, b, sideA, sideB, h, -.001f);
            RoadStrip(a, b, sideA, sideB, -h - .055f, -h, float.NegativeInfinity, -.003f, pavement, SurfaceKind.Concrete);
            RoadStrip(a, b, sideA, sideB, -h - .006f, -h, float.NegativeInfinity, .001f, pavement * 1.14f, SurfaceKind.Concrete);
            if (outerPavement)
            {
                RoadStrip(a, b, sideA, sideB, h, h + .055f, float.NegativeInfinity, -.003f, pavement, SurfaceKind.Concrete);
                RoadStrip(a, b, sideA, sideB, h, h + .006f, float.NegativeInfinity, .001f, pavement * 1.14f, SurfaceKind.Concrete);
            }
        }

        /// <summary>
        /// env-art 2026-12-12: an abandoned street is not a clean strip of asphalt. Ruins pass 3 (2026-12-23, user: "the
        /// roads in ruins look very blocky"): the wear used to be hashed per segment, so the kerb dust flipped side and width
        /// every few metres, patches were rectangles and the crack line jumped sideways: stair-stepped edges and dashes.
        /// Now every layer follows smooth noise of the map position, so it runs continuously along the curve: dust and grit
        /// drifting in and out against both kerbs, rubble spilling across the lane, long meandering cracks, round potholes
        /// with dusty rims, and soil washing over the outer verge so the road edge blends into the land. Lamps, masonry and
        /// a rare burnt car are still placed per segment. Quads in the cell's street mesh and at most two instances.
        /// </summary>
        void StreetWear(float2 a, float2 b, float2 sideA, float2 sideB, float h, float lift)
        {
            uint k = unchecked((uint)((int)math.floor(a.x * 53.3f) * 73856093 + (int)math.floor(a.y * 47.9f) * 19349663 + 7));
            float R(int n) { uint x = (k + (uint)n * 2654435761u); x = (x ^ (x >> 13)) * 1274126177u; return ((x ^ (x >> 16)) & 0xffff) / 65536f; }
            var dust = new float3(.47f, .43f, .36f);
            var mid = (a + b) * .5f;
            float tone = .90f + WearNoise(mid * 3.1f, 1) * .18f;
            // dust and grit against each kerb, its width rising and falling along the street
            for (int s = -1; s <= 1; s += 2)
            {
                float wa = math.min(h * .55f, math.max(0, WearNoise(a * 5.2f, 2 + s) * .085f - .022f));
                float wb = math.min(h * .55f, math.max(0, WearNoise(b * 5.2f, 2 + s) * .085f - .022f));
                if (wa + wb > .002f)
                    CompoundBand(a, b, sideA, sideB, s * (h - wa), s * h, s * (h - wb), s * h, lift + .0004f, dust * tone, SurfaceKind.Soil);
                // soil washed over the outer verge: the road's edge breaks up into the land instead of a hard line
                float oa = math.max(0, WearNoise(a * 4.3f, 9 + s) * .07f - .018f), ob = math.max(0, WearNoise(b * 4.3f, 9 + s) * .07f - .018f);
                if (oa + ob > .002f)
                    CompoundBand(a, b, sideA, sideB, s * (h + .052f - oa), s * (h + .062f), s * (h + .052f - ob), s * (h + .062f), lift + .0065f,
                        new float3(.43f, .40f, .34f) * tone, SurfaceKind.Soil);
            }
            // rubble and earth spilling across the lane from one kerb where a building came down
            float spillA = WearNoise(a * 2.4f, 7), spillB = WearNoise(b * 2.4f, 7);
            if (spillA > .66f || spillB > .66f)
            {
                float s = WearNoise(mid * .9f, 8) < .5f ? -1 : 1;
                float ra = math.saturate((spillA - .66f) * 3.2f) * h * 1.3f, rb = math.saturate((spillB - .66f) * 3.2f) * h * 1.3f;
                CompoundBand(a, b, sideA, sideB, s * (h - ra), s * h, s * (h - rb), s * h, lift + .0005f, new float3(.42f, .38f, .32f) * tone, SurfaceKind.Soil);
            }
            // a long crack meandering along the lane, broken into runs
            if (WearNoise(a * 3.3f, 6) > .5f && WearNoise(b * 3.3f, 6) > .5f)
            {
                float ca = (WearNoise(a * 4.1f, 5) - .5f) * h * 1.3f, cb = (WearNoise(b * 4.1f, 5) - .5f) * h * 1.3f;
                CompoundBand(a, b, sideA, sideB, ca - .0032f, ca + .0032f, cb - .0032f, cb + .0032f, lift + .0003f, new float3(.17f, .17f, .17f), SurfaceKind.Asphalt);
            }
            // a round pothole (or two) with a dusty rim, now and then
            if (h > .05f && R(4) < .09f)
            {
                var side = math.normalizesafe(math.lerp(sideA, sideB, .5f));
                for (int i = 0; i < (R(5) < .3f ? 2 : 1); i++)
                {
                    var p = math.lerp(a, b, R(6 + i)) + side * (R(8 + i) - .5f) * h * 1.2f;
                    float r = .011f + R(10 + i) * .013f;
                    GroundDisc(p, r * 1.5f, float.NegativeInfinity, lift + .0005f, dust * .92f, SurfaceKind.Soil);
                    GroundDisc(p, r, float.NegativeInfinity, lift + .0006f, new float3(.19f, .18f, .17f), SurfaceKind.Asphalt);
                }
            }
            if (R(12) < .025f)   // pass 3 (calm): masonry in the gutter rarely; the rubble masses carry the debris
            {
                var p = math.lerp(a, b, R(13)) + math.lerp(sideA, sideB, .5f) * (R(1) < .5f ? -1 : 1) * (h - .02f);
                for (int i = 0; i < 2; i++)
                {
                    var q = p + new float2(R(14 + i) - .5f, R(16 + i) - .5f) * .05f;
                    float size = .018f + R(18 + i) * .024f;
                    Put(i == 0 ? Part.Brick : Part.Concrete, new float3(q.x, Ground(q.x, q.y) - .004f, q.y), R(20 + i) * 6.28f,
                        new float3(size, size * .55f, size * .8f), i == 0 ? new float3(.60f, .40f, .31f) : new float3(.58f, .56f, .51f));
                }
            }
            // a cast-iron street lamp on the kerb now and then (StreetLamp_A), arm over the road; some knocked askew
            if (lampModel && R(22) < .035f)   // pass 3: far fewer lamps (thin dark verticals read as speckle)
            {
                float ls = R(23) < .5f ? -1 : 1;
                var side = math.normalizesafe(math.lerp(sideA, sideB, .5f));
                var p = math.lerp(a, b, .5f) + side * ls * (h + .03f);
                var toward = -side * ls;
                float yaw = math.atan2(toward.x, toward.y);
                float y = Ground(p.x, p.y) - .004f;
                if (R(24) < .6f)   // most of the survivors are bent or knocked down
                    PutRot(Part.Lamp, new float3(p.x, y, p.y), quaternion.EulerZXY((R(25) - .5f) * .7f, MapSpace.Yaw(yaw), (R(26) - .5f) * .7f), new float3(.13f), new float3(.9f));
                else Put(Part.Lamp, new float3(p.x, y, p.y), yaw, new float3(.13f), new float3(.9f));
            }
            // a burnt-out car abandoned at the kerb (the scout-car wreck model), rarely
            else if (carModel && R(27) < .03f)
            {
                float ls = R(28) < .5f ? -1 : 1;
                var side = math.normalizesafe(math.lerp(sideA, sideB, .5f));
                var p = math.lerp(a, b, .5f) + side * ls * (h - .06f);
                var along = math.normalizesafe(b - a);
                float yaw = math.atan2(along.x, along.y) + (R(29) - .5f) * .6f;
                Put(Part.CarWreck, new float3(p.x, Ground(p.x, p.y) - .004f, p.y), yaw, new float3(.13f), new float3(.82f, .78f, .74f));
            }
        }
        /// <summary>Smooth value noise in [0, 1] of a map position (ruins pass 3: continuous street wear).</summary>
        static float WearNoise(float2 p, int salt)
        {
            var i = math.floor(p); var f = p - i; f = f * f * (3 - 2 * f);
            int x = (int)i.x, y = (int)i.y;
            float L(int u, int v) { uint q = unchecked((uint)(u * 73856093) ^ (uint)(v * 19349663) ^ (uint)(salt * 83492791)); q = (q ^ (q >> 13)) * 1274126177u; return ((q ^ (q >> 16)) & 0xffff) / 65536f; }
            return math.lerp(math.lerp(L(x, y), L(x + 1, y), f.x), math.lerp(L(x, y + 1), L(x + 1, y + 1), f.x), f.y);
        }
        static bool? carModelCache;
        static bool carModel => carModelCache ??= ModelLibrary.Get("Wreck_Light") != null;
        static bool? lampModelCache;
        static bool lampModel => lampModelCache ??= ModelLibrary.Get("StreetLamp_A") != null;

        /// <summary>Fewest parcels (the headquarters and three sockets) that make a ring compound.</summary>
        const int MinRingParcels = 4;

        void ComposeCityDistrict(ObjectiveSite site)
        {
            // one source for both paths: the staged form (CityRenderer.Slicing.cs) never yields outside a sliced job
            var steps = ComposeCityDistrictSteps(site);
            while (steps.MoveNext()) { }
        }

        // The complete compound graph is owned by its headquarters chunk. Outside
        // half-streets retain their original shared edge/tangent/width, so adjacent
        // chunks and bridges meet the compound at exactly the same portal.
        bool ComposeRingApproaches(int tile)
        {
            // fb/lateperf2: answered per hex from a cache kept while the ring compounds stay the same (RingSitesChanged).
            // Every road query (RoadCurve.SkipHex and HiddenEdge, ~25 calls each) walked all objective sites, a large
            // struct copied per step; late game one trench node's ~100 road queries took up to ~280 ms.
            if (PerfFlags.LegacyRoadLanes || tile < 0 || tile >= world.Grid.N) return RingApproachesSlow(tile);
            if (ringCache.Length != world.Grid.N || ringCacheSig != ringSig) { if (ringCache.Length != world.Grid.N) ringCache = new sbyte[world.Grid.N]; else System.Array.Clear(ringCache, 0, ringCache.Length); ringCacheSig = ringSig; }
            sbyte v = ringCache[tile];
            if (v != 0) return v > 0;
            bool r = RingApproachesSlow(tile);
            ringCache[tile] = (sbyte)(r ? 1 : -1);
            return r;
        }

        sbyte[] ringCache = new sbyte[0], entranceCache = new sbyte[0];
        long ringSig, ringCacheSig = long.MinValue, entranceCacheSig = long.MinValue;

        /// <summary>fb/lateperf2: after SetObjectives, a signature of the ring compounds (bases with a ring, where they stand).</summary>
        void RingSitesChanged()
        {
            long sig = 17;
            foreach (var kv in objectiveByTile)   // once per frame (SetObjectives), not per road query
            {
                var s = kv.Value;
                if (!s.IsBase || s.Parcels == null || s.Parcels.Length < MinRingParcels) continue;
                sig = sig * 1000003 + kv.Key * 31 + math.asint(s.X) * 7 + math.asint(s.Z);
            }
            ringSig = (sig * 31 + world.Epoch) * 2 + (ActionRts ? 1 : 0);
        }

        /// <summary>fb/lateperf2: <see cref="RedundantEntrance"/> cached per hex edge while the ring compounds and the roads stay the same.</summary>
        bool RedundantEntranceCached(int tile, int d)
        {
            if (PerfFlags.LegacyRoadLanes || tile < 0 || tile >= world.Grid.N || d < 0 || d > 5) return RedundantEntrance(tile, d);
            long sig = ringSig * 7919 + world.RoadRevision;
            if (entranceCache.Length != world.Grid.N * 6 || entranceCacheSig != sig) { if (entranceCache.Length != world.Grid.N * 6) entranceCache = new sbyte[world.Grid.N * 6]; else System.Array.Clear(entranceCache, 0, entranceCache.Length); entranceCacheSig = sig; }
            sbyte v = entranceCache[tile * 6 + d];
            if (v != 0) return v > 0;
            bool r = RedundantEntrance(tile, d);
            entranceCache[tile * 6 + d] = (sbyte)(r ? 1 : -1);
            return r;
        }

        bool RingApproachesSlow(int tile)
        {
            var center = new float2(world.Grid.CenterX(tile), world.Grid.CenterZ(tile));
            foreach (var s in objectiveByTile.Values)
            {
                if (!s.IsBase || s.Parcels == null || s.Parcels.Length < MinRingParcels) continue;
                if (math.distancesq(center, new float2(s.X, s.Z)) < CompoundSkipRadius * CompoundSkipRadius) return true;
            }
            return false;
        }

        // (The ring of street-front settlement houses that grew outside the foundation with maturity was removed
        // for good, user request 2026-11-18: no dynamically built houses next to cities or bases.)

        void HeavyWeaponsFacility(in Ctx c)
        {
            Arsenal(c, true);
            Module(c, Part.Crane, .33f, -.35f, new float3(.27f, .36f, .27f), Hazard, -.18f);
            Module(c, Part.Concrete, -.37f, -.30f, new float3(.26f, .18f, .30f), new float3(.56f, .58f, .53f));
            for (int k = 0; k < 3; k++) Module(c, Part.Cylinder, -.43f + k * .065f, -.28f, new float3(.041f, .17f, .041f), Olive, 0, .18f);
            // §34 silhouette: a yellow gantry crane straddles the loading yard with a gun barrel in its slings
            // (the armoury's yard holds earth-bermed magazines instead)
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    Module(c, Part.Cylinder, -.36f + i * .50f, .20f + j * .20f, new float3(.016f, .27f, .016f), Hazard);
            for (int j = 0; j < 2; j++) Module(c, Part.Box, -.11f, .20f + j * .20f, new float3(.54f, .024f, .024f), Hazard, 0, .27f);
            for (int i = 0; i < 2; i++) Module(c, Part.Box, -.36f + i * .50f, .30f, new float3(.024f, .024f, .22f), Hazard * .9f, 0, .27f);
            Module(c, Part.Box, -.05f, .30f, new float3(.07f, .035f, .23f), Dark, 0, .25f);                         // trolley
            Module(c, Part.Cylinder, -.05f, .30f, new float3(.004f, .10f, .004f), SteelGrey, 0, .15f);                 // hoist line
            Module(c, Part.Box, -.05f, .30f, new float3(.24f, .022f, .022f), Olive * .8f, 0, .13f);                    // the barrel
        }

        void PerimeterTurret(in Ctx original)
        {
            var c = original; c.Scale = S(original) * .5f;
            Module(c, Part.Concrete, 0, 0, new float3(.28f, .022f, .28f), new float3(.58f, .57f, .51f));
            Module(c, Part.Cylinder, 0, 0, new float3(.12f, .10f, .12f), new float3(.35f, .38f, .33f), 0, .022f);
            Module(c, Part.Siding, 0, 0, new float3(.15f, .075f, .16f), Olive, 0, .11f);
            Module(c, Part.Box, -.027f, .105f, new float3(.014f, .014f, .12f), new float3(.22f, .23f, .22f), 0, .14f);
            Module(c, Part.Box, .055f, .015f, new float3(.055f, .038f, .07f), new float3(.40f, .41f, .34f), 0, .13f);
            Module(c, Part.Glass, .025f, .088f, new float3(.035f, .025f, .012f), new float3(.24f, .32f, .34f), 0, .145f);
            Module(c, Part.Cylinder, 0, 0, new float3(.125f, .012f, .125f), c.Civ, 0, .098f, TeamGlow);   // §35 team band (fallback when the authored turret is missing)
        }

        void FieldBarricades(in Ctx c)
        {
            for (int row = 0; row < 4; row++) for (int k = 0; k < 16; k++)
                Module(c, Part.Sandbag, (k - 7.5f) * .027f + (row % 2) * .0135f, .005f * math.sin(k), new float3(.030f, .010f, .019f), new float3(.52f, .47f, .36f), (k % 2 == 0 ? .04f : -.04f), row * .0085f);
            Module(c, Part.Wire, 0, -.11f, new float3(.42f, .07f, .09f), new float3(.84f, .82f, .77f));
            for (int side = -1; side <= 1; side += 2)
                Module(c, Part.TankObstacle, side * .19f, .15f, new float3(.07f), new float3(.90f, .88f, .80f), side * .24f);
        }

        void SensorPost(in Ctx c)
        {
            Module(c, Part.Siding, -.12f, -.10f, new float3(.30f, .13f, .25f), Olive);
            Module(c, Part.Cylinder, .16f, -.05f, new float3(.023f, .56f, .023f), SteelGrey);
            Module(c, Part.Dish, .16f, -.05f, new float3(.27f, .20f, .27f), new float3(.61f, .63f, .58f), 0, .54f);
            FieldBarricades(c);
        }

        void ArtilleryPosition(in Ctx c)
        {
            SupportFacility(c, 3);
            Module(c, Part.Siding, 0, .24f, new float3(.072f, .066f, .52f), Dark, 0, .19f);
            for (int k = -1; k <= 1; k += 2) Module(c, Part.Concrete, k * .32f, -.04f, new float3(.12f, .13f, .49f), new float3(.55f, .53f, .46f));
            Module(c, Part.Siding, -.29f, .31f, new float3(.14f, .10f, .12f), Olive);
        }
    }
}
