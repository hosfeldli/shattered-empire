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
            });
        }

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
