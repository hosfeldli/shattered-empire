using System;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// fb/tidemass (2026-12-29; the user: "For the flying tide unit I'm thinking more of a swarm of birds"): the Swarm strain
    /// drawn as a murmuration of <see cref="BirdsPer"/> small dark birds per swarm, flown on the GPU (MireFlock.compute:
    /// boids round the swarm's server position, dives onto its target while it attacks, holes torn where it is hit, birds
    /// dropping out as its health falls) and drawn straight from the bird buffer (MireBird.shader, 15 vertices a bird, wing
    /// beat in the vertex shader, shadows on). The server is unchanged: one entity per swarm, its health and position
    /// (mireStrains.js); the birds are cosmetic, per client. No per-bird CPU work and no readback.
    /// </summary>
    public sealed class MireFlock : IDisposable
    {
        public const int Slots = 32, BirdsPer = 120;
        public const float Span = .055f;   // wingspan, world units (~1.4 m: a big raven, a size up to read from the RTS camera)
        const int BirdStride = 48, SwarmStride = 48;

        readonly ComputeShader cs;
        readonly Material mat;
        readonly int kernel;
        GraphicsBuffer birds, swarms, gens;
        readonly Vector4[] swarmData = new Vector4[Slots * 3];
        readonly float[] genData = new float[Slots];
        readonly int[] slotId = new int[Slots];
        readonly float[] slotSeen = new float[Slots], slotMaxHp = new float[Slots], slotHp = new float[Slots];
        readonly bool[] slotFed = new bool[Slots];
        int frame, used;
        float nextGen = 1f;
        public bool Ok { get; private set; }
        /// <summary>Living swarms drawn this frame.</summary>
        public int Swarms => used;

        static readonly int BirdsId = Shader.PropertyToID("_Birds"), SwarmsId = Shader.PropertyToID("_Swarms"), GenId = Shader.PropertyToID("_Gen");
        static readonly int TimeId = Shader.PropertyToID("_FTime"), DtId = Shader.PropertyToID("_Dt"), PerId = Shader.PropertyToID("_Per"), CountId = Shader.PropertyToID("_Count"), FrameId = Shader.PropertyToID("_Frame");
        static readonly int PixId = Shader.PropertyToID("_FlockPix"), SpanId = Shader.PropertyToID("_FlockSpan");

        public MireFlock()
        {
            if (!SystemInfo.supportsComputeShaders) return;
            cs = Resources.Load<ComputeShader>("Shaders/MireFlock");
            var shader = Resources.Load<Shader>("Shaders/MireBird");
            if (cs == null || shader == null || !shader.isSupported) { Debug.LogWarning("Shattered Empires: MireFlock shaders missing; the Swarm draws as one body"); return; }
            kernel = cs.FindKernel("Step");
            mat = new Material(shader) { name = "MireBird" };
            birds = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Slots * BirdsPer, BirdStride);
            birds.SetData(new float[Slots * BirdsPer * BirdStride / 4]);
            swarms = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Slots, SwarmStride);
            gens = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Slots, 4);
            for (int s = 0; s < Slots; s++) slotId[s] = -1;
            Ok = true;
        }

        public void Clear()
        {
            for (int s = 0; s < Slots; s++) { slotId[s] = -1; genData[s] = 0f; slotFed[s] = false; }
            used = 0;
        }

        int SlotOf(int id, float time)
        {
            int free = -1, oldest = -1;
            for (int s = 0; s < Slots; s++)
            {
                if (slotId[s] == id) return s;
                if (slotId[s] < 0 && free < 0) free = s;
                if (slotId[s] >= 0 && time - slotSeen[s] > 6f && (oldest < 0 || slotSeen[s] < slotSeen[oldest])) oldest = s;
            }
            int n = free >= 0 ? free : oldest;
            if (n < 0) return -1;
            slotId[n] = id; genData[n] = nextGen++; slotMaxHp[n] = 0f; slotHp[n] = -1f;
            swarmData[n * 3 + 2] = new Vector4(0, 0, 0, -100f);
            return n;
        }

        /// <summary>
        /// One swarm this frame (Unity world): its anchor at altitude, its velocity (x, z), whether it attacks, the ground
        /// under it, its health (0 once dead: every bird drops) and a seed. A health drop tears a hole round a point of the cloud.
        /// </summary>
        public void Feed(int id, Vector3 anchor, Vector2 vel, bool attacking, float groundY, float hp, float seed, float time)
        {
            if (!Ok) return;
            int s = SlotOf(id, time);
            if (s < 0) return;
            slotSeen[s] = time; slotFed[s] = true;
            if (hp > slotMaxHp[s]) slotMaxHp[s] = hp;
            float share = slotMaxHp[s] > 0 ? Mathf.Clamp01(hp / slotMaxHp[s]) : 1f;
            if (hp <= 0f) share = 0f;
            // the last few birds stay till the very end, so a nearly dead swarm still reads as a swarm
            if (share > 0f) share = Mathf.Max(share, .12f);
            if (slotHp[s] >= 0f && hp < slotHp[s] - .5f)
            {
                float a = (seed * 13.7f + time * 5.3f) % 6.2832f, r = .05f + .1f * ((time * 7.1f + seed) % 1f);
                swarmData[s * 3 + 2] = new Vector4(anchor.x + Mathf.Cos(a) * r, anchor.y + (((time * 3.3f) % 1f) - .5f) * .08f, anchor.z + Mathf.Sin(a) * r, time);
            }
            slotHp[s] = hp;
            swarmData[s * 3] = new Vector4(anchor.x, anchor.y, anchor.z, share);
            swarmData[s * 3 + 1] = new Vector4(vel.x, vel.y, attacking ? 1f : 0f, groundY);
        }

        /// <summary>Steps every bird. Slots not fed this frame keep their last anchor (the fallen lie a moment, then the slot clears).</summary>
        public void Step(Camera cam, float time, float dt)
        {
            if (!Ok) return;
            used = 0;
            for (int s = 0; s < Slots; s++)
            {
                if (slotId[s] < 0) continue;
                if (!slotFed[s]) { var a = swarmData[s * 3]; a.w = 0f; swarmData[s * 3] = a; }   // gone from the snapshot: the birds fall
                if (time - slotSeen[s] > 6f) { slotId[s] = -1; genData[s] = 0f; }
                else if (slotFed[s]) used++;
                slotFed[s] = false;
            }
            swarms.SetData(swarmData);
            gens.SetData(genData);
            cs.SetBuffer(kernel, BirdsId, birds);
            cs.SetBuffer(kernel, SwarmsId, swarms);
            cs.SetBuffer(kernel, GenId, gens);
            cs.SetFloat(TimeId, time);
            cs.SetFloat(DtId, Mathf.Min(dt, .05f));
            cs.SetInt(PerId, BirdsPer);
            cs.SetInt(CountId, Slots * BirdsPer);
            cs.SetInt(FrameId, frame++);
            cs.Dispatch(kernel, (Slots * BirdsPer + 63) / 64, 1, 1);
            float pix = cam == null ? 0f : cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            mat.SetFloat(PixId, pix);
            mat.SetFloat(SpanId, Span);
        }

        public void Draw()
        {
            if (!Ok) return;
            bool any = false;
            for (int s = 0; s < Slots; s++) any |= slotId[s] >= 0;
            if (!any) return;
            mat.SetBuffer(BirdsId, birds);
            var rp = new RenderParams(mat)
            {
                worldBounds = new Bounds(Vector3.zero, Vector3.one * 4000f),
                shadowCastingMode = ShadowCastingMode.On,
                receiveShadows = true,
            };
            Graphics.RenderPrimitives(rp, MeshTopology.Triangles, 15, Slots * BirdsPer);
        }

        public void Dispose()
        {
            birds?.Release(); birds = null;
            swarms?.Release(); swarms = null;
            gens?.Release(); gens = null;
            if (mat != null) UnityEngine.Object.Destroy(mat);
            Ok = false;
        }
    }
}
