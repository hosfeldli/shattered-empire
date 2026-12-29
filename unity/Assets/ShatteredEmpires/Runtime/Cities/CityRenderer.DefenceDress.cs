using SE.Core.Protocol;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/buildfeel (2026-12-28, user: "defense visuals need to be improved to better match the other changes"): the lived-in
    /// dressing round every finished defence, composed once with the building (cell instances, no per-frame work), so a
    /// position reads as manned and supplied from the command view and believable close up:
    /// <list type="bullet">
    /// <item>Perimeter turrets (concrete and steel, never sandbags: the user's rule for base defences): a steel ready-ammo
    /// locker and a crate stack behind the drum, two concrete blast barriers flanking the rear, spent brass by the drum (fuel
    /// jerrycans on a flamethrower), a two-man crew.</item>
    /// <item>Field emplacements (anti-armour, AA battery, artillery): a camo-net lean-to over the ammunition dump at the rear,
    /// crate stacks and shells under it, the gun crew; the bunker a net draped on its roof, the watchtower a crate stack and a
    /// sentry at its foot, the sensor post a generator, a cable drum and jerrycans.</item>
    /// <item>Damage reads in three steps from the record's damage band: chipped (spalled chunks at the foot, a scorch, a
    /// crate knocked over), breached (the net down, crates scattered, rubble, a blackened crater, no crew) and wrecked (a
    /// rubble heap against the body, a wide burn scar, nothing left standing).</item>
    /// </list>
    /// About a dozen box instances and up to three figures per defence (Part.Crew, a low-poly stand-in past the model LOD
    /// distance). -perf-off defdress turns it off.
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        static readonly float3 CrateOlive = new float3(.34f, .36f, .24f), CrateLid = new float3(.42f, .44f, .30f), LockerSteel = new float3(.30f, .32f, .30f);
        static readonly float3 Brass = new float3(.74f, .58f, .26f), Jerry = new float3(.52f, .16f, .12f), CrewOlive = new float3(.40f, .42f, .30f);
        static readonly float3 Pole = new float3(.40f, .32f, .22f);
        static readonly float3 Scorch = new float3(.10f, .09f, .085f), SpallChunk = new float3(.66f, .64f, .60f), Debris = new float3(.36f, .33f, .29f);

        /// <summary>A prop in the defence's frame (lx right, lz forward), standing on the terrain or the datum, whichever is higher.</summary>
        void Dress(in Ctx c, Part part, float lx, float lz, float lift, float3 size, float3 color, float yawOff = 0f, float emission = 0f)
        {
            math.sincos(c.Yaw, out float sn, out float cs);
            float x = c.X + lx * cs + lz * sn, z = c.Z - lx * sn + lz * cs;
            float y = math.max(c.GroundY, Ground(x, z) - .004f);
            Put(part, new float3(x, y + lift, z), c.Yaw + yawOff, size, color * c.Tint, emission);
        }

        /// <summary>A crate stack: n crates of about a metre, a lighter lid band on each (the stencil reads as a strip close up).</summary>
        void CrateStack(in Ctx c, float lx, float lz, int n, float yawOff, int seed)
        {
            const float W = .036f, D = .026f, H = .022f;
            for (int k = 0; k < n; k++)
            {
                int row = k < 3 ? 0 : 1;
                float off = row == 0 ? (k - 1) * W * 1.04f : (k - 3.5f) * W * 1.04f;
                float tone = .9f + .2f * Hash(seed, k);
                math.sincos(yawOff, out float s, out float co);
                float x = lx + off * co, z = lz - off * s;
                Dress(c, Part.Box, x, z, row * H, new float3(W, H, D), CrateOlive * tone, yawOff + (Hash(seed, k + 7) - .5f) * .12f);
                Dress(c, Part.Box, x, z, row * H + H * .62f, new float3(W * 1.01f, H * .16f, D * 1.01f), CrateLid * tone, yawOff);
            }
        }

        /// <summary>A man standing (Part.Crew is in metres), turned toward the front with a little variety.</summary>
        void Crewman(in Ctx c, float lx, float lz, float yawOff, int seed)
        {
            float tone = .9f + .15f * Hash(seed, 3);
            Dress(c, Part.Crew, lx, lz, 0, new float3(M * (.96f + .08f * Hash(seed, 5))), CrewOlive * tone, yawOff);
        }

        /// <summary>A camo net draped over four poles (Part.Net, the high side to the front); torn: pulled down into a heap.</summary>
        void CamoNet(in Ctx c, float lx, float lz, float w, float d, float h, int seed, bool torn)
        {
            if (torn)
            {
                // the scrim pulled down: a crumpled heap of net on the ground, two poles left standing askew
                Dress(c, Part.Net, lx, lz - d * .1f, -.002f, new float3(w * .75f, .028f, d * .7f), new float3(.82f, .8f, .74f), .35f + Hash(seed, 2));
                for (int sx = -1; sx <= 1; sx += 2) Dress(c, Part.Box, lx + sx * w * .38f, lz + d * .32f, 0, new float3(.006f, h * (sx < 0 ? .9f : .5f), .006f), Pole);
                return;
            }
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Dress(c, Part.Box, lx + sx * w * .38f, lz + sz * d * .32f, 0, new float3(.006f, h * (sz > 0 ? 1f : .8f) * .97f, .006f), Pole);
            Dress(c, Part.Net, lx, lz, 0, new float3(w, h, d), new float3(.95f, .95f, .9f), (Hash(seed, 4) - .5f) * .1f);
        }

        static Mesh camoNet;
        /// <summary>
        /// The camo net (built once): a 12 x 10 sheet in a unit box, peaked at four pole tops (x ±.38, z ±.32; the front pair
        /// at full height, the rear at .8), sagging between them, its skirts falling to the ground at the edges, crumpled a
        /// little, every facet one of four drab tones (mottled from above). Both sides are drawn. About 480 triangles.
        /// </summary>
        static Mesh CamoNetMesh()
        {
            if (camoNet != null) return camoNet;
            const int NU = 12, NV = 10;
            var y = new float[NU + 1, NV + 1];
            for (int i = 0; i <= NU; i++)
                for (int k = 0; k <= NV; k++)
                {
                    float u = i / (float)NU - .5f, v = k / (float)NV - .5f;
                    float top = Mathf.Lerp(.8f, 1f, Mathf.Clamp01((v + .32f) / .64f));
                    float au = Mathf.Abs(u), av = Mathf.Abs(v);
                    // between the poles: a sag that is deepest midway between them
                    float sag = .13f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(au / .38f)) * .5f + .1f * Mathf.Sin(Mathf.PI * Mathf.Clamp01((v + .32f) / .64f));
                    float h = top - sag;
                    // past the poles the skirt falls toward the ground at the edge
                    float out_ = Mathf.Max(Mathf.Clamp01((au - .38f) / .12f), Mathf.Clamp01((av - .32f) / .18f));
                    h *= 1f - .9f * out_ * out_ * (3f - 2f * out_);
                    h += (Hash(i * 31 + k, 977) - .5f) * .05f * (1f - out_);
                    y[i, k] = Mathf.Max(.02f, h);
                }
            var tones = new[] { new Color(.36f, .40f, .24f), new Color(.22f, .26f, .16f), new Color(.48f, .45f, .31f), new Color(.33f, .29f, .19f) };
            var b = new MeshBuilder().Surface(SurfaceKind.Fabric);
            for (int i = 0; i < NU; i++)
                for (int k = 0; k < NV; k++)
                {
                    Vector3 P(int a, int e) => new Vector3(a / (float)NU - .5f, y[a, e], e / (float)NV - .5f);
                    float pick = Hash(i * 17 + k * 5 + (i / 3) * 101 + (k / 3) * 53, 431);
                    var col = tones[pick < .38f ? 0 : pick < .62f ? 1 : pick < .84f ? 2 : 3];
                    b.Quad(P(i, k), P(i, k + 1), P(i + 1, k + 1), P(i + 1, k), col);
                    b.Quad(P(i + 1, k), P(i + 1, k + 1), P(i, k + 1), P(i, k), col * .8f);
                }
            camoNet = b.Build("SE camo net");
            return camoNet;
        }

        /// <summary>Spent brass by a gun: a few casings and a small heap.</summary>
        void SpentBrass(in Ctx c, float lx, float lz, int seed)
        {
            for (int k = 0; k < 6; k++)
            {
                float a = Hash(seed, k) * 6.283f, r = .012f * Hash(seed, k + 9);
                Dress(c, Part.Cylinder, lx + math.sin(a) * r, lz + math.cos(a) * r, 0, new float3(.004f, .0025f, .004f), Brass, a);
            }
        }

        /// <summary>Damage dressing (band 1 chipped, 2 breached, 3 wrecked): spall, scorch, rubble; radius = the body's reach.</summary>
        void DefenceDamage(in Ctx c, int band, float radius, int seed)
        {
            if (band <= 0) return;
            var p = new float2(c.X, c.Z);
            // scorch on the ground in front (where the hits came from), wider with the band
            float scorch = radius * (band == 1 ? .45f : band == 2 ? .8f : 1.15f);
            math.sincos(c.Yaw, out float sn, out float cs);
            var front = p + new float2(sn, cs) * radius * .55f;
            if (!OverWater(front)) GroundSector(front, 0, scorch, 0, 2 * math.PI, -.0006f, Scorch * c.Tint, SurfaceKind.Soil, 10);
            if (band >= 2 && !OverWater(p)) GroundSector(p, radius * .9f, radius * 1.25f, c.Yaw + 1.2f, c.Yaw + 2.6f, -.0007f, Scorch * 1.4f * c.Tint, SurfaceKind.Soil, 6);
            // spalled concrete at the foot of the front face
            int chunks = band == 1 ? 4 : band == 2 ? 8 : 12;
            for (int k = 0; k < chunks; k++)
            {
                float a = (Hash(seed, k + 100) - .5f) * (band == 1 ? 1.6f : 3.2f);
                float r = radius * (.75f + .35f * Hash(seed, k + 120));
                float s = .012f + .016f * Hash(seed, k + 140) * band;
                Dress(c, Part.Concrete, math.sin(a) * r, math.cos(a) * r, -.002f, new float3(s * 1.3f, s * .7f, s), k % 3 == 0 ? Debris : SpallChunk * (.8f + .2f * Hash(seed, k)), a * 2f, .04f);
            }
            // breached: a rubble mound against the body's front; wrecked: a bigger heap on one flank too
            if (band >= 2) Dress(c, Part.RubbleA, 0, radius * .78f, -.006f, new float3(.12f, .035f, .09f) * (band == 3 ? 1.5f : 1f), Debris * 1.2f, .4f);
            if (band >= 3) Dress(c, Part.CollapseB, -radius * .7f, radius * .1f, -.008f, new float3(.14f, .05f, .12f), Debris, -.9f);
        }

        /// <summary>The dressing of a finished defence (after its body, from <see cref="AuthoredDefense"/>).</summary>
        void DefenceDress(in Ctx c, in BuildingRecord b, int level)
        {
            if (PerfFlags.OffDefenceDress || Showcase) return;
            int band = StructureStore.DamageBand(b.Hp);
            int seed = DistrictPlanner.StableHash(Seed, b.Id, b.Tile);
            bool crew = !b.Memory && band <= 1 && b.Owner >= 0;
            bool tidy = band == 0;
            switch (b.Type)
            {
                case "city_turret":
                {
                    // the rear: a steel ready-ammo locker on the left, a crate stack on the right, two blast barriers either side
                    if (band <= 2)
                    {
                        Dress(c, Part.Box, -.13f, -.15f, 0, new float3(.07f, .044f, .036f), LockerSteel, .2f);
                        Dress(c, Part.Box, -.13f, -.15f, .044f, new float3(.074f, .006f, .04f), LockerSteel * 1.25f, .2f);
                        Dress(c, Part.Box, -.13f, -.132f, .03f, new float3(.05f, .006f, .002f), new float3(.75f, .62f, .2f), .2f);   // the yellow ammunition band
                    }
                    if (tidy) CrateStack(c, .12f, -.16f, 4, -.25f, seed);
                    else if (band <= 2) { CrateStack(c, .14f, -.2f, 2, .5f, seed); Dress(c, Part.Box, .2f, -.08f, 0, new float3(.026f, .036f, .022f), CrateOlive, 1.2f); }   // one knocked on its end
                    // jersey barriers (a low footing and a narrower top) angled across the rear corners
                    for (int s = -1; s <= 1; s += 2)
                        if (band <= 1 || s < 0)
                        {
                            Dress(c, Part.Concrete, s * .215f, -.13f, 0, new float3(.075f, .018f, .026f), new float3(.50f, .49f, .46f), s * .8f, .04f);
                            Dress(c, Part.Concrete, s * .215f, -.13f, .018f, new float3(.072f, .022f, .013f), new float3(.54f, .53f, .50f), s * .8f, .04f);
                        }
                    if (b.Path == "ai") { for (int k = 0; k < 3 && band <= 1; k++) Dress(c, Part.Box, -.05f + k * .022f, -.2f, 0, new float3(.016f, .026f, .008f), Jerry, .1f * k); }
                    else if (tidy) SpentBrass(c, .09f, .1f, seed);
                    if (crew) { Crewman(c, -.06f, -.17f, .4f, seed); Crewman(c, .07f, -.11f, -.5f, seed + 1); }
                    DefenceDamage(c, band, .2f, seed);
                    break;
                }
                case "turret": case "at_emplacement": case "aa_battery": case "artillery_post":
                {
                    if (!DefenseKinds.TryGetValue(b.Type, out var kind)) break;
                    float r = kind.Ring > 0 ? kind.Ring : .35f;
                    bool arty = b.Type == "artillery_post", aa = b.Type == "aa_battery";
                    // fb/defpass3: the SAM site's dump goes between its fire-control shelter and the radar trailer
                    float nx = arty ? -.12f : aa ? -.02f : .1f, nz = -r - .07f;
                    CamoNet(c, nx, nz, arty ? .26f : .2f, .14f, .09f, seed, band >= 2);
                    if (band <= 2)
                    {
                        CrateStack(c, nx - .04f, nz - .01f, band == 0 ? 5 : 2, 0, seed);
                        // shells: a ready rack beside the dump (AA clips in a row, artillery rounds standing on end)
                        int shells = arty ? 6 : aa ? 0 : 4;   // fb/defpass3: a SAM site keeps no shells (its reloads are modelled)
                        for (int k = 0; k < shells && band == 0; k++)
                            Dress(c, Part.Cylinder, nx + .06f + (k % 3) * .012f, nz + .02f + (k / 3) * .012f, 0, new float3(.008f, arty ? .03f : .02f, .008f), Brass * .9f);
                    }
                    if (crew)
                    {
                        Crewman(c, nx + .05f, nz + .07f, .3f, seed);
                        // the gun crew: two at the breech, inside the pit where the close camera sees them over the parapet
                        Crewman(c, -.085f, -.075f, .5f, seed + 1);
                        Crewman(c, .08f, -.09f, -.6f, seed + 3);
                        CrateStack(c, -.02f, -r * .62f, 2, .2f, seed + 4);   // ready ammunition at the gun
                        if (arty || aa) Crewman(c, nx - .08f, nz + .09f, 2.6f, seed + 2);   // carrying up from the dump
                    }
                    DefenceDamage(c, band, r * .8f, seed);
                    break;
                }
                case "bunker":
                {
                    // a net draped over half the roof, crates by the rear door, a sentry
                    if (band <= 1) Dress(c, Part.Net, .02f, -.1f, .112f, new float3(.3f, .03f, .22f), new float3(.9f, .9f, .85f), (Hash(seed, 3) - .5f) * .5f);
                    if (band <= 2) CrateStack(c, .2f, -.36f, band == 0 ? 3 : 1, .4f, seed);
                    if (crew) Crewman(c, .1f, -.4f, 3f, seed);
                    DefenceDamage(c, band, .34f, seed);
                    break;
                }
                case "guard_post": case "watchtower":
                    if (band <= 2) CrateStack(c, .14f, -.1f, band == 0 ? 3 : 1, .7f, seed);
                    if (crew) Crewman(c, -.1f, .12f, 0, seed);
                    DefenceDamage(c, band, .16f, seed);
                    break;
                case "sensor_post":
                    if (band <= 2)
                    {
                        // a field generator with its exhaust, a cable drum and jerrycans
                        Dress(c, Part.Box, .15f, -.13f, 0, new float3(.06f, .034f, .036f), new float3(.38f, .40f, .30f), .3f);
                        Dress(c, Part.Cylinder, .15f, -.15f, .034f, new float3(.006f, .02f, .006f), new float3(.2f, .2f, .2f));
                        Dress(c, Part.Cylinder, -.15f, -.12f, 0, new float3(.03f, .024f, .03f), new float3(.42f, .30f, .2f));
                        for (int k = 0; k < 2; k++) Dress(c, Part.Box, .2f + k * .02f, -.06f, 0, new float3(.016f, .026f, .008f), Jerry);
                    }
                    if (crew) Crewman(c, .08f, -.16f, 2.4f, seed);
                    DefenceDamage(c, band, .2f, seed);
                    break;
            }
        }

        static Mesh crewFar;
        /// <summary>The figure's stand-in past the model LOD distance (four boxes in metres: legs, torso, head, helmet), and its use
        /// as the crew model's LOD in the merged batches (<see cref="AuthoredLods"/>'s cache).</summary>
        static void RegisterCrewLods(Mesh crew)
        {
            if (crew == null || crew == MeshKit.Box || partLods.ContainsKey(crew)) return;
            if (crewFar == null)
                crewFar = new MeshBuilder()
                    .Box(new Vector3(0, 0, 0), new Vector3(.36f, .86f, .24f), Color.white)        // legs
                    .Box(new Vector3(0, .86f, 0), new Vector3(.48f, .6f, .3f), Color.white)       // torso
                    .Box(new Vector3(0, 1.46f, 0), new Vector3(.22f, .2f, .22f), Color.white)     // head
                    .Box(new Vector3(0, 1.6f, 0), new Vector3(.3f, .12f, .3f), Color.white)       // helmet
                    .Build("SE crew far");
            partLods[crew] = new[] { crewFar, crewFar };
        }
    }
}
