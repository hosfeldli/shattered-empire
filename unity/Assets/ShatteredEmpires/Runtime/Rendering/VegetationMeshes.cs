using UnityEngine;

namespace SE.Runtime.Rendering
{
    // Shared botanical meshes, not one GameObject per leaf or plant. The LODs keep the same
    // trunk and crown envelope; distant forests retain their established silhouettes.
    static class VegetationMeshes
    {
        static float H(int i) => Mathf.Repeat(Mathf.Sin(i * 127.13f + 19.7f) * 43758.54f, 1);
        static Vector3 V(float a, float r, float y) => new Vector3(Mathf.Sin(a) * r, y, Mathf.Cos(a) * r);
        static readonly Color Bark = new Color(.39f, .28f, .18f);

        public static Mesh Tree(bool pine, bool low = false)
        {
            var m = new MeshBuilder();
            var fork = new Vector3(.025f, .48f, -.014f);
            m.Beam(Vector3.zero, fork, .048f, .026f, low ? 5 : 9, Bark)
                .Beam(fork, new Vector3(-.018f, 1.13f, .025f), .026f, .004f, low ? 4 : 7, Bark);
            for (int i = 0; i < (low ? 3 : 6); i++)
                m.Beam(V(i * 2.39996f, .10f, .006f), new Vector3(0, .15f, 0), .018f, .015f, 4, Bark);
            if (pine)
            {
                int tiers = low ? 6 : 9, arms = low ? 4 : 7;
                for (int k = 0; k < tiers; k++)
                {
                    float y = .22f + k * (.84f / tiers), reach = .37f * (1 - k / (tiers + 1.3f));
                    for (int j = 0; j < arms; j++)
                    {
                        float a = j * Mathf.PI * 2 / arms + k * 1.37f;
                        var tip = V(a, reach, y + .035f + H(k * 17 + j) * .035f);
                        m.Beam(new Vector3(0, y + .055f, 0), tip, .012f, .003f, 4, Bark);
                        for (int p = 0; p < (low ? 2 : 4); p++)
                        {
                            var center = Vector3.Lerp(new Vector3(0, y + .06f, 0), tip, .38f + p * .19f);
                            float r = (low ? .10f : .074f) * (1 - k / (tiers + 3f));
                            Spray(m, center, r, a + p * .81f, low ? 4 : 7, true, k * 37 + j * 9 + p);
                        }
                    }
                }
                Spray(m, new Vector3(-.018f, 1.10f, .025f), .065f, 0, 7, true, 81);
            }
            else
            {
                int arms = low ? 7 : 11;
                for (int k = 0; k < arms; k++)
                {
                    float a = k * 2.39996f, reach = .20f + H(k + 6) * .10f;
                    float y = .55f + (k / (float)arms) * .43f;
                    var start = new Vector3(.016f, .29f + k * .035f, 0);
                    var elbow = V(a, reach * .53f, y - .12f);
                    var end = V(a + .18f, reach, y);
                    m.Beam(start, elbow, .023f - k * .0012f, .010f, low ? 4 : 6, Bark)
                        .Beam(elbow, end, .010f, .003f, 4, Bark);
                    int twigs = low ? 2 : 4;
                    for (int j = 0; j < twigs; j++)
                    {
                        float b = a + (j - (twigs - 1) * .5f) * .85f;
                        var twig = end + V(b, .065f + H(k * 7 + j) * .055f, (j % 2) * .045f);
                        if (!low) m.Beam(Vector3.Lerp(elbow, end, .6f), twig, .005f, .0015f, 3, Bark);
                        Spray(m, twig, low ? .13f : .095f, b, low ? 5 : 12, false, k * 29 + j * 7);
                    }
                }
                Spray(m, new Vector3(-.02f, 1.04f, .025f), .12f, .3f, low ? 7 : 18, false, 401);
            }
            return m.Build((pine ? "Branching fir" : "Asymmetric broadleaf") + (low ? " canopy LOD" : " leaf canopy"));
        }

        static void Spray(MeshBuilder m, Vector3 center, float radius, float rotation, int leaves, bool pine, int seed)
        {
            if (!pine)
            {
                // Each cutout is a photographed twig containing many small leaves. Several
                // intersecting sprays make a full crown without oversized polygon leaves.
                int sprays = leaves > 8 ? 5 : 3;
                m.Surface(SurfaceKind.Foliage);
                for (int j = 0; j < sprays; j++)
                {
                    float a = rotation + j * 2.39996f;
                    var p = center + V(a, radius * .46f, (H(seed + j * 3) - .5f) * radius);
                    var right = V(a, radius * (1.15f + H(seed + j) * .45f), .025f * (H(seed + j * 7) - .5f));
                    var up = new Vector3(-Mathf.Cos(a) * .025f, .025f + H(seed + j * 11) * .045f, Mathf.Sin(a) * .025f);
                    var col = Color.Lerp(new Color(.83f, .88f, .77f), Color.white, H(seed + j * 13));
                    m.Quad(p - right - up, p + right - up, p + right + up, p - right + up, col);
                }
                m.Surface(SurfaceKind.Plain);
                return;
            }
            for (int j = 0; j < leaves; j++)
            {
                float a = rotation + j * 2.39996f, r = radius * Mathf.Sqrt(H(seed + j * 3));
                var p = center + V(a, r, (H(seed + j * 7) - .5f) * radius * 1.1f);
                var along = V(a + .5f, .040f + H(seed + j) * .024f, .012f + H(seed + j * 13) * .022f);
                var side = V(a + Mathf.PI * .5f + .5f, .010f, 0);
                var col = Color.Lerp(new Color(.67f, .74f, .59f), new Color(1, 1, .91f), H(seed + j * 11));
                Leaf(m, p - along * .45f, p + side, p + along * .55f, p - side, col);
            }
        }

        static void Leaf(MeshBuilder m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
        {
            m.Quad(a, b, c, d, color);
        }

        public static Mesh Grass()
        {
            var m = new MeshBuilder();
            for (int i = 0; i < 34; i++)
            {
                float a = i * 2.39996f, r = Mathf.Sqrt(H(i + 8)) * .20f;
                var p = V(a, r, 0); float height = .003f + H(i + 4) * .006f;
                var side = V(a + 1.57f, .00035f + H(i) * .00030f, 0);
                var bend = p + V(a, .002f, height * .58f); var tip = p + V(a, .006f, height);
                var col = Color.Lerp(new Color(.83f, .87f, .65f), Color.white, H(i + 11));
                m.Quad(p - side, p + side, bend + side * .55f, bend - side * .55f, col * .87f);
                m.Tri(bend - side * .55f, bend + side * .55f, tip, col);
            }
            return m.Build("Wind swept grass tuft");
        }

        public static Mesh Understory()
        {
            var m = new MeshBuilder();
            for (int k = 0; k < 6; k++)
            {
                float a = k * 2.39996f;
                var tip = V(a, .21f, .08f + H(k) * .16f);
                m.Beam(Vector3.zero, tip, .006f, .002f, 3, Bark);
                Spray(m, tip, .075f, a, 8, false, k * 41);
            }
            return m.Build("Fern and woodland understory");
        }

        public static Mesh DistantCanopy(bool pine)
        {
            var m = new MeshBuilder().Beam(Vector3.zero, Vector3.up * .75f, .035f, .012f, 4, Bark);
            if (pine)
                for (int i = 0; i < 4; i++) m.Cylinder(Vector3.up * (.22f + i * .20f), .33f - i * .065f, .015f, .35f, 6, Color.white);
            else
            {
                m.Blob(new Vector3(.03f, .77f, 0), new Vector3(.34f, .29f, .31f), Color.white);
                m.Blob(new Vector3(-.12f, .66f, .12f), new Vector3(.22f, .20f, .22f), new Color(.83f, .89f, .77f));
            }
            return m.Build(pine ? "Distant fir silhouette" : "Distant broadleaf silhouette");
        }

        /// <summary>
        /// The farthest LOD (strategic zoom): one crown shape and no trunk, a few triangles per tree. It keeps
        /// the DistantCanopy envelope so forests do not change shape when they switch.
        /// </summary>
        public static Mesh Speck(bool pine)
        {
            var m = new MeshBuilder();
            if (pine) m.Cylinder(Vector3.up * .10f, .27f, 0, 1.0f, 5, Color.white);   // foliage lane: the narrow spruce (build_trees.py)
            else m.Ellipsoid(new Vector3(.02f, .71f, .02f), new Vector3(.36f, .33f, .34f), Color.white, 3, 5);
            return m.Build(pine ? "Far fir speck" : "Far broadleaf speck");
        }

        /// <summary>
        /// R13 (feedback 2026-12-18, biomes): a weathered boulder for rock outcrops (rocky desert above all; fells, hills and
        /// tundra elsewhere). A subdivided octahedron pushed out by smooth lumps, then cut by a few fracture planes so it
        /// shows flat cleaved faces and edges that catch the low sun, wider than tall, with its base sunk below y = 0.
        /// Flat-shaded, the rock surface material (SE_Surface reads object space, so no UVs are needed). About 1 x .6 x 1
        /// before the instance scale; <paramref name="low"/> is the far LOD (one subdivision: 32 triangles instead of 128).
        /// </summary>
        public static Mesh Boulder(bool low)
        {
            var m = new MeshBuilder().Surface(SurfaceKind.Rock);
            var col = new Color(.64f, .62f, .59f);
            Vector3[] p = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            int[] f = { 0, 4, 3, 0, 3, 5, 0, 5, 2, 0, 2, 4, 1, 3, 4, 1, 5, 3, 1, 2, 5, 1, 4, 2 };
            for (int k = 0; k < f.Length; k += 3) RockFace(m, p[f[k]], p[f[k + 1]], p[f[k + 2]], low ? 1 : 2, col);
            return m.Build(low ? "Boulder far LOD" : "Weathered boulder");
        }

        static void RockFace(MeshBuilder m, Vector3 a, Vector3 b, Vector3 c, int depth, Color col)
        {
            if (depth > 0)
            {
                var ab = (a + b).normalized; var bc = (b + c).normalized; var ca = (c + a).normalized;
                RockFace(m, a, ab, ca, depth - 1, col); RockFace(m, ab, b, bc, depth - 1, col);
                RockFace(m, ca, bc, c, depth - 1, col); RockFace(m, ab, bc, ca, depth - 1, col);
                return;
            }
            Vector3 pa = RockPoint(a), pb = RockPoint(b), pc = RockPoint(c);
            // outward winding whatever the subdivision order (front faces have normal Cross(b - a, c - a))
            var centre = (pa + pb + pc) / 3f - new Vector3(0, .2f, 0);
            if (Vector3.Dot(Vector3.Cross(pb - pa, pc - pa), centre) < 0) { var t = pb; pb = pc; pc = t; }
            // a little tonal variation by facet: paler on top (weathered), darker toward the ground
            float shade = .86f + .14f * Mathf.Clamp01((pa.y + pb.y + pc.y) / 3f / .55f) + (H((int)(centre.x * 97 + centre.z * 61)) - .5f) * .08f;
            m.Tri(pa, pb, pc, col * shade);
        }

        /// <summary>A point of the boulder surface for unit direction d (a function of d alone, so shared corners meet).</summary>
        static Vector3 RockPoint(Vector3 d)
        {
            d.Normalize();
            float lump = Mathf.Sin(d.x * 3.1f + 1.7f) * Mathf.Cos(d.z * 2.7f - .6f) * .16f + Mathf.Sin((d.y + d.x) * 6.3f + .9f) * .06f
                + Mathf.Sin(d.z * 8.9f - d.y * 4.1f) * .03f;
            var q = d * (.5f * (1f + lump));
            q.y *= .66f;
            // fracture planes: anything past a plane is pressed back onto it (flat cleaved faces with crisp edges)
            for (int k = 0; k < 4; k++)
            {
                float a = k * 2.39996f + .4f, tilt = .35f + H(k + 31) * .55f;
                var n = new Vector3(Mathf.Sin(a) * Mathf.Cos(tilt), Mathf.Sin(tilt), Mathf.Cos(a) * Mathf.Cos(tilt));
                float cut = .3f + H(k + 17) * .08f, over = Vector3.Dot(q, n) - cut;
                if (over > 0) q -= n * over;
            }
            // the base is buried: everything below sinks under a flat footing
            if (q.y < -.06f) q.y = -.06f - (q.y + .06f) * .2f;
            return q + new Vector3(0, .05f, 0);
        }
    }
}
