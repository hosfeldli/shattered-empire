using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Session;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Action ruleset: the selection card (spec B10, status only — commands live on the wheels), the world
    /// markers for bases and objectives (B5), the tutorial coach and the match result.
    /// </summary>
    public sealed partial class Hud
    {
        static readonly string[] TierLabels = { "I", "II", "III" };
        static readonly string[] Facilities = { "depot", "power_plant", "barracks", "motor_works", "heavy_weapons", "airfield", "advanced_lab", "missile_silo" };
        static readonly string[] Defenses = { "guard_post", "bunker", "turret", "aa_battery", "sensor_post", "artillery_post", "repair_point" };   // fb/nooutpost: Field Repair in the Outpost's place

        static string Tier(int tier) => TierLabels[Mathf.Clamp(tier - 1, 0, 2)];
        /// <summary>fb/jank (2026-12-27, trailer: "Requires Tier II" on a fresh base confused new players): what unlocks an
        /// item gated on the empire's tier (the highest headquarters tier) and on this base's own tier, said as the action.</summary>
        static string EraLock(int tier) => $"Unlocks when any headquarters reaches Tier {Tier(tier)}";
        static string BaseLock(int tier) => $"Unlocks when this headquarters reaches Tier {Tier(tier)}";

        VisualElement objectiveLayer;
        bool layoutIsAction, layoutInitialized;
        readonly Dictionary<int, ObjectiveMarker> objectiveMarkers = new Dictionary<int, ObjectiveMarker>();

        /// <summary>Called by the shell when the game interface appears; styles the selection card for the action ruleset.</summary>
        void ApplyRulesetLayout()
        {
            if (layoutInitialized && layoutIsAction == session.ActionRts) return;
            layoutInitialized = true;
            layoutIsAction = session.ActionRts;
            if (card != null) StyleSelectionCard(layoutIsAction);
            cmdCardSignature = CardSigDirty;
        }

        JToken SiteDefinition(ObjectiveSite site)
        {
            if (!site.IsBase) return Defs?["OUTPOST_TYPES"]?[site.Kind];
            return (Defs?["RUIN_TYPES"] as JArray)?.FirstOrDefault(r => ProtocolDecoder.Str(r["key"]) == site.Kind);
        }

        /// <summary>Capture state (R7): 0 none, 1 rising, 2 paused (contested), 3 draining (decaying).</summary>
        static int CaptureState(in ObjectiveSite s) => s.Contested && s.Capture > 0 ? 2 : s.Decaying && s.Capture > 0 ? 3 : s.Capture > 0 ? 1 : s.Contested ? 2 : 0;

        /// <summary>The capture line, in words (never colour only): rising, paused while contested, or draining.</summary>
        static string CaptureText(in ObjectiveSite s) => CaptureState(s) switch
        {
            1 => $"Capturing {s.Capture:0}%",
            2 => s.Capture > 0 ? $"Paused · contested · {s.Capture:0}%" : "Contested",
            3 => $"Draining {s.Capture:0}% · nobody capturing",
            _ => "",
        };

        string SiteStatus(ObjectiveSite s)
        {
            if (s.Contested || s.Capture > 0) return CaptureText(s);
            if (s.Operational) return $"Tier {Tier(s.Tier)} headquarters";
            if (s.Headquarters != 0) return $"Rebuilding · {s.Build:0}%";
            if (s.Owner == session.CivId) return s.IsBase ? "Secured · establish a base" : "Controlled";
            return s.Owner < 0 ? "Unclaimed" : "Controlled by " + FactionName(s.Owner);
        }

        string FactionName(int id)
        {
            foreach (var civ in session.Welcome.Civs) if (civ.Id == id) return civ.Name;
            return "a rival";
        }

        /// <summary>The selection panel's place (panel units): bottom-right, beside nothing else that is docked.</summary>
        public const float SelectionPanelWidth = 560f, SelectionPanelRight = 16f, SelectionPanelBottom = 16f, SelectionPanelMaxHeight = 300f;

        /// <summary>One line: what the unit is for, then what it is weak against (hover card, selection tooltips).</summary>
        static string UnitRole(string type) => type switch
        {
            "engineer" => "Automatic base engineer: builds what you place and repairs · weak to everything armed",
            "anti_armor" => "Kills vehicles · weak to infantry and artillery",
            "field_gun" => "Long-range anti-vehicle gun · weak to infantry and artillery",
            "rifle_squad" or "militia" => "Holds and captures ground · weak to artillery and armor in the open",
            "special_forces" => "Elite raiders and capture team · weak to armor and artillery",
            "exo_infantry" => "Infantry fighting vehicle: autocannon vs infantry and light vehicles, anti-tank missile every 10 s · weak to tanks and anti-armor",
            "mech_infantry" => "Fast armored infantry · weak to anti-armor",
            "tank" or "autonomous_tank" => "Armored front line · weak to anti-armor teams and aircraft",
            "mortar_team" => "Indirect fire on dug-in troops · weak to fast raiders",
            "sp_artillery" => "Long-range bombardment · weak to aircraft and raids",
            "missile_battery" => "HIMARS-style rocket launcher: sets up (6 s) and packs up (5 s); rockets fly a high arc to where the target stood · wrecks buildings and dug-in guns, moving vehicles dodge · nothing within 3.5 hexes",
            "fighter" => "Warthog: strafing runs with a 30 mm cannon, deadly to armor · cannot hit aircraft, slow and fragile under air defense",
            "jet_fighter" => "Fighter jet: air-to-air missiles that down helicopters, jets, bombers and drones, and shoots down missiles · six missiles a sortie, weak against ground targets",   // 2026-12-19
            "air_defense" => "Shoots down aircraft · weak to tanks and infantry",
            "scout_buggy" or "armored_car" => "Fast scout and raider · weak to anti-armor and tanks",
            "technical" => "Cheap fast raider: a pickup with a heavy machine gun that shreds infantry · soft-skinned, weak to anything heavier",   // 2026-12-19
            "recon_drone" => "Spots and detects from the air · weak to air defense",
            "bomber" => "Heavy strikes on ground targets · weak to air defense",
            "helicopter" => "Hunts armor from the air · weak to air defense",
            "oneway_drone" => "Cheap swarm: flights of five dive in and explode · very weak to air defense",   // R31
            "repair_drone_team" => "Flies a repair drone onto damaged vehicles, landed aircraft and structures · the drone is easily shot down",   // 2026-12-23 (was the Support Truck)
            _ => "Ground support"
        };

        // ------------------------------------------------------------------ selection card (B10)
        UiKit.SmoothResize cardResize;   // the selection panel eases to its new height when rebuilt (Hud.cs Build)
        int cardSubject = int.MinValue, cardUnits;
        // B5 (client-perf): a 64-bit hash of what the card shows, not a string built every frame
        const long CardSigDirty = long.MinValue, CardSigTool = long.MinValue + 1;
        long cmdCardSignature = CardSigDirty;
        readonly List<Action> cmdCardLive = new List<Action>();
        bool cardStyled;

        void StyleSelectionCard(bool action)
        {
            card.EnableInClassList("se-cmd-card", action);
            cardStyled = action;
            if (!action)
            {
                card.style.left = StyleKeyword.Null; card.style.right = StyleKeyword.Null; card.style.top = StyleKeyword.Null;
                card.style.bottom = StyleKeyword.Null; card.style.width = StyleKeyword.Null; card.style.marginLeft = StyleKeyword.Null;
                card.style.maxHeight = StyleKeyword.Null;
                return;
            }
            // the selection panel, docked bottom-right (mockup 2026-11-16); fixed width, never percentage-based (defect 21)
            card.style.position = Position.Absolute;
            card.style.left = StyleKeyword.Auto; card.style.right = SelectionPanelRight;
            card.style.top = StyleKeyword.Auto; card.style.bottom = SelectionPanelBottom;
            card.style.width = SelectionPanelWidth; card.style.marginLeft = 0;
            card.style.maxHeight = SelectionPanelMaxHeight;
        }

        void ActionCard(bool force)
        {
            if (card == null) return;
            if (!cardStyled) StyleSelectionCard(true);
            // a running tool replaces the card with the tool chip (Hud.DefenseBar.cs)
            // (an armed attack move keeps the panel: its button shows the armed state)
            if (commander.Current != Commander.Mode.Select && !commander.AttackMoveArmed) { UiKit.Hide(card); cmdCardSignature = CardSigTool; return; }
            session.Objectives.TryGetValue(commander.SelectedObjective, out var site);
            // the living selected units (jumpiness: the global unit-membership revision changed with every spawn and
            // death anywhere on the map, rebuilding the panel several times a second in a battle)
            int unitHash = 0, alive = 0;
            foreach (int id in units.Selected) if (session.Units.TryGet(id, out _)) { unitHash = unitHash * 31 + id; alive++; }
            // the structure revision matters only to a building card and unit membership only to a unit card (live
            // values update in place): a site card is no longer rebuilt whenever any building in the world changes
            bool buildingsSelected = commander.SelectedBuildings.Count > 0;
            int structureRev = buildingsSelected ? session.Structures.Revision : 0;
            int membershipRev = alive;
            // order-free over the selected buildings (a HashSet), mixed so that {1,2} and {3} differ
            long buildingHash = 0;
            if (buildingsSelected) foreach (int b in commander.SelectedBuildings) buildingHash += unchecked((long)(uint)b * (long)0x9E3779B97F4A7C15UL) ^ ((long)b << 29);
            long sig = 17;
            void Mix(long v) { unchecked { sig = sig * 1099511628211L ^ v; } }
            Mix(site.Id); Mix(site.Owner); Mix(site.Headquarters); Mix(site.Operational ? 1 : 0); Mix(site.Tier); Mix(site.Contested ? 1 : 0);
            Mix(site.Capture > 0 ? 1 : 0); Mix(site.Slots?.Length ?? -1); Mix(commander.SelectedPickup); Mix(buildingHash);
            Mix(units.Selected.Count); Mix(unitHash); Mix(structureRev); Mix(membershipRev);
            if (sig == CardSigDirty || sig == CardSigTool) sig = 0;
            if (!force && sig == cmdCardSignature) { foreach (var update in cmdCardLive) update(); return; }
            cmdCardSignature = sig;
            // a new subject (or more units) cross-fades the content in; casualties only resize the panel smoothly
            int subject = site.Id * 397 ^ commander.SelectedPickup * 31 ^ (units.Selected.Count > 0 ? 1 : 0);
            foreach (int b in commander.SelectedBuildings) subject ^= b * 7;
            bool freshContent = subject != cardSubject || alive > cardUnits;
            cardSubject = subject; cardUnits = alive;
            bool wasShown = UiKit.IsShown(card);
            cardResize?.Arm();
            card.Clear();
            cmdCardLive.Clear();
            cmdGrid = null;   // a command grid (Hud.CommandGrid.cs) raises the height limit while it is on the card
            card.style.maxHeight = SelectionPanelMaxHeight;
            card.RemoveFromClassList("se-sel-panel");
            if (commander.SelectedPickup != 0) PickupCard();
            else if (site.Id > 0) SiteCard(site);
            else if (commander.SelectedBuildings.Count > 0) BuildingStatusCard();
            else if (units.Selected.Count > 0) UnitStatusCard();
            UiKit.SetShown(card, card.childCount > 0);
            if (wasShown && freshContent) UiKit.EnterChildren(card, 0, 16);
            foreach (var update in cmdCardLive) update();
        }

        /// <summary>
        /// The header of a building, site or cache card (C1, 2026-12-12), laid out like the unit panel's: a 48 px portrait
        /// (the subject's icon, an owner edge for anything not yours, level pips along its bottom), the name, and a
        /// one-line status under it. Live parts (the status, the pips) are set through <see cref="SetCardSub"/> and
        /// <see cref="SetCardPips"/>, which touch the elements only when the value changed.
        /// </summary>
        sealed class CardHead
        {
            public VisualElement Root, Portrait, Pips;
            public IconElement Icon;
            public RankElement Rank;
            public Label Name, Sub;
            public string SubShown;
            public int Level = -1, Max = -1;
        }

        CardHead CardHeader(string icon, string title, string sub = null, int owner = int.MinValue)
        {
            var h = new CardHead();
            h.Root = UiKit.El("se-card-head", card);
            h.Portrait = UiKit.El("se-sel-portrait", h.Root);
            h.Portrait.Add(h.Icon = new IconElement(icon ?? "", "se-sel-portrait-icon"));
            h.Portrait.Add(h.Rank = new RankElement());   // 0.9.0: the building's rank tab (hidden at level 0)
            if (owner != int.MinValue && owner != session.CivId) h.Portrait.style.borderLeftColor = UiKit.RelationColor(session, owner);
            var titles = UiKit.El("se-sel-titles", h.Root);
            h.Name = UiKit.Text(title, "se-sel-title", titles);
            h.Sub = UiKit.Text("", "se-sel-sub", titles);
            SetCardSub(h, sub);
            return h;
        }

        /// <summary>The status line under the name (hidden when empty); the full text is the tooltip when it is cut off.</summary>
        static void SetCardSub(CardHead h, string sub)
        {
            sub ??= "";
            if (sub == h.SubShown) return;
            h.SubShown = sub;
            h.Sub.text = sub;
            h.Sub.tooltip = sub.Length > 40 ? sub : null;
            h.Sub.style.display = sub.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }

        /// <summary>Level (or tier) pips along the portrait's bottom edge: <paramref name="level"/> of <paramref name="max"/> lit; max 0 hides them.</summary>
        static void SetCardPips(CardHead h, int level, int max)
        {
            max = Mathf.Clamp(max, 0, 5);
            level = Mathf.Clamp(level, 0, max);
            if (level == h.Level && max == h.Max) return;
            if (max != h.Max)
            {
                h.Max = max;
                if (h.Pips == null) { h.Pips = UiKit.El("se-card-pips", h.Portrait); h.Pips.pickingMode = PickingMode.Ignore; }
                h.Pips.Clear();
                for (int k = 0; k < max; k++) UiKit.El("se-card-pip", h.Pips).pickingMode = PickingMode.Ignore;
                h.Pips.style.display = max > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
            h.Level = level;
            for (int k = 0; k < h.Pips.childCount; k++) h.Pips[k].EnableInClassList("se-card-pip--on", k < level);
        }

        Label CardLine(string cls = "se-cmd-card-line") => UiKit.Text("", cls, card);

        /// <summary>A 4 px bar with a caption beside it; value 0..100 (or below 0 to hide the row). Touches styles only on change.</summary>
        void CardBar(Func<float> value, Func<string> caption, Func<Color> color = null)
        {
            var row = UiKit.El("se-cmd-bar-row", card);
            var track = UiKit.El("se-cmd-bar", row);
            var fill = UiKit.El("se-cmd-bar-fill", track);
            var text = UiKit.Text("", "se-cmd-bar-caption", row);
            float shownValue = float.NaN; bool shownHidden = false; Color shownColor = Color.clear;
            int snap = -1;
            cmdCardLive.Add(() =>
            {
                // every bar reads snapshot data (health, progress, works, fuel): the caption string is built once per
                // snapshot, not every frame
                if (snap == session.Snapshots) return;
                snap = session.Snapshots;
                float v = value();
                bool hidden = v < 0;
                if (hidden != shownHidden)
                {
                    shownHidden = hidden;
                    row.style.visibility = hidden ? new StyleEnum<Visibility>(Visibility.Hidden) : new StyleEnum<Visibility>(StyleKeyword.Null);   // inherit: the hidden interface (F10) hides it too
                }
                if (!(Mathf.Abs(v - shownValue) < .05f)) { shownValue = v; fill.style.width = Length.Percent(Mathf.Clamp(v, 0, 100)); }
                if (color != null) { var c = color(); if (c != shownColor) { shownColor = c; fill.style.backgroundColor = c; } }
                string t = caption?.Invoke() ?? "";
                if (text.text != t) text.text = t;
            });
        }

        static Color HealthColor(float hp) => hp > 60 ? UiKit.Token("good") : hp > 30 ? UiKit.Token("warn") : UiKit.Token("bad");

        float SelectionHp()
        {
            float hp = 0; int n = 0;
            foreach (int id in units.Selected) if (session.Units.TryGet(id, out var r)) { hp += r.Hp; n++; }
            return n > 0 ? hp / n : 0;
        }

        void PickupCard()
        {
            if (!session.Pickups.TryGetValue(commander.SelectedPickup, out var pickup))
            { CardHeader("materials", "Materials collected", "Picked up by your troops"); return; }
            bool energy = pickup.Resource == "energy";
            var head = CardHeader(energy ? "energy" : "materials", $"{(energy ? "Energy" : "Materials")} cache");
            // gradual collection (2026-11-19): what is left, live, and the pace (5 a second per unit at the cache);
            // rebuilt only when one of the shown numbers changed
            int id = pickup.Id, shownAmount = -1, shownCollecting = -1; bool shownMemory = false, shownGone = false;
            void Refresh()
            {
                if (!session.Pickups.TryGetValue(id, out var p)) { if (!shownGone) { shownGone = true; SetCardSub(head, "Collected"); } return; }
                if (p.Amount == shownAmount && p.Collecting == shownCollecting && p.Memory == shownMemory) return;
                shownAmount = p.Amount; shownCollecting = p.Collecting; shownMemory = p.Memory;
                string left = p.Max > 0 && p.Max != p.Amount ? $"{p.Amount} / {p.Max} left" : $"{p.Amount} {(energy ? "Energy" : "Materials")}";
                SetCardSub(head, p.Memory ? left + " · last seen" : p.Collecting > 0
                    ? $"{left} · {p.Collecting} unit{(p.Collecting == 1 ? "" : "s")} collecting, +{5 * p.Collecting}/s"
                    : $"{left} · units collect 5 a second each");
            }
            Refresh();
            cmdCardLive.Add(Refresh);
        }

        void SiteCard(ObjectiveSite site)
        {
            bool own = site.Owner == session.CivId;
            string glyph = site.IsBase ? own && site.Headquarters != 0 ? "hq" : "house" : OutpostGlyph(site.Kind);
            int siteId = site.Id;
            // the portrait's edge names the owner (not yours); the line under the name says the site's state in words
            var head = CardHeader(glyph, site.Name, null, site.Owner < 0 ? int.MinValue : site.Owner);
            head.Portrait.tooltip = site.IsBase ? "A base site: capture its command zone, then establish a base" : "An outpost site";
            // fb/ruinperks: a city ruin names its kind and the perk its headquarters brings (RUIN_TYPES bonus), on every card
            if (site.IsBase && SiteDefinition(site) is JToken ruinDef)
            {
                string perk = ProtocolDecoder.Str(ruinDef["name"], "Ruin") + " · " + ProtocolDecoder.Str(ruinDef["bonus"], "");
                UiKit.Text(perk, "se-cmd-card-meta", card);
                head.Portrait.tooltip += "\n" + perk;
            }
            string shownStatus = null;
            int statusSnap = -1;
            void LiveStatus(Func<ObjectiveSite, string> text) => cmdCardLive.Add(() =>
            {
                if (statusSnap == session.Snapshots) return;   // sites change with the snapshot only
                statusSnap = session.Snapshots;
                if (!session.Objectives.TryGetValue(siteId, out var s)) return;
                string t = text(s);
                if (t != shownStatus) { shownStatus = t; SetCardSub(head, t); }
            });
            if (!own || !site.IsBase)
            {
                // enemy or neutral site: who holds it (with the capture state while it is being taken), capture bar
                string holder = site.Owner < 0 ? "Unclaimed" : own ? "Yours" : FactionName(site.Owner);
                LiveStatus(s => s.Contested || s.Capture > 0 ? holder + " · " + CaptureText(s) : holder);
                CaptureBar(siteId, false);
                return;
            }
            if (site.Headquarters == 0)
            {
                LiveStatus(SiteStatus);
                CaptureBar(siteId, true);
                return;
            }
            if (!site.Operational)
            {
                SetCardSub(head, "Rebuilding the headquarters");
                CardBar(() => session.Objectives.TryGetValue(siteId, out var s) ? s.Build : 0, () => session.Objectives.TryGetValue(siteId, out var s) ? $"Reconstructing {s.Build:0}%" : "");
                return;
            }
            // own base: tier pips on the portrait, "Tier II headquarters" under the name; a row with income and sockets;
            // HQ condition bar. Income sums the base's buildings, so it is recomputed only when a snapshot arrives.
            var info = UiKit.El("se-cmd-base-row", card);
            var income = UiKit.Text("", "se-cmd-card-line se-cmd-base-income", info);
            var sockets = UiKit.Text("", "se-cmd-card-meta se-cmd-base-sockets", info);
            int snap = -1, shownTier = -1;
            cmdCardLive.Add(() =>
            {
                if (snap == session.Snapshots) return;
                snap = session.Snapshots;
                if (!session.Objectives.TryGetValue(siteId, out var s)) return;
                SetCardPips(head, s.Tier, 3);
                if (s.Tier != shownTier)
                {
                    shownTier = s.Tier;
                    SetCardSub(head, $"Tier {Tier(s.Tier)} headquarters");
                    head.Portrait.tooltip = $"Base tier {Tier(s.Tier)} of III: raise it from the base wheel's top segment";
                }
                var (m, e) = BaseIncome(siteId);
                string t = $"+{m:0.0}/s Materials · +{e:0.0}/s Energy";
                if (income.text != t) income.text = t;
                int used = Mathf.Max(0, s.Capacity - (s.Slots?.Length ?? 0));
                t = $"{used}/{s.Capacity} pads used";
                if (sockets.text != t) sockets.text = t;
            });
            int hqId = site.Headquarters;
            if (session.Structures.Buildings.TryGetValue(hqId, out var hqRecord) && GarrisonCapacity(hqRecord.Type) > 0) GarrisonPanel(hqId);
            CardBar(() => session.Structures.Buildings.TryGetValue(hqId, out var hq) ? hq.Project != null ? hq.WorksPct : hq.Hp : 0,
                () => session.Structures.Buildings.TryGetValue(hqId, out var hq) ? hq.Project == "tier" ? $"Upgrading {hq.WorksPct}%" : hq.Project == "perimeter" ? $"Perimeter {hq.WorksPct}%" : $"Condition {hq.Hp}%" : "",
                () => session.Structures.Buildings.TryGetValue(hqId, out var hq) && hq.Project == null ? HealthColor(hq.Hp) : UiKit.Token("good"));
            // the headquarters' commands, laid out like its wheel (tier upgrade, units and their upgrades, engineers, perimeter)
            CommandGrid(() => session.Objectives.TryGetValue(siteId, out var s) && s.Operational ? BaseLayout(s) : null,
                () => session.Objectives.TryGetValue(siteId, out var s) ? BaseStructure(s) : "", hqId != 0 ? new[] { hqId } : Array.Empty<int>());
        }

        /// <summary>
        /// The capture bar of a site card (R7): a state glyph and words for rising, paused (contested) and draining
        /// (decaying) progress, so the state never rests on colour alone. Updated only when the state or the value moves.
        /// </summary>
        void CaptureBar(int siteId, bool securing)
        {
            var row = UiKit.El("se-cmd-bar-row", card);
            var glyph = new IconElement("", "se-cmd-bar-glyph");
            row.Add(glyph);
            var track = UiKit.El("se-cmd-bar", row);
            var fill = UiKit.El("se-cmd-bar-fill", track);
            var text = UiKit.Text("", "se-cmd-bar-caption se-cmd-bar-caption--wide", row);
            int shownState = -2; float shownCapture = -1f; bool shownVisible = true;
            cmdCardLive.Add(() =>
            {
                bool found = session.Objectives.TryGetValue(siteId, out var s);
                bool visible = found && (securing ? s.Capture > 0 && s.Capture < 100 || s.Contested : s.Capture > 0 || s.Contested);
                if (visible != shownVisible) { shownVisible = visible; row.style.visibility = visible ? new StyleEnum<Visibility>(StyleKeyword.Null) : new StyleEnum<Visibility>(Visibility.Hidden); }
                if (!visible) return;
                int state = CaptureState(s);
                if (state == shownState && Mathf.Abs(s.Capture - shownCapture) < .05f) return;
                bool stateChanged = state != shownState;
                shownState = state; shownCapture = s.Capture;
                fill.style.width = Length.Percent(Mathf.Clamp(s.Capture, 0, 100));
                string t = securing && state == 1 ? $"Securing {s.Capture:0}%" : CaptureText(s);
                if (text.text != t) text.text = t;
                if (!stateChanged) return;
                glyph.Kind = state == 1 ? "upgrade" : state == 2 ? "pause" : state == 3 ? "withdraw" : "";
                var color = state == 2 ? UiKit.Token("warn") : state == 3 ? UiKit.Token("bad")
                    : UiKit.RelationColor(session, s.Capturing >= 0 ? s.Capturing : s.Owner);
                glyph.Tint = color;
                fill.style.backgroundColor = color;
                // a draining bar reads as emptying: dimmed fill
                fill.style.opacity = state == 3 ? .6f : 1f;
            });
        }

        (float materials, float energy) BaseIncome(int siteId)
        {
            float m = 0, e = 0;
            foreach (var b in session.Structures.Buildings.Values)
            {
                if (b.City != siteId || b.Owner != session.CivId || !b.Done) continue;
                var d = Defs?["BUILDINGS"]?[b.Type];
                // baseui: processors and generators with their level output and the player's taper share (Hud.Taper.cs)
                float f = d?["taper"] != null ? LevelOutput(d, b.Level) * TaperShare(b.Type) : 1f;
                m += ProtocolDecoder.Float(d?["materials"]) * f;
                e += ProtocolDecoder.Float(d?["energy"]) * f;
            }
            return (m, e);
        }

        static string OutpostGlyph(string kind) => kind switch
        {
            "supply" => "materials", "energy" => "energy", "radar" => "sensor", "repair" => "repair", "defense" => "bunker", _ => "house"
        };

        void BuildingStatusCard()
        {
            var selected = commander.SelectedBuildings.Where(session.Structures.Buildings.ContainsKey).Select(id => session.Structures.Buildings[id]).ToArray();
            if (selected.Length == 0) return;
            var first = selected[0];
            string title = selected.Length == 1 ? NameOf("BUILDINGS", first.Type) : $"{selected.Length} × {NameOf("BUILDINGS", first.Type)}";
            if (selected.Any(b => b.Type != first.Type)) title = $"{selected.Length} facilities";
            bool mixed = selected.Any(b => b.Type != first.Type);
            var head = CardHeader(Icons.BuildingKind(first.Type), title, null, first.Owner);
            // the portrait's tooltip holds the definition's numbers (health, weapon, range, claims, garrison, what it trains)
            if (!mixed) head.Portrait.tooltip = StructureInfo(first.Type);
            // levels: pips on the portrait (the lowest level among several of one type) and words under the name
            var levelDef = mixed ? null : Defs?["BUILDINGS"]?[first.Type]?["levels"] as JObject;
            int maxLevel = levelDef != null ? ProtocolDecoder.Int(levelDef["max"], 3) : 0;
            int[] ids = selected.Select(b => b.Id).ToArray();
            string owner = first.Owner == session.CivId ? null : FactionName(first.Owner);
            int buildingSnap = -1;
            cmdCardLive.Add(() =>
            {
                if (buildingSnap == session.Snapshots) return;
                buildingSnap = session.Snapshots;
                int level = int.MaxValue; bool building = false;
                foreach (int id in ids)
                    if (session.Structures.Buildings.TryGetValue(id, out var b)) { level = Mathf.Min(level, Mathf.Max(1, b.Level)); building |= !b.Done; }
                if (level == int.MaxValue) level = 1;
                if (maxLevel > 0) { SetCardPips(head, level, maxLevel); head.Rank.Level = building ? 0 : level; }   // 0.9.0: rank chevrons on the portrait
                string sub = building ? "Under construction"
                    : maxLevel > 0 ? (ids.Length > 1 ? $"Level {level}+ of {maxLevel}" : $"Level {level} of {maxLevel}") : null;
                if (owner != null) sub = sub != null ? owner + " · " + sub : owner;
                SetCardSub(head, sub);
            });
            int firstId = first.Id;
            CardBar(() =>
            {
                if (!session.Structures.Buildings.TryGetValue(firstId, out var b)) return -1;
                return !b.Done ? b.Progress : b.Project != null || b.WorksKind != null ? b.WorksPct : b.Hp;
            }, () =>
            {
                if (!session.Structures.Buildings.TryGetValue(firstId, out var b)) return "";
                if (!b.Done) return $"Construction {b.Progress}%";
                if (b.Project != null) return $"{ProjectName(b.Project)} {b.WorksPct}%";
                if (b.WorksKind != null) return $"{(b.WorksKind == "repair" ? "Repairing" : "Upgrading")} {b.WorksPct}%";
                return $"Condition {b.Hp}%";
            }, () => session.Structures.Buildings.TryGetValue(firstId, out var b) && b.Done && b.Project == null && b.WorksKind == null ? HealthColor(b.Hp) : UiKit.Token("good"));
            if (first.Owner != session.CivId) return;
            if (selected.Length == 1 && first.Done && GarrisonCapacity(first.Type) > 0) GarrisonPanel(first.Id);
            var trainerIds = selected.Where(b => Defs?["BUILDINGS"]?[b.Type]?["trains"] is JArray).Select(b => b.Id).ToArray();
            // 2026-12-14 (Halo Wars-style panel): upgrades on the left, units on the right, laid out like the wheel
            if (selected.Length == 1 && first.Type == "town")
            {
                int siteId = first.City;
                if (session.Objectives.TryGetValue(siteId, out var hqSite) && hqSite.Operational)
                    CommandGrid(() => session.Objectives.TryGetValue(siteId, out var s) && s.Operational ? BaseLayout(s) : null,
                        () => session.Objectives.TryGetValue(siteId, out var s) ? BaseStructure(s) : "", trainerIds);
                return;
            }
            CommandGrid(() => BuildingLayout(OwnBuildings(ids)), () => BuildingStructure(ids), trainerIds);
        }

        // ------------------------------------------------------------------ garrison on the card (W4, R4)
        const int GarrisonChips = 6;

        /// <summary>
        /// A structure's garrison: "Garrison 2/4 · 2 firing" with Exit rally / Clear / Eject all, and one chip per
        /// occupant (a gold top edge marks a firing slot). Click a chip to select that squad; right-click ejects it.
        /// Updated only when the snapshot changes.
        /// </summary>
        void GarrisonPanel(int buildingId)
        {
            var head = UiKit.El("se-cmd-bar-row se-cmd-panel-head", card);
            head.Add(new IconElement("bunker", "se-cmd-panel-glyph"));
            var summary = UiKit.Text("", "se-cmd-card-line se-cmd-grow", head);
            SmallButton("Exit rally", null, () => BeginGarrisonExitRally(buildingId), "Set where squads go when they step out (click the ground)", head, 70);
            var clearRally = SmallButton(null, "close", () => ClearGarrisonExitRally(buildingId), "Clear the exit rally point", head, 22);
            var eject = SmallButton("Eject all", null, () => Ungarrison(buildingId), "Every squad steps out", head, 64);
            var chipsRow = UiKit.El("se-cmd-queue se-cmd-chips", card);
            var chips = new VisualElement[GarrisonChips];
            var chipIcons = new IconElement[GarrisonChips];
            var chipUnit = new int[GarrisonChips];
            for (int k = 0; k < GarrisonChips; k++)
            {
                int index = k;
                var chip = UiKit.El("se-cmd-queue-item se-cmd-chip", chipsRow);
                var icon = new IconElement("", "se-cmd-chip-icon");
                chip.Add(icon);
                chip.RegisterCallback<PointerDownEvent>(e =>
                {
                    int id = chipUnit[index];
                    if (id == 0) return;
                    if (e.button == 0) commander.SelectUnits(new[] { id });
                    else if (e.button == 1) Ungarrison(buildingId, id);
                    e.StopPropagation();
                });
                chips[k] = chip; chipIcons[k] = icon;
            }
            var none = UiKit.Text("Empty · select infantry squads and right-click this structure (or Garrison on their wheel)", "se-cmd-card-meta se-cmd-flush", chipsRow);
            int snap = -1; string shownSummary = null; bool shownRally = true, shownAny = true;
            var shownChip = new int[GarrisonChips];
            for (int k = 0; k < GarrisonChips; k++) shownChip[k] = -1;
            cmdCardLive.Add(() =>
            {
                if (snap == session.Snapshots) return;
                snap = session.Snapshots;
                if (!session.Structures.Buildings.TryGetValue(buildingId, out var b)) return;
                int n = b.Garrison?.Length ?? 0, slots = FiringSlots(b.Type);
                string text = "Garrison · " + GarrisonSummary(buildingId);
                if (text != shownSummary) { shownSummary = text; summary.text = text; }
                if (b.HasGarrisonExit != shownRally) { shownRally = b.HasGarrisonExit; clearRally.style.display = shownRally ? DisplayStyle.Flex : DisplayStyle.None; }
                bool any = n > 0;
                if (any != shownAny) { shownAny = any; eject.SetEnabled(any); none.style.display = any ? DisplayStyle.None : DisplayStyle.Flex; }
                for (int k = 0; k < GarrisonChips; k++)
                {
                    int id = k < n ? b.Garrison[k] : 0;
                    chipUnit[k] = id;
                    if (id == shownChip[k]) continue;
                    shownChip[k] = id;
                    chips[k].style.display = id != 0 ? DisplayStyle.Flex : DisplayStyle.None;
                    if (id == 0) continue;
                    string type = UnitTypeOf(id) ?? "";
                    chipIcons[k].Kind = type;
                    bool firing = k < slots;
                    chips[k].EnableInClassList("se-cmd-chip--firing", firing);   // a brass-warm top edge: this squad shoots
                    chips[k].tooltip = (type.Length > 0 ? NameOf("UNITS", type) : "Squad") + (firing ? "\nIn a firing slot: shoots from the structure" : "\nSheltered: protected, not firing")
                        + "\nClick: select · right-click: eject";
                }
            });
        }

        // ------------------------------------------------------------------ small card buttons (garrison, production status)
        static UnityEngine.UIElements.Button SmallButton(string label, string icon, Action click, string tooltip, VisualElement parent, float width)
        {
            var b = string.IsNullOrEmpty(label) ? UiKit.IconButton(icon, click, tooltip, parent, 22) : UiKit.Button(label, click, parent, null, null);
            b.AddToClassList("se-cmd-small");   // 22 high, compact padding, 11 px text (SE.Command.uss)
            b.style.width = width; b.style.minWidth = width;   // per button: fits its own label
            b.focusable = false;
            if (!string.IsNullOrEmpty(tooltip)) b.tooltip = tooltip;
            return b;
        }

        string ProjectName(string project) => project switch
        {
            "tier" => "Upgrading", "perimeter" => "Perimeter", "missile" => "Missile assembly",
            _ => Defs?["TECHS"]?[project] != null ? NameOf("TECHS", project) : "Upgrading"
        };

        // The unit selection panel (UnitStatusCard: header, tiles / type boxes, state readout, order strip) is in Hud.Selection.cs.

        // ------------------------------------------------------------------ world markers (B5)
        sealed class SiteBadge : VisualElement
        {
            public int Shape;            // 0 filled circle (own), 1 diamond (enemy), 2 hollow ring (neutral / outpost)
            public Color Color = Color.white;
            public float Progress = -1;  // 0..1 capture/rebuild arc
            public Color ProgressColor = Color.white;
            public int Pips;             // tier pips (0 hides)
            public bool Contested;
            public float Pulse;
            /// <summary>Capture state glyph beside the badge (R7): 0 none, 1 rising (up chevron), 2 paused (two bars), 3 draining (down chevron).</summary>
            public int CaptureState;

            public SiteBadge()
            {
                pickingMode = PickingMode.Ignore;
                style.position = Position.Absolute; style.left = 0; style.top = 0; style.width = 28; style.height = 38;
                generateVisualContent += Paint;
            }

            /// <summary>Applies the visual state; repaints only when something drawn changed (the pulse matters only while contested).</summary>
            public void Set(int shape, Color color, float progress, Color progressColor, int pips, bool contested, float pulse, int captureState = 0)
            {
                if (!contested) pulse = 0f;
                if (shape == Shape && color == Color && progress == Progress && progressColor == ProgressColor && pips == Pips && contested == Contested
                    && Mathf.Abs(pulse - Pulse) < .02f && captureState == CaptureState) return;
                Shape = shape; Color = color; Progress = progress; ProgressColor = progressColor; Pips = pips; Contested = contested; Pulse = pulse;
                CaptureState = captureState;
                MarkDirtyRepaint();
            }

            /// <summary>The capture state glyph at the badge's top-right (shape, not colour only).</summary>
            void PaintCaptureState(Painter2D p)
            {
                if (CaptureState == 0) return;
                var o = new Vector2(29, 3);   // just right of the badge, above the name
                p.fillColor = new Color(.03f, .05f, .06f, .75f);
                p.BeginPath(); p.Arc(o + new Vector2(5, 5), 6.5f, 0f, 360f); p.Fill();
                if (CaptureState == 2)
                {
                    p.fillColor = new Color(1f, .82f, .4f, 1f);
                    p.BeginPath(); p.MoveTo(o + new Vector2(2, 1)); p.LineTo(o + new Vector2(4, 1)); p.LineTo(o + new Vector2(4, 9)); p.LineTo(o + new Vector2(2, 9)); p.ClosePath(); p.Fill();
                    p.BeginPath(); p.MoveTo(o + new Vector2(6, 1)); p.LineTo(o + new Vector2(8, 1)); p.LineTo(o + new Vector2(8, 9)); p.LineTo(o + new Vector2(6, 9)); p.ClosePath(); p.Fill();
                    return;
                }
                bool up = CaptureState == 1;
                p.fillColor = up ? ProgressColor : new Color(.95f, .42f, .34f, 1f);
                p.BeginPath();
                if (up) { p.MoveTo(o + new Vector2(5, 0.5f)); p.LineTo(o + new Vector2(10, 8.5f)); p.LineTo(o + new Vector2(0, 8.5f)); }
                else { p.MoveTo(o + new Vector2(0, 1.5f)); p.LineTo(o + new Vector2(10, 1.5f)); p.LineTo(o + new Vector2(5, 9.5f)); }
                p.ClosePath(); p.Fill();
            }

            void Paint(MeshGenerationContext ctx)
            {
                var p = ctx.painter2D;
                var c = new Vector2(14, 14);
                if (Shape == 0)
                {
                    p.fillColor = new Color(Color.r, Color.g, Color.b, .85f);
                    p.BeginPath(); p.Arc(c, 12f, 0f, 360f); p.Fill();
                    p.strokeColor = new Color(1, 1, 1, .9f); p.lineWidth = 1f;
                    p.BeginPath(); p.Arc(c, 12f, 0f, 360f); p.Stroke();
                }
                else if (Shape == 1)
                {
                    p.fillColor = new Color(Color.r, Color.g, Color.b, .85f);
                    p.BeginPath(); p.MoveTo(c + new Vector2(0, -13)); p.LineTo(c + new Vector2(13, 0)); p.LineTo(c + new Vector2(0, 13)); p.LineTo(c + new Vector2(-13, 0)); p.ClosePath(); p.Fill();
                    p.strokeColor = new Color(0, 0, 0, .6f); p.lineWidth = 1f;
                    p.BeginPath(); p.MoveTo(c + new Vector2(0, -13)); p.LineTo(c + new Vector2(13, 0)); p.LineTo(c + new Vector2(0, 13)); p.LineTo(c + new Vector2(-13, 0)); p.ClosePath(); p.Stroke();
                }
                else
                {
                    p.fillColor = new Color(.03f, .05f, .06f, .55f);
                    p.BeginPath(); p.Arc(c, 11f, 0f, 360f); p.Fill();
                    p.strokeColor = Color; p.lineWidth = 2f;
                    p.BeginPath(); p.Arc(c, 11f, 0f, 360f); p.Stroke();
                }
                if (Progress >= 0)
                {
                    p.strokeColor = new Color(0, 0, 0, .45f); p.lineWidth = 3f;
                    p.BeginPath(); p.Arc(c, 13.5f, 0f, 360f); p.Stroke();
                    if (Progress > 0)
                    {
                        p.strokeColor = ProgressColor; p.lineWidth = 3f; p.lineCap = LineCap.Butt;
                        int steps = Mathf.Max(2, Mathf.CeilToInt(Progress * 36));
                        p.BeginPath();
                        for (int k = 0; k <= steps; k++)
                        {
                            float a = Mathf.Clamp01(Progress) * Mathf.PI * 2 * k / steps;
                            var pt = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * 13.5f;
                            if (k == 0) p.MoveTo(pt); else p.LineTo(pt);
                        }
                        p.Stroke();
                    }
                }
                if (Contested)
                {
                    p.strokeColor = new Color(.95f, .3f, .24f, .5f + .5f * Pulse); p.lineWidth = 2f;
                    p.BeginPath(); p.Arc(c, 16f, 0f, 360f); p.Stroke();
                }
                PaintCaptureState(p);
                if (Pips > 0)
                {
                    for (int k = 0; k < 3; k++)
                    {
                        float x = 14 - 10 + k * 8, y = 31;
                        p.fillColor = k < Pips ? Color : new Color(1, 1, 1, .2f);
                        p.BeginPath(); p.MoveTo(new Vector2(x - 3, y - 3)); p.LineTo(new Vector2(x + 3, y - 3)); p.LineTo(new Vector2(x + 3, y + 3)); p.LineTo(new Vector2(x - 3, y + 3)); p.ClosePath(); p.Fill();
                    }
                }
            }
        }

        sealed class ObjectiveMarker
        {
            public VisualElement Root;
            public SiteBadge Badge;
            public IconElement Icon;
            public Label Name;
            public int SeenFrame = -1;
            public bool Shown;
            public Vector2 At = new Vector2(float.NaN, float.NaN);
        }

        const int MaxObjectiveMarkers = 120;

        public void DrawObjectives(Func<ObjectiveSite, Vector3> project, float zoom)
        {
            if (!session.ActionRts || MenuVisible || topbar == null || topbar.style.display == DisplayStyle.None)
            {
                if (objectiveLayer != null) objectiveLayer.style.display = DisplayStyle.None;
                return;
            }
            if (objectiveLayer == null)
            {
                objectiveLayer = UiKit.El("se-cmd-markers");
                objectiveLayer.pickingMode = PickingMode.Ignore;
                objectiveLayer.style.position = Position.Absolute;
                objectiveLayer.style.left = 0; objectiveLayer.style.top = 0; objectiveLayer.style.right = 0; objectiveLayer.style.bottom = 0;
                root.Insert(0, objectiveLayer);
            }
            objectiveLayer.style.display = DisplayStyle.Flex;
            int frame = Time.frameCount, shownCount = 0;
            float width = root.layout.width, height = root.layout.height;
            if (float.IsNaN(width) || width <= 0) { HideUnseenMarkers(frame); return; }
            float pulse = .5f + .5f * Mathf.Sin(Time.unscaledTime * 6f);
            foreach (var site in session.Objectives.Values)
            {
                if (shownCount >= MaxObjectiveMarkers) break;
                var sp = project(site);
                if (sp.z <= 0) continue;
                var p = ToPanel(sp);
                // cull in panel space against the floating top group (48) and the bottom band (92) — defect 29
                if (p.x < 14 || p.x > width - 14 || p.y < 48 || p.y > height - 92) continue;
                if (!objectiveMarkers.TryGetValue(site.Id, out var mark))
                {
                    var markerRoot = UiKit.El("se-cmd-marker");
                    markerRoot.pickingMode = PickingMode.Ignore;
                    markerRoot.style.position = Position.Absolute;
                    // markers follow the camera every frame: moved by translate (no layout pass)
                    markerRoot.style.left = 0; markerRoot.style.top = 0;
                    markerRoot.usageHints = UsageHints.DynamicTransform;
                    objectiveLayer.Add(markerRoot);
                    var badge = new SiteBadge();
                    markerRoot.Add(badge);
                    var icon = new IconElement("", "se-cmd-marker-icon");
                    icon.style.position = Position.Absolute; icon.style.left = 6; icon.style.top = 6; icon.style.width = 16; icon.style.height = 16;
                    markerRoot.Add(icon);
                    var name = UiKit.Text("", "se-cmd-marker-name", markerRoot);
                    name.pickingMode = PickingMode.Ignore;
                    name.style.position = Position.Absolute; name.style.left = 32; name.style.top = 6; name.style.maxWidth = 110;
                    name.style.overflow = Overflow.Hidden; name.style.textOverflow = TextOverflow.Ellipsis; name.style.whiteSpace = WhiteSpace.NoWrap;
                    name.style.display = DisplayStyle.None;
                    objectiveMarkers[site.Id] = mark = new ObjectiveMarker { Root = markerRoot, Badge = badge, Icon = icon, Name = name };
                }
                mark.SeenFrame = frame;
                shownCount++;
                bool own = site.Owner == session.CivId, enemy = site.Owner >= 0 && !own && session.IsHostile(site.Owner);
                bool hq = site.IsBase && site.Headquarters != 0;
                bool detailed = site.Contested || site.Capture > 0 || site.Id == commander.SelectedObjective ||
                    zoom < 14 && Mathf.Abs(p.x - width * .5f) < 230 && Mathf.Abs(p.y - height * .5f) < 160;
                var relation = UiKit.RelationColor(session, site.Owner);
                int shape;
                if (site.IsBase && site.Owner >= 0 && hq) { shape = enemy ? 1 : 0; mark.Icon.Kind = enemy ? "skirmish" : "hq"; }
                else { shape = 2; mark.Icon.Kind = site.IsBase ? "house" : OutpostGlyph(site.Kind); }
                var color = site.Owner < 0 ? UiKit.Token("neutral") : relation;
                mark.Icon.Tint = shape == 2 ? color : Color.white;
                int pips = hq && site.Operational && site.Tier > 0 && (own || enemy || site.Owner >= 0) ? Mathf.Clamp(site.Tier, 1, 3) : 0;
                float progress = site.Capture > 0 ? site.Capture / 100f : hq && !site.Operational ? site.Build / 100f : -1f;
                var progressColor = site.Capturing >= 0 ? UiKit.RelationColor(session, site.Capturing) : relation;
                int captureState = site.Memory ? 0 : CaptureState(site);
                if (captureState == 3) progressColor = UiKit.Token("bad");   // draining: the arc turns red and shrinks
                mark.Badge.Set(shape, color, progress, progressColor, pips, site.Contested, pulse, captureState);
                if (!mark.Shown) { mark.Shown = true; mark.Root.style.display = DisplayStyle.Flex; }
                var at = new Vector2(p.x - 14, p.y - 24);
                if (!((at - mark.At).sqrMagnitude <= .0025f)) { mark.At = at; mark.Root.style.translate = new Translate(at.x, at.y); }
                mark.Root.style.opacity = site.Memory ? .6f : 1f;
                var nameDisplay = detailed ? DisplayStyle.Flex : DisplayStyle.None;
                if (mark.Name.style.display != nameDisplay) mark.Name.style.display = nameDisplay;
                if (detailed)
                {
                    string label = captureState == 2 ? "Contested · paused" : captureState == 3 ? "Draining" : site.Name;
                    if (mark.Name.text != label) mark.Name.text = label;
                }
            }
            HideUnseenMarkers(frame);
        }

        /// <summary>Hides the markers not drawn this frame (display is touched only when it changes).</summary>
        void HideUnseenMarkers(int frame)
        {
            foreach (var marker in objectiveMarkers.Values)
                if (marker.Shown && marker.SeenFrame != frame) { marker.Shown = false; marker.Root.style.display = DisplayStyle.None; }
            // memory pass 8: markers of sites that no longer exist (destroyed, or an earlier match's) are removed, not
            // kept hidden for the rest of the session
            if (objectiveMarkers.Count > session.Objectives.Count && frame >= markerPruneFrame)
            {
                markerPruneFrame = frame + 120;
                markerGone.Clear();
                foreach (var pair in objectiveMarkers) if (!session.Objectives.ContainsKey(pair.Key)) markerGone.Add(pair.Key);
                foreach (int id in markerGone) { objectiveMarkers[id].Root.RemoveFromHierarchy(); objectiveMarkers.Remove(id); }
            }
        }
        readonly List<int> markerGone = new List<int>();
        int markerPruneFrame;

        // ------------------------------------------------------------------ tutorial and result
        void ActionTutorial(float time)
        {
            if (tutorialStep < 0) { pointer.style.display = DisplayStyle.None; return; }
            if (stepAt == 0) { stepAt = time; startFocus = CameraFocus?.Invoke() ?? Vector3.zero; }
            int id = ProtocolDecoder.Int(Econ?["tutorialSite"]);
            session.Objectives.TryGetValue(id, out var site);
            int tile = -1;
            bool done = false;
            bool check = time >= tutorialCheckAt;
            if (check) tutorialCheckAt = time + .25f;
            string text;
            switch (tutorialStep)
            {
                case 0: text = "Pan with " + Input.InputFacade.PanKeysText() + " or the screen edges, and zoom with the wheel."; done = Vector3.Distance(startFocus, CameraFocus?.Invoke() ?? Vector3.zero) > 2.1f; break;
                case 1: text = "Select your rifle squads. Drag a box to select the entire force."; done = units.Selected.Count > 0; break;
                case 2: text = "Right-click terrain toward the marked ruins."; tile = site.Tile; done = commander.ActionMoveOrders > 0; break;
                case 3: text = AttackStepText(); tile = site.Tile; done = site.Capture > 0 || site.Owner == session.CivId; break;
                case 4: text = "Hold infantry inside the command zone until capture completes."; tile = site.Tile; done = site.Owner == session.CivId; break;
                case 5: text = "Click the secured ruin and choose Establish base on its wheel."; tile = site.Tile; done = site.Headquarters > 0; break;
                case 6: text = "Click your headquarters, pick an empty socket and build a Barracks and a Materials Processor."; tile = site.Tile; done = check && HasBuildingAt(site.Id, "barracks") && HasBuildingAt(site.Id, "depot"); break;
                case 7: text = "Click the Barracks and train reinforcements from its wheel."; done = check && session.Structures.Buildings.Values.Any(b => b.QueueLength > 0 && b.Owner == session.CivId); break;
                case 8: text = "Right-drag to deploy a defensive battle line near the city."; tile = site.Tile; done = commander.ActionFormations > 0; break;
                case 9: text = "Queue an Anti-Armor Squad to counter vehicles. Use terrain and hold position."; done = check && (session.Structures.Buildings.Values.Any(b => b.Queue?.Contains("anti_armor") == true) || session.Units.Records.Any(u => u.InUse && u.Owner == session.CivId && session.Units.Types.Name(u.TypeIndex) == "anti_armor")); break;
                case 10: text = "Hold the new base, then push toward an enemy headquarters."; tile = site.Tile; done = time - stepAt > 8f; break;
                case 11: text = "Destroy the enemy headquarters. Capture the ruin with infantry and rebuild it."; done = check && session.Objectives.Values.Any(s => s.Starting && s.Id != 1 && s.Owner == session.CivId); break;
                default: tutorialStep = -1; UiKit.Hide(coach); pointer.style.display = DisplayStyle.None; return;
            }
            if (coachShownStep != tutorialStep || !ReferenceEquals(coachShownText, text))
            {
                coachShownStep = tutorialStep; coachShownText = text;
                coachText.text = $"{tutorialStep + 1}/12 · {text}";
            }
            if (done) { tutorialStep++; stepAt = 0; }
            if (id > 0 && tile >= 0 && TileScreen?.Invoke(tile) is Vector3 sp && sp.z > 0)
            {
                var p = ToPanel(sp);
                MovePointer(p.x - 9, p.y - 59 - 6 * Mathf.Abs(Mathf.Sin(time * 4)));
                pointer.style.display = DisplayStyle.Flex;
            }
            else pointer.style.display = DisplayStyle.None;
        }

        // step 3 names the bound attack-move key (F by default; T is the terrain wheel since 2026-11-16), cached per key
        string attackStepText;
        KeyCode attackStepKey = KeyCode.None;
        string AttackStepText()
        {
            var k = Input.InputFacade.KeyFor("attack");
            if (attackStepText == null || k != attackStepKey)
            {
                attackStepKey = k;
                attackStepText = $"Press {SettingsView.KeyName(k)} for attack-move, click past the ruins and clear the defenders.";
            }
            return attackStepText;
        }

        // the coach text is set once per step; the scans over every building and unit run at 4 Hz
        int coachShownStep = -1;
        string coachShownText;
        float tutorialCheckAt;

        bool HasBuildingAt(int city, string type)
        {
            foreach (var b in session.Structures.Buildings.Values) if (b.City == city && b.Type == type) return true;
            return false;
        }

        /// <summary>The tutorial pointer bobs every frame: moved by translate (its left/top stay 0, no layout pass).</summary>
        void MovePointer(float x, float y) => pointer.style.translate = new Translate(x, y);

        public void MatchEnded(JObject winner)
        {
            int id = ProtocolDecoder.Int(winner?["civ"], -1);
            string result = id < 0 ? "Draw" : session.Spectator ? "Match complete" : session.IsHostile(id) ? "Defeat" : "Victory";
            string how = ProtocolDecoder.Str(winner?["how"], "Military Domination");
            ResultCard(result, $"{ProtocolDecoder.Str(winner?["name"], "")} · {how}" + HowExplained(how), -1);
            // the countdown ends with the match
            shownDomTeam = int.MinValue;
            if (dominanceBanner != null) UiKit.Hide(dominanceBanner);
            root.EnableInClassList("se-hud--dominance", false);
        }

        /// <summary>One line on what the victory condition means (game over <c>how</c>; actionGame.js checkVictory).</summary>
        string HowExplained(string how)
        {
            switch (how)
            {
                case "Military Domination": return "\nEvery rival headquarters fell.";
                case "Territorial Control": return "\nHeld most of the bases long enough.";
                case "Surrender": return "\nThe beaten rival conceded the war.";   // polishai: server endgame.concedeStep
                default: return "";
            }
        }
    }
}
