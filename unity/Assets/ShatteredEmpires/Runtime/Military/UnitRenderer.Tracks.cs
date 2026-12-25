using System;
using SE.Runtime.Rendering;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine.Rendering;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/midfps (2026-12-25): the track links of the detailed tracked vehicles (AddVehicle: 40 links a side, each a link
    /// plate and its grouser, 160 instances a tank) were placed on the main thread, a path lookup, two rotations and two
    /// matrix builds each: about half of a close tank's cost. AddVehicle now queues one record per tank (where, how it is
    /// turned and how far each track has run) and a parallel Burst job places the same links, written to the plate batch
    /// (and its no-shadow far half, by the same shadow cut) in one append each. The instances are the ones the loop made.
    /// Legacy: -perf-legacy trackjob (or -perf-legacy unitemit, which builds everything on the main thread).
    /// </summary>
    public sealed partial class UnitRenderer
    {
        struct TrackReq
        {
            public float3 At;      // the hull's point (Unity space)
            public float4 Rot;     // the hull's rotation
            public float3 Size;    // prop x scale (the tracked hulls are drawn .64 wide and 1.12 long)
            public float Scale;    // the unit scale alone (the link thickness and the grouser lift do not take prop)
            public float TravelL, TravelR;   // each track's run (path lengths, as AddVehicle's travel)
        }

        const int TrackOut = TrackLinks * 2 * 2;   // instances per tank: 2 sides x 40 links x (plate + grouser)
        TrackReq[] trackReqs = new TrackReq[64];
        int trackCount;
        NativeArray<float2> trackPathN;
        NativeArray<float> trackSN;
        NativeArray<InstanceData> trackOut;

        bool TrackJobOn => emitting && !PerfFlags.LegacyTrackJob;

        void PushTrack(float3 at, quaternion rot, float3 size, float scale, float travelL, float travelR)
        {
            if (trackCount == trackReqs.Length) Array.Resize(ref trackReqs, trackCount * 2);
            ref var r = ref trackReqs[trackCount++];
            r.At = at; r.Rot = rot.value; r.Size = size; r.Scale = scale; r.TravelL = travelL; r.TravelR = travelR;
            primRecord?.NoteTrack(r);   // a sliced vehicle's build (UnitRenderer.Slicing.cs)
        }

        /// <summary>Place every queued tank's links (Burst) and append them to the plate batch halves.</summary>
        unsafe void FinishTracks()
        {
            int n = trackCount;
            trackCount = 0;
            if (n == 0) return;
            if (!trackPathN.IsCreated)
            {
                TrackLength();   // builds the managed path
                trackPathN = new NativeArray<float2>(trackPath, Allocator.Persistent);
                trackSN = new NativeArray<float>(trackS, Allocator.Persistent);
            }
            var plate = batches[(int)Model.Plate];
            var cut = plate.ShadowCut;
            bool cutOn = cut != null && cut.Enabled && plate.Shadows != ShadowCastingMode.Off;
            // the shadow cut by the hull's point (Add tests each instance: a tank's links are within its length of it)
            int near = 0;
            if (cutOn)
                for (int i = 0; i < n; i++)
                    if (math.distancesq(trackReqs[i].At, cut.Eye) <= cut.RadiusSq) { (trackReqs[near], trackReqs[i]) = (trackReqs[i], trackReqs[near]); near++; }
            if (!cutOn) near = n;
            EnsureNative(ref trackOut, n * TrackOut);
            ulong handle;
            var job = new TrackJob
            {
                reqs = (TrackReq*)UnsafeUtility.PinGCArrayAndGetDataAddress(trackReqs, out handle),
                path = (float2*)trackPathN.GetUnsafeReadOnlyPtr(), s = (float*)trackSN.GetUnsafeReadOnlyPtr(), pathN = trackPathN.Length,
                length = TrackLength(), output = (InstanceData*)trackOut.GetUnsafePtr(),
            };
            try { job.ScheduleParallel(n, 4, default).Complete(); }
            finally { UnsafeUtility.ReleaseGCObject(handle); }
            AppendTracks(plate, 0, near);
            AppendTracks(plate.FarHalf(), near, n);
        }

        void AppendTracks(InstanceBatch into, int from, int to)
        {
            if (to <= from) return;
            float3 min = new float3(float.MaxValue), max = new float3(float.MinValue);
            float scaleSq = 0f;
            for (int i = from; i < to; i++)
            {
                ref var r = ref trackReqs[i];
                float reach = math.cmax(r.Size) * .6f;   // the links lie within the hull's half length (.5 x 1.12) of its point
                min = math.min(min, r.At - reach); max = math.max(max, r.At + reach);
                float a = math.lengthsq(new float3(.143f * r.Size.x, .014f * r.Scale, .040f * r.Size.z));
                float b = math.lengthsq(new float3(.150f * r.Size.x, .007f * r.Scale, .012f * r.Size.z));
                scaleSq = math.max(scaleSq, math.max(a, b));
            }
            into.AppendRange(trackOut, from * TrackOut, (to - from) * TrackOut, min, max, scaleSq);
        }

        void DisposeTracks()
        {
            if (trackPathN.IsCreated) trackPathN.Dispose();
            if (trackSN.IsCreated) trackSN.Dispose();
            if (trackOut.IsCreated) trackOut.Dispose();
        }

        [BurstCompile]
        unsafe struct TrackJob : IJobFor
        {
            [NativeDisableUnsafePtrRestriction] public TrackReq* reqs;
            [NativeDisableUnsafePtrRestriction] public float2* path;
            [NativeDisableUnsafePtrRestriction] public float* s;
            [NativeDisableUnsafePtrRestriction] public InstanceData* output;
            public int pathN;
            public float length;

            // TrackPoint (UnitRenderer.cs) on the native copy of the path
            void Point(float phase, out float y, out float z, out float angle)
            {
                float d = math.frac(phase) * length;
                int lo = 0, hi = pathN - 1;
                while (lo < hi) { int mid = (lo + hi + 1) >> 1; if (s[mid] <= d) lo = mid; else hi = mid - 1; }
                float2 a = path[lo], b = path[(lo + 1) % pathN];
                float t = (d - s[lo]) / math.max(1e-6f, s[lo + 1] - s[lo]);
                z = math.lerp(a.x, b.x, t); y = math.lerp(a.y, b.y, t);
                angle = -math.atan2(b.y - a.y, b.x - a.x);
            }

            public void Execute(int index)
            {
                var r = reqs[index];
                var rot = new quaternion(r.Rot);
                int o = index * TrackOut;
                for (int side = -1; side <= 1; side += 2)
                {
                    float travel = side < 0 ? r.TravelL : r.TravelR;
                    for (int link = 0; link < TrackLinks; link++)
                    {
                        Point(link / (float)TrackLinks + travel / length, out float ty, out float tz, out float tangentAngle);
                        var center = r.At + math.rotate(rot, new float3(side * .434f, ty, tz) * r.Size);
                        var tangent = math.mul(rot, quaternion.RotateX(tangentAngle));
                        float shade = (link & 1) == 0 ? 1f : .9f;
                        output[o++] = InstanceData.TRS(center, tangent, new float3(.143f * r.Size.x, .014f * r.Scale, .040f * r.Size.z), new float4(.20f * shade, .19f * shade, .17f * shade, 0));
                        var outward = math.mul(tangent, new float3(0, -1f, 0));
                        output[o++] = InstanceData.TRS(center + outward * (.010f * r.Scale), tangent, new float3(.150f * r.Size.x, .007f * r.Scale, .012f * r.Size.z), new float4(.16f, .15f, .135f, 0));
                    }
                }
            }
        }
    }
}
