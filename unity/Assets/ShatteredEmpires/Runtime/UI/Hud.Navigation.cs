using System.Collections.Generic;
using SE.Runtime.Input;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Getting around the battlefield fast (UI pass 2026-12-12, benchmarks StarCraft II / Company of Heroes 3 / Age of Empires IV):
    /// <list type="bullet">
    /// <item>Alert cycling: the alert key (Space) jumps to the newest alert; pressed again within 3 s it steps back to the one before.</item>
    /// <item>Camera bookmarks: F5–F8 recall a saved view (position, zoom, turn); Ctrl + the key saves the current one. Per match.</item>
    /// <item>Idle units: F1 selects every idle unit and jumps to the next one (Ctrl: select without moving the camera).</item>
    /// <item>The event log (L, or the round button on the minimap console): the last 40 notices with their match time; click one to
    /// jump there. Unread alerts show as a count on the button.</item>
    /// <item>Hide interface (F10): the whole HUD fades out (selection circles, order lines and markers stay); F10 or Escape brings it back.</item>
    /// </list>
    /// Everything here is event-driven: the log rows are pooled (built once), filled only while the panel is open and only when an
    /// entry was added; nothing allocates per frame.
    /// </summary>
    public sealed partial class Hud
    {
        // ------------------------------------------------------------------ keys
        void NavigationKeys(float time)
        {
            if (InputFacade.Action("toggle_hud")) SetHudHidden(!hudHidden);
            if (InputFacade.Action("event_log")) ToggleEventLog();
            if (InputFacade.Action("alert")) CycleAlert(time);
            if (session.ActionRts && !session.Spectator && InputFacade.Action("idle_units"))
            {
                if (InputFacade.Ctrl) { CountIdle(); if (idleIds.Count > 0) commander.SelectUnits(idleIds); else commander.Say("No idle units", false, now); }
                else SelectIdle();
            }
            for (int k = 1; k <= 4; k++)
            {
                if (!InputFacade.Action(BookmarkActions[k - 1])) continue;
                string key = InputFacade.KeyLabel(BookmarkActions[k - 1]);
                if (InputFacade.Ctrl) { commander.SaveBookmark(k - 1); commander.Say($"Camera view saved to {key}", true, now); }
                else if (!commander.RecallBookmark(k - 1)) commander.Say($"No view saved on {key} yet: Ctrl+{key} saves the current one", false, now);
            }
            if (logPanel != null && logOpen && logShownRevision != logRevision) FillEventLog();
            if (logOpen && time >= logClockAt) { logClockAt = time + 1f; RefreshLogAges(); }
        }

        static readonly string[] BookmarkActions = { "camera_1", "camera_2", "camera_3", "camera_4" };

        // ------------------------------------------------------------------ alert cycling
        int alertCursor = -1;   // entries back from the newest alert (−1: start at the newest)
        float alertPressedAt = -99f;

        /// <summary>Space: the newest alert; again within 3 s, the one before it, and so on (wrapping to the newest).</summary>
        void CycleAlert(float time)
        {
            LogForThisMatch();
            bool repeat = time - alertPressedAt < 3f;
            alertPressedAt = time;
            int alerts = 0;
            for (int i = 0; i < logCount; i++) if (IsAlert(LogAt(i))) alerts++;
            if (alerts == 0)
            {
                if (session.LastAlertTile >= 0) game.FocusTile(session.LastAlertTile, 22f);
                return;
            }
            alertCursor = repeat ? (alertCursor + 1) % alerts : 0;
            for (int i = 0, n = 0; i < logCount; i++)
            {
                var e = LogAt(i);
                if (!IsAlert(e)) continue;
                if (n++ != alertCursor) continue;
                game.FocusTile(e.Tile, 22f);
                if (alerts > 1) commander.Say($"Alert {alertCursor + 1} of {alerts}: {Shorten(e.Text, 60)}", true, now);
                return;
            }
        }

        static bool IsAlert(in LogEntry e) => e.Tile >= 0 && (e.Level == "critical" || e.Level == "major");

        static string Shorten(string s, int max) => s.Length <= max ? s : s.Substring(0, max - 1) + "…";

        // ------------------------------------------------------------------ event log
        struct LogEntry { public float Match; public string Text, Level; public int Tile, Repeats; }

        const int LogCapacity = 40, LogRowCount = 14;
        readonly LogEntry[] log = new LogEntry[LogCapacity];
        int logHead, logCount, logRevision, logShownRevision = -1, logUnread, logUnreadShown = -1;
        bool logOpen;
        float logClockAt;
        Button logButton;
        Label logBadge, logEmpty, logCountLabel, logHint;
        VisualElement logPanel;
        readonly List<LogRow> logRows = new List<LogRow>(LogRowCount);
        sealed class LogRow { public VisualElement Root, Bar; public Label Time, Text, Go; public int Entry = -1; }

        object logMatch;

        /// <summary>The log belongs to one match: a new welcome empties it.</summary>
        void LogForThisMatch()
        {
            if (ReferenceEquals(logMatch, session.Welcome)) return;
            logMatch = session.Welcome;
            logHead = logCount = 0; logUnread = 0; alertCursor = -1;
            logRevision++;
            UpdateLogBadge();
        }

        /// <summary>The i-th newest entry (0: the newest).</summary>
        LogEntry LogAt(int i) => log[((logHead - 1 - i) % LogCapacity + LogCapacity) % LogCapacity];

        /// <summary>
        /// Adds a notice to the log. The same text at the same place within 15 s is folded into the last entry (×2, ×3…)
        /// instead of filling the log with repeats.
        /// </summary>
        void LogEvent(string text, string level, int tile)
        {
            if (string.IsNullOrEmpty(text)) return;
            LogForThisMatch();
            float match = session.Units.NewestTime;
            if (logCount > 0)
            {
                int last = ((logHead - 1) % LogCapacity + LogCapacity) % LogCapacity;
                ref var prev = ref log[last];
                if (prev.Text == text && prev.Tile == tile && match - prev.Match < 15f)
                {
                    prev.Match = match; prev.Repeats++; logRevision++;
                    return;
                }
            }
            log[logHead] = new LogEntry { Match = match, Text = text, Level = level ?? "info", Tile = tile, Repeats = 1 };
            logHead = (logHead + 1) % LogCapacity;
            if (logCount < LogCapacity) logCount++;
            logRevision++;
            alertCursor = -1;   // the alert key starts from the newest again
            if (!logOpen && (level == "critical" || level == "major")) logUnread++;
            UpdateLogBadge();
        }

        void BuildEventLog()
        {
            // the round button on the console, over the bezel's top (beside the defensive-ranges toggle, clear of the attack banner)
            logButton = new Button(ToggleEventLog) { text = "", focusable = false };
            logButton.AddToClassList("se-console-round");
            logButton.AddToClassList("se-log-button");
            logButton.Add(new Glyph("log", "se-log-glyph"));
            logBadge = L("", "se-log-badge", logButton);
            logBadge.pickingMode = PickingMode.Ignore;
            logBadge.style.display = DisplayStyle.None;
            console.Add(logButton);

            // the panel: where the transient notices appear (above the console), so it never covers the middle of the field
            logPanel = UiKit.Fx(El("se-log glass", root), "se-fx--left");
            var head = El("se-log-head", logPanel);
            L("EVENT LOG", "se-log-title", head);
            logCountLabel = L("", "se-log-meta", head);
            var close = UiKit.IconButton("close", () => CloseEventLog(), "Close (Escape)", head, 24);
            close.AddToClassList("se-log-close");
            logEmpty = L("Nothing has happened yet. Attacks, captures, completed research and other notices collect here.", "se-log-empty", logPanel);
            for (int i = 0; i < LogRowCount; i++)
            {
                var r = new LogRow { Root = El("se-log-row", logPanel) };
                r.Bar = El("se-log-bar", r.Root); r.Bar.pickingMode = PickingMode.Ignore;
                r.Time = L("", "se-log-time", r.Root); r.Time.pickingMode = PickingMode.Ignore;
                r.Text = L("", "se-log-text", r.Root); r.Text.pickingMode = PickingMode.Ignore;
                r.Go = L("Go", "se-log-go", r.Root); r.Go.pickingMode = PickingMode.Ignore;
                var row = r;
                r.Root.RegisterCallback<ClickEvent>(e =>
                {
                    if (row.Entry < 0 || row.Entry >= logCount) return;
                    var entry = LogAt(row.Entry);
                    if (entry.Tile >= 0) { game.FocusTile(entry.Tile, 22f); Map?.Ping(entry.Tile); }
                });
                r.Root.style.display = DisplayStyle.None;
                logRows.Add(r);
            }
            logHint = L("", "se-log-hint", logPanel);
            RegisterWheelKeepOut(logPanel);
            BuildMinimapFilters();
        }

        // ------------------------------------------------------------------ minimap filters
        Button filterButton;
        VisualElement filterPanel;
        bool filterOpen;

        /// <summary>
        /// A round button on the console (mirroring the defensive-ranges toggle on the other side of the log button) opens a
        /// small panel with three switches: unit dots, objectives and bases, weather. Choices persist (Minimap.SetFilters).
        /// </summary>
        void BuildMinimapFilters()
        {
            filterButton = new Button(ToggleMinimapFilters) { text = "", focusable = false };
            filterButton.AddToClassList("se-console-round");
            filterButton.AddToClassList("se-filter-button");
            filterButton.Add(new Glyph("layers", "se-log-glyph"));
            filterButton.tooltip = "Minimap filters\nShow or hide unit dots, objectives and bases, weather, territory colours and the fog dimming on the minimap, and choose whether it turns with the camera.";
            console.Add(filterButton);

            filterPanel = UiKit.Fx(El("se-mm-filters glass", root), "se-fx--left");
            L("MINIMAP", "se-log-title", filterPanel);
            void Row(string label, System.Func<bool> get, System.Action<bool> set)
            {
                UiKit.SettingRow(label, UiKit.Switch(get(), v => { set(v); UpdateFilterButton(); }), filterPanel);
            }
            Row("Units", () => Minimap.ShowUnits, v => Map?.SetFilters(v, Minimap.ShowSites, Minimap.ShowWeather));
            Row("Objectives and bases", () => Minimap.ShowSites, v => Map?.SetFilters(Minimap.ShowUnits, v, Minimap.ShowWeather));
            Row("Weather", () => Minimap.ShowWeather, v => Map?.SetFilters(Minimap.ShowUnits, Minimap.ShowSites, v));
            Row("Territory", () => Minimap.ShowTerritory, v => Map?.SetTerrainFilters(v, Minimap.ShowFog));
            Row("Fog dimming", () => Minimap.ShowFog, v => Map?.SetTerrainFilters(Minimap.ShowTerritory, v));
            Row("Rotate with camera", () => Minimap.RotateWithCamera, v => Map?.SetRotate(v));   // R27
            RegisterWheelKeepOut(filterPanel);
            UpdateFilterButton();
        }

        void ToggleMinimapFilters()
        {
            if (filterPanel == null) return;
            filterOpen = !filterOpen;
            if (filterOpen) { CloseEventLog(); UiKit.Show(filterPanel); } else UiKit.Hide(filterPanel);
            filterButton?.EnableInClassList("selected", filterOpen);
        }

        /// <summary>Closes the filter panel; true when it was open (Escape stops there).</summary>
        bool CloseMinimapFilters()
        {
            if (!filterOpen) return false;
            ToggleMinimapFilters();
            return true;
        }

        /// <summary>The button shows a warning edge while any layer is hidden, so a filtered minimap is never mistaken for an empty one.</summary>
        void UpdateFilterButton() => filterButton?.EnableInClassList("se-filter-button--active",
            !(Minimap.ShowUnits && Minimap.ShowSites && Minimap.ShowWeather && Minimap.ShowTerritory && Minimap.ShowFog));

        void ToggleEventLog()
        {
            if (logPanel == null) return;
            if (logOpen) { CloseEventLog(); return; }
            CloseMinimapFilters();
            LogForThisMatch();
            logOpen = true;
            logUnread = 0; UpdateLogBadge();
            // keys may have been rebound since the last time
            logHint.text = "Click a notice to jump there · " + HudKey("alert", "Space") + " cycles alerts · " + HudKey("event_log", "L") + " closes";
            logButton?.EnableInClassList("selected", true);
            if (feed != null) feed.style.display = DisplayStyle.None;   // the log already holds the transient notices
            FillEventLog();
            RefreshLogAges();
            UiKit.Show(logPanel);
        }

        /// <summary>Closes the log; true when it was open (Escape stops there).</summary>
        bool CloseEventLog()
        {
            if (!logOpen) return false;
            logOpen = false;
            logButton?.EnableInClassList("selected", false);
            if (feed != null && session.Ready) feed.style.display = DisplayStyle.Flex;
            UiKit.Hide(logPanel);
            return true;
        }

        void UpdateLogBadge()
        {
            if (logBadge == null || logUnread == logUnreadShown) return;
            logUnreadShown = logUnread;
            logBadge.text = logUnread > 9 ? "9+" : logUnread.ToString();
            logBadge.style.display = logUnread > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            if (logButton != null)
                logButton.tooltip = $"Event log ({HudKey("event_log", "L")})\nThe last {LogCapacity} notices with their match time; click one to jump there. "
                    + $"{HudKey("alert", "Space")} jumps to the newest alert, pressed again to the one before.";
        }

        /// <summary>Fills the pooled rows (only while open and only after a change).</summary>
        void FillEventLog()
        {
            logShownRevision = logRevision;
            int shown = Mathf.Min(logCount, LogRowCount);
            logEmpty.style.display = logCount == 0 ? DisplayStyle.Flex : DisplayStyle.None;
            logCountLabel.text = logCount > LogRowCount ? $"newest {LogRowCount} of {logCount}" : "";
            for (int i = 0; i < logRows.Count; i++)
            {
                var r = logRows[i];
                if (i >= shown) { r.Entry = -1; if (r.Root.style.display != DisplayStyle.None) r.Root.style.display = DisplayStyle.None; continue; }
                var e = LogAt(i);
                r.Entry = i;
                r.Root.style.display = DisplayStyle.Flex;
                string text = e.Repeats > 1 ? e.Text + "  ×" + e.Repeats : e.Text;
                if (r.Text.text != text) r.Text.text = text;
                r.Root.EnableInClassList("se-log-row--critical", e.Level == "critical");
                r.Root.EnableInClassList("se-log-row--major", e.Level == "major");
                r.Root.EnableInClassList("se-log-row--go", e.Tile >= 0);
                r.Go.style.display = e.Tile >= 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        /// <summary>Match time of each row ("12:40"), once a second while the log is open.</summary>
        void RefreshLogAges()
        {
            for (int i = 0; i < logRows.Count; i++)
            {
                var r = logRows[i];
                if (r.Entry < 0) continue;
                int s = Mathf.Max(0, Mathf.FloorToInt(LogAt(r.Entry).Match));
                string t = s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
                if (r.Time.text != t) r.Time.text = t;
            }
        }

        // ------------------------------------------------------------------ hide the interface
        bool hudHidden;
        /// <summary>True while the player has hidden the interface (toggle_hud, F10); the bootstrap hides its performance readout too.</summary>
        public bool InterfaceHidden => hudHidden;
        VisualElement hudVeil;
        Label hudVeilHint;
        int hudHiddenChildren = -1;

        /// <summary>
        /// Hides (or shows) the whole interface. Every top-level element is made invisible (their own show / hide logic keeps
        /// running untouched, so nothing is lost), and a transparent veil on top swallows interface clicks while the world
        /// keeps every click (IsPointerOverUi answers false). The main menu is never hidden.
        /// </summary>
        void SetHudHidden(bool on)
        {
            if (hudHidden == on) return;
            hudHidden = on;
            hudHiddenChildren = -1;
            if (on)
            {
                if (hudVeil == null)
                {
                    hudVeil = El("se-hud-veil", root);
                    hudVeil.pickingMode = PickingMode.Position;
                    hudVeilHint = L("", "se-hud-veil-hint", hudVeil);
                    hudVeilHint.pickingMode = PickingMode.Ignore;
                    UiKit.Fx(hudVeilHint, "se-fx--cdown");
                }
                hudVeilHint.text = "Interface hidden · " + HudKey("toggle_hud", "F10") + " or Escape shows it";
                hudVeil.style.display = DisplayStyle.Flex;
                UiKit.Show(hudVeilHint);
                hudVeilHint.schedule.Execute(() => { if (hudHidden) UiKit.Hide(hudVeilHint); }).StartingIn(2600);
                ApplyHudHidden();
            }
            else
            {
                for (int i = 0; i < root.childCount; i++)
                {
                    var c = root[i];
                    if (c != hudVeil) c.style.visibility = StyleKeyword.Null;
                }
                if (hudVeil != null) { UiKit.HideNow(hudVeilHint); hudVeil.style.display = DisplayStyle.None; }
            }
        }

        /// <summary>Hides every top-level element except the veil and the main menu; again whenever one is added (elements built lazily).</summary>
        void ApplyHudHidden()
        {
            if (!hudHidden || root.childCount == hudHiddenChildren) return;
            hudHiddenChildren = root.childCount;
            for (int i = 0; i < root.childCount; i++)
            {
                var c = root[i];
                if (c == hudVeil || c == mainMenu) continue;
                c.style.visibility = Visibility.Hidden;
            }
            if (hudVeil == null) { SetHudHidden(false); return; }   // the veil failed to build: never leave the interface hidden with no way back
            if (hudVeil.parent == null) root.Add(hudVeil);           // the root was cleared under it
            hudVeil.BringToFront();
            if (MenuVisible) mainMenu?.BringToFront();
        }

        /// <summary>Per frame from Update: keeps lazily added elements hidden while the interface is.</summary>
        void UpdateHudHidden()
        {
            if (!hudHidden) return;
            if (MenuVisible || pauseDimmer != null) { SetHudHidden(false); return; }   // a menu always brings the interface back
            ApplyHudHidden();
        }
    }
}
