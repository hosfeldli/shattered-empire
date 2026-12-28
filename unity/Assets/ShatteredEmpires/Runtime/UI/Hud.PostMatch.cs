using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// The post-match summary (UI pass 2026-12-12; SC2 / CoH3 / AoE4 score screens): 3.5 s after the game-over message a
    /// full-screen card shows the result (Victory / Defeat / Draw / Match complete), how it was decided and the match length;
    /// one row per player grouped by team in relation colours with the server's game-over <c>stats</c> (bases held, kills,
    /// losses, score; actionGame.js civSummary), and a timeline of your army size sampled by the client every 10 s.
    /// Buttons: Keep watching (closes; the result card stays in the event log) and Main menu (leaves the match).
    /// Cost: the army count walks the unit slots once every 10 s; the card is built once, on game over.
    /// </summary>
    public sealed partial class Hud
    {
        const float ArmySampleSeconds = 10f;
        const int ArmySampleCap = 360;   // one hour at 10 s; then every other sample is dropped and the step doubles
        readonly List<float> armySamples = new List<float>(ArmySampleCap);
        float armySampleStep = ArmySampleSeconds, armySampleAt, armyPeak;
        object armyMatch;
        JArray overStats;
        JObject overWinner;
        VisualElement postMatch;

        /// <summary>From Build: listens for the game-over message (it carries the per-player stats).</summary>
        void BuildPostMatch() => session.Other += m =>
        {
            if (m?.T != "over" || m.Raw == null) return;
            overWinner = m.Raw["winner"] as JObject;
            overStats = m.Raw["stats"] as JArray;
            overReport = m.Raw["report"] as JObject;   // fb/matchreport: the end-of-match report (Hud.Report.cs)
            // a Blight game ends on its own card (Horde/HordeHud.cs: run statistics and best runs); the summary opens
            // once that card is closed, so the two never stack
            if (overWinner?["horde"] is JObject)
            {
                postMatchPending = true;
                root.schedule.Execute(() =>
                {
                    if (!postMatchPending || root.Q(SE.Runtime.Horde.HordeHud.EndCardName) != null) return;
                    postMatchPending = false;
                    ShowPostMatch();
                }).StartingIn(3500).Every(500).Until(() => !postMatchPending);
                return;
            }
            // fb/cinecam: a spectator's match plays its recap first (Settings › Camera), then the summary
            if (session.Spectator && App.GameSettings.RecapAutoplay && RecapPlay != null && overReport?["recap"] is JObject autoRecap)
            {
                root.schedule.Execute(() => { if (!MenuVisible && session.Ready) RecapPlay(autoRecap, overReport, ShowPostMatch); else ShowPostMatch(); }).StartingIn(3500);
                return;
            }
            root.schedule.Execute(ShowPostMatch).StartingIn(3500);
        };
        bool postMatchPending;

        /// <summary>Per frame from Update: the army timeline (one slot walk every 10 s while a match runs).</summary>
        void TallyArmy(float time)
        {
            if (!session.ActionRts || session.Spectator || session.MatchOver || time < armySampleAt) return;
            armySampleAt = time + armySampleStep;
            if (!ReferenceEquals(armyMatch, session.Welcome)) { armyMatch = session.Welcome; armySamples.Clear(); armyPeak = 0; armySampleStep = ArmySampleSeconds; }
            var st = session.Units;
            int n = 0;
            for (int s = 0; s < st.SlotCount; s++) if (st.Records[s].InUse && st.Records[s].Owner == session.CivId) n++;
            if (armySamples.Count >= ArmySampleCap)
            {
                for (int i = 0; i < armySamples.Count / 2; i++) armySamples[i] = armySamples[i * 2];
                armySamples.RemoveRange(armySamples.Count / 2, armySamples.Count - armySamples.Count / 2);
                armySampleStep *= 2f;
            }
            armySamples.Add(n);
            if (n > armyPeak) armyPeak = n;
        }

        void ShowPostMatch()
        {
            if (MenuVisible || !session.Ready) return;
            UiKit.HideAndRemove(postMatch);
            UiKit.HideAndRemove(resultCard);   // fb/matchreport: the game-over result card would show through the summary
            int winnerId = ProtocolDecoder.Int(overWinner?["civ"], -1), winnerTeam = ProtocolDecoder.Int(overWinner?["team"], int.MinValue);
            bool won = winnerId >= 0 && !session.Spectator && (winnerId == session.CivId || !session.IsHostile(winnerId));
            string result = winnerId < 0 ? "Draw" : session.Spectator ? "Match complete" : won ? "Victory" : "Defeat";
            string how = ProtocolDecoder.Str(overWinner?["how"], "");
            // a Blight run has no winning civ: its own result ("Overrun", not "Draw") and a mode · tier line
            bool blightLost = false;
            if (overWinner?["horde"] is JObject run)
            {
                var w = run["won"];
                won = w?.Type == JTokenType.Boolean ? (bool)w : ProtocolDecoder.Int(w) == 1;
                blightLost = !won;
                result = won ? "Victory" : "Overrun";
                string mode = ProtocolDecoder.Str(run["mode"], "survival"), tier = ProtocolDecoder.Str(run["diff"], "veteran");
                static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);
                string blight = ModeNames.Mode + " " + Cap(mode) + ", " + Cap(tier) + $" · wave {ProtocolDecoder.Int(run["wave"])} · score {ProtocolDecoder.Int(run["score"]):N0}";
                string runHow = ProtocolDecoder.Str(run["how"], "");
                how = (runHow.Length > 0 ? runHow + " · " : "") + blight;
            }

            postMatch = UiKit.Fx(El("se-dimmer se-post", root), "se-fx--fade");
            postMatch.pickingMode = PickingMode.Position;
            var frame = El("se-post-frame glass", postMatch);
            frame.EnableInClassList("se-post-frame--won", won);
            frame.EnableInClassList("se-post-frame--lost", blightLost || !won && winnerId >= 0 && !session.Spectator);
            L(result.ToUpperInvariant(), "se-post-result", frame);
            int secs = Mathf.Max(0, Mathf.FloorToInt(session.Units.NewestTime));
            string length = secs >= 3600 ? $"{secs / 3600}:{secs / 60 % 60:00}:{secs % 60:00}" : $"{secs / 60}:{secs % 60:00}";
            string winnerName = ProtocolDecoder.Str(overWinner?["name"], "");
            L((winnerId >= 0 ? winnerName + " · " : "") + (how.Length > 0 ? how + " · " : "") + "Match length " + length, "se-post-how", frame);

            // fb/matchreport: with a report the card is wider and its body scrolls (the buttons stay in view)
            bool report = overReport != null && overReport["army"] is JArray && !SE.Runtime.PerfFlags.OffMatchReport;
            frame.EnableInClassList("se-post-frame--report", report);
            VisualElement body = report ? UiKit.BoundedScroll(frame) : frame;
            // players, grouped by team, the winning team first
            var table = El("se-post-table", body);
            var head = El("se-post-row se-post-row--head", table);
            foreach (var (text, cls) in PostColumns) L(text, "se-post-cell " + cls, head);
            var rows = new List<JObject>();
            if (overStats != null) foreach (var t in overStats) if (t is JObject o) rows.Add(o);
            if (rows.Count == 0 && session.Welcome != null)
                foreach (var civ in session.Welcome.Civs) rows.Add(new JObject { ["id"] = civ.Id, ["name"] = civ.Name, ["team"] = civ.Team });
            rows.Sort((a, b) =>
            {
                int ta = ProtocolDecoder.Int(a["team"], 0), tb = ProtocolDecoder.Int(b["team"], 0);
                bool wa = ta == winnerTeam || ProtocolDecoder.Int(a["id"], -2) == winnerId, wb = tb == winnerTeam || ProtocolDecoder.Int(b["id"], -2) == winnerId;
                if (wa != wb) return wa ? -1 : 1;
                if (ta != tb) return ta.CompareTo(tb);
                return ProtocolDecoder.Int(b["score"], 0).CompareTo(ProtocolDecoder.Int(a["score"], 0));
            });
            int lastTeam = int.MinValue;
            foreach (var r in rows)
            {
                int id = ProtocolDecoder.Int(r["id"], -1), team = ProtocolDecoder.Int(r["team"], 0);
                if (team != lastTeam && rows.Count > 2) { L(TeamTitle(team, winnerTeam, winnerId, r), "se-post-team", table); lastTeam = team; }
                var row = El("se-post-row", table);
                row.EnableInClassList("se-post-row--you", id == session.CivId);
                var nameCell = El("se-post-cell se-post-name", row);
                var dot = El("se-post-dot", nameCell);
                dot.style.backgroundColor = id == session.CivId ? UiKit.Token("friendly") : UiKit.RelationColor(session, id);
                bool alive = r["alive"] == null || ProtocolDecoder.Bool(r["alive"]);
                L(ProtocolDecoder.Str(r["name"], "Player") + (id == session.CivId ? " (you)" : "") + (alive ? "" : " · fallen"), "se-post-name-text", nameCell);
                L(Stat(r, "cities"), "se-post-cell se-post-num", row);
                L(Stat(r, "kills"), "se-post-cell se-post-num", row);
                L(Stat(r, "casualties"), "se-post-cell se-post-num", row);
                L(Stat(r, "score"), "se-post-cell se-post-num se-post-score", row);
            }
            if (overStats == null) L("Per-player numbers were not sent for this result.", "se-post-note", body);

            // the server's report (every side's army, key battles, captures, the AIs' moves; Hud.Report.cs), else your
            // army over the match from the client's own samples
            if (report) BuildReport(body, overReport);
            else if (!session.Spectator && armySamples.Count >= 2)
            {
                var chartHead = El("se-post-chart-head", frame);
                L("YOUR ARMY", "se-post-chart-title", chartHead);
                L($"peak {armyPeak:0} units", "se-post-chart-meta", chartHead);
                var chart = new ArmyChart(armySamples.ToArray(), Mathf.Max(1f, armyPeak), UiKit.Token("accent"));
                chart.AddToClassList("se-post-chart");
                frame.Add(chart);
            }

            var buttons = El("se-post-buttons", frame);
            // fb/cinecam: the director's cut of the match, filmed over the battlefield as it was left (GameBootstrap.Recap.cs)
            if (RecapPlay != null && overReport?["recap"] is JObject recap)
                UiKit.Button("Watch the match recap", () => { UiKit.HideAndRemove(postMatch); RecapPlay(recap, overReport, ShowPostMatch); }, buttons, "camera", "se-post-button");
            UiKit.Button("Keep watching", () => UiKit.HideAndRemove(postMatch), buttons, null, "se-post-button");
            UiKit.Button("Main menu", () => { UiKit.HideAndRemove(postMatch); game.StartMatch("", ""); }, buttons, "back", "se-post-button primary");
            UiKit.Show(postMatch);
        }

        static readonly (string text, string cls)[] PostColumns =
        {
            ("Player", "se-post-name"), ("Bases", "se-post-num"), ("Kills", "se-post-num"), ("Losses", "se-post-num"), ("Score", "se-post-num se-post-score"),
        };

        static string Stat(JObject r, string key) => r[key] == null || r[key].Type == JTokenType.Null ? "—" : ProtocolDecoder.Int(r[key], 0).ToString();

        string TeamTitle(int team, int winnerTeam, int winnerId, JObject first)
        {
            bool winners = team == winnerTeam || ProtocolDecoder.Int(first["id"], -2) == winnerId;
            return (winners ? "WINNERS · " : "") + "TEAM " + (team + 1);
        }

        /// <summary>A filled line of the army size over time (Painter2D; drawn once).</summary>
        sealed class ArmyChart : VisualElement
        {
            readonly float[] values; readonly float max; readonly Color color;
            public ArmyChart(float[] v, float m, Color c)
            {
                values = v; max = m; color = c;
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Paint;
            }

            void Paint(MeshGenerationContext ctx)
            {
                var r = contentRect;
                // 0.8.1 crash guard: a sane rectangle and scale, and a bounded number of points per path
                if (values.Length < 2 || values.Length > 4096 || r.width < 4 || r.height < 4 || !PainterGuard.Usable(r) || !(max > 0f) || !PainterGuard.Finite(max)) return;
                var p = ctx.painter2D;
                float dx = r.width / (values.Length - 1);
                Vector2 At(int i) => new Vector2(r.xMin + i * dx, r.yMax - (PainterGuard.Finite(values[i]) ? Mathf.Clamp(values[i] / max, 0f, 1.5f) : 0f) * (r.height - 2f));
                p.fillColor = new Color(color.r, color.g, color.b, .16f);
                p.BeginPath();
                p.MoveTo(new Vector2(r.xMin, r.yMax));
                for (int i = 0; i < values.Length; i++) p.LineTo(At(i));
                p.LineTo(new Vector2(r.xMax, r.yMax));
                p.ClosePath();
                p.Fill();
                p.strokeColor = color; p.lineWidth = 2f; p.lineJoin = LineJoin.Round;
                p.BeginPath();
                p.MoveTo(At(0));
                for (int i = 1; i < values.Length; i++) p.LineTo(At(i));
                p.Stroke();
            }
        }
    }
}
