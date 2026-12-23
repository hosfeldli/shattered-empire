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
    /// The unit selection panel (bottom-right, spec B10; HUD round 2026-12-12, benchmarks SC2 / CoH3 / AoE4):
    /// <list type="bullet">
    /// <item>a header: portrait of the main unit type (veterancy mark for one unit), name, role or composition, and a
    /// one-line state readout (pinned, suppressed, falling back, in cover, queued at a crossing …);</item>
    /// <item>the body: up to <see cref="UnitTileLimit"/> units as tiles (icon, health strip, veterancy, a coloured edge
    /// when shaken / suppressed / pinned or broken); more units as one box per type with count and average health.
    /// Click a tile: only that unit; Shift-click: drop it; Ctrl-click: every unit of that type in the selection;
    /// Ctrl+Shift-click: drop that type;</item>
    /// <item>the order strip (own units only): attack move, hold, withdraw, dig in, the three stances (the current one
    /// lit), each ability with its cooldown, and the command wheel. Every button shows its bound key as a keycap and
    /// says in its tooltip why it is unavailable; an unavailable button stays hoverable and a click explains instead
    /// of acting.</item>
    /// </list>
    /// Built when the selection's membership changes (Hud.Action.cs <c>ActionCard</c> signature); live values update in
    /// place at the card's 4 Hz refresh, touching text and styles only when a shown value changes.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Up to this many selected units are shown one tile each; beyond it, one box per unit type.</summary>
        const int UnitTileLimit = 24;
        const int MaxTypeBoxes = 8;
        static readonly string[] VeteranMarks = { "", "I", "II", "III" };
        static readonly string[] VeteranNames = { "", "Veteran I", "Veteran II", "Veteran III" };

        // ------------------------------------------------------------------ behaviour wire (server/sim/behaviour.js)
        // unit record flags [8]: bits 17-19 posture (0 stand, 1 cover/kneel, 2 prone, 3 rush, 4 retreat/broken,
        // 5 dive, 6 hull-down, 7 reversing), bits 20-21 suppression (0 calm, 1 shaken, 2 suppressed, 3 pinned).
        // Read straight from the flags so the HUD works before or after UnitStore decodes them into fields.
        const int PostureShift = 17, SuppressionShift = 20;
        public const int PostureCover = 1, PostureProne = 2, PostureRush = 3, PostureBroken = 4, PostureDive = 5, PostureHullDown = 6, PostureReverse = 7;

        public static int PostureOf(int flags) => (flags >> PostureShift) & 7;
        public static int SuppressionOf(int flags) => (flags >> SuppressionShift) & 3;

        /// <summary>
        /// One unit's combat state in plain words, most urgent first ("Pinned", "Broken, falling back", "In cover"), or
        /// null when calm and standing. Cached strings: no allocation. For hover cards and tooltips too.
        /// </summary>
        public static string BehaviourText(int flags)
        {
            int posture = PostureOf(flags), supp = SuppressionOf(flags);
            if (posture == PostureBroken) return "Broken, falling back";
            if (supp == 3) return "Pinned down";
            if (supp == 2) return "Suppressed";
            if (posture == PostureDive) return "Hitting the dirt";
            if (supp == 1) return "Shaken";
            return posture switch
            {
                PostureCover => "In cover",
                PostureProne => "Prone",
                PostureRush => "Rushing",
                PostureHullDown => "Hull-down",
                PostureReverse => "Reversing",
                _ => null,
            };
        }

        /// <summary>0 calm, 1 shaken, 2 suppressed, 3 pinned or broken; -1 calm in a protected posture (cover, hull-down).</summary>
        public static int BehaviourSeverity(int flags)
        {
            int posture = PostureOf(flags), supp = SuppressionOf(flags);
            if (posture == PostureBroken || supp == 3) return 3;
            if (supp > 0) return supp;
            return posture == PostureCover || posture == PostureHullDown ? -1 : 0;
        }

        // ------------------------------------------------------------------ the card
        void UnitStatusCard()
        {
            var selected = units.Selected.Where(id => session.Units.TryGet(id, out _)).Select(id => { session.Units.TryGet(id, out var u); return u; }).ToArray();
            if (selected.Length == 0) return;
            var groups = selected.GroupBy(u => session.Units.Types.Name(u.TypeIndex)).OrderByDescending(g => g.Count()).ToArray();
            string main = groups[0].Key;
            bool single = selected.Length == 1;
            bool own = !session.Spectator && selected.Any(u => u.Owner == session.CivId);
            card.AddToClassList("se-sel-panel");

            // header: portrait · name / role or composition · state readout
            var head = UiKit.El("se-sel-head", card);
            var portrait = UiKit.El("se-sel-portrait", head);
            portrait.Add(new IconElement(main, "se-sel-portrait-icon"));
            int firstOwner = selected[0].Owner;
            if (firstOwner != session.CivId) portrait.style.borderLeftColor = UiKit.RelationColor(session, firstOwner);
            var vet = UiKit.Text("", "se-sel-vet", portrait);
            vet.pickingMode = PickingMode.Ignore;
            var titles = UiKit.El("se-sel-titles", head);
            string title = single ? NameOf("UNITS", main) : groups.Length == 1 ? $"{selected.Length} × {NameOf("UNITS", main)}" : $"{selected.Length} units";
            UiKit.Text(title, "se-sel-title", titles);
            string sub = single || groups.Length == 1 ? UnitRole(main) : Composition(groups.Select(g => (g.Key, g.Count())).ToArray());
            if (!single && firstOwner != session.CivId && !own) sub = FactionName(firstOwner) + " · " + sub;
            var subLabel = UiKit.Text(sub, "se-sel-sub", titles);
            // one type selected: what it beats and loses to, its armour by facing and key numbers (Hud.CombatInfo.cs) on hover
            subLabel.tooltip = (single || groups.Length == 1) && UnitInfo(main) is string mainInfo ? sub + "\n" + mainInfo : sub;
            var state = UiKit.Text("", "se-sel-state", head);
            state.style.display = DisplayStyle.None;

            if (single)
            {
                int id = selected[0].Id;
                if (selected[0].Owner == session.CivId || session.Spectator) BodyCamEye(head, id);   // body cam (Hud.BodyCam.cs)
                int shownVet = -1;
                cmdCardLive.Add(() =>
                {
                    int v = session.Units.TryGet(id, out var r) ? Mathf.Clamp(r.Veteran, 0, 3) : 0;
                    if (v == shownVet) return;
                    shownVet = v;
                    vet.text = VeteranMarks[v];
                    vet.style.display = v > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                    portrait.tooltip = v > 0 ? VeteranNames[v] + ": more accurate and tougher from kills" : null;
                });
                CardBar(() => session.Units.TryGet(id, out var r) ? r.Hp : -1, () => session.Units.TryGet(id, out var r) ? HpCaption(r.Hp) : "",
                    () => session.Units.TryGet(id, out var r) ? HealthColor(r.Hp) : UiKit.Token("bad"));
            }
            else
            {
                vet.style.display = DisplayStyle.None;
                var grid = UiKit.El("se-sel-grid", card);
                if (selected.Length <= UnitTileLimit)
                {
                    // grouped by type (largest first), so a mixed army reads in blocks as in SC2
                    grid.AddToClassList("se-sel-grid--tiles");
                    foreach (var g in groups) foreach (var u in g) UnitTile(grid, u.Id, g.Key);
                }
                else
                {
                    int shown = groups.Length > MaxTypeBoxes ? MaxTypeBoxes - 1 : groups.Length;
                    for (int k = 0; k < shown; k++) TypeBox(grid, groups[k].Key, groups[k].Select(u => u.Id).ToArray());
                    if (groups.Length > shown)
                    {
                        var rest = groups.Skip(shown).SelectMany(g => g).Select(u => u.Id).ToArray();
                        TypeBox(grid, null, rest, $"{groups.Length - shown} more types");
                    }
                }
                CardBar(SelectionHp, () => "Average " + HpCaption(Mathf.RoundToInt(SelectionHp())), () => HealthColor(SelectionHp()));
            }
            AirFuelCardBar();   // Hud.Air.cs (D): lowest fuel among selected aircraft
            SelectionStateLive(state, single);
            if (own) UnitCommandStrip(selected.Where(u => u.Owner == session.CivId).Select(u => u.Id).ToArray(), groups.Select(g => g.Key).ToArray());
        }

        static string HpCaption(int hp) => hp >= 100 ? "Full strength" : $"Condition {hp}%";

        /// <summary>"6 Rifle Squad · 4 Tank · 2 more types".</summary>
        string Composition((string type, int count)[] groups)
        {
            var parts = new List<string>(4);
            for (int k = 0; k < groups.Length && k < 3; k++) parts.Add($"{groups[k].count} {NameOf("UNITS", groups[k].type)}");
            if (groups.Length > 3) parts.Add($"{groups.Length - 3} more {(groups.Length - 3 == 1 ? "type" : "types")}");
            return string.Join(" · ", parts);
        }

        // ------------------------------------------------------------------ state readout (behaviour + movement)
        // Counts over the selection at 4 Hz; the text is rebuilt only when a count changes.
        void SelectionStateLive(Label state, bool single)
        {
            int shownKey = int.MinValue;
            cmdCardLive.Add(() =>
            {
                int broken = 0, pinned = 0, suppressed = 0, shaken = 0, cover = 0, hull = 0, queued = 0, blocked = 0, settingUp = 0, singleFlags = 0;
                foreach (int id in units.Selected)
                {
                    if (!session.Units.TryGet(id, out var u)) continue;
                    singleFlags = u.Flags;
                    int posture = PostureOf(u.Flags), supp = SuppressionOf(u.Flags);
                    if (posture == PostureBroken) broken++;
                    else if (supp == 3) pinned++;
                    else if (supp == 2) suppressed++;
                    else if (supp == 1) shaken++;
                    else if (posture == PostureCover) cover++;
                    else if (posture == PostureHullDown) hull++;
                    if ((u.Flags & 128) != 0) queued++;
                    else if ((u.Flags & 16) != 0) blocked++;
                    if ((u.Flags & 1024) != 0) settingUp++;
                }
                int key = (((((((broken * 31 + pinned) * 31 + suppressed) * 31 + shaken) * 31 + cover) * 31 + hull) * 31 + queued) * 31 + blocked) * 31 + settingUp ^ (single ? singleFlags >> PostureShift : 0);
                if (key == shownKey) return;
                shownKey = key;
                string text;
                int severity;   // 3 bad, 2 warn, -1 good, 0 plain
                if (single)
                {
                    string b = BehaviourText(singleFlags);
                    string m = queued > 0 ? "Queued at a crossing" : blocked > 0 ? "Rerouting around an obstacle" : settingUp > 0 ? "Setting up" : null;
                    text = b != null && m != null ? b + " · " + m : b ?? m ?? "";
                    severity = BehaviourSeverity(singleFlags);
                    if (severity == 0 && m != null) severity = 1;
                }
                else
                {
                    var parts = new List<string>(3);
                    void Add(int n, string words) { if (n > 0 && parts.Count < 3) parts.Add(n + " " + words); }
                    Add(broken, "falling back"); Add(pinned, "pinned"); Add(suppressed, "suppressed");
                    Add(queued, "queued at a crossing"); Add(blocked, "rerouting"); Add(settingUp, "setting up");
                    if (parts.Count == 0) Add(shaken, "shaken");
                    Add(cover + hull, hull > cover ? "hull-down" : "in cover");
                    text = string.Join(" · ", parts);
                    severity = broken + pinned > 0 ? 3 : suppressed + queued + blocked > 0 ? 2 : shaken > 0 ? 1 : cover + hull > 0 ? -1 : 0;
                }
                state.text = text;
                state.tooltip = text.Length > 0 ? text + StateHelp : null;
                state.style.display = text.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
                state.EnableInClassList("se-sel-state--bad", severity == 3);
                state.EnableInClassList("se-sel-state--warn", severity == 1 || severity == 2);
                state.EnableInClassList("se-sel-state--good", severity == -1);
            });
        }

        const string StateHelp = "\nUnder heavy fire troops get shaken, then suppressed (slower, less accurate) and finally pinned (they stop and hug the ground). " +
            "Broken units fall back on their own. Cover and hull-down positions take less damage.";

        // ------------------------------------------------------------------ tiles and type boxes
        /// <summary>One selected unit: icon, health strip, veterancy, state edge. Click narrows the selection (see class notes).</summary>
        void UnitTile(VisualElement grid, int id, string type)
        {
            var tile = UiKit.El("se-sel-tile", grid);
            tile.Add(new IconElement(type, "se-sel-tile-icon"));
            var vet = UiKit.Text("", "se-sel-tile-vet", tile);
            vet.pickingMode = PickingMode.Ignore;
            var track = UiKit.El("se-sel-tile-hp", tile);
            track.pickingMode = PickingMode.Ignore;
            var fill = UiKit.El("se-sel-tile-hp-fill", track);
            fill.pickingMode = PickingMode.Ignore;
            string name = NameOf("UNITS", type);
            tile.tooltip = name + (UnitInfo(type) is string info ? "\n" + info : "") + "\nClick: select only this · Shift-click: remove it\nCtrl-click: select all " + name + " · Ctrl+Shift-click: remove them";
            tile.RegisterCallback<ClickEvent>(e => { if (e.button == 0) { PickFromSelection(id, type, e.shiftKey, e.ctrlKey || e.commandKey); e.StopPropagation(); } });
            int shownHp = -1, shownSeverity = int.MinValue, shownVet = -1;
            cmdCardLive.Add(() =>
            {
                if (!session.Units.TryGet(id, out var r))
                {
                    if (shownHp != 0) { shownHp = 0; fill.style.width = 0; tile.AddToClassList("se-sel-tile--lost"); }
                    return;
                }
                if (r.Hp != shownHp)
                {
                    shownHp = r.Hp;
                    fill.style.width = Length.Percent(Mathf.Clamp(r.Hp, 0, 100));
                    fill.style.backgroundColor = HealthColor(r.Hp);
                }
                int severity = BehaviourSeverity(r.Flags);
                if (severity != shownSeverity)
                {
                    shownSeverity = severity;
                    tile.EnableInClassList("se-sel-tile--shaken", severity == 1);
                    tile.EnableInClassList("se-sel-tile--suppressed", severity == 2);
                    tile.EnableInClassList("se-sel-tile--pinned", severity == 3);
                    tile.EnableInClassList("se-sel-tile--cover", severity == -1);
                }
                int v = Mathf.Clamp(r.Veteran, 0, 3);
                if (v != shownVet) { shownVet = v; vet.text = VeteranMarks[v]; }
            });
        }

        /// <summary>One unit type of a large selection: icon, name, count and an average health strip. Same clicks as a tile.</summary>
        void TypeBox(VisualElement grid, string type, int[] ids, string label = null)
        {
            var box = UiKit.El("se-sel-box", grid);
            var well = UiKit.El("se-sel-well", box);
            if (!string.IsNullOrEmpty(type)) well.Add(new IconElement(type, "se-sel-icon"));
            var text = UiKit.El("se-sel-box-text", box);
            string name = label ?? NameOf("UNITS", type);
            UiKit.Text(name, "se-sel-name", text);
            var count = UiKit.Text("", "se-sel-count", text);
            var track = UiKit.El("se-sel-tile-hp", text);
            track.AddToClassList("se-sel-box-hp");
            var fill = UiKit.El("se-sel-tile-hp-fill", track);
            box.tooltip = (type != null ? name + "\n" + (UnitInfo(type) ?? UnitRole(type)) + "\n" : name + "\n") +
                "Click: select only these · Shift-click: remove them" + (type != null ? "\nCtrl-click: select every " + name + " you have" : "");
            box.AddToClassList("se-sel-box--pick");
            box.RegisterCallback<ClickEvent>(e =>
            {
                if (e.button != 0) return;
                e.StopPropagation();
                if (e.shiftKey) { commander.SelectUnits(units.Selected.Where(id => Array.IndexOf(ids, id) < 0).ToArray()); return; }
                if ((e.ctrlKey || e.commandKey) && type != null) { SelectTypeOnScreen(type); return; }
                commander.SelectUnits(ids);
            });
            int shownN = -1, shownHp = -1;
            cmdCardLive.Add(() =>
            {
                int n = 0, hp = 0;
                foreach (int id in ids) if (session.Units.TryGet(id, out var r)) { n++; hp += r.Hp; }
                int avg = n > 0 ? hp / n : 0;
                if (n != shownN) { shownN = n; count.text = "×" + n; }
                if (avg != shownHp) { shownHp = avg; fill.style.width = Length.Percent(avg); fill.style.backgroundColor = HealthColor(avg); }
            });
        }

        /// <summary>
        /// A click on a tile: only that unit; Shift drops it; Ctrl keeps every unit of that type in the selection;
        /// Ctrl+Shift drops every unit of that type (StarCraft II conventions).
        /// </summary>
        void PickFromSelection(int id, string type, bool shift, bool ctrl)
        {
            if (!ctrl) { commander.SelectUnits(shift ? units.Selected.Where(u => u != id).ToArray() : new[] { id }); return; }
            var same = units.Selected.Where(u => session.Units.TryGet(u, out var r) && session.Units.Types.Name(r.TypeIndex) == type).ToArray();
            commander.SelectUnits(shift ? units.Selected.Except(same).ToArray() : same);
        }

        /// <summary>Ctrl-click on a type box: every own unit of that type, anywhere on the map.</summary>
        void SelectTypeOnScreen(string type)
        {
            var st = session.Units;
            var ids = new List<int>();
            for (int s = 0; s < st.SlotCount; s++)
            {
                ref var u = ref st.Records[s];
                if (!u.InUse || u.Owner != session.CivId || st.Types.Name(u.TypeIndex) != type) continue;
                ids.Add(u.Id);
            }
            if (ids.Count > 0) commander.SelectUnits(ids);
        }

        // ------------------------------------------------------------------ the order strip
        /// <summary>
        /// The selection's orders as icon buttons with keycaps. The same Commander calls as the keys and the unit wheel, so
        /// a button and its key always do the same thing.
        /// </summary>
        void UnitCommandStrip(int[] ids, string[] types)
        {
            if (ids.Length == 0) return;
            var strip = UiKit.El("se-sel-cmds", card);
            bool anyArmed = types.Any(IsArmedType);
            bool allAir = types.All(t => ProtocolDecoder.Bool(Defs?["UNITS"]?[t]?["air"]));
            bool infantry = types.Any(t => ProtocolDecoder.Str(Defs?["UNITS"]?[t]?["move"]) == "infantry");

            var attack = OrderButton(strip, "attack_move", "attack", "Attack move",
                "Click a destination: the units advance and engage every enemy on the way. Shift keeps it armed. Press twice: every combat unit on screen.",
                () => commander.ArmAttackMove(), () => anyArmed ? null : "None of the selected units is armed");
            attack.AddToClassList("se-sel-cmd--attack");
            var hold = OrderButton(strip, "hold", "hold", "Hold position", "Stop and defend this spot. They fire at what comes in range but never chase.",
                () => commander.UnitCommand("hold", null, "Holding position"), null);
            OrderButton(strip, "withdraw", "withdraw", "Withdraw", "Fall back to the nearest friendly headquarters.",
                () => commander.UnitCommand("withdraw", null, "Retreat ordered"), null);
            if (infantry)
                OrderButton(strip, "fortify", null, "Dig in", "Infantry brace and dig in where they stand: more cover, but they stay put.",
                    () => commander.UnitCommand("fortify", null, "Digging in"), null);

            // stances: all three visible, the current one lit (the key cycles them)
            UiKit.El("se-sel-cmds-divider", strip);
            var stanceButtons = new UnityEngine.UIElements.Button[Commander.Stances.Length];
            for (int k = 0; k < Commander.Stances.Length; k++)
            {
                string s = Commander.Stances[k];
                stanceButtons[k] = OrderButton(strip, StanceIcon(s), k == 0 ? "stance" : null, "Stance: " + Commander.StanceLabel(s), StanceHelp(s),
                    () => commander.SetStance(s), allAir ? (Func<string>)(() => "Aircraft fly missions; stances apply to ground units") : null);
                stanceButtons[k].AddToClassList("se-sel-cmd--stance");
            }
            if (KeyCapText("stance") is string stanceKey)
                foreach (var b in stanceButtons) b.tooltip += $"\n{stanceKey} cycles the stances";

            AbilityButtons(strip, ids, types);
            AirOrderButtons(strip, types);   // R14: Strike / Attack / Patrol / Return (Hud.Air.cs)

            var spacer = UiKit.El(null, strip);
            spacer.style.flexGrow = 1;
            OrderButton(strip, "wheel", "commands", "Command wheel", "Every order for this selection, around the cursor: move, missions, garrison, detach and more.",
                () => OpenUnitWheel(false), null);

            string shownStance = "\0";
            bool shownHold = false, shownArmed = false;
            cmdCardLive.Add(() =>
            {
                string current = commander.SelectionStance;
                if (current != shownStance)
                {
                    shownStance = current;
                    for (int k = 0; k < stanceButtons.Length; k++) stanceButtons[k].EnableInClassList("selected", Commander.Stances[k] == current);
                }
                bool holding = commander.SelectionHolding;
                if (holding != shownHold) { shownHold = holding; hold.EnableInClassList("selected", holding); }
                bool armed = commander.AttackMoveArmed;
                if (armed != shownArmed) { shownArmed = armed; attack.EnableInClassList("selected", armed); }
            });
        }

        static string StanceIcon(string stance) => stance switch { "aggressive" => "strike", "defensive" => "defense", _ => "pause" };

        static string StanceHelp(string stance) => stance switch
        {
            "aggressive" => "Chase enemies near their post, then return.",
            "defensive" => "Fire at anything in range but never chase.",
            _ => "Never shoot first (direct orders still fire). For ambushes and scouting.",
        };

        bool IsArmedType(string type)
        {
            var d = Defs?["UNITS"]?[type];
            if (d == null) return true;
            if (ProtocolDecoder.Bool(d["defensiveOnly"]) || ProtocolDecoder.Bool(d["civilian"])) return false;
            return !string.IsNullOrEmpty(ProtocolDecoder.Str(d["weapon"])) || ProtocolDecoder.Float(d["atk"]) > 0;
        }

        /// <summary>One button per active ability in the selection, with a cooldown sweep and seconds; unavailable while cooling down.</summary>
        void AbilityButtons(VisualElement strip, int[] ids, string[] types)
        {
            bool first = true;
            foreach (string ability in types.Where(t => !ProtocolDecoder.Bool(Defs?["UNITS"]?[t]?["passive"]))
                         .Select(t => ProtocolDecoder.Str(Defs?["UNITS"]?[t]?["ability"])).Where(a => !string.IsNullOrEmpty(a) && !(session.ActionRts && AirOrderAbility(a))).Distinct())
            {
                var d = Defs?["ABILITIES"]?[ability];
                if (d == null) continue;
                if (first) { UiKit.El("se-sel-cmds-divider", strip); first = false; }
                string name = ProtocolDecoder.Str(d["name"], ability), key = ability;
                float total = Mathf.Max(1f, ProtocolDecoder.Float(d["cooldown"], 25f));
                bool point = ProtocolDecoder.Bool(d["point"]);
                var holders = ids.Where(id => session.Units.TryGet(id, out var u) && ProtocolDecoder.Str(Defs?["UNITS"]?[session.Units.Types.Name(u.TypeIndex)]?["ability"]) == key).ToArray();
                float Ready()
                {
                    float ready = float.MaxValue;
                    foreach (int id in holders) if (session.Units.TryGet(id, out var u)) ready = Mathf.Min(ready, u.Motion.Cooldown);
                    return ready == float.MaxValue ? 0f : ready;
                }
                int whySeconds = 0; string whyText = null;
                string desc = ProtocolDecoder.Str(d["desc"], "") + (point ? "\nThen click a target." : "") + $"\nCooldown {total:0} s.";
                var button = OrderButton(strip, AbilityGlyph(key), null, name, desc, () =>
                {
                    var command = new JObject { ["c"] = "ability", ["ability"] = key, ["units"] = "@units" };
                    if (point) commander.Begin(Commander.Mode.Target, "", command);
                    else commander.UnitCommand("ability", new JObject { ["ability"] = key }, name);
                }, () =>
                {
                    // asked every frame: the text is built only when the whole second changes (B5)
                    float r = Ready();
                    int s = r > .1f ? Mathf.CeilToInt(r) : 0;
                    if (s != whySeconds) { whySeconds = s; whyText = s > 0 ? $"Ready in {s} s" : null; }
                    return whyText;
                });
                button.AddToClassList("se-sel-cmd--ability");
                var sweep = UiKit.El("se-sel-cmd-cool", button);
                sweep.pickingMode = PickingMode.Ignore;
                var seconds = UiKit.Text("", "se-sel-cmd-cool-text", button);
                seconds.pickingMode = PickingMode.Ignore;
                int shownSeconds = -1;
                cmdCardLive.Add(() =>
                {
                    float r = Ready();
                    int s = r > .1f ? Mathf.CeilToInt(r) : 0;
                    if (s == shownSeconds) return;
                    shownSeconds = s;
                    sweep.style.height = Length.Percent(Mathf.Clamp01(r / total) * 100f);
                    seconds.text = s > 0 ? s.ToString() : "";
                });
            }
        }

        /// <summary>The bound key's short name for an action, or null when it is unbound.</summary>
        static string KeyCapText(string action)
        {
            if (string.IsNullOrEmpty(action)) return null;
            var k = InputFacade.KeyFor(action);
            return k == KeyCode.None ? null : InputFacade.KeyName(k);
        }

        /// <summary>
        /// A 36×36 order button: icon, keycap (top-right, from the player's bindings), tooltip "Name (key)" + help + why it
        /// is unavailable. <paramref name="unavailable"/> returns the reason or null; while it has one the button dims but
        /// stays hoverable, and a click says the reason instead of acting.
        /// </summary>
        UnityEngine.UIElements.Button OrderButton(VisualElement parent, string icon, string keyAction, string title, string help, Action act, Func<string> unavailable)
        {
            string cap = KeyCapText(keyAction);
            string baseTip = title + (cap != null ? $" ({cap})" : "") + "\n" + help;
            UnityEngine.UIElements.Button b = null;
            b = UiKit.IconButton(icon, () =>
            {
                string why = unavailable?.Invoke();
                if (why != null) { commander.Say(why, false, now); return; }
                act();
            }, baseTip, parent, 36);
            b.AddToClassList("se-sel-cmd");
            b.focusable = false;   // Space / Enter must not re-click it
            if (cap != null)
            {
                var keycap = UiKit.Text(cap, "se-sel-keycap", b);
                keycap.pickingMode = PickingMode.Ignore;
            }
            if (unavailable != null)
            {
                string shownWhy = "\0";
                cmdCardLive.Add(() =>
                {
                    string why = unavailable();
                    if (why == shownWhy) return;
                    shownWhy = why;
                    b.EnableInClassList("se-sel-cmd--off", why != null);
                    b.tooltip = why != null ? baseTip + "\nUnavailable: " + why : baseTip;
                });
            }
            return b;
        }
    }
}
