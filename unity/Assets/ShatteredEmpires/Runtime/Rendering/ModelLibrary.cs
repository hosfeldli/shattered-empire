using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// Authored 3D models built in Blender by tools/blender/build_military.py and stored as
    /// Resources/Models/&lt;name&gt;.bytes. Each is a baked mesh for SE/InstancedLit: positions and split
    /// normals in Unity space, vertex colour (palette x ambient occlusion), UV1.x = SurfaceKind.
    /// The code-built meshes remain the fallback when a model is missing or unreadable.
    /// </summary>
    public static class ModelLibrary
    {
        static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();

        /// <summary>The authored model, or <paramref name="fallback"/>.</summary>
        public static Mesh Or(string name, Mesh fallback)
        {
            var mesh = Get(name);
            return mesh != null ? mesh : fallback;
        }

        /// <summary>
        /// A level of detail of an authored model (docs/art/VISUAL_DIRECTION.md §9): level 0 is the model itself,
        /// level n is &lt;name&gt;_lod&lt;n&gt; or a legacy name (&lt;name&gt;Lo and &lt;name&gt;_lo for level 1, &lt;name&gt;&lt;n&gt; for the
        /// Blight's numbered LODs). A missing level falls back to the next more detailed one, then to null.
        /// Names are cached per level, so the lookup allocates only the first time.
        /// </summary>
        public static Mesh GetLod(string name, int level)
        {
            if (level <= 0) return Get(name);
            var key = LodKey(name, level);
            if (lodCache.TryGetValue(key, out var cached)) return cached;
            Mesh mesh = Get(name + "_lod" + level);
            if (mesh == null && level == 1) mesh = Get(name + "Lo") ?? Get(name + "_lo");
            if (mesh == null) mesh = GetLod(name, level - 1);
            lodCache[key] = mesh;
            return mesh;
        }

        static readonly Dictionary<(string, int), Mesh> lodCache = new Dictionary<(string, int), Mesh>();
        static (string, int) LodKey(string name, int level) => (name, level);

        /// <summary>How many authored levels a model has (1 when it has no lower LOD; 0 when it is missing).</summary>
        public static int LodCount(string name)
        {
            if (Get(name) == null) return 0;
            int n = 1;
            for (int l = 1; l <= 3; l++)
            {
                bool own = Get(name + "_lod" + l) != null || l == 1 && (Get(name + "Lo") != null || Get(name + "_lo") != null);
                if (!own) break;
                n = l + 1;
            }
            return n;
        }

        public static Mesh Get(string name)
        {
            if (cache.TryGetValue(name, out var cached)) return cached;
            Mesh mesh = null;
            // foliage2 (2026-12-23): trees, shrubs and grass load their second generation (tools/blender/build_foliage2.py,
            // F2_<name>) unless -perf-off foliage2; they draw with FoliageAtlas2, so every vegetation model switches together
            TextAsset asset = null;
            // fb/broadleaf (2026-12-29): oaks, broadleaves, poplars, birches and bushes on a branch skeleton (F3_<name>, the same
            // build_foliage2.py) unless -perf-off broadleaf; a name with no F3 model (the fir, the ferns, grass) keeps its F2 model
            bool plant = !PerfFlags.OffFoliage2 && !PerfFlags.OffBroadleaf && (name.StartsWith("Tree", StringComparison.Ordinal) || name.StartsWith("Shrub", StringComparison.Ordinal));
            // fb/treepass (2026-12-30): the fourth generation on the leaf sprays (tools/blender/build_trees4.py, F4_<name>) unless
            // -perf-off treepass; a name with no F4 model keeps its F3 or F2 one
            if (plant && !PerfFlags.OffTreePass)
            {
                if (FoliageSprays.DevModel("F4_" + name) is byte[] dev) { try { return cache[name] = Decode(dev, name); } catch (Exception e) { Debug.LogWarning("Shattered Empires: dev model " + name + ": " + e.Message); } }
                asset = Resources.Load<TextAsset>("Models/F4_" + name);
            }
            if (asset == null && plant)
                asset = Resources.Load<TextAsset>("Models/F3_" + name);
            if (asset == null && !PerfFlags.OffFoliage2 && (name.StartsWith("Tree", StringComparison.Ordinal) || name.StartsWith("Shrub", StringComparison.Ordinal) || name.StartsWith("Grass", StringComparison.Ordinal)))
                asset = Resources.Load<TextAsset>("Models/F2_" + name);
            if (asset == null) asset = Resources.Load<TextAsset>("Models/" + name);
            if (asset != null)
            {
                var bytes = asset.bytes;
                // An empty level (a header with no vertices: an LOD whose every part was too small to keep) is "not
                // authored", so GetLod falls back to the level above without a warning.
                if (bytes.Length >= 12 && bytes[0] == 'S' && bytes[1] == 'E' && bytes[2] == 'M' && BitConverter.ToInt32(bytes, 4) == 0 && BitConverter.ToInt32(bytes, 8) == 0)
                { Resources.UnloadAsset(asset); cache[name] = null; return null; }
                try { mesh = Decode(bytes, name); }
                catch (Exception e) { Debug.LogWarning("Shattered Empires: model " + name + " unreadable (" + e.Message + "); using the built-in mesh"); }
                Resources.UnloadAsset(asset);
            }
            cache[name] = mesh;
            return mesh;
        }

        /// <summary>
        /// fb/jank (2026-12-27): a model with every triangle that reaches past local z <paramref name="cutZ"/> left out (cached
        /// apart from the whole model). The SP gun's merged turret LOD bakes its barrel at a fixed lay; cut off past the cabin's
        /// face, the barrel is drawn as its own part and elevates. Null when the model is not authored.
        /// </summary>
        public static Mesh GetCut(string name, float cutZ)
        {
            string key = name + "#cut" + cutZ.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
            if (cache.TryGetValue(key, out var cached)) return cached;
            Mesh mesh = null;
            var asset = Resources.Load<TextAsset>("Models/" + name);
            if (asset != null)
            {
                try { mesh = Decode(asset.bytes, name + " cut", (p, i) => CutTriangles(p, i, cutZ)); }
                catch (Exception e) { Debug.LogWarning("Shattered Empires: model " + name + " unreadable (" + e.Message + ")"); }
                Resources.UnloadAsset(asset);
            }
            cache[key] = mesh;
            return mesh;
        }

        /// <summary>
        /// fb/polishmove (2026-12-28): one part of a model, split by its connected pieces (triangles sharing a vertex
        /// position): a piece belongs to the part when every one of its vertices passes <paramref name="inPart"/>; with
        /// <paramref name="part"/> false, the rest of the model. The towed field gun's tube, breech and recuperators are drawn
        /// apart from its carriage this way so the gun can elevate. Cached under <paramref name="tag"/>; null when the model is
        /// not authored or the part is empty.
        /// </summary>
        public static Mesh GetSplit(string name, string tag, Func<Vector3, bool> inPart, bool part)
        {
            string key = name + "#" + tag + (part ? "+" : "-");
            if (cache.TryGetValue(key, out var cached)) return cached;
            Mesh mesh = null;
            var asset = Resources.Load<TextAsset>("Models/" + name);
            if (asset != null)
            {
                try { mesh = Decode(asset.bytes, name + " " + tag + (part ? "" : " rest"), (p, i) => SplitTriangles(p, i, inPart, part)); }
                catch (Exception e) { Debug.LogWarning("Shattered Empires: model " + name + " unreadable (" + e.Message + ")"); }
                Resources.UnloadAsset(asset);
                if (mesh != null && mesh.GetIndexCount(0) == 0) mesh = null;
            }
            cache[key] = mesh;
            return mesh;
        }

        /// <summary>
        /// fb/wrecks (2026-12-28): a copy of a model edited once when first asked for: <paramref name="edit"/> gets the positions,
        /// normals and surfaces (x = SurfaceKind) of every vertex and the triangle list, may move vertices and turn normals in
        /// place, and returns the triangles to keep. The burnt-out vehicle wrecks strip their crews this way, droop a gun and throw
        /// a track (WarzoneRenderer.UnitWrecks.cs). Cached under <paramref name="tag"/>; null when the model is not authored.
        /// </summary>
        public static Mesh GetEdited(string name, string tag, Func<Vector3[], Vector3[], Vector2[], int[], int[]> edit)
        {
            string key = name + "#" + tag;
            if (cache.TryGetValue(key, out var cached)) return cached;
            Mesh mesh = null;
            var asset = Resources.Load<TextAsset>("Models/" + name);
            if (asset != null)
            {
                try { mesh = Decode(asset.bytes, name + " " + tag, null, edit); }
                catch (Exception e) { Debug.LogWarning("Shattered Empires: model " + name + " unreadable (" + e.Message + ")"); }
                Resources.UnloadAsset(asset);
                if (mesh != null && mesh.GetIndexCount(0) == 0) mesh = null;
            }
            cache[key] = mesh;
            return mesh;
        }

        static int[] SplitTriangles(Vector3[] positions, int[] index, Func<Vector3, bool> inPart, bool part)
        {
            // weld by position (the exporter splits vertices at hard edges), then union the triangles' corners
            var weld = new Dictionary<Vector3Int, int>();
            var root = new int[positions.Length];
            var parent = new List<int>();
            for (int i = 0; i < positions.Length; i++)
            {
                var q = Vector3Int.RoundToInt(positions[i] * 2000f);
                if (!weld.TryGetValue(q, out int w)) { w = parent.Count; weld[q] = w; parent.Add(w); }
                root[i] = w;
            }
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            for (int i = 0; i + 2 < index.Length; i += 3)
            {
                int a = Find(root[index[i]]);
                parent[Find(root[index[i + 1]])] = a;
                parent[Find(root[index[i + 2]])] = a;
            }
            var outside = new HashSet<int>();
            for (int i = 0; i < positions.Length; i++) if (!inPart(positions[i])) outside.Add(Find(root[i]));
            var kept = new List<int>(index.Length);
            for (int i = 0; i + 2 < index.Length; i += 3)
                if (outside.Contains(Find(root[index[i]])) != part)
                { kept.Add(index[i]); kept.Add(index[i + 1]); kept.Add(index[i + 2]); }
            return kept.ToArray();
        }

        static int[] CutTriangles(Vector3[] positions, int[] index, float cutZ)
        {
            if (float.IsPositiveInfinity(cutZ)) return index;
            var kept = new List<int>(index.Length);
            for (int i = 0; i + 2 < index.Length; i += 3)
                if (positions[index[i]].z <= cutZ && positions[index[i + 1]].z <= cutZ && positions[index[i + 2]].z <= cutZ)
                { kept.Add(index[i]); kept.Add(index[i + 1]); kept.Add(index[i + 2]); }
            return kept.ToArray();
        }

        // ------------------------------------------------------------------ footprints (mirepile, 2026-12-20)

        /// <summary>Cells per side of a model's footprint grid (<see cref="TryFootprint"/>).</summary>
        public const int FootprintGrid = 8;
        static readonly Dictionary<Mesh, float[]> footprints = new Dictionary<Mesh, float[]>();

        /// <summary>
        /// A model's footprint, for the Mire to pile against what a staged model really stands on rather than its whole
        /// bounding box (a camp's tents, not the square of ground round them): FootprintGrid x FootprintGrid cells over
        /// the mesh bounds' x-z extent (x fastest), each the highest local y any triangle over it reaches (float.MinValue:
        /// nothing). Recorded at decode, while the vertices are still readable; false for any other mesh.
        /// </summary>
        public static bool TryFootprint(Mesh mesh, out float[] tops) => footprints.TryGetValue(mesh, out tops);

        /// <summary>Cells per side of a model's sampled height profile (<see cref="TryProfile"/>).</summary>
        public const int ProfileGrid = 16;
        static readonly Dictionary<Mesh, float[]> profiles = new Dictionary<Mesh, float[]>();
        /// <summary>
        /// fb/construct: a model's height profile, ProfileGrid x ProfileGrid cells over the bounds' x-z extent (x fastest), each
        /// the highest local y of the surface sampled over it (float.MinValue: nothing). Unlike <see cref="TryFootprint"/>, which
        /// gives every cell under a triangle's bounding box the triangle's top, the surface is sampled across each triangle, so a
        /// berm's long slope or a ramp reads low at its foot (CityRenderer.Construction.cs fits its scaffold and shutters to it).
        /// </summary>
        public static bool TryProfile(Mesh mesh, out float[] tops) => profiles.TryGetValue(mesh, out tops);

        static void Footprint(Mesh mesh, Vector3[] p, int[] index)
        {
            const int G = FootprintGrid;
            var b = mesh.bounds;
            float sx = G / Mathf.Max(1e-5f, b.size.x), sz = G / Mathf.Max(1e-5f, b.size.z);
            var tops = new float[G * G];
            for (int i = 0; i < tops.Length; i++) tops[i] = float.MinValue;
            for (int t = 0; t < index.Length; t += 3)
            {
                Vector3 a = p[index[t]], c = p[index[t + 1]], d = p[index[t + 2]];
                float top = Mathf.Max(a.y, Mathf.Max(c.y, d.y));
                int x0 = Mathf.Clamp((int)((Mathf.Min(a.x, Mathf.Min(c.x, d.x)) - b.min.x) * sx), 0, G - 1);
                int x1 = Mathf.Clamp((int)((Mathf.Max(a.x, Mathf.Max(c.x, d.x)) - b.min.x) * sx), 0, G - 1);
                int z0 = Mathf.Clamp((int)((Mathf.Min(a.z, Mathf.Min(c.z, d.z)) - b.min.z) * sz), 0, G - 1);
                int z1 = Mathf.Clamp((int)((Mathf.Max(a.z, Mathf.Max(c.z, d.z)) - b.min.z) * sz), 0, G - 1);
                for (int z = z0; z <= z1; z++) for (int x = x0; x <= x1; x++) if (top > tops[z * G + x]) tops[z * G + x] = top;
            }
            footprints[mesh] = tops;
            // the sampled profile: points across each triangle (a barycentric lattice about a cell apart), each into its cell
            const int P = ProfileGrid;
            float px = P / Mathf.Max(1e-5f, b.size.x), pz = P / Mathf.Max(1e-5f, b.size.z), cellSize = Mathf.Max(b.size.x, b.size.z) / P;
            var prof = new float[P * P];
            for (int i = 0; i < prof.Length; i++) prof[i] = float.MinValue;
            for (int t = 0; t < index.Length; t += 3)
            {
                Vector3 a = p[index[t]], c = p[index[t + 1]], d = p[index[t + 2]];
                float span = Mathf.Max(Mathf.Max(Mathf.Abs(a.x - c.x) + Mathf.Abs(a.z - c.z), Mathf.Abs(c.x - d.x) + Mathf.Abs(c.z - d.z)), Mathf.Abs(d.x - a.x) + Mathf.Abs(d.z - a.z));
                int n = Mathf.Clamp(Mathf.CeilToInt(span / Mathf.Max(1e-5f, cellSize)), 1, 12);
                for (int u = 0; u <= n; u++)
                    for (int v = 0; v <= n - u; v++)
                    {
                        float wu = (float)u / n, wv = (float)v / n;
                        var q = a + (c - a) * wu + (d - a) * wv;
                        int x = Mathf.Clamp((int)((q.x - b.min.x) * px), 0, P - 1), z = Mathf.Clamp((int)((q.z - b.min.z) * pz), 0, P - 1);
                        if (q.y > prof[z * P + x]) prof[z * P + x] = q.y;
                    }
            }
            profiles[mesh] = prof;
        }

        // ------------------------------------------------------------------ texture atlas (SEM2, 2026-12-12)
        //
        // Vertex colour cannot carry camouflage, panel lines, stencils or wear, so models may sample a shared texture
        // array instead (tools/blender/se_atlas.py). Each layer is one PNG, Resources/Textures/UnitAtlas/<layer>.png,
        // all the same size and import settings (linear, BC7, mipmapped, clamped); layers.txt lists them in order. RGB is
        // the baked albedo (paint x AO x grime x wear, in the same sRGB-valued space as vertex colour), A is the team
        // mask: 1 where the instance's team colour multiplies the paint (markings, bands, panels), 0 elsewhere. The array
        // is bound globally as _SE_UnitAtlas, so no material or batch changes; uv1.y carries layer + 1 (0 = vertex colour
        // path, so SEM1 models are unchanged) and uv2 the atlas coordinates.
        static readonly Dictionary<string, int> atlasLayers = new Dictionary<string, int>();
        static Texture2DArray atlas;
        static bool atlasLoaded;
        static readonly HashSet<string> atlasModels = new HashSet<string>();
        static readonly int AtlasId = Shader.PropertyToID("_SE_UnitAtlas");

        /// <summary>True when the named model samples the texture atlas (its team colour lives in the atlas's mask).</summary>
        public static bool UsesAtlas(string name) { Get(name); return atlasModels.Contains(name); }

        /// <summary>The atlas layer index of a layer name, loading the array on first use; -1 when missing.</summary>
        static int AtlasLayer(string layer)
        {
            if (!atlasLoaded) LoadAtlas();
            return atlasLayers.TryGetValue(layer, out int i) ? i : -1;
        }

        static void LoadAtlas()
        {
            atlasLoaded = true;
            var list = Resources.Load<TextAsset>("Textures/UnitAtlas/layers");
            if (list == null) return;
            var names = new List<string>();
            foreach (var raw in list.text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length > 0 && line[0] != '#') names.Add(line);
            }
            Resources.UnloadAsset(list);
            var textures = new List<Texture2D>();
            Texture2D first = null;
            foreach (var n in names)
            {
                var t = Resources.Load<Texture2D>("Textures/UnitAtlas/" + n);
                if (t != null && first == null) first = t;
                textures.Add(t);
            }
            if (first == null) return;
            atlas = new Texture2DArray(first.width, first.height, names.Count, first.graphicsFormat,
                UnityEngine.Experimental.Rendering.TextureCreationFlags.MipChain, first.mipmapCount)
            {
                name = "SE Unit Atlas", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 4,
            };
            for (int i = 0; i < names.Count; i++)
            {
                var t = textures[i];
                if (t == null || t.width != first.width || t.height != first.height || t.graphicsFormat != first.graphicsFormat || t.mipmapCount != first.mipmapCount)
                {
                    Debug.LogWarning("Shattered Empires: unit atlas layer " + names[i] + " missing or not matching layer " + names[0] + " (size, format, mips); its models use vertex colour");
                    continue;
                }
                Graphics.CopyTexture(t, 0, atlas, i);   // every mip, on the GPU (the sources need not be readable)
                atlasLayers[names[i]] = i;
            }
            Shader.SetGlobalTexture(AtlasId, atlas);
        }

        static Mesh Decode(byte[] data, string name, Func<Vector3[], int[], int[]> filter = null, Func<Vector3[], Vector3[], Vector2[], int[], int[]> edit = null)
        {
            if (data.Length >= 48 && data[0] == 'S' && data[1] == 'E' && data[2] == 'M' && data[3] == '2') return DecodeSem2(data, name, filter, edit);
            if (data.Length < 12 || data[0] != 'S' || data[1] != 'E' || data[2] != 'M' || data[3] != '1') throw new FormatException("not an SEM1 mesh");
            int v = BitConverter.ToInt32(data, 4), n = BitConverter.ToInt32(data, 8);
            int expected = 12 + v * (12 + 12 + 4 + 4 + 8) + n * 4;
            if (v <= 0 || n <= 0 || n % 3 != 0 || data.Length != expected) throw new FormatException("size mismatch");
            int o = 12;
            var positions = new Vector3[v]; var normals = new Vector3[v]; var colors = new Color32[v];
            var surfaces = new Vector2[v]; var uv = new Vector2[v]; var index = new int[n];
            for (int i = 0; i < v; i++, o += 12) positions[i] = new Vector3(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), BitConverter.ToSingle(data, o + 8));
            for (int i = 0; i < v; i++, o += 12) normals[i] = new Vector3(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), BitConverter.ToSingle(data, o + 8));
            for (int i = 0; i < v; i++, o += 4) colors[i] = new Color32(data[o], data[o + 1], data[o + 2], data[o + 3]);
            for (int i = 0; i < v; i++, o += 4) surfaces[i] = new Vector2(BitConverter.ToSingle(data, o), 0);
            for (int i = 0; i < v; i++, o += 8) uv[i] = new Vector2(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4));
            for (int i = 0; i < n; i++, o += 4) { int k = BitConverter.ToInt32(data, o); if ((uint)k >= (uint)v) throw new FormatException("index out of range"); index[i] = k; }
            // The exporter swaps Blender's Y and Z (a reflection) but keeps Blender's counter-clockwise order, so
            // every SEM1 triangle arrives back-facing for Unity. With SE/InstancedLit's back-face culling the
            // outside was culled and the inside drawn: models read near-black (round HQ, vehicles, defenses).
            for (int i = 0; i < n; i += 3) { int t = index[i + 1]; index[i + 1] = index[i + 2]; index[i + 2] = t; }
            if (filter != null) index = filter(positions, index);
            if (edit != null) index = edit(positions, normals, surfaces, index);
            var mesh = new Mesh { name = name + " (Blender)", indexFormat = v > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(positions); mesh.SetNormals(normals); mesh.SetColors(colors);
            mesh.SetUVs(0, uv); mesh.SetUVs(1, surfaces);
            mesh.SetTriangles(index, 0);
            mesh.RecalculateBounds();
            Footprint(mesh, positions, index);
            mesh.UploadMeshData(true);
            return mesh;
        }

        /// <summary>
        /// SEM2 (tools/blender/se_atlas.py): 'SEM2' u32 vertexCount u32 indexCount char[36] atlas layer (NUL padded), then
        /// SEM1's arrays (float3 position, float3 normal, u8x4 colour, float surface, float2 uv0) plus float2 atlasUV per
        /// vertex (u &lt; -0.5: this vertex keeps the vertex-colour path), then u32 indices. A missing layer degrades the whole
        /// model to its vertex colour (the exporter writes white there, so it shows as plain paint, never black).
        /// </summary>
        static Mesh DecodeSem2(byte[] data, string name, Func<Vector3[], int[], int[]> filter = null, Func<Vector3[], Vector3[], Vector2[], int[], int[]> edit = null)
        {
            int v = BitConverter.ToInt32(data, 4), n = BitConverter.ToInt32(data, 8);
            int expected = 48 + v * (12 + 12 + 4 + 4 + 8 + 8) + n * 4;
            if (v <= 0 || n <= 0 || n % 3 != 0 || data.Length != expected) throw new FormatException("size mismatch");
            int len = 0; while (len < 36 && data[12 + len] != 0) len++;
            string layerName = System.Text.Encoding.ASCII.GetString(data, 12, len);
            int layer = layerName.Length > 0 ? AtlasLayer(layerName) : -1;
            int o = 48;
            var positions = new Vector3[v]; var normals = new Vector3[v]; var colors = new Color32[v];
            var surfaces = new Vector2[v]; var uv = new Vector2[v]; var uv2 = new Vector2[v]; var index = new int[n];
            for (int i = 0; i < v; i++, o += 12) positions[i] = new Vector3(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), BitConverter.ToSingle(data, o + 8));
            for (int i = 0; i < v; i++, o += 12) normals[i] = new Vector3(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4), BitConverter.ToSingle(data, o + 8));
            for (int i = 0; i < v; i++, o += 4) colors[i] = new Color32(data[o], data[o + 1], data[o + 2], data[o + 3]);
            for (int i = 0; i < v; i++, o += 4) surfaces[i] = new Vector2(BitConverter.ToSingle(data, o), 0);
            for (int i = 0; i < v; i++, o += 8) uv[i] = new Vector2(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4));
            bool any = false;
            for (int i = 0; i < v; i++, o += 8)
            {
                uv2[i] = new Vector2(BitConverter.ToSingle(data, o), BitConverter.ToSingle(data, o + 4));
                if (layer >= 0 && uv2[i].x > -.5f) { surfaces[i].y = layer + 1; any = true; }
            }
            for (int i = 0; i < n; i++, o += 4) { int k = BitConverter.ToInt32(data, o); if ((uint)k >= (uint)v) throw new FormatException("index out of range"); index[i] = k; }
            for (int i = 0; i < n; i += 3) { int t = index[i + 1]; index[i + 1] = index[i + 2]; index[i + 2] = t; }
            if (filter != null) index = filter(positions, index);   // as SEM1
            if (edit != null) index = edit(positions, normals, surfaces, index);
            var mesh = new Mesh { name = name + " (Blender, atlas " + layerName + ")", indexFormat = v > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(positions); mesh.SetNormals(normals); mesh.SetColors(colors);
            mesh.SetUVs(0, uv); mesh.SetUVs(1, surfaces); mesh.SetUVs(2, uv2);
            mesh.SetTriangles(index, 0);
            mesh.RecalculateBounds();
            Footprint(mesh, positions, index);
            mesh.UploadMeshData(true);
            if (any) atlasModels.Add(name);
            return mesh;
        }
    }
}
