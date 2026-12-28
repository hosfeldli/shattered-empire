using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// The end-of-match report (fb/matchreport, 2026-12-22; Round 4 of the fun and visuals plan), under the player table of
    /// the post-match card (Hud.PostMatch.cs). Built once from the game-over message's <c>report</c> (server matchReport.js
    /// reportWire): every side's army value over the match (downsampled on the server: at most ~120 points a side), the key
    /// battles as numbered markers, captures as diamonds in the capturer's colour and, below the chart, the key battles and
    /// the AIs' biggest moves. In a Blight match the Mire's strength is the shaded band behind the lines, the waves are the
    /// ticks along the top and the right-hand column is the Mire's big moves.
    /// Cost: one Painter2D chart and a few dozen labels, built when the card opens.
    /// </summary>
    public sealed partial class Hud
    {
        JObject overReport;
        const int ReportBattles = 5, ReportMoves = 6;

        static string Clock(float s)
        {
            int t = Mathf.Max(0, Mathf.RoundToInt(s));
            return t >= 3600 ? $"{t / 3600}:{t / 60 % 60:00}:{t % 60:00}" : $"{t / 60}:{t % 60:00}";
        }

        Color ReportColor(int id) => id == session.CivId && !session.Spectator ? UiKit.Token("friendly") : UiKit.RelationColor(session, id);

        static readonly Dictionary<string, string> MireMoveNames = new Dictionary<string, string>
        {
            ["flank"] = "Flank surge", ["breach"] = "Breach pile", ["lunge"] = "Tendril lunge", ["volley"] = "Tar volley",
        };

        /// <summary>From ShowPostMatch when the game-over message carries a report.</summary>
        void BuildReport(VisualElement parent, JObject rep)
        {
            float step = Mathf.Max(1f, ProtocolDecoder.Float(rep["step"], 10f)), end = Mathf.Max(1f, ProtocolDecoder.Float(rep["end"], session.Units.NewestTime));
            bool blight = rep["mire"] is JArray;
            var chart = new ReportChart { Step = step, End = end };
            float peak = 0f;
            if (rep["army"] is JArray army)
                foreach (var t in army)
                {
                    if (!(t is JObject a) || !(a["v"] is JArray v) || v.Count == 0) continue;
                    int id = ProtocolDecoder.Int(a["c"], -1);
                    var values = new float[Mathf.Min(v.Count, 4000)];
                    for (int i = 0; i < values.Length; i++) { values[i] = ProtocolDecoder.Float(v[i]); peak = Mathf.Max(peak, values[i]); }
                    chart.Series.Add((id, values, ReportColor(id), id == session.CivId && !session.Spectator));
                }
            // you on top
            chart.Series.Sort((x, y) => x.you.CompareTo(y.you));
            chart.Max = Mathf.Max(100f, peak * 1.1f);
            if (blight && rep["mire"] is JArray mire && mire.Count > 1)
            {
                chart.Mire = new float[Mathf.Min(mire.Count, 4000)];
                for (int i = 0; i < chart.Mire.Length; i++) chart.Mire[i] = ProtocolDecoder.Float(mire[i]);
            }
            if (rep["waves"] is JArray waves) foreach (var w in waves) if (w is JObject o) chart.Waves.Add((ProtocolDecoder.Float(o["t"]), ProtocolDecoder.Int(o["w"])));
            if (rep["mm"] is JArray mm) foreach (var w in mm) if (w is JObject o) chart.MireMoves.Add(ProtocolDecoder.Float(o["t"]));
            if (rep["caps"] is JArray caps)
                foreach (var c in caps)
                    if (c is JObject o) chart.Captures.Add((ProtocolDecoder.Float(o["t"]), ReportColor(ProtocolDecoder.Int(o["o"], -1)), ProtocolDecoder.Int(o["b"]) == 1));

            // the key battles: the biggest, numbered in the order they were fought
            var battles = new List<JObject>();
            if (rep["battles"] is JArray bs) foreach (var b in bs) if (b is JObject o) battles.Add(o);
            battles.Sort((a, b) => ProtocolDecoder.Int(b["s"]).CompareTo(ProtocolDecoder.Int(a["s"])));
            if (battles.Count > ReportBattles) battles.RemoveRange(ReportBattles, battles.Count - ReportBattles);
            battles.Sort((a, b) => ProtocolDecoder.Float(a["t"]).CompareTo(ProtocolDecoder.Float(b["t"])));
            int biggest = 1;
            foreach (var b in battles) biggest = Mathf.Max(biggest, ProtocolDecoder.Int(b["s"]));
            for (int i = 0; i < battles.Count; i++)
                chart.Battles.Add(((ProtocolDecoder.Float(battles[i]["t"]) + ProtocolDecoder.Float(battles[i]["e"])) * .5f, ProtocolDecoder.Int(battles[i]["s"]) / (float)biggest));

            // head: title, legend, peak
            var head = El("se-report-head", parent);
            L(blight ? "ARMIES AND " + ModeNames.EnemyUpper : "ARMY VALUE", "se-post-chart-title se-report-title", head);
            var legend = El("se-report-legend", head);
            foreach (var s in chart.Series)
            {
                var chip = El("se-report-chip", legend);
                El("se-report-swatch", chip).style.backgroundColor = s.color;
                string name = CivName(s.id);
                L(s.you ? "You" : name.Length > 16 ? name.Substring(0, 15) + "…" : name, "se-report-chip-text", chip);
            }
            if (chart.Mire != null) { var chip = El("se-report-chip", legend); El("se-report-swatch se-report-swatch--mire", chip); L(ModeNames.Enemy, "se-report-chip-text", chip); }
            L($"peak {Value(peak)}", "se-post-chart-meta", head);

            // the chart, with its number badges and axis labels laid over it
            chart.AddToClassList("se-report-chart");
            parent.Add(chart);
            for (int i = 0; i < chart.Battles.Count; i++)
            {
                var badge = L((i + 1).ToString(), "se-report-badge", chart);
                badge.style.left = Length.Percent(Mathf.Clamp(chart.Battles[i].t / end, .015f, .985f) * 100f);
            }
            for (int k = 0; k < chart.Waves.Count; k++)
            {
                var (t, w) = chart.Waves[k];
                if (w % 5 != 0 && !(chart.Waves.Count <= 8)) continue;
                var label = L("W" + w, "se-report-wave", chart);
                label.style.left = Length.Percent(Mathf.Clamp01(t / end) * 100f);
            }
            L(Value(chart.Max), "se-report-ymax", chart);
            var axis = El("se-report-axis", parent);
            for (int k = 0; k <= 4; k++) L(Clock(end * k / 4f), "se-report-tick", axis);

            // the two columns
            var cols = El("se-report-cols", parent);
            var left = El("se-report-col", cols);
            L("KEY BATTLES", "se-report-col-title", left);
            if (battles.Count == 0) L("No large battles were fought.", "se-report-empty", left);
            for (int i = 0; i < battles.Count; i++)
            {
                var b = battles[i];
                var row = El("se-report-row", left);
                L((i + 1).ToString(), "se-report-num", row);
                var body = El("se-report-row-body", row);
                string place = ProtocolDecoder.Str(b["n"], "");   // the nearest site (actionGame.recordEngagement)
                L(place.Length == 0 ? "Field battle" : "Battle near " + place, "se-report-row-title", body);
                int total = 0, mine = 0;
                if (b["l"] is JObject l) foreach (var p in l.Properties()) { int n = ProtocolDecoder.Int(p.Value); total += n; if (p.Name == session.CivId.ToString()) mine = n; }
                string sides = "";
                if (b["o"] is JArray o)
                {
                    var names = new List<string>();
                    foreach (var x in o) { int id = ProtocolDecoder.Int(x, -1); if (id >= 0 && names.Count < 3) names.Add(id == session.CivId && !session.Spectator ? "you" : CivName(id)); }
                    sides = string.Join(" v ", names);
                }
                string lost = total == 0 ? "no losses" : $"{total} lost" + (mine > 0 && !session.Spectator ? $" ({mine} yours)" : "");
                L($"{Clock(ProtocolDecoder.Float(b["t"]))} · {sides} · {lost}", "se-report-row-meta", body);
            }
            int baseCaps = 0, taken = 0;
            foreach (var c in chart.Captures) if (c.isBase) baseCaps++;
            if (rep["caps"] is JArray cs2) foreach (var c in cs2) if (c is JObject o && ProtocolDecoder.Int(o["o"], -1) == session.CivId && !session.Spectator) taken++;
            if (chart.Captures.Count > 0)
                L($"{baseCaps} base{(baseCaps == 1 ? "" : "s")} changed hands" + (taken > 0 ? $" · you took {taken} site{(taken == 1 ? "" : "s")}" : ""), "se-report-foot", left);

            var right = El("se-report-col", cols);
            if (blight)
            {
                L(ModeNames.EnemyUpper, "se-report-col-title", right);
                int last = chart.Waves.Count > 0 ? chart.Waves[chart.Waves.Count - 1].w : 0;
                float mirePeak = 0; if (chart.Mire != null) foreach (var x in chart.Mire) mirePeak = Mathf.Max(mirePeak, x);
                var row0 = El("se-report-row", right);
                var body0 = El("se-report-row-body", row0);
                L(last > 0 ? $"{last} wave{(last == 1 ? "" : "s")}" : "No waves", "se-report-row-title", body0);
                L(mirePeak > 0 ? $"at its height {mirePeak:N0} creatures" : "", "se-report-row-meta", body0);
                var counts = new Dictionary<string, (int n, float first)>();
                if (rep["mm"] is JArray mm2)
                    foreach (var w in mm2)
                        if (w is JObject o)
                        {
                            string k = ProtocolDecoder.Str(o["k"], "");
                            counts[k] = counts.TryGetValue(k, out var c) ? (c.n + 1, c.first) : (1, ProtocolDecoder.Float(o["t"]));
                        }
                if (counts.Count == 0) L(ModeNames.Enemy + " came straight on: no big moves.", "se-report-empty", right);
                foreach (var kv in counts)
                {
                    var row = El("se-report-row", right);
                    El("se-report-pip se-report-pip--mire", row);
                    var body = El("se-report-row-body", row);
                    L((MireMoveNames.TryGetValue(kv.Key, out var nm) ? nm : kv.Key) + (kv.Value.n > 1 ? $" ×{kv.Value.n}" : ""), "se-report-row-title", body);
                    L("first at " + Clock(kv.Value.first), "se-report-row-meta", body);
                }
            }
            else
            {
                L("AI'S BIGGEST MOVES", "se-report-col-title", right);
                var moves = rep["moves"] as JArray;
                if (moves == null || moves.Count == 0) L("No AI commanders in this match.", "se-report-empty", right);
                else
                {
                    // the weightiest, in time order (the server sends the top ten)
                    var list = new List<JObject>();
                    foreach (var m in moves) if (m is JObject o) list.Add(o);
                    list.Sort((a, b) => ProtocolDecoder.Int(b["w"]).CompareTo(ProtocolDecoder.Int(a["w"])));
                    if (list.Count > ReportMoves) list.RemoveRange(ReportMoves, list.Count - ReportMoves);
                    list.Sort((a, b) => ProtocolDecoder.Float(a["t"]).CompareTo(ProtocolDecoder.Float(b["t"])));
                    foreach (var m in list)
                    {
                        int id = ProtocolDecoder.Int(m["c"], -1);
                        var row = El("se-report-row", right);
                        El("se-report-pip", row).style.backgroundColor = ReportColor(id);
                        var body = El("se-report-row-body", row);
                        L(ProtocolDecoder.Str(m["x"], ""), "se-report-row-title", body);
                        L($"{Clock(ProtocolDecoder.Float(m["t"]))} · {CivName(id)}", "se-report-row-meta", body);
                    }
                }
            }
        }

        /// <summary>Captures (GameBootstrap.FeedbackShots.cs, group 'report'): scrolls the post-match card to its end; false when it does not scroll.</summary>
        public bool DevScrollPostMatch()
        {
            var scroll = postMatch?.Q<ScrollView>(className: "bounded-scroll");
            if (scroll == null || scroll.contentContainer.layout.height <= scroll.contentViewport.layout.height + 2f) return false;
            scroll.scrollOffset = new Vector2(0f, scroll.contentContainer.layout.height);
            return true;
        }

        static string Value(float v) => v >= 10000f ? $"{v / 1000f:0}k" : v >= 1000f ? $"{v / 1000f:0.0}k" : $"{v:0}";

        /// <summary>The report's chart (Painter2D; drawn once): army lines, the Mire's band, waves, battles and captures.</summary>
        sealed class ReportChart : VisualElement
        {
            public readonly List<(int id, float[] values, Color color, bool you)> Series = new List<(int, float[], Color, bool)>();
            public readonly List<(float t, float size)> Battles = new List<(float, float)>();
            public readonly List<(float t, Color color, bool isBase)> Captures = new List<(float, Color, bool)>();
            public readonly List<(float t, int w)> Waves = new List<(float, int)>();
            public readonly List<float> MireMoves = new List<float>();
            public float[] Mire;
            public float Step = 10f, End = 1f, Max = 1f;
            /// <summary>fb/cinecam: the recap's chapter cards draw the curves only up to this match time (negative: all), with a cursor there.</summary>
            public float Until = -1f;
            const float Top = 22f, Bottom = 14f;

            public ReportChart()
            {
                pickingMode = PickingMode.Ignore;
                generateVisualContent += Paint;
            }

            // sample i of n at i x step; the last sample is the end of the match
            float TimeOf(int i, int n) => i == n - 1 ? End : Mathf.Min(End, i * Step);

            void Paint(MeshGenerationContext ctx)
            {
                var r = contentRect;
                if (r.width < 20 || r.height < 40 || !PainterGuard.Usable(r) || !(Max > 0f) || !PainterGuard.Finite(Max) || !(End > 0f)) return;
                var p = ctx.painter2D;
                float y0 = r.yMin + Top, y1 = r.yMax - Bottom, h = y1 - y0;
                float X(float t) => r.xMin + Mathf.Clamp01(t / End) * r.width;
                float Y(float v) => y1 - (PainterGuard.Finite(v) ? Mathf.Clamp(v / Max, 0f, 1.05f) : 0f) * h;

                // grid
                p.lineWidth = 1f; p.strokeColor = new Color(1f, 1f, 1f, .06f);
                for (int k = 0; k <= 3; k++) { float y = y1 - h * k / 3f; p.BeginPath(); p.MoveTo(new Vector2(r.xMin, y)); p.LineTo(new Vector2(r.xMax, y)); p.Stroke(); }
                for (int k = 1; k < 4; k++) { float x = r.xMin + r.width * k / 4f; p.BeginPath(); p.MoveTo(new Vector2(x, y0)); p.LineTo(new Vector2(x, y1)); p.Stroke(); }

                // the Mire: a band scaled to its own peak
                if (Mire != null && Mire.Length > 1 && Mire.Length <= 4096)
                {
                    float mp = 1f; foreach (var v in Mire) if (PainterGuard.Finite(v)) mp = Mathf.Max(mp, v);
                    var rot = new Color(.47f, .62f, .30f, 1f);
                    p.fillColor = new Color(rot.r, rot.g, rot.b, .16f);
                    p.BeginPath(); p.MoveTo(new Vector2(r.xMin, y1));
                    for (int i = 0; i < Mire.Length; i++) p.LineTo(new Vector2(X(TimeOf(i, Mire.Length)), y1 - Mathf.Clamp01(Mire[i] / mp) * h * .92f));
                    p.LineTo(new Vector2(X(End), y1)); p.ClosePath(); p.Fill();
                    p.strokeColor = new Color(rot.r, rot.g, rot.b, .5f); p.lineWidth = 1.2f;
                    p.BeginPath();
                    for (int i = 0; i < Mire.Length; i++) { var q = new Vector2(X(TimeOf(i, Mire.Length)), y1 - Mathf.Clamp01(Mire[i] / mp) * h * .92f); if (i == 0) p.MoveTo(q); else p.LineTo(q); }
                    p.Stroke();
                }
                // waves: a tick along the top lane at each wave start
                p.lineWidth = 1f;
                foreach (var (t, w) in Waves)
                {
                    float x = X(t);
                    p.strokeColor = new Color(.62f, .78f, .42f, w % 5 == 0 ? .55f : .25f);
                    p.BeginPath(); p.MoveTo(new Vector2(x, r.yMin + 4f)); p.LineTo(new Vector2(x, y0 - 2f)); p.Stroke();
                }
                // battles: a faint rule down the plot
                foreach (var (t, size) in Battles)
                {
                    float x = X(t);
                    p.strokeColor = new Color(.89f, .71f, .38f, .22f); p.lineWidth = 1f + size;
                    p.BeginPath(); p.MoveTo(new Vector2(x, y0)); p.LineTo(new Vector2(x, y1)); p.Stroke();
                }
                // army lines (you last, on top, with a soft fill)
                foreach (var s in Series)
                {
                    var v = s.values;
                    if (v.Length < 1 || v.Length > 4096) continue;
                    int n = v.Length;
                    Vector2 At(int i) => n == 1 ? new Vector2(i == 0 ? r.xMin : r.xMax, Y(v[0])) : new Vector2(X(TimeOf(i, n)), Y(v[i]));
                    int count = n == 1 ? 2 : n;
                    if (Until >= 0f && n > 1) while (count > 1 && TimeOf(count - 1, n) > Until + Step * .5f) count--;
                    if (count < 2) continue;
                    if (s.you)
                    {
                        p.fillColor = new Color(s.color.r, s.color.g, s.color.b, .12f);
                        p.BeginPath(); p.MoveTo(new Vector2(r.xMin, y1));
                        for (int i = 0; i < count; i++) p.LineTo(At(i));
                        p.LineTo(new Vector2(At(count - 1).x, y1)); p.ClosePath(); p.Fill();
                    }
                    p.strokeColor = new Color(s.color.r, s.color.g, s.color.b, s.you ? 1f : .82f);
                    p.lineWidth = s.you ? 2.6f : 1.7f; p.lineJoin = LineJoin.Round;
                    p.BeginPath(); p.MoveTo(At(0));
                    for (int i = 1; i < count; i++) p.LineTo(At(i));
                    p.Stroke();
                }
                // fb/cinecam: the recap's cursor at the chapter's end
                if (Until >= 0f && Until < End)
                {
                    float cx = X(Until);
                    p.strokeColor = new Color(.89f, .71f, .38f, .7f); p.lineWidth = 1.4f;
                    p.BeginPath(); p.MoveTo(new Vector2(cx, y0)); p.LineTo(new Vector2(cx, y1)); p.Stroke();
                }
                // the Mire's big moves: small marks on the top lane
                p.fillColor = new Color(.70f, .84f, .46f, .85f);
                foreach (float t in MireMoves) { float x = X(t); p.BeginPath(); p.Arc(new Vector2(x, y0 - 5f), 2f, 0f, 360f); p.Fill(); }
                // captures: diamonds along the bottom lane in the capturer's colour (bases large)
                foreach (var (t, color, isBase) in Captures)
                {
                    float x = X(t), y = r.yMax - Bottom * .5f, d = isBase ? 4.6f : 2.8f;
                    p.fillColor = new Color(color.r, color.g, color.b, isBase ? 1f : .7f);
                    p.BeginPath(); p.MoveTo(new Vector2(x, y - d)); p.LineTo(new Vector2(x + d, y)); p.LineTo(new Vector2(x, y + d)); p.LineTo(new Vector2(x - d, y)); p.ClosePath(); p.Fill();
                }
                // battle badges' rings sit under the number labels
                foreach (var (t, size) in Battles)
                {
                    float x = Mathf.Clamp(X(t), r.xMin + r.width * .015f, r.xMin + r.width * .985f);
                    p.fillColor = new Color(.08f, .10f, .11f, .95f);
                    p.BeginPath(); p.Arc(new Vector2(x, r.yMin + 10f), 8.5f, 0f, 360f); p.Fill();
                    p.strokeColor = new Color(.89f, .71f, .38f, .55f + .45f * size); p.lineWidth = 1.4f;
                    p.BeginPath(); p.Arc(new Vector2(x, r.yMin + 10f), 8.5f, 0f, 360f); p.Stroke();
                }
            }
        }
    }
}
