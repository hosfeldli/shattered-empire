using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// fb/craters (2026-12-26): shell craters as one shared field of damaged ground instead of a decal each.
    /// User: "those craters look horrible, and when they overlap they just look like stickers".
    ///
    /// Every crater source (the server's craters, WarzoneRenderer.GroundMarks; the client's fresh ones, EffectsRenderer)
    /// is an <see cref="InstanceBatch"/> of quads drawn with <see cref="Ground"/>. Instance layout: a flat quad of side
    /// 2 * <see cref="Extent"/> * radius (uniform in x and z), colour x seed 0..1, y freshness 1..0, z unused, w opacity.
    /// - Once the craters or the view change, <see cref="Render"/> splats every source into one half-float mask over the
    ///   ground round the camera (SE/CraterSplat, max blending per channel: churn, bowl depth, lip height, soot). Overlaps
    ///   merge there: the deepest bowl, highest lip and widest churn win, nothing adds up into black.
    /// - Each source then draws its quads with SE/CraterGround, which shades the ground from the mask alone (the quad only
    ///   chooses which pixels to visit) and marks each pixel in the stencil, so a pixel under three craters is shaded
    ///   once, from the same merged field. Paved ground (SE/GroundOverlay's stencil bit) gets broken concrete, the rest
    ///   turned soil.
    /// Visual only, client only. Off: <c>-perf-off craters</c> (the fxweak crater decals).
    /// </summary>
    public sealed class CraterField : IDisposable
    {
        /// <summary>A crater quad's half-size, in crater radii (the churn and thrown clods reach about 2.4).</summary>
        public const float Extent = 2.6f;
        /// <summary>Draw order: after the draped overlays (Geometry-5) and the rubble dust (-4), before units and buildings.</summary>
        public const int Queue = (int)RenderQueue.Geometry - 3;
        const int Size = 2048;
        const float MaxSide = 150f, MinSide = 12f, Margin = 1.35f;

        static readonly int MaskId = Shader.PropertyToID("_CF_Mask"), Mask2Id = Shader.PropertyToID("_CF_Mask2"), SplatRectId = Shader.PropertyToID("_CF_SplatRect"), DebugId = Shader.PropertyToID("_CF_Debug"), HeightId = Shader.PropertyToID("_CF_Height"), RectId = Shader.PropertyToID("_CF_Rect"), TexelId = Shader.PropertyToID("_CF_Texel");
        static readonly int ExtentId = Shader.PropertyToID("_CF_Extent"), InstancesId = Shader.PropertyToID("_Instances"), ImageOffsetId = Shader.PropertyToID("_SE_ImageOffset");

        static CraterField shared;
        static int users;

        /// <summary>The ground material every source draws its crater quads with.</summary>
        public readonly Material Ground;
        readonly Material splat;
        readonly Mesh quad, grid;
        // the ground height under the masks (a coarse grid): crater quads drape on it, so every quad over a pixel lies on
        // the same surface and reads the masks at the same place (a flat quad at its own height read them a little off)
        const int HeightN = 65;
        const float MinRedraw = .2f;
        bool dirty;
        float drawnAt;
        float4 heightRect = new float4(float.NaN);
        readonly Texture2D heights;
        readonly float[] heightData = new float[HeightN * HeightN];
        readonly RenderTexture mask, mask2;
        readonly RenderTargetIdentifier[] targets;
        readonly CommandBuffer cmd = new CommandBuffer { name = "SE crater field" };
        readonly List<InstanceBatch> sources = new List<InstanceBatch>();
        readonly List<int> seen = new List<int>();
        readonly List<MaterialPropertyBlock> blocks = new List<MaterialPropertyBlock>();
        float4 rect;          // min x, min z, side (world, Unity space)
        bool drawn;
        int renderedFrame = -1;
        /// <summary>Mask redraws so far (stress and capture logs).</summary>
        public int Redraws;

        /// <summary>The shared field (created on first use), or null when it is off or the GPU cannot run it. Pair with <see cref="Release"/>.</summary>
        public static CraterField Acquire()
        {
            if (PerfFlags.OffCraters) return null;
            if (shared == null)
            {
                var g = Resources.Load<Shader>("Shaders/CraterGround");
                var s = Resources.Load<Shader>("Shaders/CraterSplat");
                if (g == null || s == null || !g.isSupported || !s.isSupported || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)) return null;
                shared = new CraterField(g, s);
            }
            users++;
            return shared;
        }

        public static void Release(CraterField field)
        {
            if (field == null || field != shared) return;
            if (--users > 0) return;
            shared.Dispose();
            shared = null;
        }

        CraterField(Shader ground, Shader splatShader)
        {
            Ground = new Material(ground) { name = "SE crater ground", enableInstancing = true, renderQueue = Queue, hideFlags = HideFlags.DontSave };
            splat = new Material(splatShader) { name = "SE crater splat", hideFlags = HideFlags.DontSave };
            splat.SetFloat(ExtentId, Extent);
            quad = new Mesh { name = "SE crater quad", hideFlags = HideFlags.DontSave };
            quad.SetVertices(new[] { new Vector3(-.5f, 0, -.5f), new Vector3(-.5f, 0, .5f), new Vector3(.5f, 0, .5f), new Vector3(.5f, 0, -.5f) });
            quad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) });
            quad.SetNormals(new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up });
            quad.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            quad.bounds = new Bounds(Vector3.zero, new Vector3(1, .1f, 1));
            grid = GridMesh(8);
            heights = new Texture2D(HeightN, HeightN, TextureFormat.RFloat, false, true) { name = "SE crater field ground", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
            Shader.SetGlobalTexture(HeightId, heights);
            mask = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            {
                name = "SE crater field", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false, autoGenerateMips = false,
            };
            mask.Create();
            // cracks, chunks and ejecta rays: 8 bits are plenty
            mask2 = new RenderTexture(Size, Size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
            {
                name = "SE crater field detail", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, useMipMap = false, autoGenerateMips = false,
            };
            mask2.Create();
            targets = new RenderTargetIdentifier[] { mask, mask2 };
            Shader.SetGlobalTexture(MaskId, mask);
            Shader.SetGlobalTexture(Mask2Id, mask2);
            Shader.SetGlobalFloat(DebugId, System.Environment.GetEnvironmentVariable("SE_CRATER_DEBUG") == "1" ? 1f : 0f);
            Shader.SetGlobalVector(RectId, new Vector4(0, 0, 1e-6f, 1e-6f));   // nothing drawn yet: every lookup lands on the cleared mask
        }

        /// <summary>For capture logs: redraws, the covered side and the craters per source.</summary>
        public static string Describe()
        {
            if (shared == null) return "crater field off";
            var sb = new System.Text.StringBuilder("crater field redraws " + shared.Redraws + " side " + shared.rect.z.ToString("0.0") + " sources");
            foreach (var b in shared.sources) sb.Append(' ').Append(b.Count);
            return sb.ToString();
        }

        /// <summary>The unit quad (side 1 on XZ, UVs 0..1, subdivided to drape on the ground) the crater sources draw.</summary>
        public Mesh Quad => grid;

        static Mesh GridMesh(int n)
        {
            var m = new Mesh { name = "SE crater grid", hideFlags = HideFlags.DontSave };
            var v = new Vector3[(n + 1) * (n + 1)];
            var uv = new Vector2[v.Length];
            var nm = new Vector3[v.Length];
            for (int y = 0; y <= n; y++)
                for (int x = 0; x <= n; x++)
                {
                    int i = y * (n + 1) + x;
                    v[i] = new Vector3(x / (float)n - .5f, 0, y / (float)n - .5f);
                    uv[i] = new Vector2(x / (float)n, y / (float)n);
                    nm[i] = Vector3.up;
                }
            var t = new int[n * n * 6];
            for (int y = 0, k = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    int i = y * (n + 1) + x;
                    t[k++] = i; t[k++] = i + n + 1; t[k++] = i + n + 2;
                    t[k++] = i; t[k++] = i + n + 2; t[k++] = i + 1;
                }
            m.vertices = v; m.uv = uv; m.normals = nm; m.triangles = t;
            m.bounds = new Bounds(Vector3.zero, new Vector3(1, 1f, 1));
            return m;
        }

        public void AddSource(InstanceBatch batch) { if (batch != null && !sources.Contains(batch)) { sources.Add(batch); seen.Add(int.MinValue); drawn = false; } }
        public void RemoveSource(InstanceBatch batch) { int i = sources.IndexOf(batch); if (i >= 0) { sources.RemoveAt(i); seen.RemoveAt(i); drawn = false; } }

        /// <summary>
        /// Redraws the mask when a source changed or the view left the area it covers (once a frame at most; call before the
        /// sources draw). groundY gives the ground height at a Unity-space point.
        /// </summary>
        public void Render(WrapImages images, Func<float, float, float> groundY)
        {
            if (renderedFrame == Time.frameCount) return;
            renderedFrame = Time.frameCount;
            var cam = images.Camera;
            if (cam == null) return;
            int total = 0;
            for (int i = 0; i < sources.Count; i++)
            {
                total += sources[i].Count;
                if (seen[i] != sources[i].Version) { seen[i] = sources[i].Version; dirty = true; }
            }
            bool changed = !drawn || dirty;
            if (total == 0) { if (changed) { drawn = true; ClearMask(); } return; }
            if (!ViewRect(cam, groundY, out float2 vmin, out float2 vmax)) return;
            float vside = math.cmax(vmax - vmin);
            bool covered = drawn && vmin.x >= rect.x && vmin.y >= rect.y && vmax.x <= rect.x + rect.z && vmax.y <= rect.y + rect.z
                && (vside * Margin * 1.8f >= rect.z || rect.z <= MinSide * 1.01f);
            if (!changed && covered) return;
            // new or fading craters alone redraw at most five times a second: a busy battle adds craters every frame, and a
            // hole showing a few frames after its blast is hidden by the blast itself
            if (covered && drawn && Time.unscaledTime - drawnAt < MinRedraw) return;
            if (!covered)
            {
                float side = math.clamp(vside * Margin, MinSide, MaxSide);
                float2 c = (vmin + vmax) * .5f;
                float texel = side / Size;
                c = math.round(c / texel) * texel;
                rect = new float4(c - side * .5f, side);
            }
            Draw(images, groundY);
        }

        void ClearMask()
        {
            cmd.Clear();
            cmd.SetRenderTarget(targets, mask);
            cmd.ClearRenderTarget(false, true, Color.clear);
            Graphics.ExecuteCommandBuffer(cmd);
        }

        void FillHeights(WrapImages images, Func<float, float, float> groundY)
        {
            for (int y = 0; y < HeightN; y++)
                for (int x = 0; x < HeightN; x++)
                {
                    float wx = rect.x + rect.z * (x + .5f) / HeightN, wz = rect.y + rect.z * (y + .5f) / HeightN;
                    if (images.Wrap && images.Period > 0) wx -= images.Period * Mathf.Floor(wx / images.Period);
                    heightData[y * HeightN + x] = groundY != null ? groundY(wx, wz) : 0f;
                }
            heights.SetPixelData(heightData, 0);
            heights.Apply(false, false);
        }

        void Draw(WrapImages images, Func<float, float, float> groundY)
        {
            drawn = true;
            dirty = false;
            drawnAt = Time.unscaledTime;
            Redraws++;
            float inv = 1f / rect.z;
            // the ground under the window only changes when the window moves
            if (!heightRect.Equals(rect)) { heightRect = rect; FillHeights(images, groundY); }
            var r = new Vector4(rect.x, rect.y, inv, inv);
            cmd.Clear();
            cmd.SetRenderTarget(targets, mask);
            cmd.ClearRenderTarget(false, true, Color.clear);
            splat.SetVector(SplatRectId, r);
            int block = 0;
            float cx = rect.x + rect.z * .5f;
            int images3 = images.Wrap && images.Period > 0 ? 3 : 1;
            float near = images3 == 3 ? images.Period * Mathf.Round(cx / images.Period) : 0f;
            foreach (var src in sources)
            {
                if (src.Count == 0) continue;
                src.Upload();
                var buffer = src.CurrentBuffer;
                if (buffer == null) continue;
                for (int k = 0; k < images3; k++)
                {
                    float off = images3 == 3 ? near + (k - 1) * images.Period : 0f;
                    if (block >= blocks.Count) blocks.Add(new MaterialPropertyBlock());
                    var mpb = blocks[block++];
                    mpb.SetBuffer(InstancesId, buffer);
                    mpb.SetVector(ImageOffsetId, new Vector4(off, 0, 0, 0));
                    cmd.DrawMeshInstancedProcedural(quad, 0, splat, 0, src.Count, mpb);
                }
            }
            Graphics.ExecuteCommandBuffer(cmd);
            Shader.SetGlobalTexture(MaskId, mask);
            Shader.SetGlobalTexture(Mask2Id, mask2);
            Shader.SetGlobalVector(RectId, r);
            Shader.SetGlobalVector(TexelId, new Vector4(1f / Size, rect.z / Size, 0, 0));
        }

        /// <summary>The ground the camera sees (Unity xz), from the frustum's corner rays on the ground under the view's centre.</summary>
        static bool ViewRect(Camera cam, Func<float, float, float> groundY, out float2 min, out float2 max)
        {
            min = new float2(float.MaxValue); max = new float2(float.MinValue);
            var centre = cam.ViewportPointToRay(new Vector3(.5f, .5f, 0));
            if (centre.direction.y > -.02f) return false;
            float h = 0f;
            for (int it = 0; it < 2; it++)
            {
                float d = (h - centre.origin.y) / centre.direction.y;
                var p = centre.origin + centre.direction * d;
                h = groundY != null ? groundY(p.x, p.z) : 0f;
            }
            float dc = (h - centre.origin.y) / centre.direction.y;
            var pc = centre.origin + centre.direction * dc;
            float limit = MaxSide * .5f;
            for (int k = 0; k < 4; k++)
            {
                var ray = cam.ViewportPointToRay(new Vector3(k & 1, k >> 1, 0));
                Vector3 p;
                if (ray.direction.y < -.02f) p = ray.origin + ray.direction * ((h - ray.origin.y) / ray.direction.y);
                else p = pc + Vector3.ProjectOnPlane(ray.direction, Vector3.up).normalized * limit;   // above the horizon: as far as the field reaches
                var q = new float2(p.x, p.z);
                var off = q - new float2(pc.x, pc.z);
                if (math.length(off) > limit) q = new float2(pc.x, pc.z) + math.normalize(off) * limit;
                min = math.min(min, q); max = math.max(max, q);
            }
            return true;
        }

        public void Dispose()
        {
            cmd.Release();
            if (mask != null) { mask.Release(); UnityEngine.Object.Destroy(mask); }
            if (mask2 != null) { mask2.Release(); UnityEngine.Object.Destroy(mask2); }
            UnityEngine.Object.Destroy(Ground);
            UnityEngine.Object.Destroy(splat);
            UnityEngine.Object.Destroy(quad);
            UnityEngine.Object.Destroy(grid);
            UnityEngine.Object.Destroy(heights);
            foreach (var b in blocks) b.Clear();
            sources.Clear(); seen.Clear();
        }
    }
}
