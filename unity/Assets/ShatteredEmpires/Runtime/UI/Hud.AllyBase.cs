using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;

namespace SE.Runtime.UI
{
    /// <summary>
    /// fb/allybuild (2026-12-28; the user: "friendly members should be able to build in eachother's territory defenses").
    /// The ally's-base piece, kept apart so the lead can fit it into the base perimeter bar (lane upgrade1 owns that layout):
    /// a teammate's operational base, selected (its headquarters or the base clicked), opens a small wheel with the ally's
    /// city wall (build it, or mend its breaches: paid by you, the pieces are the ally's) and a turret on each of its empty
    /// defence slots (yours: you pay, you choose its path). An empty slot of a teammate's base clicked on the ground opens the
    /// usual one-slot wheel (<see cref="SlotTurretItem"/>). Server rules: server/sim/allyBuild.js.
    /// Hooks: Hud.Base ComputeSubjectKey / AutoOpen ("ally:"), Hud.BaseMenu PerimeterItems (an ally's site with no slot).
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>A teammate's base (not ours, not a rival's, someone's).</summary>
        bool IsAllyBase(in ObjectiveSite site) => site.IsBase && site.Owner >= 0 && site.Owner != session.CivId && !session.IsHostile(site.Owner);

        bool IsAllyBase(int siteId) => session.Objectives.TryGetValue(siteId, out var s) && IsAllyBase(s);

        /// <summary>Capture hooks (GameBootstrap.FeedbackShots group 'allybuild'): a teammate's base wheel; your own base wheel.</summary>
        public void FbOpenAllyBase(int siteId) => OpenAllyBaseWheel(siteId);
        public void FbOpenBase(int siteId) => OpenBaseWheel(siteId);

        /// <summary>The ally's-base wheel (wheel kind "perimeter", so it refreshes with the slots: Hud.BaseMenu PerimeterItems).</summary>
        void OpenAllyBaseWheel(int siteId)
        {
            if (!session.Objectives.TryGetValue(siteId, out var site) || !site.Operational || !IsAllyBase(site)) return;
            CloseWheel();
            wheelKind = "perimeter"; wheelSite = siteId; wheelBuildings = new[] { 0 }; wheelDefSlot = 0;
            wheelStructure = PerimeterStructure(siteId); wheelStructureSnap = session.Snapshots;
            float x = site.X, z = site.Z;
            if (session.Structures.Buildings.TryGetValue(site.Headquarters, out var hq) && hq.HasPosition) { x = hq.X; z = hq.Z; }
            wheel.Open("Ally's base · " + site.Name, "fortify", AllyBaseItems(siteId), WorldAnchor(x, z, .3f));
            wheel.SubjectDetail = () => "Help your ally's defences: you pay, and the turrets you build are yours";
        }

        /// <summary>The ally's wall (build or mend) and a turret on each of its empty defence slots.</summary>
        List<RadialItem> AllyBaseItems(int siteId)
        {
            var list = new List<RadialItem> { AllyWallItem(siteId) };
            if (session.Objectives.TryGetValue(siteId, out var s) && s.DefenceSlots != null)
                for (int i = 0; i + 4 < s.DefenceSlots.Length && list.Count < 7; i += 5) list.Add(SlotTurretItem(siteId, (int)s.DefenceSlots[i]));
            return list;
        }

        RadialItem AllyWallItem(int siteId)
        {
            bool Due(out ObjectiveSite s) => session.Objectives.TryGetValue(siteId, out s) && (s.Wall == 0 || s.WallBreaches > 0);
            return new RadialItem
            {
                Id = "allywall", Icon = "fortify", Title = "Your ally's city wall",
                Name = () => !Due(out var s) ? "Your ally's walls stand" : s.Wall == 0 ? "Build your ally's city wall"
                    : $"Mend your ally's walls ({s.WallBreaches} breach{(s.WallBreaches == 1 ? "" : "es")})",
                CostNow = () => session.Objectives.TryGetValue(siteId, out var s) ? WallWorkCost(s) : null,
                Seconds = ProtocolDecoder.Int(Defs?["CITY_DEFENSES"]?["time"], 25),
                Detail = () => "You pay; the wall is your ally's",
                Info = () => "A concrete wall round your ally's base with gates all round it: hostile troops cannot pass it and their direct fire cannot cross it. You pay for it; the wall belongs to the base (its gates open to your whole team, and it falls with the headquarters). Raising it a level stays your ally's project.",
                Enabled = () => Due(out _),
                Reason = () => Due(out _) ? null : "Nothing to build or mend",
                Click = _ => Send(new JObject { ["c"] = "baseDefenses", ["site"] = siteId }, "Building your ally's wall"),
            };
        }

        /// <summary>
        /// The price of the city wall work a base needs (server cityWalls.wallWork): the whole level-1 ring (WALLS.ring) when
        /// it has none, else ring × level × the breached share of its pieces. An estimate for the wheel; the server charges.
        /// </summary>
        JToken WallWorkCost(in ObjectiveSite site)
        {
            float ring = ProtocolDecoder.Float(Defs?["WALLS"]?["ring"]?["materials"], 120);
            if (site.Wall == 0) return new JObject { ["materials"] = Mathf.CeilToInt(ring) };
            if (site.WallBreaches <= 0) return null;
            int standing = 0;
            foreach (var b in session.Structures.Buildings.Values)
                if (b.City == site.Id && (b.Type == "city_wall" || b.Type == "city_gate")) standing++;
            float share = site.WallBreaches / (float)Mathf.Max(1, standing + site.WallBreaches);
            return new JObject { ["materials"] = Mathf.CeilToInt(ring * site.Wall * share) };
        }
    }
}
