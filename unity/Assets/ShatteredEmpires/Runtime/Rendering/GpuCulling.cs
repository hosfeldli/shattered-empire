using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// Client phase 3: GPU-driven culling for <see cref="InstanceBatch"/> (opt in per batch with <see cref="InstanceBatch.GpuCull"/>).
    /// Shared state: the compute shader (Resources/Shaders/SECull.compute), this frame's view (frustum planes, logical eye,
    /// sun direction, set by <see cref="WrapImages.Begin"/>) and the F3 counters. Per-batch buffers live in
    /// <see cref="GpuCullBuffers"/>. The draw shaders read <c>_Instances[SE_InstanceIndex(id)]</c> (SECommon.hlsl), which
    /// goes through the <c>_SE_Visible</c> index list when <c>_SE_VisibleParams.x</c> is 1 (set per draw in the block).
    /// </summary>
    public static class GpuCulling
    {
        /// <summary>Global switch (also off with <c>-perf-legacy gpucull</c>).</summary>
        public static bool Enabled = true;
        /// <summary>Batches with fewer instances stay on the CPU path (one draw, no dispatch): culling them costs more than it saves.</summary>
        public static int MinInstances = 256;
        /// <summary>Keep off-screen shadow casters whose shadow can reach the screen (sphere swept along the sun's travel direction).</summary>
        public static bool ShadowSweep = true;
        /// <summary>The directional light for the shadow sweep; found once (throttled) when not set.</summary>
        public static Light Sun;

        public const int MaxSlots = 4, MaxLods = 3, MaxLists = 6;

        static readonly int InstancesId = Shader.PropertyToID("_Instances");
        static readonly int VisibleId = Shader.PropertyToID("_Visible");
        static readonly int ArgsId = Shader.PropertyToID("_Args");
        static readonly int PlanesId = Shader.PropertyToID("_Planes");
        static readonly int EyeId = Shader.PropertyToID("_Eye");
        static readonly int SweepId = Shader.PropertyToID("_Sweep");
        static readonly int ShapeId = Shader.PropertyToID("_Shape");
        static readonly int RangesId = Shader.PropertyToID("_Ranges");
        static readonly int LodDistSqId = Shader.PropertyToID("_LodDistSq");
        static readonly int LodArgsId = Shader.PropertyToID("_LodArgs");
        static readonly int CountId = Shader.PropertyToID("_Count");
        static readonly int CapId = Shader.PropertyToID("_Cap");
        static readonly int ListsId = Shader.PropertyToID("_Lists");
        static readonly int MarginId = Shader.PropertyToID("_Margin");
        static readonly int LodFadeId = Shader.PropertyToID("_LodFade");   // fb/treelook: the dithered LOD crossfade band
        internal static readonly int DrawVisibleId = Shader.PropertyToID("_SE_Visible");
        internal static readonly int DrawVisibleParamsId = Shader.PropertyToID("_SE_VisibleParams");

        static ComputeShader cs;
        static int clearKernel = -1, cullKernel = -1;
        static bool tried, ok;
        static GraphicsBuffer dummyVisible;

        // this frame's view
        static readonly Vector4[] planes = new Vector4[6];
        static Vector3 eye;
        static Vector3 sunForward = Quaternion.Euler(47f, -32f, 0f) * Vector3.forward;
        static int viewFrame = -1, sunSearchFrame;
        // per-dispatch scratch (filled by the caller right before Dispatch; values are captured at the dispatch call)
        internal static readonly Vector4[] LodArgs = new Vector4[MaxLists];

        /// <summary>Compute culling can run on this device and is switched on.</summary>
        public static bool Available
        {
            get
            {
                if (!tried) Init();
                return ok && Enabled && !PerfFlags.LegacyGpuCull;
            }
        }

        /// <summary>Available and the view was set this frame (draws issued without a view this frame use the CPU path).</summary>
        internal static bool Ready => Available && viewFrame == Time.frameCount;

        static void Init()
        {
            tried = true;
            if (!SystemInfo.supportsComputeShaders || GraphicsBuffer.IndirectDrawIndexedArgs.size != 20) return;
            cs = Resources.Load<ComputeShader>("Shaders/SECull");
            if (cs == null) { Debug.LogWarning("Shattered Empires: Shaders/SECull.compute missing; GPU culling off"); return; }
            if (!cs.HasKernel("Clear") || !cs.HasKernel("Cull")) return;
            clearKernel = cs.FindKernel("Clear");
            cullKernel = cs.FindKernel("Cull");
            if (!cs.IsSupported(clearKernel) || !cs.IsSupported(cullKernel)) return;
            BindDefaults();
            ok = true;
        }

        /// <summary>
        /// Every draw that does not go through a visible list still sees a bound <c>_SE_Visible</c> and the switch at 0
        /// (InstancedLit declares them; an unbound buffer can make the draw be skipped on some APIs). Called from
        /// RenderResources.Load, whether or not compute culling is available.
        /// </summary>
        public static void BindDefaults()
        {
            if (dummyVisible == null || !dummyVisible.IsValid())
            {
                dummyVisible = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 1, 4);
                dummyVisible.SetData(new uint[] { 0u });
            }
            Shader.SetGlobalBuffer(DrawVisibleId, dummyVisible);
            Shader.SetGlobalVector(DrawVisibleParamsId, Vector4.zero);
        }

        /// <summary>This frame's main view (called by <see cref="WrapImages.Begin"/>).</summary>
        internal static void SetView(Plane[] frustum, Vector3 logicalEye)
        {
            for (int i = 0; i < 6; i++)
            {
                var n = frustum[i].normal;
                planes[i] = new Vector4(n.x, n.y, n.z, frustum[i].distance);
            }
            eye = logicalEye;
            int frame = Time.frameCount;
            viewFrame = frame;
            if (Sun == null && frame >= sunSearchFrame)
            {
                sunSearchFrame = frame + 120;
                var s = RenderSettings.sun;
                if (s == null)
                {
                    var l = UnityEngine.Object.FindFirstObjectByType<Light>();
                    if (l != null && l.type == LightType.Directional) s = l;
                }
                Sun = s;
            }
            if (Sun != null) sunForward = Sun.transform.forward;
        }

        /// <summary>Clear the args of <paramref name="lists"/> lists (from <see cref="LodArgs"/>) and cull <paramref name="count"/> instances into them.</summary>
        internal static void Dispatch(GraphicsBuffer instances, int count, GraphicsBuffer visible, GraphicsBuffer args, int cap, int lists,
            Vector4 shape, Vector4 ranges, Vector4 lodDistSq, float imageOffset, float casterHeight, float margin, float lodFade = 0f)
        {
            cs.SetBuffer(clearKernel, ArgsId, args);
            cs.SetVectorArray(LodArgsId, LodArgs);
            cs.SetInt(ListsId, lists);
            cs.Dispatch(clearKernel, 1, 1, 1);

            float down = Mathf.Max(-sunForward.y, .25f);
            cs.SetBuffer(cullKernel, InstancesId, instances);
            cs.SetBuffer(cullKernel, VisibleId, visible);
            cs.SetBuffer(cullKernel, ArgsId, args);
            cs.SetVectorArray(PlanesId, planes);
            cs.SetVector(EyeId, new Vector4(eye.x, eye.y, eye.z, imageOffset));
            cs.SetVector(SweepId, new Vector4(sunForward.x / down, sunForward.y / down, sunForward.z / down, casterHeight));
            cs.SetVector(ShapeId, shape);
            cs.SetVector(RangesId, ranges);
            cs.SetVector(LodDistSqId, lodDistSq);
            cs.SetInt(CountId, count);
            cs.SetInt(CapId, cap);
            cs.SetFloat(MarginId, margin);
            cs.SetVector(LodFadeId, new Vector4(lodFade, 0f, 0f, 0f));
            cs.Dispatch(cullKernel, (count + 63) / 64, 1, 1);
            Tally(count);
        }

        // ---- F3 counters -------------------------------------------------------------------------------------------
        static int statFrame = -1, curBatches, curInstances, prevBatches, prevInstances;

        static void Roll()
        {
            int f = Time.frameCount;
            if (f == statFrame) return;
            if (f == statFrame + 1) { prevBatches = curBatches; prevInstances = curInstances; }
            else { prevBatches = 0; prevInstances = 0; }
            curBatches = 0; curInstances = 0;
            statFrame = f;
        }

        static void Tally(int instances)
        {
            Roll();
            curBatches++;
            curInstances += instances;
        }

        /// <summary>Batch images culled on the GPU in the last complete frame (one dispatch each).</summary>
        public static int LastFrameBatches { get { Roll(); return prevBatches; } }
        /// <summary>Instances submitted to the GPU cull in the last complete frame (before culling; no readback).</summary>
        public static int LastFrameInstances { get { Roll(); return prevInstances; } }
    }

    /// <summary>One <see cref="InstanceBatch"/>'s GPU culling buffers: per draw slot (up to <see cref="GpuCulling.MaxSlots"/> images a frame) a visible-index list and an args buffer, and one property block per (slot, list).</summary>
    internal sealed class GpuCullBuffers
    {
        /// <summary>Instances per list (the visible buffer of a slot holds lists x Cap indices).</summary>
        public int Cap;
        public readonly GraphicsBuffer[] Visible = new GraphicsBuffer[GpuCulling.MaxSlots];
        public readonly GraphicsBuffer[] Args = new GraphicsBuffer[GpuCulling.MaxSlots];
        readonly MaterialPropertyBlock[] blocks = new MaterialPropertyBlock[GpuCulling.MaxSlots * GpuCulling.MaxLists];
        public readonly Mesh[] Meshes = new Mesh[GpuCulling.MaxLods];
        public int Frame = -1, Used;

        public MaterialPropertyBlock Block(int slot, int list)
        {
            ref var b = ref blocks[slot * GpuCulling.MaxLists + list];
            b ??= new MaterialPropertyBlock();
            return b;
        }

        public void ReleaseVisible()
        {
            for (int i = 0; i < Visible.Length; i++) { Visible[i]?.Release(); Visible[i] = null; }
        }

        public void Release()
        {
            ReleaseVisible();
            for (int i = 0; i < Args.Length; i++) { Args[i]?.Release(); Args[i] = null; }
            foreach (var b in blocks) b?.Clear();
            Array.Clear(Meshes, 0, Meshes.Length);
        }
    }
}
