using System;
using System.Collections.Generic;
using SE.Core.World;
using SE.Runtime.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/squadjob (2026-12-25, user: middle zoom past 30 FPS): the rigged squads (AddSquad level 2 and AddRigged, every man
    /// a place, a spring, a heading, a clip with its crossfade, the team overlay, his contact shadow and worn kit) were the
    /// largest main-thread cost left at the operational and tactical zooms (9.5-11 ms at middle, 18 ms at tactical, Mono).
    /// PassTwo now pushes one <see cref="RigSquad"/> record per rigged squad and a parallel Burst <see cref="RigJob"/> runs
    /// the same code for each (the same per-slot and per-man state arrays, so a squad moving between this path and the
    /// managed one carries on seamlessly). A Burst sort splits the output by batch and by the shadow cut, and each part lands
    /// with one <see cref="InstanceBatch.AppendRange"/>. The time slicing of distant squads (UnitRenderer.Slicing.cs) is kept:
    /// a sliced squad's output is kept with its slice and replayed (moved with the squad) by the same job on the frames between.
    ///
    /// Squads that need managed state stay on the managed path, built exactly as before: while a body cam is shown (its man,
    /// the close figures round its lens, squad-mates at the lens), squads near the orbit camera's close-figure range, squads
    /// with flame troopers (the wand positions), roles without a baked rig (the procedural figure) and -perf-legacy posture
    /// captures. The job mirrors AddSquad (level 2), FollowFigure, SteerFigure, FigureBlocked, AddRigged, WeaponRaise,
    /// PlaceRigged, AddTeamGear, FigureContactShadow, RiggedKit and the barracks kit: a change there must be mirrored here.
    /// Per-man traits are hashed with a double sine, which is what the managed Trait computes (math.sin(float) runs
    /// System.Math.Sin), so each man keeps his height, build and look. Legacy: -perf-legacy rigjob.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        // ------------------------------------------------------------------ records
        struct RigSquad
        {
            public int Slot, Id, Kind, Role, Equipment, Alive, DeployHint, Posture, Suppression, Armor, Bits, Gap, Out, OutMax, Replay;
            public float X, Z, Ground, Facing, ShotAge, TankX, TankZ, RingReach, Dt, FrameDt;
            public float2 Threat;
            public float4 Body;
            public float3 Team, Offset;
            // fb/infantryanim: the last hit's loss, and dug in: how far in, the dig centre (drawn frame), heading, depth, age, level
            public float HitAmt, DigW, DigCx, DigCz, DigYaw, DigDepth, DigAge;
            public int DigLevel;
        }

        /// <summary>A sliced squad's kept output, replayed by the job (pinned for its duration).</summary>
        unsafe struct RigSrc { public InstanceData* Data; public byte* Target; public int Count; }

        struct RigClip { public int Start, Count, Resolved, Loop; public float Fps; }
        struct FootB { public float X, Z, Yaw; public int Type; }
        struct FootType { public int RectStart, RectCount; public float Radius; }
        struct WallP { public float Cx, Cz, Radius, Angle, Half; }

        const int RgMoving = 1, RgFighting = 2, RgUnderFire = 4, RgAssisting = 8, RgCheer = 16, RgReload = 32, RgContact = 64;
        // output targets: the rig body batches (role), their team overlays (9 + role), contact shadows, kit plates, the mortar tube
        const int RgTeam0 = 9, RgContactT = 18, RgPlateT = 19, RgMortarT = 20, RgTargets = 21;

        RigSquad[] rigRecs = new RigSquad[0];
        RigSrc[] rigSrcs = new RigSrc[0];
        UnitSlice[] rigSliceOf = new UnitSlice[0];
        int rigCount, rigOutTotal;
        bool rigOn;
        NativeArray<InstanceData> rigOut, rigSorted;
        NativeArray<byte> rigOutTarget, rigCut;
        NativeArray<int> rigOutCount, rigStart, rigBCount;
        NativeArray<float3> rigMin, rigMax;
        NativeArray<float> rigScale;
        NativeArray<RigClip> rigClips;
        readonly InstanceBatch[] rigTargets = new InstanceBatch[RgTargets];
        readonly GcPins rigPins = new GcPins();
        unsafe TerrainView* rigView;
        int rigTeamMask;
        bool rigTraitChecked;
        /// <summary>Diagnostics (the stress scene's "SCALE sub" line): rigged squads built by the job / replayed by it / built managed this frame.</summary>
        public static int LastRigJob, LastRigReplay, LastRigManaged;
        int rigManaged;

        // FigureBlocked's inputs, flattened for the job (rebuilt with the footprints, or when the city footprints grow)
        NativeArray<int> footStartN, footCountN;
        NativeArray<FootB> footBN;
        NativeArray<FootType> footTypeN;
        NativeArray<Cities.FootRect> footRectN;
        NativeArray<WallP> wallN;
        int footTiles, footBCount, footRectCount, wallCount;
        int footBuiltRevision = int.MinValue, footBuiltEpoch = int.MinValue;
        long footBuiltSig = -1;
        readonly Dictionary<string, int> footTypeIndex = new Dictionary<string, int>();
        readonly List<FootType> footTypeList = new List<FootType>();
        readonly List<Cities.FootRect> footRectList = new List<Cities.FootRect>();

        bool RigJobAvailable => emitting && !PerfFlags.LegacyRigJob && !LegacyPosture;

        unsafe void BeginRig(in TerrainView view)
        {
            rigCount = 0; rigOutTotal = 0; rigManaged = 0;
            rigOn = RigJobAvailable && PovUnit <= 0;   // a body cam: every squad managed (its man, the close figures at its lens)
            if (!rigOn) return;
            if (!rigClips.IsCreated)
            {
                rigClips = new NativeArray<RigClip>(rigs.Length * SoldierRig.ClipCount, Allocator.Persistent);
                for (int r = 0; r < rigs.Length; r++)
                {
                    var rig = rigs[r];
                    if (rig == null) continue;
                    for (int c = 0; c < SoldierRig.ClipCount; c++)
                    {
                        var info = rig.Clips[c];
                        rigClips[r * SoldierRig.ClipCount + c] = new RigClip
                        {
                            Start = info.Start, Count = info.Count, Fps = info.Fps, Loop = info.Loop ? 1 : 0, Resolved = (int)rig.Resolve((SoldierRig.Clip)c),
                        };
                    }
                }
                rigTeamMask = 0;
                for (int r = 0; r < rigs.Length; r++)
                {
                    rigTargets[r] = soldiers[r];
                    rigTargets[RgTeam0 + r] = soldierTeam[r];
                    if (soldierTeam[r] != null) rigTeamMask |= 1 << r;
                }
                rigTargets[RgPlateT] = batches[(int)Model.Plate];
                rigTargets[RgMortarT] = details[(int)Detail.Mortar];
            }
            if (ContactOn) EnsureContactShadows();
            rigTargets[RgContactT] = contactShadows;
            RigFootprints(view);
        }

        /// <summary>A rigged squad's build can go to the job (see the class notes for what stays managed).</summary>
        bool RigJobFor(int slot, int id, float3 p, int equipment)
        {
            if (!rigOn) return false;
            int flameMen = torsoOf[slot] == Detail.Rifle ? (equipment >> KitFlameShift) & 3 : 0;
            if (flameMen > 0 || RigFor(torsoOf[slot], out _) == null) return false;
            if (OrbitRange > 0f)
            {
                // the orbit camera's close figures: a squad whose men could stand inside its range is built managed
                var w = MapSpace.W(p);
                float dx = w.x - OrbitEye.x, dy = w.y - OrbitEye.y, dz = w.z - OrbitEye.z, reach = OrbitRange + .6f;
                if (dx * dx + dy * dy + dz * dz < reach * reach) return false;
            }
            return true;
        }

        static int RigKitMax(int equipment)
        {
            int n = 0;
            if ((equipment & KitArmour) != 0) n += 1 + 3;
            if ((equipment & KitCamo) != 0) n += 10;
            if ((equipment & 32) != 0) n += 2;
            if ((equipment & KitDig) != 0) n += 2;
            if ((equipment & 64) != 0) n += 1;
            return n;
        }

        ref RigSquad NextRig()
        {
            if (rigCount == rigRecs.Length)
            {
                int n = Math.Max(64, rigRecs.Length * 2);
                Array.Resize(ref rigRecs, n); Array.Resize(ref rigSrcs, n); Array.Resize(ref rigSliceOf, n);
            }
            rigSliceOf[rigCount] = null;
            rigSrcs[rigCount] = default;
            return ref rigRecs[rigCount++];
        }

        /// <summary>The job-built squad in slot <paramref name="slot"/> replayed from its last build (true), as SliceReplay.</summary>
        bool RigSliceReplay(int slot, int id, float3 mapPoint, int key, int every)
        {
            if (every <= 1) return false;
            if (slices.Length <= slot) Array.Resize(ref slices, Math.Max(slot + 1, slices.Length * 2));
            var c = slices[slot] ??= new UnitSlice();
            if (!c.Rig || c.RigCount < 0 || c.Id != id || c.Key != key || frameNo - c.Frame >= every || frameNo < c.Frame) return false;
            ref var q = ref NextRig();
            q = default;
            q.Slot = slot; q.Replay = 1; q.Offset = MapSpace.W(mapPoint) - c.At;
            q.Out = rigOutTotal; q.OutMax = c.RigCount; rigOutTotal += c.RigCount;
            rigSliceOf[rigCount - 1] = c;
            return true;
        }

        /// <summary>
        /// Queue a rigged squad for the job (AddSquad's arguments; level 2). <paramref name="every"/>: its slice beat
        /// (UnitRenderer.Slicing.cs); a sliced build is kept with the slice for replay.
        /// </summary>
        void PushRig(int slot, int id, Kind kind, float3 p, float facing, bool moving, bool fighting, float time, float dt, float shotAge, float4 body,
            float x, float z, int equipment, bool assisting, bool underFire, float2 threat, int deployHint, int alive, int posture, int suppression, int every, in TerrainView view)
        {
            UnitSlice slice = null;
            float sliceDt = -1f;
            if (every > 1 && slot < slices.Length && slices[slot] != null)
            {
                // BeginSliceRecord without the recorder (the job's output is kept instead)
                var c = slices[slot];
                bool fresh = c.Id != id || frameNo - c.Frame > 4 || frameNo < c.Frame;
                if (!fresh) sliceDt = math.clamp(frameTime - c.Time, 0f, .25f);
                c.Id = id;
                c.Frame = fresh ? frameNo - (slot % every) : frameNo;
                c.Time = frameTime;
                c.Rec.Clear(); c.PrimCount = 0; c.TrackCount = 0;
                c.Rig = true; c.RigCount = -1;   // filled after the job
                c.At = MapSpace.W(p); c.Key = alive;
                slice = c;
            }
            ref var q = ref NextRig();
            q.Replay = 0;
            q.Slot = slot; q.Id = id; q.Kind = (int)kind; RigFor(torsoOf[slot], out q.Role);
            q.Equipment = equipment; q.Alive = alive; q.DeployHint = deployHint; q.Posture = posture; q.Suppression = suppression;
            int armor = coverArmor[slot];
            q.Armor = armor;
            if (armor >= 0) { q.TankX = x + HexMath.DxWrap(px[slot], px[armor], view.Period, view.Wrap != 0); q.TankZ = pz[armor]; }
            else { q.TankX = q.TankZ = 0f; }
            bool cheer = cheerCount > 0 && CheersAt(x, z, ownerOfRig, time);
            bool reload = shotCounts.TryGetValue(id, out int shots) && shots > 0 && shots % 8 == 0;
            q.Bits = (moving ? RgMoving : 0) | (fighting ? RgFighting : 0) | (underFire ? RgUnderFire : 0) | (assisting ? RgAssisting : 0)
                | (cheer ? RgCheer : 0) | (reload ? RgReload : 0) | (ContactOn && contactShadows != null ? RgContact : 0);
            q.Gap = slice != null ? 4 : 1;
            q.X = x; q.Z = z; q.Ground = p.y; q.Facing = facing; q.ShotAge = shotAge; q.RingReach = RingReach(slot);
            q.Dt = sliceDt >= 0f ? sliceDt : dt;
            q.FrameDt = sliceDt >= 0f ? sliceDt : frameDt;
            q.Threat = threat; q.Body = body; q.Team = figureTeam; q.Offset = default;
            // fb/infantryanim (UnitRenderer.InfantryAnim.cs)
            q.HitAmt = slot < hitAmt.Length ? hitAmt[slot] : 0f;
            q.DigW = !moving && slot < digW.Length ? digW[slot] : 0f; q.DigLevel = q.DigW > 0f ? digLevel[slot] : 0;
            if (q.DigW > 0f)
            {
                q.DigCx = x + HexMath.DxWrap(px[slot], digX[slot], view.Period, view.Wrap != 0); q.DigCz = z + digZ[slot] - pz[slot];
                q.DigYaw = digYaw[slot]; q.DigDepth = digLevel[slot] >= 2 ? DigDepth2 : DigDepth1; q.DigAge = time - digAt[slot];
            }
            else { q.DigCx = q.DigCz = q.DigYaw = q.DigDepth = 0f; q.DigAge = 1e6f; }
            int full = Math.Max(1, Math.Min(MaxFigures, (int)menMax[slot]));
            q.OutMax = full * (3 + RigKitMax(equipment | DebugKit)) + 2;
            q.Out = rigOutTotal; rigOutTotal += q.OutMax;
            rigSliceOf[rigCount - 1] = slice;
        }

        // the owner of the unit being pushed (CheersAt), set by PassTwo
        int ownerOfRig;

        /// <summary>FigureBlocked's footprints, wall arcs and their types as native arrays (rebuilt only when they change).</summary>
        void RigFootprints(in TerrainView view)
        {
            // the recorded city footprints only grow (CityRenderer.Footprints.cs RecordFootprint): their sizes are the signature
            long sig = Cities.CityRenderer.Footprints.Count * 1000003L;
            foreach (var pair in Cities.CityRenderer.Footprints) sig += pair.Value.Count;
            int tiles = view.W * view.H;
            if (footBuiltRevision == footprintRevision && footBuiltEpoch == footprintEpoch && footBuiltSig == sig && footTiles == tiles) return;
            footBuiltRevision = footprintRevision; footBuiltEpoch = footprintEpoch; footBuiltSig = sig; footTiles = tiles;
            EnsureNative(ref footStartN, Math.Max(1, tiles)); EnsureNative(ref footCountN, Math.Max(1, tiles));
            for (int i = 0; i < tiles; i++) footCountN[i] = 0;
            footTypeIndex.Clear(); footTypeList.Clear(); footRectList.Clear();
            int nb = 0;
            foreach (var list in footprints.Values) nb += list.Count;
            EnsureNative(ref footBN, Math.Max(1, nb));
            footBCount = 0;
            foreach (var pair in footprints)
            {
                if (pair.Key < 0 || pair.Key >= tiles) continue;
                footStartN[pair.Key] = footBCount;
                footCountN[pair.Key] = pair.Value.Count;
                foreach (var b in pair.Value)
                {
                    if (!footTypeIndex.TryGetValue(b.Type ?? "", out int ti))
                    {
                        ti = footTypeList.Count;
                        footTypeIndex[b.Type ?? ""] = ti;
                        var t = new FootType { RectStart = footRectList.Count, RectCount = -1, Radius = b.Type == "motor_works" ? .58f : b.Type == "town" ? .53f * Cities.CityRenderer.HqScale : .46f };
                        if (b.Type != null && Cities.CityRenderer.Footprints.TryGetValue(b.Type, out var rects))
                        {
                            t.RectCount = rects.Count;
                            footRectList.AddRange(rects);
                        }
                        footTypeList.Add(t);
                    }
                    footBN[footBCount++] = new FootB { X = b.X, Z = b.Z, Yaw = b.HasYaw ? b.Yaw : 0f, Type = ti };
                }
            }
            EnsureNative(ref footTypeN, Math.Max(1, footTypeList.Count));
            for (int i = 0; i < footTypeList.Count; i++) footTypeN[i] = footTypeList[i];
            footRectCount = footRectList.Count;
            EnsureNative(ref footRectN, Math.Max(1, footRectCount));
            for (int i = 0; i < footRectCount; i++) footRectN[i] = footRectList[i];
            wallCount = wallPieces.Count;
            EnsureNative(ref wallN, Math.Max(1, wallCount));
            for (int i = 0; i < wallCount; i++)
            {
                var w = wallPieces[i];
                wallN[i] = new WallP { Cx = w.WallCx, Cz = w.WallCz, Radius = w.WallRadius, Angle = w.WallAngle, Half = w.WallHalf };
            }
        }

        unsafe TerrainView* RigBoxView(in TerrainView view)
        {
            if (rigView == null) rigView = (TerrainView*)UnsafeUtility.Malloc(UnsafeUtility.SizeOf<TerrainView>(), 16, Allocator.Persistent);
            *rigView = view;
            rigView->RidgeCache = null; rigView->RidgeFilled = null;
            return rigView;
        }

        /// <summary>Schedule the job over this frame's records (completed by <see cref="FinishRig"/>).</summary>
        unsafe JobHandle ScheduleRig(in TerrainView view, float time)
        {
            LastRigJob = LastRigReplay = 0; LastRigManaged = rigManaged;
            if (!rigOn || rigCount == 0) return default;
            if (!rigTraitChecked) { rigTraitChecked = true; CheckRigTraits(); }
            for (int i = 0; i < rigCount; i++) if (rigRecs[i].Replay != 0) LastRigReplay++; else LastRigJob++;
            EnsureNative(ref rigOut, Math.Max(1, rigOutTotal));
            EnsureNative(ref rigOutTarget, Math.Max(1, rigOutTotal));
            EnsureNative(ref rigOutCount, Math.Max(1, rigCount));
            // figRaise is grown lazily by WeaponRaise: give the job the whole range
            int figN = figClip.Length;
            if (figRaise.Length < figN) { Array.Resize(ref figRaise, figN); Array.Resize(ref figRaiseFrame, figN); }
            // the replay sources: each sliced squad's kept output
            for (int i = 0; i < rigCount; i++)
            {
                if (rigRecs[i].Replay == 0) continue;
                var c = rigSliceOf[i];
                rigSrcs[i] = new RigSrc { Data = rigPins.Pin(c.RigData), Target = rigPins.Pin(c.RigTarget), Count = c.RigCount };
            }
            float contactAlpha = ContactStrength * .8f * contactFade;
            var job = new RigJob
            {
                viewPtr = RigBoxView(view), rec = rigPins.Pin(rigRecs), src = rigPins.Pin(rigSrcs),
                outData = (InstanceData*)rigOut.GetUnsafePtr(), outTarget = (byte*)rigOutTarget.GetUnsafePtr(), outCount = (int*)rigOutCount.GetUnsafePtr(),
                clips = (RigClip*)rigClips.GetUnsafeReadOnlyPtr(),
                menMax = rigPins.Pin(menMax), stillFor = rigPins.Pin(stillFor), spread = rigPins.Pin(spread), trenchIn = rigPins.Pin(trenchIn),
                deployState = rigPins.Pin(deployState), coverBlend = rigPins.Pin(coverBlend), coverDx = rigPins.Pin(coverDx), coverDz = rigPins.Pin(coverDz),
                sqX = rigPins.Pin(sqX), sqZ = rigPins.Pin(sqZ), sqVx = rigPins.Pin(sqVx), sqVz = rigPins.Pin(sqVz), hitAt = rigPins.Pin(hitAt),
                figFrame = rigPins.Pin(figFrame), figKnown = rigPins.Pin(figKnown), postureSeen = rigPins.Pin(postureSeen), postureAt = rigPins.Pin(postureAt),
                trailYaw = rigPins.Pin(trailYaw), trailAt = rigPins.Pin(trailAt),
                avoidHead = rigPins.Pin(avoidHead), avoidNext = rigPins.Pin(avoidNext), avoidRadius = rigPins.Pin(avoidRadius), avoidX = rigPins.Pin(avoidX), avoidZ = rigPins.Pin(avoidZ),
                relX = rigPins.Pin(relX), relZ = rigPins.Pin(relZ), relVx = rigPins.Pin(relVx), relVz = rigPins.Pin(relVz),
                figVx = rigPins.Pin(figVx), figVz = rigPins.Pin(figVz), figHead = rigPins.Pin(figHead), figTurn = rigPins.Pin(figTurn),
                figGait = rigPins.Pin(figGait), figRig = rigPins.Pin(figRig), figLoco = rigPins.Pin(figLoco), figRun = rigPins.Pin(figRun),
                figKneel = rigPins.Pin(figKneel), figLean = rigPins.Pin(figLean), figPx = rigPins.Pin(figPx), figPz = rigPins.Pin(figPz), figWalk = rigPins.Pin(figWalk),
                figClip = rigPins.Pin(figClip), figStance = rigPins.Pin(figStance), figTrans = rigPins.Pin(figTrans),
                figFadeAt = rigPins.Pin(figFadeAt), figFrom = rigPins.Pin(figFrom), figLast = rigPins.Pin(figLast), figTransAt = rigPins.Pin(figTransAt),
                figRaise = rigPins.Pin(figRaise), figRaiseFrame = rigPins.Pin(figRaiseFrame),
                figHitSeen = rigPins.Pin(figHitSeen), figFlinchAt = rigPins.Pin(figFlinchAt), figFlinchW = rigPins.Pin(figFlinchW), figFadeLen = rigPins.Pin(figFadeLen),
                footStart = (int*)footStartN.GetUnsafeReadOnlyPtr(), footCount = (int*)footCountN.GetUnsafeReadOnlyPtr(), footTiles = footTiles,
                footB = (FootB*)footBN.GetUnsafeReadOnlyPtr(), footType = (FootType*)footTypeN.GetUnsafeReadOnlyPtr(),
                footRect = (Cities.FootRect*)footRectN.GetUnsafeReadOnlyPtr(), walls = (WallP*)wallN.GetUnsafeReadOnlyPtr(), wallCount = wallCount,
                blockers = footprints.Count > 0 || wallPieces.Count > 0 || view.ServerRocks != 0,
                frameNo = frameNo, time = time, clock = Time.time, contactAlpha = contactAlpha, debugKit = DebugKit, teamMask = rigTeamMask,
                animOn = !PerfFlags.OffInfantryAnim,
            };
            return job.ScheduleParallel(rigCount, 2, default);
        }

        /// <summary>Complete the job, split its output by batch and shadow cut, append it, and keep the sliced squads' output.</summary>
        unsafe void FinishRig(JobHandle handle)
        {
            if (!rigOn || rigCount == 0) { rigCount = 0; return; }
            try
            {
                EnsureNative(ref rigSorted, Math.Max(1, rigOutTotal));
                const int Buckets = RgTargets * 2;
                EnsureNative(ref rigStart, Buckets); EnsureNative(ref rigBCount, Buckets);
                EnsureNative(ref rigMin, Buckets); EnsureNative(ref rigMax, Buckets); EnsureNative(ref rigScale, Buckets);
                EnsureNative(ref rigCut, RgTargets);
                for (int t = 0; t < RgTargets; t++)
                {
                    var b = rigTargets[t];
                    rigCut[t] = (byte)(b != null && b.ShadowCut != null && b.Shadows != ShadowCastingMode.Off ? 1 : 0);
                }
                var so = new RigSortJob
                {
                    rec = rigPins.Pin(rigRecs), recCount = rigCount,
                    outData = (InstanceData*)rigOut.GetUnsafePtr(), outTarget = (byte*)rigOutTarget.GetUnsafePtr(), outCount = (int*)rigOutCount.GetUnsafePtr(),
                    targetCut = (byte*)rigCut.GetUnsafePtr(), cutOn = shadowCut.Enabled, eye = shadowCut.Eye, radiusSq = shadowCut.RadiusSq,
                    sorted = (InstanceData*)rigSorted.GetUnsafePtr(), start = (int*)rigStart.GetUnsafePtr(), count = (int*)rigBCount.GetUnsafePtr(),
                    min = (float3*)rigMin.GetUnsafePtr(), max = (float3*)rigMax.GetUnsafePtr(), scale = (float*)rigScale.GetUnsafePtr(), buckets = Buckets,
                };
                so.Schedule(handle).Complete();
            }
            finally { rigPins.Release(); }
            for (int b = 0; b < RgTargets * 2; b++)
            {
                int n = rigBCount[b];
                if (n == 0) continue;
                var batch = rigTargets[b >> 1];
                if (batch == null) continue;
                if ((b & 1) != 0) batch = batch.FarHalf();
                if (b >> 1 == RgContactT) n = Math.Min(n, ContactShadowCapacity - batch.Count);   // FigureContactShadow's cap
                if (n > 0) batch.AppendRange(rigSorted, rigStart[b], n, rigMin[b], rigMax[b], rigScale[b]);
            }
            // keep the sliced squads' builds for their replays
            for (int i = 0; i < rigCount; i++)
            {
                var c = rigSliceOf[i];
                if (c == null || rigRecs[i].Replay != 0) continue;
                int n = rigOutCount[i];
                if (c.RigData == null || c.RigData.Length < n) { int m = Math.Max(16, n); c.RigData = new InstanceData[m]; c.RigTarget = new byte[m]; }
                if (n > 0)
                {
                    NativeArray<InstanceData>.Copy(rigOut, rigRecs[i].Out, c.RigData, 0, n);
                    NativeArray<byte>.Copy(rigOutTarget, rigRecs[i].Out, c.RigTarget, 0, n);
                }
                c.RigCount = n;
            }
            for (int i = 0; i < rigCount; i++) rigSliceOf[i] = null;
            rigCount = 0;
        }

        /// <summary>Once: the job's trait hash against the managed one (a man's height, build and look depend on it exactly).</summary>
        unsafe void CheckRigTraits()
        {
            const int N = 65536;
            var got = new NativeArray<float>(N * 5, Allocator.TempJob);
            new TraitCheckJob { output = (float*)got.GetUnsafePtr() }.Schedule(N, 256).Complete();
            int bad = 0, old = 0, bins = 0, binsF = 0, binsD = 0;
            for (int i = 0; i < N; i++)
            {
                int seed = i * 37 + 11;
                if (got[i * 2] != Trait(seed, 1)) bad++;
                if (got[i * 2 + 1] != TraitS(seed, 40)) bad++;
                // the pre-squadjob managed expression (math.sin(float)): must equal what Trait computes now
                if (math.frac(math.sin(seed * 12.9898f + 1 * 78.233f) * 43758.5453f) != Trait(seed, 1)) old++;
                if (math.frac(math.sin(seed * 12.9898f + 40 * 78.233f) * 43758.5453f) != TraitS(seed, 40)) old++;
                // the per-man look bin (AddRigged's height-to-build snap, as written there)
                float height = .95f + Trait(seed, 1) * .11f, build = .96f + Trait(seed, 2) * .09f;
                if ((int)got[N * 2 + i] != (int)math.floor(height / build * 2000f)) bins++;
                if ((int)got[N * 3 + i] != (int)math.floor(height / build * 2000f)) binsF++;
                if ((int)got[N * 4 + i] != (int)math.floor(height / build * 2000f)) binsD++;
            }
            got.Dispose();
            Debug.Log($"SQUADJOB trait check: {bad} of {N * 2} Burst hashes differ from the managed ones; {old} managed hashes differ from the old expression; {bins} of {N} look bins differ (float quotient: {binsF}, all double: {binsD})");
        }

        void DisposeRig()
        {
            unsafe { if (rigView != null) { UnsafeUtility.Free(rigView, Allocator.Persistent); rigView = null; } }
            if (rigOut.IsCreated) rigOut.Dispose();
            if (rigSorted.IsCreated) rigSorted.Dispose();
            if (rigOutTarget.IsCreated) rigOutTarget.Dispose();
            if (rigCut.IsCreated) rigCut.Dispose();
            if (rigOutCount.IsCreated) rigOutCount.Dispose();
            if (rigStart.IsCreated) rigStart.Dispose();
            if (rigBCount.IsCreated) rigBCount.Dispose();
            if (rigMin.IsCreated) rigMin.Dispose();
            if (rigMax.IsCreated) rigMax.Dispose();
            if (rigScale.IsCreated) rigScale.Dispose();
            if (rigClips.IsCreated) rigClips.Dispose();
            if (footStartN.IsCreated) footStartN.Dispose();
            if (footCountN.IsCreated) footCountN.Dispose();
            if (footBN.IsCreated) footBN.Dispose();
            if (footTypeN.IsCreated) footTypeN.Dispose();
            if (footRectN.IsCreated) footRectN.Dispose();
            if (wallN.IsCreated) wallN.Dispose();
        }

        // ------------------------------------------------------------------ jobs
        /// <summary>
        /// The managed Trait exactly, in Burst too. On the player's Mono, float arithmetic runs at double precision and is
        /// rounded to float where it is stored (the old expression's sine argument: rounded once, from the double sum), and
        /// math.sin(float) is System.Math.Sin of that float widened to double. Burst rounds every float operation, which moved
        /// the argument by an ulp on a quarter of the seeds (a different man), so the argument is summed in double here.
        /// </summary>
        static float TraitD(int seed, int k) => math.frac((float)math.sin((double)(float)((double)seed * 12.9898f + (double)k * 78.233f)) * 43758.5453f);

        /// <summary>AddRigged's per-man look bin, floor(height / build x 2000) (the shader reads his seed from it), with the
        /// quotient at Mono's double precision.</summary>
        static float LookBin(int seed)
        {
            float height = .95f + TraitD(seed, 1) * .11f, build = .96f + TraitD(seed, 2) * .09f;
            return (float)math.floor((double)height / build * 2000.0);
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        unsafe struct TraitCheckJob : IJobParallelFor
        {
            [NativeDisableUnsafePtrRestriction] public float* output;
            const int N2 = 65536 * 2;
            public void Execute(int i)
            {
                int seed = i * 37 + 11;
                output[i * 2] = TraitD(seed, 1);
                output[i * 2 + 1] = TraitD(seed, 40);
                output[N2 + i] = LookBin(seed);
                float height = .95f + TraitD(seed, 1) * .11f, build = .96f + TraitD(seed, 2) * .09f;
                output[N2 + 65536 + i] = math.floor(height / build * 2000f);
                double hd = (double).95f + (double)TraitD(seed, 1) * (double).11f, bd = (double).96f + (double)TraitD(seed, 2) * (double).09f;
                output[N2 + 2 * 65536 + i] = (float)math.floor(hd / bd * 2000.0);
            }
        }

        [BurstCompile]
        unsafe struct RigSortJob : IJob
        {
            [NativeDisableUnsafePtrRestriction] public RigSquad* rec;
            [NativeDisableUnsafePtrRestriction] public InstanceData* outData, sorted;
            [NativeDisableUnsafePtrRestriction] public byte* outTarget, targetCut;
            [NativeDisableUnsafePtrRestriction] public int* outCount, start, count;
            [NativeDisableUnsafePtrRestriction] public float3* min, max;
            [NativeDisableUnsafePtrRestriction] public float* scale;
            public int recCount, buckets;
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

            public void Execute()
            {
                for (int b = 0; b < buckets; b++) { count[b] = 0; min[b] = new float3(float.MaxValue); max[b] = new float3(float.MinValue); scale[b] = 0f; }
                for (int q = 0; q < recCount; q++)
                {
                    int o = rec[q].Out, n = outCount[q];
                    for (int k = 0; k < n; k++) count[Bucket(outTarget[o + k], outData[o + k])]++;
                }
                int run = 0;
                for (int b = 0; b < buckets; b++) { start[b] = run; run += count[b]; count[b] = 0; }
                for (int q = 0; q < recCount; q++)
                {
                    int o = rec[q].Out, n = outCount[q];
                    for (int k = 0; k < n; k++)
                    {
                        var d = outData[o + k];
                        int b = Bucket(outTarget[o + k], d);
                        sorted[start[b] + count[b]++] = d;
                        var t = new float3(d.Row0.w, d.Row1.w, d.Row2.w);
                        min[b] = math.min(min[b], t); max[b] = math.max(max[b], t);
                        float s = math.lengthsq(d.Row0.xyz) + math.lengthsq(d.Row1.xyz) + math.lengthsq(d.Row2.xyz);
                        if (s > scale[b]) scale[b] = s;
                    }
                }
            }
        }

        /// <summary>
        /// AddSquad's rigged path (level 2) for one squad record per index, or a sliced squad's replay. Mirrors UnitRenderer.cs
        /// AddSquad / AddRigged and the helpers named in the class notes.
        /// </summary>
        [BurstCompile(FloatMode = FloatMode.Strict)]
        unsafe struct RigJob : IJobFor
        {
            [NativeDisableUnsafePtrRestriction] public TerrainView* viewPtr;
            [NativeDisableUnsafePtrRestriction] public RigSquad* rec;
            [NativeDisableUnsafePtrRestriction] public RigSrc* src;
            [NativeDisableUnsafePtrRestriction] public InstanceData* outData;
            [NativeDisableUnsafePtrRestriction] public byte* outTarget;
            [NativeDisableUnsafePtrRestriction] public int* outCount;
            [NativeDisableUnsafePtrRestriction] public RigClip* clips;
            [NativeDisableUnsafePtrRestriction] public byte* menMax, figWalk;
            [NativeDisableUnsafePtrRestriction] public float* stillFor, spread, trenchIn, deployState, coverBlend, coverDx, coverDz, sqX, sqZ, sqVx, sqVz, hitAt, postureAt,
                trailYaw, trailAt, avoidRadius, avoidX, avoidZ;
            [NativeDisableUnsafePtrRestriction] public int* avoidHead, avoidNext, figFrame, figKnown, postureSeen, figClip, figStance, figTrans, figRaiseFrame;
            [NativeDisableUnsafePtrRestriction] public float* relX, relZ, relVx, relVz, figVx, figVz, figHead, figTurn, figGait, figRig, figLoco, figRun, figKneel, figLean,
                figPx, figPz, figFadeAt, figFrom, figLast, figTransAt, figRaise,
                figHitSeen, figFlinchAt, figFlinchW, figFadeLen;   // fb/infantryanim
            [NativeDisableUnsafePtrRestriction] public int* footStart, footCount;
            [NativeDisableUnsafePtrRestriction] public FootB* footB;
            [NativeDisableUnsafePtrRestriction] public FootType* footType;
            [NativeDisableUnsafePtrRestriction] public Cities.FootRect* footRect;
            [NativeDisableUnsafePtrRestriction] public WallP* walls;
            public int footTiles, wallCount, frameNo, debugKit, teamMask;
            public bool blockers, animOn;
            public float time, clock, contactAlpha;

            // ---------------------------------------------------------- Mathf, as the managed code calls it
            static float Clamp01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;
            static float Lerp(float a, float b, float t) => a + (b - a) * Clamp01(t);
            static float SmoothStep01(float t) { t = Clamp01(t); t = -2f * t * t * t + 3f * t * t; return t; }   // Mathf.SmoothStep(0, 1, t)
            static float InverseLerp(float a, float b, float v) => a != b ? Clamp01((v - a) / (b - a)) : 0f;
            static float MoveTowards(float c, float t, float maxDelta) => math.abs(t - c) <= maxDelta ? t : c + math.sign(t - c) * maxDelta;
            static float Repeat(float t, float length) => math.clamp(t - math.floor(t / length) * length, 0f, length);
            static float DeltaAngleDeg(float current, float target) { float d = Repeat(target - current, 360f); if (d > 180f) d -= 360f; return d; }
            const float Rad2Deg = 57.29578f, Deg2Rad = 0.0174532924f;

            // ---------------------------------------------------------- the rig's clip table (SoldierRig)
            RigClip ClipAt(int role, int clip) => clips[role * SoldierRig.ClipCount + clips[role * SoldierRig.ClipCount + clip].Resolved];
            bool Has(int role, int clip) => clips[role * SoldierRig.ClipCount + clip].Count > 0;
            int Resolve(int role, int clip) => clips[role * SoldierRig.ClipCount + clip].Resolved;
            float Duration(int role, int clip) { var c = ClipAt(role, clip); return c.Count > 0 && c.Fps > 0 ? c.Count / c.Fps : 0; }
            float Frame(int role, int clip, float seconds)
            {
                var c = ClipAt(role, clip);
                if (c.Count <= 0) return 0;
                float f = seconds * c.Fps;
                f = c.Loop != 0 ? Repeat(f, c.Count) : math.clamp(f, 0f, c.Count - 1.001f);
                return c.Start + f;
            }
            float Cycle(int role, int clip, float phase01)
            {
                var c = ClipAt(role, clip);
                if (c.Count <= 0) return 0;
                float p = c.Loop != 0 ? Repeat(phase01, 1f) : math.clamp(phase01, 0f, .999f);
                return c.Start + p * c.Count;
            }
            static float Travel(int clip) => clip switch
            {
                (int)SoldierRig.Clip.Walk => .6071f, (int)SoldierRig.Clip.WalkAim => .5f, (int)SoldierRig.Clip.Run => 1.3636f, (int)SoldierRig.Clip.Dash => 1.35f,
                (int)SoldierRig.Clip.Retreat => 2.7273f, (int)SoldierRig.Clip.Crawl => .28f,
                _ => 0f,
            };
            static float4 Blend(float3 tint, float frameA, float frameB, float w, bool upperOnly)
            {
                if (w <= .004f) return new float4(tint.x, tint.y, tint.z, 2f + frameA);
                int r = math.clamp((int)math.round(tint.x * 255f), 0, 255), g = math.clamp((int)math.round(tint.y * 255f), 0, 255),
                    b = math.clamp((int)math.round(tint.z * 255f), 0, 255);
                float packed = r * 65536 + g * 256 + b;
                float weight = Clamp01(w);
                return new float4(packed, -(2f + frameB), upperOnly ? 2f + weight : weight, 2f + frameA);
            }

            // ---------------------------------------------------------- output
            void Emit(int o, int max, ref int n, int target, in InstanceData d)
            {
                if (n >= max) return;
                outData[o + n] = d; outTarget[o + n] = (byte)target; n++;
            }

            // ---------------------------------------------------------- FigureBlocked
            bool Blocked(in TerrainView world, float x, float z)
            {
                bool wrap = world.Wrap != 0;
                int tile = HexMath.TileAt(x, z, world.W, world.H, wrap);
                if (tile < 0) return true;
                for (int i = 0; i < wallCount; i++)
                {
                    var w = walls[i];
                    float wx = HexMath.DxWrap(w.Cx, x, world.Period, wrap), wz = z - w.Cz;
                    float r = math.sqrt(wx * wx + wz * wz);
                    if (math.abs(r - w.Radius) > .1f) continue;
                    if (math.abs(DeltaAngleDeg(w.Angle * Rad2Deg, math.atan2(wx, wz) * Rad2Deg)) <= w.Half * Rad2Deg) return true;
                }
                for (int d = -1; d < 6; d++)
                {
                    int n = d < 0 ? tile : world.Nb[tile * 6 + d];
                    if (n >= 0 && world.ServerRocks != 0 && world.Rocks != null)
                        for (int s = 0; s < TerrainView.RockSlots; s++)
                        {
                            float* rk = world.Rocks + (n * TerrainView.RockSlots + s) * 4;
                            if (rk[2] <= 0) continue;
                            float rx = HexMath.DxWrap(rk[0], x, world.Period, wrap), rz = z - rk[1], rr = rk[2] * .85f + .018f;
                            if (rx * rx + rz * rz < rr * rr) return true;
                        }
                    if (n < 0 || n >= footTiles) continue;
                    int c = footCount[n];
                    for (int k = 0; k < c; k++)
                    {
                        var b = footB[footStart[n] + k];
                        var t = footType[b.Type];
                        if (t.RectCount >= 0)
                        {
                            // CityRenderer.InsideFootprint
                            if (t.RectCount == 0) continue;
                            float dx = HexMath.DxWrap(b.X, x, world.Period, wrap), dz = z - b.Z;
                            math.sincos(b.Yaw, out float sn, out float cs);
                            float lx = dx * cs - dz * sn, lz = dx * sn + dz * cs;
                            for (int q = 0; q < t.RectCount; q++)
                            {
                                var rr = footRect[t.RectStart + q];
                                math.sincos(rr.Yaw, out float rs, out float rc);
                                float ox = lx - rr.X, oz = lz - rr.Z;
                                float u = math.abs(ox * rc - oz * rs), v = math.abs(ox * rs + oz * rc);
                                if (u < rr.HalfW + .018f && v < rr.HalfD + .018f) return true;
                            }
                            continue;
                        }
                        float ddx = HexMath.DxWrap(x, b.X, world.Period, wrap), ddz = b.Z - z;
                        if (ddx * ddx + ddz * ddz < t.Radius * t.Radius) return true;
                    }
                }
                return false;
            }

            // ---------------------------------------------------------- Execute
            public void Execute(int index)
            {
                ref var r = ref rec[index];
                int o = r.Out, max = r.OutMax, n = 0;
                if (r.Replay != 0)
                {
                    var s = src[index];
                    for (int k = 0; k < s.Count; k++)
                    {
                        var d = s.Data[k];
                        d.Row0.w += r.Offset.x; d.Row1.w += r.Offset.y; d.Row2.w += r.Offset.z;
                        outData[o + k] = d; outTarget[o + k] = s.Target[k];
                    }
                    outCount[index] = s.Count;
                    return;
                }
                Squad(ref r, o, max, ref n);
                outCount[index] = n;
            }

            void Squad(ref RigSquad r, int o, int max, ref int n)
            {
                var view = *viewPtr;
                int slot = r.Slot, id = r.Id, role = r.Role;
                var kind = (Kind)r.Kind;
                bool moving = (r.Bits & RgMoving) != 0, fighting = (r.Bits & RgFighting) != 0, underFire = (r.Bits & RgUnderFire) != 0, assisting = (r.Bits & RgAssisting) != 0;
                float x = r.X, z = r.Z, facing = r.Facing, shotAge = r.ShotAge, dt = r.Dt;
                int posture = r.Posture, suppression = r.Suppression, equipment = r.Equipment;
                int full = math.max(1, math.min(MaxFigures, (int)menMax[slot]));
                int alive = math.max(1, math.min(full, r.Alive));
                int figures = full;
                float scale = kind == Kind.Exo ? WorldScale.Soldier * 1.20f : WorldScale.Soldier;
                spread[slot] = Lerp(spread[slot], fighting ? 1f : 0f, 1f - math.exp(-dt * 3.5f));
                // BeginFigures (figGap: the slice's)
                int known = figFrame[slot] <= frameNo && frameNo - figFrame[slot] <= r.Gap ? figKnown[slot] : 0;
                figFrame[slot] = frameNo; figKnown[slot] = figures;
                if (r.DigW >= 1f && known < figures) known = 0;   // fb/infantryanim: closing in on a dug-in squad, its men start in their holes
                if (posture != postureSeen[slot]) { postureSeen[slot] = posture; postureAt[slot] = time; }
                float rigCycle = RigCycleUnit * scale;
                // TryTrenchFrame
                float trenchX, trenchZ, trenchDirX, trenchDirZ, trenchFacing, trenchBlend = 0f;
                bool trench;
                {
                    int tile = HexMath.TileAt(x, z, view.W, view.H, view.Wrap != 0);
                    float distance = view.TrenchNearest(tile, x, z, out trenchX, out trenchZ, out trenchDirX, out trenchDirZ, out trenchFacing, out float depth);
                    if (distance >= .27f || depth < .05f) { trenchX = x; trenchZ = z; trench = false; }
                    else
                    {
                        trenchBlend = 1 - SmoothStep01(InverseLerp(.06f, .27f, distance));
                        trench = trenchBlend > 0;
                    }
                }
                bool still = !moving && stillFor[slot] > .3f;
                float trenchGoal = trench && !moving && trenchBlend > .5f ? 1f : 0f;
                float trenchBefore = trenchIn[slot];
                trenchIn[slot] = MoveTowards(trenchBefore, trenchGoal, dt * (trenchGoal > trenchBefore ? 1.1f : 2.2f));
                bool trenchShift = trenchIn[slot] != trenchBefore, climbingIn = trenchIn[slot] > trenchBefore;
                bool mortar = kind == Kind.Mortar;
                if (mortar)
                {
                    int hint = r.DeployHint;
                    bool wantDeploy = !moving && (hint > 0 || stillFor[slot] > .5f && (deployState[slot] > 0f || fighting || shotAge < 20f));
                    float rate = !wantDeploy ? 1.6f : hint == 2 ? 1.5f : hint == 1 ? 1f / 2.8f : 1f / 3.2f;
                    deployState[slot] = MoveTowards(deployState[slot], wantDeploy ? 1f : 0f, dt * rate);
                }
                float deploy = mortar ? deployState[slot] : 0f;
                float setup = SmoothStep01(deploy);
                float dugW = r.DigW;   // fb/infantryanim: dug in (AddSquad)
                bool canCover = still && underFire && trenchGoal < .5f && !(mortar && deploy > .05f) && dugW < .5f;
                float coverBefore = coverBlend[slot];
                bool chooseCover = canCover && coverBefore <= 0f;
                coverBlend[slot] = MoveTowards(coverBefore, canCover ? 1f : 0f, dt * (canCover ? 1.1f : 1.8f));
                float cover = coverBlend[slot];
                bool coverShift = cover != coverBefore, takingCover = cover > coverBefore;
                int armor = r.Armor;
                float2 threat = r.Threat;
                var across = new float2(threat.y, -threat.x);
                float threatYaw = math.atan2(threat.x, threat.y);
                bool reloadCycle = (r.Bits & RgReload) != 0;
                float settle = moving || fighting ? 0f : math.smoothstep(.6f, 2.5f, stillFor[slot]);
                float squadSpeed = math.sqrt(sqVx[slot] * sqVx[slot] + sqVz[slot] * sqVz[slot]);
                float squadReach = SquadReach(r.RingReach, spread[slot], cover);
                TrailStep(trailYaw, trailAt, slot, facing, time, known == 0);
                float3* obs = stackalloc float3[MaxObstacles];
                int nObs = GatherObstacles(slot, sqX[slot], sqZ[slot], avoidHead, avoidNext, avoidRadius, avoidX, avoidZ, view.Period, view.Wrap != 0, obs);
                for (int f = 0; f < figures; f++)
                {
                    if (alive < full && Fallen(f, id, full, alive)) continue;
                    float2 off = SquadSlot(f, figures, id, spread[slot], settle, time, math.max(SquadRingReach, squadReach));
                    float j = (id * 7 + f * 13) % 17 / 17f - 0.5f;
                    if (mortar && setup > 0f) off = math.lerp(off, CrewSpot(f), setup);
                    float slotYaw = TrailFacing(trailYaw, trailAt, slot, facing, time, math.max(0f, -off.y) / math.max(.04f, squadSpeed) * (1f - spread[slot]));
                    math.sincos(slotYaw, out float ssn, out float scs);
                    float ox = off.x * scs + off.y * ssn, oz = -off.x * ssn + off.y * scs;
                    float fx = x + ox, fz = z + oz;
                    int seed = id * 31 + f * 7;
                    float order = TraitD(seed, 12);
                    if (trench)
                    {
                        float along = (f - (figures - 1) * .5f) * math.min(.071f, 2f * (SquadRingReach - .03f) / math.max(1, figures - 1));
                        float wx = trenchX + trenchDirX * along, wz = trenchZ + trenchDirZ * along;
                        int wt = HexMath.TileAt(wx, wz, view.W, view.H, view.Wrap != 0);
                        if (view.TrenchNearest(wt, wx, wz, out float tsx, out float tsz, out _, out _, out _, out _) < .3f) { wx = tsx; wz = tsz; }
                        fx = Lerp(fx, wx, trenchBlend);
                        fz = Lerp(fz, wz, trenchBlend);
                        float onStep = trenchBlend * SmoothStep01(trenchIn[slot]);
                        math.sincos(trenchFacing, out float stepS, out float stepC);
                        fx += stepS * FireStepOut * onStep; fz += stepC * FireStepOut * onStep;
                    }
                    int coverIndex = slot * MaxFigures + math.min(f, MaxFigures - 1);
                    if (chooseCover)
                    {
                        float bestScore = view.GroundHeight(fx, fz) - .003f, bestX = 0f, bestZ = 0f;
                        float turn = TraitD(seed, 15) * 1.5708f;
                        for (int c = 0; c < 4; c++)
                        {
                            float a = turn + c * 1.5708f;
                            float cdx = math.sin(a) * .085f, cdz = math.cos(a) * .085f;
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
                            float back = .17f + TraitD(seed, 13) * .05f;
                            gx = r.TankX - threat.x * back + across.x * lateral;
                            gz = r.TankZ - threat.y * back + across.y * lateral;
                        }
                        else { gx = fx + coverDx[coverIndex]; gz = fz + coverDz[coverIndex]; }
                        if ((gx - fx) * (gx - fx) + (gz - fz) * (gz - fz) > 1e-6f) dashYaw = math.atan2(gx - fx, gz - fz);
                        float blend = SmoothStep01(myCover);
                        fx = Lerp(fx, gx, blend); fz = Lerp(fz, gz, blend);
                    }
                    float2 hole = default;
                    float holeW = 0f;
                    if (dugW > 0f && trenchBlend < .5f && !(mortar && setup > .05f))
                    {
                        hole = DugHole(r.DigCx, r.DigCz, r.DigYaw, f, figures, id);
                        holeW = math.smoothstep(0f, 1f, math.saturate(dugW * 1.5f - order * .5f));
                        fx = math.lerp(fx, hole.x, holeW); fz = math.lerp(fz, hole.y, holeW);
                    }
                    if (blockers)
                        for (int attempt = 0; attempt < 6 && Blocked(view, fx, fz); attempt++)
                        {
                            if (attempt < 4) { fx = math.lerp(fx, x, .45f); fz = math.lerp(fz, z, .45f); }
                            else { float side = (f % 2 == 0 ? 1 : -1) * .05f; fx += math.cos(facing) * side; fz -= math.sin(facing) * side; }
                        }
                    {
                        float rx = fx - x, rz = fz - z, r2 = rx * rx + rz * rz, reach = holeW > 0f ? math.lerp(squadReach, math.max(squadReach, DugReach), holeW) : squadReach;
                        if (r2 > reach * reach) { float k = reach / math.sqrt(r2); fx = x + rx * k; fz = z + rz * k; }
                        if (nObs > 0 && trenchBlend < .5f) { float ax = fx - x, az = fz - z; AvoidObstacles(ref ax, ref az, obs, nObs, seed); fx = x + ax; fz = z + az; }
                    }
                    // FollowFigure
                    int i = slot * MaxFigures + f;
                    float rigStride, rigPhase;
                    {
                        float vx = sqVx[slot], vz = sqVz[slot];
                        float leg = .467f * WorldScale.Soldier;
                        float t0 = TraitD(seed, 20), t1 = TraitD(seed, 21), t2 = TraitD(seed, 22), t3 = TraitD(seed, 23);
                        float lag = .04f + .16f * t3;
                        float lox = fx - x - vx * lag, loz = fz - z - vz * lag;
                        float pvx = figVx[i], pvz = figVz[i];
                        if (f >= known)
                        {
                            relX[i] = lox; relZ[i] = loz; relVx[i] = relVz[i] = 0;
                            figVx[i] = pvx = vx; figVz[i] = pvz = vz;
                            float r0 = math.sqrt(vx * vx + vz * vz) / leg;
                            figHead[i] = float.NaN;
                            figTurn[i] = 0; figGait[i] = t1 * Tau; figRig[i] = t0 * Tau; figLean[i] = 0; figKneel[i] = 0;
                            figClip[i] = -1; figStance[i] = -1; figTrans[i] = -1; figFadeAt[i] = -10f;
                            figLoco[i] = math.smoothstep(.3f, 1.4f, r0);
                            figRun[i] = math.smoothstep(3.5f, 9f, r0);
                        }
                        else
                        {
                            float w = 3.2f + 4.6f * t2;
                            float left = r.Gap > 1 ? math.min(dt, .25f) : math.min(dt, .05f);
                            do
                            {
                                float sdt = math.min(left, .05f);
                                left -= sdt;
                                relVx[i] += (w * w * (lox - relX[i]) - 2f * w * relVx[i]) * sdt;
                                relVz[i] += (w * w * (loz - relZ[i]) - 2f * w * relVz[i]) * sdt;
                                float rv = relVx[i] * relVx[i] + relVz[i] * relVz[i];
                                if (rv > 1.44f) { float c = 1.2f / math.sqrt(rv); relVx[i] *= c; relVz[i] *= c; }
                                relX[i] += relVx[i] * sdt; relZ[i] += relVz[i] * sdt;
                            } while (left > 1e-4f);
                            float ex = lox - relX[i], ez = loz - relZ[i];
                            if (ex * ex + ez * ez > .16f) { relX[i] = lox; relZ[i] = loz; relVx[i] = relVz[i] = 0; }
                        }
                        float rx = relX[i], rz = relZ[i], r2 = rx * rx + rz * rz;
                        float followReach = holeW > 0f ? math.lerp(squadReach, math.max(squadReach, DugReach), holeW) : squadReach;   // fb/infantryanim: out to his hole
                        if (r2 > followReach * followReach) { float k = followReach / math.sqrt(r2); rx *= k; rz *= k; }
                        float intended = PlantFigure(ref figPx[i], ref figPz[i], ref figWalk[i], f >= known, x + rx, z + rz, vx, vz, relVx[i], relVz[i],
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
                            figRig[i] = (figRig[i] + spd * dt / rigCycle * Tau) % (Tau * 256f);
                        }
                        rigStride = figLoco[i] * (intended > 0f ? 1f : math.saturate(spd / .11f));
                        rigPhase = figRig[i];
                        float accel = 0f;
                        if (dt > 0f && spd > 1e-4f) accel = ((figVx[i] - pvx) * figVx[i] + (figVz[i] - pvz) * figVz[i]) / (spd * dt);
                        figLean[i] += (math.clamp(accel * .05f, -.1f, .16f) - figLean[i]) * (1f - math.exp(-dt * 5f));
                    }
                    float fy = view.GroundHeight(fx, fz);
                    float sunk = holeW > 0f ? r.DigDepth * holeW * math.saturate(1.4f - math.distance(new float2(fx, fz), hole) / .012f) : 0f;
                    float drop = trench ? math.saturate(trenchIn[slot] * 1.5f - order * .5f) : 0f;
                    float stand = trench ? SmoothStep01(drop) * trenchBlend : 0f;
                    bool hopping = trenchShift && drop > .02f && drop < .98f;
                    float hopLift = hopping ? math.sin(drop * math.PI) * .012f : 0f;
                    var foot = new float3(fx, trench ? fy + (.004f + FireStepLift) * stand + hopLift : math.max(fy, r.Ground - 0.05f) - sunk, fz);
                    float figureFacing = stand > .5f ? trenchFacing + j * .25f : facing + j * .20f + settle * (TraitD(seed, 44) - .5f) * 1.8f;
                    if (holeW > .5f && stand < .5f) figureFacing = r.DigYaw + j * .3f;
                    int pose = PoseAuto;
                    float poseTime = 0f;
                    if (!moving)
                    {
                        if (hopping) { pose = PoseHop; poseTime = climbingIn ? drop : 1f - drop; }
                        else if (mortar && setup > .05f)
                        {
                            bool atTube = f == 0 || f == 2 || f == 1 && deploy < .98f;
                            pose = atTube ? PoseDeploy : PoseKneel;
                            if (atTube && (x - fx) * (x - fx) + (z - fz) * (z - fz) > 1e-6f) figureFacing = math.atan2(x - fx, z - fz);
                        }
                        else if (coverShift && myCover > .02f && myCover < .98f)
                        {
                            pose = PoseDash; poseTime = time * 1.45f + order;
                            figureFacing = takingCover ? dashYaw : dashYaw + math.PI;
                        }
                        else if (myCover >= .98f) { pose = PoseKneel; figureFacing = threatYaw + j * .15f; }
                        else if (fighting && stand < .5f && TraitD(seed, 14) < .35f) pose = PoseKneel;
                        else if (assisting && kind == Kind.Infantry) pose = PoseWork;
                        else if (holeW > .9f && r.DigLevel > 0 && r.DigAge < 4.5f + order * 2.5f) pose = PoseWork;
                    }
                    float hitAge = time - hitAt[slot];
                    bool blasted = false;
                    if (pose != PoseHop && pose != PoseDeploy && (posture != 0 || suppression >= 3))
                    {
                        int before = pose;
                        pose = PostureReaction(pose, posture, suppression, moving, squadSpeed, time - postureAt[slot], order, seed, ref poseTime, out float flinch);
                        if (pose == PoseDash && before != PoseDash) poseTime = time * 1.45f + order;
                        if (flinch >= 0f && flinch < hitAge) { hitAge = flinch; blasted = true; }
                    }
                    float hitW = -1f;
                    if (animOn) hitAge = FlinchStep(ref figHitSeen[slot * MaxFigures + f], ref figFlinchAt[slot * MaxFigures + f], ref figFlinchW[slot * MaxFigures + f], time, hitAge, r.HitAmt, blasted, seed, TraitD(seed, 24), out hitW);
                    // SteerFigure
                    {
                        bool free = pose == PoseAuto && !fighting && stand < .5f && !(mortar && setup > .05f) && holeW < .5f;
                        bool kneel = pose == PoseKneel || pose == PoseDeploy;
                        float want = figureFacing;
                        float fvx = figVx[i], fvz = figVz[i];
                        float spd = math.sqrt(fvx * fvx + fvz * fvz);
                        float leg = .467f * WorldScale.Soldier;
                        if (free)
                        {
                            if (spd > leg * 1.6f) want = math.atan2(fvx, fvz);
                            else want += .2f * math.sin(time * .19f + TraitD(seed, 24) * Tau) * (1f - figLoco[i]);
                        }
                        if (math.isnan(figHead[i])) figHead[i] = want;
                        float delta = DeltaAngleDeg(figHead[i] * Rad2Deg, want * Rad2Deg) * Deg2Rad;
                        float maxRate = Lerp(3.2f, 7f, figLoco[i]);
                        figTurn[i] += (math.clamp(delta * 6f, -maxRate, maxRate) - figTurn[i]) * (1f - math.exp(-dt * 10f));
                        figHead[i] += figTurn[i] * dt;
                        if (figHead[i] > math.PI) figHead[i] -= Tau; else if (figHead[i] < -math.PI) figHead[i] += Tau;
                        figKneel[i] += ((kneel ? 1f : 0f) - figKneel[i]) * (1f - math.exp(-dt * 4f));
                        figureFacing = figHead[i];
                    }
                    if (stand < .5f && (r.Bits & RgContact) != 0)   // FigureContactShadow
                    {
                        float cr = scale * .42f;
                        Emit(o, max, ref n, RgContactT, InstanceData.TRS(MapSpace.W(foot + new float3(0, .003f, 0)), 0f, new float3(cr, 1f, cr), new float4(0, 0, 0, contactAlpha)));
                    }
                    Rigged(ref r, o, max, ref n, role, foot, figureFacing, scale, rigStride, math.max(spread[slot], stand * .6f), rigPhase, shotAge, seed, equipment,
                        pose, poseTime, i, reloadCycle, hitAge, view, hitW);
                    if (mortar && f == 0 && setup < .15f)
                    {
                        var carry = quaternion.RotateY(MapSpace.Yaw(figureFacing));
                        var slung = MapSpace.W(foot) + math.rotate(carry, new float3(.045f, .6f, -.14f) * scale);
                        Emit(o, max, ref n, RgPlateT, InstanceData.TRS(slung, math.mul(carry, quaternion.RotateX(-.32f)), new float3(.075f, .76f, .075f) * scale, new float4(.18f, .19f, .17f, 0)));
                    }
                }
                if (mortar && setup > .15f)
                {
                    float raise = SmoothStep01(InverseLerp(.35f, .9f, deploy));
                    float kick = deploy > .98f && shotAge >= 0f && shotAge < .4f ? math.exp(-shotAge * 12f) * (1f - math.exp(-shotAge * 90f)) * .006f : 0f;
                    var tube = quaternion.EulerZXY((1f - raise) * 1.3f, MapSpace.Yaw(facing), (1f - raise) * .25f);
                    float baseY = view.GroundHeight(x, z);
                    Emit(o, max, ref n, RgMortarT, InstanceData.TRS(MapSpace.W(new float3(x, baseY - kick, z)), tube, new float3(.09f * Lerp(.9f, 1f, raise)), r.Body));
                }
            }

            /// <summary>AddRigged (and WeaponRaise, PlaceRigged's batch path, AddTeamGear, RiggedKit, the barracks kit).</summary>
            void Rigged(ref RigSquad r, int o, int max, ref int n, int role, float3 foot, float facing, float scale, float stride, float aim, float phase, float shotAge,
                int seed, int equipment, int pose, float poseTime, int fig, bool reloadCycle, float hitAge, in TerrainView groundView, float hitW)
            {
                equipment |= debugKit;
                float height = .95f + TraitD(seed, 1) * .11f, build = .96f + TraitD(seed, 2) * .09f;
                height = build * ((LookBin(seed) + .5f) / 2000f);
                float reaction = TraitD(seed, 4) * .22f;
                float cycle = phase / (2 * math.PI);
                float now = clock + TraitD(seed, 5) * 40f;
                float frame, layer = -1f;
                int key;
                float look = 0;
                float kitDrop = 0f, kitForward = 0f, kitLean = 0f;
                bool kit = true;
                int stance = pose == PoseKneel || pose == PoseDeploy || pose == PoseWork || pose == PoseCower ? 1
                    : pose == PoseProne || pose == PoseCrawl || pose == PoseDive ? 2 : 0;
                int trans;
                float transRate = animOn ? TransitionRate(seed) : 1f, transAge;   // fb/infantryanim (AddRigged)
                {
                    if (figStance[fig] < 0) figStance[fig] = stance;
                    else if (figStance[fig] != stance)
                    {
                        figTrans[fig] = TransitionClip(figStance[fig], stance, pose, animOn && Has(role, (int)SoldierRig.Clip.KneelToProne) && Has(role, (int)SoldierRig.Clip.ProneToKneel));
                        figTransAt[fig] = clock; figStance[fig] = stance;
                    }
                    trans = figTrans[fig];
                    transAge = (clock - figTransAt[fig]) * transRate;
                    if (trans >= 0 && transAge >= Duration(role, trans)) trans = figTrans[fig] = -1;
                }
                bool engaged = aim > .25f || shotAge < 2.5f;
                // WeaponRaise
                float raise;
                {
                    if (figRaiseFrame[fig] < frameNo - 3 || figClip[fig] < 0) figRaise[fig] = engaged ? 1f : 0f;
                    else if (figRaiseFrame[fig] != frameNo) figRaise[fig] = MoveTowards(figRaise[fig], engaged ? 1f : 0f, r.FrameDt / (engaged ? .35f : .6f));
                    figRaiseFrame[fig] = frameNo;
                    raise = figRaise[fig];
                }
                const int CFire = (int)SoldierRig.Clip.Fire;
                bool firing = aim > .25f && raise >= .97f && shotAge >= reaction && shotAge < reaction + Duration(role, CFire);
                float lowReady = -1f;
                float reloadAt = reaction + .35f;
                bool reloading = reloadCycle && shotAge >= reloadAt;
                if (trans >= 0)
                {
                    frame = Frame(role, trans, transAge);
                    key = 100 + trans;
                    kit = stance != 2 && trans != (int)SoldierRig.Clip.FromProne && trans != (int)SoldierRig.Clip.ProneToKneel;
                }
                else switch (pose)
                {
                    case PoseDash:
                        frame = Cycle(role, (int)SoldierRig.Clip.Dash, stride > .08f ? Locked(role, (int)SoldierRig.Clip.Dash, cycle, build) : poseTime); key = (int)SoldierRig.Clip.Dash;
                        break;
                    case PoseRetreat:
                        frame = Cycle(role, (int)SoldierRig.Clip.Retreat, Locked(role, (int)SoldierRig.Clip.Retreat, cycle, build)); key = (int)SoldierRig.Clip.Retreat;
                        break;
                    case PoseHop:
                        frame = Frame(role, (int)SoldierRig.Clip.Hop, poseTime * Duration(role, (int)SoldierRig.Clip.Hop)); key = (int)SoldierRig.Clip.Hop;
                        break;
                    case PoseKneel:
                    {
                        int c = Stance(role, (int)SoldierRig.Clip.Kneel, (int)SoldierRig.Clip.KneelFire, (int)SoldierRig.Clip.KneelReload, firing, reloading, shotAge, reloadAt);
                        frame = c == (int)SoldierRig.Clip.Kneel ? Frame(role, c, now * (.8f + TraitD(seed, 6) * .4f)) : Frame(role, c, shotAge - (c == (int)SoldierRig.Clip.KneelFire ? reaction : reloadAt));
                        key = c;
                        if (Has(role, (int)SoldierRig.Clip.Kneel)) { kitDrop = .19f; kitLean = .1f; }
                        if (Has(role, (int)SoldierRig.Clip.FlinchKneel)) { kitDrop = .235f; kitForward = -.035f; }
                        look = math.sin(now * .3f) * .04f;
                        break;
                    }
                    case PoseProne:
                    case PoseDive:
                    {
                        if (pose == PoseDive && poseTime < Duration(role, (int)SoldierRig.Clip.Dive)) { frame = Frame(role, (int)SoldierRig.Clip.Dive, poseTime); key = (int)SoldierRig.Clip.Dive; kit = false; break; }
                        int c = Stance(role, (int)SoldierRig.Clip.Prone, (int)SoldierRig.Clip.ProneFire, (int)SoldierRig.Clip.ProneReload, firing, reloading, shotAge, reloadAt);
                        frame = c == (int)SoldierRig.Clip.Prone ? Frame(role, c, now * (.8f + TraitD(seed, 6) * .4f)) : Frame(role, c, shotAge - (c == (int)SoldierRig.Clip.ProneFire ? reaction : reloadAt));
                        key = c; kit = !Has(role, (int)SoldierRig.Clip.Prone);
                        break;
                    }
                    case PoseCrawl:
                        frame = Cycle(role, (int)SoldierRig.Clip.Crawl, Locked(role, (int)SoldierRig.Clip.Crawl, cycle, build)); key = (int)SoldierRig.Clip.Crawl; kit = !Has(role, (int)SoldierRig.Clip.Crawl);
                        break;
                    case PoseCower:
                        frame = Frame(role, (int)SoldierRig.Clip.Cower, now * (.9f + TraitD(seed, 6) * .2f)); key = (int)SoldierRig.Clip.Cower;
                        if (Has(role, (int)SoldierRig.Clip.Cower)) { kitDrop = .24f; kitForward = .05f; kitLean = .65f; }
                        break;
                    case PoseWork:
                        frame = Frame(role, (int)SoldierRig.Clip.Work, now * (.9f + TraitD(seed, 6) * .25f)); key = (int)SoldierRig.Clip.Work;
                        if (Has(role, (int)SoldierRig.Clip.Work)) { kitDrop = .19f; kitForward = .04f; kitLean = .45f; }
                        if (Has(role, (int)SoldierRig.Clip.FlinchKneel)) { kitDrop = .235f; kitForward = -.01f; }
                        break;
                    case PoseDeploy:
                        frame = Frame(role, (int)SoldierRig.Clip.Deploy, now * (.9f + TraitD(seed, 6) * .2f)); key = (int)SoldierRig.Clip.Deploy;
                        if (Has(role, (int)SoldierRig.Clip.Deploy)) { kitDrop = .21f; kitForward = .04f; kitLean = .5f; }
                        if (Has(role, (int)SoldierRig.Clip.FlinchKneel)) { kitDrop = .235f; kitForward = -.01f; }
                        break;
                    default:
                        if (stride > .08f)
                        {
                            bool advance = aim > .25f && stride <= WalkRunSwitch && Has(role, (int)SoldierRig.Clip.WalkAim);
                            int gaitClip = stride > WalkRunSwitch ? (int)SoldierRig.Clip.Run : advance ? (int)SoldierRig.Clip.WalkAim : (int)SoldierRig.Clip.Walk;
                            frame = Cycle(role, gaitClip, Locked(role, gaitClip, cycle, build)); key = gaitClip;
                            if (advance && firing) layer = Frame(role, CFire, shotAge - reaction);
                        }
                        else if (aim > .25f || raise > .03f)
                        {
                            int c = Stance(role, (int)SoldierRig.Clip.Aim, CFire, (int)SoldierRig.Clip.Reload, firing, reloading, shotAge, reloadAt);
                            if (raise < .97f) { c = (int)SoldierRig.Clip.Aim; lowReady = Frame(role, (int)SoldierRig.Clip.Idle, now * (.85f + TraitD(seed, 8) * .3f)); }
                            frame = c == (int)SoldierRig.Clip.Aim ? Frame(role, c, now * (.8f + TraitD(seed, 6) * .4f)) : Frame(role, c, shotAge - (c == CFire ? reaction : reloadAt));
                            key = c;
                            if (c == (int)SoldierRig.Clip.Aim) look = math.sin(now * .35f) * .05f;
                        }
                        else
                        {
                            float span = 9f + 6f * TraitD(seed, 16);
                            float pick = TraitD(seed * 7 + (int)(now / span), 17);
                            int c = pick < .6f ? (int)SoldierRig.Clip.Idle : pick < .8f ? (int)SoldierRig.Clip.IdleLook : (int)SoldierRig.Clip.IdleCheck;
                            if ((r.Bits & RgCheer) != 0 && Has(role, (int)SoldierRig.Clip.Cheer) && TraitD(seed, 21) < .85f)
                            {
                                frame = Frame(role, (int)SoldierRig.Clip.Cheer, now * (.9f + TraitD(seed, 22) * .25f) + TraitD(seed, 23) * 3f);
                                key = (int)SoldierRig.Clip.Cheer; look = 0f;
                                break;
                            }
                            frame = Frame(role, c, now * (.85f + TraitD(seed, 8) * .3f));
                            key = Resolve(role, c);
                            look = math.sin(now * (.05f + TraitD(seed, 9) * .04f)) * .07f;
                        }
                        break;
                }
                const int CFlinch = (int)SoldierRig.Clip.Flinch;
                float layerW = 1f;
                if (hitW < 0f)
                {
                    if (layer < 0f && trans < 0 && pose != PoseDive && hitAge >= 0f && hitAge < Duration(role, CFlinch) && TraitD(seed, 18) < .65f && Has(role, CFlinch))
                        layer = Frame(role, CFlinch, hitAge);
                }
                else if (layer < 0f && trans < 0 && hitAge >= 0f && hitW > .01f && key != (int)SoldierRig.Clip.Cheer)
                {
                    int fc = FlinchClip(pose, stride > .08f, key, raise >= .5f, seed, figFlinchAt[fig], out float fscale);
                    if (fc >= 0 && Has(role, fc)) { layer = Frame(role, fc, hitAge); layerW = hitW * fscale; }
                }
                float frameB = 0f, weight = 0f;
                bool upper = false;
                {
                    if (figClip[fig] != key)
                    {
                        if (figClip[fig] >= 0) { figFrom[fig] = figLast[fig]; figFadeAt[fig] = clock; figFadeLen[fig] = animOn ? FadeLength(figClip[fig], key, seed) : .2f; } else figFadeAt[fig] = -10f;
                        figClip[fig] = key;
                    }
                    figLast[fig] = frame;
                    float fade = 1f - (clock - figFadeAt[fig]) / figFadeLen[fig];
                    if (fade > 0f) { frameB = figFrom[fig]; weight = fade * fade * (3f - 2f * fade); }
                }
                if (weight <= .004f && layer >= 0f) { frameB = layer; weight = layerW; upper = true; }
                if (weight <= .004f && lowReady >= 0f) { float w = 1f - raise; frameB = lowReady; weight = w * w * (3f - 2f * w); upper = true; }
                facing += look;
                var rot = quaternion.RotateY(MapSpace.Yaw(facing));
                float lie = stance == 2 && trans < 0 ? 1f : 0f, transT = 0f;
                if (trans >= 0)
                {
                    transT = math.saturate(transAge / math.max(.01f, Duration(role, trans)));
                    lie = TransitionLie(trans, stance, transT);
                }
                if (lie > 0f && groundView.IsValid) { rot = LieOnGround(groundView, foot, facing, scale * height, lie, false, out float lieY); foot.y = lieY; }
                else if (animOn && groundView.IsValid && (stance == 1 && trans < 0 || trans == (int)SoldierRig.Clip.ToKneel || trans == (int)SoldierRig.Clip.FromKneel))
                {
                    float kneelW = trans < 0 ? 1f : trans == (int)SoldierRig.Clip.ToKneel ? transT : 1f - transT;
                    rot = KneelOnGround(groundView, foot, facing, scale * height, kneelW, out float kneelY); foot.y = kneelY;
                }
                var at = MapSpace.W(foot);
                var scale3 = new float3(scale * build, scale * height, scale * build);
                var figure = InstanceData.TRS(at, rot, scale3, Blend(r.Body.xyz, frame, frameB, weight, upper));
                // PlaceRigged (the batch path: no body cam, outside the orbit camera's close range) and AddTeamGear
                Emit(o, max, ref n, role, figure);
                if ((teamMask & (1 << role)) != 0)
                {
                    var d = figure;
                    d.Color = Blend(r.Team, frame, frameB, weight, upper);
                    Emit(o, max, ref n, RgTeam0 + role, d);
                }
                if (!kit) return;
                if ((equipment & (KitArmour | KitCamo)) != 0) Kit(o, max, ref n, role, at, rot, scale * height, build, kitDrop, kitForward, kitLean, equipment, seed);
                if ((equipment & (32 | 64 | 128 | 256 | KitDig)) == 0) return;
                float s = scale * height;
                var kitTint = new float4(.20f, .22f, .17f, 0);
                var torsoRot = kitLean != 0f ? math.mul(rot, quaternion.RotateX(kitLean)) : rot;
                if ((equipment & 128) != 0)
                {
                    Emit(o, max, ref n, RgPlateT, InstanceData.TRS(P(at, rot, build, kitDrop, kitForward, s, 0, .705f, .118f), torsoRot, new float3(.17f, .085f, .028f) * s, kitTint));
                    for (int g = -1; g <= 1; g += 2)
                        Emit(o, max, ref n, RgPlateT, InstanceData.TRS(P(at, rot, build, kitDrop, kitForward, s, g * .158f, .735f, -.005f), math.mul(torsoRot, quaternion.RotateZ(-g * .38f)), new float3(.07f, .026f, .105f) * s, kitTint));
                }
                if ((equipment & 32) != 0)
                    for (int g = -1; g <= 1; g += 2)
                        Emit(o, max, ref n, RgPlateT, InstanceData.TRS(P(at, rot, build, kitDrop, kitForward, s, g * .07f, .515f, .118f), torsoRot, new float3(.036f, .046f, .036f) * s, new float4(.26f, .30f, .20f, 0)));
                if ((equipment & KitDig) != 0 && TraitD(seed, 11) < .7f)
                {
                    var spade = math.mul(torsoRot, quaternion.RotateZ(-.35f));
                    Emit(o, max, ref n, RgPlateT, InstanceData.TRS(P(at, rot, build, kitDrop, kitForward, s, -.05f, .64f, -.226f), spade, new float3(.026f, .3f, .026f) * s, new float4(.34f, .27f, .17f, 0)));
                    Emit(o, max, ref n, RgPlateT, InstanceData.TRS(P(at, rot, build, kitDrop, kitForward, s, -.1f, .5f, -.228f), spade, new float3(.085f, .1f, .018f) * s, new float4(.28f, .30f, .26f, 0)));
                }
                if ((equipment & 64) != 0 && (role == 0 || role == 2 || role == 3) && TraitD(seed, 10) < .5f)
                    Emit(o, max, ref n, RgPlateT, InstanceData.TRS(P(at, rot, build, kitDrop, kitForward, s, .03f, .69f, -.222f), math.mul(torsoRot, quaternion.RotateZ(.55f)), new float3(.048f, .56f, .048f) * s, new float4(.30f, .33f, .24f, 0)));
            }

            static float3 P(float3 at, quaternion rot, float build, float kitDrop, float kitForward, float s, float x, float y, float z)
                => at + math.rotate(rot, new float3(x * build, y - kitDrop, z * build + kitForward) * s);

            float Locked(int role, int clip, float cycle, float build)
            {
                float t = Travel(Resolve(role, clip));
                return t > 0f ? cycle * RigCycleUnit / (t * build) : cycle;
            }

            int Stance(int role, int hold, int fire, int reload, bool firing, bool reloading, float shotAge, float reloadAt)
            {
                if (firing) return fire;
                if (reloading && shotAge - reloadAt < Duration(role, reload)) return reload;
                return hold;
            }

            static float3 Ghillie(int i) => i switch
            {
                0 => new float3(-.13f, .755f, -.04f), 1 => new float3(.13f, .755f, -.04f), 2 => new float3(0, .70f, -.215f), 3 => new float3(0, .79f, -.1f),
                4 => new float3(-.075f, .60f, -.22f), 5 => new float3(.075f, .62f, -.22f), 6 => new float3(-.085f, .86f, -.06f), 7 => new float3(.085f, .855f, -.065f),
                8 => new float3(-.165f, .62f, -.02f), _ => new float3(.165f, .63f, -.02f),
            };
            static float4 LeafColor(int i) => i switch
            {
                0 => new float4(.24f, .27f, .16f, 0), 1 => new float4(.30f, .31f, .19f, 0), 2 => new float4(.33f, .29f, .20f, 0), _ => new float4(.20f, .23f, .14f, 0),
            };

            /// <summary>RiggedKit (UnitRenderer.UpgradeKit.cs).</summary>
            void Kit(int o, int max, ref int n, int role, float3 at, quaternion rot, float s, float build, float kitDrop, float kitForward, float kitLean, int equipment, int seed)
            {
                var torsoRot = kitLean != 0f ? math.mul(rot, quaternion.RotateX(kitLean)) : rot;
                if ((equipment & KitArmour) != 0 && role == (int)Detail.Engineer - (int)Detail.Rifle)
                {
                    var helmet = at + math.rotate(rot, new float3(0, .955f - kitDrop, kitForward) * s);
                    Emit(o, max, ref n, RgPlateT, InstanceData.TRS(helmet, torsoRot, new float3(.19f, .065f, .21f) * s, new float4(.30f, .33f, .21f, 0)));
                }
                if ((equipment & KitCamo) != 0)
                {
                    int t = (equipment >> 24) & 3;
                    int count = 4 + 2 * (t == 0 ? 1 : t);
                    for (int i = 0; i < count && i < 10; i++)
                    {
                        var g = Ghillie(i);
                        var p = at + math.rotate(rot, new float3(g.x * build, g.y - kitDrop, g.z * build + kitForward) * s);
                        var turn = math.mul(torsoRot, quaternion.EulerZXY(TraitD(seed, 30 + i) * .8f - .4f, TraitD(seed, 40 + i) * 3f, TraitD(seed, 50 + i) * .6f - .3f));
                        Emit(o, max, ref n, RgPlateT, InstanceData.TRS(p, turn, new float3(.07f, .02f, .085f) * s, LeafColor((seed + i) & 3)));
                    }
                }
            }
        }
    }
}
