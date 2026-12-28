using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace SE.Core.Protocol
{
    /// <summary>
    /// One motion record of a snap-bin-v1 frame (docs/performance/PROTOCOL.md §2.5), already resolved against the
    /// decoder's held values: every field is the unit's new absolute value (Mask says which ones the server changed).
    /// </summary>
    public struct BinaryMove
    {
        public int Id, Mask, Tile;
        public float X, Z, Yaw, Vx, Vz, Cooldown, Altitude;
    }

    /// <summary>
    /// The decoded unit section of one snap-bin-v1 frame, in the shapes <see cref="SE.Core.Units.UnitStore"/> holds:
    /// full records as the same <see cref="UnitWire"/> the JSON path produced, motion records as absolute values, and
    /// route previews as whole point arrays (a kind-1 continuation is resolved by the decoder).
    ///
    /// Ownership: rented by the receive thread (<see cref="Rent"/>), owned by its <see cref="SnapshotMessage.Binary"/>
    /// while the message is queued, and returned by UnitStore.Apply (<see cref="Release"/>) on the main thread. The lists
    /// keep their capacity, so a steady stream of frames allocates nothing here. A section whose message is never applied
    /// (world not ready, link disposed) is simply collected.
    /// </summary>
    public sealed class BinaryUnitSection
    {
        /// <summary>FULL frame: the units listed are the complete set (clear every unit and route preview first).</summary>
        public bool Full;
        public readonly List<UnitWire> Units = new List<UnitWire>();
        public readonly List<BinaryMove> Moves = new List<BinaryMove>();
        public readonly List<int> Gone = new List<int>();
        /// <summary>Route previews that changed: RouteIds[i] now has the route Routes[i] (a new array per changed route).</summary>
        public readonly List<int> RouteIds = new List<int>();
        public readonly List<WorldPoint[]> Routes = new List<WorldPoint[]>();
        public readonly List<int> RoutesGone = new List<int>();

        const int PoolMax = 64;
        static readonly ConcurrentQueue<BinaryUnitSection> pool = new ConcurrentQueue<BinaryUnitSection>();
        static int pooled;

        public static BinaryUnitSection Rent()
        {
            if (pool.TryDequeue(out var s)) { Interlocked.Decrement(ref pooled); return s; }
            return new BinaryUnitSection();
        }

        /// <summary>Clear and hand back to the pool. The caller must not touch the section afterwards.</summary>
        public void Release()
        {
            Full = false;
            Units.Clear(); Moves.Clear(); Gone.Clear(); RouteIds.Clear(); Routes.Clear(); RoutesGone.Clear();
            if (Interlocked.Increment(ref pooled) <= PoolMax) pool.Enqueue(this);
            else Interlocked.Decrement(ref pooled);
        }
    }

    /// <summary>
    /// Client decoder of capability snap-bin-v1 (docs/performance/PROTOCOL.md §2; reference: binaryApply in
    /// server/snapBinary.js). The unit section is stateful per connection (string table, the quantised motion values
    /// held per unit for motion deltas, the quantised route previews held for kind-1 continuations), so one decoder
    /// belongs to one connection and decodes frames strictly in arrival order on the receive thread. Not thread-safe.
    /// </summary>
    public sealed class BinarySnapshotDecoder
    {
        public const byte Magic = 0x53, Version = 1;
        public const int FlagFull = 1, FlagDictReset = 2, HeaderBytes = 8;

        /// <summary>What the client holds of a unit, in the quantised units of §2.4 (x, z, yaw, alt ×1000; vx, vz ×100; ability ×2).</summary>
        struct Held { public int Tile, X, Z, Yaw, Vx, Vz, Ability, Altitude; }

        /// <summary>A held route preview, quantised ×100, flat [x0, z0, x1, z1, ...]; N ints in use.</summary>
        sealed class Route { public int[] Q = new int[40]; public int N; }

        readonly List<string> strings = new List<string> { null };
        readonly Dictionary<int, Held> held = new Dictionary<int, Held>();
        readonly Dictionary<int, Route> routes = new Dictionary<int, Route>();
        readonly Stack<Route> freeRoutes = new Stack<Route>();
        byte[] b;
        int p, end;

        /// <summary>Motion or kind-1 route records in the last frame that named a unit / route this decoder does not hold
        /// (they were read and skipped; the caller should ask for a resync).</summary>
        public int Unknown { get; private set; }
        public long Frames { get; private set; }
        public int HeldUnits => held.Count;

        public void Reset()
        {
            strings.Clear(); strings.Add(null);
            held.Clear();
            foreach (var r in routes.Values) freeRoutes.Push(r);
            routes.Clear();
            Unknown = 0;
        }

        /// <summary>
        /// Checks a frame's header (§2.1): magic, version 1, a JSON part inside the frame. False means the frame must be
        /// dropped (and a resync asked for).
        /// </summary>
        public static bool TryHeader(byte[] frame, int length, out int flags, out int jsonOffset, out int jsonLength)
        {
            flags = 0; jsonOffset = HeaderBytes; jsonLength = 0;
            if (frame == null || length < HeaderBytes || frame[0] != Magic || frame[1] != Version) return false;
            flags = frame[2];
            uint n = frame[4] | (uint)frame[5] << 8 | (uint)frame[6] << 16 | (uint)frame[7] << 24;
            if (n > (uint)(length - HeaderBytes)) return false;
            jsonLength = (int)n;
            return true;
        }

        /// <summary>
        /// Decode the unit section (§2.3) of one frame: <paramref name="count"/> bytes from <paramref name="offset"/>
        /// (the bytes after the JSON part), with the header's <paramref name="flags"/>, into <paramref name="into"/>.
        /// Updates the held state. Throws FormatException on a malformed section.
        /// </summary>
        public void Decode(byte[] frame, int offset, int count, int flags, BinaryUnitSection into)
        {
            b = frame; p = offset; end = offset + count;
            Unknown = 0;
            Frames++;
            try
            {
                if ((flags & FlagDictReset) != 0) { strings.Clear(); strings.Add(null); }
                into.Full = (flags & FlagFull) != 0;
                if (into.Full)
                {
                    held.Clear();
                    foreach (var r in routes.Values) freeRoutes.Push(r);
                    routes.Clear();
                }
                // string table additions
                for (int n = Count(); n > 0; n--)
                {
                    int len = Count();
                    strings.Add(Encoding.UTF8.GetString(b, p, len));
                    p += len;
                }
                // full records (§2.4): the record the JSON path produced from
                // [id, owner, type, tile, -1, 0, hp, 100, flags, mode, stance, target, 0, 100, vet, 0, 0, 0, air, -1, [x, z, yaw, vx, vz, ability, alt, kit, men]]
                int id = 0;
                for (int n = Count(); n > 0; n--)
                {
                    id += Sv32();
                    int owner = Sv32();
                    string type = Str(Uv32()) ?? "";
                    int tile = Sv32(), hp = Sv32(), fl = Sv32();
                    Str(Uv32());   // mode: not held by the client (validated only)
                    int stance = Sv32(), target = Sv32(), vet = Sv32();
                    var u = new UnitWire
                    {
                        Id = id, Owner = owner, Type = type, Tile = tile, Next = -1, Prog = 0f, Hp = hp, Supply = 100, Flags = fl,
                        Target = target, Morale = 100, Veteran = vet, Formation = 0, Stance = stance,
                        AirState = -1, AirMission = -1, AirMissionTile = -1, AirRadius = 0, Fuel = -1,
                    };
                    if (Uv32() != 0)
                    {
                        int a0 = Sv32(), a1 = Sv32(), a2 = Sv32(), a3 = Sv32(), a4 = Sv32(), a5 = Sv32(), a6 = Sv32();
                        u.AirState = a0; u.Fuel = a1; u.AirMission = a3; u.AirMissionTile = a4; u.AirRadius = a6;
                        u.AirArea = a2; u.AirUnit = a5;   // airctl 2026-12-28: order radius x 10, escorted unit / attack target
                    }
                    var h = new Held { Tile = tile, X = Sv32(), Z = Sv32(), Yaw = Sv32(), Vx = Sv32(), Vz = Sv32(), Ability = Sv32(), Altitude = Sv32() };
                    int kit = Sv32(), men = Sv32();
                    held[id] = h;
                    u.Motion = Motion(in h);
                    u.Motion.Equipment = kit;
                    u.Motion.Men = men;
                    into.Units.Add(u);
                }
                // motion records (§2.5): new = held + delta, per mask bit
                id = 0;
                for (int n = Count(); n > 0; n--)
                {
                    id += Sv32();
                    int mask = Uv32();
                    bool have = held.TryGetValue(id, out var h);
                    for (int bit = 0; bit < 8; bit++)
                    {
                        if ((mask & (1 << bit)) == 0) continue;
                        int d = Sv32();
                        switch (bit)
                        {
                            case 0: h.Tile += d; break;
                            case 1: h.X += d; break;
                            case 2: h.Z += d; break;
                            case 3: h.Yaw += d; break;
                            case 4: h.Vx += d; break;
                            case 5: h.Vz += d; break;
                            case 6: h.Ability += d; break;
                            default: h.Altitude += d; break;
                        }
                    }
                    if (!have) { Unknown++; continue; }
                    held[id] = h;
                    var mv = Motion(in h);
                    into.Moves.Add(new BinaryMove
                    {
                        Id = id, Mask = mask, Tile = h.Tile, X = mv.X, Z = mv.Z, Yaw = mv.Yaw, Vx = mv.Vx, Vz = mv.Vz,
                        Cooldown = mv.Cooldown, Altitude = mv.Altitude,
                    });
                }
                // units that left view
                id = 0;
                for (int n = Count(); n > 0; n--)
                {
                    id += Sv32();
                    held.Remove(id);
                    into.Gone.Add(id);
                }
                // route previews (§2.6)
                id = 0;
                for (int n = Count(); n > 0; n--)
                {
                    id += Sv32();
                    int kind = Uv32();
                    if (kind == 0)
                    {
                        int m = Count();
                        if (!routes.TryGetValue(id, out var r)) { r = freeRoutes.Count > 0 ? freeRoutes.Pop() : new Route(); routes[id] = r; }
                        r.N = 0;
                        Ensure(r, 2 * m);
                        int px = 0, pz = 0;
                        for (int j = 0; j < m; j++) { px += Sv32(); pz += Sv32(); r.Q[r.N++] = px; r.Q[r.N++] = pz; }
                        Emit(id, r, into);
                    }
                    else if (kind == 1)
                    {
                        int k = Uv32(), m = Count();   // k counts held points, not bytes: no Count() bound
                        if (!routes.TryGetValue(id, out var r) || k < 0 || 2L * k >= r.N)
                        {
                            // a route the client does not hold (or one that would keep no point): skip its points
                            for (int j = 0; j < 2 * m; j++) Sv32();
                            Unknown++;
                            continue;
                        }
                        if (k > 0) { Array.Copy(r.Q, 2 * k, r.Q, 0, r.N - 2 * k); r.N -= 2 * k; }
                        int px = r.Q[r.N - 2], pz = r.Q[r.N - 1];
                        Ensure(r, r.N + 2 * m);
                        for (int j = 0; j < m; j++) { px += Sv32(); pz += Sv32(); r.Q[r.N++] = px; r.Q[r.N++] = pz; }
                        Emit(id, r, into);
                    }
                    else throw new FormatException("snap-bin-v1: unknown route kind " + kind);
                }
                // route previews to drop
                id = 0;
                for (int n = Count(); n > 0; n--)
                {
                    id += Sv32();
                    if (routes.TryGetValue(id, out var r)) { routes.Remove(id); freeRoutes.Push(r); }
                    into.RoutesGone.Add(id);
                }
            }
            finally { b = null; }
        }

        static WorldMotion Motion(in Held h) => new WorldMotion
        {
            Present = true,
            X = (float)(h.X / 1000.0), Z = (float)(h.Z / 1000.0), Yaw = (float)(h.Yaw / 1000.0),
            Vx = (float)(h.Vx / 100.0), Vz = (float)(h.Vz / 100.0), Cooldown = (float)(h.Ability / 2.0), Altitude = (float)(h.Altitude / 1000.0),
            Men = -1,
        };

        static void Ensure(Route r, int ints)
        {
            if (r.Q.Length >= ints) return;
            int size = r.Q.Length;
            while (size < ints) size *= 2;
            var q = new int[size];
            Array.Copy(r.Q, q, r.N);
            r.Q = q;
        }

        static void Emit(int id, Route r, BinaryUnitSection into)
        {
            int n = r.N / 2;
            var pts = n == 0 ? Array.Empty<WorldPoint>() : new WorldPoint[n];
            for (int j = 0; j < n; j++) pts[j] = new WorldPoint((float)(r.Q[2 * j] / 100.0), (float)(r.Q[2 * j + 1] / 100.0));
            into.RouteIds.Add(id);
            into.Routes.Add(pts);
        }

        string Str(int index)
        {
            if (index < 0 || index >= strings.Count) throw new FormatException("snap-bin-v1: string index " + index + " outside the table (" + strings.Count + ")");
            return strings[index];
        }

        /// <summary>unsigned LEB128 (§2.3 'uv'), values below 2^53.</summary>
        long Uv()
        {
            long v = 0;
            int shift = 0;
            byte c;
            do
            {
                if (p >= end) throw new FormatException("snap-bin-v1: unit section ends inside a number");
                c = b[p++];
                if (shift < 63) v |= (long)(c & 127) << shift;
                shift += 7;
            } while ((c & 128) != 0);
            return v;
        }

        /// <summary>zigzag LEB128 (§2.3 'sv'): u → (u &amp; 1) ? -(u + 1) / 2 : u / 2, in 64-bit arithmetic.</summary>
        long Sv()
        {
            long u = Uv();
            return (u & 1) != 0 ? -((u + 1) / 2) : u / 2;
        }

        int Uv32() => unchecked((int)Uv());
        int Sv32() => unchecked((int)Sv());

        /// <summary>A list length or byte count: each item takes at least one byte, so a value past the end is corrupt.</summary>
        int Count()
        {
            long n = Uv();
            if (n < 0 || n > end - p) throw new FormatException("snap-bin-v1: count " + n + " exceeds the frame");
            return (int)n;
        }
    }
}
