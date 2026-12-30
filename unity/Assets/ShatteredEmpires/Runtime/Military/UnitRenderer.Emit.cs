using System;
using SE.Core.Units;
using SE.Core.World;
using SE.Runtime.Cities;
using SE.Runtime.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Client phase 3, B1 (client-perf): Burst instance emission for unit pass 2 (<see cref="UnitRenderer.PassTwo"/>).
    /// At middle zoom most of the units in view are drawn as simple figures (squads beyond the full-detail distance), hull +
    /// turret bodies and team rings. On the main thread (Mono) each of those cost a terrain height query (five for a ring),
    /// the per-man spring / steering / pose state of AddSquad, a quaternion → matrix conversion and an
    /// <see cref="InstanceBatch.Add"/> (shadow cut, bounds tracking) per instance. Now:
    /// <list type="number">
    /// <item>A managed pre-pass (<see cref="GroundPrepass"/>) culls the slots against the view and records the visible
    /// ones; a parallel Burst job (<see cref="GroundJob"/>) computes their ground (water, road decks) and team-ring heights.</item>
    /// <item>The managed loop keeps every per-unit decision that needs managed state (dictionaries, selection, colours,
    /// targets, cover vehicle, kit, glyphs, close-up rigs and vehicles) but pushes compact records instead of instances:
    /// <see cref="EmitPrim"/> (one box / ring / hull / turret; <see cref="Put"/>) and <see cref="EmitSquad"/> (a squad drawn
    /// as simple figures).</item>
    /// <item>A parallel Burst job (<see cref="SquadJob"/>) runs AddSquad's simple-figure path for every squad record (the
    /// same per-man state arrays, so a squad crossing into full detail carries on seamlessly) and writes up to
    /// <see cref="SquadOutMax"/> instances per squad.</item>
    /// <item>A Burst job (<see cref="SortJob"/>) builds the primitive instances, splits everything by target batch and by the
    /// shadow cut, and tracks bounds; each bucket lands in its batch with one <see cref="InstanceBatch.AppendRange"/>.</item>
    /// </list>
    /// Rigged close-up soldiers, detailed vehicles, aircraft, badges and kit stay managed. Legacy: -perf-legacy unitemit.
    /// The job duplicates AddSquad's level-1 branch (UnitRenderer.cs) and FollowFigure / SteerFigure / AddSimpleFigure /
    /// SimpleKit (UnitRenderer.Infantry.cs, UnitRenderer.UpgradeKit.cs): a change there must be mirrored here.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        // ------------------------------------------------------------------ records
        /// <summary>One instance in compact form: target batch, Unity-space position, yaw (or a quaternion), scale, colour.</summary>
        struct EmitPrim
        {
            public int Target, Quat;
            public float3 Pos;
            public float Yaw;
            public float3 Scale;
            public float4 Rot;
            public float4 Color;
        }

        /// <summary>A squad drawn as simple figures: everything AddSquad's level-1 path reads from managed state.</summary>
        struct EmitSquad
        {
            public int Slot, Id, Kind, Cap, Alive, Equipment, Torso, DeployHint, Posture, Suppression, Armor, Bits;
            public float X, Z, Ground, Facing, ShotAge, TankX, TankZ, Reach;
            public float2 Threat;
            public float4 Color;
        }

        const int SqMoving = 1, SqFighting = 2, SqUnderFire = 4, SqAssisting = 8;
        /// <summary>Instances one squad record can produce: 4 figures x (figure + 3 kit boxes).</summary>
        const int SquadOutMax = 16;
        const int EmitTargetCount = (int)Model.Count + 6 + VLodCount;   // the model batches, the six stance-ring batches, then the merged vehicle LODs (UnitRenderer.MergedLods.cs)

        // ------------------------------------------------------------------ state
        bool emitting;
        int[] visSlot = new int[0], visTile = new int[0];
        float[] visX = new float[0], visZ = new float[0], visRoad = new float[0], visRingR = new float[0], visGround = new float[0], visRingGround = new float[0];
        EmitPrim[] prims = new EmitPrim[0];
        EmitSquad[] squads = new EmitSquad[0];
        int primCount, squadCount;
        NativeArray<InstanceData> squadOut, sorted;
        NativeArray<int> squadOutTarget, squadOutCount, bucketStart, bucketCount;
        NativeArray<float3> bucketMin, bucketMax;
        NativeArray<float> bucketScale;
        NativeArray<byte> targetCut;
        InstanceBatch[] emitTargets;
        readonly GcPins pins = new GcPins();

        /// <summary>Pins managed arrays for a job's duration (released together).</summary>
        sealed class GcPins
        {
            ulong[] handles = new ulong[64];
            int n;
            public unsafe T* Pin<T>(T[] a) where T : unmanaged
            {
                if (n == handles.Length) Array.Resize(ref handles, n * 2);
                return (T*)UnsafeUtility.PinGCArrayAndGetDataAddress(a, out handles[n++]);
            }
            public void Release() { for (int i = 0; i < n; i++) UnsafeUtility.ReleaseGCObject(handles[i]); n = 0; }
        }

        static void EnsureNative<T>(ref NativeArray<T> a, int n) where T : struct
        {
            if (a.IsCreated && a.Length >= n) return;
            int size = Math.Max(n, a.IsCreated ? a.Length * 2 : 256);
            if (a.IsCreated) a.Dispose();
            a = new NativeArray<T>(size, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
        }

        void BeginEmit()
        {
            primCount = squadCount = 0;
            if (emitTargets == null)
            {
                emitTargets = new InstanceBatch[EmitTargetCount];
                for (int i = 0; i < (int)Model.Count; i++) emitTargets[i] = batches[i];
                for (int i = 0; i < 6; i++) emitTargets[(int)Model.Count + i] = stanceRings[i];
                for (int i = 0; i < VLodCount; i++) emitTargets[VLodTarget0 + i] = merged[i];   // null when not authored (PutLod skips those)
            }
        }

        // the jobs' copy of the terrain view (a struct of pointers cannot be a job field: it is passed as one pointer)
        unsafe TerrainView* viewBox;

        /// <summary>The view copied into <see cref="viewBox"/> without the main-thread ridge cache (jobs compute the noise directly).</summary>
        unsafe TerrainView* BoxView(in TerrainView view)
        {
            if (viewBox == null) viewBox = (TerrainView*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<TerrainView>(), 16, Allocator.Persistent);
            *viewBox = view;
            viewBox->RidgeCache = null; viewBox->RidgeFilled = null;
            return viewBox;
        }

        unsafe void DisposeEmit()
        {
            if (viewBox != null) { UnsafeUtility.Free(viewBox, Allocator.Persistent); viewBox = null; }
            if (squadOut.IsCreated) squadOut.Dispose();
            if (sorted.IsCreated) sorted.Dispose();
            if (squadOutTarget.IsCreated) squadOutTarget.Dispose();
            if (squadOutCount.IsCreated) squadOutCount.Dispose();
            if (bucketStart.IsCreated) bucketStart.Dispose();
            if (bucketCount.IsCreated) bucketCount.Dispose();
            if (bucketMin.IsCreated) bucketMin.Dispose();
            if (bucketMax.IsCreated) bucketMax.Dispose();
            if (bucketScale.IsCreated) bucketScale.Dispose();
            if (targetCut.IsCreated) targetCut.Dispose();
        }

        // ------------------------------------------------------------------ managed side: records
        void PushPrim(int target, float3 unityPos, float unityYaw, quaternion q, bool quat, float3 s, float4 c)
        {
            if (primCount == prims.Length) Array.Resize(ref prims, Math.Max(256, prims.Length * 2));
            ref var p = ref prims[primCount++];
            p.Target = target; p.Quat = quat ? 1 : 0; p.Pos = unityPos; p.Yaw = unityYaw; p.Rot = q.value; p.Scale = s; p.Color = c;
            primRecord?.NotePrim(p);   // fb/midfps: a sliced unit's build (UnitRenderer.Slicing.cs)
        }

        /// <summary>A model instance from a map position and map yaw: queued for the Burst emitter, or added at once (legacy).</summary>
        void Put(Model m, float3 mapPos, float mapYaw, float3 s, float4 c)
        {
            if (!emitting) { batches[(int)m].Add(T(mapPos, mapYaw, s, c)); return; }
            PushPrim((int)m, MapSpace.W(mapPos), MapSpace.Yaw(mapYaw), default, false, s, c);
        }

        /// <summary>A model instance from a Unity position and rotation (see <see cref="Put"/>).</summary>
        void PutQ(Model m, float3 unityPos, quaternion q, float3 s, float4 c)
        {
            if (!emitting) { batches[(int)m].Add(InstanceData.TRS(unityPos, q, s, c)); return; }
            PushPrim((int)m, unityPos, 0f, q, true, s, c);
        }

        /// <summary>A flat ring instance (map position, no yaw) into <paramref name="b"/>, whose emitter target is <paramref name="target"/>.</summary>
        void PutRing(InstanceBatch b, int target, float3 mapPos, float3 s, float4 c)
        {
            if (!emitting) { b.Add(T(mapPos, 0f, s, c)); return; }
            PushPrim(target, MapSpace.W(mapPos), MapSpace.Yaw(0f), default, false, s, c);
        }

        /// <summary>The emitter target of a ground ring batch (model ring or one of the stance rings).</summary>
        static int RingTarget(int style, bool wide)
            => style <= RingSolid || style > RingDotted ? (int)(wide ? Model.RingThin : Model.Ring) : (int)Model.Count + (style - 1) * 2 + (wide ? 1 : 0);

        void PushSquad(int slot, int id, Kind kind, float x, float z, float ground, float facing, bool moving, bool fighting, float shotAge, float4 body,
            int equipment, bool assisting, bool underFire, float2 threat, int deployHint, int alive, int posture, int suppression, in TerrainView view)
        {
            if (squadCount == squads.Length) Array.Resize(ref squads, Math.Max(128, squads.Length * 2));
            ref var q = ref squads[squadCount++];
            q.Slot = slot; q.Id = id; q.Kind = (int)kind; q.Cap = squadFigureCap; q.Alive = alive; q.Equipment = equipment; q.Torso = (int)torsoOf[slot];
            q.DeployHint = deployHint; q.Posture = posture; q.Suppression = suppression;
            q.Bits = (moving ? SqMoving : 0) | (fighting ? SqFighting : 0) | (underFire ? SqUnderFire : 0) | (assisting ? SqAssisting : 0);
            q.X = x; q.Z = z; q.Ground = ground; q.Facing = facing; q.ShotAge = shotAge; q.Reach = RingReach(slot);
            q.Threat = threat;
            q.Color = SimpleFigureColor(body, figureTeam);   // art 2026-12-13 (UnitRenderer.cs)
            int armor = coverArmor[slot];
            q.Armor = armor;
            if (armor >= 0) { q.TankX = x + HexMath.DxWrap(px[slot], px[armor], view.Period, view.Wrap != 0); q.TankZ = pz[armor]; }
            else { q.TankX = q.TankZ = 0f; }
        }

        // ------------------------------------------------------------------ ground pre-pass
        /// <summary>
        /// Cull the slots against the view (as PassTwo's own test did) and compute the visible ones' ground and team-ring
        /// heights in a Burst job. Returns how many are visible; their slots are in <see cref="visSlot"/>.
        /// </summary>
        unsafe int GroundPrepass(UnitStore store, WorldModel world, HexGrid grid, TerrainView view, float camX, int level, bool cullView, float cullMargin,
            float markerScale, float camDist)
        {
            int n = store.SlotCount;
            if (visSlot.Length < n)
            {
                int s2 = Math.Max(n, visSlot.Length * 2);
                Array.Resize(ref visSlot, s2); Array.Resize(ref visTile, s2); Array.Resize(ref visX, s2); Array.Resize(ref visZ, s2);
                Array.Resize(ref visRoad, s2); Array.Resize(ref visRingR, s2); Array.Resize(ref visGround, s2); Array.Resize(ref visRingGround, s2);
            }
            bool cull = cullView && (level > 0 || !PerfFlags.LegacyUnitLod);
            var road = world.Road;
            int c = 0;
            for (int s = 0; s < n; s++)
            {
                ref var u = ref store.Records[s];
                if (!u.InUse || SE.Runtime.Horde.HordeTypes.Is(store.Types, u.TypeIndex)) continue;   // the Blight draws itself (HordeRenderer)
                if ((u.Flags & GarrisonedFlag) != 0) continue;
                var kind = kindOf[s];
                bool foot = IsFoot(kind);
                float x = grid.NearX(foot ? sqX[s] : px[s], camX), z = foot ? sqZ[s] : pz[s];
                int tile = u.Tile;
                bool onMap = tile >= 0 && tile < grid.N;
                bool air = IsAir(kind);
                if (cull && !air && u.Id != PovUnit)   // bodycam: never its own unit
                {
                    var wp = new Vector3(x, onMap ? view.Height[tile] : 0f, -z);
                    bool inView = true;
                    for (int k = 0; k < 6 && inView; k++) inView = viewPlanes[k].GetDistanceToPoint(wp) > -cullMargin;
                    if (!inView) { Culled++; culledFrame[s] = frameNo; continue; }
                }
                visSlot[c] = s; visX[c] = x; visZ[c] = z; visTile[c] = onMap ? tile : -1;
                // vehicles and troops cross bridges on the deck, and ride roads on their support height (managed: road curves)
                visRoad[c] = onMap && tile < road.Length && road[tile] != 0 ? RoadCurve.SupportHeight(world, x, z) : float.NegativeInfinity;
                // > 0: team ring radius (RingGround); < 0: strategic badge radius (BadgeGround, 8 samples); 0: none
                visRingR[c] = air ? 0f : level > 0 ? (ringSize[s] > 0 ? ringSize[s] : .30f) * .5f : -(markerScale * 1.15f);
                c++;
            }
            if (c == 0) return 0;
            var jv = BoxView(view);   // jobs read the view through one pointer and compute the ridge noise directly
            var job = new GroundJob
            {
                viewPtr = jv,
                x = pins.Pin(visX), z = pins.Pin(visZ), road = pins.Pin(visRoad), ringR = pins.Pin(visRingR), tile = pins.Pin(visTile),
                ground = pins.Pin(visGround), ring = pins.Pin(visRingGround),
                badgeClearance = Mathf.Max(.05f, camDist * .0035f),
            };
            try { job.ScheduleParallel(c, 64, default).Complete(); }
            finally { pins.Release(); }
            return c;
        }

        [BurstCompile]
        unsafe struct GroundJob : IJobFor
        {
            [NativeDisableUnsafePtrRestriction] public TerrainView* viewPtr;   // a struct of pointers: held behind one pointer (job field validation)
            [NativeDisableUnsafePtrRestriction] public float* x, z, road, ringR, ground, ring;
            [NativeDisableUnsafePtrRestriction] public int* tile;
            public float badgeClearance;

            public void Execute(int i)
            {
                var view = *viewPtr;
                float px = x[i], pz = z[i];
                float g = view.GroundHeight(px, pz);
                int t = tile[i];
                if (road[i] > float.NegativeInfinity) g = math.max(g, road[i]);
                else if (t >= 0 && view.Water[t] > g) g = view.Water[t];   // embarked
                ground[i] = g;
                float r = ringR[i];
                if (r > 0f)
                {
                    // RingGround: the highest ground under the ring's edge (four points)
                    float h = g;
                    h = math.max(h, view.GroundHeight(px + r, pz)); h = math.max(h, view.GroundHeight(px - r, pz));
                    h = math.max(h, view.GroundHeight(px, pz + r)); h = math.max(h, view.GroundHeight(px, pz - r));
                    ring[i] = h;
                }
                else if (r < 0f)
                {
                    // BadgeGround (UnitRenderer.Badges.cs): the highest ground under the whole badge, plus a zoom-scaled clearance
                    float h = g;
                    for (int k = 0; k < 8; k++)
                    {
                        math.sincos(k * (math.PI / 4f), out float sn, out float cs);
                        h = math.max(h, view.GroundHeight(px + cs * -r, pz + sn * -r));
                    }
                    ring[i] = h + badgeClearance;
                }
                else ring[i] = g;
            }
        }

        // ------------------------------------------------------------------ finish: squads, sort, append
        unsafe void FinishEmit(TerrainView view, float time, float dt)
        {
            if (primCount == 0 && squadCount == 0) return;
            int outCap = Math.Max(1, squadCount * SquadOutMax);
            EnsureNative(ref squadOut, outCap); EnsureNative(ref squadOutTarget, outCap); EnsureNative(ref squadOutCount, Math.Max(1, squadCount));
            EnsureNative(ref sorted, primCount + squadCount * SquadOutMax + 1);
            const int Buckets = EmitTargetCount * 2;
            EnsureNative(ref bucketStart, Buckets); EnsureNative(ref bucketCount, Buckets);
            EnsureNative(ref bucketMin, Buckets); EnsureNative(ref bucketMax, Buckets); EnsureNative(ref bucketScale, Buckets);
            EnsureNative(ref targetCut, EmitTargetCount);
            for (int t = 0; t < EmitTargetCount; t++)
            {
                var b = emitTargets[t];
                targetCut[t] = (byte)(b != null && b.ShadowCut != null && b.Shadows != UnityEngine.Rendering.ShadowCastingMode.Off ? 1 : 0);
            }
            var jv = BoxView(view);
            JobHandle h = default;
            try
            {
                if (squadCount > 0)
                {
                    var sj = new SquadJob
                    {
                        viewPtr = jv, rec = pins.Pin(squads), outData = (InstanceData*)squadOut.GetUnsafePtr(), outTarget = (int*)squadOutTarget.GetUnsafePtr(),
                        outCount = (int*)squadOutCount.GetUnsafePtr(),
                        menMax = pins.Pin(menMax), stillFor = pins.Pin(stillFor), spread = pins.Pin(spread), trenchIn = pins.Pin(trenchIn),
                        deployState = pins.Pin(deployState), coverBlend = pins.Pin(coverBlend), coverDx = pins.Pin(coverDx), coverDz = pins.Pin(coverDz),
                        sqVx = pins.Pin(sqVx), sqVz = pins.Pin(sqVz), figFrame = pins.Pin(figFrame), figKnown = pins.Pin(figKnown),
                        postureSeen = pins.Pin(postureSeen), postureAt = pins.Pin(postureAt), trailYaw = pins.Pin(trailYaw), trailAt = pins.Pin(trailAt),
                        avoidHead = pins.Pin(avoidHead), avoidNext = pins.Pin(avoidNext), avoidRadius = pins.Pin(avoidRadius), avoidX = pins.Pin(avoidX), avoidZ = pins.Pin(avoidZ),
                        relX = pins.Pin(relX), relZ = pins.Pin(relZ), relVx = pins.Pin(relVx), relVz = pins.Pin(relVz),
                        figVx = pins.Pin(figVx), figVz = pins.Pin(figVz), figHead = pins.Pin(figHead), figTurn = pins.Pin(figTurn),
                        figGait = pins.Pin(figGait), figRig = pins.Pin(figRig), figLoco = pins.Pin(figLoco), figRun = pins.Pin(figRun),
                        figKneel = pins.Pin(figKneel), figLean = pins.Pin(figLean),
                        figPx = pins.Pin(figPx), figPz = pins.Pin(figPz), figWalk = pins.Pin(figWalk),
                        figClip = pins.Pin(figClip), figStance = pins.Pin(figStance), figTrans = pins.Pin(figTrans), figFadeAt = pins.Pin(figFadeAt),
                        frameNo = frameNo, time = time, dt = dt, crouch = !PerfFlags.OffInfantryAnim,
                    };
                    h = sj.ScheduleParallel(squadCount, 8, default);
                }
                var so = new SortJob
                {
                    prims = primCount > 0 ? pins.Pin(prims) : null, primCount = primCount,
                    squadOut = (InstanceData*)squadOut.GetUnsafePtr(), squadOutTarget = (int*)squadOutTarget.GetUnsafePtr(),
                    squadOutCount = (int*)squadOutCount.GetUnsafePtr(), squadCount = squadCount,
                    targetCut = (byte*)targetCut.GetUnsafePtr(), cutOn = shadowCut.Enabled, eye = shadowCut.Eye, radiusSq = shadowCut.RadiusSq,
                    sorted = (InstanceData*)sorted.GetUnsafePtr(), start = (int*)bucketStart.GetUnsafePtr(), count = (int*)bucketCount.GetUnsafePtr(),
                    min = (float3*)bucketMin.GetUnsafePtr(), max = (float3*)bucketMax.GetUnsafePtr(), scale = (float*)bucketScale.GetUnsafePtr(),
                    buckets = Buckets,
                };
                so.Schedule(h).Complete();
            }
            finally { pins.Release(); }
            for (int b = 0; b < Buckets; b++)
            {
                int n = bucketCount[b];
                if (n == 0) continue;
                var batch = emitTargets[b >> 1];
                if (batch == null) continue;
                if ((b & 1) != 0) batch = batch.FarHalf();
                batch.AppendRange(sorted, bucketStart[b], n, bucketMin[b], bucketMax[b], bucketScale[b]);
            }
            primCount = squadCount = 0;
        }

        // ------------------------------------------------------------------ jobs
        [BurstCompile]
        unsafe struct SortJob : IJob
        {
            [NativeDisableUnsafePtrRestriction] public EmitPrim* prims;
            [NativeDisableUnsafePtrRestriction] public InstanceData* squadOut, sorted;
            [NativeDisableUnsafePtrRestriction] public int* squadOutTarget, squadOutCount, start, count;
            [NativeDisableUnsafePtrRestriction] public byte* targetCut;
            [NativeDisableUnsafePtrRestriction] public float3* min, max;
            [NativeDisableUnsafePtrRestriction] public float* scale;
            public int primCount, squadCount, buckets;
            public bool cutOn;
            public float3 eye;
            public float radiusSq;

            int Bucket(int target, in InstanceData d)
            {
                int far = 0;
                if (cutOn && targetCut[target] != 0)
                {
                    float dx = d.Row0.w - eye.x, dy = d.Row1.w - eye.y, dz = d.Row2.w - eye.z;
                    if (dx * dx + dy * dy + dz * dz > radiusSq) far = 1;
                }
                return target * 2 + far;
            }

            static InstanceData Build(in EmitPrim p)
                => p.Quat != 0 ? InstanceData.TRS(p.Pos, new quaternion(p.Rot), p.Scale, p.Color) : InstanceData.TRS(p.Pos, p.Yaw, p.Scale, p.Color);

            void Put(int b, in InstanceData d)
            {
                sorted[start[b] + count[b]++] = d;
                var t = new float3(d.Row0.w, d.Row1.w, d.Row2.w);
                min[b] = math.min(min[b], t); max[b] = math.max(max[b], t);
                float s = math.lengthsq(d.Row0.xyz) + math.lengthsq(d.Row1.xyz) + math.lengthsq(d.Row2.xyz);
                if (s > scale[b]) scale[b] = s;
            }

            public void Execute()
            {
                for (int b = 0; b < buckets; b++) { count[b] = 0; min[b] = new float3(float.MaxValue); max[b] = new float3(float.MinValue); scale[b] = 0f; }
                // count per bucket
                for (int i = 0; i < primCount; i++)
                {
                    var d = new InstanceData { Row0 = new float4(0, 0, 0, prims[i].Pos.x), Row1 = new float4(0, 0, 0, prims[i].Pos.y), Row2 = new float4(0, 0, 0, prims[i].Pos.z) };
                    count[Bucket(prims[i].Target, d)]++;
                }
                for (int q = 0; q < squadCount; q++)
                {
                    int o = q * SquadOutMax, n = squadOutCount[q];
                    for (int k = 0; k < n; k++) count[Bucket(squadOutTarget[o + k], squadOut[o + k])]++;
                }
                int run = 0;
                for (int b = 0; b < buckets; b++) { start[b] = run; run += count[b]; count[b] = 0; }
                // write
                for (int i = 0; i < primCount; i++)
                {
                    var d = Build(prims[i]);
                    Put(Bucket(prims[i].Target, d), d);
                }
                for (int q = 0; q < squadCount; q++)
                {
                    int o = q * SquadOutMax, n = squadOutCount[q];
                    for (int k = 0; k < n; k++) Put(Bucket(squadOutTarget[o + k], squadOut[o + k]), squadOut[o + k]);
                }
            }
        }

        /// <summary>
        /// AddSquad's simple-figure path (level 1 / beyond the full-detail distance) for one squad record per index. Mirrors
        /// UnitRenderer.cs AddSquad with level 1, FollowFigure, SteerFigure, AddSimpleFigure and SimpleKit.
        /// </summary>
        [BurstCompile]
        unsafe struct SquadJob : IJobFor
        {
            [NativeDisableUnsafePtrRestriction] public TerrainView* viewPtr;   // a struct of pointers: held behind one pointer (job field validation)
            [NativeDisableUnsafePtrRestriction] public EmitSquad* rec;
            [NativeDisableUnsafePtrRestriction] public InstanceData* outData;
            [NativeDisableUnsafePtrRestriction] public int* outTarget, outCount;
            [NativeDisableUnsafePtrRestriction] public byte* menMax;
            [NativeDisableUnsafePtrRestriction] public float* stillFor, spread, trenchIn, deployState, coverBlend, coverDx, coverDz, sqVx, sqVz, postureAt, trailYaw, trailAt, avoidRadius, avoidX, avoidZ;
            [NativeDisableUnsafePtrRestriction] public int* avoidHead, avoidNext;
            [NativeDisableUnsafePtrRestriction] public int* figFrame, figKnown, postureSeen, figClip, figStance, figTrans;
            [NativeDisableUnsafePtrRestriction] public float* relX, relZ, relVx, relVz, figVx, figVz, figHead, figTurn, figGait, figRig, figLoco, figRun, figKneel, figLean, figFadeAt;
            [NativeDisableUnsafePtrRestriction] public float* figPx, figPz;   // R40 (PlantFigure)
            [NativeDisableUnsafePtrRestriction] public byte* figWalk;
            public int frameNo;
            public float time, dt;
            public bool crouch;   // fb/infantryanim: kneeling simple figures crouch instead of sinking (AddSimpleFigure)

            static float TraitB(int seed, int k) => math.frac(math.sin(seed * 12.9898f + k * 78.233f) * 43758.5453f);
            static float DeltaAngle(float a, float b)
            {
                const float Tau = math.PI * 2f;
                float d = b - a;
                d -= math.floor(d / Tau) * Tau;
                return d > math.PI ? d - Tau : d;
            }
            static float MoveTowards(float c, float t, float maxDelta) => math.abs(t - c) <= maxDelta ? t : c + math.sign(t - c) * maxDelta;

            // o: this squad's output window (index * SquadOutMax); n: instances written so far (locals: the job struct is
            // shared by the worker threads)
            void Emit(int o, ref int n, int target, in InstanceData d)
            {
                if (n >= SquadOutMax) return;
                outData[o + n] = d; outTarget[o + n] = target; n++;
            }

            void Kit(int o, ref int n, float3 at, quaternion rot, float s, float3 local, float3 size, float4 color)
                => Emit(o, ref n, (int)Model.Plate, InstanceData.TRS(at + math.rotate(rot, (local - new float3(0, size.y * .5f, 0)) * s), rot, size * s, color));

            void KitTurned(int o, ref int n, float3 at, quaternion rot, float s, float3 local, quaternion turn, float3 size, float4 color)
            {
                var q = math.mul(rot, turn);
                var centre = at + math.rotate(rot, local * s);
                Emit(o, ref n, (int)Model.Plate, InstanceData.TRS(centre - math.rotate(q, new float3(0, size.y * .5f * s, 0)), q, size * s, color));
            }

            public void Execute(int index)
            {
                var view = *viewPtr;
                ref var r = ref rec[index];
                int o = index * SquadOutMax, n = 0;
                int slot = r.Slot, id = r.Id;
                var kind = (Kind)r.Kind;
                bool moving = (r.Bits & SqMoving) != 0, fighting = (r.Bits & SqFighting) != 0, underFire = (r.Bits & SqUnderFire) != 0;
                float x = r.X, z = r.Z, ground = r.Ground, facing = r.Facing, shotAge = r.ShotAge;
                int full = math.max(1, math.min(MaxFigures, (int)menMax[slot]));
                int alive = math.max(1, math.min(full, r.Alive));
                int figures = math.min(alive, kind == Kind.Exo ? math.min(2, r.Cap) : r.Cap);
                float scale = kind == Kind.Exo ? WorldScale.Soldier * 1.20f : WorldScale.Soldier;
                spread[slot] = math.lerp(spread[slot], fighting ? 1f : 0f, 1f - math.exp(-dt * 3.5f));
                // BeginFigures
                int known = figFrame[slot] == frameNo - 1 || figFrame[slot] == frameNo ? figKnown[slot] : 0;
                figFrame[slot] = frameNo; figKnown[slot] = figures;
                if (r.Posture != postureSeen[slot]) { postureSeen[slot] = r.Posture; postureAt[slot] = time; }
                float rigCycle = kind == Kind.Exo ? .068f : .056f;
                math.sincos(facing, out float sn, out float cs);
                // TryTrenchFrame
                float trenchX, trenchZ, trenchDirX, trenchDirZ, trenchFacing, trenchBlend = 0f;
                bool trench;
                {
                    int tile = HexMath.TileAt(x, z, view.W, view.H, view.Wrap != 0);
                    float distance = view.TrenchNearest(tile, x, z, out trenchX, out trenchZ, out trenchDirX, out trenchDirZ, out trenchFacing, out float depth);
                    if (distance >= .27f || depth < .05f) { trenchX = x; trenchZ = z; trench = false; }
                    else
                    {
                        trenchBlend = 1f - math.smoothstep(0f, 1f, math.saturate((distance - .06f) / (.27f - .06f)));
                        trench = trenchBlend > 0f;
                    }
                }
                int model = kind == Kind.Exo ? (int)Model.Exo : (int)Model.Soldier;
                bool still = !moving && stillFor[slot] > .3f;
                float trenchGoal = trench && !moving && trenchBlend > .5f ? 1f : 0f;
                float trenchBefore = trenchIn[slot];
                trenchIn[slot] = MoveTowards(trenchBefore, trenchGoal, dt * (trenchGoal > trenchBefore ? 1.1f : 2.2f));
                bool trenchShift = trenchIn[slot] != trenchBefore;
                bool mortar = kind == Kind.Mortar;
                if (mortar)
                {
                    int hint = r.DeployHint;
                    bool wantDeploy = !moving && (hint > 0 || stillFor[slot] > .5f && (deployState[slot] > 0f || fighting || shotAge < 20f));
                    float rate = !wantDeploy ? 1.6f : hint == 2 ? 1.5f : hint == 1 ? 1f / 2.8f : 1f / 3.2f;
                    deployState[slot] = MoveTowards(deployState[slot], wantDeploy ? 1f : 0f, dt * rate);
                }
                float deploy = mortar ? deployState[slot] : 0f;
                float setup = math.smoothstep(0f, 1f, deploy);
                bool canCover = still && underFire && trenchGoal < .5f && !(mortar && deploy > .05f);
                float coverBefore = coverBlend[slot];
                bool chooseCover = canCover && coverBefore <= 0f;
                coverBlend[slot] = MoveTowards(coverBefore, canCover ? 1f : 0f, dt * (canCover ? 1.1f : 1.8f));
                float cover = coverBlend[slot];
                bool coverShift = cover != coverBefore, takingCover = cover > coverBefore;
                int armor = r.Armor;
                float2 threat = r.Threat;
                var across = new float2(threat.y, -threat.x);
                float threatYaw = math.atan2(threat.x, threat.y);
                float reachSlot = SquadReach(r.Reach, spread[slot], cover);   // as AddSquad: in contact the men fan out past the ring
                float sqvx = sqVx[slot], sqvz = sqVz[slot];
                int posture = r.Posture, suppression = r.Suppression;
                // loose squads (UnitRenderer.Formation.cs), as AddSquad
                float settle = moving || fighting ? 0f : math.smoothstep(.6f, 2.5f, stillFor[slot]);
                float squadSpeed = math.sqrt(sqvx * sqvx + sqvz * sqvz);
                TrailStep(trailYaw, trailAt, slot, facing, time, known == 0);
                float3* obs = stackalloc float3[MaxObstacles];
                int nObs = GatherObstacles(slot, avoidX[slot], avoidZ[slot], avoidHead, avoidNext, avoidRadius, avoidX, avoidZ, view.Period, view.Wrap != 0, obs);
                for (int f = 0; f < figures; f++)
                {
                    float2 off = SquadSlot(f, figures, id, spread[slot], settle, time, math.max(SquadRingReach, reachSlot)) * 1.25f;
                    float j = (id * 7 + f * 13) % 17 / 17f - 0.5f;
                    if (mortar && setup > 0f) off = math.lerp(off, CrewSpot(f), setup);
                    float slotYaw = TrailFacing(trailYaw, trailAt, slot, facing, time, math.max(0f, -off.y) / math.max(.04f, squadSpeed) * (1f - spread[slot]));
                    math.sincos(slotYaw, out float ssn, out float scs);
                    float ox = off.x * scs + off.y * ssn, oz = -off.x * ssn + off.y * scs;
                    float fx = x + ox, fz = z + oz;
                    int seed = id * 31 + f * 7;
                    float order = TraitB(seed, 12);
                    if (trench)
                    {
                        float along = (f - (figures - 1) * .5f) * math.min(.071f, 2f * (SquadRingReach - .03f) / math.max(1, figures - 1));
                        float wx = trenchX + trenchDirX * along, wz = trenchZ + trenchDirZ * along;
                        int wt = HexMath.TileAt(wx, wz, view.W, view.H, view.Wrap != 0);
                        if (view.TrenchNearest(wt, wx, wz, out float tsx, out float tsz, out _, out _, out _, out _) < .3f) { wx = tsx; wz = tsz; }
                        fx = math.lerp(fx, wx, trenchBlend);
                        fz = math.lerp(fz, wz, trenchBlend);
                        // trailer pass 3: up on the fire step at the front wall (as UnitRenderer.cs)
                        float onStep = trenchBlend * math.smoothstep(0f, 1f, trenchIn[slot]);
                        math.sincos(trenchFacing, out float stepS, out float stepC);
                        fx += stepS * FireStepOut * onStep; fz += stepC * FireStepOut * onStep;
                    }
                    int coverIndex = slot * MaxFigures + math.min(f, MaxFigures - 1);
                    if (chooseCover)
                    {
                        float bestScore = view.GroundHeight(fx, fz) - .003f, bestX = 0f, bestZ = 0f;
                        float turn = TraitB(seed, 15) * 1.5708f;
                        for (int c = 0; c < 4; c++)
                        {
                            float a = turn + c * 1.5708f;
                            float cdx = math.sin(a) * .085f, cdz = math.cos(a) * .085f;   // as AddSquad
                            float score = view.GroundHeight(fx + cdx, fz + cdz) + (cdx * threat.x + cdz * threat.y) * .03f;
                            if (score < bestScore) { bestScore = score; bestX = cdx; bestZ = cdz; }
                        }
                        coverDx[coverIndex] = bestX; coverDz[coverIndex] = bestZ;
                    }
                    float myCover = cover > 0f ? math.saturate(cover * 1.45f - order * .45f) : 0f;
                    float dashYaw = facing;
                    if (myCover > 0f)
                    {
                        float gx, gz;
                        if (armor >= 0)
                        {
                            float lateral = (f - (figures - 1) * .5f) * .04f + j * .015f;
                            float back = .17f + TraitB(seed, 13) * .05f;
                            gx = r.TankX - threat.x * back + across.x * lateral;
                            gz = r.TankZ - threat.y * back + across.y * lateral;
                        }
                        else { gx = fx + coverDx[coverIndex]; gz = fz + coverDz[coverIndex]; }
                        if ((gx - fx) * (gx - fx) + (gz - fz) * (gz - fz) > 1e-6f) dashYaw = math.atan2(gx - fx, gz - fz);
                        float blend = math.smoothstep(0f, 1f, myCover);
                        fx = math.lerp(fx, gx, blend); fz = math.lerp(fz, gz, blend);
                    }
                    {
                        float rx = fx - x, rz = fz - z, r2 = rx * rx + rz * rz;
                        if (r2 > reachSlot * reachSlot) { float k = reachSlot / math.sqrt(r2); fx = x + rx * k; fz = z + rz * k; }
                        // as AddSquad: round a vehicle or another squad in his way
                        if (nObs > 0 && trenchBlend < .5f) { float ax = fx - x, az = fz - z; AvoidObstacles(ref ax, ref az, obs, nObs, seed); fx = x + ax; fz = z + az; }
                    }
                    // FollowFigure
                    int i = slot * MaxFigures + f;
                    float loco, run, lean, gaitPhase;
                    {
                        float leg = .467f * WorldScale.Soldier;
                        float t0 = TraitB(seed, 20), t1 = TraitB(seed, 21), t2 = TraitB(seed, 22), t3 = TraitB(seed, 23);
                        float lag = .04f + .16f * t3;   // motion pass: wider, so the file stretches and closes up man by man
                        float lox = fx - x - sqvx * lag, loz = fz - z - sqvz * lag;
                        float pvx = figVx[i], pvz = figVz[i];
                        if (f >= known)
                        {
                            relX[i] = lox; relZ[i] = loz; relVx[i] = relVz[i] = 0;
                            figVx[i] = pvx = sqvx; figVz[i] = pvz = sqvz;
                            float r0 = math.sqrt(sqvx * sqvx + sqvz * sqvz) / leg;
                            figHead[i] = float.NaN;
                            figTurn[i] = 0; figGait[i] = t1 * Tau; figRig[i] = t0 * Tau; figLean[i] = 0; figKneel[i] = 0;
                            figClip[i] = -1; figStance[i] = -1; figTrans[i] = -1; figFadeAt[i] = -10f;
                            figLoco[i] = math.smoothstep(.3f, 1.4f, r0);
                            figRun[i] = math.smoothstep(3.5f, 9f, r0);
                        }
                        else
                        {
                            float sdt = math.min(dt, .05f);
                            float w = 3.2f + 4.6f * t2;   // as FollowFigure
                            relVx[i] += (w * w * (lox - relX[i]) - 2f * w * relVx[i]) * sdt;
                            relVz[i] += (w * w * (loz - relZ[i]) - 2f * w * relVz[i]) * sdt;
                            float rv = relVx[i] * relVx[i] + relVz[i] * relVz[i];
                            if (rv > 1.44f) { float c = 1.2f / math.sqrt(rv); relVx[i] *= c; relVz[i] *= c; }
                            relX[i] += relVx[i] * sdt; relZ[i] += relVz[i] * sdt;
                            float ex = lox - relX[i], ez = loz - relZ[i];
                            if (ex * ex + ez * ez > .16f) { relX[i] = lox; relZ[i] = loz; relVx[i] = relVz[i] = 0; }
                        }
                        float rx = relX[i], rz = relZ[i], r2 = rx * rx + rz * rz;
                        if (r2 > reachSlot * reachSlot) { float k = reachSlot / math.sqrt(r2); rx *= k; rz *= k; }
                        // R40, as FollowFigure: planted or walking to his place, never sliding
                        float intended = PlantFigure(ref figPx[i], ref figPz[i], ref figWalk[i], f >= known, x + rx, z + rz, sqvx, sqvz, relVx[i], relVz[i],
                            figLoco[i], dt, leg, out float gvx, out float gvz);
                        fx = figPx[i]; fz = figPz[i];
                        float kSmooth = 1f - math.exp(-dt * 9f);
                        figVx[i] += (gvx - figVx[i]) * kSmooth;
                        figVz[i] += (gvz - figVz[i]) * kSmooth;
                        float spd = math.sqrt(figVx[i] * figVx[i] + figVz[i] * figVz[i]);
                        float rr = spd / leg;
                        float rWalk = math.max(rr, intended / leg);
                        figLoco[i] += (math.smoothstep(.3f, 1.4f, rWalk) - figLoco[i]) * (1f - math.exp(-dt * 6f));
                        figRun[i] += (math.smoothstep(3.5f, 9f, rWalk) - figRun[i]) * (1f - math.exp(-dt * 3f));
                        float strideLength = leg * math.clamp(1.15f + .16f * rr, 1.15f, 4.2f) * (.94f + .12f * t0);
                        if (dt > 0f)
                        {
                            figGait[i] = (figGait[i] + spd * dt / strideLength * Tau) % Tau;
                            figRig[i] = (figRig[i] + spd * dt / rigCycle * Tau) % (Tau * 256f);   // many turns: the gait clips scale it by their own lock (AddRigged), so a wrap at one turn would jump the frame
                        }
                        float accel = 0f;
                        if (dt > 0f && spd > 1e-4f) accel = ((figVx[i] - pvx) * figVx[i] + (figVz[i] - pvz) * figVz[i]) / (spd * dt);
                        figLean[i] += (math.clamp(accel * .05f, -.1f, .16f) - figLean[i]) * (1f - math.exp(-dt * 5f));
                        loco = figLoco[i]; run = figRun[i]; lean = figLean[i]; gaitPhase = figGait[i];
                    }
                    float fy = trench ? view.GroundHeight(fx, fz) : ground;
                    float drop = trench ? math.saturate(trenchIn[slot] * 1.5f - order * .5f) : 0f;
                    float stand = trench ? math.smoothstep(0f, 1f, drop) * trenchBlend : 0f;
                    bool hopping = trenchShift && drop > .02f && drop < .98f;
                    float hopLift = hopping ? math.sin(drop * math.PI) * .012f : 0f;
                    var foot = new float3(fx, trench ? fy + (.004f + FireStepLift) * stand + hopLift : math.max(fy, ground - 0.05f), fz);
                    float figureFacing = stand > .5f ? trenchFacing + j * .25f : facing + j * .20f + settle * (TraitB(seed, 44) - .5f) * 1.8f;
                    int pose = PoseAuto;
                    if (!moving)
                    {
                        if (hopping) pose = PoseHop;
                        else if (mortar && setup > .05f)
                        {
                            bool atTube = f == 0 || f == 2 || f == 1 && deploy < .98f;
                            pose = atTube ? PoseDeploy : PoseKneel;
                            if (atTube && (x - fx) * (x - fx) + (z - fz) * (z - fz) > 1e-6f) figureFacing = math.atan2(x - fx, z - fz);
                        }
                        else if (coverShift && myCover > .02f && myCover < .98f)
                        {
                            pose = PoseDash;
                            figureFacing = takingCover ? dashYaw : dashYaw + math.PI;
                        }
                        else if (myCover >= .98f) { pose = PoseKneel; figureFacing = threatYaw + j * .15f; }
                        else if (fighting && stand < .5f && TraitB(seed, 14) < .35f) pose = PoseKneel;
                        else if ((r.Bits & SqAssisting) != 0 && kind == Kind.Infantry) pose = PoseWork;
                    }
                    if (pose != PoseHop && pose != PoseDeploy && (posture != 0 || suppression >= 3))
                    {
                        // as AddSquad (UnitRenderer.Posture.cs): prone by drawn speed, per-man blast reactions
                        float poseTime = 0f;
                        pose = PostureReaction(pose, posture, suppression, moving, squadSpeed, time - postureAt[slot], order, seed, ref poseTime, out _);
                    }
                    // SteerFigure
                    float bank, kneelW;
                    {
                        bool free = pose == PoseAuto && !fighting && stand < .5f && !(mortar && setup > .05f);
                        bool kneel = pose == PoseKneel || pose == PoseDeploy;
                        float want = figureFacing;
                        float fvx = figVx[i], fvz = figVz[i];
                        float spd = math.sqrt(fvx * fvx + fvz * fvz);
                        float leg = .467f * WorldScale.Soldier;
                        if (free)
                        {
                            if (spd > leg * 1.6f) want = math.atan2(fvx, fvz);
                            else want += .2f * math.sin(time * .19f + TraitB(seed, 24) * Tau) * (1f - figLoco[i]);
                        }
                        if (math.isnan(figHead[i])) figHead[i] = want;
                        float delta = DeltaAngle(figHead[i], want);
                        float maxRate = math.lerp(3.2f, 7f, math.saturate(figLoco[i]));
                        figTurn[i] += (math.clamp(delta * 6f, -maxRate, maxRate) - figTurn[i]) * (1f - math.exp(-dt * 10f));
                        figHead[i] += figTurn[i] * dt;
                        if (figHead[i] > math.PI) figHead[i] -= Tau; else if (figHead[i] < -math.PI) figHead[i] += Tau;
                        figureFacing = figHead[i];
                        bank = math.clamp(figTurn[i] * spd * .03f, -.15f, .15f);
                        figKneel[i] += ((kneel ? 1f : 0f) - figKneel[i]) * (1f - math.exp(-dt * 4f));
                        kneelW = figKneel[i];
                    }
                    // AddSimpleFigure
                    float heading = figureFacing + j * 0.1f;
                    {
                        float runL = run * loco;
                        float bob = loco * math.abs(math.sin(gaitPhase)) * math.lerp(.012f, .03f, runL) - (crouch ? 0f : kneelW * .15f);
                        var rot = math.mul(quaternion.RotateY(MapSpace.Yaw(heading)), quaternion.EulerZXY(.05f * loco + .14f * runL + lean + (crouch ? kneelW * .12f : 0f), 0, bank));
                        Emit(o, ref n, model, InstanceData.TRS(MapSpace.W(foot + new float3(0, bob * scale, 0)), rot, crouch ? new float3(scale, scale * (1f - .32f * kneelW), scale) : new float3(scale), r.Color));
                    }
                    // SimpleKit
                    int equipment = r.Equipment;
                    bool flamer = r.Torso == (int)Detail.Rifle && f < ((equipment >> KitFlameShift) & 3);   // R47: ManTorso
                    if ((equipment & (KitCamo | KitArmour | 64)) != 0 || flamer)
                    {
                        var at = MapSpace.W(foot);
                        var rot = quaternion.RotateY(MapSpace.Yaw(heading));
                        if (flamer)
                        {
                            Kit(o, ref n, at, rot, scale, new float3(0, .62f, -.17f), new float3(.3f, .34f, .16f), new float4(.13f, .14f, .13f, 0));
                            Kit(o, ref n, at, rot, scale, new float3(0, .7f, -.17f), new float3(.31f, .06f, .17f), new float4(.62f, .20f, .13f, 0));
                        }
                        if ((equipment & KitCamo) != 0)
                        {
                            Kit(o, ref n, at, rot, scale, new float3(0, .66f, -.05f), new float3(.40f, .34f, .36f), new float4(.23f, .33f, .15f, 0));
                            KitTurned(o, ref n, at, rot, scale, new float3(0, .95f, 0), quaternion.RotateY(.6f), new float3(.3f, .1f, .3f), new float4(.33f, .38f, .19f, 0));
                        }
                        else if ((equipment & KitArmour) != 0)
                            Kit(o, ref n, at, rot, scale, new float3(0, .62f, .02f), new float3(.34f, .24f, .32f), new float4(.30f, .33f, .21f, 0));
                        if ((equipment & 64) != 0 && r.Torso != (int)Detail.Engineer)
                            KitTurned(o, ref n, at, rot, scale, new float3(.04f, .68f, -.16f), quaternion.RotateZ(.55f), new float3(.07f, .62f, .07f), new float4(.30f, .33f, .24f, 0));
                    }
                }
                outCount[index] = n;
            }
        }
    }
}
