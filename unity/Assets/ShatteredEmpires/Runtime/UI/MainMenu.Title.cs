using System;
using SE.Runtime.Social;
using UnityEngine;
using UnityEngine.UIElements;
#if SE_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace SE.Runtime.UI
{
    /// <summary>
    /// The title screen (fb/titlescreen 2026-12-24): the main menu's root page. No boxed panel: the logo lockup, the game's
    /// main actions and a "friend's code" field stand on a dark scrim over the living backdrop (the walled compound at
    /// dusk, GameBootstrap.MenuDistrict.cs), with drifting embers on the right. Each way to play is one click:
    /// <list type="bullet">
    /// <item>Continue (only when a match is still running on the server): rejoins it, saying what it was;</item>
    /// <item>Quick Skirmish, Blight and Watch AI Match start at once with the last setup (shown under the name), and
    /// their "Set up" button opens the full setup page with Start focused;</item>
    /// <item>Multiplayer opens hosting and joining; its "Host" button opens a lobby at once; the code field joins a friend
    /// straight from the title screen;</item>
    /// <item>Map builder, Training &amp; Extras, Settings and Quit sit in one compact row below.</item>
    /// </list>
    /// Keyboard and controller: Up / Down (D-pad, left stick) move the focus, Enter / A press, Escape / B go back.
    /// Short windows (a high UI scale) switch to a compact layout without the captions (se-menu--compact).
    /// </summary>
    public sealed partial class MainMenuView
    {
        bool compactForced;
        Label quickCaption, blightCaption, watchCaption;
        EmberField embers;

        // ------------------------------------------------------------------ backdrop: scrims and embers (behind the frame)
        void BuildTitleBackdrop()
        {
            var back = Box("se-title-backdrop", this);
            back.pickingMode = PickingMode.Ignore;
            Layer("se-title-scrim-left", back, Ramp(true, new[] { (0f, .90f), (.34f, .74f), (.62f, .30f), (1f, 0f) }));
            Layer("se-title-scrim-bottom", back, Ramp(false, new[] { (0f, .9f), (.45f, .45f), (1f, 0f) }));
            Layer("se-title-scrim-top", back, Ramp(false, new[] { (0f, 0f), (1f, .6f) }));
            Layer("se-title-scrim-right", back, Ramp(true, new[] { (0f, 0f), (1f, .5f) }));
            embers = new EmberField();
            embers.AddToClassList("se-title-embers");
            back.Add(embers);
        }

        static void Layer(string cls, VisualElement parent, Texture2D image)
        {
            var e = Box(cls, parent);
            e.pickingMode = PickingMode.Ignore;
            if (image != null) e.style.backgroundImage = new StyleBackground(image);
        }

        /// <summary>
        /// A small gradient texture of the scrim colour: alpha along x (horizontal) or y (vertical, row 0 at the bottom of the
        /// element) through the given stops, smoothly. Built once per menu, 256 texels; the GPU stretches it.
        /// </summary>
        static Texture2D Ramp(bool horizontal, (float at, float alpha)[] stops)
        {
            const int N = 256;
            var tex = new Texture2D(horizontal ? N : 1, horizontal ? 1 : N, TextureFormat.RGBA32, false)
            { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, hideFlags = HideFlags.DontSave, name = "se-title-scrim" };
            var shade = new Color(.022f, .028f, .030f);
            for (int i = 0; i < N; i++)
            {
                float u = i / (N - 1f), a = stops[stops.Length - 1].alpha;
                for (int k = 0; k + 1 < stops.Length; k++)
                    if (u <= stops[k + 1].at) { float f = Mathf.InverseLerp(stops[k].at, stops[k + 1].at, u); a = Mathf.Lerp(stops[k].alpha, stops[k + 1].alpha, f * f * (3f - 2f * f)); break; }
                var c = new Color(shade.r, shade.g, shade.b, a);
                if (horizontal) tex.SetPixel(i, 0, c); else tex.SetPixel(0, i, c);
            }
            tex.Apply(false, true);
            return tex;
        }

        // ------------------------------------------------------------------ the root page
        VisualElement BuildRoot()
        {
            quitArmed = false;
            var page = Box("se-menu-page se-menu-page--root se-title", null);

            // the logo lockup: a shattered shield, SHATTERED over a ruled, tracked EMPIRES, and the line under it
            var logo = Box("se-title-logo", page);
            var emblem = new TitleEmblem();
            emblem.AddToClassList("se-title-emblem");
            logo.Add(emblem);
            var words = Box("se-title-words", logo);
            Line("SHATTERED", "se-title-word", words);
            var sub = Box("se-title-sub", words);
            Box("se-title-rule", sub);
            Line("EMPIRES", "se-title-sub-word", sub);
            Box("se-title-rule se-title-rule--right", sub);
            Line("Real-time strategy · build, wall in and hold a broken world", "se-title-tagline", page);

            var body = new ScrollView(ScrollViewMode.Vertical)
            { horizontalScrollerVisibility = ScrollerVisibility.Hidden, verticalScrollerVisibility = ScrollerVisibility.Auto, mouseWheelScrollSize = 38 };
            body.AddToClassList("bounded-scroll");
            body.AddToClassList("se-title-body");
            page.Add(body);
            var list = Box("se-title-list", body.contentContainer);

            // Continue: only while a match is still running on the server (a finished one clears se.match)
            bool hasMatch = PlayerPrefs.GetString("se.match", "") != "";
            Button primary = null;
            if (hasMatch)
            {
                string label = PlayerPrefs.GetString("se.match.label", "");
                var resume = TitleItem("continue", "Continue", (string.IsNullOrEmpty(label) ? "Rejoin your last match" : "Rejoin · " + label) + StartedText(), () => game.StartMatch("rejoin", ""), list, null, null, null, out _);
                resume.tooltip = "Return to the match you left; it kept running on the server";
                primary = resume;
            }
            var quick = TitleItem("skirmish", "Quick Skirmish", "", () => Launch("solo"), list, "Set up", "settings", () => Go("skirmish"), out quickCaption);
            quick.tooltip = "Start a skirmish at once with your last setup (shown below the name); Set up changes it";
            primary ??= quick;
            var mp = TitleItem("multiplayer", "Multiplayer", "Host a lobby, join a friend or browse public games", () => Go("multiplayer"), list, "Host", "invite", HostLobby, out _);
            mp.tooltip = "Play with friends: lobbies, Steam invites, match codes and the public lobby list";
            var blight = TitleItem("blight", ModeNames.Mode, "", () => Launch("blight"), list, "Set up", "settings", () => Go("blight"), out blightCaption);
            blight.tooltip = "Hold out against the waves of " + ModeNames.EnemyLower + " (co-op, or solo with an AI ally); Set up picks the mode and difficulty";
            var watch = TitleItem("observer", "Watch AI Match", "", () => Launch("watch"), list, "Set up", "settings", () => Go("watch"), out watchCaption);
            watch.tooltip = "AI nations fight it out while you spectate; Set up picks the nations, map and speed";
            primary.AddToClassList("se-menu-item--primary");
            primary.AddToClassList("se-title-item--primary");
            if (primary.Q<IconElement>() is IconElement pi) pi.Tint = new Color(.09f, .07f, .04f);

            // join a friend by code, straight from the title screen
            var code = Box("se-title-code", list);
            Line("Friend's code", "se-title-code-label", code);
            var field = Field("", code, "se-title-code-field");
            field.maxLength = 16;
            field.tooltip = "The match code your host shared (shown on their lobby page), for example k3x9qa";
            field.RegisterValueChangedCallback(e =>
            {
                string lower = (e.newValue ?? "").ToLowerInvariant();
                if (lower != e.newValue) field.SetValueWithoutNotify(lower);
            });
            void JoinCode()
            {
                string c = LobbyMessages.NormalizeCode(field.value);
                if (c == "") { SetStatus("Type the match code your host shared: six letters and digits, for example k3x9qa"); field.Focus(); return; }
                SetStatus("Joining match " + c + "…");
                LaunchLabel = "Multiplayer match " + c;
                game.StartMatch("join", c);
            }
            field.RegisterCallback<KeyDownEvent>(e =>
            {
                if (e.keyCode != KeyCode.Return && e.keyCode != KeyCode.KeypadEnter) return;
                e.StopPropagation();
                JoinCode();
            }, TrickleDown.TrickleDown);
            Btn("Join", JoinCode, code, "play").AddToClassList("se-title-code-join");

            // the rest in one compact row; Quit asks inline ("Quit? Yes / No") in the same row for four seconds
            var minis = Box("se-title-minis", list);
            var row = Box("se-title-mini-row", minis);
            Mini("terrain", "Map builder", () => OpenBuilder("root"), row).tooltip = "Paint your own map: sea, land, mountains and the bases";
            Mini("training", "Training", () => Go("training"), row).tooltip = "Tutorial, Combat Sandbox and the Field Guide";
            Mini("settings", "Settings", () => Go("settings"), row).tooltip = "Graphics, sound, controls and interface";
            Mini("quit", "Quit", ArmQuit, row).tooltip = "Quit to the desktop";
            quitHide = row;
            quitConfirm = Box("se-menu-quit-confirm se-title-quit-confirm", minis);
            Line("Quit to the desktop?", "se-menu-quit-label", quitConfirm);
            Box("se-menu-spacer", quitConfirm);
            Btn("Yes", () => game.Quit(), quitConfirm, null, true);
            Btn("No", DisarmQuit, quitConfirm);
            quitConfirm.style.display = DisplayStyle.None;

            RefreshTitle();
            // the entrance: the logo, then the actions one after another
            UiKit.Enter(logo);
            UiKit.EnterChildren(list, 0, 45);
            return page;
        }

        /// <summary>One main action: an icon, the name and a caption (what it starts), and optionally a side button.</summary>
        Button TitleItem(string icon, string label, string caption, Action click, VisualElement parent, string sideLabel, string sideIcon, Action side, out Label captionLabel)
        {
            var row = Box("se-title-row", parent);
            var b = new Button(click) { text = "" };
            b.AddToClassList("se-title-item");
            b.Add(new IconElement(icon, "se-title-item-icon"));
            var texts = Box("se-title-item-texts", b);
            Line(label, "se-title-item-label", texts);
            captionLabel = Line(caption, "se-title-item-caption", texts);
            row.Add(b);
            if (side != null)
            {
                var s = UiKit.Button(sideLabel, side, row, sideIcon, "se-title-side");
                s.tooltip = sideLabel == "Host" ? "Open a lobby now (the last format: " + MapPreview.FormatLabel(hostFormat) + "); change the map, teams and rules in it" : "Change the setup before starting";
            }
            return b;
        }

        static Button Mini(string icon, string label, Action click, VisualElement parent) => UiKit.Button(label, click, parent, icon, "se-title-mini");

        /// <summary>" · started 14:05" (today), " · started yesterday", " · started 12 Dec"; empty when unknown.</summary>
        static string StartedText()
        {
            if (!DateTime.TryParse(PlayerPrefs.GetString("se.match.at", ""), null, System.Globalization.DateTimeStyles.RoundtripKind, out var at)) return "";
            var today = DateTime.Now.Date;
            if (at.Date == today) return " · started " + at.ToString("HH:mm");
            if (at.Date == today.AddDays(-1)) return " · started yesterday";
            return " · started " + at.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>The captions follow the setups (after a setup page, or the server's map list arriving).</summary>
        void RefreshTitle()
        {
            if (quickCaption != null) quickCaption.text = SetupSummary("solo");
            if (blightCaption != null) blightCaption.text = SetupSummary("blight");
            if (watchCaption != null) watchCaption.text = SetupSummary("watch");
        }

        /// <summary>A setup in a line: "1v1 vs Adaptive AI · Random pangaea · Domination", "Survival · Veteran · Solo · …".</summary>
        string SetupSummary(string kind)
        {
            var s = SetupOf(kind);
            string format = string.IsNullOrEmpty(s.Format) ? (kind == "watch" ? "ffa4" : "1v1") : s.Format;
            var m = s.Map == "custom" ? skirmishCustom : FindMap(s.Map);
            string map = m != null ? m.Name : s.Map == "custom" ? "Your built map" : "Random " + OptionLabel(StyleOptions, s.Style).ToLowerInvariant();
            if (kind == "blight")
            {
                string mode = OptionLabel(BlightModeOptions, s.Rules?.BlightMode ?? "survival"), diff = OptionLabel(BlightDifficultyOptions, s.Rules?.BlightDifficulty ?? "veteran");
                int count = SquadOf(format);   // mire2: a player count
                string squad = count == 1 ? "Solo" : count + " players";
                return $"{mode} · {diff} · {squad} · {map}";
            }
            if (kind == "watch")
                return $"{MapPreview.FormatLabel(format)} AI nations · {map} · {(s.Speed > 1 ? s.Speed + "× speed" : "real time")}";
            return $"{MapPreview.FormatLabel(format)} vs Adaptive AI · {map} · {OptionLabel(VictoryOptions, s.Objective)}";
        }

        /// <summary>Host a lobby at once with the last format (the map, teams, AI and rules are changed in the lobby).</summary>
        void HostLobby()
        {
            LaunchLabel = "Multiplayer · " + MapPreview.FormatLabel(hostFormat);
            SetStatus("Opening a lobby…");
            game.HostMultiplayer(MapPreview.TeamSizeOf(hostFormat), "random", hostFormat);
        }

        // ------------------------------------------------------------------ controller
        float padRepeatAt;
        int padHeld;

        /// <summary>
        /// Per frame while the menu is open (Hud.Update): a controller's B goes back one page; while nothing in the menu has
        /// the focus, the first D-pad / stick / A press focuses the page's primary action. From then on UI Toolkit's own
        /// navigation (the Input System's UI actions) moves the focus and A presses.
        /// </summary>
        public void TickGamepad()
        {
#if SE_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            var pad = Gamepad.current;
            if (pad == null) return;
            if (pad.buttonEast.wasPressedThisFrame) { HandleEscape(); return; }
            if (HasFocus) { padHeld = 0; return; }
            float y = pad.leftStick.ReadValue().y;
            int dir = pad.dpad.down.wasPressedThisFrame ? 1 : pad.dpad.up.wasPressedThisFrame ? -1 : 0;
            int stick = y < -.6f ? 1 : y > .6f ? -1 : 0;
            if (dir == 0 && stick != 0 && (stick != padHeld || Time.realtimeSinceStartup >= padRepeatAt)) dir = stick;
            padHeld = stick;
            if (dir != 0) padRepeatAt = Time.realtimeSinceStartup + .35f;
            if (dir != 0 || pad.buttonSouth.wasPressedThisFrame) NavigateFocus(dir < 0 ? -1 : 1);
#endif
        }
    }

    /// <summary>
    /// The logo's emblem: a brass shield split by a crack into shards, drawn with Painter2D (no texture), crisp at any
    /// UI scale. Static: it repaints only when its size changes.
    /// </summary>
    public sealed class TitleEmblem : VisualElement
    {
        static readonly Color Brass = new Color(.89f, .72f, .40f), BrassDeep = new Color(.62f, .47f, .22f), Edge = new Color(.98f, .90f, .70f), Gap = new Color(.05f, .06f, .06f, .95f);

        public TitleEmblem()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Paint;
        }

        void Paint(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width < 8 || r.height < 8 || !PainterGuard.Usable(r)) return;
            var p = ctx.painter2D;
            float s = Mathf.Min(r.width, r.height), ox = r.x + (r.width - s) * .5f, oy = r.y + (r.height - s) * .5f;
            Vector2 V(float x, float y) => new Vector2(ox + x * s, oy + y * s);
            // the shield: dark backing, then two brass halves (lit left, shaded right)
            float[] shield = { .5f, .03f, .93f, .17f, .89f, .56f, .5f, .97f, .11f, .56f, .07f, .17f };
            Path(p, shield, new Color(.06f, .07f, .07f, .85f), 0, default);
            float[] inner = { .5f, .11f, .84f, .22f, .81f, .54f, .5f, .87f, .19f, .54f, .16f, .22f };
            float[] left = { .5f, .11f, .44f, .35f, .56f, .51f, .47f, .70f, .5f, .87f, .19f, .54f, .16f, .22f };
            float[] right = { .5f, .11f, .84f, .22f, .81f, .54f, .5f, .87f, .47f, .70f, .56f, .51f, .44f, .35f };
            Path(p, left, Brass, 0, default);
            Path(p, right, BrassDeep, 0, default);
            // a shard knocked loose at the upper right, and the crack's branches
            float[] shard = { .62f, .17f, .84f, .22f, .83f, .34f, .66f, .30f };
            Path(p, shard, Gap, 0, default);
            float[] shardOut = { .67f, .12f, .89f, .16f, .885f, .27f, .71f, .24f };
            Path(p, shardOut, Brass, 0, default);
            Polyline(p, Gap, .028f * s, V, .5f, .09f, .44f, .35f, .56f, .51f, .47f, .70f, .52f, .90f);
            Polyline(p, Gap, .018f * s, V, .56f, .51f, .76f, .45f);
            Polyline(p, Gap, .018f * s, V, .44f, .35f, .25f, .31f);
            Polyline(p, Gap, .014f * s, V, .47f, .70f, .33f, .74f);
            // the rim
            Path(p, inner, default, .022f * s, Edge * new Color(1, 1, 1, .55f));
            Path(p, shield, default, .03f * s, Brass);

            void Path(Painter2D q, float[] xy, Color fill, float width, Color stroke)
            {
                q.BeginPath();
                q.MoveTo(V(xy[0], xy[1]));
                for (int i = 2; i + 1 < xy.Length; i += 2) q.LineTo(V(xy[i], xy[i + 1]));
                q.ClosePath();
                if (fill.a > 0) { q.fillColor = fill; q.Fill(); }
                if (width > 0) { q.lineWidth = width; q.strokeColor = stroke; q.lineJoin = LineJoin.Miter; q.Stroke(); }
            }
        }

        static void Polyline(Painter2D p, Color c, float width, Func<float, float, Vector2> v, params float[] xy)
        {
            p.strokeColor = c; p.lineWidth = width; p.lineCap = LineCap.Round; p.lineJoin = LineJoin.Round;
            p.BeginPath();
            p.MoveTo(v(xy[0], xy[1]));
            for (int i = 2; i + 1 < xy.Length; i += 2) p.LineTo(v(xy[i], xy[i + 1]));
            p.Stroke();
        }
    }

    /// <summary>
    /// Embers rising from the fires below the title screen: about forty sparks drifting up and with the wind on the right
    /// two thirds, drawn with Painter2D and repainted 30 times a second while the menu is on screen. Nothing with
    /// "Reduce UI motion". No allocation per frame.
    /// </summary>
    public sealed class EmberField : VisualElement
    {
        const int Count = 42;
        static readonly float[] seeds = BuildSeeds();
        IVisualElementScheduledItem ticker;

        static float[] BuildSeeds()
        {
            var rng = new System.Random(41);
            var s = new float[Count * 4];
            for (int i = 0; i < s.Length; i++) s[i] = (float)rng.NextDouble();
            return s;
        }

        public EmberField()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Paint;
            RegisterCallback<AttachToPanelEvent>(_ => { ticker ??= schedule.Execute(Tick).Every(33); ticker.Resume(); });
            RegisterCallback<DetachFromPanelEvent>(_ => ticker?.Pause());
        }

        void Tick()
        {
            if (UiKit.Calm || parent?.resolvedStyle.display == DisplayStyle.None || parent?.parent?.resolvedStyle.display == DisplayStyle.None) return;
            MarkDirtyRepaint();
        }

        void Paint(MeshGenerationContext ctx)
        {
            if (UiKit.Calm) return;
            var r = contentRect;
            if (r.width < 8 || r.height < 8 || !PainterGuard.Usable(r)) return;
            var p = ctx.painter2D;
            float t = Time.realtimeSinceStartup;
            for (int i = 0; i < Count; i++)
            {
                float a = seeds[i * 4], b = seeds[i * 4 + 1], c = seeds[i * 4 + 2], d = seeds[i * 4 + 3];
                float period = 7f + a * 7f, phase = (t / period + b) % 1f;
                float rise = phase * r.height * (.45f + d * .45f);
                float x = r.x + (.34f + c * .72f) * r.width + phase * (40f + a * 70f) + Mathf.Sin(t * (.5f + d) + i) * 10f;
                float y = r.yMax - rise;
                float fade = Mathf.Sin(phase * Mathf.PI), alpha = fade * (.25f + a * .55f);
                if (alpha < .02f || x < r.x || x > r.xMax) continue;
                float size = .8f + d * 1.5f;
                var hot = new Color(1f, .52f + b * .3f, .18f + c * .12f, alpha);
                p.fillColor = new Color(hot.r, hot.g * .8f, hot.b, alpha * .12f);
                p.BeginPath(); p.Arc(new Vector2(x, y), size * 2.6f, 0f, 360f); p.Fill();
                p.fillColor = hot;
                p.BeginPath(); p.Arc(new Vector2(x, y), size, 0f, 360f); p.Fill();
            }
        }
    }
}
