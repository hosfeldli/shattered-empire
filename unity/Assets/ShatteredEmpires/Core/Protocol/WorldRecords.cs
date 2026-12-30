using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace SE.Core.Protocol
{
    /// <summary>A trench segment (server fieldworks.js fieldworksFor).</summary>
    public struct TrenchRecord
    {
        public int Tile, Owner, Dir, Progress, Hp, State, Route;
        /// <summary>trenchWorld element 4: bit d set when the neighbour in hex direction d carries a road (the line stops at its verge).</summary>
        public int RoadMask;
        public bool Reinforced, Upgrading;
        public bool HasPosition;
        public float X, Z, Facing;
        public bool Built => Progress >= 100;
    }

    /// <summary>A ruin of the old world (server econSnapshot ruins: [tile, type, flags]).</summary>
    public struct RuinRecord
    {
        public int Tile, Flags;
        public string Type;
    }

    public struct CraterRecord { public int Tile; public float Depth; }
    /// <summary>A wreck. Smoulder: burnt out, still smoking (fb/rubble, burn state 2); Thrown: a catastrophic kill threw the turret
    /// clear (flags bit 1); HasFlags: the server sent the flags field (newer servers), else the client guesses the throw.</summary>
    public struct WreckRecord { public int Tile, Owner; public string Type; public bool Burning, HasPosition, Smoulder, Thrown, HasFlags; public float X, Z, Yaw; }
    /// <summary>A rubble heap (server battlefield.js RUBBLE, fb/rubble): kind 0 concrete, 1 brick and timber, 2 wall, 3 steel,
    /// 4 vehicle scrap (Type: the wreck's unit type), 5 sandbags and timber. R its radius, M its mass (0..1), At the game time it
    /// fell (seconds). Slow ground and cover on the server; never blocks.</summary>
    public struct RubbleRecord { public int Tile, Kind, At; public float X, Z, R, M, Yaw; public string Type; }
    /// <summary>A crater. Heal: fraction of its depth left (server battlefield.js impactHeal; 1 fresh, falls toward 0 as it fills in).</summary>
    public struct ImpactRecord { public int Tile, Seed; public string Class; public float X, Z, Severity, Heal; }
    public struct TileValue { public int Tile; public float Value; }
    /// <summary>Burnt or felled ground (server wildfire.js 'bn'): stage 1 ash, 2 scrub, 3 young forest; Dir the fall direction of felled trees (0..35, 10 degree steps from +x toward +z) or -1; Burnt false for felled-only ground.</summary>
    public struct BurntRecord { public int Tile, Stage, Dir; public bool Burnt; }

    /// <summary>Battlefield damage (server battlefield.js battlefieldSnapshot).</summary>
    public sealed class BattlefieldState
    {
        public CraterRecord[] Craters = Array.Empty<CraterRecord>();
        public WreckRecord[] Wrecks = Array.Empty<WreckRecord>();
        public ImpactRecord[] Impacts = Array.Empty<ImpactRecord>();
        public TileValue[] Scorch = Array.Empty<TileValue>(), Wear = Array.Empty<TileValue>();
        public TileValue[] Smoke = Array.Empty<TileValue>();
        /// <summary>No-man's-land stage per tile (shelled ground: 1 churned .. 4 wasteland).</summary>
        public TileValue[] Intensity = Array.Empty<TileValue>();
        /// <summary>Wildfire (feedback 2026-12-18 R1): burning hexes (blaze 1..3) and burnt / felled ground.</summary>
        public TileValue[] Burning = Array.Empty<TileValue>();
        public BurntRecord[] Burnt = Array.Empty<BurntRecord>();
        /// <summary>fb/rubble: rubble heaps ('rb').</summary>
        public RubbleRecord[] Rubble = Array.Empty<RubbleRecord>();
        /// <summary>fb/forestdrive: worn tracks ('tk'): per hex, Value = the 6 x 2-bit edge levels (bits 2d..2d+1: the edge toward
        /// neighbour d, 1 trail or felled lane, 2 track, 3 dirt road; server forestDrive.js).</summary>
        public TileValue[] Tracks = Array.Empty<TileValue>();
    }

    /// <summary>
    /// A keyed battlefield delta (Pass 4, server delta.js keyedBattlefield 'bfd'): for each sub-list, every row of each tile
    /// that changed (they replace all rows that tile had) and the tiles that left the sub-list.
    /// </summary>
    public sealed class BattlefieldDelta
    {
        public int Version;
        public BattlefieldState Updated = new BattlefieldState();
        public int[] CratersGone, WrecksGone, ImpactsGone, ScorchGone, WearGone, SmokeGone, IntensityGone;
        public int[] BurningGone, BurntGone, RubbleGone;
        public int[] TracksGone;   // fb/forestdrive
    }

    /// <summary>Rows grouped by tile, in the order the server listed them within a tile (crater stamping keeps the first six).</summary>
    sealed class TileGroups<T>
    {
        readonly Dictionary<int, List<T>> byTile = new Dictionary<int, List<T>>();
        readonly Stack<List<T>> pool = new Stack<List<T>>();
        readonly HashSet<int> touched = new HashSet<int>();
        readonly Func<T, int> tileOf;
        int count;
        public TileGroups(Func<T, int> tileOf) { this.tileOf = tileOf; }

        public void Clear()
        {
            foreach (var l in byTile.Values) { l.Clear(); pool.Push(l); }
            byTile.Clear();
            count = 0;
        }

        public void Reset(T[] all) { Clear(); Apply(all, null); }

        public void Apply(T[] updated, int[] removed)
        {
            if (removed != null)
                foreach (int t in removed)
                    if (byTile.TryGetValue(t, out var l)) { count -= l.Count; l.Clear(); pool.Push(l); byTile.Remove(t); }
            if (updated == null) return;
            touched.Clear();
            foreach (var r in updated)
            {
                int t = tileOf(r);
                if (!byTile.TryGetValue(t, out var l)) byTile[t] = l = pool.Count > 0 ? pool.Pop() : new List<T>(4);
                if (touched.Add(t)) { count -= l.Count; l.Clear(); }   // a changed tile's rows replace the rows it had
                l.Add(r);
                count++;
            }
        }

        public T[] ToArray()
        {
            if (count == 0) return Array.Empty<T>();
            var a = new T[count];
            int i = 0;
            foreach (var l in byTile.Values) for (int k = 0; k < l.Count; k++) a[i++] = l[k];
            return a;
        }
    }

    /// <summary>
    /// The battlefield a keyed-delta client holds (Pass 4): a full 'bf' resets it, a 'bfd' delta patches it by tile, and
    /// <see cref="Snapshot"/> builds the arrays the renderers read (a new object, so a queued geometry update keeps its copy).
    /// </summary>
    public sealed class BattlefieldStore
    {
        public int Version = -1;
        readonly TileGroups<CraterRecord> craters = new TileGroups<CraterRecord>(r => r.Tile);
        readonly TileGroups<WreckRecord> wrecks = new TileGroups<WreckRecord>(r => r.Tile);
        readonly TileGroups<ImpactRecord> impacts = new TileGroups<ImpactRecord>(r => r.Tile);
        readonly TileGroups<TileValue> scorch = new TileGroups<TileValue>(r => r.Tile), wear = new TileGroups<TileValue>(r => r.Tile),
            smoke = new TileGroups<TileValue>(r => r.Tile), intensity = new TileGroups<TileValue>(r => r.Tile);
        readonly TileGroups<TileValue> burning = new TileGroups<TileValue>(r => r.Tile);
        readonly TileGroups<BurntRecord> burnt = new TileGroups<BurntRecord>(r => r.Tile);
        readonly TileGroups<RubbleRecord> rubble = new TileGroups<RubbleRecord>(r => r.Tile);
        readonly TileGroups<TileValue> tracks = new TileGroups<TileValue>(r => r.Tile);   // fb/forestdrive

        public void Clear()
        {
            craters.Clear(); wrecks.Clear(); impacts.Clear(); scorch.Clear(); wear.Clear(); smoke.Clear(); intensity.Clear();
            burning.Clear(); burnt.Clear(); rubble.Clear(); tracks.Clear();
            Version = -1;
        }

        public void Reset(BattlefieldState s, int version)
        {
            craters.Reset(s.Craters); wrecks.Reset(s.Wrecks); impacts.Reset(s.Impacts);
            scorch.Reset(s.Scorch); wear.Reset(s.Wear); smoke.Reset(s.Smoke); intensity.Reset(s.Intensity);
            burning.Reset(s.Burning); burnt.Reset(s.Burnt); rubble.Reset(s.Rubble); tracks.Reset(s.Tracks);
            Version = version;
        }

        public void Apply(BattlefieldDelta d)
        {
            var u = d.Updated;
            craters.Apply(u.Craters, d.CratersGone); wrecks.Apply(u.Wrecks, d.WrecksGone); impacts.Apply(u.Impacts, d.ImpactsGone);
            scorch.Apply(u.Scorch, d.ScorchGone); wear.Apply(u.Wear, d.WearGone); smoke.Apply(u.Smoke, d.SmokeGone); intensity.Apply(u.Intensity, d.IntensityGone);
            burning.Apply(u.Burning, d.BurningGone); burnt.Apply(u.Burnt, d.BurntGone); rubble.Apply(u.Rubble, d.RubbleGone); tracks.Apply(u.Tracks, d.TracksGone);
            Version = d.Version;
        }

        public BattlefieldState Snapshot() => new BattlefieldState
        {
            Craters = craters.ToArray(), Wrecks = wrecks.ToArray(), Impacts = impacts.ToArray(),
            Scorch = scorch.ToArray(), Wear = wear.ToArray(), Smoke = smoke.ToArray(), Intensity = intensity.ToArray(),
            Burning = burning.ToArray(), Burnt = burnt.ToArray(), Rubble = rubble.ToArray(), Tracks = tracks.ToArray(),
        };
    }

    /// <summary>Regional weather on a coarse grid (server weather.js snapshot).</summary>
    public sealed class WeatherState
    {
        public int Version, CellsW, CellsH, Cell = 8;
        public float WindAngle, WindSpeed;
        public byte[] Cloud, Rain, Fog, Wet, Storm;
        /// <summary>Cold (0..255; precipitation falls as snow above 128) and lying snow cover, one byte per cell (server weather.js 'snow', 'snowc').</summary>
        public byte[] Snow, SnowCover;
        /// <summary>Live storm systems (server weather.js snapshot 'sys'); empty most of the match.</summary>
        public StormSystemRecord[] Systems = Array.Empty<StormSystemRecord>();

        /// <summary>
        /// The field at a hex, blended bilinearly between the centres of the coarse weather cells. (Reading the
        /// cell the hex falls in drew each 8-hex cell as a flat block: rain-wet ground showed as a straight-edged
        /// light/dark split across the terrain, final pass f60/f91.)
        /// </summary>
        public float Sample(byte[] field, int tile, int mapW)
        {
            if (field == null || CellsW <= 0 || CellsH <= 0 || Cell <= 0) return 0f;
            int q = tile % mapW, r = tile / mapW;
            float gx = (q + .5f) / Cell - .5f, gy = (r + .5f) / Cell - .5f;
            int x0 = (int)Math.Floor(gx), y0 = (int)Math.Floor(gy);
            float tx = gx - x0, ty = gy - y0;
            float a = At(field, x0, y0), b = At(field, x0 + 1, y0), c = At(field, x0, y0 + 1), d = At(field, x0 + 1, y0 + 1);
            return (a + (b - a) * tx) * (1f - ty) + (c + (d - c) * tx) * ty;
        }

        float At(byte[] field, int cx, int cy)
        {
            cx = Math.Max(0, Math.Min(CellsW - 1, cx)); cy = Math.Max(0, Math.Min(CellsH - 1, cy));
            int i = cy * CellsW + cx;
            return i < field.Length ? field[i] / 255f : 0f;
        }
    }

    /// <summary>
    /// One storm system (server weather.js): a squall line (Kind 0) or a hurricane (Kind 1). Positions are map
    /// world units (x east, z south); the motion is parametric (constant speed, constant turn rate), so the client
    /// can forecast the track exactly (server systemTrackAt) and rebuild the field (server systemProfile).
    /// </summary>
    public struct StormSystemRecord
    {
        public int Id, Kind, Spin;
        public float X, Z, Heading, Speed, Turn, Radius, Intensity, Age, Life;
        public string Name;
    }

    public static class WorldRecordDecoder
    {
        static int I(JToken t, int def = 0) => ProtocolDecoder.Int(t, def);

        public static TrenchRecord[] Trenches(JToken fw)
        {
            if (!(fw is JArray a)) return null;
            var list = new TrenchRecord[a.Count];
            for (int k = 0; k < a.Count; k++)
            {
                if (!(a[k] is JArray r) || r.Count < 6) continue;
                list[k] = new TrenchRecord
                {
                    Tile = I(r[0], -1), Owner = I(r[1], -1), Reinforced = I(r[2]) == 1, Dir = I(r[3]), Progress = I(r[4]), Hp = I(r[5], 100),
                    State = r.Count > 6 ? I(r[6]) : 0, Upgrading = r.Count > 7 && I(r[7]) == 1, Route = r.Count > 8 ? I(r[8]) : 0,
                };
            }
            return list;
        }

        public static RuinRecord[] Ruins(JToken ruins)
        {
            if (!(ruins is JArray a)) return null;
            var list = new RuinRecord[a.Count];
            for (int k = 0; k < a.Count; k++)
                if (a[k] is JArray r && r.Count >= 2) list[k] = new RuinRecord { Tile = I(r[0], -1), Type = ProtocolDecoder.Str(r[1], ""), Flags = r.Count > 2 ? I(r[2]) : 0 };
            return list;
        }

        /// <summary>Road traffic flow (econ 'traffic': [tileA, tileB, level 1–9]) as flat triples.</summary>
        public static int[] Traffic(JToken traffic)
        {
            if (!(traffic is JArray a)) return null;
            var list = new int[a.Count * 3];
            for (int k = 0; k < a.Count; k++)
                if (a[k] is JArray r && r.Count >= 3) { list[k * 3] = I(r[0], -1); list[k * 3 + 1] = I(r[1], -1); list[k * 3 + 2] = I(r[2]); }
                else list[k * 3] = list[k * 3 + 1] = -1;
            return list;
        }

        /// <summary>Each civilization's era (the civs list), indexed by civ id; -1 where unknown.</summary>
        public static int[] CivAges(JToken civs)
        {
            if (!(civs is JArray a)) return null;
            int max = -1;
            foreach (var c in a) max = System.Math.Max(max, I(c["id"], -1));
            var ages = new int[max + 1];
            for (int i = 0; i < ages.Length; i++) ages[i] = -1;
            foreach (var c in a) { int id = I(c["id"], -1); if (id >= 0 && c["age"] != null && c["age"].Type != JTokenType.Null) ages[id] = I(c["age"], -1); }
            return ages;
        }

        public static BattlefieldState Battlefield(JObject bf)
        {
            if (bf == null) return null;
            var s = new BattlefieldState();
            var c = new List<CraterRecord>();
            if (bf["c"] is JArray ca) foreach (var x in ca) if (x is JArray r && r.Count >= 2) c.Add(new CraterRecord { Tile = I(r[0], -1), Depth = ProtocolDecoder.Float(r[1]) });
            s.Craters = c.ToArray();
            var w = new List<WreckRecord>();
            if (bf["w"] is JArray wa) foreach (var x in wa) if (x is JArray r && r.Count >= 2) w.Add(new WreckRecord { Tile = I(r[0], -1), Type = ProtocolDecoder.Str(r[1], ""), Burning = r.Count > 2 && I(r[2]) == 1, Smoulder = r.Count > 2 && I(r[2]) == 2, Owner = r.Count > 3 ? I(r[3], -1) : -1, HasPosition = r.Count >= 7, X = r.Count >= 7 ? ProtocolDecoder.Float(r[4]) : 0, Z = r.Count >= 7 ? ProtocolDecoder.Float(r[5]) : 0, Yaw = r.Count >= 7 ? ProtocolDecoder.Float(r[6]) : 0,
                HasFlags = true, Thrown = r.Count >= 8 && (I(r[7]) & 1) != 0 });
            s.Wrecks = w.ToArray();
            // fb/rubble: [tile, kind, x, z, r, m, at, yaw, type]
            var rb = new List<RubbleRecord>();
            if (bf["rb"] is JArray ra) foreach (var x in ra) if (x is JArray r && r.Count >= 6)
                rb.Add(new RubbleRecord { Tile = I(r[0], -1), Kind = I(r[1]), X = ProtocolDecoder.Float(r[2]), Z = ProtocolDecoder.Float(r[3]), R = ProtocolDecoder.Float(r[4]), M = ProtocolDecoder.Float(r[5]),
                    At = r.Count > 6 ? I(r[6]) : 0, Yaw = r.Count > 7 ? ProtocolDecoder.Float(r[7]) : 0, Type = r.Count > 8 ? ProtocolDecoder.Str(r[8], "") : "" });
            s.Rubble = rb.ToArray();
            var impacts = new List<ImpactRecord>();
            if (bf["m"] is JArray ma) foreach (var x in ma) if (x is JArray r && r.Count >= 6)
                impacts.Add(new ImpactRecord { Tile = I(r[0], -1), Class = ProtocolDecoder.Str(r[1], "shell"), X = ProtocolDecoder.Float(r[2]), Z = ProtocolDecoder.Float(r[3]), Severity = ProtocolDecoder.Float(r[4]), Seed = I(r[5]),
                    Heal = r.Count >= 7 ? Math.Max(0f, Math.Min(1f, ProtocolDecoder.Float(r[6]) / 100f)) : 1f });   // older servers: no healing field
            s.Impacts = impacts.ToArray();
            s.Scorch = Values(bf["sc"], .1f); s.Wear = Values(bf["wr"], .1f);
            s.Smoke = Values(bf["s"], 0.1f);
            s.Intensity = Values(bf["i"], 1f);
            s.Burning = Values(bf["fb"], 1f);
            var bn = new List<BurntRecord>();
            if (bf["bn"] is JArray na) foreach (var x in na) if (x is JArray r && r.Count >= 2)
                bn.Add(new BurntRecord { Tile = I(r[0], -1), Stage = I(r[1]), Dir = r.Count > 2 ? I(r[2], -1) : -1, Burnt = r.Count <= 3 || I(r[3]) == 1 });
            s.Burnt = bn.ToArray();
            s.Tracks = Values(bf["tk"], 1f);   // fb/forestdrive
            return s;
        }

        /// <summary>A keyed battlefield delta ('bfd': { v, u: { sub: rows }, r: { sub: tiles } }), or null when absent.</summary>
        public static BattlefieldDelta BattlefieldChanges(JObject bfd)
        {
            if (bfd == null) return null;
            var r = bfd["r"] as JObject;
            return new BattlefieldDelta
            {
                Version = I(bfd["v"], -1),
                Updated = Battlefield(bfd["u"] as JObject) ?? new BattlefieldState(),
                CratersGone = Tiles(r?["c"]), WrecksGone = Tiles(r?["w"]), ImpactsGone = Tiles(r?["m"]),
                ScorchGone = Tiles(r?["sc"]), WearGone = Tiles(r?["wr"]), SmokeGone = Tiles(r?["s"]), IntensityGone = Tiles(r?["i"]),
                BurningGone = Tiles(r?["fb"]), BurntGone = Tiles(r?["bn"]), RubbleGone = Tiles(r?["rb"]),
                TracksGone = Tiles(r?["tk"]),
            };
        }

        static int[] Tiles(JToken t)
        {
            if (!(t is JArray a) || a.Count == 0) return null;
            var r = new int[a.Count];
            for (int i = 0; i < r.Length; i++) r[i] = I(a[i], -1);
            return r;
        }

        static TileValue[] Values(JToken t, float scale)
        {
            if (!(t is JArray a)) return Array.Empty<TileValue>();
            var list = new List<TileValue>(a.Count);
            foreach (var x in a) if (x is JArray r && r.Count >= 2) list.Add(new TileValue { Tile = I(r[0], -1), Value = ProtocolDecoder.Float(r[1]) * scale });
            return list.ToArray();
        }

        public static WeatherState Weather(JObject wx)
        {
            if (wx == null) return null;
            byte[] B(string k)
            {
                var s = ProtocolDecoder.Str(wx[k]);
                if (string.IsNullOrEmpty(s)) return null;
                try { return Convert.FromBase64String(s); } catch (FormatException) { return null; }
            }
            var w = new WeatherState
            {
                Version = I(wx["v"]), CellsW = I(wx["cw"]), CellsH = I(wx["ch"]), Cell = I(wx["cell"], 8),
                Cloud = B("cloud"), Rain = B("rain"), Fog = B("fog"), Wet = B("wet"), Storm = B("storm"),
                Snow = B("snow"), SnowCover = B("snowc"),
            };
            // servers before 0.8.0 sent 'snow' as a Float32Array (four bytes a cell): ignore it rather than misread it
            if (w.Snow != null && w.Snow.Length != w.CellsW * w.CellsH) w.Snow = null;
            if (wx["wind"] is JArray wind && wind.Count >= 2) { w.WindAngle = ProtocolDecoder.Float(wind[0]); w.WindSpeed = ProtocolDecoder.Float(wind[1]); }
            if (wx["sys"] is JArray sys && sys.Count > 0)
            {
                var list = new List<StormSystemRecord>(sys.Count);
                foreach (var t in sys)
                {
                    if (!(t is JObject o)) continue;
                    float F(string k) => ProtocolDecoder.Float(o[k]);
                    list.Add(new StormSystemRecord
                    {
                        Id = I(o["id"]), Kind = I(o["k"]), Spin = I(o["sp"]), X = F("x"), Z = F("z"), Heading = F("h"), Speed = F("v"), Turn = F("t"),
                        Radius = F("r"), Intensity = F("s"), Age = F("a"), Life = F("l"), Name = ProtocolDecoder.Str(o["n"]) ?? "",
                    });
                }
                w.Systems = list.ToArray();
            }
            return w;
        }
    }
}
