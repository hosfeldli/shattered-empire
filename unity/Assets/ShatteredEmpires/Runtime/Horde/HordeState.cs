using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Core.Units;
using UnityEngine;

namespace SE.Runtime.Horde
{
    /// <summary>The Blight's creature kinds (server sim/hordeDefs.js CREATURES).</summary>
    public enum CreatureKind { Crawler, Husk, Spitter, Mauler, Broodsac, Colossus, Hive, Leaper, Bloater, Screamer, Heart, None }

    /// <summary>Unit types of the Blight (prefix 'blight_'), cached per type index so the unit renderer can skip them cheaply.</summary>
    public static class HordeTypes
    {
        public const string Prefix = "blight_";
        static sbyte[] cache = new sbyte[64];
        static UnitTypes cachedFor;

        public static bool Is(string type) => type != null && type.StartsWith(Prefix, StringComparison.Ordinal);

        /// <summary>Whether a unit type index (of this store's type table) is a Blight creature.</summary>
        public static bool Is(UnitTypes types, int index)
        {
            if (index < 0 || types == null) return false;
            if (!ReferenceEquals(types, cachedFor)) { cachedFor = types; Array.Clear(cache, 0, cache.Length); }
            if (index >= cache.Length) Array.Resize(ref cache, Math.Max(index + 1, cache.Length * 2));
            sbyte c = cache[index];
            if (c == 0) cache[index] = c = (sbyte)(Is(types.Name(index)) ? 1 : -1);
            return c > 0;
        }

        public static CreatureKind KindOf(string type)
        {
            switch (type)
            {
                case "blight_crawler": return CreatureKind.Crawler;
                case "blight_husk": return CreatureKind.Husk;
                case "blight_spitter": return CreatureKind.Spitter;
                case "blight_mauler": return CreatureKind.Mauler;
                case "blight_broodsac": return CreatureKind.Broodsac;
                case "blight_colossus": return CreatureKind.Colossus;
                case "blight_hive": return CreatureKind.Hive;
                case "blight_leaper": return CreatureKind.Leaper;
                case "blight_bloater": return CreatureKind.Bloater;
                case "blight_screamer": return CreatureKind.Screamer;
                case "blight_heart": return CreatureKind.Heart;
                default: return CreatureKind.None;
            }
        }

        public static string Name(CreatureKind k) => k switch
        {
            CreatureKind.Crawler => "Crawler", CreatureKind.Husk => "Husk", CreatureKind.Spitter => "Spitter", CreatureKind.Mauler => "Mauler",
            CreatureKind.Broodsac => "Broodsac", CreatureKind.Colossus => "Colossus", CreatureKind.Hive => SE.Runtime.UI.ModeNames.Hive,
            CreatureKind.Leaper => "Leaper", CreatureKind.Bloater => "Bloater", CreatureKind.Screamer => "Screamer", CreatureKind.Heart => SE.Runtime.UI.ModeNames.Heart, _ => "Creature",
        };
    }

    /// <summary>
    /// The snapshot's 'horde' block (server sim/horde.js hordeWire): wave counter and phase, countdown, creatures left,
    /// score, hives with their corrupted-ground radius, threat clusters, tunnelling warnings, elite levels and statistics.
    /// </summary>
    public sealed class HordeState
    {
        public const int Prep = 0, Breather = 1, Wave = 2, Over = 3;
        /// <summary>A nest on the wire: Flag 0 a hive, 1 the Heart (Purge), 2 a burned nest's rot drying up.</summary>
        public struct Hive { public int Id; public float X, Z; public int Radius, Hp, Flag; }
        public struct VersusTeam { public int Team, Kills, Spite, Alive; }
        /// <summary>Modes (server horde.js MODE_INDEX) and difficulty tiers (DIFF_INDEX).</summary>
        public const int Survival = 0, Holdout = 1, Purge = 2, Versus = 3, Outbreak = 4;
        public static readonly string[] ModeNames = { "Survival", "Holdout", "Purge", "Versus", "Outbreak" };
        public static readonly string[] TierNames = { "Recruit", "Veteran", "Nightmare", "Apocalypse" };
        public struct Threat { public float X, Z; public int Count, Heavy; }
        /// <summary>
        /// A Blight lane map's approach (server horde.js wire 'ln', once a second): its gate (X, Z), the point before it
        /// (AX, AZ: the way the horde comes in), the wave it opens and its state: 0 not open yet, 1 open, 2 the next wave
        /// comes through it, 3 the current wave is coming through it.
        /// </summary>
        public struct Lane { public float X, Z, AX, AZ; public int State, Opens; public string Name; }
        /// <summary>
        /// blightally (server hordeRewards.js): one option of a breather reward. Kind (REWARD_KINDS: 0 squad, 1 armour,
        /// 2 cache; fb/mire 2026-12-28 dropped the turret section, the upgrade and the barrage), its amount, the title and
        /// the detail line the server wrote.
        /// </summary>
        public struct RewardOption { public int Kind, Amount; public string Title, Detail; }
        /// <summary>A seat's open breather reward (wire 'rw'): the wave it follows, the picked index (-1 open) and three options.</summary>
        public sealed class RewardOffer { public int Civ, Wave, Picked = -1; public readonly RewardOption[] Options = new RewardOption[3]; public int Count; }
        public const int RewardSquad = 0, RewardArmour = 1, RewardCache = 2;
        public const int LaneClosed = 0, LaneOpen = 1, LaneNext = 2, LaneActive = 3;

        public bool Active;
        public int WaveNo, Phase, Countdown, Left, Live, Cap, Total, Score, Survived;
        public float Level;
        public bool BossNext;
        /// <summary>Mode and tier; Holdout's last wave (0 otherwise); Purge's hives left, Heart shield % (-1: no Heart) and Heart health %.</summary>
        public int Mode, Tier = 1, FinalWave, HivesLeft, HeartShield = -1, HeartHp;
        /// <summary>
        /// blightcore (server hordeDirector.js): the wave director's size of the next wave in creatures (between waves; 0
        /// when unknown), an endless Survival run, the wave it was relieved on, and the seconds until the relief column
        /// arrives during Survival's last stand (-1 otherwise).
        /// </summary>
        public int NextSize, RelievedOn, ReliefIn = -1;
        public bool Endless;
        /// <summary>blightatmo (server hordeDirector.nightFor, wire 'nt'): the next wave (between waves) or this one comes after dark.</summary>
        public bool NightNext;
        /// <summary>mire2: the mutations (server mireMutations.js, bits in MutationNames order): this wave's, the next wave's
        /// (announced through the breather) and the lobby's standing modifier; the digging Delvers (x, z, goal x, goal z,
        /// rising, tenths left) and the flank's lane this wave (-1 none, 99 off a lane).</summary>
        public int Mutations, MutationsNext, Modifier, FlankLane = -1;
        public struct Dig { public float X, Z, GX, GZ; public bool Rising; public float Left; }
        public readonly List<Dig> Digs = new List<Dig>();
        public static readonly string[] MutationNames = { "Fast Tide", "Armoured Hides", "Night of the Swarm", "Acid Rain", "Splitting Dead", "Swollen Hives" };
        public static readonly string[] MutationTexts =
        {
            SE.Runtime.UI.ModeNames.Enemy + " runs a fifth faster this wave.", "Creatures and strains come a third tougher.",
            "Night falls and swarms fill the sky. Bring anti-aircraft guns and machine guns.", "Corrosive rain eats at every structure while the wave lasts. Keep engineers repairing.",
            "Strains burst into three times the tar, and Brutes split in two when they fall.", "Every hive sends a quarter more strains, and the wave comes down every open approach.",
        };
        /// <summary>The names of a set of mutation bits, joined ("Fast Tide, Acid Rain"); empty for none.</summary>
        public static string MutationList(int bits, string sep = ", ")
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < MutationNames.Length; i++) if ((bits & (1 << i)) != 0) { if (sb.Length > 0) sb.Append(sep); sb.Append(MutationNames[i]); }
            return sb.ToString();
        }
        public readonly List<VersusTeam> Teams = new List<VersusTeam>();
        /// <summary>The run's end (set with the 'over' phase): won, and how.</summary>
        public bool Won;
        public string How = "";
        public int Killed, HivesBurned, Risen, Lost, Peak, Cleared, Bosses;
        public readonly List<Hive> Hives = new List<Hive>();
        public readonly List<Threat> Threats = new List<Threat>();
        public readonly List<Vector2> Burrows = new List<Vector2>();
        public readonly List<Lane> Lanes = new List<Lane>();
        /// <summary>The open breather rewards, one per seat (the HUD shows its own: <see cref="RewardFor"/>); bumped on change.</summary>
        public readonly List<RewardOffer> Rewards = new List<RewardOffer>();
        public int RewardRevision;
        long rewardKey;
        /// <summary>Bumped when a lane's state changes (the HUD text and the ground chevrons follow it).</summary>
        public int LaneRevision;
        public readonly Dictionary<int, int> Elite = new Dictionary<int, int>();
        /// <summary>Bumped when the hive list (positions or blight radii) changes: the corrupted ground is rebuilt.</summary>
        public int HiveRevision;
        public float ReceivedAt;
        /// <summary>The Mire's density field (R7 R8 R21 R56: 'mf' deltas, 'mk' keyframes, 'mfc' constants; MireField).</summary>
        public readonly MireField Mire = new MireField();
        /// <summary>This match's Blight is the Mire (the server sent its field or constants).</summary>
        public bool IsMire;
        /// <summary>The worms (server mireWorm.js wormWire 'wm'; drawn by MireWorms). Reused records, no allocation.</summary>
        public readonly List<MireWorms.Info> Worms = new List<MireWorms.Info>();
        /// <summary>Spore Spires (server mireSpires.js spireWire 'sp'; drawn by MireSpires). Reused records, no allocation.</summary>
        public readonly List<MireSpires.Info> Spires = new List<MireSpires.Info>();
        /// <summary>The Mire's live moves (server mireMoves.js movesWire 'mv'; MireMoves, HordeTelegraphs, HordeMinimap). Reused records.</summary>
        public readonly List<MireMoves.Info> Moves = new List<MireMoves.Info>();
        string hiveKey = "";

        public void Reset()
        {
            Active = false; WaveNo = Phase = Countdown = Left = Live = Total = Score = Survived = 0;
            Mode = FinalWave = HivesLeft = HeartHp = NextSize = RelievedOn = 0; ReliefIn = -1; Endless = false; NightNext = false; Mutations = MutationsNext = Modifier = 0; FlankLane = -1; Digs.Clear(); Tier = 1; HeartShield = -1; Teams.Clear(); Won = false; How = "";
            Hives.Clear(); Threats.Clear(); Burrows.Clear(); Elite.Clear(); hiveKey = ""; HiveRevision++; Lanes.Clear(); LaneRevision++;
            Mire.Clear(); IsMire = false; Worms.Clear(); Spires.Clear(); Moves.Clear();
            Rewards.Clear(); rewardKey = 0; RewardRevision++;
        }

        public void Apply(JObject h, float time)
        {
            if (h == null) return;
            Active = true;
            ReceivedAt = time;
            WaveNo = ProtocolDecoder.Int(h["w"]);
            Phase = ProtocolDecoder.Int(h["ph"]);
            Countdown = ProtocolDecoder.Int(h["t"]);
            Left = ProtocolDecoder.Int(h["left"]);
            Live = ProtocolDecoder.Int(h["live"]);
            Cap = ProtocolDecoder.Int(h["cap"], 160);
            Total = ProtocolDecoder.Int(h["total"]);
            Score = ProtocolDecoder.Int(h["sc"]);
            Survived = ProtocolDecoder.Int(h["st"]);
            Level = ProtocolDecoder.Float(h["lvl"]);
            BossNext = ProtocolDecoder.Int(h["boss"]) == 1;
            Mode = ProtocolDecoder.Int(h["md"]);
            Tier = ProtocolDecoder.Int(h["df"], 1);
            FinalWave = ProtocolDecoder.Int(h["wv"]);
            HivesLeft = ProtocolDecoder.Int(h["hl"]);
            HeartShield = h["hs"] != null ? ProtocolDecoder.Int(h["hs"]) : -1;
            HeartHp = ProtocolDecoder.Int(h["hh"]);
            NextSize = ProtocolDecoder.Int(h["nx"]);
            Endless = ProtocolDecoder.Int(h["en"]) == 1;
            NightNext = ProtocolDecoder.Int(h["nt"]) == 1;
            Mutations = MutationsNext = Modifier = 0;
            if (h["mu"] is JArray mu && mu.Count >= 3) { Mutations = ProtocolDecoder.Int(mu[0]); MutationsNext = ProtocolDecoder.Int(mu[1]); Modifier = ProtocolDecoder.Int(mu[2]); }
            FlankLane = h["fk"] != null ? ProtocolDecoder.Int(h["fk"]) : -1;
            Digs.Clear();
            if (h["sd"] is JArray sd)
                foreach (var t in sd)
                    if (t is JArray a && a.Count >= 6)
                        Digs.Add(new Dig { X = ProtocolDecoder.Float(a[0]), Z = ProtocolDecoder.Float(a[1]), GX = ProtocolDecoder.Float(a[2]), GZ = ProtocolDecoder.Float(a[3]), Rising = ProtocolDecoder.Int(a[4]) == 1, Left = ProtocolDecoder.Int(a[5]) * .1f });
            RelievedOn = ProtocolDecoder.Int(h["rv"]);
            ReliefIn = h["rl"] != null ? ProtocolDecoder.Int(h["rl"]) : -1;
            if (h["won"] != null) { Won = ProtocolDecoder.Int(h["won"]) == 1; How = ProtocolDecoder.Str(h["how"]) ?? ""; }
            ApplyRewards(h["rw"] as JArray);
            Teams.Clear();
            if (h["vs"] is JArray vs)
                foreach (var t in vs)
                    if (t is JArray a && a.Count >= 4)
                        Teams.Add(new VersusTeam { Team = ProtocolDecoder.Int(a[0]), Kills = ProtocolDecoder.Int(a[1]), Spite = ProtocolDecoder.Int(a[2]), Alive = ProtocolDecoder.Int(a[3]) });
            if (h["hv"] is JArray hv)
            {
                Hives.Clear();
                var key = new System.Text.StringBuilder();
                foreach (var t in hv)
                {
                    if (!(t is JArray a) || a.Count < 5) continue;
                    var hive = new Hive { Id = ProtocolDecoder.Int(a[0]), X = ProtocolDecoder.Float(a[1]), Z = ProtocolDecoder.Float(a[2]), Radius = ProtocolDecoder.Int(a[3]), Hp = ProtocolDecoder.Int(a[4]),
                        Flag = a.Count > 5 ? ProtocolDecoder.Int(a[5]) : 0 };
                    Hives.Add(hive);
                    key.Append(hive.Id).Append(':').Append(hive.X).Append(':').Append(hive.Radius).Append(':').Append(hive.Flag).Append(',');
                }
                string k = key.ToString();
                if (k != hiveKey) { hiveKey = k; HiveRevision++; }
            }
            Threats.Clear();
            if (h["th"] is JArray th)
                foreach (var t in th)
                    if (t is JArray a && a.Count >= 4)
                        Threats.Add(new Threat { X = ProtocolDecoder.Float(a[0]), Z = ProtocolDecoder.Float(a[1]), Count = ProtocolDecoder.Int(a[2]), Heavy = ProtocolDecoder.Int(a[3]) });
            Burrows.Clear();
            if (h["bw"] is JArray bw)
                foreach (var t in bw)
                    if (t is JArray a && a.Count >= 2) Burrows.Add(new Vector2(ProtocolDecoder.Float(a[0]), ProtocolDecoder.Float(a[1])));
            if (h["el"] is JObject el)
            {
                Elite.Clear();
                foreach (var p in el) if (int.TryParse(p.Key, out int id)) Elite[id] = ProtocolDecoder.Int(p.Value);
            }
            if (h["ln"] is JArray ln)
            {
                var names = h["lnn"] as JArray;
                bool changed = ln.Count != Lanes.Count;
                for (int i = 0; i < ln.Count; i++)
                {
                    if (!(ln[i] is JArray a) || a.Count < 6) continue;
                    var lane = new Lane { X = ProtocolDecoder.Float(a[0]), Z = ProtocolDecoder.Float(a[1]), AX = ProtocolDecoder.Float(a[2]), AZ = ProtocolDecoder.Float(a[3]),
                        State = ProtocolDecoder.Int(a[4]), Opens = ProtocolDecoder.Int(a[5]), Name = names != null && i < names.Count ? ProtocolDecoder.Str(names[i]) ?? "" : "" };
                    if (i < Lanes.Count) { if (Lanes[i].State != lane.State) changed = true; Lanes[i] = lane; }
                    else Lanes.Add(lane);
                }
                if (changed) LaneRevision++;
            }
            // the Mire: constants with the econ block, the field as a keyframe (on joining) and / or a delta
            if (h["mfc"] is JArray mfc) { Mire.ApplyConstants(mfc); IsMire = true; }
            string mk = h["mk"]?.Type == JTokenType.String ? (string)h["mk"] : null, mf = h["mf"]?.Type == JTokenType.String ? (string)h["mf"] : null;
            if (mk != null || mf != null) { IsMire = true; Mire.Apply(mk, mf, time); }
            // the worms: [id, phase, seconds into it, its length, x0, z0, x1, z1, apex, mass %, health %] (absent: none)
            Worms.Clear();
            if (h["wm"] is JArray wm)
                foreach (var t in wm)
                {
                    if (!(t is JArray a) || a.Count < 11) continue;
                    Worms.Add(new MireWorms.Info
                    {
                        Id = ProtocolDecoder.Int(a[0]), Phase = ProtocolDecoder.Int(a[1]), Elapsed = ProtocolDecoder.Float(a[2]), Duration = ProtocolDecoder.Float(a[3]),
                        X0 = ProtocolDecoder.Float(a[4]), Z0 = ProtocolDecoder.Float(a[5]), X1 = ProtocolDecoder.Float(a[6]), Z1 = ProtocolDecoder.Float(a[7]),
                        Apex = ProtocolDecoder.Float(a[8]), Mass = ProtocolDecoder.Float(a[9]) * .01f, Health = ProtocolDecoder.Float(a[10]) * .01f, At = time,
                    });
                }
            // Spore Spires: [unit id, x, z, health %, grown %, state (0 growing, 1 standing, 2 burning, 3 withering)] (absent: none)
            Spires.Clear();
            if (h["sp"] is JArray sp)
                foreach (var t in sp)
                {
                    if (!(t is JArray a) || a.Count < 6) continue;
                    Spires.Add(new MireSpires.Info
                    {
                        Id = ProtocolDecoder.Int(a[0]), X = ProtocolDecoder.Float(a[1]), Z = ProtocolDecoder.Float(a[2]),
                        Health = ProtocolDecoder.Float(a[3]) * .01f, Grown = ProtocolDecoder.Float(a[4]) * .01f, State = ProtocolDecoder.Int(a[5]),
                    });
                }
            // the Mire's moves: [id, kind, phase, seconds into it x10, its length x10, source x, z, target x, z, centre x, z, progress %] (absent: none)
            Moves.Clear();
            if (h["mv"] is JArray mv)
                foreach (var t in mv)
                {
                    if (!(t is JArray a) || a.Count < 12) continue;
                    Moves.Add(new MireMoves.Info
                    {
                        Id = ProtocolDecoder.Int(a[0]), Kind = ProtocolDecoder.Int(a[1]), Phase = ProtocolDecoder.Int(a[2]),
                        Elapsed = ProtocolDecoder.Float(a[3]) * .1f, Length = ProtocolDecoder.Float(a[4]) * .1f,
                        SX = ProtocolDecoder.Float(a[5]), SZ = ProtocolDecoder.Float(a[6]), X = ProtocolDecoder.Float(a[7]), Z = ProtocolDecoder.Float(a[8]),
                        CX = ProtocolDecoder.Float(a[9]), CZ = ProtocolDecoder.Float(a[10]), Progress = ProtocolDecoder.Float(a[11]) * .01f, At = time,
                    });
                }
            if (h["stats"] is JObject st)
            {
                Killed = ProtocolDecoder.Int(st["killed"]); HivesBurned = ProtocolDecoder.Int(st["hives"]); Risen = ProtocolDecoder.Int(st["risen"]);
                Lost = ProtocolDecoder.Int(st["lost"]); Peak = ProtocolDecoder.Int(st["peak"]); Cleared = ProtocolDecoder.Int(st["cleared"]); Bosses = ProtocolDecoder.Int(st["bosses"]);
            }
        }

        public int EliteOf(int id) => Elite.TryGetValue(id, out int e) ? e : 0;

        /// <summary>
        /// The breather rewards on the wire ('rw': [[civ, wave, picked, [kind, amount, title, detail] x3]], absent when none
        /// are open). Parsed only when a seat, wave or pick changes (a signature of the numbers), so the strings are read
        /// once per offer, not per snapshot.
        /// </summary>
        void ApplyRewards(JArray rw)
        {
            long key = 17;
            if (rw != null) foreach (var t in rw) if (t is JArray a && a.Count >= 3) unchecked { key = key * 1000003L ^ (ProtocolDecoder.Int(a[0]) * 7919L + ProtocolDecoder.Int(a[1]) * 31L + ProtocolDecoder.Int(a[2], -1) + 2); }
            if (key == rewardKey) return;
            rewardKey = key; RewardRevision++;
            Rewards.Clear();
            if (rw == null) return;
            foreach (var t in rw)
            {
                if (!(t is JArray a) || a.Count < 4) continue;
                var o = new RewardOffer { Civ = ProtocolDecoder.Int(a[0]), Wave = ProtocolDecoder.Int(a[1]), Picked = ProtocolDecoder.Int(a[2], -1) };
                for (int i = 3; i < a.Count && o.Count < 3; i++)
                    if (a[i] is JArray x && x.Count >= 4)
                        o.Options[o.Count++] = new RewardOption { Kind = ProtocolDecoder.Int(x[0]), Amount = ProtocolDecoder.Int(x[1]), Title = ProtocolDecoder.Str(x[2]) ?? "", Detail = ProtocolDecoder.Str(x[3]) ?? "" };
                if (o.Count > 0) Rewards.Add(o);
            }
        }

        /// <summary>The open breather reward of seat <paramref name="civ"/>, or null.</summary>
        public RewardOffer RewardFor(int civ)
        {
            foreach (var o in Rewards) if (o.Civ == civ) return o;
            return null;
        }

        /// <summary>"the North Pass and the Mill Bridge": the lanes in the given state, or "" (lane maps only; called when the banner changes).</summary>
        public string LaneNames(int state)
        {
            var names = new List<string>();
            foreach (var l in Lanes) if (l.State == state && !string.IsNullOrEmpty(l.Name)) names.Add(l.Name);
            if (names.Count <= 1) return names.Count == 1 ? names[0] : "";
            return string.Join(", ", names.GetRange(0, names.Count - 1)) + " and " + names[names.Count - 1];
        }

        /// <summary>An Outbreak: The Blight is a side show in a normal match (no wave banners, a compact badge).</summary>
        public bool IsOutbreak => Active && Mode == Outbreak;
        public string ModeName => Mode >= 0 && Mode < ModeNames.Length ? ModeNames[Mode] : "Survival";
        public string TierName => Tier >= 0 && Tier < TierNames.Length ? TierNames[Tier] : "Veteran";

        /// <summary>0 (calm) to 1 (a big wave on top of you): drives the music, the gloom and the camera.</summary>
        public float Pressure => !Active ? 0f : Phase == Wave ? Mathf.Clamp01(.45f + .55f * Live / Mathf.Max(20f, Cap * .6f)) : Phase == Over ? 0f : Mathf.Clamp01(.15f + .25f * Live / Mathf.Max(20f, Cap * .6f));
    }
}
