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
    /// <item>fb/turrets (2026-12-26): the sandbag positions are gone. An empty defence slot (a blue outline on the ground,
    /// CityRenderer.DefenceSlots) opens the perimeter wheel with its own first wedge: build a turret here (cost, time, and
    /// "Requires a Tier II base" until it can; server command perimeterTurret {site, slot}, RULESET.perimeterPost).</item>
    /// <item>The path choice cards name each path's role and what it counters, with its three levels, cost and build time.</item>
    /// <item>An upgrade shows what changes: the current level against the next (its new ability, health, damage, range).</item>
    /// <item>A field defense's era level shows the same current-against-next numbers.</item>
    /// </list>
    /// The visible change on the model is CityRenderer.UpgradeKit.cs (the head by path and level, its props, the level
    /// badge and blast-block ring).
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Feedback captures (GameBootstrap.FeedbackShots 'turret'): open a building's wheel as a click would, hold one
        /// wedge hovered (null: none), enter a sub-ring by item id, close it.</summary>
        public void FbOpenBuilding(int id) => OpenBuildingWheel(new[] { id });
        /// <summary>fb/turrets: open the perimeter wheel on an empty defence slot, as a click on its outline does.</summary>
        public void FbOpenSlot(int site, int slot) => OpenPerimeterWheel(site, 0, slot);
        public void FbHover(string itemId) { if (wheel != null) wheel.FbHoverId = itemId; }
        public bool FbEnter(string itemId) => wheel != null && wheel.EnterItem(itemId);
        public void FbClose() { if (wheel != null) wheel.FbHoverId = null; CloseWheel(); }

        /// <summary>
        /// fixall (2026-12-27, the user: "improve the turret building UI so that it's clear but not so busy ... When I click on a
        /// turret just show that one"): tells CityRenderer.DefenceSlots how loudly to draw the empty slots this frame. A slot
        /// clicked (or its wheel open): only that slot. A turret clicked: no slots at all, the turret's wheel is the subject.
        /// The base wheel open, or the base selected: that base's slots in full, locked and road-blocked ones included. The
        /// build wheel open: every base's. Otherwise the slots stay quiet and brighten only as the pointer comes near.
        /// </summary>
        void PublishSlotFocus(bool active)
        {
            int emphasis = -1, focusSite = -1, focusSlot = -1;
            if (active && commander != null)
            {
                bool open = wheel != null && wheel.IsOpen;
                if (commander.SelectedDefenceSlot > 0) { focusSite = commander.SelectedObjective; focusSlot = commander.SelectedDefenceSlot; }
                else if (open && wheelKind == "perimeter") { focusSite = wheelSite; focusSlot = wheelDefSlot > 0 ? wheelDefSlot : 0; }
                else if (open && wheelKind == "base") emphasis = wheelSite;
                else if (open && wheelKind == "build") emphasis = 0;
                else if (commander.SelectedObjective != 0) emphasis = commander.SelectedObjective;
                else if (commander.SelectedBuildings.Count == 1)
                    foreach (int id in commander.SelectedBuildings)
                        if (session.Structures.Buildings.TryGetValue(id, out var b) && b.Type == "city_turret" && b.PerimeterSlot > 0) { focusSite = b.City; focusSlot = 0; }
            }
            SE.Runtime.Cities.CityRenderer.SlotEmphasis = emphasis;
            SE.Runtime.Cities.CityRenderer.SlotFocusSite = focusSite;
            SE.Runtime.Cities.CityRenderer.SlotFocus = focusSlot;
        }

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

        /// <summary>fb/turrets: the empty defence slot `slot` of a site (ObjectiveSite.DefenceSlots): position and state
        /// (0 ready, 1 the base's tier is too low, 2 a road crosses it). False when the slot is not empty or not sent.</summary>
        bool SlotAt(in ObjectiveSite site, int slot, out float x, out float z, out int state)
        {
            x = z = 0; state = -1;
            var d = site.DefenceSlots;
            if (d == null) return false;
            for (int i = 0; i + 4 < d.Length; i += 5)
                if ((int)d[i] == slot) { x = d[i + 1]; z = d[i + 2]; state = (int)d[i + 4]; return true; }
            return false;
        }

        /// <summary>fb/turrets: the gate turrets (defence slots 5 and 6) the perimeter purchase lays and that are not standing.</summary>
        int GateTurretsMissing(int siteId)
        {
            int have = 0;
            foreach (var b in session.Structures.Buildings.Values)
                if (b.City == siteId && (b.Owner == session.CivId || b.Owner >= 0 && !session.IsHostile(b.Owner)) && b.Type == "city_turret" && (b.PerimeterSlot == 5 || b.PerimeterSlot == 6)) have++;   // fb/allybuild: a teammate's gate turret counts (server slotPiece)
            return Mathf.Max(0, 2 - have);
        }

        /// <summary>The perimeter purchase has something to do: a gate turret is missing, there is no wall or it is breached.</summary>
        bool PerimeterWorkDue(in ObjectiveSite site) => GateTurretsMissing(site.Id) > 0 || site.Wall == 0 || site.WallBreaches > 0;

        /// <summary>
        /// fb/turrets (2026-12-26; the user: "clear blue outlines with a defense symbol on the ground of where to build"):
        /// build a machine-gun turret on an empty defence slot (server command perimeterTurret, RULESET.perimeterPost). Disabled
        /// with the reason (the base tier, a road) until it can be; the server's own refusal (no room, hostile troops) shows if one comes back.
        /// </summary>
        RadialItem SlotTurretItem(int siteId, int slot)
        {
            var post = Defs?["RULESET"]?["perimeterPost"];
            int tier = ProtocolDecoder.Int(post?["tier"], 2);
            int State() => session.Objectives.TryGetValue(siteId, out var s) && SlotAt(s, slot, out _, out _, out int st) ? st : -1;
            bool gate = slot >= 5;
            return new RadialItem
            {
                Id = "dslot:" + slot, Icon = "defense", Title = gate ? $"Gate turret on slot {slot}" : $"Turret on slot {slot}",   // fb/jank: one click builds it (was Confirm: a second press)
                Cost = post?["cost"], Seconds = ProtocolDecoder.Int(post?["time"], 22),
                Detail = () => "Picks a path",   // short: the ring centre holds three lines (the full text is on the side card)
                Info = () => "A concrete machine-gun emplacement on this defence slot. Once built it picks a path:\n"
                    + string.Join("\n", (TurretPaths?.Properties() ?? Enumerable.Empty<JProperty>()).Select(p =>
                        $"{ProtocolDecoder.Str(p.Value["name"], p.Name)}: {ProtocolDecoder.Str(p.Value["role"], "")}, counters {ProtocolDecoder.Str(p.Value["counters"], "?").ToLowerInvariant()}"))
                    + "\nThe four outer slots open at a Tier " + Tier(tier) + " base; the two beside the gates come with the city perimeter.",
                Enabled = () => State() == 0,
                Reason = () =>
                {
                    int st = State();
                    if (st < 0) return "A turret stands on this slot";
                    if (st == 1) return BaseLock(gate ? 1 : tier);
                    if (st == 2) return "A road crosses this slot";
                    return "Click: the turret goes up here";
                },
                Click = _ =>
                {
                    // fb/polishmove: the site shows at once (a predicted ghost), not a server tick and a snapshot later
                    SE.Runtime.Cities.CityRenderer.PredictTurret(siteId, slot);
                    Send(new JObject { ["c"] = "perimeterTurret", ["site"] = siteId, ["slot"] = slot }, $"Turret going up on defence slot {slot}",
                        r => { if (r.Error != null) SE.Runtime.Cities.CityRenderer.CancelTurretPrediction(siteId, slot); });
                    CloseWheel();
                },
            };
        }

        /// <summary>The hover card's role line for a perimeter turret (null for anything else): its path's role and counters, or asks for a path.</summary>
        string PerimeterRole(in BuildingRecord b)
        {
            if (b.PerimeterSlot <= 0 || SE.Runtime.PerfFlags.OffTurretUi || b.Type != "city_turret") return null;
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
