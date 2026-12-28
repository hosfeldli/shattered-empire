using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Base menu rework (2026-11-20, Ticket 3, docs/gameplay-overhaul/BASE_MENU_REWORK.md). The headquarters wheel
    /// (tier upgrade on top with the era glyph, scout buggy and militia each with its upgrade line immediately to its
    /// left, the engineer panel, build perimeter while incomplete; the two bottom segments unused), the production
    /// building wheel (building upgrade on top, four units each with its upgrade to its left), the outpost wheel (tier,
    /// militia, buggies, three plots, garrison) and the perimeter wheel (each turret's path, the centre turret, rebuild).
    /// Server commands: unitUpgrade, engineerUpgrade, centreTurret, perimeterUpgrade, upgradeBuilding.
    /// </summary>
    public sealed partial class Hud
    {
        static readonly string[] UpgradeRoman = { "", "I", "II", "III" };

        /// <summary>True when building b trains unit type (its definition, and an outpost's tier gate: server trainsAt).</summary>
        bool TrainsHere(in BuildingRecord b, string type)
        {
            var d = Defs?["BUILDINGS"]?[b.Type];
            if (!(d?["trains"] is JArray trains) || !trains.Any(t => (string)t == type)) return false;
            int gate = ProtocolDecoder.Int(d["trainsAt"]?[type], 1);
            return Mathf.Max(1, b.Level) >= gate;
        }

        static RadialItem Angled(RadialItem item, float angle) { if (item != null) item.Angle = angle; return item; }

        // ------------------------------------------------------------------ command layout (2026-12-14, Halo Wars-style)
        /// <summary>
        /// What a building, base or outpost offers, in fixed places (user, 2026-12-14: "upgrades on the left, units on
        /// the right, aligned rows"). <see cref="Top"/> is the structure's own upgrade (era level, base tier); row i of
        /// <see cref="Right"/> is a unit (then other commands: engineers, garrison, missile) and row i of
        /// <see cref="Left"/> is that unit's upgrade line (then other upgrades and plots). A null keeps its row empty, so
        /// the same building always shows the same layout. The wheel (<see cref="WheelItems"/>) and the selection
        /// panel's command grid (Hud.CommandGrid.cs) are both laid out from this.
        /// </summary>
        sealed class CommandLayout
        {
            public RadialItem Top;
            public readonly List<RadialItem> Left = new List<RadialItem>(), Right = new List<RadialItem>();
            public string LeftLabel = "Upgrades", RightLabel = "Units";
            /// <summary>Commands that take a free wheel segment when there is one (a garrison; the panel shows it in its own block).</summary>
            public readonly List<RadialItem> Spare = new List<RadialItem>();
            /// <summary>Hidden items the wheel still needs (the base's pad entry).</summary>
            public readonly List<RadialItem> Hidden = new List<RadialItem>();
            /// <summary>R49: row i's four upgrade lines when <see cref="Left"/>[i] is a unit's line group (the grid shows a strip with level pips); else null.</summary>
            public readonly List<RadialItem[]> Lines = new List<RadialItem[]>();
            public int Rows => Mathf.Max(Left.Count, Right.Count);

            /// <summary>A unit row: <paramref name="unit"/> on the right, its upgrade group on the left and the group's lines for the grid.</summary>
            public void UnitRow(RadialItem unit, RadialItem group, RadialItem[] lines)
            {
                while (Lines.Count < Left.Count) Lines.Add(null);
                Right.Add(unit);
                Left.Add(group);
                Lines.Add(group != null ? lines : null);
            }
        }

        /// <summary>
        /// The wheel for a layout: the top segment holds <see cref="CommandLayout.Top"/>; the right column runs down the
        /// right half (40°, 80°, 120°, 160°) and the left column down the left half (320°, 280°, 240°, 200°), so a unit and
        /// its upgrade sit at the same height and keep their digits (units 2–5, their upgrades 9–6). When the two columns
        /// need more than the eight side segments, the units run clockwise from 40° and the left column moves into one
        /// Upgrades sub-ring at 320°.
        /// </summary>
        static List<RadialItem> WheelItems(CommandLayout layout)
        {
            var items = new List<RadialItem>();
            int left = layout.Left.Count, right = layout.Right.Count;
            while (left > 0 && layout.Left[left - 1] == null) left--;
            var used = new bool[RadialMenu.Segments];
            bool paging = false;
            if (left + right <= RadialMenu.Segments - 1)
            {
                if (layout.Top != null) { items.Add(Angled(layout.Top, 0f)); used[0] = true; }
                for (int i = 0; i < right; i++) if (layout.Right[i] != null) { items.Add(Angled(layout.Right[i], 40f * (i + 1))); used[i + 1] = true; }
                for (int i = 0; i < left; i++) if (layout.Left[i] != null) { items.Add(Angled(layout.Left[i], 360f - 40f * (i + 1))); used[RadialMenu.Segments - 1 - i] = true; }
            }
            else
            {
                // more than eight: the structure's upgrade keeps the top, the units run clockwise from 40° and every
                // left-column item (the unit upgrades) moves into one Upgrades sub-ring at 320°, the top of the left half
                // (a roster of more than seven pages instead, clockwise from the top)
                paging = right + (layout.Top != null ? 1 : 0) + (left > 0 ? 1 : 0) > RadialMenu.Segments;
                if (layout.Top != null) { items.Add(Angled(layout.Top, 0f)); layout.Top.Angle = paging ? (float?)null : 0f; used[0] = true; }
                for (int i = 0; i < right; i++)
                {
                    var r = layout.Right[i];
                    if (r == null) continue;
                    r.Angle = paging ? (float?)null : 40f * (i + 1);
                    if (!paging) used[i + 1] = true;
                    items.Add(r);
                }
                var upgrades = new List<RadialItem>();
                foreach (var u in layout.Left) if (u != null) { u.Angle = null; upgrades.Add(u); }
                if (upgrades.Count > 0)
                {
                    items.Add(new RadialItem
                    {
                        Id = "upgrades", Icon = "upgrade", Title = layout.LeftLabel, Angle = paging ? (float?)null : 320f,
                        Detail = () => "Every unit's upgrade line, in the panel's order (the panel shows them all at once)",
                        Visible = () => { foreach (var u in upgrades) if (u.Visible?.Invoke() ?? true) return true; return false; },
                        Children = () => upgrades,
                    });
                    used[RadialMenu.Segments - 1] = true;
                }
            }
            // spare commands (a garrison) take a free segment, clockwise from the top; with no room the panel still has them
            foreach (var s in layout.Spare)
            {
                if (s == null) continue;
                if (paging) { s.Angle = null; items.Add(s); continue; }
                int free = Array.IndexOf(used, false);
                if (free < 0) continue;
                used[free] = true;
                items.Add(Angled(s, RadialMenu.SegmentAngle(free)));
            }
            items.AddRange(layout.Hidden);
            return items;
        }

        // ------------------------------------------------------------------ headquarters wheel
        CommandLayout BaseLayout(ObjectiveSite site)
        {
            int siteId = site.Id;
            var hq = HqOf(siteId);
            int[] host = hq.Id != 0 ? new[] { hq.Id } : Array.Empty<int>();
            // 2026-12-19: with the technical the two columns outgrow the eight side segments, so the unit upgrades and the
            // perimeter share the Upgrades sub-ring (WheelItems)
            var layout = new CommandLayout { LeftLabel = "Upgrades · perimeter" };
            // the tier upgrade disappears once the base is fully upgraded
            if (site.Tier < 3) layout.Top = BaseUpgrade(site);
            // R49: rows militia, scout buggy, technical (2026-12-19), engineers (their four lines are bought here), centre turret
            foreach (string type in TrainList(hq.Id != 0 ? hq.Type : "town", "militia", "scout_buggy", "technical"))
                layout.UnitRow(TrainItem(type, host), UnitUpgradeGroup(type, host, out var lines), lines);
            layout.UnitRow(EngineersItem(siteId, 0f), UnitUpgradeGroup("engineer", host, out var engLines, siteId), engLines);
            // the perimeter is built here (and upgraded by clicking it); the centre turret beside it
            layout.Right.Add(hq.Id != 0 ? CentreTurretItem(siteId) : null);
            // fb/allybuild (A1): shown whenever the perimeter has work to do. It was hidden once six perimeter pieces stood
            // (DefenseCount < 6), so a base whose six defence slots all held turrets but had no wall (Tier II+) had no way to build one
            layout.Left.Add(PerimeterWorkDue(site) ? PerimeterItem(site) : null);
            if (site.Wall > 0) layout.Left.Add(WallsItem(site));   // fb/citywalls: the walls raised a level
            layout.Hidden.Add(PadEntryItem(siteId));
            return layout;
        }

        List<RadialItem> BaseMenuItems(ObjectiveSite site) => WheelItems(BaseLayout(site));

        /// <summary>A building type's trained units in definition order (the fallback when the definitions are missing).</summary>
        string[] TrainList(string buildingType, params string[] fallback) =>
            Defs?["BUILDINGS"]?[buildingType]?["trains"] is JArray list && list.Count > 0 ? list.Select(t => (string)t).ToArray() : fallback;

        /// <summary>No wedge: a pad clicked on the base enters its facility ring through this hidden item (the pads view is gone).</summary>
        RadialItem PadEntryItem(int siteId) => new RadialItem
        {
            Id = "pads", Icon = "build", Title = "Pad", Angle = 0f,
            Visible = () => false,
            Children = () =>
            {
                baseSubRing = "pads";
                int slot = wheelEnteredSlot != 0 ? wheelEnteredSlot : commander.SelectedRingSlot;
                if (slot != 0) commander.SelectRingSlot(siteId, slot);
                return FacilityItems(siteId, slot);
            },
        };

        /// <summary>The centre circle under the base name: the base's Materials and Energy income.</summary>
        string BaseIncomeLine(int siteId)
        {
            var (m, e) = BaseIncome(siteId);
            return $"+{m * 60f:0} Materials/min · +{e * 60f:0} Energy/min";
        }

        // ------------------------------------------------------------------ per-building unit upgrades
        /// <summary>
        /// R49 (2026-12-18, docs/balance/UPGRADES.md): a unit's four upgrade lines, three levels each, on the buildings
        /// <paramref name="ids"/> that train it (the engineers: the headquarters of <paramref name="siteId"/>). Bought per
        /// building, a level applies to what that building trains and to the living units it made. Returns the group (the
        /// wheel opens the four lines as a sub-ring) and the lines in <paramref name="lines"/> (the selection panel's grid
        /// shows them as a strip of four tiles with level pips). Null when the unit has no lines.
        /// </summary>
        RadialItem UnitUpgradeGroup(string type, int[] ids, out RadialItem[] lines, int siteId = 0)
        {
            lines = null;
            if (!(Defs?["UNITS"]?[type]?["upgrades"] is JArray specs) || specs.Count == 0) return null;
            string facility = type == "engineer" ? "town" : "unit:" + type;
            BuildingRecord[] Hosts() => HostsFor(ids, facility);
            var list = new RadialItem[Mathf.Min(4, specs.Count)];
            for (int k = 0; k < list.Length; k++) list[k] = UpgradeLineItem(type, k, specs[k], Hosts, siteId);
            lines = list;
            string unitName = NameOf("UNITS", type);
            return new RadialItem
            {
                Id = "ugs:" + type, Icon = "upgrade", Title = unitName + " upgrades",
                Caption = () => { int n = 0; foreach (var l in list) n += l.Pips?.Invoke() ?? 0; return n > 0 ? n + "/" + (3 * list.Length) : null; },
                Detail = () =>
                {
                    var sb = new System.Text.StringBuilder(unitName).Append(':');
                    foreach (var l in list)
                    {
                        int lv = Mathf.Clamp(l.Pips?.Invoke() ?? 0, 0, 3);
                        sb.Append(' ').Append(l.Title).Append(' ').Append(lv > 0 ? UpgradeRoman[lv] : "–").Append(" ·");
                    }
                    sb.Length--;
                    return sb.Append("\nFour lines, three levels each · one upgrade at a time per building").ToString();
                },
                Progress = () => { float p = -1f; foreach (var l in list) p = Mathf.Max(p, l.Progress?.Invoke() ?? -1f); return p; },
                Children = () => list,
            };
        }

        /// <summary>One upgrade line (R49): the next level's cost, time and effect; the owned levels as pips.</summary>
        RadialItem UpgradeLineItem(string type, int k, JToken spec, Func<BuildingRecord[]> hosts, int siteId)
        {
            int unitTier = ProtocolDecoder.Int(Defs?["UNITS"]?[type]?["tier"], 1);
            bool engineers = type == "engineer";
            string name = ProtocolDecoder.Str(spec?["name"], "Upgrade"), desc = ProtocolDecoder.Str(spec?["desc"], "");
            var tiers = spec?["tiers"] as JArray;
            int Current() { var h = hosts(); if (h.Length == 0) return 0; int t = 3; foreach (var b in h) t = Mathf.Min(t, b.UnitUpgrade(type, k)); return t; }
            // fb/readable (2026-12-23): the next level's spec follows the live level (the sub-ring outlives a rebuild of the root)
            JToken NextSpec() { int c = Current(); return c < 3 ? tiers?.ElementAtOrDefault(c) : null; }
            int BaseTier() => engineers && session.Objectives.TryGetValue(siteId, out var s) ? s.Tier : 3;
            bool Free(BuildingRecord b, int c) => b.ResearchKind == null && b.UnitUpgrade(type, k) == c;
            BuildingRecord Researching() { foreach (var b in hosts()) if (b.ResearchKind == "unit" && b.ResearchKey == type && b.ResearchLine == k) return b; return default; }
            return new RadialItem
            {
                Id = "ugl:" + type + ":" + k, Icon = LineIcon(ProtocolDecoder.Str(spec?["key"], ""), type), Title = name,
                Name = () => Current() >= 3 ? $"{name} III · complete" : $"{name} {UpgradeRoman[Mathf.Clamp(Current() + 1, 1, 3)]}",
                CostNow = () => NextSpec()?["cost"], SecondsNow = () => ProtocolDecoder.Int(NextSpec()?["time"]),
                Caption = () => Current() > 0 ? UpgradeRoman[Current()] : null,
                Pips = Current, Level = Current,
                // a complete line stays in its place with three pips (the grid is a fixed 4×4); it is marked done
                Done = () => Current() >= 3,
                Detail = () => $"{NameOf("UNITS", type)} · {name}: {desc}" + (Current() < 3 ? $"\nLevel {UpgradeRoman[Mathf.Clamp(Current() + 1, 1, 3)]}: {ProtocolDecoder.Str(NextSpec()?["d"], "")}" : "")
                    + (engineers ? " · every engineer of this base" : hosts().Length > 1 ? $" · on {hosts().Length} buildings" : " · this building only"),
                Info = () => UpgradeLineText(type, k, tiers, Current()),
                Enabled = () =>
                {
                    int c = Current();
                    return c < 3 && Mathf.Max(c + 1, unitTier) <= Age + 1 && BaseTier() >= c + 1 && hosts().Any(b => Free(b, c));
                },
                Reason = () =>
                {
                    int c = Current();
                    if (c >= 3) return "Fully upgraded here";
                    var r = Researching();
                    if (r.Id != 0) return $"Upgrading · {r.ResearchPct}%";
                    if (hosts().Length == 0) return engineers ? "Needs an operational headquarters" : "Train it here first (needs the building's tier)";
                    if (Mathf.Max(c + 1, unitTier) > Age + 1) return EraLock(Mathf.Max(c + 1, unitTier));
                    if (BaseTier() < c + 1) return BaseLock(c + 1);
                    if (hosts().All(b => b.ResearchKind != null)) return "The building is researching another upgrade";
                    return "Visible on the unit · applies to units trained here";
                },
                Progress = () => { var r = Researching(); return r.Id != 0 ? r.ResearchPct / 100f : -1f; },
                Click = _ =>
                {
                    int c = Current();
                    foreach (var b in hosts())
                        if (Free(b, c))
                            Send(new JObject { ["c"] = "unitUpgrade", ["id"] = b.Id, ["unit"] = type, ["line"] = k }, $"{name} {UpgradeRoman[Mathf.Clamp(c + 1, 1, 3)]} started");
                },
            };
        }

        /// <summary>An upgrade line's icon (by its key; docs/balance/UPGRADES.md), else the unit's.</summary>
        static string LineIcon(string key, string unit)
        {
            switch (key)
            {
                case "flame": case "molotov": return "ug_flame";
                case "smoke": return "ug_smoke";
                case "grenades": case "charges": case "bombs": case "munitions": case "warhead": case "warheads": case "airburst": case "fuzes": return "bombard";
                case "dig": case "works": return "cover";
                case "marksman": case "optics": case "targeting": case "seeker": return "target";
                case "thermal": case "observer": case "recon": case "radar": case "mast": return "scan";
                case "camo": case "stealth": case "lowobs": case "smocks": case "lowfly": return "infiltrate";
                case "tandem": case "atgm": case "missile": case "rockets": case "recoilless": case "rail": case "sam": return "missile_launch";
                case "crew": case "drills": case "local": case "loader": return "army";
                case "armour": case "spaced": case "slat": case "vests": case "shield": case "cab": case "aps": case "reactive": case "tub": return "fortify";
                case "tyres": case "suspension": case "sprint": case "tractor": case "scoot": case "deploy": case "tanks": case "endurance": case "fuel": case "loiter": case "afterburner": return "move";
                case "hmg": case "ports": case "ammo": case "salvo": case "capacitor": case "racks": return "focus_fire";
                case "repair": case "workshop": case "maint": case "tools": return "repair";
                case "resupply": return "munitions";
                case "setup": return "hold";
                case "range": return "artillery";
                case "flares": case "ecm": return "intercept";
                case "ground": return "at_gun";
                case "bay": case "strike": return "strike";
                default: return unit;
            }
        }

        readonly Dictionary<string, string> upgradeLineText = new Dictionary<string, string>();

        /// <summary>"Owned · I: …\nNext · II: …\nIII: …" for an upgrade line; cached per line and owned level.</summary>
        string UpgradeLineText(string unit, int line, JArray tiers, int owned)
        {
            CheckDefsCaches();   // Hud.CombatInfo.cs
            if (tiers == null || tiers.Count == 0) return null;
            string key = unit + "|" + line + "|" + owned;
            if (upgradeLineText.TryGetValue(key, out var cached)) return cached;
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < tiers.Count && k < 3; k++)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(k < owned ? "Owned · " : k == owned ? "Next · " : "").Append(UpgradeRoman[k + 1]).Append(": ").Append(ProtocolDecoder.Str(tiers[k]?["d"], ""));
            }
            string text = sb.ToString();
            upgradeLineText[key] = text;
            return text;
        }

        /// <summary>Snapshot key of what the upgrade wedges show (rebuilds the ring when a tier or research changes).</summary>
        static string UpgradeKey(in BuildingRecord b)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(b.ResearchKind ?? "-").Append(b.ResearchKey).Append(b.ResearchLevel).Append(b.Path).Append(b.Gun);
            if (b.UnitUpgrades != null) foreach (var kv in b.UnitUpgrades.OrderBy(k => k.Key)) sb.Append(kv.Key).Append(kv.Value);
            return sb.ToString();
        }

        // ------------------------------------------------------------------ engineers
        IEnumerable<SE.Core.Units.UnitStore.Record> BaseEngineers(int siteId)
        {
            if (!session.Objectives.TryGetValue(siteId, out var site)) yield break;
            var store = session.Units;
            for (int s = 0; s < store.SlotCount; s++)
            {
                var u = store.Records[s];
                if (!u.InUse || u.Owner != session.CivId || (u.Flags & 4096) == 0 || !u.Motion.Present) continue;
                // the engineer's base: the nearest own operational headquarters
                int best = 0; float bestD = float.MaxValue;
                foreach (var o in session.Objectives.Values)
                {
                    if (!o.IsBase || o.Owner != session.CivId || !o.Operational) continue;
                    float dx = session.World.Grid.DxWrap(u.Motion.X, o.X), dz = o.Z - u.Motion.Z, d = dx * dx + dz * dz;
                    if (d < bestD) { bestD = d; best = o.Id; }
                }
                if (best == siteId) yield return u;
            }
        }

        RadialItem EngineersItem(int siteId, float angle) => new RadialItem
        {
            Id = "engineers", Icon = "engineer", Angle = angle,
            Name = () => session.Objectives.TryGetValue(siteId, out var s) ? $"Engineers · {s.Engineers}/{Mathf.Max(s.EngineerQuota, s.Engineers)}" : "Engineers",
            Badge = () => session.Objectives.TryGetValue(siteId, out var s) ? s.Engineers : 0,
            Caption = () => session.Objectives.TryGetValue(siteId, out var s) && s.EngineerLevel > 0 ? UpgradeRoman[Mathf.Clamp(s.EngineerLevel, 0, 3)] : null,
            Detail = () =>
            {
                if (!session.Objectives.TryGetValue(siteId, out var s)) return "";
                string next = s.EngineerNext >= 0 ? $" · next replacement in {Mathf.CeilToInt(s.EngineerNext)} s" : "";
                return $"Automatic: they build what you place and repair damaged structures (nearest, most damaged and safest first){next} · 3 / 5 / 8 by base tier";
            },
            Children = () => { baseSubRing = "engineers"; return EngineerPanel(siteId); },
        };

        /// <summary>The engineer panel: one wedge per engineer of this base (their upgrades: the headquarters' Engineers row).</summary>
        List<RadialItem> EngineerPanel(int siteId)
        {
            var list = new List<RadialItem>();
            // R49 (2026-12-18): the engineers' four upgrade lines sit on the headquarters' Engineers row (UnitUpgradeGroup)
            int k = 0;
            foreach (var u in BaseEngineers(siteId))
            {
                if (k++ >= 6) break;
                int id = u.Id;
                list.Add(new RadialItem
                {
                    Id = "engineer:" + id, Icon = "engineer",
                    Name = () => session.Units.TryGet(id, out var e) ? $"Engineer · {e.Hp}%" : "Engineer",
                    Detail = () => session.Units.TryGet(id, out var e) && (e.Flags & 256) != 0 ? "At work: building or repairing" : "Looking for work · repairs and builds automatically",
                    Reason = () => "Click to look at it (engineers work on their own)",
                    Click = _ => commander.SelectUnits(new[] { id }),
                });
            }
            return list;
        }

        // ------------------------------------------------------------------ production buildings
        /// <summary>
        /// A building selection's layout: the era level upgrade on top; per unit type (definition order, then any other
        /// type a mixed selection trains) the unit on the right and its upgrade line on the left; then the garrison and
        /// the missile on the right and any techs on the left. (fb/nooutpost: the Outpost and its build plots left the game.)
        /// </summary>
        CommandLayout BuildingLayout(BuildingRecord[] own)
        {
            var layout = new CommandLayout();
            if (own.Length == 0) return layout;
            int[] ids = own.Select(b => b.Id).ToArray();
            var trainers = own.Where(IsTrainer).Select(b => b.Id).ToArray();
            layout.Top = LevelUpgradeItem(ids);
            var types = new List<string>();
            foreach (var b in own)
                if (Defs?["BUILDINGS"]?[b.Type]?["trains"] is JArray trains)
                    foreach (var t in trains) { string key = (string)t; if (!types.Contains(key)) types.Add(key); }
            foreach (string type in types)
                layout.UnitRow(TrainItem(type, trainers), UnitUpgradeGroup(type, ids, out var lines), lines);
            // W4 garrison: one garrisonable structure selected (bunker, watchtower, barracks)
            if (own.Length == 1 && own[0].Done && GarrisonCapacity(own[0].Type) > 0) layout.Spare.Add(GarrisonWedge(own[0].Id, null));   // the panel has its own garrison block
            var silo = own.FirstOrDefault(b => b.Type == "missile_silo" && b.Done);
            if (silo.Id != 0) layout.Right.Add(MissileItem(silo.Id));
            var techs = TechItems(ids, new HashSet<string>(own.Where(b => b.Done).Select(b => b.Type)));
            if (techs.Count > 0)
            {
                while (layout.Left.Count < layout.Right.Count) layout.Left.Add(null);
                layout.Left.AddRange(techs);
            }
            return layout;
        }

        // ------------------------------------------------------------------ perimeter wheel (click a perimeter position)
        string PerimeterStructure(int siteId)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(Age).Append('|');
            if (session.Objectives.TryGetValue(siteId, out var s))
            {
                sb.Append(s.DefenseCount).Append(s.Tier).Append(s.Wall).Append(s.WallBreaches).Append('|');
                if (s.DefenceSlots != null) for (int i = 0; i + 4 < s.DefenceSlots.Length; i += 5) sb.Append((int)s.DefenceSlots[i]).Append((int)s.DefenceSlots[i + 4]).Append(';');
                sb.Append('|');
            }
            var hq = HqOf(siteId);
            sb.Append(hq.Gun).Append(UpgradeKey(hq)).Append('|');
            foreach (var b in session.Structures.Buildings.Values)
                if (b.City == siteId && b.Owner == session.CivId && b.PerimeterSlot > 0) sb.Append(b.Type == "city_turret" ? 't' : 's').Append(b.Id).Append(b.Level).Append(UpgradeKey(b)).Append(b.Done ? 'd' : 'u').Append(b.Project != null ? 'p' : '-').Append(',');
            return sb.ToString();
        }

        /// <summary>The perimeter wheel of a base: opened from one of its turrets (fromBuilding) or from an empty defence slot
        /// clicked in the world (fromSlot, fb/turrets), whose build wedge comes first.</summary>
        void OpenPerimeterWheel(int siteId, int fromBuilding, int fromSlot = 0)
        {
            if (!session.Objectives.TryGetValue(siteId, out var site)) return;
            CloseWheel();
            wheelKind = "perimeter"; wheelSite = siteId; wheelBuildings = new[] { fromBuilding }; wheelDefSlot = fromSlot;
            wheelStructure = PerimeterStructure(siteId); wheelStructureSnap = session.Snapshots;
            float x = site.X, z = site.Z;
            if (session.Structures.Buildings.TryGetValue(fromBuilding, out var from) && from.HasPosition) { x = from.X; z = from.Z; }
            bool slot = fromSlot > 0 && SlotAt(site, fromSlot, out x, out z, out _);
            if (!slot) { x = from.HasPosition ? from.X : site.X; z = from.HasPosition ? from.Z : site.Z; }
            wheel.Open(slot ? $"Defence slot {fromSlot} · {site.Name}" : from.HasPosition && from.PerimeterSlot > 0 ? $"Turret {from.PerimeterSlot} · {site.Name}" : "Perimeter · " + site.Name, slot ? "defense" : "fortify", PerimeterItems(siteId, fromBuilding, fromSlot), WorldAnchor(x, z, .3f));
            wheel.SubjectDetail = () => slot ? "An empty defence slot · build a turret on it, then choose its path" : "Each turret chooses one path: anti-air, flamethrower or anti-vehicle, three levels deep";
        }

        void RefreshPerimeterWheel()
        {
            if (!session.Objectives.TryGetValue(wheelSite, out var site) || !site.Operational) { CloseWheel(); return; }
            if (wheelStructureSnap == session.Snapshots) return;
            wheelStructureSnap = session.Snapshots;
            string structure = PerimeterStructure(wheelSite);
            if (structure == wheelStructure) return;
            wheelStructure = structure;
            if (wheel.Depth == 0) wheel.ReplaceRoot(PerimeterItems(wheelSite, wheelBuildings != null && wheelBuildings.Length > 0 ? wheelBuildings[0] : 0, wheelDefSlot));
        }

        int wheelDefSlot;

        List<RadialItem> PerimeterItems(int siteId, int fromBuilding = 0, int fromSlot = 0)
        {
            var list = new List<RadialItem>();
            if (fromSlot <= 0 && fromBuilding <= 0 && IsAllyBase(siteId)) return AllyBaseItems(siteId);   // fb/allybuild: a teammate's base (Hud.AllyBase.cs)
            // fixall (2026-12-27, the user: "When I click on a turret just show that one"): a slot or a turret clicked in the
            // world offers only itself. The base's other slots and turrets are a click away on the ground; the centre turret,
            // gate turrets and walls are on the base wheel.
            if (fromSlot > 0) { list.Add(SlotTurretItem(siteId, fromSlot)); return list; }
            if (fromBuilding > 0 && session.Structures.Buildings.TryGetValue(fromBuilding, out var own) && own.Type == "city_turret" && own.PerimeterSlot > 0)
            {
                var item = TurretItem(own, own.PerimeterSlot);
                item.Visible = null;   // a turret at level III still shows itself, greyed: "Fully upgraded"
                list.Add(item);
                return list;
            }
            // fb/turrets: the empty defence slots, the one clicked first (a turret on each, PERIMETER_POST)
            if (session.Objectives.TryGetValue(siteId, out var slots) && slots.DefenceSlots != null)
            {
                var d = slots.DefenceSlots;
                for (int pass = 0; pass < 2; pass++)
                    for (int i = 0; i + 4 < d.Length; i += 5)
                    {
                        int n = (int)d[i];
                        if ((n == fromSlot) != (pass == 0)) continue;
                        if (pass == 1 && list.Count >= 3) break;   // the ring keeps room for the turrets: the rest are a click away on the ground
                        list.Add(SlotTurretItem(siteId, n));
                    }
            }
            var turrets = session.Structures.Buildings.Values.Where(b => b.City == siteId && b.Owner == session.CivId && b.Type == "city_turret" && b.PerimeterSlot > 0)
                .OrderBy(b => b.PerimeterSlot).ToArray();
            // opened from a turret: that turret first, numbered by its position
            foreach (var t in turrets.Where(x => x.Id == fromBuilding)) list.Add(TurretItem(t, t.PerimeterSlot));
            foreach (var t in turrets.Where(x => x.Id != fromBuilding)) list.Add(TurretItem(t, t.PerimeterSlot));
            list.Add(CentreTurretItem(siteId));
            if (session.Objectives.TryGetValue(siteId, out var site) && PerimeterWorkDue(site)) list.Add(PerimeterItem(site));
            if (site.Wall > 0) list.Add(WallsItem(site));   // fb/citywalls
            return list;
        }

        RadialItem TurretItem(BuildingRecord t, int n)
        {
            int id = t.Id;
            var paths = Defs?["RULESET"]?["perimeterPaths"] as JObject;
            var costs = Defs?["RULESET"]?["perimeterCost"] as JArray;
            var times = Defs?["RULESET"]?["perimeterTime"] as JArray;
            BuildingRecord Now() => session.Structures.Buildings.TryGetValue(id, out var b) ? b : t;
            if (string.IsNullOrEmpty(t.Path))
                return new RadialItem
                {
                    Id = "turret:" + id, Icon = "guard_post", Title = $"Turret {n} · choose a path",
                    Detail = () => "A permanent choice for this turret: anti-air, flamethrower (anti-infantry) or anti-vehicle (three levels deep)",
                    Info = () => string.Join("\n", (paths?.Properties() ?? Enumerable.Empty<JProperty>()).Select(p => $"{ProtocolDecoder.Str(p.Value["name"], p.Name)}: {ProtocolDecoder.Str(p.Value["role"], "")}, counters {ProtocolDecoder.Str(p.Value["counters"], "?").ToLowerInvariant()}")),
                    Enabled = () => Now().Done,
                    Reason = () => Now().Done ? null : "Still under construction",
                    Progress = () => Now().ResearchKind == "path" ? Now().ResearchPct / 100f : -1f,
                    Children = () =>
                    {
                        var choices = new List<RadialItem>();
                        if (paths == null) return choices;
                        foreach (var p in paths.Properties())
                        {
                            string key = p.Name;
                            var levels = p.Value["levels"] as JArray;
                            choices.Add(new RadialItem
                            {
                                Id = "path:" + key, Icon = key == "aa" ? "aa" : key == "av" ? "at_gun" : key == "ai" ? "flame" : "guard_post", Title = ProtocolDecoder.Str(p.Value["name"], key), Confirm = true,
                                Cost = costs?.ElementAtOrDefault(0), Seconds = ProtocolDecoder.Int(times?.ElementAtOrDefault(0)),
                                Detail = () => $"{ProtocolDecoder.Str(p.Value["role"], "")} · counters {ProtocolDecoder.Str(p.Value["counters"], "?").ToLowerInvariant()}",
                                Info = () => PathInfo(key),
                                Enabled = () => Now().ResearchKind == null && Now().Done,
                                Reason = () => Now().ResearchKind != null ? $"Upgrading · {Now().ResearchPct}%" : "Click twice: the path is permanent",
                                Click = _ => { Send(new JObject { ["c"] = "perimeterUpgrade", ["id"] = id, ["path"] = key }, ProtocolDecoder.Str(p.Value["name"], key) + " path chosen"); wheel.Back(); },
                            });
                        }
                        return choices;
                    },
                };
            string path = t.Path;
            var spec = paths?[path];
            int level = Mathf.Max(1, t.Level), next = level + 1;
            var lv = spec?["levels"] as JArray;
            return new RadialItem
            {
                Id = "turret:" + id, Icon = path == "aa" ? "aa" : path == "av" ? "at_gun" : path == "ai" ? "flame" : "guard_post",
                Name = () => level >= 3 ? $"{ProtocolDecoder.Str(spec?["name"], path)} III · complete" : $"{ProtocolDecoder.Str(spec?["name"], path)} {UpgradeRoman[Mathf.Clamp(next, 1, 3)]}",
                Caption = () => UpgradeRoman[Mathf.Clamp(Mathf.Max(1, Now().Level), 1, 3)],
                Visible = () => Mathf.Max(1, Now().Level) < 3,   // a turret at level III offers nothing more
                Cost = level < 3 ? costs?.ElementAtOrDefault(next - 1) : null, Seconds = level < 3 ? ProtocolDecoder.Int(times?.ElementAtOrDefault(next - 1)) : 0,
                Detail = () => $"Turret {n} · " + (level < 3 ? $"{UpgradeRoman[level]} → {UpgradeRoman[next]}: " + ((string)lv?.ElementAtOrDefault(next - 1) ?? "") : string.Join(" · ", (lv ?? new JArray()).Select(l => (string)l))),
                Info = () => TurretUpgradeInfo(path, Mathf.Max(1, Now().Level)),
                Enabled = () => level < 3 && next <= Age + 1 && Now().ResearchKind == null,
                Reason = () =>
                {
                    if (level >= 3) return "Fully upgraded";
                    if (Now().ResearchKind != null) return $"Upgrading · {Now().ResearchPct}%";
                    if (next > Age + 1) return EraLock(next);
                    return null;
                },
                Progress = () => Now().ResearchKind == "path" ? Now().ResearchPct / 100f : -1f,
                Click = _ => Send(new JObject { ["c"] = "perimeterUpgrade", ["id"] = id }, "Turret upgrade started"),
            };
        }

        RadialItem CentreTurretItem(int siteId)
        {
            var spec = Defs?["RULESET"]?["centreTurret"];
            var levels = spec?["levels"] as JArray;
            var hq = HqOf(siteId);
            int gun = hq.Gun, next = gun + 1;
            var nextSpec = levels?.ElementAtOrDefault(next - 1);
            return new RadialItem
            {
                Id = "centre", Icon = "artillery",
                Name = () => gun >= 3 ? "Centre turret · complete" : "Centre turret: " + ProtocolDecoder.Str(nextSpec?["name"], "upgrade"),
                Caption = () => HqOf(siteId).Gun > 0 ? UpgradeRoman[Mathf.Clamp(HqOf(siteId).Gun, 0, 3)] : null,
                Visible = () => HqOf(siteId).Gun < 3,
                Cost = gun < 3 ? nextSpec?["cost"] : null, Seconds = gun < 3 ? ProtocolDecoder.Int(nextSpec?["time"]) : 0,
                Detail = () => "The headquarters' own gun on its roof (provisional) · " + (gun < 3 ? ProtocolDecoder.Str(nextSpec?["desc"], "") : "High-explosive shells, airburst fuze, heavy gun"),
                Enabled = () => gun < 3 && session.Objectives.TryGetValue(siteId, out var s) && s.Tier >= next && HqOf(siteId).ResearchKind == null,
                Reason = () =>
                {
                    if (gun >= 3) return "Fully upgraded";
                    var h = HqOf(siteId);
                    if (h.ResearchKind == "gun") return $"Upgrading · {h.ResearchPct}%";
                    if (session.Objectives.TryGetValue(siteId, out var s) && s.Tier < next) return BaseLock(next);
                    if (h.ResearchKind != null) return "The headquarters is researching another upgrade";
                    return null;
                },
                Progress = () => HqOf(siteId).ResearchKind == "gun" ? HqOf(siteId).ResearchPct / 100f : -1f,
                Click = _ => Send(new JObject { ["c"] = "centreTurret", ["site"] = siteId }, "Centre turret upgrade started"),
            };
        }
    }
}
