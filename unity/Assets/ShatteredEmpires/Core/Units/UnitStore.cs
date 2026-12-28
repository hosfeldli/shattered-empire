using System;
using System.Collections.Generic;
using SE.Core.Protocol;
using SE.Core.World;

namespace SE.Core.Units
{
    /// <summary>
    /// Every unit this viewer can see, as compact records in stable slots, plus a short history of
    /// snapshot positions so movement is drawn smoothly between the server's updates.
    ///
    /// Snapshots must be applied in wire order and none may be skipped: with capability 'udelta' an
    /// unchanged unit is simply absent, so dropping an older delta would freeze or lose units. Only the
    /// presentation built from this store may be coalesced.
    /// </summary>
    public sealed class UnitStore
    {
        // seconds of server time drawn behind the newest snapshot. Motion pass (docs/art/MOTION.md): 0.25 s was 1.25
        // snapshot periods at 5 Hz, so any late snapshot ran playback into the newest frame (a hold, then a jump)
        public const float InterpDelay = 0.32f;
        /// <summary>A/B switch for motion captures (docs/art/MOTION.md): the pre-2026-12-12 stepped clock and linear blends.</summary>
        public static bool LegacyMotion;
        /// <summary>Frame-locked recording (trailer capture): playback advances exactly by the frame step, with only a slow
        /// (±6%) trim that holds the lead over the newest snapshot near 0.45 s, so recorded motion is even frame to frame.</summary>
        public static bool CaptureClock;
        float captureLead = -1f;
        public const int History = 10;

        public struct Record
        {
            public int Id, Owner, TypeIndex, Tile, Next, Hp, Supply, Flags, Target, Formation, Veteran, Morale;
            public float Prog;
            public int AirState, AirMission, AirMissionTile, AirRadius;
            /// <summary>airctl 2026-12-28: own aircraft order's area radius x 10 (0 none) and its unit (escorted unit or attack target; 0 or less none).</summary>
            public int AirArea, AirUnit;
            /// <summary>Own aircraft fuel 0-255 (action RTS), -1 when unknown.</summary>
            public int Fuel;
            /// <summary>Action RTS: server stance code (0 aggressive, 1 defensive, 2 holdFire), -1 when not sent.</summary>
            public int Stance;
            public bool InUse;
            public WorldMotion Motion;
        }

        /// <summary>Positions in one snapshot, indexed by slot (Id[slot] says whose position it is).</summary>
        sealed class Frame
        {
            public float Time;
            public int[] Id = Array.Empty<int>();
            public int[] Tile = Array.Empty<int>();
            public int[] Next = Array.Empty<int>();
            public float[] Prog = Array.Empty<float>();
            public WorldMotion[] Motion = Array.Empty<WorldMotion>();

            public void Ensure(int n)
            {
                if (Id.Length >= n) return;
                int size = Math.Max(n, Math.Max(64, Id.Length * 2));
                Array.Resize(ref Id, size); Array.Resize(ref Tile, size); Array.Resize(ref Next, size); Array.Resize(ref Prog, size);
                Array.Resize(ref Motion, size);
            }
        }

        public Record[] Records = new Record[256];
        public int SlotCount;                     // slots ever used (iterate 0..SlotCount)
        public int Count { get; private set; }
        public readonly Dictionary<int, int> SlotOf = new Dictionary<int, int>();
        readonly Stack<int> free = new Stack<int>();
        public readonly Dictionary<int, int[]> Paths = new Dictionary<int, int[]>();
        public readonly Dictionary<int, WorldPoint[]> WorldPaths = new Dictionary<int, WorldPoint[]>();
        public readonly UnitTypes Types;

        readonly Frame[] frames = new Frame[History];
        int frameHead = -1, frameCount;
        public float RenderTime { get; private set; }
        public float NewestTime => frameCount > 0 ? frames[frameHead].Time : 0f;
        public int SnapshotCount { get; private set; }
        /// <summary>Increments whenever units are added or removed (renderers rebuild their groupings).</summary>
        public int MembershipRevision { get; private set; }
        public int Revision { get; private set; }

        // interpolation bracket for the current render time (i1: age of s1, 0 = newest)
        Frame s0, s1;
        float f = 1f;
        bool single = true;
        int bracketAge;
        // the playback clock's estimate of server time: a local clock plus a filtered offset to the snapshot stamps
        float localClock, clockOffset;
        bool haveOffset;
        float preparedFor = float.NaN;

        HexGrid grid;
        readonly HashSet<int> seen = new HashSet<int>();

        // Units just produced (server 'emerge' event, 2026-11-19): drawn sliding out of their facility's doorway over
        // EmergeSeconds of render time, from the doorway point to where the server has them (the legacy roll-out, kept for
        // -perf-off doors and an event without a destination).
        public const float EmergeSeconds = .7f;

        /// <summary>
        /// fb/unitexit (2026-12-28, user: "make it so vehicles and troops actually come out of their buildings with
        /// animations"): one unit coming out of a facility. It waits inside (A: as deep behind the doorway D as its own
        /// length) while the door opens (Delay), then drives or walks out along A -> B (the spot outside the door where
        /// the server put it) and on toward wherever the server has it now, starting slowly (V0) and accelerating (Acc)
        /// up to a little over its own speed (VMax), so it always catches up with the server and the entry ends. A pure
        /// function of the render time: Position may be read any number of times a frame. Legacy entries (Legacy) are
        /// the old EmergeSeconds slide from A.
        /// </summary>
        struct Emergence
        {
            public float Ax, Az, Bx, Bz, Dx, Dz, DirX, DirZ, At, Delay, V0, Acc, VMax;
            public bool Legacy, Foot, Air;
        }
        readonly Dictionary<int, Emergence> emerging = new Dictionary<int, Emergence>();
        /// <summary>fb/unitexit: the doorway and its outward direction of each squad that came out of a door, kept after its
        /// roll-out until its men have filed out (UnitRenderer.AddSquad; dropped by <see cref="ExitDoor"/> after ExitKeep s).</summary>
        readonly Dictionary<int, (float dx, float dz, float dirX, float dirZ, float at)> exits = new Dictionary<int, (float, float, float, float, float)>();
        const float ExitKeep = 9f;

        /// <summary>Unit <paramref name="id"/> came out of a facility's door at (x, z) in the newest snapshot (legacy slide).</summary>
        public void Emerge(int id, float x, float z) { if (id >= 0) emerging[id] = new Emergence { Ax = x, Az = z, At = NewestTime, Legacy = true }; }

        /// <summary>
        /// fb/unitexit: unit <paramref name="id"/> came out of the doorway (doorX, doorZ) to (standX, standZ) in the newest
        /// snapshot; <paramref name="speed"/> its speed (world units/s), <paramref name="exitClass"/> 0 a vehicle, 1 on foot,
        /// 2 an aircraft (UnitRenderer.ExitClass).
        /// </summary>
        public void Emerge(int id, float doorX, float doorZ, float standX, float standZ, float speed, int exitClass)
        {
            if (id < 0) return;
            float ox = grid != null ? grid.DxWrap(doorX, standX) : standX - doorX, oz = standZ - doorZ;
            float len = (float)Math.Sqrt(ox * ox + oz * oz);
            if (len < 1e-4f) { Emerge(id, doorX, doorZ); return; }
            float dirX = ox / len, dirZ = oz / len;
            bool foot = exitClass == 1, air = exitClass == 2;
            // how deep inside it starts: a vehicle's whole length behind the door (it rolls out of the dark bay), a man a
            // step (his squad files out behind him, UnitRenderer.AddSquad), an aircraft its fuselage inside the hangar
            float depth = foot ? .03f : air ? .16f : .19f;
            var e = new Emergence
            {
                Ax = doorX - dirX * depth, Az = doorZ - dirZ * depth, Bx = standX, Bz = standZ, Dx = doorX, Dz = doorZ, DirX = dirX, DirZ = dirZ,
                At = NewestTime,
                // the roller door is up after ~.55 s (CityRenderer.FacilityDoors.cs): a vehicle waits for it, men for the latch
                Delay = foot ? .3f : air ? .25f : .5f,
                V0 = foot ? .22f : .14f, Acc = foot ? .9f : air ? .45f : .38f,
                VMax = Math.Max(.3f, (speed > 0f ? speed : 1f) * 1.3f),
                Foot = foot, Air = air,
            };
            emerging[id] = e;
            if (foot)
            {
                if (exits.Count > 256) exits.Clear();   // a backstop only: ExitDoor drops entries as they age
                exits[id] = (doorX, doorZ, dirX, dirZ, NewestTime);
            }
        }

        /// <summary>Distance along the roll-out after tau seconds of driving: from V0, accelerating at Acc up to VMax.</summary>
        static float ExitTravel(in Emergence e, float tau)
        {
            if (tau <= 0f) return 0f;
            float t1 = (e.VMax - e.V0) / Math.Max(1e-3f, e.Acc);
            if (tau < t1) return e.V0 * tau + .5f * e.Acc * tau * tau;
            return e.V0 * t1 + .5f * e.Acc * t1 * t1 + e.VMax * (tau - t1);
        }

        /// <summary>The time the roll-out takes to cover dist (the inverse of ExitTravel).</summary>
        static float ExitTimeAt(in Emergence e, float dist)
        {
            float acc = Math.Max(1e-3f, e.Acc), t1 = (e.VMax - e.V0) / acc, d1 = e.V0 * t1 + .5f * acc * t1 * t1;
            if (dist <= d1) return (-e.V0 + (float)Math.Sqrt(e.V0 * e.V0 + 2f * acc * dist)) / acc;
            return t1 + (dist - d1) / Math.Max(1e-3f, e.VMax);
        }

        /// <summary>Where emergence e puts a unit the server has at (x, z) at render time; false when it has caught up (done).
        /// (hx, hz): the direction it is moving in.</summary>
        bool ExitPoint(in Emergence e, ref float x, ref float z, out float hx, out float hz)
        {
            hx = e.DirX; hz = e.DirZ;
            float tau = RenderTime - e.At - e.Delay;
            if (float.IsNaN(tau) || tau > 12f) return false;
            float s = ExitTravel(e, tau);
            float abx = grid != null ? grid.DxWrap(e.Ax, e.Bx) : e.Bx - e.Ax, abz = e.Bz - e.Az;
            float l1 = (float)Math.Sqrt(abx * abx + abz * abz);
            if (s < l1)
            {
                float k = s / Math.Max(1e-4f, l1);
                if (l1 > 1e-4f) { hx = abx / l1; hz = abz / l1; }
                x = e.Ax + abx * k; z = e.Az + abz * k;
                return true;
            }
            float bx = grid != null ? grid.DxWrap(e.Bx, x) : x - e.Bx, bz = z - e.Bz;
            float l2 = (float)Math.Sqrt(bx * bx + bz * bz);
            if (s >= l1 + l2) return false;
            float k2 = (s - l1) / Math.Max(1e-4f, l2);
            // out of the door it closes on the live position within a few seconds (1.4 s for an aircraft, which the server
            // already has flying off fast): no jump when the roll-out would otherwise give up at 12 s
            float catchUp = (tau - ExitTimeAt(e, l1)) / (e.Air ? 1.4f : 3f);
            if (catchUp >= 1f) return false;
            if (catchUp > 0f) k2 = Math.Max(k2, catchUp * catchUp * (3f - 2f * catchUp));
            if (l2 > 1e-4f) { hx = bx / l2; hz = bz / l2; }
            x = e.Bx + bx * k2; z = e.Bz + bz * k2;
            return true;
        }

        void EmergeBlend(int id, ref float x, ref float z)
        {
            if (emerging.Count == 0 || !emerging.TryGetValue(id, out var e)) return;
            if (!e.Legacy)
            {
                if (!ExitPoint(e, ref x, ref z, out _, out _) && RenderTime > e.At + e.Delay) emerging.Remove(id);
                return;
            }
            float t = (RenderTime - e.At) / EmergeSeconds;
            if (t >= 1f || float.IsNaN(t)) { emerging.Remove(id); return; }
            if (t < 0f) t = 0f;
            float s = t * t * (3f - 2f * t);
            float dx = grid != null ? grid.DxWrap(e.Ax, x) : x - e.Ax;
            x = e.Ax + dx * s;
            z = e.Az + (z - e.Az) * s;
        }

        /// <summary>fb/unitexit: the direction unit <paramref name="id"/> is rolling out of its door in (false when it is not):
        /// the hull and the men face it, and the unit counts as moving while it is drawn moving.</summary>
        public bool EmergeHeading(int id, out float hx, out float hz)
        {
            hx = hz = 0f;
            if (emerging.Count == 0 || !emerging.TryGetValue(id, out var e) || e.Legacy) return false;
            if (!SlotOf.TryGetValue(id, out int slot)) return false;
            BasePosition(slot, out float x, out float z);
            return ExitPoint(e, ref x, ref z, out hx, out hz);
        }

        /// <summary>Squads that came out of a door in the last few seconds (<see cref="ExitDoor"/>).</summary>
        public int ExitingCount => exits.Count;

        /// <summary>fb/unitexit: the doorway squad <paramref name="id"/> came out of, its outward direction and the render time
        /// since; false when none (or it was more than ExitKeep s ago: the entry is dropped).</summary>
        public bool ExitDoor(int id, out float doorX, out float doorZ, out float dirX, out float dirZ, out float age)
        {
            doorX = doorZ = dirX = dirZ = age = 0f;
            if (exits.Count == 0 || !exits.TryGetValue(id, out var d)) return false;
            age = RenderTime - d.at;
            if (age > ExitKeep || float.IsNaN(age)) { exits.Remove(id); return false; }
            doorX = d.dx; doorZ = d.dz; dirX = d.dirX; dirZ = d.dirZ;
            return true;
        }

        public UnitStore(UnitTypes types)
        {
            Types = types;
            for (int i = 0; i < History; i++) frames[i] = new Frame();
        }

        public void Reset(HexGrid g)
        {
            grid = g;
            Array.Clear(Records, 0, Records.Length);
            SlotCount = 0; Count = 0;
            SlotOf.Clear(); free.Clear(); Paths.Clear(); WorldPaths.Clear(); emerging.Clear(); exits.Clear();
            frameHead = -1; frameCount = 0; RenderTime = 0; SnapshotCount = 0;
            preparedFor = float.NaN; s0 = s1 = null;
            localClock = clockOffset = 0f; haveOffset = false;
            MembershipRevision++; Revision++;
        }

        int Alloc(int id)
        {
            int slot;
            if (free.Count > 0) slot = free.Pop();
            else
            {
                slot = SlotCount++;
                if (slot >= Records.Length) Array.Resize(ref Records, Records.Length * 2);
            }
            SlotOf[id] = slot;
            Count++;
            MembershipRevision++;
            return slot;
        }

        void Remove(int id)
        {
            if (!SlotOf.TryGetValue(id, out int slot)) return;
            SlotOf.Remove(id);
            WorldPaths.Remove(id); Paths.Remove(id);   // memory pass 8: Paths kept dead units' routes
            emerging.Remove(id); exits.Remove(id);
            Records[slot] = default;
            free.Push(slot);
            Count--;
            MembershipRevision++;
        }

        public bool TryGet(int id, out Record r)
        {
            if (SlotOf.TryGetValue(id, out int slot)) { r = Records[slot]; return true; }
            r = default;
            return false;
        }

        /// <summary>Apply the unit part of one 's' message (port of WorldState.gd apply_snapshot).</summary>
        public void Apply(SnapshotMessage m)
        {
            if (m.Binary != null) ApplyBinary(m.Binary);
            else ApplyJsonUnits(m);
            RecordFrame(m.Time);
        }

        void Put(in UnitWire a)
        {
            if (!SlotOf.TryGetValue(a.Id, out int slot)) slot = Alloc(a.Id);
            ref var u = ref Records[slot];
            u.InUse = true;
            u.Id = a.Id; u.Owner = a.Owner; u.TypeIndex = Types.IndexOf(a.Type);
            u.Tile = a.Tile; u.Next = a.Next; u.Prog = a.Prog; u.Hp = a.Hp; u.Supply = a.Supply;
            u.Flags = a.Flags; u.Target = a.Target; u.Formation = a.Formation; u.Veteran = a.Veteran; u.Morale = a.Morale;
            u.AirState = a.AirState; u.AirMission = a.AirMission; u.AirMissionTile = a.AirMissionTile; u.AirRadius = a.AirRadius;
            u.AirArea = a.AirArea; u.AirUnit = a.AirUnit;
            u.Fuel = a.Fuel; u.Stance = a.Stance;
            u.Motion = a.Motion;
        }

        // scratch for a full set (no list allocated per full snapshot)
        readonly List<int> goneScratch = new List<int>();

        void RemoveUnseen()
        {
            goneScratch.Clear();
            foreach (var kv in SlotOf) if (!seen.Contains(kv.Key)) goneScratch.Add(kv.Key);
            foreach (int id in goneScratch) Remove(id);
            goneScratch.Clear();
        }

        /// <summary>
        /// CP3-NET (snap-bin-v1, docs/performance/PROTOCOL.md §2): the frame's decoded unit section. The JSON part carried
        /// no unit fields (its 'd' flag says nothing about units here). Moves carry absolute values already resolved by the
        /// decoder. The section goes back to its pool afterwards.
        /// </summary>
        void ApplyBinary(BinaryUnitSection b)
        {
            seen.Clear();
            var units = b.Units;
            for (int i = 0; i < units.Count; i++)
            {
                var a = units[i];
                if (a.Id < 0) continue;
                seen.Add(a.Id);
                Put(in a);
            }
            if (b.Full)
            {
                RemoveUnseen();
                WorldPaths.Clear();
            }
            var gone = b.Gone;
            for (int i = 0; i < gone.Count; i++) Remove(gone[i]);
            var moves = b.Moves;
            for (int i = 0; i < moves.Count; i++)
            {
                var mv = moves[i];
                if (!SlotOf.TryGetValue(mv.Id, out int ms)) continue;
                ref var mu = ref Records[ms];
                mu.Tile = mv.Tile;
                mu.Motion.Present = true;
                mu.Motion.X = mv.X; mu.Motion.Z = mv.Z; mu.Motion.Yaw = mv.Yaw;
                mu.Motion.Vx = mv.Vx; mu.Motion.Vz = mv.Vz; mu.Motion.Cooldown = mv.Cooldown; mu.Motion.Altitude = mv.Altitude;
            }
            for (int i = 0; i < b.RouteIds.Count; i++)
            {
                var pts = b.Routes[i];
                if (pts.Length == 0) WorldPaths.Remove(b.RouteIds[i]);
                else WorldPaths[b.RouteIds[i]] = pts;
            }
            for (int i = 0; i < b.RoutesGone.Count; i++) WorldPaths.Remove(b.RoutesGone[i]);
            b.Release();
        }

        void ApplyJsonUnits(SnapshotMessage m)
        {
            seen.Clear();
            foreach (var a in m.Units)
            {
                if (a.Id < 0) continue;
                seen.Add(a.Id);
                Put(in a);
            }
            if (m.Delta)
            {
                foreach (int id in m.Gone) Remove(id);
                foreach (var kv in m.Paths) Paths[kv.Key] = kv.Value;
                foreach (int id in m.PathsGone) Paths.Remove(id);
                foreach (int id in m.WorldPathsGone) WorldPaths.Remove(id);
            }
            else
            {
                // a full set: whatever was not listed has left view
                RemoveUnseen();
                Paths.Clear();
                WorldPaths.Clear();
                foreach (var kv in m.Paths) Paths[kv.Key] = kv.Value;
            }
            // Scale Phase 2 (snap-compact-v1, server/delta.js): motion-only changes patch the record held, and route
            // previews drop the points the unit walked past (both only ever follow a full record / route of the unit)
            var moves = m.Moves;
            for (int k = 0; k + 6 < moves.Length; k += 7)
            {
                if (!SlotOf.TryGetValue((int)moves[k], out int ms)) continue;
                ref var mu = ref Records[ms];
                mu.Tile = (int)moves[k + 1];
                mu.Motion.Present = true;
                mu.Motion.X = (float)moves[k + 2]; mu.Motion.Z = (float)moves[k + 3]; mu.Motion.Yaw = (float)moves[k + 4];
                mu.Motion.Vx = (float)moves[k + 5]; mu.Motion.Vz = (float)moves[k + 6];
            }
            if (m.WorldPathTrims != null)
                foreach (var trim in m.WorldPathTrims)
                {
                    if (!WorldPaths.TryGetValue(trim.Key, out var held)) continue;
                    if (trim.Value >= held.Length) { WorldPaths.Remove(trim.Key); continue; }
                    if (trim.Value <= 0) continue;
                    var rest = new WorldPoint[held.Length - trim.Value];
                    Array.Copy(held, trim.Value, rest, 0, rest.Length);
                    WorldPaths[trim.Key] = rest;
                }
            foreach (var entry in m.WorldPaths) WorldPaths[entry.Key] = entry.Value;
        }

        /// <summary>Record this snapshot's positions for every unit now held.</summary>
        void RecordFrame(float time)
        {
            frameHead = (frameHead + 1) % History;
            if (frameCount < History) frameCount++;
            var fr = frames[frameHead];
            fr.Time = time;
            fr.Ensure(SlotCount);
            for (int s = 0; s < SlotCount; s++)
            {
                ref var u = ref Records[s];
                if (!u.InUse) { fr.Id[s] = -1; continue; }
                fr.Id[s] = u.Id; fr.Tile[s] = u.Tile; fr.Next[s] = u.Next; fr.Prog[s] = u.Prog;
                fr.Motion[s] = u.Motion;
            }
            SnapshotCount++;
            Revision++;
            preparedFor = float.NaN;
            // Motion pass (docs/art/MOTION.md): where this stamp says server time is against the local clock. Filtered
            // over ~2.5 s, so arrival jitter and frame quantisation do not reach the playback rate.
            float sample = time - localClock;
            if (!haveOffset || Math.Abs(sample - clockOffset) > 1.5f) { clockOffset = sample; haveOffset = true; }
            else clockOffset += (sample - clockOffset) * .08f;
        }

        /// <summary>
        /// Advance the playback clock: it trails the server clock estimate by InterpDelay. Motion pass (docs/art/MOTION.md):
        /// the target used to be the newest stamp itself, a 5 Hz staircase, and the clock chased it with a gain, so playback
        /// ran ~25% fast and slow in a sawtooth at the snapshot rate: every unit surged and checked five times a second
        /// (the "shaky" look). The target is now a continuous line (local clock + filtered offset), so the rate stays even.
        /// </summary>
        public void AdvanceClock(float dt, float playRate, bool paused)
        {
            if (frameCount == 0) return;
            float step = dt * (paused ? 0f : playRate);
            localClock += step;
            float newest = frames[frameHead].Time;
            if (LegacyMotion) { RenderTime += step; float e0 = newest - .25f - RenderTime; if (Math.Abs(e0) > 1.5f) RenderTime = newest - .25f; else RenderTime += e0 * Math.Min(1f, dt * 2.5f); RenderTime = Math.Min(RenderTime, newest); return; }
            if (CaptureClock)
            {
                float lead = newest - RenderTime;
                if (captureLead < 0f || lead > 1.7f) { RenderTime = newest - .45f; captureLead = .45f; return; }
                captureLead += (lead - captureLead) * Math.Min(1f, dt * .4f);   // filtered over ~2.5 s: the 5 Hz stamp staircase does not reach the rate
                RenderTime = Math.Min(RenderTime + step * (1f + Math.Max(-.06f, Math.Min(.06f, (captureLead - .45f) * .12f))), newest);
                return;
            }
            captureLead = -1f;
            float target = haveOffset ? localClock + clockOffset - InterpDelay : newest - InterpDelay;
            if (target > newest) target = newest;
            RenderTime += step;
            float err = target - RenderTime;
            if (Math.Abs(err) > 1.5f) RenderTime = target;
            else RenderTime += err * Math.Min(1f, dt * 1.2f);
            RenderTime = Math.Min(RenderTime, newest);
        }

        Frame FrameAt(int age) => frames[(frameHead - age + History * 2) % History];

        void Prepare()
        {
            if (preparedFor == RenderTime) return;
            preparedFor = RenderTime;
            s0 = s1 = null; f = 1f; single = true;
            if (frameCount == 0) return;
            int i1 = 0;   // age 0 = newest
            while (i1 < frameCount - 1 && FrameAt(i1 + 1).Time >= RenderTime) i1++;
            bracketAge = i1;
            s1 = FrameAt(i1);
            if (i1 == frameCount - 1) { s0 = s1; return; }
            single = false;
            s0 = FrameAt(i1 + 1);
            float span = s1.Time - s0.Time;
            f = span > 1e-4f ? Math.Max(0f, Math.Min(1f, (RenderTime - s0.Time) / span)) : 1f;
        }

        void PosIn(Frame fr, int slot, int id, out float x, out float z, out bool ok)
        {
            ok = fr != null && slot < fr.Id.Length && fr.Id[slot] == id;
            if (!ok) { x = z = 0; return; }
            var motion = fr.Motion[slot];
            if (motion.Present) { x = motion.X; z = motion.Z; }
            else PathPoint(fr.Tile[slot], fr.Next[slot], fr.Prog[slot], out x, out z);
        }

        void Latest(in Record u, out float x, out float z)
        {
            if (u.Motion.Present) { x = u.Motion.X; z = u.Motion.Z; }
            else PathPoint(u.Tile, u.Next, u.Prog, out x, out z);
        }

        /// <summary>Position between a hex and the next one on its path, in the image nearest the first.</summary>
        public void PathPoint(int tile, int next, float prog, out float x, out float z)
        {
            x = grid.CenterX(tile); z = grid.CenterZ(tile);
            if (next < 0 || prog <= 0f) return;
            float bx = grid.CenterX(next), bz = grid.CenterZ(next);
            x += grid.DxWrap(x, bx) * prog;
            z += (bz - z) * prog;
        }

        /// <summary>
        /// Client phase 3: the interpolation bracket at the current render time, for jobs that compute
        /// <see cref="Position"/> for many slots at once (UnitRenderer.Jobs.cs). False when no snapshot is held. With
        /// <paramref name="single"/> the newest usable frame is in id1 / m1 (id0 / m0 are the same arrays). The arrays
        /// must only be read, and only until the next <see cref="Apply"/>.
        /// </summary>
        public bool Bracket(out int[] id0, out WorldMotion[] m0, out int[] id1, out WorldMotion[] m1, out float t, out bool single)
            => Bracket(out id0, out m0, out id1, out m1, out t, out single, out _);

        /// <summary>As above, with the bracket's span in seconds (for <see cref="Hermite"/>).</summary>
        public bool Bracket(out int[] id0, out WorldMotion[] m0, out int[] id1, out WorldMotion[] m1, out float t, out bool single, out float span)
        {
            Prepare();
            t = f; single = this.single;
            span = s1 != null && s0 != null ? s1.Time - s0.Time : 0f;
            if (s1 == null) { id0 = id1 = null; m0 = m1 = null; return false; }
            var a = s0 ?? s1;
            id0 = a.Id; m0 = a.Motion; id1 = s1.Id; m1 = s1.Motion;
            return true;
        }

        /// <summary>Units still sliding out of a facility door (their <see cref="Position"/> is blended).</summary>
        public int EmergingCount => emerging.Count;

        /// <summary>Copy the ids of units sliding out of a door into <paramref name="into"/> (cleared first).</summary>
        public void EmergingIds(List<int> into)
        {
            into.Clear();
            foreach (var kv in emerging) into.Add(kv.Key);
        }

        /// <summary>Where the unit in this slot is drawn at the current render time (base image).</summary>
        public void Position(int slot, out float x, out float z)
        {
            BasePosition(slot, out x, out z);
            if (emerging.Count > 0) EmergeBlend(Records[slot].Id, ref x, ref z);
        }

        void BasePosition(int slot, out float x, out float z)
        {
            Prepare();
            ref var u = ref Records[slot];
            if (s1 == null) { Latest(u, out x, out z); return; }
            PosIn(s1, slot, u.Id, out float x1, out float z1, out bool ok1);
            if (single)
            {
                if (ok1) { x = x1; z = z1; } else Latest(u, out x, out z);
                return;
            }
            PosIn(s0, slot, u.Id, out float x0, out float z0, out bool ok0);
            if (!ok1) { if (ok0) { x = x0; z = z0; } else Latest(u, out x, out z); return; }
            if (!ok0) { x = x1; z = z1; return; }
            var ma = s0.Motion[slot]; var mb = s1.Motion[slot];
            if (ma.Present && mb.Present && !LegacyMotion)
            {
                // Motion pass: a Hermite curve through the snapshots with the server velocities as tangents (continuous
                // velocity across snapshot seams; the linear blend changed speed and direction in a step at each seam)
                Hermite(x0, z0, ma.Vx, ma.Vz, grid.DxWrap(x0, x1), z1 - z0, mb.Vx, mb.Vz, s1.Time - s0.Time, f, out x, out z);
                return;
            }
            x = x0 + grid.DxWrap(x0, x1) * f;
            z = z0 + (z1 - z0) * f;
        }

        /// <summary>
        /// Motion pass (docs/art/MOTION.md): the point at t (0..1) on a cubic Hermite curve from (ax, az), with chord (dx, dz)
        /// over span seconds, using the start and end velocities as tangents. Tangents that disagree with the chord (a stop,
        /// a sidestep, a nudge, a teleport) are shortened so the curve never overshoots. Plain arithmetic: shared with the
        /// Burst pass-1 job (UnitRenderer.Jobs.cs), which must give the same answer.
        /// </summary>
        public static void Hermite(float ax, float az, float avx, float avz, float dx, float dz, float bvx, float bvz, float span, float t, out float x, out float z)
        {
            float chord2 = dx * dx + dz * dz;
            if (chord2 > 25f || span <= 1e-4f || span > 1f) { x = ax + dx * t; z = az + dz * t; return; }
            float tax = avx * span, taz = avz * span, tbx = bvx * span, tbz = bvz * span;
            float lim = 1.25f * (float)Math.Sqrt(chord2) + 1e-4f, lim2 = lim * lim;
            float la = tax * tax + taz * taz, lb = tbx * tbx + tbz * tbz;
            if (la > lim2) { float k = lim / (float)Math.Sqrt(la); tax *= k; taz *= k; }
            if (lb > lim2) { float k = lim / (float)Math.Sqrt(lb); tbx *= k; tbz *= k; }
            float t2 = t * t, t3 = t2 * t;
            float h10 = t3 - 2f * t2 + t, h01 = -2f * t3 + 3f * t2, h11 = t3 - t2;
            x = ax + h10 * tax + h01 * dx + h11 * tbx;
            z = az + h10 * taz + h01 * dz + h11 * tbz;
        }

        /// <summary>
        /// Position and velocity at the current render time on a cubic Hermite curve through the bracketing snapshots,
        /// using each snapshot's server velocity as the tangent (aircraft): continuous in position and velocity, so a
        /// curving flight path has no kinks at the 10 Hz snapshot boundaries. Falls back to <see cref="Position"/>
        /// (and the latest velocity) when there is no bracket or no continuous motion.
        /// </summary>
        public void SmoothPosition(int slot, out float x, out float z, out float vx, out float vz)
        {
            Prepare();
            ref var u = ref Records[slot];
            vx = u.Motion.Vx; vz = u.Motion.Vz;
            if (s1 == null || single || slot >= s0.Id.Length || slot >= s1.Id.Length || s0.Id[slot] != u.Id || s1.Id[slot] != u.Id
                || !s0.Motion[slot].Present || !s1.Motion[slot].Present) { Position(slot, out x, out z); return; }
            var a = s0.Motion[slot]; var b = s1.Motion[slot];
            float span = s1.Time - s0.Time;
            if (span < 1e-4f || span > 1f) { Position(slot, out x, out z); return; }
            float t = f, t2 = t * t, t3 = t2 * t;
            // Hermite basis (h00 + h01 = 1, so the start point carries no separate term)
            float h10 = t3 - 2 * t2 + t, h01 = -2 * t3 + 3 * t2, h11 = t3 - t2;
            float dx = grid.DxWrap(a.X, b.X), dz = b.Z - a.Z;
            x = a.X + h10 * span * a.Vx + h01 * dx + h11 * span * b.Vx;
            z = a.Z + h10 * span * a.Vz + h01 * dz + h11 * span * b.Vz;
            // the curve's derivative: velocity along it (world units per second)
            float d10 = 3 * t2 - 4 * t + 1, d01 = -6 * t2 + 6 * t, d11 = 3 * t2 - 2 * t;
            vx = (d10 * span * a.Vx + d01 * dx + d11 * span * b.Vx) / span;
            vz = (d10 * span * a.Vz + d01 * dz + d11 * span * b.Vz) / span;
            // a teleport (respawn, spawn at a pad) between the snapshots: no curve through it
            if (dx * dx + dz * dz > 25f) Position(slot, out x, out z);
            else if (emerging.Count > 0) EmergeBlend(u.Id, ref x, ref z);
        }

        /// <summary>Altitude at the current render time, eased between the bracketing snapshots.</summary>
        public float SmoothAltitude(int slot)
        {
            Prepare();
            ref var u = ref Records[slot];
            if (s1 == null || single || slot >= s0.Id.Length || slot >= s1.Id.Length || s0.Id[slot] != u.Id || s1.Id[slot] != u.Id) return u.Motion.Altitude;
            float t = f * f * (3 - 2 * f);
            return s0.Motion[slot].Altitude + (s1.Motion[slot].Altitude - s0.Motion[slot].Altitude) * t;
        }

        /// <summary>Direction of travel at the current render time (zero when stationary).</summary>
        public void Heading(int slot, out float dx, out float dz)
        {
            ref var u = ref Records[slot];
            if (u.Motion.Present) { dx = u.Motion.Vx; dz = u.Motion.Vz; return; }
            dx = dz = 0;
            if (u.Next >= 0 && u.Next != u.Tile)
            {
                dx = grid.DxWrap(grid.CenterX(u.Tile), grid.CenterX(u.Next));
                dz = grid.CenterZ(u.Next) - grid.CenterZ(u.Tile);
            }
        }

        public float Facing(int slot)
        {
            Prepare();
            ref var u = ref Records[slot];   // scale phase 2: no copy of the whole record per call (called per unit per frame)
            if (s1 == null || slot >= s1.Id.Length || s1.Id[slot] != u.Id) return u.Motion.Yaw;
            float to = s1.Motion[slot].Yaw;
            if (single || slot >= s0.Id.Length || s0.Id[slot] != u.Id) return to;
            float from = s0.Motion[slot].Yaw;
            float chord = Wrap(to - from);
            // Motion pass (docs/art/MOTION.md): a monotone cubic through the neighbouring snapshots' headings, so the turn
            // rate is continuous across seams (the linear blend stepped it at 5 Hz: hulls ticked round in a turn)
            float span = s1.Time - s0.Time;
            if (LegacyMotion || span < 1e-4f || Math.Abs(chord) < 1e-5f) return from + chord * f;
            float m0 = chord, m1 = chord;
            var older = bracketAge + 2 < frameCount ? FrameAt(bracketAge + 2) : null;
            if (older != null && slot < older.Id.Length && older.Id[slot] == u.Id && older.Motion[slot].Present && s0.Time - older.Time > 1e-4f)
                m0 = (chord + Wrap(from - older.Motion[slot].Yaw)) / (s1.Time - older.Time) * span;
            var newer = bracketAge >= 1 ? FrameAt(bracketAge - 1) : null;
            if (newer != null && slot < newer.Id.Length && newer.Id[slot] == u.Id && newer.Motion[slot].Present && newer.Time - s1.Time > 1e-4f)
                m1 = (chord + Wrap(newer.Motion[slot].Yaw - to)) / (newer.Time - s0.Time) * span;
            // monotone (Fritsch-Carlson): no wobble past the snapshots' headings when a turn starts or stops
            if (m0 * chord <= 0f) m0 = 0f; else if (Math.Abs(m0) > 3f * Math.Abs(chord)) m0 = 3f * chord;
            if (m1 * chord <= 0f) m1 = 0f; else if (Math.Abs(m1) > 3f * Math.Abs(chord)) m1 = 3f * chord;
            float t = f, t2 = t * t, t3 = t2 * t;
            return from + (t3 - 2f * t2 + t) * m0 + (-2f * t3 + 3f * t2) * chord + (t3 - t2) * m1;
        }

        static float Wrap(float a) => (float)Math.Atan2(Math.Sin(a), Math.Cos(a));
    }

    /// <summary>Unit type names mapped to small stable indices for instanced batching.</summary>
    public sealed class UnitTypes
    {
        readonly Dictionary<string, int> index = new Dictionary<string, int>();
        readonly List<string> names = new List<string>();
        readonly object gate = new object();

        public static readonly string[] Known =
        {
            "colonist", "engineer", "scout_buggy", "militia", "rifle_squad", "mortar_team", "armored_car", "repair_drone_team",
            "field_gun", "mech_infantry", "tank", "sp_artillery", "helicopter", "recon_drone", "missile_battery", "fighter",
            "bomber", "oneway_drone", "air_defense", "special_forces", "autonomous_tank", "strike_swarm", "exo_infantry",
            // 2026-12-23: index 7 was the Support Truck; the Repair Drone Team took its place and its drone comes last
            "repair_drone",
        };

        public UnitTypes() { foreach (var n in Known) IndexOf(n); }

        public int Count { get { lock (gate) return names.Count; } }

        public int IndexOf(string name)
        {
            name = name ?? "";
            lock (gate)
            {
                if (index.TryGetValue(name, out int i)) return i;
                i = names.Count;
                names.Add(name);
                index[name] = i;
                return i;
            }
        }

        public string Name(int i) { lock (gate) return i >= 0 && i < names.Count ? names[i] : ""; }
    }
}
