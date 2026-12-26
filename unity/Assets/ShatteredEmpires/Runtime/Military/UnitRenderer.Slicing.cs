using System;
using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Military
{
    /// <summary>
    /// fb/midfps (2026-12-25, user: "framerate improvements at mid level"): at the operational zoom most of the frame went
    /// into building rigged squads man for man and multi-part vehicles on the main thread (AddSquad / AddRigged: every man's
    /// place, spring, clip, crossfade, kit and team gear, ~1.5 us each; AddVehicle: track links, wheels on the ground,
    /// turret, ~35 us). A squad far enough from the eye that its men are drawn with the LOD 1 / LOD 2 meshes (under ~10 px
    /// tall), and a detailed vehicle past <see cref="VehicleSliceDistance"/>, are now rebuilt only every second (squads past
    /// LOD 2: third) frame, each on its own beat; on the frames between, what it added last time is added again, moved with
    /// the unit's point so it never trails it. Springs, clips and suspension advance by the time since the last build, so
    /// they keep their pace. Units near the eye (every combat-zoom man), the body cam's unit, flame squads and squads that
    /// just lost men are built every frame as before. -perf-legacy squadslice builds every unit every frame.
    /// </summary>
    public sealed partial class UnitRenderer
    {
        sealed class UnitSlice
        {
            public readonly InstanceRecorder Rec = new InstanceRecorder();
            public int Id = -1, Frame = int.MinValue, Key;
            public float Time;
            public float3 At;   // the unit's point (Unity space) when it was built
            // what it queued for the Burst emitter (merged vehicle LODs, stand-ins: PushPrim)
            public EmitPrim[] Prims = new EmitPrim[8];
            public int PrimCount;
            // the track links it queued for the Burst track job (UnitRenderer.Tracks.cs)
            public TrackReq[] Tracks = new TrackReq[2];
            public int TrackCount;
            // fb/squadjob: a rigged squad built by the Burst RigJob keeps its output here (UnitRenderer.RigJob.cs); -1 none yet
            public bool Rig;
            public InstanceData[] RigData;
            public byte[] RigTarget;
            public int RigCount = -1;

            public void NoteTrack(in TrackReq r)
            {
                if (TrackCount == Tracks.Length) Array.Resize(ref Tracks, TrackCount * 2);
                Tracks[TrackCount++] = r;
            }

            public void NotePrim(in EmitPrim p)
            {
                if (PrimCount == Prims.Length) Array.Resize(ref Prims, PrimCount * 2);
                Prims[PrimCount++] = p;
            }
        }

        // the slice whose build PushPrim is recording (null: none)
        UnitSlice primRecord;

        UnitSlice[] slices = new UnitSlice[0];
        // BeginFigures: how many frames a squad's men may go unbuilt and still be the same men (1: every frame)
        int figGap = 1;

        /// <summary>Diagnostics (the stress scene's "SCALE sub" line): city wall pieces and tiles with building footprints the men step round.</summary>
        public static int LastWallPieces, LastFootprintTiles;

        /// <summary>Eye distance from which a detailed vehicle is rebuilt every 2nd frame (~25 px long and less).</summary>
        public float VehicleSliceDistance = 8f;

        /// <summary>How often the rigged squad at <see cref="eyeDistSq"/> is rebuilt: every frame inside LOD 1 (10 on High),
        /// every 2nd frame on LOD 1, every 3rd on LOD 2 (18 on High; SoldierLodDistances, set by ApplyBattleDetail).</summary>
        int SquadEvery() => PerfFlags.LegacySquadSlice ? 1
            : eyeDistSq >= SoldierLodDistances[1] * SoldierLodDistances[1] ? 3 : eyeDistSq >= SoldierLodDistances[0] * SoldierLodDistances[0] ? 2 : 1;

        /// <summary>How often the detailed vehicle at <see cref="eyeDistSq"/> is rebuilt.</summary>
        int VehicleEvery() => PerfFlags.LegacySquadSlice || eyeDistSq < VehicleSliceDistance * VehicleSliceDistance ? 1 : 2;

        /// <summary>How often a ground vehicle drawn as its merged LOD or stand-in is rebuilt (past the vehicle detail
        /// distance: under ~15 px long).</summary>
        int MergedEvery() => PerfFlags.LegacySquadSlice || eyeDistSq < VehicleSliceDistance * VehicleSliceDistance ? 1 : 2;

        /// <summary>
        /// The unit in slot <paramref name="slot"/>, rebuilt every <paramref name="every"/> frames: replayed from its last build,
        /// moved to its point <paramref name="mapPoint"/> (true), or due to be built now (false). <paramref name="key"/> must
        /// match the build's (a squad's men alive), else it is rebuilt.
        /// </summary>
        bool SliceReplay(int slot, int id, float3 mapPoint, int key, int every)
        {
            if (every <= 1) return false;
            if (slices.Length <= slot) Array.Resize(ref slices, Math.Max(slot + 1, slices.Length * 2));
            var c = slices[slot] ??= new UnitSlice();
            if (c.Rig || c.Id != id || c.Key != key || frameNo - c.Frame >= every || frameNo < c.Frame) return false;
            var offset = MapSpace.W(mapPoint) - c.At;
            c.Rec.Replay(offset);
            for (int i = 0; emitting && i < c.PrimCount; i++)
            {
                if (primCount == prims.Length) Array.Resize(ref prims, Math.Max(256, prims.Length * 2));
                var q = c.Prims[i];
                q.Pos += offset;
                prims[primCount++] = q;
            }
            for (int i = 0; emitting && i < c.TrackCount; i++)
            {
                if (trackCount == trackReqs.Length) Array.Resize(ref trackReqs, trackCount * 2);
                var r = c.Tracks[i];
                r.At += offset;
                trackReqs[trackCount++] = r;
            }
            return true;
        }

        /// <summary>
        /// Begin recording the build of the unit in <paramref name="slot"/> (after <see cref="SliceReplay"/> returned false
        /// with the same <paramref name="every"/>); null when it is built every frame. <paramref name="sliceDt"/>: the time
        /// since its last build (-1: use the frame's).
        /// </summary>
        UnitSlice BeginSliceRecord(int slot, int id, int every, out float sliceDt)
        {
            sliceDt = -1f;
            if (every <= 1 || slot >= slices.Length || slices[slot] == null) return null;
            var c = slices[slot];
            // first build in the band: its beat is staggered by slot, so the units do not all rebuild on one frame
            bool fresh = c.Id != id || frameNo - c.Frame > 4 || frameNo < c.Frame;
            if (!fresh) sliceDt = math.clamp(frameTime - c.Time, 0f, .25f);
            c.Id = id;
            c.Frame = fresh ? frameNo - (slot % every) : frameNo;
            c.Time = frameTime;
            c.Rec.Clear(); c.PrimCount = 0; c.TrackCount = 0;
            c.Rig = false;
            InstanceBatch.Recorder = c.Rec;
            primRecord = c;
            figGap = 4;   // a squad's men are the same men after a gap of up to three frames (BeginFigures)
            return c;
        }

        void EndSliceRecord(UnitSlice c, float3 mapPoint, int key)
        {
            InstanceBatch.Recorder = null;
            primRecord = null;
            figGap = 1;
            c.At = MapSpace.W(mapPoint);
            c.Key = key;
        }
    }
}
