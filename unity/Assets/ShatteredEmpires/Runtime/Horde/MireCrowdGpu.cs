using System;
using SE.Core.World;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Horde
{
    /// <summary>What MireBodies and the bootstrap need of either crowd (the GPU one, or the Burst one it replaced).</summary>
    public abstract class MireCrowdBase : IDisposable
    {
        /// <summary>Most agents alive (set from the graphics preset); past it each agent stands for more creatures.</summary>
        public int MaxAgents = 16000;
        public float Repr = 1f;
        public int Count, Spawned, Died, Visible, Assigned;
        /// <summary>Budgets of the three levels (from MireBodies).</summary>
        public int Budget0 = 2000, Budget1 = 20000, BudgetImpostor = 60000;
        public bool Dust = true, Collide = true;
        public abstract void Clear();
        public abstract void NoteHit(int t, float time);
        public abstract void NoteBlast(float x, float z, float radius, float time);
        public abstract void ClearDiscs();
        public abstract void AddDisc(float x, float z, float r, float kind);
        public abstract void Dispose();
    }

    /// <summary>
    /// fb/tidemass (2026-12-29; the user: "it should hit 30FPS with 60,000 creatures and the creatures should pile and horde
    /// up, use the GPU as much as possible, it's under utilized currently"): the Black Tide's crowd simulated and drawn on the
    /// GPU (Resources/Shaders/MireCrowd.compute). The server stays the authority on the mass per hex (MireField, 2.5 Hz);
    /// nothing per creature crosses the network. Per frame the CPU only keeps the per-hex books (Burst, over the field's
    /// active hexes: a few thousand at most): how many agents each hex should hold (its creatures / <see cref="MireCrowdBase.Repr"/>),
    /// and to even them out which hex sends how many to which neighbour (the flow's way first), where new bodies rise and
    /// where surplus ones die. Those orders go up as a few hundred records; the agents carry them out by rank within their
    /// hex, then walk, part, press, heap up and climb on the GPU, and the same kernel writes their instances into the three
    /// levels' buffers, drawn with indirect draws (no readback but a 300-byte asynchronous one for the stats and dust).
    /// The CPU's count of agents per hex is exact (only orders move them), so the books never drift.
    ///
    /// The ground comes from a height window round the focus (512² samples of the one ground function, a Burst job off the
    /// main thread when the focus moves or the terrain changes) and each hex centre's height beyond it; the obstacles from
    /// MireObstacles' texture (walls, buildings, trees). PerfFlags.OffTideGpu: the Burst crowd (MireCrowd) instead.
    /// </summary>
    public sealed class MireCrowdGpu : MireCrowdBase
    {
        public const int Capacity = 98304;
        const int Bins = 1 << 18, Slots = 8, SpawnCap = 4096, HeightN = 512;
        const float HeightCell = .12f;    // world units (3 m): a 61-unit window
        const float DieTime = 1.25f;

        static readonly int HexInfoRId = Shader.PropertyToID("_HexInfoR"), OrdersRId = Shader.PropertyToID("_OrdersR"),
            BinCountRId = Shader.PropertyToID("_BinCountR"), BinItemsRId = Shader.PropertyToID("_BinItemsR");
        static readonly int InId = Shader.PropertyToID("_In"), OutId = Shader.PropertyToID("_Out"), HexInfoId = Shader.PropertyToID("_HexInfo"),
            OrdersId = Shader.PropertyToID("_Orders"), HexRankId = Shader.PropertyToID("_HexRank"), HexUpdId = Shader.PropertyToID("_HexUpd"),
            HexUpdInfoId = Shader.PropertyToID("_HexUpdInfo"), NbId = Shader.PropertyToID("_Nb"), HexHeightId = Shader.PropertyToID("_HexHeight"),
            BinCountId = Shader.PropertyToID("_BinCount"), BinItemsId = Shader.PropertyToID("_BinItems"), FreeId = Shader.PropertyToID("_Free"),
            CtrId = Shader.PropertyToID("_Ctr"), SpawnReqId = Shader.PropertyToID("_SpawnReq"), DiscsId = Shader.PropertyToID("_Discs"),
            BlastsId = Shader.PropertyToID("_Blasts"), Out0Id = Shader.PropertyToID("_Out0"), Out1Id = Shader.PropertyToID("_Out1"),
            Out2Id = Shader.PropertyToID("_Out2"), DustId = Shader.PropertyToID("_Dust"), ArgsId = Shader.PropertyToID("_Args"),
            ObstId = Shader.PropertyToID("_Obst"), HeightTexId = Shader.PropertyToID("_HeightTex"), HordeId = Shader.PropertyToID("_Horde");
        static readonly int WId = Shader.PropertyToID("_W"), HId = Shader.PropertyToID("_H"), WrapId = Shader.PropertyToID("_Wrap"),
            FrameId = Shader.PropertyToID("_Frame"), CapacityId = Shader.PropertyToID("_Capacity"), DiscCountId = Shader.PropertyToID("_DiscCount"),
            BlastCountId = Shader.PropertyToID("_BlastCount"), HexUpdatesId = Shader.PropertyToID("_HexUpdates"), SpawnsId = Shader.PropertyToID("_Spawns"),
            CollideId = Shader.PropertyToID("_Collide"), DustOnId = Shader.PropertyToID("_DustOn"), NId = Shader.PropertyToID("_N"),
            PeriodId = Shader.PropertyToID("_Period"), TimeId = Shader.PropertyToID("_Time"), DtId = Shader.PropertyToID("_Dt"),
            CamXId = Shader.PropertyToID("_CamX"), PixKId = Shader.PropertyToID("_PixK"), OrthoPxId = Shader.PropertyToID("_OrthoPx"),
            MinPxId = Shader.PropertyToID("_MinPx"), PlanesId = Shader.PropertyToID("_Planes"), EyeId = Shader.PropertyToID("_Eye"),
            ObstRectId = Shader.PropertyToID("_ObstRect"), HRectId = Shader.PropertyToID("_HRect"), CapsId = Shader.PropertyToID("_Caps"),
            BaseId = Shader.PropertyToID("_Base");

        public static float MinBodyPixels = 1f;
        public bool Ok => ok;
        /// <summary>Last stats read back (a frame or two old): bodies drawn per level, spawns the GPU had no slot for.</summary>
        public int Drawn0, Drawn1, Drawn2, Misses;

        readonly ComputeShader cs;
        readonly int kInit, kBegin, kApply, kClearBins, kBin, kSteer, kSpawn, kFinalize;
        GraphicsBuffer agentsA, agentsB, hexInfo, orders, hexRank, hexUpd, hexUpdInfo, nbBuf, hexHeight, binCount, binItems, free, ctr, spawnReq, discsBuf, blastsBuf, dustBuf, args;
        readonly GraphicsBuffer[] outBuf = new GraphicsBuffer[3];
        readonly int[] caps = new int[3];
        readonly MaterialPropertyBlock[] blocks = { new MaterialPropertyBlock(), new MaterialPropertyBlock(), new MaterialPropertyBlock() };
        Texture2D heightTex, dummyObst;
        bool ok, initDone, argsSet;
        int frame, w, h, n;
        float period;
        bool wrap;
        uint rng = 0x9E3779B9u;

        // the books (CPU, Burst)
        NativeArray<int> alloc, target, stamp, touched, homed, prev, ordDest, ordMove, ordKill, nb, state, baseN;
        NativeArray<byte> meta, inHomed;
        NativeArray<float> hitAt;
        NativeArray<int> active;
        NativeArray<int4> upd;
        NativeArray<float4> updInfo;
        NativeArray<int2> spawns;
        NativeArray<float4> discs, blasts;
        int discCount, blastCount, homedCount, prevCount, fieldRev = -1, alive;
        readonly float[] dyingAt = new float[256];
        readonly int[] dyingN = new int[256];
        int dyingHead, dyingCount, dyingTotal;
        readonly Vector4[] planeV = new Vector4[6];

        // the ground: the height window (async), each hex centre's height
        NativeArray<float> heights, hexH;
        JobHandle heightJob;
        bool heightRunning;
        float hx = float.NaN, hz, heightAt;
        Vector4 hRect, hRectPending;
        int geoRev = int.MinValue, hexGeoRev = int.MinValue;

        // the read-back (stats, dust)
        readonly float4[] back = new float4[18];
        bool backPending;
        int backDust;
        readonly float4[] dustPts = new float4[16];

        public MireCrowdGpu()
        {
            if (!SystemInfo.supportsComputeShaders) return;
            cs = Resources.Load<ComputeShader>("Shaders/MireCrowd");
            if (cs == null) { Debug.LogWarning("Shattered Empires: Shaders/MireCrowd missing; the tide falls back to the CPU crowd"); return; }
            kInit = cs.FindKernel("Init"); kBegin = cs.FindKernel("Begin"); kApply = cs.FindKernel("ApplyHex"); kClearBins = cs.FindKernel("ClearBins");
            kBin = cs.FindKernel("Bin"); kSteer = cs.FindKernel("Steer"); kSpawn = cs.FindKernel("Spawn"); kFinalize = cs.FindKernel("Finalize");
            const int agentStride = 96;
            agentsA = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Capacity, agentStride);
            agentsB = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Capacity, agentStride);
            binCount = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Bins, 4);
            binItems = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Bins * Slots, 4);
            free = new GraphicsBuffer(GraphicsBuffer.Target.Structured, Capacity, 4);
            ctr = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 8, 4);
            spawnReq = new GraphicsBuffer(GraphicsBuffer.Target.Structured, SpawnCap, 8);
            discsBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 512, 16);
            blastsBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 24, 16);
            dustBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, 18, 16);
            args = new GraphicsBuffer(GraphicsBuffer.Target.IndirectArguments, 15, 4);
            dummyObst = new Texture2D(1, 1, TextureFormat.RGFloat, false, true) { name = "Mire crowd no obstacles" };
            dummyObst.SetPixelData(new[] { 99f, 0f }, 0); dummyObst.Apply(false, false);
            heightTex = new Texture2D(HeightN, HeightN, TextureFormat.RFloat, false, true) { name = "Mire crowd ground", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            spawns = new NativeArray<int2>(SpawnCap, Allocator.Persistent);
            discs = new NativeArray<float4>(512, Allocator.Persistent);
            blasts = new NativeArray<float4>(24, Allocator.Persistent);
            state = new NativeArray<int>(8, Allocator.Persistent);
            heights = new NativeArray<float>(HeightN * HeightN, Allocator.Persistent);
            ok = true;
        }

        /// <summary>The instance buffers for the three levels (capacities: MireBodies' extras first, then the crowd).</summary>
        void EnsureOut(int l, int cap)
        {
            if (outBuf[l] != null && caps[l] >= cap) return;
            outBuf[l]?.Release();
            outBuf[l] = new GraphicsBuffer(GraphicsBuffer.Target.Structured, cap, HordeInstance.Stride);
            caps[l] = cap;
            blocks[l].SetBuffer(HordeId, outBuf[l]);
        }

        void EnsureGrid(MireField f, WorldModel world)
        {
            if (alloc.IsCreated && f.N == n && f.W == w) return;
            DisposeGrid();
            n = f.N; w = f.W; h = f.H; period = f.Period; wrap = f.Wrap;
            alloc = new NativeArray<int>(n, Allocator.Persistent); target = new NativeArray<int>(n, Allocator.Persistent);
            stamp = new NativeArray<int>(n, Allocator.Persistent); touched = new NativeArray<int>(n, Allocator.Persistent);
            homed = new NativeArray<int>(n, Allocator.Persistent); prev = new NativeArray<int>(n, Allocator.Persistent);
            ordDest = new NativeArray<int>(n, Allocator.Persistent); ordMove = new NativeArray<int>(n, Allocator.Persistent); ordKill = new NativeArray<int>(n, Allocator.Persistent);
            baseN = new NativeArray<int>(n, Allocator.Persistent);
            meta = new NativeArray<byte>(n, Allocator.Persistent); inHomed = new NativeArray<byte>(n, Allocator.Persistent);
            hitAt = new NativeArray<float>(n, Allocator.Persistent); active = new NativeArray<int>(n, Allocator.Persistent);
            upd = new NativeArray<int4>(n * 2, Allocator.Persistent); updInfo = new NativeArray<float4>(n * 2, Allocator.Persistent);
            nb = new NativeArray<int>(n * 6, Allocator.Persistent);
            hexH = new NativeArray<float>(n, Allocator.Persistent);
            for (int i = 0; i < n; i++) { hitAt[i] = -100f; ordDest[i] = -1; }
            var g = world.Grid;
            if (g != null && g.Nb.Length == n * 6) nb.CopyFrom(g.Nb); else for (int i = 0; i < n * 6; i++) nb[i] = -1;
            hexInfo = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n, 16);
            orders = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n, 16);
            hexRank = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n, 4);
            hexUpd = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n * 2, 16);
            hexUpdInfo = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n * 2, 16);
            nbBuf = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n * 6, 4);
            hexHeight = new GraphicsBuffer(GraphicsBuffer.Target.Structured, n, 4);
            nbBuf.SetData(nb);
            var zero4 = new NativeArray<int4>(n, Allocator.Temp, NativeArrayOptions.ClearMemory);
            for (int i = 0; i < n; i++) zero4[i] = new int4(-1, 0, 0, -1);
            orders.SetData(zero4);
            for (int i = 0; i < n; i++) zero4[i] = new int4(math.asint(9f), 6, math.asint(-100f), 0);
            hexInfo.SetData(zero4);
            zero4.Dispose();
            homedCount = prevCount = 0; alive = 0; fieldRev = -1; hexGeoRev = int.MinValue; initDone = false;
            dyingHead = dyingCount = dyingTotal = 0;
        }

        void DisposeGrid()
        {
            if (alloc.IsCreated) { alloc.Dispose(); target.Dispose(); stamp.Dispose(); touched.Dispose(); homed.Dispose(); prev.Dispose(); ordDest.Dispose(); ordMove.Dispose(); ordKill.Dispose(); baseN.Dispose(); }
            if (meta.IsCreated) { meta.Dispose(); inHomed.Dispose(); hitAt.Dispose(); active.Dispose(); upd.Dispose(); updInfo.Dispose(); nb.Dispose(); hexH.Dispose(); }
            hexInfo?.Release(); orders?.Release(); hexRank?.Release(); hexUpd?.Release(); hexUpdInfo?.Release(); nbBuf?.Release(); hexHeight?.Release();
            hexInfo = orders = hexRank = hexUpd = hexUpdInfo = nbBuf = hexHeight = null;
        }

        public override void Clear()
        {
            initDone = false;   // the agents and the free list are reset on the GPU next frame
            if (alloc.IsCreated) { for (int i = 0; i < n; i++) { alloc[i] = 0; inHomed[i] = 0; hitAt[i] = -100f; } }
            homedCount = prevCount = 0; alive = 0; Count = 0; blastCount = 0; discCount = 0; fieldRev = -1;
            dyingHead = dyingCount = dyingTotal = 0;
        }

        public override void NoteHit(int t, float time) { if (hitAt.IsCreated && (uint)t < (uint)hitAt.Length) hitAt[t] = time; }
        public override void NoteBlast(float x, float z, float radius, float time) { if (ok && blastCount < blasts.Length) blasts[blastCount++] = new float4(x, z, math.max(.25f, radius), time); }
        public override void ClearDiscs() => discCount = 0;
        public override void AddDisc(float x, float z, float r, float kind) { if (ok && discCount < discs.Length) discs[discCount++] = new float4(x, z, r, kind); }

        /// <summary>
        /// Per frame: the books, the orders up, the kernels; the CPU's own instances (the thrown, clingers, husks, already in
        /// <paramref name="extras"/> from 0 with counts b0..b2) go first in each level's buffer. Dust from the last read-back
        /// comes out through <paramref name="dustOut"/>.
        /// </summary>
        public void Step(MireField f, MireHeap heap, WorldModel world, MireObstacles obst, Camera cam, Plane[] frustum, Vector3 eye, float camX, float time, float dt,
            NativeArray<HordeInstance>[] extras, int b0, int b1, int b2, Action<float3, float3, bool> dustOut)
        {
            if (!ok || f == null || f.Q == null || world == null || !world.Ready || !heap.Tiles.IsCreated) { Count = 0; SetEmptyArgs(b0, b1, b2, extras); return; }
            EnsureGrid(f, world);
            frame++;
            dt = math.clamp(dt, 0f, .1f);
            UpdateGround(world, eye, time);
            if (fieldRev != f.Revision)
            {
                fieldRev = f.Revision;
                meta.CopyFrom(f.Meta);
                NativeArray<int>.Copy(f.Active, active, f.ActiveCount);
            }
            float want = math.max(1f, f.Total / math.max(1f, MaxAgents * .92f));
            if (want > Repr * 1.1f || want < Repr / 1.25f) Repr = want;
            rng = rng * 1664525u + 1013904223u;

            // the dying the GPU has freed by now (a quarter second past their slump, so the GPU is always ahead)
            while (dyingCount > 0 && time - dyingAt[dyingHead] > DieTime + .25f) { dyingTotal -= dyingN[dyingHead]; dyingHead = (dyingHead + 1) % dyingAt.Length; dyingCount--; }
            int freeSlots = Capacity - alive - dyingTotal - 256;

            var rec = new BooksJob
            {
                Tiles = heap.Tiles, Active = active, ActiveCount = f.ActiveCount, Nb = nb, Meta = meta, HitAt = hitAt,
                Alloc = alloc, Target = target, Stamp = stamp, Touched = touched, Homed = homed, InHomed = inHomed, Prev = prev,
                OrdDest = ordDest, OrdMove = ordMove, OrdKill = ordKill, Base = baseN, Upd = upd, UpdInfo = updInfo, Spawns = spawns, State = state,
                HomedCount = homedCount, PrevCount = prevCount, Frame = frame, Repr = Repr, Free = math.max(0, freeSlots),
                Budget = math.min(SpawnCap, math.max(400, MaxAgents / 30)), Seed = rng, W = w,
            };
            rec.Run();
            int updates = state[0], nSpawn = state[1], killed = state[2];
            homedCount = state[3]; prevCount = state[4]; Assigned = state[5];
            alive += nSpawn - killed;
            Spawned = nSpawn; Died = killed; Count = alive;
            if (killed > 0)
            {
                if (dyingCount == dyingAt.Length) { int last = (dyingHead + dyingCount - 1) % dyingAt.Length; dyingN[last] += killed; dyingAt[last] = time; }
                else { int slot = (dyingHead + dyingCount) % dyingAt.Length; dyingAt[slot] = time; dyingN[slot] = killed; dyingCount++; }
                dyingTotal += killed;
            }

            // ---- uploads
            for (int l = 0; l < 3; l++) EnsureOut(l, l == 0 ? extras[0].Length : Capacity + extras[l].Length);
            if (b0 > 0) outBuf[0].SetData(extras[0], 0, 0, b0);
            if (b1 > 0) outBuf[1].SetData(extras[1], 0, 0, b1);
            if (b2 > 0) outBuf[2].SetData(extras[2], 0, 0, b2);
            if (updates > 0) { hexUpd.SetData(upd, 0, 0, updates); hexUpdInfo.SetData(updInfo, 0, 0, updates); }
            if (nSpawn > 0) spawnReq.SetData(spawns, 0, 0, nSpawn);
            if (discCount > 0) discsBuf.SetData(discs, 0, 0, discCount);
            if (blastCount > 0) blastsBuf.SetData(blasts, 0, 0, blastCount);
            if (hexGeoRev != world.GeometryRevision) BuildHexHeights(world);

            // ---- parameters
            for (int i = 0; i < 6; i++) planeV[i] = new Vector4(frustum[i].normal.x, frustum[i].normal.y, frustum[i].normal.z, frustum[i].distance);
            float pixK = cam.orthographic ? 0f : cam.pixelHeight / (2f * Mathf.Tan(cam.fieldOfView * .5f * Mathf.Deg2Rad));
            float orthoPx = cam.orthographic ? cam.pixelHeight / (2f * Mathf.Max(.01f, cam.orthographicSize)) : 0f;
            cs.SetInt(WId, w); cs.SetInt(HId, h); cs.SetInt(WrapId, wrap ? 1 : 0); cs.SetInt(FrameId, frame); cs.SetInt(CapacityId, Capacity);
            cs.SetInt(DiscCountId, discCount); cs.SetInt(BlastCountId, blastCount); cs.SetInt(HexUpdatesId, updates); cs.SetInt(SpawnsId, nSpawn);
            cs.SetInt(CollideId, Collide && !SE.Runtime.PerfFlags.OffTideCollide ? 1 : 0);
            cs.SetInt(DustOnId, Dust && dustOut != null && !SE.Runtime.PerfFlags.OffTideDust ? 1 : 0); cs.SetInt(NId, n);
            cs.SetFloat(PeriodId, period); cs.SetFloat(TimeId, time); cs.SetFloat(DtId, dt); cs.SetFloat(CamXId, camX);
            cs.SetFloat(PixKId, pixK); cs.SetFloat(OrthoPxId, orthoPx); cs.SetFloat(MinPxId, MinBodyPixels);
            cs.SetVectorArray(PlanesId, planeV); cs.SetVector(EyeId, eye);
            var op = obst != null ? obst.Params : default;
            bool hasObst = obst != null && obst.Texture != null && op.N > 1;
            cs.SetVector(ObstRectId, hasObst ? new Vector4(op.Cx, op.Cz, op.Cs, op.N) : Vector4.zero);
            cs.SetVector(HRectId, hRect);
            int c0 = Mathf.Min(Budget0 + b0, caps[0]), c1 = Mathf.Min(Budget1 + b1, caps[1]), c2 = Mathf.Min(BudgetImpostor + b2, caps[2]);
            cs.SetInts(CapsId, c0, c1, c2, 0);
            cs.SetInts(BaseId, b0, b1, b2, 0);
            Texture obstTex = hasObst ? obst.Texture : dummyObst;

            // ---- kernels
            var inB = agentsA; var outB = agentsB;
            if (!initDone)
            {
                cs.SetBuffer(kInit, FreeId, free); cs.SetBuffer(kInit, CtrId, ctr);
                cs.SetBuffer(kInit, OutId, inB); cs.Dispatch(kInit, Capacity / 64, 1, 1);
                cs.SetBuffer(kInit, OutId, outB); cs.Dispatch(kInit, Capacity / 64, 1, 1);
                initDone = true;
            }
            if (!argsSet) SetEmptyArgs(0, 0, 0, null);
            cs.SetBuffer(kBegin, CtrId, ctr);
            cs.Dispatch(kBegin, 1, 1, 1);
            if (updates > 0)
            {
                cs.SetBuffer(kApply, HexUpdId, hexUpd); cs.SetBuffer(kApply, HexUpdInfoId, hexUpdInfo); cs.SetBuffer(kApply, HexInfoId, hexInfo);
                cs.SetBuffer(kApply, OrdersId, orders); cs.SetBuffer(kApply, HexRankId, hexRank);
                cs.Dispatch(kApply, (updates + 63) / 64, 1, 1);
            }
            cs.SetBuffer(kClearBins, BinCountId, binCount);
            cs.Dispatch(kClearBins, Bins / 256, 1, 1);
            cs.SetBuffer(kBin, InId, inB); cs.SetBuffer(kBin, BinCountId, binCount); cs.SetBuffer(kBin, BinItemsId, binItems);
            cs.Dispatch(kBin, Capacity / 64, 1, 1);
            int k = kSteer;
            cs.SetBuffer(k, InId, inB); cs.SetBuffer(k, OutId, outB); cs.SetBuffer(k, HexInfoRId, hexInfo); cs.SetBuffer(k, OrdersRId, orders);
            cs.SetBuffer(k, HexRankId, hexRank); cs.SetBuffer(k, NbId, nbBuf); cs.SetBuffer(k, HexHeightId, hexHeight); cs.SetBuffer(k, BinCountRId, binCount);
            cs.SetBuffer(k, BinItemsRId, binItems); cs.SetBuffer(k, FreeId, free); cs.SetBuffer(k, CtrId, ctr); cs.SetBuffer(k, DiscsId, discsBuf);
            cs.SetBuffer(k, BlastsId, blastsBuf); cs.SetBuffer(k, Out0Id, outBuf[0]); cs.SetBuffer(k, Out1Id, outBuf[1]); cs.SetBuffer(k, Out2Id, outBuf[2]);
            cs.SetBuffer(k, DustId, dustBuf); cs.SetTexture(k, ObstId, obstTex); cs.SetTexture(k, HeightTexId, heightTex);
            cs.Dispatch(k, Capacity / 64, 1, 1);
            if (nSpawn > 0)
            {
                k = kSpawn;
                cs.SetBuffer(k, SpawnReqId, spawnReq); cs.SetBuffer(k, OutId, outB); cs.SetBuffer(k, FreeId, free); cs.SetBuffer(k, CtrId, ctr);
                cs.SetBuffer(k, HexInfoRId, hexInfo); cs.SetBuffer(k, HexHeightId, hexHeight); cs.SetTexture(k, HeightTexId, heightTex);
                cs.Dispatch(k, (nSpawn + 63) / 64, 1, 1);
            }
            cs.SetBuffer(kFinalize, CtrId, ctr); cs.SetBuffer(kFinalize, ArgsId, args); cs.SetBuffer(kFinalize, DustId, dustBuf);
            cs.Dispatch(kFinalize, 1, 1, 1);
            (agentsA, agentsB) = (agentsB, agentsA);
            blastCount = 0;

            // ---- the read-back (a frame or two late): stats and the dust points
            if (!backPending)
            {
                backPending = true;
                onBack ??= OnBack;
                AsyncGPUReadback.Request(dustBuf, onBack);
            }
            if (backDust > 0 && dustOut != null)
            {
                for (int i = 0; i < backDust; i++) { var dp = dustPts[i]; dustOut(new float3(dp.x, dp.y, dp.z), new float3(math.cos(dp.w), 0, math.sin(dp.w)), false); }
                backDust = 0;
            }
        }

        Action<AsyncGPUReadbackRequest> onBack;
        void OnBack(AsyncGPUReadbackRequest r)
        {
            backPending = false;
            if (r.hasError || !ok) return;
            var d = r.GetData<float4>();
            for (int i = 0; i < 18 && i < d.Length; i++) back[i] = d[i];
            Visible = (int)back[16].x; Drawn0 = (int)back[16].y; Drawn1 = (int)back[16].z; Drawn2 = (int)back[16].w;
            Misses = (int)back[17].z;
            backDust = (int)math.min(16f, back[17].x);
            for (int i = 0; i < backDust; i++) dustPts[i] = back[i];
        }

        /// <summary>No crowd this frame: just the CPU's extras (or nothing).</summary>
        void SetEmptyArgs(int b0, int b1, int b2, NativeArray<HordeInstance>[] extras)
        {
            if (!ok || args == null) return;
            if (extras != null)
            {
                for (int l = 0; l < 3; l++) EnsureOut(l, l == 0 ? extras[0].Length : Capacity + extras[l].Length);
                if (b0 > 0) outBuf[0].SetData(extras[0], 0, 0, b0);
                if (b1 > 0) outBuf[1].SetData(extras[1], 0, 0, b1);
                if (b2 > 0) outBuf[2].SetData(extras[2], 0, 0, b2);
            }
            argData[1] = (uint)b0; argData[6] = (uint)b1; argData[11] = (uint)b2;
            argsSet = false;
            if (meshes[0] != null) { FillMeshArgs(); args.SetData(argData); argsSet = true; }
        }

        readonly uint[] argData = new uint[15];
        readonly Mesh[] meshes = new Mesh[3];

        void FillMeshArgs()
        {
            for (int l = 0; l < 3; l++)
            {
                var m = meshes[l];
                argData[l * 5] = m != null ? m.GetIndexCount(0) : 0;
                argData[l * 5 + 2] = m != null ? m.GetIndexStart(0) : 0;
                argData[l * 5 + 3] = m != null ? m.GetBaseVertex(0) : 0;
                argData[l * 5 + 4] = 0;
            }
        }

        /// <summary>The three levels' meshes (once, from MireBodies).</summary>
        public void SetMeshes(Mesh m0, Mesh m1, Mesh m2)
        {
            meshes[0] = m0; meshes[1] = m1; meshes[2] = m2;
            if (!ok) return;
            FillMeshArgs();
            argData[1] = argData[6] = argData[11] = 0;
            args.SetData(argData);
            argsSet = true;
        }

        /// <summary>The indirect draws (three, one a level; shadows for the two mesh levels when asked).</summary>
        public void Draw(Material[] materials, ShadowCastingMode shadows, Vector3 eye)
        {
            if (!ok || !argsSet) return;
            var bounds = new Bounds(eye, new Vector3(4000f, 4000f, 4000f));
            for (int l = 0; l < 3; l++)
            {
                if (outBuf[l] == null || meshes[l] == null || materials[l] == null) continue;
                var rp = new RenderParams(materials[l])
                {
                    worldBounds = bounds, matProps = blocks[l], shadowCastingMode = l == 2 ? ShadowCastingMode.Off : shadows, receiveShadows = true,
                };
                Graphics.RenderMeshIndirect(rp, meshes[l], args, 1, l);
            }
        }

        // ------------------------------------------------------------------ the ground

        void BuildHexHeights(WorldModel world)
        {
            hexGeoRev = world.GeometryRevision;
            var job = new GroundJob { Out = hexH, Mode = 1, W = w };
            SetView(ref job, world);
            job.Schedule(n, 256).Complete();
            hexHeight.SetData(hexH);
        }

        void UpdateGround(WorldModel world, Vector3 eye, float time)
        {
            if (heightRunning)
            {
                if (!heightJob.IsCompleted) return;
                heightJob.Complete(); heightRunning = false;
                heightTex.SetPixelData(heights, 0);
                heightTex.Apply(false, false);
                hRect = hRectPending;
                return;
            }
            var g = world.Grid;
            // the focus: the point under the eye's view is close enough (the window is 61 units across)
            float fx = g.Wrap ? g.BaseX(eye.x) : eye.x, fz = -eye.z;
            float span = HeightN * HeightCell;
            bool moved = float.IsNaN(hx) || Mathf.Abs(g.DxWrap(hx, fx)) > span * .15f || Mathf.Abs(fz - hz) > span * .15f;
            bool changed = geoRev != world.GeometryRevision && time >= heightAt;
            if (!moved && !changed) return;
            geoRev = world.GeometryRevision; heightAt = time + 1f; hx = fx; hz = fz;
            var job = new GroundJob { Out = heights, Mode = 0, Cx = fx, Cz = fz, Cs = HeightCell, Nn = HeightN, W = w };
            SetView(ref job, world);
            hRectPending = new Vector4(fx, fz, HeightCell, HeightN);
            heightJob = job.Schedule(HeightN * HeightN, 1024);
            heightRunning = true;
        }

        static unsafe void SetView(ref GroundJob job, WorldModel world)
        {
            var tv = world.View;
            job.THeight = tv.Height; job.TWater = tv.Water; job.TImpacts = tv.Impacts; job.TTrenches = tv.Trenches; job.TPads = tv.Pads; job.TRocks = tv.Rocks;
            job.TKnown = tv.Known; job.TGeo = tv.GeoFlags; job.TBiome = tv.Biome; job.TImpactCounts = tv.ImpactCounts; job.TNb = tv.Nb;
            job.TW = tv.W; job.TH = tv.H; job.TWrap = tv.Wrap; job.TServerRocks = tv.ServerRocks; job.TPeriod = tv.Period;
        }

        [BurstCompile]
        unsafe struct GroundJob : IJobParallelFor
        {
            [WriteOnly] public NativeArray<float> Out;
            public int Mode, Nn, W;   // 0: the window (Nn x Nn cells of Cs round Cx, Cz); 1: hex centres
            public float Cx, Cz, Cs;
            [NativeDisableUnsafePtrRestriction] public float* THeight, TWater, TImpacts, TTrenches, TPads, TRocks;
            [NativeDisableUnsafePtrRestriction] public byte* TKnown, TGeo, TBiome, TImpactCounts;
            [NativeDisableUnsafePtrRestriction] public int* TNb;
            public int TW, TH, TWrap, TServerRocks;
            public float TPeriod;
            public void Execute(int i)
            {
                var v = new TerrainView
                {
                    W = TW, H = TH, Wrap = TWrap, Period = TPeriod, Height = THeight, Water = TWater, Known = TKnown, GeoFlags = TGeo, Biome = TBiome,
                    Nb = TNb, Impacts = TImpacts, ImpactCounts = TImpactCounts, Trenches = TTrenches, Pads = TPads, Rocks = TRocks, ServerRocks = TServerRocks,
                };
                float x, z;
                if (Mode == 1) { x = HexMath.CenterX(i, W); z = HexMath.CenterZ(i, W); }
                else
                {
                    int u = i % Nn, r = i / Nn;
                    x = Cx + (u - Nn * .5f + .5f) * Cs; z = Cz + (r - Nn * .5f + .5f) * Cs;
                    if (TWrap != 0) x = HexMath.FPosMod(x, TPeriod);
                }
                Out[i] = v.GroundHeight(x, z);
            }
        }

        // ------------------------------------------------------------------ the books

        static uint Hash(uint v)
        {
            uint s = v * 747796405u + 2891336453u;
            uint word = ((s >> (int)((s >> 28) + 4u)) ^ s) * 277803737u;
            return (word >> 22) ^ word;
        }

        static float2 DirVec(int d)
        {
            switch (d)
            {
                case 0: return new float2(1f, 0f);
                case 1: return new float2(.5f, -.8660254f);
                case 2: return new float2(-.5f, -.8660254f);
                case 3: return new float2(-1f, 0f);
                case 4: return new float2(-.5f, .8660254f);
                case 5: return new float2(.5f, .8660254f);
                default: return float2.zero;
            }
        }

        /// <summary>
        /// The per-hex books: each touched hex's target from the field; a hex over its target sends the surplus to the
        /// neighbour (or the one beyond, straight out) most short of its own, the flow's way first; with nowhere to send it,
        /// past a 5 % margin, the surplus dies (a third a frame); a hex short raises new bodies (a third of the gap a frame,
        /// within the free slots and the frame's budget). Out: the per-hex records for the GPU (this frame's and last
        /// frame's hexes, so a hex the mass left reads empty) and the spawn requests.
        /// </summary>
        [BurstCompile]
        struct BooksJob : IJob
        {
            [ReadOnly] public NativeArray<float4> Tiles;
            [ReadOnly] public NativeArray<int> Active, Nb;
            [ReadOnly] public NativeArray<byte> Meta;
            [ReadOnly] public NativeArray<float> HitAt;
            public int ActiveCount, HomedCount, PrevCount, Frame, Free, Budget, W;
            public float Repr;
            public uint Seed;
            public NativeArray<int> Alloc, Target, Stamp, Touched, Homed, Prev, OrdDest, OrdMove, OrdKill, State, Base;
            public NativeArray<byte> InHomed;
            public NativeArray<int4> Upd;
            public NativeArray<float4> UpdInfo;
            public NativeArray<int2> Spawns;
            int nt;

            void Touch(int t)
            {
                if (Stamp[t] == Frame) return;
                Stamp[t] = Frame;
                float m = Tiles[t].x;
                Target[t] = m < .3f ? 0 : (int)math.floor(m / Repr + .5f);
                OrdDest[t] = -1; OrdMove[t] = 0; OrdKill[t] = 0;
                Base[t] = Alloc[t];   // the agents homed here as the frame starts: the only ones the GPU can rank for its orders
                Touched[nt++] = t;
            }

            void Home(int t, ref int hc)
            {
                if (InHomed[t] != 0) return;
                InHomed[t] = 1; Homed[hc++] = t;
            }

            int Margin(int t) => (int)(Target[t] * .05f);

            public void Execute()
            {
                nt = 0;
                int hc = HomedCount, killed = 0, moved = 0, spawned = 0;
                for (int i = 0; i < ActiveCount; i++) Touch(Active[i]);
                for (int i = 0; i < hc; i++) Touch(Homed[i]);
                // over: send the surplus on, else let it die
                for (int j = 0; j < nt; j++)
                {
                    int t = Touched[j];
                    // (bounded by the agents there at the frame's start: those sent in this frame are not ranked here)
                    int s = math.min(Alloc[t] - Target[t], Base[t]);
                    if (s <= 0) continue;
                    int m = Meta[t] & 7;
                    float2 flow = m < 6 ? DirVec(m) : float2.zero;
                    int best = -1; float bestS = 0f; int bestDef = 0;
                    for (int d = 0; d < 6; d++)
                    {
                        int n1 = Nb[t * 6 + d];
                        if (n1 < 0) continue;
                        float face = 1.3f + .6f * math.dot(DirVec(d), flow);
                        Touch(n1);
                        int def = Target[n1] - Alloc[n1];
                        if (def > 0)
                        {
                            float sc = (.6f + .4f * math.saturate(def / math.max(1f, Target[n1]))) * face;
                            if (sc > bestS) { bestS = sc; best = n1; bestDef = def; }
                        }
                        int n2 = Nb[n1 * 6 + d];
                        if (n2 < 0) continue;
                        Touch(n2);
                        int def2 = Target[n2] - Alloc[n2];
                        if (def2 > 0)
                        {
                            float sc = (.6f + .4f * math.saturate(def2 / math.max(1f, Target[n2]))) * face * .5f;
                            if (sc > bestS) { bestS = sc; best = n2; bestDef = def2; }
                        }
                    }
                    if (best >= 0)
                    {
                        int mv = math.min(s, bestDef);
                        OrdDest[t] = best; OrdMove[t] = mv;
                        Alloc[t] -= mv; Alloc[best] += mv; moved += mv;
                        Home(best, ref hc);
                        s -= mv;
                    }
                    int over = s - Margin(t);
                    if (over > 0)
                    {
                        int k = math.min(over, math.max(2, (over + 2) / 3));
                        OrdKill[t] = k; Alloc[t] -= k; killed += k;
                    }
                }
                // short: new bodies rise (a share of the gap a frame, so a pour swells instead of popping)
                int free = Free;
                for (int j = 0; j < nt && spawned < Budget && free > 0; j++)
                {
                    int t = Touched[j];
                    int gap = Target[t] - Alloc[t] - Margin(t);
                    if (gap <= 0) continue;
                    int k = math.min(math.min(gap, math.max(4, gap / 3)), math.min(free, Budget - spawned));
                    for (int s = 0; s < k; s++) Spawns[spawned++] = new int2(t, (int)(Seed ^ (uint)(t * 9781 + s * 6271 + Frame * 131)));
                    Alloc[t] += k; free -= k;
                    Home(t, ref hc);
                }
                // the records: this frame's hexes, and last frame's the mass has left (they read empty now)
                int u = 0;
                for (int j = 0; j < nt; j++)
                {
                    int t = Touched[j];
                    float fill = Target[t] > 0 ? Alloc[t] / (float)Target[t] : 9f;
                    int flags = Meta[t] | (Tiles[t].z > .5f ? 256 : 0);
                    Upd[u] = new int4(t, OrdDest[t], OrdMove[t], OrdKill[t]);
                    UpdInfo[u] = new float4(fill, flags, HitAt[t], Target[t]);
                    u++;
                }
                for (int j = 0; j < PrevCount; j++)
                {
                    int t = Prev[j];
                    if (Stamp[t] == Frame) continue;
                    Upd[u] = new int4(t, -1, 0, 0);
                    UpdInfo[u] = new float4(9f, Meta[t], HitAt[t], 0f);
                    u++;
                }
                for (int j = 0; j < nt; j++) Prev[j] = Touched[j];
                // the homed list: only hexes that still hold agents
                int keep = 0;
                for (int i = 0; i < hc; i++) { int t = Homed[i]; if (Alloc[t] > 0) Homed[keep++] = t; else InHomed[t] = 0; }
                State[0] = u; State[1] = spawned; State[2] = killed; State[3] = keep; State[4] = nt; State[5] = moved;
            }
        }

        public override void Dispose()
        {
            ok = false;
            if (heightRunning) { heightJob.Complete(); heightRunning = false; }
            DisposeGrid();
            agentsA?.Release(); agentsB?.Release(); binCount?.Release(); binItems?.Release(); free?.Release(); ctr?.Release(); spawnReq?.Release();
            discsBuf?.Release(); blastsBuf?.Release(); dustBuf?.Release(); args?.Release();
            for (int l = 0; l < 3; l++) { outBuf[l]?.Release(); outBuf[l] = null; }
            agentsA = agentsB = binCount = binItems = free = ctr = spawnReq = discsBuf = blastsBuf = dustBuf = args = null;
            if (spawns.IsCreated) spawns.Dispose(); if (discs.IsCreated) discs.Dispose(); if (blasts.IsCreated) blasts.Dispose();
            if (state.IsCreated) state.Dispose(); if (heights.IsCreated) heights.Dispose();
            if (heightTex != null) UnityEngine.Object.Destroy(heightTex);
            if (dummyObst != null) UnityEngine.Object.Destroy(dummyObst);
        }
    }
}
