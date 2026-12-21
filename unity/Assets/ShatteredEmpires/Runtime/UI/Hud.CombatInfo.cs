using System.Collections.Generic;
using SE.Core.Protocol;
using UnityEngine;

namespace SE.Runtime.UI
{
    /// <summary>
    /// What a unit is good and bad against, its armour by facing and its key numbers, for hover cards, the selection panel
    /// and the training wedges' side card (UI pass 2026-12-12; combat's counter web in docs/balance/DESIGN.md §2 and the
    /// armour table in docs/balance/CATALOG.md).
    /// <list type="bullet">
    /// <item>Armour comes from the unit definition the server sends (<c>UNITS[type].armour {front, side, rear, top}</c>) when
    /// present; until then from <see cref="ArmourFallback"/>, a copy of server/sim/armour.js ARMOUR (requested in REQUESTS.md).</item>
    /// <item>Stats (health, range, weapon, speed) always come from the definitions, so balance changes show up by themselves.</item>
    /// </list>
    /// Every string is built once per type and cached.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Beats / loses to, per unit type (DESIGN.md §2 roles and the counter web).</summary>
        static readonly Dictionary<string, (string beats, string losesTo)> Counters = new Dictionary<string, (string, string)>
        {
            // counters pass (2026-12-20): rewritten from the cost-equal counter matrix (docs/feedback/2026-12-18/progress/counters.md)
            ["militia"] = ("anti-armour squads, field guns, scout buggies, air defence vehicles", "rifles, mortars, machine-gun vehicles, all armour"),
            ["rifle_squad"] = ("anti-armour squads, militia, field guns, air defence and missile trucks that let it close", "mortars, special forces, machine-gun vehicles, tanks, IFVs, artillery; its rifles cannot hurt tanks or aircraft"),
            ["anti_armor"] = ("every vehicle: tanks, IFVs, carriers, armoured cars, field guns; its launchers outreach a tank gun", "rifles, militia, special forces, mortars, artillery, aircraft; slow, and its rockets barely hurt infantry"),
            ["special_forces"] = ("infantry, anti-armour squads, mortars, gun crews, scouting", "every armoured vehicle, artillery, detection"),
            ["engineer"] = ("nothing: it builds, repairs and clears", "everything; keep it behind the line"),
            ["mortar_team"] = ("infantry in the open or dug in: shells shred squads", "any vehicle, special forces, aircraft; it must stop and set up"),
            ["sp_artillery"] = ("infantry and anti-armour squads at long range, light vehicles", "tanks, IFVs, field guns, aircraft"),
            ["missile_battery"] = ("buildings, defences and set-up guns at long range", "moving vehicles, anything within 3.5 hexes, aircraft"),
            ["scout_buggy"] = ("scouting: the longest sight on the ground", "almost everything armed; keep it out of fights"),
            ["armored_car"] = ("infantry, technicals, buggies, mortars", "anti-armour squads, IFVs, carriers, tanks, field guns, helicopters"),
            ["technical"] = ("infantry in the open, mortars, raids on economy", "armoured cars, IFVs, tanks, anti-armour squads, helicopters"),
            ["mech_infantry"] = ("infantry, light vehicles, helicopters (autocannon)", "IFVs, tanks, anti-armour squads, field guns, artillery"),
            ["exo_infantry"] = ("infantry, light vehicles, carriers, artillery, helicopters (autocannon)", "tanks, anti-armour squads, field guns"),
            ["tank"] = ("infantry, light and medium vehicles, artillery, structures", "anti-armour squads, field guns, helicopters, Warthogs, one-way drones"),
            ["autonomous_tank"] = ("tanks, IFVs, infantry, artillery and light vehicles", "anti-armour squads, field guns, helicopters, Warthogs, one-way drones; it sees poorly without spotters"),
            ["field_gun"] = ("armour at long range: tanks, autonomous tanks, IFVs, carriers, armoured cars", "infantry of every kind, aircraft; it must stop and set up"),
            ["helicopter"] = ("tanks and every other vehicle, artillery, anti-armour squads", "air defence, fighter jets, IFV and carrier autocannons; slow against infantry"),
            ["fighter"] = ("armour, columns, artillery", "air defence, fighter jets; it cannot hit aircraft"),
            ["bomber"] = ("columns, artillery, structures", "air defence, fighter jets"),
            ["jet_fighter"] = ("helicopters, Warthogs, bombers, drones, other fighter jets and incoming missiles", "air defence; its missiles barely hurt ground targets"),
            ["oneway_drone"] = ("tanks and heavy armour (top attack), guns and artillery", "air defence, infantry; light vehicles shrug it off"),
            ["air_defense"] = ("helicopters, Warthogs, bombers, drones and missiles", "any ground force: its flak barely hurts troops"),
            ["recon_drone"] = ("nothing: it spots and detects", "air defence"),
        };

        /// <summary>server/sim/armour.js ARMOUR (2026-12-12), used only while the definitions carry no <c>armour</c>.</summary>
        static readonly Dictionary<string, (int front, int side, int rear)> ArmourFallback = new Dictionary<string, (int, int, int)>
        {
            ["tank"] = (15, 9, 6), ["autonomous_tank"] = (15, 10, 6), ["exo_infantry"] = (8, 5, 4), ["mech_infantry"] = (7, 5, 3),
            ["armored_car"] = (4, 3, 2), ["sp_artillery"] = (6, 4, 3), ["air_defense"] = (4, 3, 2), ["scout_buggy"] = (1, 1, 1), ["technical"] = (2, 1, 1),
            ["missile_battery"] = (2, 2, 1), ["supply_truck"] = (1, 1, 1), ["field_gun"] = (4, 0, 0),
        };

        readonly Dictionary<string, string> armourText = new Dictionary<string, string>(), countersText = new Dictionary<string, string>(),
            statsText = new Dictionary<string, string>();

        // the definitions the text caches were built from: a new match (new welcome) may bring rebalanced defs
        object cachedDefs;

        /// <summary>Clears every definitions text cache when the session's definitions object changed (one reference compare).</summary>
        void CheckDefsCaches()
        {
            var defs = Defs;
            if (ReferenceEquals(defs, cachedDefs)) return;
            cachedDefs = defs;
            armourText.Clear(); countersText.Clear(); statsText.Clear();
            structureInfoText.Clear(); tierUnlockText.Clear(); unitInfoText.Clear(); upgradeLineText.Clear();
        }

        /// <summary>"Armour: front 15 · side 9 · rear 6 — flank it" for vehicles, or null.</summary>
        string ArmourText(string type)
        {
            CheckDefsCaches();
            if (string.IsNullOrEmpty(type)) return null;
            if (armourText.TryGetValue(type, out var cached)) return cached;
            int f, s, r;
            var a = Defs?["UNITS"]?[type]?["armour"];
            if (a != null) { f = ProtocolDecoder.Int(a["front"]); s = ProtocolDecoder.Int(a["side"]); r = ProtocolDecoder.Int(a["rear"]); }
            else if (ArmourFallback.TryGetValue(type, out var fb)) (f, s, r) = fb;
            else { armourText[type] = null; return null; }
            string text = s == 0 && r == 0 ? $"Gun shield {f} at the front only: exposed from the sides"
                : $"Armour front {f} · side {s} · rear {r}" + (f >= 2 * r && f >= 6 ? " · hit it from the side or rear" : "");
            armourText[type] = text;
            return text;
        }

        /// <summary>"Strong vs … · weak vs …", or null for a type with no entry.</summary>
        string CountersText(string type)
        {
            if (string.IsNullOrEmpty(type)) return null;
            if (countersText.TryGetValue(type, out var cached)) return cached;
            string text = Counters.TryGetValue(type, out var c) ? $"Strong vs {c.beats} · weak vs {c.losesTo}" : null;
            countersText[type] = text;
            return text;
        }

        /// <summary>"Health 495 · range 3.5 · cannon · speed 1.1", from the definitions.</summary>
        string StatsText(string type)
        {
            CheckDefsCaches();
            if (string.IsNullOrEmpty(type)) return null;
            if (statsText.TryGetValue(type, out var cached)) return cached;
            var d = Defs?["UNITS"]?[type];
            if (d == null) return null;   // not cached: the definitions may arrive later
            var parts = new List<string>(5);
            int hp = ProtocolDecoder.Int(d["hp"]);
            if (hp > 0) parts.Add("Health " + hp);
            float range = ProtocolDecoder.Float(d["range"]);
            if (range > 0) parts.Add("range " + range.ToString("0.#"));
            float min = ProtocolDecoder.Float(d["minRange"]);
            if (min > 0) parts.Add("not within " + min.ToString("0.#"));
            string weapon = ProtocolDecoder.Str(d["weapon"]);
            if (!string.IsNullOrEmpty(weapon)) parts.Add(weapon.Replace('_', ' '));
            float speed = ProtocolDecoder.Float(d["speed"]);
            if (speed > 0) parts.Add("speed " + speed.ToString("0.#"));
            string text = parts.Count > 0 ? string.Join(" · ", parts) : null;
            statsText[type] = text;
            return text;
        }

        /// <summary>The side-card help of a training wedge: counters, armour and stats, one per line.</summary>
        readonly Dictionary<string, string> structureInfoText = new Dictionary<string, string>();

        /// <summary>
        /// A building's numbers for the wheel side card, from its definition: health, weapon and damage, range, the hexes of
        /// territory it claims, vision, garrison room, and what it trains (units whose <c>facility</c> is this building).
        /// </summary>
        string StructureInfo(string key)
        {
            CheckDefsCaches();
            if (string.IsNullOrEmpty(key)) return null;
            if (structureInfoText.TryGetValue(key, out var cached)) return cached;
            var d = Defs?["BUILDINGS"]?[key];
            if (d == null) return null;
            var parts = new List<string>(6);
            int hp = ProtocolDecoder.Int(d["hp"]);
            if (hp > 0) parts.Add("Health " + hp);
            int atk = ProtocolDecoder.Int(d["attack"]);
            if (atk > 0)
            {
                string weapon = ProtocolDecoder.Str(d["weapon"]);
                parts.Add((string.IsNullOrEmpty(weapon) ? "machine gun" : weapon.Replace('_', ' ')) + " " + atk + " damage");
            }
            float range = ProtocolDecoder.Float(d["range"]);
            if (range > 0) parts.Add("range " + range.ToString("0.#"));
            int claims = ProtocolDecoder.Int(d["claims"]);
            if (claims > 0) parts.Add($"claims {claims} hex{(claims == 1 ? "" : "es")} around it");
            int garrison = ProtocolDecoder.Int(d["garrison"]);
            if (garrison > 0) parts.Add($"holds {garrison} squads");
            string line = parts.Count > 0 ? string.Join(" · ", parts) : null;
            // what it trains
            var trains = new List<string>(6);
            if (Defs?["UNITS"] is Newtonsoft.Json.Linq.JObject units)
                foreach (var p in units.Properties())
                    if (ProtocolDecoder.Str(p.Value?["facility"]) == key && !ProtocolDecoder.Bool(p.Value?["auto"])) trains.Add(ProtocolDecoder.Str(p.Value?["name"], p.Name));
            string text = trains.Count > 0 ? (line != null ? line + "\n" : "") + "Trains " + string.Join(", ", trains) : line;
            structureInfoText[key] = text;
            return text;
        }

        readonly Dictionary<int, string> tierUnlockText = new Dictionary<int, string>();

        /// <summary>"Unlocks units: … · facilities: …" for the tier upgrade's side card (definitions with that <c>tier</c>).</summary>
        string TierUnlocks(int tier)
        {
            CheckDefsCaches();
            if (tierUnlockText.TryGetValue(tier, out var cached)) return cached;
            if (!(Defs?["UNITS"] is Newtonsoft.Json.Linq.JObject units)) return null;
            var u = new List<string>(8);
            foreach (var p in units.Properties())
                if (ProtocolDecoder.Int(p.Value?["tier"], 1) == tier && !ProtocolDecoder.Bool(p.Value?["auto"])) u.Add(ProtocolDecoder.Str(p.Value?["name"], p.Name));
            var b = new List<string>(8);
            if (Defs?["BUILDINGS"] is Newtonsoft.Json.Linq.JObject buildings)
                foreach (var p in buildings.Properties())
                    if (ProtocolDecoder.Int(p.Value?["tier"], 1) == tier) b.Add(ProtocolDecoder.Str(p.Value?["name"], p.Name));
            string text = (u.Count > 0 ? "Unlocks units: " + string.Join(", ", u) : "") + (b.Count > 0 ? (u.Count > 0 ? "\n" : "") + "Unlocks buildings: " + string.Join(", ", b) : "");
            if (text.Length == 0) text = null;
            tierUnlockText[tier] = text;
            return text;
        }

        readonly Dictionary<string, string> unitInfoText = new Dictionary<string, string>();
        string UnitInfo(string type)
        {
            CheckDefsCaches();
            if (string.IsNullOrEmpty(type)) return null;
            if (unitInfoText.TryGetValue(type, out var cached)) return cached;
            var lines = new List<string>(3);
            foreach (var l in new[] { CountersText(type), ArmourText(type), StatsText(type) }) if (!string.IsNullOrEmpty(l)) lines.Add(l);
            string text = lines.Count > 0 ? string.Join("\n", lines) : null;
            if (Defs?["UNITS"]?[type] != null) unitInfoText[type] = text;   // cached once the definitions are in
            return text;
        }
    }
}
