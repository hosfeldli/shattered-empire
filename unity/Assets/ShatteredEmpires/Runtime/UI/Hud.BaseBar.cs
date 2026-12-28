using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Input;
using SE.Runtime.Session;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// fb/upgrade1 (2026-12-28; the user: "Make the base perimeter UI easier, just put it at the bottom and put the upgrades
    /// to the left with the updated upgrade system"). One bar at the bottom centre while an own operational base (or its
    /// headquarters, or one of its perimeter turrets) is selected:
    /// <list type="bullet">
    /// <item>Upgrades (left): one icon per unit this base trains, its one upgrade (Hud.BaseMenu.cs UnitUpgradeItem). Lit when
    /// it can be bought, a progress line while it researches, a tick once every building here has it.</item>
    /// <item>Defences (right): the walls and gates (build, mend, raise), the two gate turrets, the centre gun and trenches on
    /// the top row; the four outer defence slots under them. An empty slot builds a turret in one click; a new turret's
    /// tile asks for its path (three cards pop up above it); a turret with a path upgrades in one click.</item>
    /// </list>
    /// Names, effects and costs are in the tooltips; the tiles carry an icon and at most a word. The Build · Terrain dock
    /// steps up above the bar while it shows. Built when the base's structure changes (checked once per snapshot); the tiles
    /// are sampled at 10 Hz and touch an element only when its value changed. No per-unit anything.
    /// </summary>
    public sealed partial class Hud
    {
        sealed class BarTile
        {
            public VisualElement Root, Bar, Fill;
            public IconElement Icon, Lock, Check;
            public Label Label, Num;
            public RadialItem Item;
            public Func<string> LabelText;
            public int Look = -1, Pct = -2;
            public string LabelShown, TipShown;
            public bool Hovered;
            public int Turret;   // a turret without a path: its tile opens the path cards
        }

        VisualElement baseBar, bbUpgradeTiles, bbTopRow, bbSlotRow, bbUpgradeSection, bbPop;
        Label bbDefenceHead;
        readonly List<BarTile> bbTiles = new List<BarTile>();
        int bbSite, bbKeySnap = -1, bbPopTurret;
        string bbKey;
        float bbSampleAt, bbDockShift = -1f;

        /// <summary>From BuildCommandUi: the bar and its path cards (hidden until a base is selected).</summary>
        void BuildBaseBar()
        {
            if (baseBar != null) return;
            baseBar = UiKit.Fx(UiKit.El("se-basebar", root), "se-fx--cup");
            bbUpgradeSection = UiKit.El("se-bb-section", baseBar);
            UiKit.Text("UPGRADES", "se-bb-head", bbUpgradeSection);
            bbUpgradeTiles = UiKit.El("se-bb-tiles se-bb-tiles--upgrades", bbUpgradeSection);
            UiKit.El("se-bb-divider", baseBar);
            var defences = UiKit.El("se-bb-section", baseBar);
            bbDefenceHead = UiKit.Text("DEFENCES", "se-bb-head", defences);
            bbTopRow = UiKit.El("se-bb-tiles", defences);
            bbSlotRow = UiKit.El("se-bb-tiles", defences);
            bbPop = UiKit.Fx(UiKit.El("se-bb-pop", root), "se-fx--cup");
            RegisterWheelKeepOut(baseBar);
            RegisterWheelKeepOut(bbPop);
        }

        /// <summary>The operational base the bar is for (0: none): the selected base (yours, or fb/allybuild a teammate's), or the base of
        /// the selected headquarters or perimeter turret of yours.</summary>
        int BaseBarSite()
        {
            if (session.Spectator || commander.Current != Commander.Mode.Select) return 0;
            int id = commander.SelectedObjective;
            if (id == 0 && commander.SelectedBuildings.Count == 1 && units.Selected.Count == 0)
                foreach (int b in commander.SelectedBuildings)
                    if (session.Structures.Buildings.TryGetValue(b, out var r) && r.Owner == session.CivId && (r.Type == "town" || r.Type == "city_turret" && r.PerimeterSlot > 0)) id = r.City;
            if (id == 0 || !session.Objectives.TryGetValue(id, out var s) || !s.IsBase || !s.Operational || s.Owner != session.CivId && !IsAllyBase(s)) return 0;
            return id;
        }

        void HideBaseBar()
        {
            if (baseBar == null) return;
            UiKit.Hide(baseBar);
            ClosePathCards();
            bbSite = 0; bbKey = null;
            ShiftDock(false);
        }

        /// <summary>Per frame from UpdateCommandUi (action ruleset, after the tool chip).</summary>
        void UpdateBaseBar(Vector2 pointer)
        {
            if (baseBar == null) return;
            int site = BaseBarSite();
            if (site == 0) { if (bbSite != 0 || UiKit.IsShown(baseBar)) HideBaseBar(); return; }
            if (site != bbSite || bbKeySnap != session.Snapshots)
            {
                bbKeySnap = session.Snapshots;
                string key = BaseBarKey(site);
                if (site != bbSite || key != bbKey) { bbSite = site; bbKey = key; BuildBaseBarTiles(site); }
            }
            UiKit.Show(baseBar);
            ShiftDock(true);
            // a click anywhere but the path cards (or the tile that opened them) closes them
            if (bbPopTurret != 0 && (InputFacade.LeftDown || InputFacade.RightDown) && !bbPop.worldBound.Contains(pointer) && !baseBar.worldBound.Contains(pointer)) ClosePathCards();
            if (bbPopTurret != 0 && (!session.Structures.Buildings.TryGetValue(bbPopTurret, out var pt) || !string.IsNullOrEmpty(pt.Path))) ClosePathCards();
            float now = Time.unscaledTime;
            if (now < bbSampleAt) return;
            bbSampleAt = now + GridSampleSeconds;
            foreach (var t in bbTiles) UpdateBarTile(t);
        }

        /// <summary>The Build · Terrain dock steps up above the bar while it shows (and back down after).</summary>
        void ShiftDock(bool up)
        {
            if (dock == null) return;
            float h = baseBar.resolvedStyle.height;
            float shift = up ? (float.IsNaN(h) || h <= 0 ? 132f : h) + 8f : 0f;
            if (Mathf.Abs(shift - bbDockShift) < .5f) return;
            bbDockShift = shift;
            dock.style.bottom = 16f + shift;
        }

        /// <summary>What the bar is built from: the perimeter (walls, slots, turrets and their levels), the base's trainers, the era.</summary>
        string BaseBarKey(int siteId)
        {
            var sb = new System.Text.StringBuilder(PerimeterStructure(siteId));
            sb.Append('#');
            // every turret of the base, a teammate's too (PerimeterStructure lists yours)
            foreach (var b in session.Structures.Buildings.Values)
                if (b.City == siteId && b.Type == "city_turret" && b.PerimeterSlot > 0) sb.Append(b.Id).Append(b.Owner).Append(b.Path).Append(b.Level).Append(b.Done ? 'd' : 'u').Append(';');
            sb.Append('#');
            foreach (var b in session.Structures.Buildings.Values)
                if (b.City == siteId && b.Owner == session.CivId && b.Done && Defs?["BUILDINGS"]?[b.Type]?["trains"] is JArray) sb.Append(b.Id).Append(':').Append(b.Level).Append(',');
            return sb.ToString();
        }

        void BuildBaseBarTiles(int siteId)
        {
            ClosePathCards();
            bbTiles.Clear();
            bbUpgradeTiles.Clear(); bbTopRow.Clear(); bbSlotRow.Clear();
            bbSampleAt = 0f;
            if (!session.Objectives.TryGetValue(siteId, out var site)) return;
            var hq = HqOf(siteId);
            bool ally = site.Owner != session.CivId;
            bbDefenceHead.text = ally ? "ALLY'S BASE · DEFENCES" : "DEFENCES";
            // upgrades: every unit this base's finished trainers make (the headquarters' first, then the engineers, then the rest by building)
            var trainers = new List<BuildingRecord>();
            foreach (var b in session.Structures.Buildings.Values)
                if (b.City == siteId && b.Owner == session.CivId && b.Done && Defs?["BUILDINGS"]?[b.Type]?["trains"] is JArray) trainers.Add(b);
            trainers.Sort((a, b) => a.Type == "town" ? (b.Type == "town" ? a.Id.CompareTo(b.Id) : -1) : b.Type == "town" ? 1 : a.Id.CompareTo(b.Id));
            var types = new List<string>();
            var hosts = new Dictionary<string, List<int>>();
            foreach (var b in trainers)
            {
                if (!(Defs?["BUILDINGS"]?[b.Type]?["trains"] is JArray list)) continue;
                foreach (var t in list)
                {
                    string type = (string)t;
                    if (!TrainsHere(b, type)) continue;
                    if (!hosts.TryGetValue(type, out var ids)) { hosts[type] = ids = new List<int>(); types.Add(type); }
                    ids.Add(b.Id);
                }
                if (b.Type == "town" && !hosts.ContainsKey("engineer")) { hosts["engineer"] = new List<int> { b.Id }; types.Add("engineer"); }
            }
            int shown = 0;
            foreach (string type in types)
            {
                var item = UnitUpgradeItem(type, hosts[type].ToArray(), siteId, true);
                if (item == null) continue;
                BarTileFor(bbUpgradeTiles, item, type, null, true);
                shown++;
            }
            bbUpgradeSection.style.display = shown > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            baseBar.Q(className: "se-bb-divider").style.display = shown > 0 ? DisplayStyle.Flex : DisplayStyle.None;

            if (ally)
            {
                // fb/allybuild: a teammate's base: its city wall (you pay, the wall is theirs) and a turret on each empty slot (yours)
                BarTileFor(bbTopRow, AllyWallItem(siteId), "fortify", () =>
                    !session.Objectives.TryGetValue(siteId, out var s) ? "Walls" : s.Wall == 0 ? "Walls" : s.WallBreaches > 0 ? "Mend" : "Walls " + UpgradeRoman[Mathf.Clamp(s.Wall, 1, 3)]);
                for (int n = 5; n <= 6; n++) SlotTile(bbTopRow, site, n);
                for (int n = 1; n <= 4; n++) SlotTile(bbSlotRow, site, n);
                return;
            }
            // defences, top row: walls and gates · gate turrets 5 and 6 · centre gun · trench
            var walls = PerimeterWorkDue(site) ? PerimeterItem(site) : WallsItem(site);
            int wallLevel = Mathf.Max(1, site.Wall);
            bool due = PerimeterWorkDue(site);
            string wallWord = !due ? "Walls " + UpgradeRoman[Mathf.Clamp(wallLevel, 1, 3)] : site.Wall == 0 ? "Walls" : GateTurretsMissing(siteId) > 0 ? "Gates" : "Mend";
            BarTileFor(bbTopRow, walls, "fortify", () => wallWord);
            for (int n = 5; n <= 6; n++) SlotTile(bbTopRow, site, n);
            if (hq.Id != 0)
            {
                var centre = CentreTurretItem(siteId);
                centre.Visible = null;   // a finished gun stays, ticked
                BarTileFor(bbTopRow, centre, "artillery", () => HqOf(siteId).Gun > 0 ? "Gun " + UpgradeRoman[Mathf.Clamp(HqOf(siteId).Gun, 1, 3)] : "Gun");
            }
            BarTileFor(bbTopRow, BuildItem("trench", false), "trench", () => "Trench");
            // defences, second row: the four outer slots
            for (int n = 1; n <= 4; n++) SlotTile(bbSlotRow, site, n);
        }

        /// <summary>Defence slot n: its turret (pick a path, or upgrade it), the empty slot (build one), or a placeholder.</summary>
        void SlotTile(VisualElement row, in ObjectiveSite site, int n)
        {
            int siteId = site.Id;
            BuildingRecord turret = default;
            foreach (var b in session.Structures.Buildings.Values)
                if (b.City == siteId && b.Type == "city_turret" && b.PerimeterSlot == n && (b.Owner == session.CivId || b.Owner >= 0 && !session.IsHostile(b.Owner))) { turret = b; break; }
            BarTile tile;
            if (turret.Id != 0 && turret.Owner != session.CivId)
            {
                // fb/allybuild: a teammate's turret on this slot: shown, theirs to choose and upgrade
                string word = string.IsNullOrEmpty(turret.Path) ? "Ally" : PathWord(turret.Path) + " " + UpgradeRoman[Mathf.Clamp(Mathf.Max(1, turret.Level), 1, 3)];
                var item = new RadialItem
                {
                    Id = "bbally:" + turret.Id, Icon = string.IsNullOrEmpty(turret.Path) ? "guard_post" : PathIcon(turret.Path), Title = $"Turret {n} · {FactionName(turret.Owner)}'s",
                    Enabled = () => false,
                    Done = () => true,
                    Reason = () => "Your ally's turret",
                };
                tile = BarTileFor(row, item, item.Icon, () => word);
            }
            else if (turret.Id != 0 && string.IsNullOrEmpty(turret.Path))
            {
                int id = turret.Id;
                BuildingRecord Now() => session.Structures.Buildings.TryGetValue(id, out var r) ? r : default;
                var item = new RadialItem
                {
                    Id = "bbpath:" + id, Icon = "guard_post", Title = $"Turret {n}: choose its path",
                    Detail = () => "Anti-air, flamethrower or anti-tank. The choice is permanent.",
                    Enabled = () => Now().Done && Now().ResearchKind == null,
                    Reason = () => !Now().Done ? "Still under construction" : Now().ResearchKind != null ? $"Upgrading · {Now().ResearchPct}%" : null,
                    Progress = () => !Now().Done ? Now().Progress / 100f : Now().ResearchKind == "path" ? Now().ResearchPct / 100f : -1f,
                    Click = _ => { },
                };
                tile = BarTileFor(row, item, "guard_post", () => Now().Done ? "Path?" : "Building");
                tile.Turret = id;
                tile.Root.AddToClassList("se-bb-tile--ask");
            }
            else if (turret.Id != 0)
            {
                var item = TurretItem(turret, n);
                item.Visible = null;   // level III stays, ticked
                string path = turret.Path, word = PathWord(path);
                int level = Mathf.Max(1, turret.Level);
                tile = BarTileFor(row, item, item.Icon, () => word + " " + UpgradeRoman[Mathf.Clamp(level, 1, 3)]);
            }
            // a gate slot is built with the walls (the Walls tile) unless it stands ready on its own (a lost gate turret)
            else if (SlotAt(site, n, out _, out _, out int slotState) && (n < 5 || slotState == 0)) tile = BarTileFor(row, SlotTurretItem(siteId, n), "defense", () => "Build");
            else
            {
                bool gate = n >= 5;
                var item = new RadialItem
                {
                    Id = "bbslot:" + n, Icon = "defense", Title = gate ? $"Gate turret {n}" : $"Defence slot {n}",
                    Enabled = () => false,
                    Reason = () => gate ? "Comes with the walls" : "Not available here",
                };
                tile = BarTileFor(row, item, "defense", () => gate ? "Gate" : "—");
            }
            tile.Num.text = n.ToString();
            tile.Num.style.display = DisplayStyle.Flex;
        }

        string PathWord(string path) => path switch
        {
            "aa" => "AA", "ai" => "Flame", "av" => "AT",
            _ => ProtocolDecoder.Str(TurretPaths?[path]?["name"], "Turret")
        };

        static string PathIcon(string key) => key == "aa" ? "aa" : key == "av" ? "at_gun" : key == "ai" ? "flame" : "guard_post";

        /// <summary>One bar tile: an icon (a unit's with the upgrade mark for <paramref name="upgrade"/>), a word under it, lock / tick / progress.</summary>
        BarTile BarTileFor(VisualElement row, RadialItem item, string icon, Func<string> label, bool upgrade = false)
        {
            var t = new BarTile { Item = item, LabelText = label };
            t.Root = UiKit.El(upgrade ? "se-bb-tile se-bb-tile--upgrade" : "se-bb-tile", row);
            var box = UiKit.El("se-bb-iconbox", t.Root);
            box.pickingMode = PickingMode.Ignore;
            t.Icon = new IconElement(icon ?? "", "se-bb-icon");
            box.Add(t.Icon);
            if (upgrade) box.Add(new IconElement("upgrade", "se-tile-badge") { Tint = UiKit.Token("accent") });
            t.Lock = new IconElement("lock", "se-tile-lock") { Tint = UiKit.Token("warn") };
            t.Lock.style.display = DisplayStyle.None;
            box.Add(t.Lock);
            t.Check = new IconElement("check", "se-tile-status") { Tint = UiKit.Token("good") };
            t.Check.style.display = DisplayStyle.None;
            box.Add(t.Check);
            t.Label = UiKit.Text("", "se-bb-label", t.Root);
            t.Label.style.display = label != null ? DisplayStyle.Flex : DisplayStyle.None;
            t.Num = UiKit.Text("", "se-bb-num", t.Root);
            t.Num.style.display = DisplayStyle.None;
            t.Bar = UiKit.El("se-tile-bar", t.Root);
            t.Fill = UiKit.El("se-tile-bar-fill", t.Bar);
            t.Bar.style.display = DisplayStyle.None;
            foreach (var e in new VisualElement[] { t.Label, t.Num, t.Bar, t.Fill, t.Icon, t.Lock, t.Check }) e.pickingMode = PickingMode.Ignore;
            t.Root.RegisterCallback<PointerEnterEvent>(_ => { t.Hovered = true; t.TipShown = null; BarTip(t); });
            t.Root.RegisterCallback<PointerLeaveEvent>(_ => t.Hovered = false);
            t.Root.RegisterCallback<PointerDownEvent>(ev =>
            {
                ev.StopPropagation();
                if (ev.button != 0) return;
                if (t.Turret != 0 && (t.Item.Enabled?.Invoke() ?? true)) { if (bbPopTurret == t.Turret) ClosePathCards(); else OpenPathCards(t); }
                else ExecuteGridItem(t.Item, ev.shiftKey, ev.ctrlKey || ev.commandKey, ev.altKey);
                bbSampleAt = 0f;
            });
            bbTiles.Add(t);
            return t;
        }

        void UpdateBarTile(BarTile t)
        {
            var item = t.Item;
            bool enabled = item.Enabled?.Invoke() ?? true;
            int look;
            if (item.Done != null ? item.Done() : !enabled && IsDoneReason(item.Reason?.Invoke())) look = 3;
            else if (!enabled) look = 1;
            else look = item.CostAdvisory || GridAffordable(item.Cost, out _) ? 0 : 2;
            if (look != t.Look)
            {
                t.Look = look;
                t.Root.EnableInClassList("se-bb-tile--locked", look == 1);
                t.Root.EnableInClassList("se-bb-tile--poor", look == 2);
                t.Root.EnableInClassList("se-bb-tile--done", look == 3);
                t.Lock.style.display = look == 1 ? DisplayStyle.Flex : DisplayStyle.None;
                t.Check.style.display = look == 3 ? DisplayStyle.Flex : DisplayStyle.None;
                t.Icon.Tint = look == 1 ? new Color(.93f, .89f, .8f, .45f) : new Color(.93f, .89f, .8f, 1f);
            }
            float progress = item.Progress?.Invoke() ?? -1f;
            int pct = progress < 0 ? -1 : Mathf.Clamp(Mathf.RoundToInt(progress * 100f), 0, 100);
            if (pct != t.Pct)
            {
                t.Pct = pct;
                t.Bar.style.display = pct >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (pct >= 0) t.Fill.style.width = Length.Percent(pct);
                t.Root.EnableInClassList("se-bb-tile--busy", pct >= 0);
            }
            if (t.LabelText != null)
            {
                string label = pct >= 0 ? pct + "%" : t.LabelText();
                if (label != t.LabelShown) { t.LabelShown = label; t.Label.text = label; }
            }
            if (t.Hovered) BarTip(t);
        }

        /// <summary>The hovered tile's tooltip: name, what it does, cost and time, why it is unavailable.</summary>
        void BarTip(BarTile t)
        {
            var item = t.Item;
            var sb = new System.Text.StringBuilder(160);
            sb.Append(item.TitleText);
            string detail = item.Detail?.Invoke();
            if (!string.IsNullOrEmpty(detail)) sb.Append('\n').Append(detail);
            bool done = t.Look == 3;
            if (!done && item.Cost is JObject cost)
            {
                int m = Mathf.RoundToInt(ProtocolDecoder.Float(cost["materials"])), e = Mathf.RoundToInt(ProtocolDecoder.Float(cost["energy"]));
                if (m > 0 || e > 0 || item.Seconds > 0)
                {
                    sb.Append('\n');
                    if (m > 0) sb.Append(m).Append(" Materials");
                    if (e > 0) sb.Append(m > 0 ? " · " : "").Append(e).Append(" Energy");
                    if (item.Seconds > 0) sb.Append(m > 0 || e > 0 ? " · " : "").Append(item.Seconds).Append(" s");
                }
            }
            string reason = item.Reason?.Invoke();
            if (!string.IsNullOrEmpty(reason) && !(done && IsDoneReason(reason))) sb.Append('\n').Append(reason);
            else if (done) sb.Append("\nDone");
            string tip = sb.ToString();
            if (tip == t.TipShown) return;
            t.TipShown = tip;
            t.Root.tooltip = tip;
        }

        // ------------------------------------------------------------------ path cards (U2: pick a turret's path in one click)
        void OpenPathCards(BarTile from)
        {
            var paths = TurretPaths;
            if (paths == null) return;
            ClosePathCards();
            bbPopTurret = from.Turret;
            int id = from.Turret;
            var costs = Defs?["RULESET"]?["perimeterCost"] as JArray;
            var times = Defs?["RULESET"]?["perimeterTime"] as JArray;
            var cost = costs?.ElementAtOrDefault(0);
            int seconds = ProtocolDecoder.Int(times?.ElementAtOrDefault(0));
            bbPop.Clear();
            foreach (var p in paths.Properties())
            {
                string key = p.Name, name = ProtocolDecoder.Str(p.Value["name"], key);
                var card = UiKit.El("se-bb-card", bbPop);
                card.Add(new IconElement(PathIcon(key), "se-bb-card-icon"));
                UiKit.Text(name, "se-bb-card-name", card).pickingMode = PickingMode.Ignore;
                // the first thing it beats ("vs helicopters"): the full list is on the tooltip
                string counters = ProtocolDecoder.Str(p.Value["counters"], "?");
                UiKit.Text("vs " + counters.Split(',')[0].Trim().ToLowerInvariant(), "se-bb-card-sub", card).pickingMode = PickingMode.Ignore;
                card.tooltip = $"{name}: {ProtocolDecoder.Str(p.Value["role"], "")} · beats {counters.ToLowerInvariant()}" + (p.Value["levels"] is JArray lv && lv.Count > 0 ? "\n" + string.Join("\n", PathLevelLines(lv)) : "")
                    + (cost is JObject ? "\n" + CmdCostText(cost) + (seconds > 0 ? $" · {seconds} s" : "") : "");
                card.RegisterCallback<PointerDownEvent>(ev =>
                {
                    ev.StopPropagation();
                    if (ev.button != 0) return;
                    if (!GridAffordable(cost, out _)) { commander.Say(ShortfallText(cost) ?? "Not enough resources", false, Time.unscaledTime); return; }
                    Send(new JObject { ["c"] = "perimeterUpgrade", ["id"] = id, ["path"] = key }, name + " path chosen");
                    ClosePathCards();
                });
            }
            // above the bar, centred on the tile that opened them (panel units), over the dock
            var at = from.Root.worldBound;
            float height = root.layout.height;
            if (float.IsNaN(height) || height <= 0) height = 1080f;
            bbPop.style.left = at.center.x;
            bbPop.style.bottom = height - baseBar.worldBound.yMin + 8f;
            bbPop.BringToFront();
            UiKit.Show(bbPop);
        }

        static IEnumerable<string> PathLevelLines(JArray levels)
        {
            for (int i = 0; i < levels.Count && i < 3; i++) yield return UpgradeRoman[i + 1] + ": " + (string)levels[i];
        }

        void ClosePathCards()
        {
            if (bbPop == null) return;
            bbPopTurret = 0;
            UiKit.Hide(bbPop);
        }

        /// <summary>Feedback captures (GameBootstrap.FeedbackShots 'turret'): the path cards of a turret's tile on the bar.</summary>
        public bool FbBarPaths(int turretId)
        {
            foreach (var t in bbTiles) if (t.Turret == turretId) { OpenPathCards(t); return true; }
            return false;
        }
    }
}
