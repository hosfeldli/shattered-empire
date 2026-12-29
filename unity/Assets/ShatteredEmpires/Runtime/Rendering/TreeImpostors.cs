using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// fb/treelook (2026-12-29): hemi-octahedral impostors of the tree species, baked once at load from the F2 models.
    /// Past the Lo band (36 from the logical eye) a tree used to be three crossed cards (the Blender _lod2) and past 150 an
    /// ellipsoid speck; from far out a forest read as noise or as specks. An impostor shows the real tree from the view
    /// direction (64 frames over the upper hemisphere, the three nearest blended; SETreeLook.hlsl), lit per pixel with baked
    /// normals and crown occlusion, at one quad per tree.
    /// Sets: 0 broadleaf, 1 fir, 2 oak, 3 poplar, 4 birch, then the bare variants 5 broadleaf, 6 oak, 7 poplar, 8 birch.
    /// Atlases: albedo 1024² (128 px a frame), normal 512² per set, mip-mapped (about 63 MB for the nine sets).
    /// Off with <c>-perf-off impostors</c> (the cross-card and speck bands return).
    /// </summary>
    public static class TreeImpostors
    {
        public const int Sets = 9, Frames = 8;
        const int BakeSize = 2048, AlbedoSize = 1024, NormalSize = 512;
        static readonly int AlbedoId = Shader.PropertyToID("_SE_ImpAlbedo"), NormalId = Shader.PropertyToID("_SE_ImpNormal");
        static readonly int ShapeId = Shader.PropertyToID("_SE_ImpShape");
        static readonly int BakeDirId = Shader.PropertyToID("_SE_BakeDir"), BakeRightId = Shader.PropertyToID("_SE_BakeRight"), BakeUpId = Shader.PropertyToID("_SE_BakeUp");
        static readonly int BakeCellId = Shader.PropertyToID("_SE_BakeCell"), BakeShapeId = Shader.PropertyToID("_SE_BakeShape"), BakeBareId = Shader.PropertyToID("_SE_BakeBare");
        /// <summary>The per-draw vector SE/Foliage reads (InstanceBatch.ExtraId): x set, y bare set, z 1 = blend three frames.</summary>
        public static readonly int ParamsId = Shader.PropertyToID("_SE_ImpParams");

        static bool tried, ready;
        static Texture2DArray albedo, normal;
        static readonly Mesh[] quads = new Mesh[Sets];
        static readonly Vector4[] shapes = new Vector4[12];

        /// <summary>Baked and switched on (bakes on the first call).</summary>
        public static bool Ready
        {
            get
            {
                if (PerfFlags.OffImpostors) return false;
                if (!tried) Bake();
                return ready;
            }
        }

        /// <summary>The impostor quad of set s (its bounds are the species model's, for the CPU path's culling).</summary>
        public static Mesh Quad(int s) => quads[Mathf.Clamp(s, 0, Sets - 1)];

        public static Vector3 FrameDir(int x, int y)
        {
            float ex = x / (Frames - 1f) * 2f - 1f, ey = y / (Frames - 1f) * 2f - 1f;
            float px = (ex + ey) * .5f, pz = (ex - ey) * .5f;
            return new Vector3(px, 1f - Mathf.Abs(px) - Mathf.Abs(pz), pz).normalized;
        }

        public static void Basis(Vector3 dir, out Vector3 right, out Vector3 up)
        {
            var up0 = Mathf.Abs(dir.y) > .999f ? Vector3.forward : Vector3.up;
            right = Vector3.Cross(up0, dir).normalized;
            up = Vector3.Cross(dir, right);
        }

        static void Bake()
        {
            tried = true;
            var mat = RenderResources.TreeFoliage;
            if (mat == null || !SystemInfo.supportsComputeShaders || SystemInfo.supportedRenderTargetCount < 2) return;
            int pass = mat.FindPass("SEImpostorBake");
            if (pass < 0) { Debug.LogWarning("Shattered Empires: SE/Foliage has no SEImpostorBake pass; tree impostors off"); return; }
            var meshes = new Mesh[Sets];
            meshes[0] = MeshKit.Deciduous; meshes[1] = MeshKit.Conifer;
            meshes[2] = ModelLibrary.Get("TreeOak"); meshes[3] = ModelLibrary.Get("TreePoplar"); meshes[4] = ModelLibrary.Get("TreeBirch");
            for (int k = 2; k < 5; k++) if (meshes[k] == null) meshes[k] = meshes[0];
            meshes[5] = meshes[0]; meshes[6] = meshes[2]; meshes[7] = meshes[3]; meshes[8] = meshes[4];
            if (meshes[0] == null || meshes[1] == null) return;
            var t0 = Time.realtimeSinceStartup;
            var desc = new RenderTextureDescriptor(BakeSize, BakeSize, GraphicsFormat.R8G8B8A8_UNorm, 0) { useMipMap = true, autoGenerateMips = false, sRGB = false, msaaSamples = 1 };
            var rt0 = new RenderTexture(desc) { name = "SE impostor bake albedo" };
            var rt1 = new RenderTexture(desc) { name = "SE impostor bake normal" };
            var depth = new RenderTexture(BakeSize, BakeSize, 24, RenderTextureFormat.Depth) { name = "SE impostor bake depth" };
            rt0.Create(); rt1.Create(); depth.Create();
            albedo = new Texture2DArray(AlbedoSize, AlbedoSize, Sets, TextureFormat.RGBA32, true, true) { name = "SE tree impostors albedo", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp, anisoLevel = 2 };
            normal = new Texture2DArray(NormalSize, NormalSize, Sets, TextureFormat.RGBA32, true, true) { name = "SE tree impostors normal", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            albedo.Apply(false, true); normal.Apply(false, true);
            float flip = SystemInfo.graphicsUVStartsAtTop ? -1f : 1f;
            var cmd = new CommandBuffer { name = "SE tree impostor bake" };
            var colors = new RenderTargetIdentifier[] { rt0, rt1 };
            string dump = DumpDir();
            for (int s = 0; s < Sets; s++)
            {
                var mesh = meshes[s];
                var b = mesh.bounds;
                float radius = Mathf.Max(b.extents.magnitude, .01f);
                shapes[s] = new Vector4(b.center.x, b.center.y, b.center.z, radius);
                cmd.Clear();
                cmd.SetRenderTarget(colors, depth);
                cmd.ClearRenderTarget(true, true, new Color(0, 0, 0, 0));
                cmd.SetGlobalVector(BakeShapeId, shapes[s]);
                cmd.SetGlobalFloat(BakeBareId, s >= 5 ? 1f : 0f);
                for (int y = 0; y < Frames; y++)
                    for (int x = 0; x < Frames; x++)
                    {
                        var dir = FrameDir(x, y);
                        Basis(dir, out var right, out var up);
                        cmd.SetGlobalVector(BakeDirId, dir);
                        cmd.SetGlobalVector(BakeRightId, right);
                        cmd.SetGlobalVector(BakeUpId, up);
                        cmd.SetGlobalVector(BakeCellId, new Vector4(x, y, Frames, flip));
                        for (int sub = 0; sub < mesh.subMeshCount; sub++) cmd.DrawMesh(mesh, Matrix4x4.identity, mat, sub, pass);
                    }
                Graphics.ExecuteCommandBuffer(cmd);
                rt0.GenerateMips(); rt1.GenerateMips();
                // the arrays take the bake from its first mip down (a 2x supersampled mip 0)
                for (int m = 0; m < albedo.mipmapCount && m + 1 < rt0.mipmapCount; m++) Graphics.CopyTexture(rt0, 0, m + 1, albedo, s, m);
                for (int m = 0; m < normal.mipmapCount && m + 2 < rt1.mipmapCount; m++) Graphics.CopyTexture(rt1, 0, m + 2, normal, s, m);
                if (dump != null && s < 2) Dump(rt0, System.IO.Path.Combine(dump, "impostor_albedo_" + s + ".png"));
                if (dump != null && s < 2) Dump(rt1, System.IO.Path.Combine(dump, "impostor_normal_" + s + ".png"));
                quads[s] = MakeQuad(b, s);
            }
            cmd.Release();
            rt0.Release(); rt1.Release(); depth.Release();
            Object.Destroy(rt0); Object.Destroy(rt1); Object.Destroy(depth);
            Shader.SetGlobalTexture(AlbedoId, albedo);
            Shader.SetGlobalTexture(NormalId, normal);
            Shader.SetGlobalVectorArray(ShapeId, shapes);
            ready = true;
            Debug.Log($"Shattered Empires: tree impostors baked ({Sets} sets, {Frames}x{Frames} frames) in {(Time.realtimeSinceStartup - t0) * 1000f:F0} ms");
        }

        static Mesh MakeQuad(Bounds b, int s)
        {
            var m = new Mesh { name = "SE tree impostor " + s };
            m.SetVertices(new[] { new Vector3(-1, -1, 0), new Vector3(1, -1, 0), new Vector3(1, 1, 0), new Vector3(-1, 1, 0) });
            m.SetNormals(new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward });
            m.SetColors(new[] { Color.white, Color.white, Color.white, Color.white });
            m.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            m.SetUVs(1, new[] { new Vector2(16, 0), new Vector2(16, 0), new Vector2(16, 0), new Vector2(16, 0) });   // surface 16: impostor (SE/Foliage)
            m.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            m.bounds = b;
            m.UploadMeshData(true);
            return m;
        }

        static string DumpDir()
        {
            foreach (var a in System.Environment.GetCommandLineArgs())
                if (a.StartsWith("-treelook-dump=")) return a.Substring("-treelook-dump=".Length);
            return null;
        }

        static void Dump(RenderTexture rt, string path)
        {
            try
            {
                var prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, true);
                tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.Destroy(tex);
            }
            catch (System.Exception e) { Debug.LogWarning("Shattered Empires: impostor dump failed: " + e.Message); }
        }
    }
}
