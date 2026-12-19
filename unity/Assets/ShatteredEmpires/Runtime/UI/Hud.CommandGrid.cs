using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Input;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// The command grid of the selection panel (2026-12-14, user: "like Halo Wars: upgrades on the left, units on the
    /// right, aligned rows, the same layout for the same building"). Laid out from the same <see cref="CommandLayout"/>
    /// as the wheel: row 0 holds the structure's own upgrade (left) and its production status (right); row i pairs a
    /// unit (right) with its upgrade line (left), so a tile keeps its place and its wheel digit. A tile shows the icon,
    /// the name, the cost (or the live state: queue, research), the queued count, a progress line and the key; locked
    /// tiles dim with a lock and say why on hover. Click as on the wheel (Shift ×5, Ctrl repeat, right-click −1 …);
    /// digits work while the pointer is on the panel.
    ///
    /// Performance: tiles are built when the layout changes (checked once per snapshot); their state is sampled at
    /// 10 Hz and an element is touched only when its value changed. Tooltips are built only for the hovered tile.
    /// </summary>
    public sealed partial class Hud
    {
        const float GridSampleSeconds = .1f;
        /// <summary>The selection panel's height limit while it shows a command grid (two columns of up to six rows).</summary>
        const float GridPanelMaxHeight = 440f;

        sealed class GridTile
        {
            public VisualElement Root, Bar, Fill, CostRow, Materials, Energy;
            public IconElement Icon, Lock, Status, MaterialsIcon, EnergyIcon;
            public Label Name, Sub, Count, Key, MaterialsValue, EnergyValue, Time;
            public RadialItem Item;
            public int Digit;
            public string KeyText;
            public bool Hovered;
            // last shown values: elements are touched only when these change
            public int Look = -1, Badge = -1, Shown = -1, Short = -1, ProgressPct = -2;
            public string ProgressSub;   // "Training 40%", built only when the percent changes
            public bool ActiveShown, ArmedShown;
            public string NameShown, SubShown, StatusShown, TipShown;
            /// <summary>R49: an upgrade line's three level pips (mini tiles only).</summary>
            public VisualElement[] Pips;
            public int PipsShown = -1;
        }

        sealed class CommandGridState
        {
            public VisualElement Root, Rows;
            public Func<CommandLayout> Source;
            public Func<string> Key;
            public string KeyShown;
            public int KeySnap = -1;
            public float SampleAt;
            public int[] Trainers = Array.Empty<int>();
            public Label ProductionSub;
            public VisualElement RepeatTag, ClearButton;
            public string ProductionShown;
            public bool RepeatShown = true, ClearShown = true;
            public readonly List<GridTile> Tiles = new List<GridTile>();
        }

        CommandGridState cmdGrid;
        string gridArmed;
        float gridArmedUntil;

        /// <summary>
        /// Adds the command grid to the card. <paramref name="source"/> builds the layout (called again whenever
        /// <paramref name="key"/> changes); <paramref name="trainers"/> are the production buildings the status cell reports on.
        /// </summary>
        void CommandGrid(Func<CommandLayout> source, Func<string> key, int[] trainers)
        {
            var g = new CommandGridState { Source = source, Key = key, Trainers = trainers ?? Array.Empty<int>() };
            g.Root = UiKit.El("se-grid", card);
            g.Rows = UiKit.El("se-grid-rows", g.Root);
            cmdGrid = g;
            card.style.maxHeight = GridPanelMaxHeight;
            g.KeyShown = key?.Invoke();
            g.KeySnap = session.Snapshots;
            BuildGridRows(g);
            cmdCardLive.Add(() => UpdateGrid(g));
        }

        void BuildGridRows(CommandGridState g)
        {
            g.Rows.Clear();
            g.Tiles.Clear();
            g.ProductionSub = null; g.RepeatTag = null; g.ClearButton = null; g.ProductionShown = null; g.RepeatShown = true; g.ClearShown = true;
            var layout = g.Source?.Invoke();
            if (layout == null) { g.Root.style.display = DisplayStyle.None; return; }
            // wheel digits: the wheel lays the same layout out (WheelItems); its angles give the digits
            var wheelItems = WheelItems(layout);
            bool any = layout.Top != null || g.Trainers.Length > 0;
            foreach (var r in layout.Right) any |= r != null;
            foreach (var l in layout.Left) any |= l != null;
            g.Root.style.display = any ? DisplayStyle.Flex : DisplayStyle.None;
            if (!any) return;

            var heads = UiKit.El("se-grid-row se-grid-heads", g.Rows);
            UiKit.Text(layout.LeftLabel.ToUpperInvariant(), "se-grid-head", heads);
            UiKit.Text(layout.RightLabel.ToUpperInvariant(), "se-grid-head se-grid-head--right", heads);

            // row 0: the structure's own upgrade · the production status
            var top = UiKit.El("se-grid-row", g.Rows);
            GridCell(g, top, layout.Top, true);
            if (g.Trainers.Length > 0) ProductionCell(g, top);
            else GridCell(g, top, null, false);
            int rows = layout.Rows;
            while (rows > 0 && (rows > layout.Left.Count || layout.Left[rows - 1] == null) && (rows > layout.Right.Count || layout.Right[rows - 1] == null)) rows--;
            for (int i = 0; i < rows; i++)
            {
                var row = UiKit.El("se-grid-row", g.Rows);
                var lines = i < layout.Lines.Count ? layout.Lines[i] : null;
                if (lines != null) LineStrip(g, row, lines);   // R49: a unit's four upgrade lines with level pips
                else GridCell(g, row, i < layout.Left.Count ? layout.Left[i] : null, true);
                GridCell(g, row, i < layout.Right.Count ? layout.Right[i] : null, false);
            }
            g.SampleAt = 0f;
        }

        /// <summary>
        /// R49 (2026-12-18): the left cell of a unit row: its four upgrade lines as mini tiles (the line's icon, three level
        /// pips, the research bar; name, effect, cost and why it is locked in the tooltip), so the left column reads as a
        /// 4×4 grid of unit rows × upgrade columns.
        /// </summary>
        void LineStrip(CommandGridState g, VisualElement row, RadialItem[] lines)
        {
            var strip = UiKit.El("se-tile-strip", row);
            for (int k = 0; k < 4; k++) GridCell(g, strip, k < lines.Length ? lines[k] : null, true, true);
        }

        /// <summary>One tile (or an empty slot that keeps the row's place); <paramref name="mini"/>: an upgrade line's tile in a <see cref="LineStrip"/>.</summary>
        void GridCell(CommandGridState g, VisualElement row, RadialItem item, bool left, bool mini = false)
        {
            var root = UiKit.El("se-tile " + (mini ? "se-tile--mini" : left ? "se-tile--left" : "se-tile--right"), row);
            if (item == null) { root.AddToClassList("se-tile--empty"); root.pickingMode = PickingMode.Ignore; return; }
            var t = new GridTile { Root = root, Item = item };
            var box = UiKit.El("se-tile-iconbox", root);
            // a unit's upgrade line shows the unit it improves, with a brass upgrade mark (reads as "rifle squad, upgraded")
            bool unitUpgrade = item.Id != null && item.Id.StartsWith("ug:");
            t.Icon = new IconElement(unitUpgrade ? item.Id.Substring(3) : item.Icon ?? "", "se-tile-icon");
            box.Add(t.Icon);
            if (unitUpgrade) box.Add(new IconElement("upgrade", "se-tile-badge") { Tint = UiKit.Token("accent") });
            t.Lock = new IconElement("lock", "se-tile-lock") { Tint = UiKit.Token("warn") };
            t.Lock.style.display = DisplayStyle.None;
            box.Add(t.Lock);
            t.Status = new IconElement("", "se-tile-status");
            t.Status.style.display = DisplayStyle.None;
            box.Add(t.Status);
            var text = UiKit.El("se-tile-text", root);
            text.pickingMode = PickingMode.Ignore;
            t.Name = UiKit.Text("", "se-tile-name", text);
            t.Sub = UiKit.Text("", "se-tile-sub", text);
            t.CostRow = UiKit.El("se-tile-cost", text);
            t.Materials = UiKit.El("se-tile-cost-part", t.CostRow);
            t.MaterialsIcon = new IconElement("materials", "se-tile-cost-icon"); t.Materials.Add(t.MaterialsIcon);
            t.MaterialsValue = UiKit.Text("", "se-tile-cost-value", t.Materials);
            t.Energy = UiKit.El("se-tile-cost-part", t.CostRow);
            t.EnergyIcon = new IconElement("energy", "se-tile-cost-icon"); t.Energy.Add(t.EnergyIcon);
            t.EnergyValue = UiKit.Text("", "se-tile-cost-value", t.Energy);
            t.Time = UiKit.Text("", "se-tile-cost-time", t.CostRow);
            var cost = item.Cost as JObject;
            int m = Mathf.RoundToInt(ProtocolDecoder.Float(cost?["materials"])), e = Mathf.RoundToInt(ProtocolDecoder.Float(cost?["energy"]));
            t.MaterialsValue.text = m.ToString("N0"); t.Materials.style.display = m > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            t.EnergyValue.text = e.ToString("N0"); t.Energy.style.display = e > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            t.Time.text = item.Seconds > 0 ? item.Seconds + " s" : "";
            t.Time.style.display = item.Seconds > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            t.Count = UiKit.Text("", "se-tile-count", root);
            t.Count.style.display = DisplayStyle.None;
            t.Key = UiKit.Text("", "se-tile-key", root);
            if (mini)
            {
                var pips = UiKit.El("se-tile-pips", root);
                pips.pickingMode = PickingMode.Ignore;
                t.Pips = new VisualElement[3];
                for (int p = 0; p < 3; p++) t.Pips[p] = UiKit.El("se-tile-pip", pips);
            }
            t.Bar = UiKit.El("se-tile-bar", root);
            t.Bar.pickingMode = PickingMode.Ignore;
            t.Fill = UiKit.El("se-tile-bar-fill", t.Bar);
            t.Bar.style.display = DisplayStyle.None;
            // the key: a bound chord, the item's own key (U for the base tier), else its wheel digit
            t.Digit = item.Angle.HasValue ? RadialMenu.SegmentOf(item.Angle.Value) + 1 : 0;
            string wheelId = ButtonHotkeys.WheelId(item.Id);
            t.KeyText = wheelId != null && ButtonHotkeys.TryGet(wheelId, out var chord) ? ButtonHotkeys.ChordName(chord)
                : !string.IsNullOrEmpty(item.Hotkey) ? item.Hotkey : t.Digit > 0 ? t.Digit.ToString() : "";
            t.Key.text = t.KeyText;
            t.Key.style.display = t.KeyText.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            root.RegisterCallback<PointerEnterEvent>(_ => { t.Hovered = true; t.TipShown = null; item.Hover?.Invoke(true); GridTooltip(t); });
            root.RegisterCallback<PointerLeaveEvent>(_ => { t.Hovered = false; item.Hover?.Invoke(false); });
            root.RegisterCallback<PointerDownEvent>(ev =>
            {
                ev.StopPropagation();
                if (ev.button == 0) ExecuteGridItem(t.Item, ev.shiftKey, ev.ctrlKey || ev.commandKey, ev.altKey);
                else if (ev.button == 1)
                {
                    if (t.Item.RightClickWith != null) t.Item.RightClickWith(new RadialClick { Shift = ev.shiftKey, Ctrl = ev.ctrlKey, Alt = ev.altKey });
                    else t.Item.RightClick?.Invoke();
                }
                g.SampleAt = 0f;   // show the result at once
            });
            g.Tiles.Add(t);
        }

        /// <summary>Row 0, right: the production status of the selected buildings (queued, the shared capacity, Repeat, rally, Clear).</summary>
        void ProductionCell(CommandGridState g, VisualElement row)
        {
            var root = UiKit.El("se-tile se-tile--right se-tile--status", row);
            var box = UiKit.El("se-tile-iconbox", root);
            box.Add(new IconElement("queued", "se-tile-icon"));
            var text = UiKit.El("se-tile-text", root);
            UiKit.Text("Production", "se-tile-name", text);
            g.ProductionSub = UiKit.Text("", "se-tile-sub", text);
            root.tooltip = "Production capacity: one budget per building. Units are produced one at a time in the order they were queued " +
                "(high priority first); a queue waiting for funds passes its turn to the next. Resources already spent are not refunded on cancel." +
                "\n\nOn a unit tile: click queues one (Shift: five, Ctrl: repeat) · right-click cancels one (Shift: all) · Alt+right-click changes its priority · Ctrl+right-click pauses or resumes it.";
            var tag = UiKit.Text("Repeat", "se-cmd-tag se-tile-tag", root);
            g.RepeatTag = tag;
            var trainers = g.Trainers;
            SmallButton(null, "rally", () => commander.Begin(SE.Runtime.Session.Commander.Mode.Rally), "Rally point: click the ground where new units gather", root, 22);
            g.ClearButton = SmallButton(null, "close", () => QueueClear(HostsFor(trainers, null)),
                "Clear the whole queue" + (trainers.Length > 1 ? $" of all {trainers.Length} buildings" : "") + "\nResources already spent are not refunded.", root, 22);
        }

        bool Visible(RadialItem item) => item != null && (item.Visible?.Invoke() ?? true);

        bool GridAffordable(JToken cost, out int shortMask)
        {
            shortMask = 0;
            if (!(cost is JObject o)) return true;
            if (ProtocolDecoder.Float(o["materials"]) > ResourceHave("materials")) shortMask |= 1;
            if (ProtocolDecoder.Float(o["energy"]) > ResourceHave("energy")) shortMask |= 2;
            return shortMask == 0;
        }

        void UpdateGrid(CommandGridState g)
        {
            if (g != cmdGrid || g.Root.panel == null) return;
            if (g.KeySnap != session.Snapshots)
            {
                g.KeySnap = session.Snapshots;
                string key = g.Key?.Invoke();
                if (key != g.KeyShown)
                {
                    g.KeyShown = key;
                    cardResize?.Arm();
                    BuildGridRows(g);
                }
            }
            float now = Time.unscaledTime;
            if (now < g.SampleAt) return;
            g.SampleAt = now + GridSampleSeconds;
            if (gridArmed != null && now > gridArmedUntil) gridArmed = null;
            foreach (var t in g.Tiles) UpdateTile(t);
            UpdateProductionCell(g);
        }

        void UpdateTile(GridTile t)
        {
            var item = t.Item;
            int shown = Visible(item) ? 1 : 0;
            if (shown != t.Shown)
            {
                t.Shown = shown;
                // a hidden item (a maxed upgrade) leaves its slot empty: the other tiles keep their places
                t.Root.EnableInClassList("se-tile--empty", shown == 0);
                foreach (var child in t.Root.Children()) child.style.visibility = shown == 1 ? new StyleEnum<Visibility>(StyleKeyword.Null) : new StyleEnum<Visibility>(Visibility.Hidden);
                t.Root.pickingMode = shown == 1 ? PickingMode.Position : PickingMode.Ignore;
                if (shown == 0) { t.Root.tooltip = null; t.TipShown = null; }
            }
            if (shown == 0) return;
            bool enabled = item.Enabled?.Invoke() ?? true;
            string reason = null;
            int look;
            if (item.Done != null ? item.Done() : !enabled && IsDoneReason(reason = item.Reason?.Invoke())) look = 3;
            else if (!enabled) look = 1;
            else look = item.CostAdvisory || GridAffordable(item.Cost, out _) ? 0 : 2;
            GridAffordable(item.Cost, out int shortMask);
            if (look != t.Look)
            {
                t.Look = look;
                t.Root.EnableInClassList("se-tile--locked", look == 1);
                t.Root.EnableInClassList("se-tile--done", look == 3);
                t.Root.EnableInClassList("se-tile--poor", look == 2);
                t.Lock.style.display = look == 1 ? DisplayStyle.Flex : DisplayStyle.None;
                t.Icon.Tint = look == 1 ? new Color(.93f, .89f, .8f, .5f) : new Color(.93f, .89f, .8f, 1f);
            }
            if (shortMask != t.Short)
            {
                t.Short = shortMask;
                t.MaterialsValue.EnableInClassList("se-tile-cost--short", (shortMask & 1) != 0);
                t.EnergyValue.EnableInClassList("se-tile-cost--short", (shortMask & 2) != 0);
            }
            t.Icon.Level = t.Pips != null ? 0 : item.Level?.Invoke() ?? 0;   // a building's rank chevrons (base agent, 0.9.0)
            if (t.Pips != null)
            {
                int pips = item.Pips?.Invoke() ?? 0;
                if (pips != t.PipsShown) { t.PipsShown = pips; for (int p = 0; p < t.Pips.Length; p++) t.Pips[p].EnableInClassList("se-tile-pip--on", p < pips); }
            }
            string name = item.TitleText;
            if (name != t.NameShown) { t.NameShown = name; t.Name.text = name; }
            int badge = item.Badge?.Invoke() ?? 0;
            if (badge != t.Badge)
            {
                t.Badge = badge;
                t.Count.text = badge > 0 ? "×" + badge : "";
                t.Count.style.display = badge > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
            float progress = item.Progress?.Invoke() ?? -1f;
            int pct = progress < 0 ? -1 : Mathf.Clamp(Mathf.RoundToInt(progress * 100f), 0, 100);
            if (pct != t.ProgressPct)
            {
                t.ProgressPct = pct;
                t.ProgressSub = pct >= 0 ? (item.Id != null && item.Id.StartsWith("train:") ? "Training " : "Upgrading ") + pct + "%" : null;
                t.Bar.style.display = pct >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
                if (pct >= 0) t.Fill.style.width = Length.Percent(pct);
            }
            // the second line: why it is locked, else the live state (queue, research), else the cost
            string sub;
            if (look == 1) sub = reason ?? item.Reason?.Invoke() ?? "Unavailable";
            else if (look == 3) sub = "Complete";
            else if (badge > 0 && item.State != null) sub = item.State();
            else if (pct >= 0) sub = t.ProgressSub;
            else if (gridArmed == item.Id) sub = "Click again to confirm";
            else sub = item.Cost is JObject || item.Seconds > 0 ? null : item.Caption?.Invoke() ?? "";
            if (sub != t.SubShown)
            {
                t.SubShown = sub;
                bool costLine = sub == null;
                t.CostRow.style.display = costLine ? DisplayStyle.Flex : DisplayStyle.None;
                t.Sub.style.display = costLine ? DisplayStyle.None : DisplayStyle.Flex;
                if (!costLine) t.Sub.text = sub;
                t.Sub.EnableInClassList("se-tile-sub--warn", look == 1 || gridArmed == item.Id);
                t.Sub.EnableInClassList("se-tile-sub--good", look != 1 && (badge > 0 || pct >= 0));
            }
            string status = look == 3 ? "check" : look == 0 || look == 2 ? item.StatusIcon?.Invoke() : null;
            if (status != t.StatusShown)
            {
                t.StatusShown = status;
                t.Status.style.display = string.IsNullOrEmpty(status) ? DisplayStyle.None : DisplayStyle.Flex;
                if (!string.IsNullOrEmpty(status)) { t.Status.Kind = status; t.Status.Tint = look == 3 ? UiKit.Token("good") : UiKit.Token("warn"); }
            }
            bool active = item.Active?.Invoke() ?? false;
            if (active != t.ActiveShown) { t.ActiveShown = active; t.Root.EnableInClassList("se-tile--active", active); }
            bool armed = gridArmed == item.Id;
            if (armed != t.ArmedShown) { t.ArmedShown = armed; t.Root.EnableInClassList("se-tile--armed", armed); }
            t.Key.EnableInClassList("se-tile-key--off", look == 1 || look == 3);
            if (t.Hovered) GridTooltip(t);
        }

        static bool IsDoneReason(string r) => !string.IsNullOrEmpty(r) && (r.IndexOf("complete", StringComparison.OrdinalIgnoreCase) >= 0
            || r.StartsWith("Maximum level", StringComparison.Ordinal) || r.StartsWith("Fully upgraded", StringComparison.Ordinal) || r.StartsWith("Already", StringComparison.Ordinal));

        /// <summary>The hovered tile's tooltip: name, what it does, its stats, the cost and time, the key, and why it is unavailable.</summary>
        void GridTooltip(GridTile t)
        {
            var item = t.Item;
            var sb = new System.Text.StringBuilder(160);
            sb.Append(item.TitleText);
            if (t.KeyText.Length > 0) sb.Append("  [").Append(t.KeyText).Append(']');
            string detail = item.Detail?.Invoke();
            if (!string.IsNullOrEmpty(detail)) sb.Append('\n').Append(detail);
            string info = item.Info?.Invoke();
            if (!string.IsNullOrEmpty(info)) sb.Append('\n').Append(info);
            if (item.Cost is JObject cost)
            {
                int m = Mathf.RoundToInt(ProtocolDecoder.Float(cost["materials"])), e = Mathf.RoundToInt(ProtocolDecoder.Float(cost["energy"]));
                sb.Append("\nCost: ");
                if (m > 0) sb.Append(m).Append(" Materials");
                if (e > 0) sb.Append(m > 0 ? " · " : "").Append(e).Append(" Energy");
                if (item.Seconds > 0) sb.Append(" · ").Append(item.Seconds).Append(" s");
                if (item.CostAdvisory && !GridAffordable(item.Cost, out _)) sb.Append(" · queues and waits for funds");
            }
            bool enabled = item.Enabled?.Invoke() ?? true;
            string reason = item.Reason?.Invoke();
            if (!enabled) sb.Append("\nUnavailable: ").Append(string.IsNullOrEmpty(reason) ? "not now" : reason);
            else if (!string.IsNullOrEmpty(reason)) sb.Append('\n').Append(reason);
            if (item.Children != null) sb.Append("\nClick: opens it on the wheel");
            string tip = sb.ToString();
            if (tip == t.TipShown) return;
            t.TipShown = tip;
            t.Root.tooltip = tip;
        }

        void UpdateProductionCell(CommandGridState g)
        {
            if (g.ProductionSub == null) return;
            var hosts = HostsFor(g.Trainers, null);
            int queued = 0, producing = 0; float cap = 0f; bool repeat = false;
            foreach (var b in hosts)
            {
                queued += b.QueueLength;
                cap += b.ProductionCapacity;
                if (!string.IsNullOrEmpty(b.Repeat)) repeat = true;
                if (b.Queues != null) foreach (var q in b.Queues) if (q.State == "producing") producing++;
            }
            string text = hosts.Length == 0 ? "Under construction" : queued == 0 ? "Idle · nothing queued"
                : $"{queued} queued · " + (producing <= 1 ? "in the order queued" : $"{producing} producing") + (cap > 0 ? $" · {cap:0.##}/s" : "");
            if (text != g.ProductionShown) { g.ProductionShown = text; g.ProductionSub.text = text; g.ProductionSub.EnableInClassList("se-tile-sub--good", queued > 0); }
            if (repeat != g.RepeatShown) { g.RepeatShown = repeat; g.RepeatTag.style.display = repeat ? DisplayStyle.Flex : DisplayStyle.None; }
            bool clear = queued > 0;
            if (clear != g.ClearShown) { g.ClearShown = clear; g.ClearButton.SetEnabled(clear); }
        }

        /// <summary>A tile click: the wheel's rules (disabled items explain, Confirm items arm first, sub-rings open on the wheel).</summary>
        void ExecuteGridItem(RadialItem item, bool shift, bool ctrl, bool alt)
        {
            if (item == null || !Visible(item)) return;
            bool enabled = item.Enabled?.Invoke() ?? true;
            bool affordable = item.CostAdvisory || GridAffordable(item.Cost, out _);
            bool repeatToggle = ctrl && item.Active != null;
            if ((!enabled || !affordable) && !repeatToggle)
            {
                string reason = !enabled ? item.Reason?.Invoke() ?? "Unavailable" : ShortfallText(item.Cost);
                if (!string.IsNullOrEmpty(reason)) commander.Say(reason, false, Time.unscaledTime);
                return;
            }
            if (item.Children != null)
            {
                // sub-rings (engineers, plots) open on the building's wheel
                if (!wheel.IsOpen) AutoOpen(SubjectKey());
                while (wheel.IsOpen && wheel.Depth > 0) wheel.Back();
                if (wheel.IsOpen) wheel.EnterItem(item.Id);
                return;
            }
            if (item.Confirm && gridArmed != item.Id) { gridArmed = item.Id; gridArmedUntil = Time.unscaledTime + 4f; return; }
            gridArmed = null;
            item.Click?.Invoke(new RadialClick { Shift = shift, Ctrl = ctrl, Alt = alt });
        }

        string ShortfallText(JToken cost)
        {
            if (!(cost is JObject o)) return null;
            int m = Mathf.RoundToInt(ProtocolDecoder.Float(o["materials"])) - ResourceHave("materials");
            if (m > 0) return $"Need {m} more Materials";
            int e = Mathf.RoundToInt(ProtocolDecoder.Float(o["energy"])) - ResourceHave("energy");
            return e > 0 ? $"Need {e} more Energy" : null;
        }

        /// <summary>
        /// Digits while the pointer is on the selection panel's grid: the tile with that wheel digit (so "hover the panel,
        /// press 3" trains the same unit as the wheel's 3). True when a digit was used.
        /// </summary>
        bool GridDigits(Vector2 pointer)
        {
            var g = cmdGrid;
            if (g == null || g.Root.panel == null || g.Root.resolvedStyle.display == DisplayStyle.None || !UiKit.IsShown(card)) return false;
            if (!card.worldBound.Contains(pointer)) return false;
            for (int d = 1; d <= 9; d++)
            {
                if (!DigitPressed(d)) continue;
                foreach (var t in g.Tiles)
                    if (t.Digit == d && t.Shown == 1)
                    {
                        ExecuteGridItem(t.Item, InputFacade.Shift, InputFacade.Ctrl, false);
                        g.SampleAt = 0f;
                        return true;
                    }
            }
            return false;
        }

        /// <summary>Settings › Interface "Rings under friendly / enemy units" to the unit renderer (on start and when toggled).</summary>
        public static void ApplyUnitRings()
        {
            SE.Runtime.Military.UnitRenderer.FriendlyRings = App.GameSettings.FriendlyUnitRings;
            SE.Runtime.Military.UnitRenderer.EnemyRings = App.GameSettings.EnemyUnitRings;
        }

        /// <summary>True while the pointer is over a shown command grid (digits belong to it).</summary>
        bool GridHot(Vector2 pointer) => cmdGrid != null && cmdGrid.Root.panel != null && cmdGrid.Root.resolvedStyle.display != DisplayStyle.None
            && UiKit.IsShown(card) && card.worldBound.Contains(pointer);
    }
}
