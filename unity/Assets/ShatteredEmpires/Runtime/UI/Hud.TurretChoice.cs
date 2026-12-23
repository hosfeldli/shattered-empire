using System.Collections.Generic;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Turret choice pass (2026-12-23; the user: "Improve the turret choice and upgrade experience. There are sandbag
    /// placements that never become turrets but are clickable, which is confusing").
    /// <list type="bullet">
    /// <item>A perimeter sandbag position opens the perimeter wheel with its own first wedge: build a turret here (cost,
    /// time, and "Requires a Tier II base" until it can; server command perimeterTurret, RULESET.perimeterPost).</item>
    /// <item>The path choice cards name each path's role and what it counters, with its three levels, cost and build time.</item>
    /// <item>An upgrade shows what changes: the current level against the next (its new ability, health, damage, range).</item>
    /// <item>A field defense's era level shows the same current-against-next numbers.</item>
    /// </list>
    /// The visible change on the model is CityRenderer.UpgradeKit.cs (the head by path and level, its props, the level
    /// badge and blast-block ring): a converted sandbag position becomes a turret model.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Feedback captures (GameBootstrap.FeedbackShots 'turret'): open a building's wheel as a click would, hold one
        /// wedge hovered (null: none), enter a sub-ring by item id, close it.</summary>
        public void FbOpenBuilding(int id) => OpenBuildingWheel(new[] { id });
        public void FbHover(string itemId) { if (wheel != null) wheel.FbHoverId = itemId; }
        public bool FbEnter(string itemId) => wheel != null && wheel.EnterItem(itemId);
        public void FbClose() { if (wheel != null) wheel.FbHoverId = null; CloseWheel(); }

        JObject TurretPaths => Defs?["RULESET"]?["perimeterPaths"] as JObject;

        // what each level adds (server PERIMETER_LEVEL_GAIN; the defaults match it)
        float GainHp => ProtocolDecoder.Float(Defs?["RULESET"]?["perimeterGain"]?["hp"], .3f);
        float GainAttack => ProtocolDecoder.Float(Defs?["RULESET"]?["perimeterGain"]?["attack"], .25f);
        float GainRange => ProtocolDecoder.Float(Defs?["RULESET"]?["perimeterGain"]?["range"], .35f);

        /// <summary>A defense's numbers at a level: health, damage, range (level 1 is the definition's own).</summary>
        string DefenseStats(int hp, float attack, float range, int level)
        {
            int l = Mathf.Max(1, level) - 1;
            return $"health {Mathf.RoundToInt(hp * (1f + GainHp * l))} · damage {attack * (1f + GainAttack * l):0.#} · range {range + GainRange * l:0.0#}";
        }

        /// <summary>The side card of a path choice: role, what it counters, its stats and its three levels.</summary>
        string PathInfo(string key)
        {
            var p = TurretPaths?[key];
            if (p == null || SE.Runtime.PerfFlags.OffTurretUi) return null;
            var sb = new StringBuilder();
            sb.Append(ProtocolDecoder.Str(p["role"], "")).Append(" · counters ").Append(ProtocolDecoder.Str(p["counters"], "?").ToLowerInvariant()).Append('\n');
            int hp = ProtocolDecoder.Int(Defs?["BUILDINGS"]?["city_turret"]?["hp"], 360);
            sb.Append("Level I: ").Append(DefenseStats(hp, ProtocolDecoder.Float(p["attack"]), ProtocolDecoder.Float(p["range"]), 1)).Append('\n');
            var levels = p["levels"] as JArray;
            if (levels != null) for (int i = 0; i < levels.Count; i++) sb.Append(UpgradeRoman[i + 1]).Append(": ").Append((string)levels[i]).Append('\n');
            sb.Append("The path is permanent; levels II and III need eras II and III.");
            return sb.ToString();
        }

        /// <summary>The side card of a turret upgrade: what it is now and what the next level gives.</summary>
        string TurretUpgradeInfo(string path, int level)
        {
            var p = TurretPaths?[path];
            if (p == null || SE.Runtime.PerfFlags.OffTurretUi) return null;
            var levels = p["levels"] as JArray;
            int hp = ProtocolDecoder.Int(Defs?["BUILDINGS"]?["city_turret"]?["hp"], 360);
            float atk = ProtocolDecoder.Float(p["attack"]), rng = ProtocolDecoder.Float(p["range"]);
            var sb = new StringBuilder();
            sb.Append(ProtocolDecoder.Str(p["role"], "")).Append(" · counters ").Append(ProtocolDecoder.Str(p["counters"], "?").ToLowerInvariant()).Append('\n');
            sb.Append("Now ").Append(UpgradeRoman[Mathf.Clamp(level, 1, 3)]).Append(": ").Append(DefenseStats(hp, atk, rng, level)).Append('\n');
            if (level >= 3) { sb.Append("Fully upgraded."); return sb.ToString(); }
            sb.Append("Next ").Append(UpgradeRoman[level + 1]).Append(": ").Append((string)levels?.ElementAtOrDefault(level) ?? "").Append('\n');
            sb.Append("   ").Append(DefenseStats(hp, atk, rng, level + 1));
            return sb.ToString();
        }

        /// <summary>
        /// The first wedge of the perimeter wheel opened from a sandbag position: build a turret on it. Disabled with the
        /// reason (the base tier) until it can be; the server's own refusal (no room) shows if one comes back.
        /// </summary>
        RadialItem SandbagTurretItem(BuildingRecord bag, int siteId)
        {
            int id = bag.Id, slot = bag.PerimeterSlot;
            var post = Defs?["RULESET"]?["perimeterPost"];
            int tier = ProtocolDecoder.Int(post?["tier"], 2);
            BuildingRecord Now() => session.Structures.Buildings.TryGetValue(id, out var b) ? b : bag;
            bool TierOk() => session.Objectives.TryGetValue(siteId, out var s) && s.Tier >= tier;
            return new RadialItem
            {
                Id = "sandbag:" + id, Icon = "guard_post", Title = $"Turret on sandbags {slot}", Confirm = true,
                Cost = post?["cost"], Seconds = ProtocolDecoder.Int(post?["time"], 22),
                Detail = () => "A turret that picks a path",   // short: the ring centre holds three lines (the full text is on the side card)
                Info = () => "Replaces these sandbags with a machine-gun turret that then picks a path: anti-air, anti-infantry or anti-vehicle.\n"
                    + "Every sandbag position can hold a turret from a Tier " + Tier(tier) + " base.\n"
                    + string.Join("\n", (TurretPaths?.Properties() ?? Enumerable.Empty<JProperty>()).Select(p =>
                        $"{ProtocolDecoder.Str(p.Value["name"], p.Name)}: {ProtocolDecoder.Str(p.Value["role"], "")}, counters {ProtocolDecoder.Str(p.Value["counters"], "?").ToLowerInvariant()}")),
                Enabled = () => TierOk() && Now().Done && Now().Project == null,
                Reason = () =>
                {
                    if (!TierOk()) return $"Requires a Tier {Tier(tier)} base";
                    if (!Now().Done) return "Still under construction";
                    if (Now().Project != null) return "The position is busy";
                    return "Click twice: the sandbags make way for the turret";
                },
                Click = _ => { Send(new JObject { ["c"] = "perimeterTurret", ["id"] = id }, $"Turret going up on sandbag position {slot}"); CloseWheel(); },
            };
        }

        /// <summary>The hover card's role line for a perimeter piece (null for anything else): a sandbag position says it takes a
        /// turret (and when), a perimeter turret names its path's role and counters, or asks for a path.</summary>
        string PerimeterRole(in BuildingRecord b)
        {
            if (b.PerimeterSlot <= 0 || SE.Runtime.PerfFlags.OffTurretUi) return null;
            if (b.Type == "barricade")
            {
                if (b.Owner != session.CivId) return "Sandbag position · low cover for infantry";
                int tier = ProtocolDecoder.Int(Defs?["RULESET"]?["perimeterPost"]?["tier"], 2);
                bool ok = session.Objectives.TryGetValue(b.City, out var s) && s.Tier >= tier;
                return ok ? "Sandbag position · click to build a turret on it" : $"Sandbag position · takes a turret at a Tier {Tier(tier)} base";
            }
            if (b.Type != "city_turret") return null;
            var p = string.IsNullOrEmpty(b.Path) ? null : TurretPaths?[b.Path];
            if (p == null) return b.Owner == session.CivId ? "Perimeter turret · click to choose its path" : "Perimeter turret · machine gun";
            return $"{ProtocolDecoder.Str(p["name"], b.Path)} turret · counters {ProtocolDecoder.Str(p["counters"], "?").ToLowerInvariant()}";
        }

        /// <summary>A field defense's era level, current against next (the 'defense' building levels); null for other buildings.</summary>
        string DefenseLevelInfo(string type, int current)
        {
            var d = Defs?["BUILDINGS"]?[type];
            if (d == null || ProtocolDecoder.Str(d["levels"]?["effect"]) != "defense") return null;
            int hp = ProtocolDecoder.Int(d["hp"]);
            float atk = ProtocolDecoder.Float(d["attack"]), rng = ProtocolDecoder.Float(d["range"]);
            int max = ProtocolDecoder.Int(d["levels"]?["max"], 3);
            if (atk <= 0) return $"Now level {current}: health {Mathf.RoundToInt(hp * (1f + GainHp * (current - 1)))}" + (current < max ? $"\nNext level {current + 1}: health {Mathf.RoundToInt(hp * (1f + GainHp * current))}" : "");
            return $"Now level {current}: {DefenseStats(hp, atk, rng, current)}" + (current < max ? $"\nNext level {current + 1}: {DefenseStats(hp, atk, rng, current + 1)}" : "\nFully upgraded.");
        }
    }
}
