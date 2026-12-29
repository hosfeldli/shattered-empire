using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Rendering
{
    /// <summary>One instance for SE/InstancedLit: a 3x4 object-to-world transform and a colour.</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct InstanceData
    {
        public float4 Row0, Row1, Row2;
        public float4 Color;   // rgb albedo, a emission

        public const int Stride = 64;

        /// <summary>Translation, yaw about Y (radians), non-uniform scale.</summary>
        public static InstanceData TRS(float3 p, float yaw, float3 s, float4 color)
        {
            math.sincos(yaw, out float sn, out float cs);
            // R_y(yaw) * S: columns x' = (cos,0,-sin)*sx, y' = (0,1,0)*sy, z' = (sin,0,cos)*sz
            return new InstanceData
            {
                Row0 = new float4(cs * s.x, 0, sn * s.z, p.x),
                Row1 = new float4(0, s.y, 0, p.y),
                Row2 = new float4(-sn * s.x, 0, cs * s.z, p.z),
                Color = color,
            };
        }

        /// <summary>General transform from a rotation quaternion.</summary>
        public static InstanceData TRS(float3 p, quaternion q, float3 s, float4 color)
        {
            var m = new float3x3(q);
            return new InstanceData
            {
                Row0 = new float4(m.c0.x * s.x, m.c1.x * s.y, m.c2.x * s.z, p.x),
                Row1 = new float4(m.c0.y * s.x, m.c1.y * s.y, m.c2.y * s.z, p.y),
                Row2 = new float4(m.c0.z * s.x, m.c1.z * s.y, m.c2.z * s.z, p.z),
                Color = color,
            };
        }
    }

    /// <summary>
    /// Shadow level of detail shared by a renderer's batches (scale phase 2): while <see cref="Enabled"/>, an instance
    /// further than <c>sqrt(RadiusSq)</c> from <see cref="Eye"/> (Unity space) goes to its batch's far half, which is drawn
    /// without casting shadows. Far units are a few pixels tall and their shadows were drawn in every cascade.
    /// </summary>
    public sealed class ShadowCut
    {
        public float3 Eye;
        public float RadiusSq = float.PositiveInfinity;
        public bool Enabled;
    }

    /// <summary>
    /// fb/midfps: a list of (batch, instance) pairs noted by <see cref="InstanceBatch.Add"/> while it is the
    /// <see cref="InstanceBatch.Recorder"/>; <see cref="Replay"/> adds them again, moved by an offset.
    /// </summary>
    public sealed class InstanceRecorder
    {
        public InstanceBatch[] Batches = new InstanceBatch[32];
        public InstanceData[] Data = new InstanceData[32];
        public int Count;

        public void Clear() => Count = 0;

        public void Note(InstanceBatch b, in InstanceData d)
        {
            if (Count == Data.Length) { Array.Resize(ref Data, Count * 2); Array.Resize(ref Batches, Count * 2); }
            Batches[Count] = b; Data[Count] = d; Count++;
        }

        /// <summary>Add every noted instance to its batch again, translated by <paramref name="offset"/> (Unity space).</summary>
        public void Replay(float3 offset)
        {
            for (int i = 0; i < Count; i++)
            {
                var d = Data[i];
                d.Row0.w += offset.x; d.Row1.w += offset.y; d.Row2.w += offset.z;
                Batches[i].Add(d);
            }
        }
    }

    /// <summary>
    /// A procedurally instanced draw: one mesh, one material, a GPU buffer of instances uploaded only
    /// when the contents change, drawn with Graphics.RenderMeshPrimitives. Static batches keep base-image
    /// positions and are drawn at each world-wrap image that the camera can see.
    /// </summary>
    public sealed class InstanceBatch : IDisposable
    {
        static readonly int InstancesId = Shader.PropertyToID("_Instances");
        static readonly int ImageOffsetId = Shader.PropertyToID("_SE_ImageOffset");

        public readonly Mesh Mesh;
        public readonly Material Material;
        /// <summary>
        /// The instance array, allocated on first use (memory pass 8): a composed city cell keeps one batch per part, two
        /// cells per chunk (shown + back buffer), and most parts of most cells stay empty, so allocating up front held
        /// ~100 KB of native memory per empty cell. Callers that write through the pointer get it allocated here.
        /// </summary>
        public ref NativeArray<InstanceData> Data
        {
            get
            {
                if (!data.IsCreated) data = new NativeArray<InstanceData>(initialCapacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                return ref data;
            }
        }
        NativeArray<InstanceData> data;
        readonly int initialCapacity;
        public int Count;
        public Bounds Bounds;
        /// <summary>
        /// Culling margin (world units) added around <see cref="Bounds"/>: composed bounds are built from module
        /// footprints, and authored models, wind sway and roof overhangs can reach a little past them, which made
        /// buildings and trees pop out at the screen edges.
        /// </summary>
        public static float CullMargin = .6f;
        Bounds CullBounds { get { var b = AutoBounds ? TrackedBounds() : Bounds; b.Expand(CullMargin * 2f + b.size.y * .1f); return b; } }

        /// <summary>
        /// Scale phase 2: bounds follow the instances added since the last <see cref="Clear"/> (their translations, padded
        /// by the mesh radius times the largest instance scale) instead of the fixed <see cref="Bounds"/>. Batches rebuilt
        /// every frame (units) used 1e5 bounds, so the camera and every shadow cascade drew them wherever they were.
        /// Only valid for batches filled through <see cref="Add"/> (not by writing <see cref="Data"/> directly).
        /// </summary>
        public bool AutoBounds;
        float3 trackMin = new float3(float.MaxValue), trackMax = new float3(float.MinValue);
        float trackScaleSq;
        float meshRadius = -1f;
        /// <summary>Optional shadow LOD (shared, see <see cref="SE.Runtime.Rendering.ShadowCut"/>); null: every instance casts as <see cref="Shadows"/> says.</summary>
        public ShadowCut ShadowCut;
        // the instances beyond the shadow cut, drawn by a second batch with shadows off (created on first use)
        InstanceBatch far;
        /// <summary>Instances in this batch including the far (no-shadow) half.</summary>
        public int TotalCount => Count + (far != null ? far.Count : 0);

        /// <summary>
        /// Client phase 3: GPU-driven drawing (<see cref="GpuCulling"/>). With at least <see cref="GpuCulling.MinInstances"/>
        /// instances, each drawn image runs a compute pass that frustum-tests every instance (sphere swept along the sun so
        /// off-screen casters still shadow the screen), applies <see cref="MaxDistance"/>, picks a distance LOD from
        /// <see cref="Lods"/> and sends instances past <see cref="NoShadowDistance"/> to lists drawn without shadows; the
        /// lists are drawn with Graphics.RenderMeshIndirect. Worth it for big static batches (cities, field defences,
        /// vegetation), where a batch's bounds are mostly off screen or far away. Off: <c>-perf-legacy gpucull</c>.
        /// </summary>
        public bool GpuCull;
        /// <summary>GPU path: lower-detail meshes for LOD 1 and 2 (same material and instance layout; null entries ignored).</summary>
        public Mesh[] Lods;
        /// <summary>GPU path: distance from the logical eye where LOD 1 and LOD 2 start.</summary>
        public float[] LodDistances;
        /// <summary>GPU path: instances further than this from the logical eye are not drawn (0: no limit).</summary>
        public float MaxDistance;
        /// <summary>GPU path: instances further than this cast no shadow (0: all cast as <see cref="Shadows"/> says).</summary>
        public float NoShadowDistance;
        /// <summary>GPU path: how far a caster's shadow is swept for the frustum test (0: twice the instance radius).</summary>
        public float CasterHeight;
        /// <summary>fb/treelook: GPU path, half-width of the dithered crossfade band around each LOD distance, as a fraction of it
        /// (0: hard switches). Instances in a band go into both LOD lists; only SE/Foliage reads the fade (SECull.compute Append).</summary>
        public float LodFade;
        /// <summary>fb/treelook: one extra vector set on every draw of this batch (property id; -1: none): a tree species'
        /// impostor parameters (SE/Foliage _SE_ImpParams).</summary>
        public int ExtraId = -1;
        public Vector4 Extra;
        GpuCullBuffers gpu;
        int gpuShader = -1;
        /// <summary>
        /// True when <see cref="Draw"/> without a mesh override takes the GPU path this frame (it picks <see cref="Lods"/> per
        /// instance); callers that otherwise swap a whole batch's mesh by distance pass no override then (B3, CityRenderer.Regions.cs).
        /// </summary>
        public bool GpuPath => GpuCull && Count >= GpuMin && GpuCulling.Ready && GpuShader;
        /// <summary>fb/lateperf2: the fewest instances that take the GPU path for this batch (-1: <see cref="GpuCulling.MinInstances"/>). Batches
        /// with <see cref="Lods"/> of a heavy mesh set it low: on the CPU path every instance is drawn at LOD 0, in every pass.</summary>
        public int GpuMinCount = -1;
        int GpuMin => GpuMinCount >= 0 ? Math.Max(1, GpuMinCount) : MapWide && !PerfFlags.LegacyShadows2 ? MapWideGpuMin : GpuCulling.MinInstances;
        /// <summary>fb/lateperf2: a compute-culled batch with map-wide fixed bounds (warzone wreckage, trench details, rubble). On the
        /// CPU path Unity can cull it only by those bounds, so every instance on the map went into the view and all four shadow
        /// cascades; the GPU path drops what no camera or cascade sees from a few instances up.</summary>
        bool MapWide => !AutoBounds && Bounds.extents.x > 1e4f;
        const int MapWideGpuMin = 16;
        /// <summary>Only SE/InstancedLit (and materials copied from it) reads instances through the visible list.</summary>
        bool GpuShader
        {
            get
            {
                if (gpuShader < 0)
                    gpuShader = RenderResources.ReadsVisibleList(Material) ? 1 : 0;   // foliage lane: SE/Foliage reads it too
                return gpuShader == 1;
            }
        }

        Bounds TrackedBounds()
        {
            if (Count == 0 || trackMin.x > trackMax.x) return Bounds;
            if (meshRadius < 0f) meshRadius = MeshRadius(Mesh);
            float pad = meshRadius * math.sqrt(trackScaleSq);
            float3 c = (trackMin + trackMax) * .5f, s = trackMax - trackMin + 2f * pad;
            return new Bounds(new Vector3(c.x, c.y, c.z), new Vector3(s.x, s.y, s.z));
        }

        static float MeshRadius(Mesh mesh)
        {
            if (mesh == null) return 1f;
            var b = mesh.bounds;
            return b.center.magnitude + b.extents.magnitude;
        }
        public ShadowCastingMode Shadows = ShadowCastingMode.On;
        /// <summary>fb/lateperf2 (-perf-probe, diagnostics only): while set, every batch drawn casts no shadow (one category at a time).</summary>
        public static bool ProbeNoShadows;
        public bool ReceiveShadows = true;
        /// <summary>
        /// GPU buffers rotated per upload. Batches rewritten every frame (units, markers) use 3, so a
        /// frame never writes a buffer the GPU may still be reading (which would stall the CPU until the
        /// GPU caught up); batches that change rarely (cities, trees) use 1.
        /// </summary>
        public int Buffering = 1;
        GraphicsBuffer[] buffers;
        int currentBuffer;
        GraphicsBuffer buffer;
        /// <summary>fb/craters: the GPU instance buffer after <see cref="Upload"/> (null before the first upload of a non-empty batch).</summary>
        public GraphicsBuffer CurrentBuffer => buffer;
        // created with the first upload (memory pass 8: three native blocks per batch, ~130 per empty city cell)
        MaterialPropertyBlock[] blocks;
        bool dirty;

        public InstanceBatch(Mesh mesh, Material material, int capacity)
        {
            Mesh = mesh;
            Material = material;
            initialCapacity = Math.Max(16, capacity);
        }

        /// <summary>Client phase 3: bumped whenever the contents may have changed (Clear, Add, MarkDirty, Append); merged
        /// region batches (CityRenderer.Regions.cs) compare it to know when to re-gather.</summary>
        public int Version;
        /// <summary>Optional shared change counter, bumped with <see cref="Version"/> (CityRenderer: one for all cell batches, so
        /// unchanged regions skip re-hashing their members).</summary>
        public System.Runtime.CompilerServices.StrongBox<int> Sink;
        void Bump() { Version++; if (Sink != null) Sink.Value++; }

        /// <summary>Append another batch's instances (same mesh and instance layout; its far half is not included).</summary>
        public void Append(InstanceBatch src)
        {
            if (src == null || src.Count == 0 || !src.data.IsCreated) return;
            if (!data.IsCreated) data = new NativeArray<InstanceData>(Math.Max(initialCapacity, src.Count), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            if (Count + src.Count > data.Length) Grow(Math.Max(data.Length * 2, Count + src.Count));
            NativeArray<InstanceData>.Copy(src.data, 0, data, Count, src.Count);
            Count += src.Count;
            dirty = true; Bump();
        }

        public void Clear()
        {
            Count = 0; dirty = true; Bump();
            trackMin = new float3(float.MaxValue); trackMax = new float3(float.MinValue); trackScaleSq = 0f;
            if (far != null) { far.AutoBounds = AutoBounds; far.Bounds = Bounds; far.Clear(); }
        }

        /// <summary>
        /// fb/midfps: while set (main thread only), every <see cref="Add"/> is also noted here with its batch, so a caller can
        /// replay what one build step added on later frames (UnitRenderer.Slicing.cs: distant rigged squads).
        /// </summary>
        public static InstanceRecorder Recorder;

        public void Add(in InstanceData d)
        {
            Recorder?.Note(this, d);
            var cut = ShadowCut;
            if (cut != null && cut.Enabled && Shadows != ShadowCastingMode.Off)
            {
                float dx = d.Row0.w - cut.Eye.x, dy = d.Row1.w - cut.Eye.y, dz = d.Row2.w - cut.Eye.z;
                if (dx * dx + dy * dy + dz * dz > cut.RadiusSq)
                {
                    FarHalf().AddLocal(d);
                    return;
                }
            }
            AddLocal(d);
        }

        /// <summary>
        /// The batch's no-shadow far half (the shadow cut's instances beyond its radius), created on first use. Bulk emitters
        /// (UnitRenderer.Emit.cs) split by the cut themselves and append each half directly.
        /// </summary>
        public InstanceBatch FarHalf()
        {
            far ??= new InstanceBatch(Mesh, Material, initialCapacity)
            {
                Buffering = Buffering, Shadows = ShadowCastingMode.Off, ReceiveShadows = ReceiveShadows, AutoBounds = AutoBounds, Bounds = Bounds,
                GpuCull = GpuCull, Lods = Lods, LodDistances = LodDistances, MaxDistance = MaxDistance, GpuMinCount = GpuMinCount,   // client phase 3: the far half keeps the GPU LODs
                LodFade = LodFade, ExtraId = ExtraId, Extra = Extra,   // fb/treelook
            };
            return far;
        }

        /// <summary>
        /// Client phase 3 (B1): append <paramref name="count"/> ready-made instances from <paramref name="src"/> (one memcpy;
        /// no shadow cut: the caller sends the far half to <see cref="FarHalf"/>). <paramref name="min"/> / <paramref name="max"/>
        /// bound their translations and <paramref name="scaleSq"/> is their largest squared Frobenius norm (the same tracking
        /// <see cref="Add"/> does per instance), merged into the <see cref="AutoBounds"/> state.
        /// </summary>
        public void AppendRange(NativeArray<InstanceData> src, int start, int count, float3 min, float3 max, float scaleSq)
        {
            if (count <= 0 || !src.IsCreated) return;
            if (!data.IsCreated) data = new NativeArray<InstanceData>(Math.Max(initialCapacity, count), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            if (Count + count > data.Length) Grow(Math.Max(data.Length * 2, Count + count));
            NativeArray<InstanceData>.Copy(src, start, data, Count, count);
            Count += count;
            dirty = true; Bump();
            if (AutoBounds)
            {
                trackMin = math.min(trackMin, min); trackMax = math.max(trackMax, max);
                if (scaleSq > trackScaleSq) trackScaleSq = scaleSq;
            }
        }

        void AddLocal(in InstanceData d)
        {
            if (!data.IsCreated) data = new NativeArray<InstanceData>(initialCapacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            if (Count >= data.Length) Grow(data.Length * 2);
            data[Count++] = d;
            Bump();
            dirty = true;
            if (AutoBounds)
            {
                var p = new float3(d.Row0.w, d.Row1.w, d.Row2.w);
                trackMin = math.min(trackMin, p); trackMax = math.max(trackMax, p);
                // squared Frobenius norm of the 3x3 part: never less than the largest axis scale squared
                float s = math.lengthsq(d.Row0.xyz) + math.lengthsq(d.Row1.xyz) + math.lengthsq(d.Row2.xyz);
                if (s > trackScaleSq) trackScaleSq = s;
            }
        }

        public void Grow(int capacity)
        {
            if (!data.IsCreated) { data = new NativeArray<InstanceData>(Math.Max(capacity, initialCapacity), Allocator.Persistent, NativeArrayOptions.UninitializedMemory); return; }
            if (capacity <= data.Length) return;
            var next = new NativeArray<InstanceData>(capacity, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            NativeArray<InstanceData>.Copy(data, next, Count);
            data.Dispose();
            data = next;
        }

        public void MarkDirty() { dirty = true; Bump(); }

        public void Upload()
        {
            far?.Upload();
            if (!dirty) return;
            dirty = false;
            if (Count == 0) return;
            if (buffers == null || buffers.Length != Math.Max(1, Buffering))
            {
                if (buffers != null) foreach (var old in buffers) old?.Release();
                buffers = new GraphicsBuffer[Math.Max(1, Buffering)];
            }
            currentBuffer = (currentBuffer + 1) % buffers.Length;
            ref var target = ref buffers[currentBuffer];
            if (target == null || target.count < Count)
            {
                target?.Release();
                target = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Math.Max(Count, data.Length), InstanceData.Stride);
            }
            target.SetData(data, 0, 0, Count);
            buffer = target;
            blocks ??= new[] { new MaterialPropertyBlock(), new MaterialPropertyBlock(), new MaterialPropertyBlock() };
            foreach (var b in blocks) b.SetBuffer(InstancesId, buffer);
        }

        /// <summary>Draw once at the given wrap-image offset (instances already in the right image).</summary>
        public void Draw(float imageOffset = 0f, int block = 0, int layer = 0, Mesh meshOverride = null)
        {
            if (far != null && far.Count > 0) far.Draw(imageOffset, block, layer, meshOverride);
            if (Count == 0) return;
            Upload();
            if (buffer == null) return;
            // a batch whose model failed to load (a renamed or missing mesh) draws nothing instead of throwing every frame
            if ((meshOverride != null ? meshOverride : Mesh) == null) return;
            if (GpuCull && meshOverride == null && Count >= GpuMin && GpuCulling.Ready && GpuShader && DrawGpu(imageOffset, layer)) return;
            var mpb = blocks[block];
            mpb.SetVector(ImageOffsetId, new Vector4(imageOffset, 0, 0, 0));
            if (ExtraId >= 0) mpb.SetVector(ExtraId, Extra);   // fb/treelook
            var b = CullBounds;
            b.center += new Vector3(imageOffset, 0, 0);
            var rp = new RenderParams(Material)
            {
                worldBounds = b,
                matProps = mpb,
                shadowCastingMode = ProbeNoShadows ? ShadowCastingMode.Off : Shadows,
                receiveShadows = ReceiveShadows,
                layer = layer,
            };
            Graphics.RenderMeshPrimitives(rp, meshOverride != null ? meshOverride : Mesh, 0, Count);
        }

        /// <summary>
        /// The GPU path of <see cref="Draw"/> for one image: cull into this frame's next slot and draw its lists indirectly.
        /// False when every slot is taken this frame (the caller draws on the CPU path instead).
        /// </summary>
        bool DrawGpu(float imageOffset, int layer)
        {
            var g = gpu ??= new GpuCullBuffers();
            int frame = Time.frameCount;
            if (g.Frame != frame) { g.Frame = frame; g.Used = 0; }
            if (g.Used >= GpuCulling.MaxSlots) return false;
            // LOD meshes: LOD 0 is the batch's own mesh
            int lods = 0;
            g.Meshes[lods++] = Mesh;
            if (Lods != null)
                for (int k = 0; k < Lods.Length && lods < GpuCulling.MaxLods; k++)
                    if (Lods[k] != null) g.Meshes[lods++] = Lods[k];
            bool split = NoShadowDistance > 0f && Shadows != ShadowCastingMode.Off;
            int lists = lods * (split ? 2 : 1);
            if (g.Cap < Count)
            {
                // grow only before this frame's first draw: earlier slots' lists are still queued for rendering
                if (g.Used > 0) return false;
                g.ReleaseVisible();
                g.Cap = Mathf.NextPowerOfTwo(Count);
            }
            int slot = g.Used++;
            ref var vis = ref g.Visible[slot];
            vis ??= new GraphicsBuffer(GraphicsBuffer.Target.Structured, GpuCulling.MaxLists * g.Cap, 4);
            ref var args = ref g.Args[slot];
            // 5 uints per list (IndirectDrawIndexedArgs), written by the compute pass through a typed uint view (SECull.compute: IndirectArguments | Raw failed to create its views)
            args ??= new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, GpuCulling.MaxLists * 5, 4);
            for (int k = 0; k < lists; k++)
            {
                var m = g.Meshes[k % lods];
                GpuCulling.LodArgs[k] = new Vector4(m.GetIndexCount(0), m.GetIndexStart(0), m.GetBaseVertex(0), 0f);
            }
            var mb = Mesh.bounds;
            var shape = new Vector4(mb.center.x, mb.center.y, mb.center.z, mb.extents.magnitude);
            const float Far = 1e30f;
            var ranges = new Vector4(MaxDistance > 0f ? MaxDistance * MaxDistance : Far, split ? NoShadowDistance * NoShadowDistance : Far,
                lods, Shadows != ShadowCastingMode.Off && GpuCulling.ShadowSweep ? 1f : 0f);
            float l0 = LodDistances != null && LodDistances.Length > 0 ? LodDistances[0] : Far;
            float l1 = LodDistances != null && LodDistances.Length > 1 ? LodDistances[1] : Far;
            var lodDistSq = new Vector4(l0 < Far ? l0 * l0 : Far, l1 < Far ? l1 * l1 : Far, 0f, 0f);
            GpuCulling.Dispatch(buffer, Count, vis, args, g.Cap, lists, shape, ranges, lodDistSq, imageOffset, CasterHeight, CullMargin, LodFade);
            var b = CullBounds;
            b.center += new Vector3(imageOffset, 0, 0);
            for (int k = 0; k < lists; k++)
            {
                var mpb = g.Block(slot, k);
                mpb.SetBuffer(InstancesId, buffer);
                mpb.SetBuffer(GpuCulling.DrawVisibleId, vis);
                mpb.SetVector(GpuCulling.DrawVisibleParamsId, new Vector4(1f, k * g.Cap, 0f, 0f));
                mpb.SetVector(ImageOffsetId, new Vector4(imageOffset, 0, 0, 0));
                if (ExtraId >= 0) mpb.SetVector(ExtraId, Extra);   // fb/treelook
                var rp = new RenderParams(Material)
                {
                    worldBounds = b,
                    matProps = mpb,
                    shadowCastingMode = k >= lods || ProbeNoShadows ? ShadowCastingMode.Off : Shadows,
                    receiveShadows = ReceiveShadows,
                    layer = layer,
                };
                Graphics.RenderMeshIndirect(rp, g.Meshes[k % lods], args, 1, k);
            }
            return true;
        }

        /// <summary>Draw at every world-wrap image of this batch that intersects the frustum.</summary>
        public void DrawImages(WrapImages images) => DrawImages(images, null);

        /// <summary>Draw at every visible world-wrap image with another mesh for the same instances (a level of detail).</summary>
        public void DrawImages(WrapImages images, Mesh meshOverride)
        {
            if (far != null && far.Count > 0) far.DrawImages(images, meshOverride);
            if (Count == 0) return;
            int n = images.For(CullBounds, out float a, out float b, out float c);
            if (n > 0) Draw(a, 0, 0, meshOverride);
            if (n > 1) Draw(b, 1, 0, meshOverride);
            if (n > 2) Draw(c, 2, 0, meshOverride);
        }

        public void Dispose()
        {
            far?.Dispose();
            far = null;
            gpu?.Release();
            gpu = null;
            if (buffers != null) foreach (var b in buffers) b?.Release();
            buffers = null;
            buffer = null;
            // the blocks themselves are freed by their finaliser (GC rarely runs here); drop what they hold now so a
            // disposed batch does not pin its released buffer binding and properties until then (memory pass 8)
            if (blocks != null) foreach (var b in blocks) b.Clear();
            if (data.IsCreated) data.Dispose();
            data = default;
        }
    }

    /// <summary>
    /// The one place that decides which east-west images of something the camera sees. Everything
    /// placed in base-image coordinates goes through this, so wrapping is never fixed per renderer.
    /// </summary>
    public sealed class WrapImages
    {
        public float Period;
        public bool Wrap;
        public float CameraX;
        /// <summary>fb/craters: the camera of this frame's <see cref="Begin"/>.</summary>
        public Camera Camera;
        readonly Plane[] planes = new Plane[6];

        public void Begin(Camera cam, float period, bool wrap)
        {
            Period = period; Wrap = wrap; Camera = cam;
            CameraX = ViewLod.EyeOr(cam).x;   // the logical eye: the telephoto camera itself stands far back
            GeometryUtility.CalculateFrustumPlanes(cam, planes);
            GpuCulling.SetView(planes, ViewLod.EyeOr(cam));   // client phase 3: this frame's view for GPU-culled batches
        }

        public bool Visible(Bounds b) => GeometryUtility.TestPlanesAABB(planes, b);

        /// <summary>fb/farfps: whether a sphere (Unity space) is in view at any of its east-west images: plane tests in managed
        /// code (no engine call), conservative like <see cref="For"/>'s box test. For per-object culling in hot loops.</summary>
        public bool AnyVisible(Unity.Mathematics.float3 c, float r)
        {
            if (!Wrap || Period <= 0) return SphereIn(c.x, c.y, c.z, r);
            float near = Period * Mathf.Round((CameraX - c.x) / Period);
            for (int k = -1; k <= 1; k++) if (SphereIn(c.x + near + k * Period, c.y, c.z, r)) return true;
            return false;
        }

        bool SphereIn(float x, float y, float z, float r)
        {
            for (int i = 0; i < 6; i++)
            {
                var n = planes[i].normal;
                if (n.x * x + n.y * y + n.z * z + planes[i].distance < -r) return false;
            }
            return true;
        }

        /// <summary>Offsets (up to three) at which bounds b is visible.</summary>
        public int For(Bounds b, out float o0, out float o1, out float o2)
        {
            o0 = o1 = o2 = 0;
            if (!Wrap || Period <= 0) { if (Visible(b)) return 1; return 0; }
            float near = Period * Mathf.Round((CameraX - b.center.x) / Period);
            int n = 0;
            for (int k = -1; k <= 1; k++)
            {
                float off = near + k * Period;
                var s = b;
                s.center += new Vector3(off, 0, 0);
                if (!Visible(s)) continue;
                if (n == 0) o0 = off; else if (n == 1) o1 = off; else o2 = off;
                n++;
                if (n == 3) break;
            }
            return n;
        }
    }
}
