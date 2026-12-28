using System.Linq;
using SE.Core.Protocol;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Aircraft fuel in the interface (workstream D). The snapshot's air array carries own aircraft fuel as a
    /// byte (0-255) and a state code (0 on the pad, 1 refuelling, 2 airborne, 3 returning to base, 4 out of
    /// fuel). The selection card shows the lowest fuel among selected aircraft; hover cards can use
    /// <see cref="AirStatusText"/>.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>"Fuel 72% · Returning to base" for an own aircraft; null for ground units or enemy aircraft.</summary>
        public string AirStatusText(int unitId)
        {
            if (!session.ActionRts || !session.Units.TryGet(unitId, out var u) || u.AirState < 0 || u.Fuel < 0) return null;
            int pct = Mathf.RoundToInt(u.Fuel * 100f / 255f);
            string state = u.AirState switch
            {
                0 => "On the pad",
                1 => "Refuelling",
                3 => "Returning to base",
                4 => "Out of fuel",
                _ => null,
            };
            return state == null ? $"Fuel {pct}%" : $"Fuel {pct}% · {state}";
        }

        /// <summary>Lowest fuel (0-100) among selected own aircraft, or -1 when none are selected.</summary>
        float SelectionFuel()
        {
            float low = -1;
            foreach (int id in units.Selected)
                if (session.Units.TryGet(id, out var u) && u.AirState >= 0 && u.Fuel >= 0)
                {
                    float pct = u.Fuel * 100f / 255f;
                    low = low < 0 ? pct : Mathf.Min(low, pct);
                }
            return low;
        }

        /// <summary>Unit abilities that the air order buttons replace in the strip (R14): no duplicate Strike / Patrol buttons.</summary>
        static bool AirOrderAbility(string ability) => ability == "strike" || ability == "patrol" || ability == "gun_run";

        /// <summary>
        /// R14 (2026-12-18): the air orders of a selection with own aircraft: Strike, Attack, Patrol and Return to base. The
        /// same Commander calls as the patrol key and the right-click on an own base; the armed order's button is lit.
        /// </summary>
        void AirOrderButtons(VisualElement strip, string[] types)
        {
            if (!session.ActionRts || !types.Any(t => ProtocolDecoder.Bool(Defs?["UNITS"]?[t]?["air"]))) return;
            UiKit.El("se-sel-cmds-divider", strip);
            var strike = OrderButton(strip, "strike", null, "Strike",
                "Click a point: each aircraft makes one attack pass over it (the bomber a rolling bomb run along a fixed line), then flies home.",
                () => commander.ArmAirStrike(), null);
            var attack = OrderButton(strip, "focus_fire", null, "Attack",
                "Click an enemy: the aircraft attack it pass after pass until it is destroyed. Jets land to rearm when their passes run out (the bomber after 3 runs), then come back.",
                () => commander.ArmAirAttack(), null);
            var patrol = OrderButton(strip, "patrol", "air_patrol", "Patrol",
                "Drag a circle on the map: the aircraft hold that area and attack any enemy that enters it, refuelling and rearming on their own. Click for a default area; Shift-click waypoints for a patrol route.",
                () => commander.ArmAirPatrol(), null);
            // airctl 2026-12-28: cover a friendly ground unit wherever it goes (also: right-click it with only aircraft selected)
            var escort = OrderButton(strip, "cover", null, "Escort",
                "Click one of your ground units (or an ally's): the aircraft fly over it wherever it goes and attack enemies that come near it, refuelling and rearming on their own. With only aircraft selected, right-clicking a friendly ground unit does the same.",
                () => commander.ArmAirEscort(), null);
            if (SE.Runtime.PerfFlags.OffAirCtl) UiKit.Hide(escort);
            OrderButton(strip, "withdraw", null, "Return to base",
                "Fly home to land, refuel and rearm. Right-click one of your airfields or headquarters to land there.",
                () => commander.AirReturn(0), null);
            string shown = "\0";
            cmdCardLive.Add(() =>
            {
                string armed = commander.AirOrderArmed;
                if (armed == shown) return;
                shown = armed;
                strike.EnableInClassList("selected", armed == "strike");
                attack.EnableInClassList("selected", armed == "attack");
                patrol.EnableInClassList("selected", armed == "patrol");
                escort.EnableInClassList("selected", armed == "escort");
            });
            // airctl: a selection of aircraft and ground units splits in one click (or the air key, J). Its own row above the
            // order strip: a mixed selection's strip is already full.
            if (!SE.Runtime.PerfFlags.OffAirCtl && commander.SelectionMixesAir(out int air, out int ground) && strip.parent != null)
            {
                var split = new VisualElement();
                split.AddToClassList("se-sel-cmds");
                split.AddToClassList("se-sel-split");
                strip.parent.Insert(strip.parent.IndexOf(strip), split);
                UiKit.Text("Aircraft and ground units: split", "se-sel-split-label", split);
                OrderButton(split, "jet_fighter", "select_air", $"Aircraft only ({air})",
                    "Keep only the aircraft of this selection, to give them their own orders. Press the key again to swap to the ground units and back.",
                    () => commander.SplitSelection(true), null);
                OrderButton(split, "tank", null, $"Ground units only ({ground})",
                    "Keep only the ground units of this selection (Shift + the air key).",
                    () => commander.SplitSelection(false), null);
            }
        }

        // ------------------------------------------------------------------ the air wing chip (airctl 2026-12-28)
        // Bottom right, first in the control-group row: every aircraft you own at a glance and one click away. The count,
        // then how many are flying and how many are on the ground being serviced or ready; red when some are out of fuel.
        // Click: select them all (Shift adds; a second click within 0.4 s brings the camera to them). Lit while every one of
        // them is selected. Hidden while you have none.
        UnityEngine.UIElements.Button airWingChip;
        Label airWingCount, airWingState;
        int airWingShown = -1;

        /// <summary>Builds the chip into the control-group row (Hud.Command.cs).</summary>
        void BuildAirWingChip(VisualElement row)
        {
            airWingChip = UiKit.Chip("jet_fighter", row);
            airWingChip.AddToClassList("se-group-chip");
            airWingChip.AddToClassList("se-airwing");
            airWingChip.focusable = false;
            airWingCount = UiKit.Text("", "se-group-digit", airWingChip);
            airWingCount.pickingMode = PickingMode.Ignore;
            airWingState = UiKit.Text("", "se-airwing-state", airWingChip);
            airWingState.pickingMode = PickingMode.Ignore;
            if (KeyCapText("select_air") is string cap) UiKit.Text(cap, "se-sel-keycap", airWingChip).pickingMode = PickingMode.Ignore;
            airWingChip.clicked += () => commander.SelectAirWing(Input.InputFacade.Shift);
            UiKit.Hide(airWingChip);
        }

        /// <summary>Four times a second (Hud.Command.cs): the chip's counts. True while it is shown.</summary>
        bool UpdateAirWingChip()
        {
            if (airWingChip == null) return false;
            var c = commander.AirWing();
            bool show = c.Total > 0 && !SE.Runtime.PerfFlags.OffAirCtl;
            UiKit.SetShown(airWingChip, show);
            if (!show) { airWingShown = -1; return false; }
            int sig = c.Total | c.Up << 8 | c.Back << 16 | (c.Servicing + c.Ready) << 24;
            bool all = c.Selected == c.Total;
            airWingChip.EnableInClassList("selected", all);
            if (sig == airWingShown) return true;
            airWingShown = sig;
            airWingCount.text = c.Total.ToString();
            string state = c.Up > 0 ? $"{c.Up} up" : "";
            int down = c.Servicing + c.Ready;
            if (down > 0) state += (state.Length > 0 ? " · " : "") + $"{down} base";
            if (c.Back > 0) state += (state.Length > 0 ? " · " : "") + $"{c.Back} back";
            airWingState.text = state;
            airWingChip.EnableInClassList("se-alert-warn", c.Back > 0 && c.Up == 0);
            string key = KeyCapText("select_air");
            airWingChip.tooltip = $"Air wing · {c.Total} aircraft\n{c.Up} flying · {c.Back} returning · {c.Servicing} refuelling or rearming · {c.Ready} ready on the pad\n"
                + $"Click{(key != null ? $" or {key}" : "")}: select every aircraft · Shift adds · twice: camera to them";
            return true;
        }

        /// <summary>airctl: the tool chip's title while an air order waits for its click (Hud.DefenseBar.cs).</summary>
        static string AirMissionChipTitle(string mission) => mission switch
        {
            "strike" => "Strike · click a point",
            "attack" => "Attack · click an enemy",
            "escort" => "Escort · click one of your ground units",
            "" => "Air mission",
            _ => char.ToUpperInvariant(mission[0]) + mission.Substring(1),
        };

        /// <summary>The selection card's fuel row (hidden while no aircraft are selected).</summary>
        void AirFuelCardBar()
        {
            if (!session.ActionRts) return;
            CardBar(SelectionFuel, () =>
            {
                float f = SelectionFuel();
                return f < 0 ? "" : f <= 0 ? "Out of fuel" : $"Fuel {f:0}%";
            }, () => HealthColor(SelectionFuel()));
        }
    }
}
