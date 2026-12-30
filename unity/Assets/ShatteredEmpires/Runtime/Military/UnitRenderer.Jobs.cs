using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.Units;
using SE.Core.World;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;

namespace SE.Runtime.Military
{
    /// <summary>
    /// Client phase 3 (client-perf): pass 1 of <see cref="UnitRenderer.Update"/> as a Burst job. Pass 1 runs for every unit
    /// on the map, on screen or not (turrets aim at other units' positions, squads keep their spring state), so at 8,000
    /// units it was the one per-unit loop that did not shrink with culling. The job does the common case: a ground unit
    /// already known last frame, with continuous motion in the snapshots: its interpolated position (the same arithmetic
    /// as UnitStore.Position), speed, wheel / tread / gait phases, the infantry squad spring (TrackFoot) and the
    /// stand-still timer. New slots, aircraft, units sliding out of a door, and any slot without continuous motion run the
    /// managed <see cref="Pass1Slot"/> as before. The job reads the managed arrays in place (pinned for its duration).
    /// Legacy: -perf-legacy unitjobs.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        byte[] jobMode = new byte[0];
        readonly List<int> emergingScratch = new List<int>();

        const byte ModeSkip = 0, ModeJob = 1, ModeMain = 2;

        /// <summary>fb/farfps (diagnostics): pass 1's parts this frame in ms: the managed pre-pass, the Burst job, the hand-back
        /// pass, and the fallen men (SquadLosses, timed by Update); the stress report's "SCALE sub" line.</summary>
        public static readonly double[] Pass1Parts = new double[4];
        /// <summary>fb/farfps (diagnostics): slots the pre-pass ran on the main thread this frame (new, aircraft, emerging).</summary>
        public static int Pass1Managed;
        static double MsSince(ref long t) { long now = System.Diagnostics.Stopwatch.GetTimestamp(); double ms = (now - t) * 1000.0 / System.Diagnostics.Stopwatch.Frequency; t = now; return ms; }

        unsafe void Pass1Jobs(UnitStore store, HexGrid grid, float time, float dt)
        {
            long tp = System.Diagnostics.Stopwatch.GetTimestamp();
            int n = store.SlotCount;
            if (jobMode.Length < n) jobMode = new byte[System.Math.Max(n, jobMode.Length * 2)];
            // managed pre-pass: decide per slot (cheap), and run the special cases now
            int managed = 0;
            for (int s = 0; s < n; s++)
            {
                jobMode[s] = ModeSkip;
                ref var u = ref store.Records[s];
                if (!u.InUse || SE.Runtime.Horde.HordeTypes.Is(store.Types, u.TypeIndex)) continue;   // the Blight draws itself
                if (ids[s] != u.Id || IsAir(kindOf[s])) { Pass1Slot(s, store, grid, time, dt); managed++; continue; }
                jobMode[s] = ModeJob;
            }
            if (store.EmergingCount > 0)
            {
                store.EmergingIds(emergingScratch);
                foreach (int id in emergingScratch)
                    if (store.SlotOf.TryGetValue(id, out int es) && es < n && jobMode[es] == ModeJob) { jobMode[es] = ModeSkip; Pass1Slot(es, store, grid, time, dt); }
            }
            Pass1Managed = managed;
            Pass1Parts[0] = MsSince(ref tp);
            bool bracket = store.Bracket(out var id0, out var m0, out var id1, out var m1, out float f, out bool single, out float span);
            ulong hRec, hMode, hKind, hPx, hPz, hSpeed, hWheel, hTread, hGait, hStill, hSqX, hSqZ, hSqVx, hSqVz, hSqTx, hSqTz, hHit, hHp, hHitAmt;
            ulong hId0 = 0, hM0 = 0, hId1 = 0, hM1 = 0;
            var job = new Pass1Job
            {
                rec = (UnitStore.Record*)UnsafeUtility.PinGCArrayAndGetDataAddress(store.Records, out hRec),
                mode = (byte*)UnsafeUtility.PinGCArrayAndGetDataAddress(jobMode, out hMode),
                kind = (int*)UnsafeUtility.PinGCArrayAndGetDataAddress(kindOf, out hKind),
                px = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(px, out hPx),
                pz = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(pz, out hPz),
                speed = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(speed, out hSpeed),
                wheelPhase = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(wheelPhase, out hWheel),
                treadTravel = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(treadTravel, out hTread),
                gaitPhase = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(gaitPhase, out hGait),
                stillFor = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(stillFor, out hStill),
                sqX = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(sqX, out hSqX),
                sqZ = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(sqZ, out hSqZ),
                sqVx = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(sqVx, out hSqVx),
                sqVz = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(sqVz, out hSqVz),
                sqTx = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(sqTx, out hSqTx),
                sqTz = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(sqTz, out hSqTz),
                hitAt = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(hitAt, out hHit),
                hpSeen = (int*)UnsafeUtility.PinGCArrayAndGetDataAddress(hpSeen, out hHp),
                hitAmt = (float*)UnsafeUtility.PinGCArrayAndGetDataAddress(hitAmt, out hHitAmt),   // fb/infantryanim
                hasBracket = bracket, single = single, f = f, span = span, legacy = UnitStore.LegacyMotion,
                dt = dt, time = time, period = grid.Period, wrap = grid.Wrap,
            };
            if (bracket)
            {
                job.id0 = (int*)UnsafeUtility.PinGCArrayAndGetDataAddress(id0, out hId0); job.n0 = id0.Length;
                job.m0 = (WorldMotion*)UnsafeUtility.PinGCArrayAndGetDataAddress(m0, out hM0);
                job.id1 = (int*)UnsafeUtility.PinGCArrayAndGetDataAddress(id1, out hId1); job.n1 = id1.Length;
                job.m1 = (WorldMotion*)UnsafeUtility.PinGCArrayAndGetDataAddress(m1, out hM1);
            }
            try { job.ScheduleParallel(n, 128, default).Complete(); }
            finally
            {
                UnsafeUtility.ReleaseGCObject(hRec); UnsafeUtility.ReleaseGCObject(hMode); UnsafeUtility.ReleaseGCObject(hKind);
                UnsafeUtility.ReleaseGCObject(hPx); UnsafeUtility.ReleaseGCObject(hPz); UnsafeUtility.ReleaseGCObject(hSpeed);
                UnsafeUtility.ReleaseGCObject(hWheel); UnsafeUtility.ReleaseGCObject(hTread); UnsafeUtility.ReleaseGCObject(hGait);
                UnsafeUtility.ReleaseGCObject(hStill); UnsafeUtility.ReleaseGCObject(hSqX); UnsafeUtility.ReleaseGCObject(hSqZ);
                UnsafeUtility.ReleaseGCObject(hSqVx); UnsafeUtility.ReleaseGCObject(hSqVz); UnsafeUtility.ReleaseGCObject(hSqTx);
                UnsafeUtility.ReleaseGCObject(hSqTz); UnsafeUtility.ReleaseGCObject(hHit); UnsafeUtility.ReleaseGCObject(hHp); UnsafeUtility.ReleaseGCObject(hHitAmt);
                if (bracket)
                {
                    UnsafeUtility.ReleaseGCObject(hId0); UnsafeUtility.ReleaseGCObject(hM0);
                    UnsafeUtility.ReleaseGCObject(hId1); UnsafeUtility.ReleaseGCObject(hM1);
                }
            }
            Pass1Parts[1] = MsSince(ref tp);
            // slots the job handed back (no continuous motion: hex path interpolation needs the grid), and the armour list
            for (int s = 0; s < n; s++)
            {
                byte m = jobMode[s];
                if (m == ModeMain) { Pass1Slot(s, store, grid, time, dt); continue; }
                if (m != ModeJob) continue;
                var k0 = kindOf[s];
                if (k0 == Kind.Tank || k0 == Kind.AutoTank || k0 == Kind.Apc || k0 == Kind.ArmoredCar || k0 == Kind.SpGun || k0 == Kind.Ifv)
                {
                    if (armorCount >= armorSlots.Length) System.Array.Resize(ref armorSlots, armorSlots.Length * 2);
                    armorSlots[armorCount++] = s;
                }
            }
            Pass1Parts[2] = MsSince(ref tp);
        }

        [BurstCompile]
        unsafe struct Pass1Job : IJobFor
        {
            [NativeDisableUnsafePtrRestriction] public UnitStore.Record* rec;
            [NativeDisableUnsafePtrRestriction] public byte* mode;
            [NativeDisableUnsafePtrRestriction] public int* kind;
            [NativeDisableUnsafePtrRestriction] public float* px, pz, speed, wheelPhase, treadTravel, gaitPhase, stillFor;
            [NativeDisableUnsafePtrRestriction] public float* sqX, sqZ, sqVx, sqVz, sqTx, sqTz, hitAt, hitAmt;
            [NativeDisableUnsafePtrRestriction] public int* hpSeen;
            [NativeDisableUnsafePtrRestriction] public int* id0, id1;
            [NativeDisableUnsafePtrRestriction] public WorldMotion* m0, m1;
            public int n0, n1;
            public bool hasBracket, single, wrap, legacy;
            public float f, span, dt, time, period;

            float DxWrap(float a, float b)
            {
                float d = b - a;
                if (wrap)
                {
                    float v = d / period;
                    float r = v >= 0f ? math.floor(v + .5f) : -math.floor(-v + .5f);
                    d -= period * r;
                }
                return d;
            }

            float BaseX(float x)
            {
                if (!wrap) return x;
                float r = x - period * math.floor(x / period);
                return r >= period ? r - period : r;
            }

            // UnitStore.BasePosition for continuous motion; false when it would need a hex path point (main thread)
            bool Position(int s, out float x, out float z)
            {
                ref var u = ref rec[s];
                x = z = 0f;
                if (!hasBracket)
                {
                    if (!u.Motion.Present) return false;
                    x = u.Motion.X; z = u.Motion.Z; return true;
                }
                int id = u.Id;
                bool ok1 = s < n1 && id1[s] == id;
                if (ok1 && !m1[s].Present) return false;
                if (single)
                {
                    if (ok1) { x = m1[s].X; z = m1[s].Z; return true; }
                    if (!u.Motion.Present) return false;
                    x = u.Motion.X; z = u.Motion.Z; return true;
                }
                bool ok0 = s < n0 && id0[s] == id;
                if (ok0 && !m0[s].Present) return false;
                if (!ok1)
                {
                    if (ok0) { x = m0[s].X; z = m0[s].Z; return true; }
                    if (!u.Motion.Present) return false;
                    x = u.Motion.X; z = u.Motion.Z; return true;
                }
                if (!ok0) { x = m1[s].X; z = m1[s].Z; return true; }
                // both frames carry continuous motion here (the checks above): the same Hermite curve as UnitStore.BasePosition
                float x0 = m0[s].X, z0 = m0[s].Z;
                if (legacy) { x = x0 + DxWrap(x0, m1[s].X) * f; z = z0 + (m1[s].Z - z0) * f; }
                else UnitStore.Hermite(x0, z0, m0[s].Vx, m0[s].Vz, DxWrap(x0, m1[s].X), m1[s].Z - z0, m1[s].Vx, m1[s].Vz, span, f, out x, out z);
                return true;
            }

            public void Execute(int s)
            {
                if (mode[s] != ModeJob) return;
                if (!Position(s, out float x, out float z)) { mode[s] = ModeMain; return; }
                float oldX = px[s], oldZ = pz[s];
                px[s] = x; pz[s] = z;
                int k = kind[s];
                if (dt > 0f)
                {
                    float dx = DxWrap(oldX, x), dz = z - oldZ;
                    float d = math.sqrt(dx * dx + dz * dz);
                    float t = math.saturate(1f - math.exp(-dt * 10f));
                    speed[s] = speed[s] + (math.min(4f, d / dt) - speed[s]) * t;
                    float rolled = ((rec[s].Flags >> 17) & 7) == 7 ? -d : d;   // reversing (UnitFlags.Posture.Reversing): wheels / tracks roll backwards
                    wheelPhase[s] = (wheelPhase[s] + rolled / .0247f) % (math.PI * 2f);
                    treadTravel[s] += rolled;
                    gaitPhase[s] = (gaitPhase[s] + d / (k == (int)Kind.Exo ? .068f : .056f) * math.PI * 2) % (math.PI * 2);
                }
                if (k == (int)Kind.Infantry || k == (int)Kind.Mortar || k == (int)Kind.Exo) TrackFoot(s, oldX, oldZ, rec[s].Hp);
                stillFor[s] = speed[s] > .012f ? 0 : stillFor[s] + dt;
            }

            // UnitRenderer.Infantry.cs TrackFoot for a known slot (fresh slots run on the main thread)
            void TrackFoot(int s, float oldX, float oldZ, int hp)
            {
                if (hp < hpSeen[s]) { hitAmt[s] = HitLoss(hitAmt[s], time - hitAt[s], hpSeen[s], hp); hitAt[s] = time; }   // fb/infantryanim
                hpSeen[s] = hp;
                if (dt <= 0f) return;
                float mvx = DxWrap(oldX, px[s]) / dt, mvz = (pz[s] - oldZ) / dt;
                if (mvx * mvx + mvz * mvz > 9f) mvx = mvz = 0f;
                float kk = 1f - math.exp(-dt * 14f);
                sqTx[s] += (mvx - sqTx[s]) * kk;
                sqTz[s] += (mvz - sqTz[s]) * kk;
                const float w = 9f;
                float remaining = math.min(dt, .2f);
                while (remaining > 1e-5f)
                {
                    float h = math.min(remaining, 1f / 60f);
                    remaining -= h;
                    float ex = DxWrap(sqX[s], px[s]), ez = pz[s] - sqZ[s];
                    if (ex * ex + ez * ez > .25f)
                    {
                        sqX[s] = px[s]; sqZ[s] = pz[s]; sqVx[s] = sqTx[s]; sqVz[s] = sqTz[s];
                        break;
                    }
                    sqVx[s] += (w * w * ex + 2f * w * (sqTx[s] - sqVx[s])) * h;
                    sqVz[s] += (w * w * ez + 2f * w * (sqTz[s] - sqVz[s])) * h;
                    sqX[s] += sqVx[s] * h;
                    sqZ[s] += sqVz[s] * h;
                }
                sqX[s] = BaseX(sqX[s]);
            }
        }
    }
}
