using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// The battle camera's and the match recap's interface (fb/cinecam, 2026-12-28; GameBootstrap.BattleCam.cs,
    /// GameBootstrap.Recap.cs). While either films, every other part of the interface is made invisible (like the
    /// hide-interface key, its own logic keeps running) and a cinema layer shows instead: letterbox bars (thin for the live
    /// camera), a caption bottom left (a brass rule, the line, the AI's intent under it in the recap) that fades after a few
    /// seconds, a black fade for cuts, a one-line hint when the live camera starts, and the recap's cards (title, chapter
    /// cards with the army and income curves drawn up to the chapter's end, the result). The camera button top right opens
    /// the live camera (players and spectators); the post-match card's "Watch the match recap" plays the recap.
    /// Cost: a handful of elements built once; the cards' two charts are built per card (a dozen per recap).
    /// </summary>
    public sealed partial class Hud
    {
        /// <summary>Opens or leaves the battle camera (GameBootstrap.ToggleBattleCam); null when it is turned off.</summary>
        public static System.Action BattleCamToggle;
        /// <summary>The live battle camera is filming.</summary>
        public static System.Func<bool> BattleCamOn;
        /// <summary>Plays a recap (the director's cut, the report for the curves, what to do after); null when turned off.</summary>
        public static System.Action<JObject, JObject, System.Action> RecapPlay;
        /// <summary>The finished match's report (with its recap), null before the end.</summary>
        public JObject OverReport => overReport;

        VisualElement cine, cineBarTop, cineBarBottom, cineCaption, cineFade, cineCard;
        Label cineCapMain, cineCapSub, cineHint;
        Button battleCamButton;
        bool cineOn, cineRecap;
        int cineChildren = -1, cineCaptionSerial;

        void BuildCinematic()
        {
            if (cine != null) return;
            cine = El("se-cine", root);
            cine.pickingMode = PickingMode.Ignore;
            cineBarTop = El("se-cine-bar se-cine-bar--top", cine);
            cineBarBottom = El("se-cine-bar se-cine-bar--bottom", cine);
            cineCaption = El("se-cine-caption", cine);
            cineCaption.pickingMode = PickingMode.Ignore;
            El("se-cine-rule", cineCaption).pickingMode = PickingMode.Ignore;
            var text = El("se-cine-caption-text", cineCaption);
            text.pickingMode = PickingMode.Ignore;
            cineCapMain = L("", "se-cine-cap", text);
            cineCapSub = L("", "se-cine-cap-sub", text);
            cineHint = L("", "se-cine-hint", cine);
            cineFade = El("se-cine-fade", cine);
            cineFade.pickingMode = PickingMode.Ignore;
            foreach (var e in new VisualElement[] { cineCapMain, cineCapSub, cineHint }) e.pickingMode = PickingMode.Ignore;
            cine.style.display = DisplayStyle.None;
        }

        /// <summary>Per frame from the bootstrap: the camera button (built once the top bar is) and its state.</summary>
        public void CineFrame()
        {
            if (battleCamButton == null && topRight != null && BattleCamToggle != null)
            {
                battleCamButton = UiKit.IconButton("camera", () => BattleCamToggle?.Invoke(), "Battle camera: follow the fighting across the map (" + HudKey("battlecam", "F9") + "; any key or click takes command again)", null);
                battleCamButton.name = "battle-cam";
                int at = topDivider != null ? topRight.IndexOf(topDivider) : -1;
                if (at >= 0) topRight.Insert(at, battleCamButton); else topRight.Add(battleCamButton);
            }
            if (battleCamButton != null)
            {
                bool show = session.Ready && session.ActionRts && !session.MatchOver && BattleCamToggle != null;
                var d = show ? DisplayStyle.Flex : DisplayStyle.None;
                if (battleCamButton.style.display != d) battleCamButton.style.display = d;
            }
            if (cineOn) KeepCinematicHidden();
        }

        /// <summary>Shows the cinema layer and hides the rest of the interface (or brings it all back).</summary>
        public void SetCinematic(bool on, bool recap)
        {
            if (on == cineOn && recap == cineRecap) return;
            BuildCinematic();
            bool was = cineOn;
            cineOn = on; cineRecap = recap;
            cine.EnableInClassList("se-cine--recap", recap);
            if (on)
            {
                cine.style.display = DisplayStyle.Flex;
                cineChildren = -1;
                KeepCinematicHidden();
                if (!was && !recap)
                {
                    cineHint.text = "BATTLE CAMERA  ·  any key or click takes command";
                    cineHint.style.opacity = 1f;
                    cineHint.schedule.Execute(() => { if (cineOn) cineHint.style.opacity = 0f; }).StartingIn(3200);
                    CineCaption("", "", 0f);
                }
                else if (recap) cineHint.style.opacity = 0f;
            }
            else
            {
                cine.style.display = DisplayStyle.None;
                CineCardHide();
                for (int i = 0; i < root.childCount; i++) { var c = root[i]; if (c != cine) c.style.visibility = StyleKeyword.Null; }
                if (hudHidden) { hudHiddenChildren = -1; ApplyHudHidden(); }
            }
        }

        void KeepCinematicHidden()
        {
            if (root.childCount == cineChildren) return;
            cineChildren = root.childCount;
            for (int i = 0; i < root.childCount; i++)
            {
                var c = root[i];
                if (c == cine || c == mainMenu) continue;
                c.style.visibility = Visibility.Hidden;
            }
            cine.BringToFront();
            if (MenuVisible) mainMenu?.BringToFront();
        }

        /// <summary>The caption bottom left (empty: hide it); it fades after <paramref name="hold"/> seconds.</summary>
        public void CineCaption(string main, string sub, float hold)
        {
            BuildCinematic();
            int serial = ++cineCaptionSerial;
            if (string.IsNullOrEmpty(main)) { cineCaption.style.opacity = 0f; return; }
            cineCapMain.text = main;
            cineCapSub.text = sub ?? "";
            cineCapSub.style.display = string.IsNullOrEmpty(sub) ? DisplayStyle.None : DisplayStyle.Flex;
            cineCaption.style.opacity = 1f;
            if (hold > 0f) cineCaption.schedule.Execute(() => { if (serial == cineCaptionSerial) cineCaption.style.opacity = 0f; }).StartingIn((long)(hold * 1000f));
        }

        /// <summary>Black over the picture (0..1) while the camera cuts.</summary>
        public void CineFade(float a)
        {
            if (cineFade == null) return;
            float v = Mathf.Clamp01(a);
            if (Mathf.Abs(cineFade.resolvedStyle.opacity - v) > .004f) cineFade.style.opacity = v;
        }

        /// <summary>A recap card: a kicker, the title, a line under it and (with a report) the army and income curves up to <paramref name="until"/>.</summary>
        public void CineCard(string kicker, string title, string sub, JObject report, float until, bool big)
        {
            BuildCinematic();
            CineCardHide();
            cineCard = El("se-cine-card", cine);
            cineCard.pickingMode = PickingMode.Ignore;
            var box = El("se-cine-card-box", cineCard);
            box.EnableInClassList("se-cine-card-box--big", big);
            if (!string.IsNullOrEmpty(kicker)) L(kicker, "se-cine-kicker", box);
            L(title ?? "", "se-cine-title", box);
            if (!string.IsNullOrEmpty(sub)) L(sub, "se-cine-sub", box);
            if (report != null && !SE.Runtime.PerfFlags.OffMatchReport)
            {
                var row = El("se-cine-charts", box);
                CineChart(row, "ARMY", report["army"] as JArray, report, until);
                CineChart(row, "ECONOMY", report["econ"] as JArray, report, until);
            }
            foreach (var e in cineCard.Query<VisualElement>().ToList()) e.pickingMode = PickingMode.Ignore;
            cineFade?.BringToFront();
        }

        void CineChart(VisualElement row, string name, JArray series, JObject report, float until)
        {
            if (series == null || series.Count == 0) return;
            float step = Mathf.Max(1f, ProtocolDecoder.Float(report["step"], 10f)), end = Mathf.Max(1f, ProtocolDecoder.Float(report["end"], session.Units.NewestTime));
            var chart = new ReportChart { Step = step, End = end, Until = until };
            float peak = 0f;
            foreach (var t in series)
            {
                if (!(t is JObject a) || !(a["v"] is JArray v) || v.Count == 0) continue;
                int id = ProtocolDecoder.Int(a["c"], -1);
                var values = new float[Mathf.Min(v.Count, 4000)];
                for (int i = 0; i < values.Length; i++) { values[i] = ProtocolDecoder.Float(v[i]); peak = Mathf.Max(peak, values[i]); }
                chart.Series.Add((id, values, ReportColor(id), id == session.CivId && !session.Spectator));
            }
            if (chart.Series.Count == 0) return;
            chart.Series.Sort((x, y) => x.you.CompareTo(y.you));
            chart.Max = Mathf.Max(10f, peak * 1.1f);
            var col = El("se-cine-chart-col", row);
            L(name, "se-cine-chart-title", col);
            chart.AddToClassList("se-cine-chart");
            col.Add(chart);
        }

        public void CineCardHide()
        {
            if (cineCard == null) return;
            cineCard.RemoveFromHierarchy();
            cineCard = null;
        }
    }
}
