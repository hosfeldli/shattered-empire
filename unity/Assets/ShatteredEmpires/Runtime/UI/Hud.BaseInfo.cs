using System;
using SE.Core.Protocol;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// The own base's info card (baseui 2026-12-28b; the user: "the base pop-up with information is useless and pops up
    /// very glitchy and covers too much of the screen"; QA finding 10: the wheel plus the panel covered a third of the
    /// screen). It replaces the old base selection panel (header, income row, garrison panel, condition bar and a full
    /// command grid that repeated the wheel) with a small fixed card docked bottom-right: tier and condition, the
    /// production queue, the upgrade being researched, the walls and turrets, threats near the base and its yield.
    ///
    /// Why it popped glitchily, and what changed:
    ///  - the panel was rebuilt (cleared, cross-faded and height-eased) whenever the base's contested or capture flag or
    ///    its free-pad count changed, which in a fight at the base was several times a minute: those values are now live
    ///    rows (Hud.Action.ActionCard leaves them out of the card's signature for an own base);
    ///  - its height changed with the command grid's rows, and the wheel, which keeps out of the panel's bounds, moved
    ///    every frame while the panel faded, slid and eased in: this card has a fixed width and fixed rows, and the wheel
    ///    keeps out of its docked rectangle, not of its animated bounds (Hud.Base.FillKeepOut);
    ///  - it took the pointer: the card and its rows ignore picking, so a click there reaches the world.
    /// Rows are filled once per snapshot (threats at most twice a second) and touched only when their text changes.
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>The card's docked size (panel px): the wheel keeps out of this rectangle at the bottom right.</summary>
        public const float BaseInfoWidth = 360f, BaseInfoHeight = 240f;
        /// <summary>Hostile units this close to the base centre (beyond its zone radius) count as a threat.</summary>
        const float ThreatReach = 3.5f;
        bool baseInfoShown;

        void BaseInfoCard(ObjectiveSite site, CardHead head)
        {
            int siteId = site.Id, hqId = site.Headquarters;
            baseInfoShown = true;
            card.style.width = BaseInfoWidth;
            CardBar(() => session.Structures.Buildings.TryGetValue(hqId, out var hq) ? hq.Project != null ? hq.WorksPct : hq.Hp : 0,
                () => session.Structures.Buildings.TryGetValue(hqId, out var hq) ? hq.Project == "tier" ? $"Upgrading the tier {hq.WorksPct}%" : hq.Project == "perimeter" ? $"Perimeter {hq.WorksPct}%" : $"Condition {hq.Hp}%" : "",
                () => session.Structures.Buildings.TryGetValue(hqId, out var hq) && hq.Project == null ? HealthColor(hq.Hp) : UiKit.Token("good"));
            var production = InfoRow("Production");
            var research = InfoRow("Research");
            var defences = InfoRow("Defences");
            var threats = InfoRow("Threats");
            var yieldRow = InfoRow("Yield");
            var processors = InfoRow("Processors");
            var generators = InfoRow("Generators");
            int snap = -1, shownTier = -1;
            float threatAt = -1f;
            cmdCardLive.Add(() =>
            {
                float now = Time.unscaledTime;
                if (snap == session.Snapshots && now < threatAt) return;
                bool fresh = snap != session.Snapshots;
                snap = session.Snapshots;
                if (!session.Objectives.TryGetValue(siteId, out var s)) return;
                if (now >= threatAt)
                {
                    threatAt = now + .5f;
                    int near = HostilesNear(s);
                    SetRow(threats, near > 0 ? $"{near} enemy unit{(near == 1 ? "" : "s")} near the base" : s.Contested ? "The base is contested" : "None in sight",
                        near > 0 || s.Contested ? "bad" : null);
                }
                if (!fresh) return;
                SetCardPips(head, s.Tier, 3);
                if (s.Tier != shownTier)
                {
                    shownTier = s.Tier;
                    SetCardSub(head, $"Tier {Tier(s.Tier)} headquarters" + (s.Tier < 3 ? " · upgrade on the wheel's top" : ""));
                }
                SetRow(production, ProductionText(siteId), null);
                SetRow(research, ResearchText(siteId, hqId), null);
                SetRow(defences, DefenceText(s, hqId), s.WallBreaches > 0 ? "warn" : null);
                var (m, e) = BaseIncome(siteId);
                SetRow(yieldRow, $"+{m:0.0}/s Materials · +{e:0.0}/s Energy", null);
                // each further processor or generator a player owns yields less (Hud.Taper.cs): the share now and the next one's
                SetRow(processors, TaperRowText("depot"), null);
                SetRow(generators, TaperRowText("power_plant"), null);
            });
            // nothing on the card takes the pointer: a click there reaches the world
            card.pickingMode = PickingMode.Ignore;
            card.Query<VisualElement>().ForEach(e => e.pickingMode = PickingMode.Ignore);
        }

        /// <summary>"3 owned · each at 86 % · the next adds 61 %" for a kind (all the player's, not only this base's).</summary>
        string TaperRowText(string type)
        {
            var def = Defs?["BUILDINGS"]?[type];
            int n = OwnOperational(type).count;
            if (def?["taper"] == null) return n + " owned";
            string next = $"the next adds {TaperAt(def, n) * 100f:0} %";
            return n == 0 ? "None yet · " + next : $"{n} owned · each at {TaperAverage(def, n) * 100f:0} % · {next}";
        }

        /// <summary>A fixed one-line row: a muted key and a value that ellipsises instead of wrapping (the card never grows).</summary>
        Label InfoRow(string key)
        {
            var row = UiKit.El("se-base-info-row", card);
            row.style.flexDirection = FlexDirection.Row; row.style.height = 20; row.style.alignItems = Align.Center; row.style.flexShrink = 0;
            var k = UiKit.Text(key, "se-cmd-card-meta", row);
            k.style.width = 76; k.style.flexShrink = 0; k.style.marginLeft = 0;
            var v = UiKit.Text("", "se-cmd-card-line", row);
            v.style.flexGrow = 1; v.style.flexShrink = 1; v.style.whiteSpace = WhiteSpace.NoWrap;
            v.style.overflow = Overflow.Hidden; v.style.textOverflow = TextOverflow.Ellipsis;
            return v;
        }

        static void SetRow(Label row, string text, string tone)
        {
            if (row.text != text) row.text = text;
            row.EnableInClassList("bad", tone == "bad");
            row.EnableInClassList("warn", tone == "warn");
        }

        /// <summary>"Training Rifle Squad 40% · 6 queued", "Waiting for resources · 2 queued" or "Idle: nothing queued".</summary>
        string ProductionText(int siteId)
        {
            int queued = 0, producers = 0; string head = null, state = null; float best = -1f;
            foreach (var b in session.Structures.Buildings.Values)
            {
                if (b.City != siteId || b.Owner != session.CivId || !b.Done || b.Queues == null) continue;
                producers++;
                foreach (var q in b.Queues)
                {
                    queued += q.Count;
                    if (q.Count <= 0) continue;
                    bool producing = q.State == null || q.State == "producing";
                    float rank = (producing ? 1000f : 0f) + q.Progress;
                    if (rank > best) { best = rank; head = q.Unit; state = producing ? null : q.State; }
                }
            }
            if (queued == 0) return producers > 0 ? "Idle: nothing queued" : "Nothing in production";
            string what = state switch
            {
                null => $"Training {NameOf("UNITS", head ?? "")} {Mathf.Clamp(best - 1000f, 0f, 100f):0}%",
                "resources" => "Waiting for resources",
                "capacity" => "Waiting: army limit reached",
                "paused" => "Paused",
                _ => "Waiting",
            };
            return queued > 1 ? $"{what} · {queued} queued" : what;
        }

        /// <summary>The upgrade under way at this base: the tier or perimeter works, or a building's research.</summary>
        string ResearchText(int siteId, int hqId)
        {
            if (session.Structures.Buildings.TryGetValue(hqId, out var hq) && hq.Project == "tier")
            {
                int tier = session.Objectives.TryGetValue(siteId, out var site) ? site.Tier : 1;
                return $"Tier {Tier(Mathf.Min(3, tier + 1))} · {hq.WorksPct}%";
            }
            foreach (var b in session.Structures.Buildings.Values)
            {
                if (b.City != siteId || b.Owner != session.CivId || string.IsNullOrEmpty(b.ResearchKind)) continue;
                string name = b.ResearchKind switch
                {
                    "unit" => NameOf("UNITS", b.ResearchKey ?? "") + " upgrade",
                    "engineer" => "Engineer upgrade",
                    "gun" => "Centre turret",
                    "path" => "Perimeter turret",
                    _ => "Upgrade",
                };
                return $"{name} · {b.ResearchPct}%";
            }
            return "Nothing being researched";
        }

        /// <summary>"Wall II · 2 breaches · 4 turrets · 1/4 garrisoned".</summary>
        string DefenceText(in ObjectiveSite s, int hqId)
        {
            int turrets = 0;
            foreach (var b in session.Structures.Buildings.Values) if (b.City == s.Id && b.Owner == session.CivId && b.Done && (b.PerimeterSlot > 0 || b.Type == "city_turret")) turrets++;
            string wall = s.Wall > 0 ? $"Wall {Tier(s.Wall)}" + (s.WallBreaches > 0 ? $" · {s.WallBreaches} breach{(s.WallBreaches == 1 ? "" : "es")}" : "") : "No wall";
            string text = $"{wall} · {turrets} turret{(turrets == 1 ? "" : "s")}";
            if (session.Structures.Buildings.TryGetValue(hqId, out var hq))
            {
                int cap = GarrisonCapacity(hq.Type);
                if (cap > 0) text += $" · {hq.Garrison?.Length ?? 0}/{cap} garrisoned";
            }
            return text;
        }

        /// <summary>Hostile units within the base zone plus <see cref="ThreatReach"/>; at most twice a second.</summary>
        int HostilesNear(in ObjectiveSite s)
        {
            var grid = session.World.Grid;
            float reach = s.Radius + ThreatReach, r2 = reach * reach;
            int n = 0;
            var st = session.Units;
            for (int i = 0; i < st.SlotCount; i++)
            {
                ref var u = ref st.Records[i];
                if (!u.InUse || !u.Motion.Present || !session.IsHostile(u.Owner)) continue;
                float dx = grid.DxWrap(u.Motion.X, s.X), dz = u.Motion.Z - s.Z;
                if (dx * dx + dz * dz <= r2) n++;
            }
            return n;
        }
    }
}
