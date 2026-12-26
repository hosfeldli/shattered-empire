using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Level dressing for the staged facility models (2026-11-20, Ticket 2: "every building upgrade needs a visible
    /// effect on the building"). The Blender facilities (CityRenderer.StagedModels.cs) have one model per destruction
    /// stage but none per upgrade level, so each level above 1 adds props on top of the model. Generic on purpose:
    /// it reads only the level count (BuildingRecord.Level, carried in Ctx.Level), so per-building upgrade schemes
    /// that raise a level all show without a table here.
    /// <list type="bullet">
    /// <item>Every level: a glowing team rank bar on the front apron, one per level (level 3 shows three).</item>
    /// <item>Level 2+: armour plating down both long sides (steel slabs with a team band), and a lattice mast with a
    /// red beacon at a rear roof corner.</item>
    /// <item>Level 3+: a second mast with a dish, a row of floodlights along the front roof edge and a team banner on
    /// a pole at the front corner.</item>
    /// <item>Level 4+: each further level adds a concrete gun pit beside the building.</item>
    /// </list>
    /// Masts, lights and banners go with heavy damage (stage 2); plating and bars stay. The headquarters is excluded:
    /// its tiers are separate models (town, town_t2, town_t3) with walls and flags of their own; field defenses
    /// carry their own level dressing (CityRenderer.Defenses.cs).
    /// </summary>
    public sealed partial class CityRenderer
    {
        struct LevelFrame { public float HalfX, HalfZ, Height; public float4 Roofs; }   // roofs: rear-left, rear-right, front-left, front-right heights (0: none)
        static readonly Dictionary<(string, int), LevelFrame> levelFrames = new Dictionary<(string, int), LevelFrame>();

        /// <summary>The body's half extents (from the layout walls) and the roof height at four corners, per model and stage (cached).</summary>
        static LevelFrame LevelFrameOf(string type, string key, BaseLayout l, int stage)
        {
            if (levelFrames.TryGetValue((key, stage), out var f)) return f;
            float hx = 0, hz = 0;
            if (l != null)
                foreach (var w in l.Walls)
                {
                    float r = math.max(w.HalfW, w.HalfD);
                    hx = math.max(hx, math.abs(w.X) + (math.abs(w.Yaw) < .3f ? w.HalfW : r));
                    hz = math.max(hz, math.abs(w.Z) + (math.abs(w.Yaw) < .3f ? w.HalfD : r));
                }
            float extent = VisualExtent(type, out float height);
            if (hx < .1f) hx = extent > 0 ? extent * .75f : .4f;
            if (hz < .1f) hz = extent > 0 ? extent * .75f : .4f;
            hx = math.min(hx, .55f); hz = math.min(hz, .55f);
            float Roof(float lx, float lz) => RoofTopAt(type, lx, lz, out float y, stage) && y > .08f ? y : 0f;
            f = new LevelFrame
            {
                HalfX = hx, HalfZ = hz, Height = height,
                Roofs = new float4(Roof(-hx * .72f, -hz * .72f), Roof(hx * .72f, -hz * .72f), Roof(-hx * .72f, hz * .72f), Roof(hx * .72f, hz * .72f)),
            };
            levelFrames[(key, stage)] = f;
            return f;
        }

        /// <summary>Props for each upgrade level of a staged facility (after its model and layout records).</summary>
        void LevelDressing(in Ctx c, string type, string key, BaseLayout l)
        {
            int level = c.Level;
            if (type == "town") return;
            int stage = c.Stage;
            var f = LevelFrameOf(type, key, l, math.min(stage, 2));
            if (type != "missile_silo" && stage < 3) RankMark(c, type, key, math.min(stage, 2), f, level);
            if (level < 2) return;
            var cc = c;
            math.sincos(cc.Yaw, out float sn, out float cs);
            float3 Map(float lx, float y, float lz) => new float3(cc.X + lx * cs + lz * sn, cc.GroundY + y, cc.Z - lx * sn + lz * cs);
            var team = c.Civ * c.Tint;
            var bright = math.lerp(c.Civ, new float3(1f), .25f) * c.Tint;
            var steel = new float3(.44f, .46f, .45f) * c.Tint;
            var dark = new float3(.17f, .18f, .18f) * c.Tint;
            float glow = c.Tint.x > .7f ? 1f : 0f;   // fog memories don't glow
            float hx = f.HalfX, hz = f.HalfZ;

            // level 2: armour plating down both sides (slabs leaning on the walls, a team band along their tops)
            float plateH = math.clamp(f.Height * .38f, .1f, .2f);
            for (int side = -1; side <= 1; side += 2)
            {
                int slabs = 3;
                for (int i = 0; i < slabs; i++)
                {
                    float lz = (i - (slabs - 1) * .5f) * (hz * 1.6f / slabs);
                    if (stage >= 2 && i == 1) continue;   // one slab blown off
                    Put(Part.Concrete, Map(side * (hx + .022f), -.005f, lz), c.Yaw + side * .06f, new float3(.03f, plateH, hz * 1.6f / slabs - .02f), steel);
                    Put(Part.Box, Map(side * (hx + .024f), plateH - .028f, lz), c.Yaw, new float3(.034f, .016f, hz * 1.6f / slabs - .03f), team, .3f * glow);
                }
            }

            if (stage >= 2) { ExtraPits(c, level, hx, hz, Map, steel); return; }
            // a lattice mast and red beacon at the rear-left roof corner (or beside the building where there is no roof)
            Mast(Map, -hx * .72f, -hz * .72f, f.Roofs.x, -hx - .09f, -hz * .5f, .30f, steel, glow, false);
            if (level >= 3)
            {
                Mast(Map, hx * .72f, -hz * .72f, f.Roofs.y, hx + .09f, -hz * .5f, .24f, steel, glow, true);
                // floodlights along the front roof edge
                float roofFront = math.max(f.Roofs.z, f.Roofs.w);
                float y = roofFront > 0 ? roofFront : f.Height * .8f;
                if (stage == 0)
                    for (int k = 0; k < 3; k++)
                    {
                        float lx = (k - 1) * hx * .55f;
                        Put(Part.Box, Map(lx, y, hz * .78f), c.Yaw, new float3(.05f, .022f, .03f), dark);
                        Put(Part.Box, Map(lx, y + .004f, hz * .78f + .017f), c.Yaw, new float3(.04f, .015f, .006f), new float3(1f, .93f, .74f) * c.Tint, 2.2f * glow);
                    }
                // a team banner on a pole at the front-right corner
                Flag(c, hx + .08f, hz + .06f, .42f);
            }
            ExtraPits(c, level, hx, hz, Map, steel);
        }

        // ------------------------------------------------------------------ 0.9.0 rank mark
        struct RankSpot { public float X, Z, Y; }
        static readonly Dictionary<(string, int, int), RankSpot> rankSpots = new Dictionary<(string, int, int), RankSpot>();
        static readonly Dictionary<(string, int), float[]> roofGrids = new Dictionary<(string, int), float[]>();
        const int RoofGridN = 25;                 // samples across the recipe frame, ±RoofGridHalf
        const float RoofGridHalf = .6f, RoofGridStep = 2 * RoofGridHalf / (RoofGridN - 1);
        const float RankA = .062f, RankH = .042f, RankGap = .048f, RankT = .024f;   // chevron half span, height, pitch, bar width

        /// <summary>The rank plaque's half extents for a level (map units; see RankMark).</summary>
        static float2 RankPlaqueHalf(int level) => new float2(RankA + .025f, (RankH + RankGap * (math.clamp(level, 1, 5) - 1) + .05f) * .5f);

        /// <summary>
        /// The roof heights of a staged model on a regular grid over its recipe frame (cached per model and stage; -1 where
        /// nothing stands). One mesh scan per sample, once per model and stage.
        /// </summary>
        static float[] RoofGridOf(string key, int stage)
        {
            if (roofGrids.TryGetValue((key, stage), out var grid)) return grid;
            grid = null;
            string stageName = "Bld_" + key + "_s" + Mathf.Clamp(stage, 0, 2);
            var (v, t) = MeshTopData(stageName + "_lo");      // the LOD where there is one: same roofs, fewer triangles
            if (v == null) (v, t) = MeshTopData(stageName);
            if (v != null)
            {
                grid = new float[RoofGridN * RoofGridN];
                for (int j = 0; j < RoofGridN; j++)
                    for (int i = 0; i < RoofGridN; i++)
                        grid[j * RoofGridN + i] = MeshTop(v, t, -RoofGridHalf + i * RoofGridStep, -RoofGridHalf + j * RoofGridStep);
            }
            roofGrids[(key, stage)] = grid;
            return grid;
        }

        /// <summary>
        /// Where a facility model carries its rank plaque (recipe frame, cached per model, stage and level). G1
        /// (2026-12-18, level-labels.jpg: plaques hung over parapet edges, or lay on the ground beside the AFV hall and the
        /// power plant): the plaque now always sits on the building's own roof. The search runs on the model's roof grid:
        /// every grid point inside the plaque's circle (its half diagonal, so it fits whichever way the building turns, the
        /// plaque being laid out in screen terms) must stand on roof; the flattest spot nearest the roof's middle wins
        /// (a step as small as the modelled roof emblem's rim fails the first pass, so the plaque goes beside the emblem,
        /// not over it), and the plaque rests on the highest point under it, so it never sinks into a ridge or hangs past
        /// an edge. Curved or crowded roofs (the Quonset halls, the plant's stacks) relax the flatness test step by step;
        /// only a model with no roof at all puts the plaque on the apron in front of its doors (Y = 0).
        /// </summary>
        static RankSpot RankSpotOf(string key, int stage, in LevelFrame f, int level)
        {
            level = math.clamp(level, 1, 5);
            if (rankSpots.TryGetValue((key, stage, level), out var spot)) return spot;
            spot = new RankSpot { X = 0, Z = f.HalfZ + .12f, Y = 0 };
            var grid = RoofGridOf(key, stage);
            if (grid != null)
            {
                // the roof's middle: the centroid of the grid points standing clearly above the slab
                float sx = 0, sz = 0; int count = 0;
                for (int j = 0; j < RoofGridN; j++)
                    for (int i = 0; i < RoofGridN; i++)
                        if (grid[j * RoofGridN + i] > .12f) { sx += i; sz += j; count++; }
                if (count > 0)
                {
                    float ci = sx / count, cj = sz / count;
                    float radius = math.length(RankPlaqueHalf(level)) + .01f;
                    int reach = (int)math.ceil(radius / RoofGridStep);
                    bool found = false;
                    for (int pass = 0; pass < 3 && !found; pass++)
                    {
                        float tolerance = pass == 0 ? .005f : pass == 1 ? .035f : .08f;
                        float best = float.MaxValue;
                        for (int j = reach; j < RoofGridN - reach; j++)
                            for (int i = reach; i < RoofGridN - reach; i++)
                            {
                                float lo = float.MaxValue, hi = 0;
                                bool ok = true;
                                for (int dj = -reach; dj <= reach && ok; dj++)
                                    for (int di = -reach; di <= reach; di++)
                                    {
                                        if ((di * di + dj * dj) * RoofGridStep * RoofGridStep > radius * radius) continue;
                                        float y = grid[(j + dj) * RoofGridN + i + di];
                                        if (y < .1f) { ok = false; break; }
                                        lo = math.min(lo, y); hi = math.max(hi, y);
                                    }
                                if (!ok || hi - lo > tolerance) continue;
                                // near the roof's middle, flat, and high (the main block over a low annex)
                                float d = math.sqrt((i - ci) * (i - ci) + (j - cj) * (j - cj)) * RoofGridStep;
                                float score = d + 2f * (hi - lo) - .5f * hi;
                                if (score < best)
                                {
                                    best = score; found = true;
                                    spot = new RankSpot { X = -RoofGridHalf + i * RoofGridStep, Z = -RoofGridHalf + j * RoofGridStep, Y = hi };
                                }
                            }
                    }
                    if (!found)
                    {
                        // a roof too small or too broken for the whole plaque: its highest point nearest the middle
                        float best = float.MaxValue;
                        for (int j = 0; j < RoofGridN; j++)
                            for (int i = 0; i < RoofGridN; i++)
                            {
                                float y = grid[j * RoofGridN + i];
                                if (y < .12f) continue;
                                float d = math.sqrt((i - ci) * (i - ci) + (j - cj) * (j - cj)) * RoofGridStep;
                                float score = d - .5f * y;
                                if (score < best) { best = score; spot = new RankSpot { X = -RoofGridHalf + i * RoofGridStep, Z = -RoofGridHalf + j * RoofGridStep, Y = y }; }
                            }
                    }
                }
            }
            rankSpots[(key, stage, level)] = spot;
            return spot;
        }

        /// <summary>
        /// 0.9.0 (base): the building's level in the world as gold rank chevrons, one per level, on a dark plaque: flat on
        /// the model's own roof (G1: RankSpotOf), the apron only for a model with no roof. Laid out in screen terms (map
        /// -z up, as the roof emblems) so they read upright from the default camera. Static parts of the cell batches;
        /// gone with the ruin.
        /// </summary>
        void RankMark(in Ctx c, string type, string key, int stage, in LevelFrame f, int level)
        {
            // fb/readable (2026-12-23): a screen-facing badge at the model's anchor (FacilityAnchors, UnitRenderer.RankBadges.cs)
            // replaces the roof plaque; it reads the building's live level, so only the anchor is recorded here
            if (!PerfFlags.OffReadable)
            {
                if (composing < 0) return;
                var a = RankAnchorOf(key, stage, f);
                math.sincos(c.Yaw, out float asn, out float acs);
                FacilityAnchors.Placed[composing] = new float3(c.X + a.x * acs + a.z * asn, c.GroundY + a.y, c.Z - a.x * asn + a.z * acs);
                return;
            }
            level = math.clamp(level, 1, 5);
            var spot = RankSpotOf(key, stage, f, level);
            math.sincos(c.Yaw, out float sn, out float cs);
            float cx = c.X + spot.X * cs + spot.Z * sn, cz = c.Z - spot.X * sn + spot.Z * cs;
            float y = c.GroundY + (spot.Y > 0 ? spot.Y + .004f : .004f);
            const float A = RankA, H = RankH, Gap = RankGap, T = RankT;
            float tall = H + Gap * (level - 1);
            float glow = c.Tint.x > .7f ? 1f : 0f;
            var gold = new float3(1f, .78f, .30f) * c.Tint;
            // the plaque (screen up = map -z): chevrons stack upwards, the first at the bottom
            Put(Part.Box, new float3(cx, y, cz), 0, new float3(2 * A + .05f, .008f, tall + .05f), new float3(.12f, .12f, .11f) * c.Tint);
            float len = math.sqrt(A * A + H * H) + T * .5f, ang = math.atan2(H, A);
            for (int k = 0; k < level; k++)
            {
                float apexZ = cz + tall * .5f - H - k * Gap;   // apex of chevron k, arms down-screen (+z) from it
                Put(Part.Box, new float3(cx - A * .5f, y + .008f, apexZ + H * .5f), ang, new float3(len, .006f, T), gold, .9f * glow);
                Put(Part.Box, new float3(cx + A * .5f, y + .008f, apexZ + H * .5f), -ang, new float3(len, .006f, T), gold, .9f * glow);
            }
        }

        static readonly Dictionary<(string, int), float3> rankAnchors = new Dictionary<(string, int), float3>();

        /// <summary>
        /// fb/readable: a model's rank badge anchor (recipe frame): its <see cref="FacilityAnchors.RankBadge"/> entry, else above
        /// the middle of its roof (the centroid of the roof grid) at the highest point of the whole roof plus a small gap, so the
        /// badge never touches a ridge, a stack or a mast. Cached per model and stage.
        /// </summary>
        static float3 RankAnchorOf(string key, int stage, in LevelFrame f)
        {
            if (FacilityAnchors.RankBadge.TryGetValue(key, out var authored)) return authored;
            if (rankAnchors.TryGetValue((key, stage), out var a)) return a;
            a = new float3(0f, math.max(.2f, f.Height) + .06f, 0f);
            var grid = RoofGridOf(key, stage);
            if (grid != null)
            {
                float sx = 0, sz = 0, top = 0; int count = 0;
                for (int j = 0; j < RoofGridN; j++)
                    for (int i = 0; i < RoofGridN; i++)
                    {
                        float y = grid[j * RoofGridN + i];
                        top = math.max(top, y);
                        if (y > .12f) { sx += i; sz += j; count++; }
                    }
                if (count > 0) a = new float3(-RoofGridHalf + sx / count * RoofGridStep, top + .06f, -RoofGridHalf + sz / count * RoofGridStep);
            }
            rankAnchors[(key, stage)] = a;
            return a;
        }

        /// <summary>A thin mast on the roof at (lx, lz) when there is roof there, else on the ground at (gx, gz); a beacon or a dish on top.</summary>
        void Mast(System.Func<float, float, float, float3> map, float lx, float lz, float roof, float gx, float gz, float height, float3 steel, float glow, bool dish)
        {
            bool onRoof = roof > 0;
            float x = onRoof ? lx : gx, z = onRoof ? lz : gz, y = onRoof ? roof - .005f : -.005f;
            float h = onRoof ? height : height + .22f;
            var foot = map(x, y, z);
            Put(Part.Cylinder, foot, 0, new float3(.016f, h, .016f), steel);
            Put(Part.Box, foot + new float3(0, h * .45f, 0), 0, new float3(.07f, .008f, .008f), steel);   // cross arms
            Put(Part.Box, foot + new float3(0, h * .7f, 0), 0, new float3(.05f, .008f, .008f), steel);
            if (dish) Put(Part.Dish, foot + new float3(0, h * .82f, 0), 0, new float3(.09f, .09f, .09f), new float3(.88f, .88f, .85f) * (steel / .44f));
            else Put(Part.Box, foot + new float3(0, h, 0), 0, new float3(.026f, .026f, .026f), new float3(1f, .16f, .1f), 2.6f * glow);
        }

        /// <summary>Level 4 and up: a concrete gun pit per extra level, round the building's flanks (fb/turrets 2026-12-26: was a
        /// ring of sandbags; base defences are concrete and steel now, like the buildings).</summary>
        void ExtraPits(in Ctx c, int level, float hx, float hz, System.Func<float, float, float, float3> map, float3 steel)
        {
            for (int k = 0; k < math.min(level - 3, 4); k++)
            {
                float side = k % 2 == 0 ? -1f : 1f;
                float lz = k < 2 ? hz * .55f : -hz * .55f;
                var at = map(side * (hx + .2f), 0, lz);
                for (int s = 0; s < 6; s++)
                {
                    float a = s * math.PI / 3f;
                    Put(Part.Concrete, at + new float3(math.sin(a) * .08f, -.002f, math.cos(a) * .08f), c.Yaw + a + math.PI * .5f, new float3(.085f, .03f, .022f), new float3(.62f, .61f, .58f) * c.Tint);
                }
                Put(Part.Box, at, c.Yaw, new float3(.05f, .05f, .05f), steel);
            }
        }
    }
}
