using System;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.UI;
using UnityEngine;
using UnityEngine.UIElements;
using G = SE.Runtime.Horde.HordeGlyphs;

namespace SE.Runtime.Horde
{
    /// <summary>
    /// BLIGHT HUD (blight-ui redesign 2026-12-13, in the main HUD's design language: docs/ui/DESIGN_SYSTEM.md):
    /// <list type="bullet">
    /// <item>the wave panel under the clock: mode and tier, score and time; wave n / m, the phase with its countdown and
    /// the creatures left in fixed slots; a progress bar (the breather draining, the wave being cut down); the mode's
    /// objective; Purge's hive pips and the Heart's shield and health; Versus team chips with kills and spite; the gate
    /// the next wave comes through on lane maps;</item>
    /// <item>announcements (wave, The Tide, boss, cleared, tremors): a kicker, a Cormorant title and a line with soft shadows,
    /// about 3 s, never blocking input, and a stronger one is not cut off by a weaker one;</item>
    /// <item>screen-edge threat markers drawn with Painter2D (<see cref="HordeGlyphs"/>): an arrowhead and a badge with a
    /// glyph (claw marks, a skull for heavies, a warning for tunnelling, an arch for the next gate) and the mass's size;</item>
    /// <item>the end card (Victory / Overrun) with the run's numbers and this map's best runs; Continue or Escape closes it
    /// and the match summary follows (Hud.PostMatch.cs).</item>
    /// </list>
    /// Cost: text and styles change only when a shown number changes (an allocation-free signature); the edge markers are
    /// one Painter2D element repainted only while a marker shows, with pooled count labels.
    /// </summary>
    public sealed partial class HordeHud : IDisposable
    {
        readonly VisualElement root, panel, head, waveSlot, countSlot, bar, barFill, objRow, purgeRow, versusRow, laneRow, heartBox, shieldTrack, shieldFill;
        readonly Label caption, captionRight, waveNo, waveOf, phaseKicker, phaseValue, countKicker, countValue, objective, laneText, hivesText, heartText;
        readonly HordeGlyph sigil, objGlyph, laneGlyph, heartGlyph;
        readonly HivePips pips;
        readonly List<TeamChip> chips = new List<TeamChip>();
        readonly EdgeLayer edges;
        // announcements
        readonly VisualElement ann, annRuleL, annRuleR;
        readonly Label annKicker, annTitle, annSub;
        float announceAt = -100f;
        int announcePri;
        bool announceLive;
        (string kicker, string title, string sub, Color tone, int pri)? pending;

        VisualElement endCard, statusPill;
        long bannerSig = long.MinValue;
        int phaseLen = 1, lastPhase = -1, lastWave = -1, purgeTotal;
        /// <summary>The viewer's team (Versus: your chip is marked); -1 unknown.</summary>
        public int MyTeam = -1;
        public bool Visible { get; private set; }

        public HordeHud(VisualElement parent)
        {
            root = new VisualElement { name = "se-blight-hud", pickingMode = PickingMode.Ignore };
            root.AddToClassList("se-blight-hud");
            parent.Add(root);

            edges = new EdgeLayer();
            root.Add(edges);

            // ---- the wave panel
            panel = El("se-blight-panel", root);
            var cap = El("se-blight-caption", panel);
            caption = Txt("se-blight-caption-text", cap);
            captionRight = Txt("se-blight-caption-right", cap);
            head = El("se-blight-head", panel);
            sigil = new HordeGlyph(G.Kind.Sigil, G.Rot, "se-blight-sigil");
            head.Add(sigil);
            waveSlot = El("se-blight-slot se-blight-slot--wave", head);
            Txt("se-blight-kicker", waveSlot).text = "WAVE";
            var waveLine = El("se-blight-wave-line", waveSlot);
            waveNo = Txt("se-blight-wave", waveLine);
            waveOf = Txt("se-blight-wave-of", waveLine);
            El("se-blight-divider", head);
            var phaseSlot = El("se-blight-slot se-blight-slot--phase", head);
            phaseKicker = Txt("se-blight-kicker", phaseSlot);
            phaseValue = Txt("se-blight-value", phaseSlot);
            El("se-blight-divider", head);
            countSlot = El("se-blight-slot se-blight-slot--count", head);
            countKicker = Txt("se-blight-kicker", countSlot);
            countValue = Txt("se-blight-value", countSlot);
            bar = El("se-blight-bar", panel);
            barFill = El("se-blight-bar-fill", bar);

            objRow = El("se-blight-row", panel);
            objGlyph = new HordeGlyph(G.Kind.Trophy, G.Bone, "se-blight-row-glyph");
            objRow.Add(objGlyph);
            objective = Txt("se-blight-row-text", objRow);

            purgeRow = El("se-blight-row se-blight-purge", panel);
            purgeRow.Add(new HordeGlyph(G.Kind.Hive, G.Rot, "se-blight-row-glyph"));
            pips = new HivePips();
            purgeRow.Add(pips);
            hivesText = Txt("se-blight-row-meta", purgeRow);
            heartBox = El("se-blight-heart", purgeRow);
            heartGlyph = new HordeGlyph(G.Kind.Heart, G.Rot, "se-blight-row-glyph");
            heartBox.Add(heartGlyph);
            shieldTrack = El("se-blight-meter", heartBox);
            shieldFill = El("se-blight-meter-fill", shieldTrack);
            heartText = Txt("se-blight-row-meta", heartBox);

            versusRow = El("se-blight-row se-blight-versus", panel);

            laneRow = El("se-blight-row se-blight-lane", panel);
            laneGlyph = new HordeGlyph(G.Kind.Gate, G.Amber, "se-blight-row-glyph");
            laneRow.Add(laneGlyph);
            laneText = Txt("se-blight-row-text", laneRow);

            // ---- announcements: kicker, title and line across the upper third (text shadows keep them readable on any ground)
            ann = El("se-blight-ann", root);
            var kickerLine = El("se-blight-ann-kicker-line", ann);
            annRuleL = El("se-blight-ann-rule", kickerLine);
            annKicker = Txt("se-blight-ann-kicker", kickerLine);
            annRuleR = El("se-blight-ann-rule", kickerLine);
            annTitle = Txt("se-blight-ann-title", ann);
            annSub = Txt("se-blight-ann-sub", ann);
            ann.style.display = DisplayStyle.None;

            SetVisible(false);
        }

        static VisualElement El(string cls, VisualElement parent)
        {
            var e = new VisualElement { pickingMode = PickingMode.Ignore };
            foreach (var c in cls.Split(' ')) e.AddToClassList(c);
            parent.Add(e);
            return e;
        }

        static Label Txt(string cls, VisualElement parent)
        {
            var l = new Label { pickingMode = PickingMode.Ignore };
            foreach (var c in cls.Split(' ')) l.AddToClassList(c);
            parent.Add(l);
            return l;
        }

        static void Show(VisualElement e, bool on)
        {
            var d = on ? DisplayStyle.Flex : DisplayStyle.None;
            if (e.style.display != d) e.style.display = d;
        }

        public void SetVisible(bool on)
        {
            if (on && !Visible) { purgeTotal = 0; root.BringToFront(); }   // over the world labels added after it
            Visible = on;
            if (!on) CapturesDigits = false;
            root.style.display = on ? DisplayStyle.Flex : DisplayStyle.None;
            bannerSig = long.MinValue;   // rebuild the panel text when shown again
        }

        static string Clock(int seconds) => seconds < 0 ? "0:00" : $"{seconds / 60}:{seconds % 60:00}";
        /// <summary>
        /// A phase countdown: "HELD" past HeldAfter (no real prep or breather runs that long; a dev staging or sandbox that
        /// holds the phase does, e.g. the fbreward capture's 1e6 s breather, which read "16666:33").
        /// </summary>
        public static string Countdown(int seconds) => seconds > HeldAfter ? "HELD" : Clock(seconds);
        public const int HeldAfter = 5999;
        /// <summary>"~850", "~12.4k", "~120k": a creature count at a glance (the next wave's size).</summary>
        internal static string Compact(int n) => n < 1000 ? "~" + n : n < 100000 ? "~" + (n / 1000f).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture) + "k" : "~" + (n / 1000) + "k";

        // ------------------------------------------------------------------ announcements

        /// <summary>
        /// The big line in the upper third (wave start, The Tide, boss, cleared, tremors). The tone (danger, warning, relief)
        /// is read from <paramref name="color"/>; <paramref name="kicker"/> is the small line above the title (a default per
        /// tone when null). A weaker announcement waits for a stronger one that is still fresh instead of replacing it.
        /// </summary>
        public void Announce(string text, string sub, Color color, float time, string kicker = null)
        {
            int tone = ToneOf(color);
            if (!Callouts && tone != 2) return;   // tidemass: no callouts of what the Tide is doing; results (relief) stay
            int pri = tone == 0 ? (color.g < .22f ? 3 : 2) : 1;
            kicker ??= tone == 0 ? SE.Runtime.UI.ModeNames.EnemyUpper : tone == 1 ? "WARNING" : "RESPITE";
            var toneColor = tone == 0 ? G.Danger : tone == 1 ? G.Ember : G.Rot;
            if (announceLive && pri < announcePri && time - announceAt < 1.6f)
            {
                pending = (kicker, text, sub, toneColor, pri);
                return;
            }
            Begin(kicker, text, sub, toneColor, pri, time);
        }

        /// <summary>
        /// fb/tidemass (2026-12-29; the user: "remove the alerts and information on what the AI is doing and what's being
        /// attacked, the notifications are just annoying"): off, the Tide gets no danger or warning banners (waves, strains,
        /// moves, bosses, breaches), no minimap pings and no screen-edge threat markers. Relief banners (a wave survived, a hive
        /// or the Heart burned, a boss slain, a pile collapsed) still show. The server's twin is server/sim/tideNotices.js.
        /// </summary>
        public static bool Callouts = false;

        /// <summary>0 danger (red), 1 warning (amber, orange), 2 relief (the Blight's green).</summary>
        static int ToneOf(Color c) => c.g > c.r + .04f ? 2 : c.g > .45f ? 1 : 0;

        void Begin(string kicker, string title, string sub, Color tone, int pri, float time)
        {
            annKicker.text = kicker;
            annTitle.text = title;
            annSub.text = sub ?? "";
            Show(annSub, !string.IsNullOrEmpty(sub));
            annKicker.style.color = Color.Lerp(tone, Color.white, .22f);
            var rule = new Color(tone.r, tone.g, tone.b, .7f);
            annRuleL.style.backgroundColor = rule; annRuleR.style.backgroundColor = rule;
            ann.EnableInClassList("se-blight-ann--danger", tone == G.Danger);
            ann.EnableInClassList("se-blight-ann--good", tone == G.Rot);
            announceAt = time; announcePri = pri; announceLive = true;
            ann.style.display = DisplayStyle.Flex;
            pending = null;
        }

        const float AnnIn = .22f, AnnHold = 2.6f, AnnOut = .6f;

        void FadeAnnounce(float time)
        {
            if (!announceLive) return;
            float age = time - announceAt;
            if (age >= AnnIn + AnnHold + AnnOut || age < 0)
            {
                announceLive = false;
                ann.style.display = DisplayStyle.None;
                if (pending is { } p) Begin(p.kicker, p.title, p.sub, p.tone, p.pri, time);
                return;
            }
            float a = age < AnnIn ? age / AnnIn : age < AnnIn + AnnHold ? 1f : 1f - (age - AnnIn - AnnHold) / AnnOut;
            a = a * a * (3f - 2f * a);
            ann.style.opacity = a;
            bool calm = App.GameSettings.ReduceUiMotion || App.GameSettings.ReducedMotion;
            // a short settle (1.05 → 1) on the way in; the title tracks out slightly as it fades
            float s = calm ? 1f : age < .35f ? Mathf.Lerp(1.05f, 1f, Mathf.SmoothStep(0, 1, age / .35f)) : 1f;
            annTitle.style.scale = new Scale(new Vector3(s, s, 1));
            if (!calm) annTitle.style.letterSpacing = 6f + Mathf.Max(0, age - AnnIn - AnnHold) * 6f;
        }

        // ------------------------------------------------------------------ per frame

        /// <summary>Per frame: the panel (rebuilt only when a shown number changes), the announcement and the edge markers.</summary>
        public void Update(HordeState s, float time, Func<Vector3, Vector3> toScreen, Func<float, float, float> ground, Vector2 focus, float camDistance)
        {
            if (!s.Active) { SetVisible(false); CapturesDigits = false; return; }
            if (!Visible) SetVisible(true);
            // the HUD's centred status pill ("Observing: …", objective timers) sits where the panel starts: step below it
            if (statusPill == null) statusPill = root.parent?.Q(className: "se-status-pill");
            bool pillShown = statusPill != null && statusPill.resolvedStyle.display == DisplayStyle.Flex && statusPill.resolvedStyle.visibility == Visibility.Visible
                && !string.IsNullOrEmpty((statusPill as TextElement)?.text);
            float top = pillShown ? Mathf.Max(48f, statusPill.worldBound.yMax - root.worldBound.yMin + 6f) : 48f;
            if (Mathf.Abs(panel.style.top.value.value - top) > .5f) panel.style.top = top;
            FadeAnnounce(time);
            UpdateRewards(s, time);   // blightally: the breather reward picker (HordeHud.Rewards.cs)
            edges.Update(s, time, toScreen, ground, root, panel.worldBound.yMax - root.worldBound.yMin + 12f);
            if (s.Phase != lastPhase || s.WaveNo != lastWave) { lastPhase = s.Phase; lastWave = s.WaveNo; phaseLen = Mathf.Max(1, s.Countdown); }
            else if (s.Countdown > phaseLen) phaseLen = s.Countdown;
            long sig = BannerSignature(s);
            if (sig == bannerSig) return;
            bannerSig = sig;
            Rebuild(s);
        }

        /// <summary>A hash of every number the panel shows (no allocation); the text is rebuilt when it changes.</summary>
        long BannerSignature(HordeState s)
        {
            unchecked
            {
                long h = s.IsOutbreak ? 1 : 2;
                void Mix(long v) { h = h * 1000003L ^ v; }
                Mix(s.Phase); Mix(s.WaveNo); Mix(s.FinalWave); Mix(s.Countdown); Mix(s.Left); Mix(s.Live); Mix(s.Total); Mix(s.Score); Mix(s.Survived);
                Mix(s.Mode); Mix(s.HivesLeft); Mix(s.HeartShield); Mix(s.HeartHp); Mix(s.BossNext ? 1 : 0); Mix(s.Won ? 1 : 0);
                Mix(LiveHives(s)); Mix(s.Hives.Count); Mix(s.HivesBurned);
                Mix(s.Tier); Mix(s.LaneRevision); Mix(MyTeam); Mix(phaseLen);
                Mix(s.NextSize); Mix(s.ReliefIn); Mix(s.RelievedOn); Mix(s.Endless ? 1 : 0);
                Mix(s.Mutations); Mix(s.MutationsNext); Mix(s.Modifier); Mix(s.FlankLane);   // mire2
                foreach (var t in s.Teams) { Mix(t.Team); Mix(t.Kills); Mix(t.Spite); Mix(t.Alive); }
                return h;
            }
        }

        /// <summary>"Fast Tide: the Black Tide runs a fifth faster this wave." (two: their names, then the first's line).</summary>
        static string MutationBrief(int bits)
        {
            int first = -1, n = 0;
            for (int i = 0; i < HordeState.MutationNames.Length; i++) if ((bits & (1 << i)) != 0) { if (first < 0) first = i; n++; }
            if (first < 0) return "";
            return n == 1 ? HordeState.MutationNames[first] + ". " + HordeState.MutationTexts[first] : HordeState.MutationList(bits, " and ") + ". " + HordeState.MutationTexts[first];
        }

        void Rebuild(HordeState s)
        {
            bool outbreak = s.IsOutbreak, wave = s.Phase == HordeState.Wave, over = s.Phase == HordeState.Over;
            bool final = s.FinalWave > 0 && (wave ? s.WaveNo >= s.FinalWave : s.WaveNo + 1 >= s.FinalWave);
            bool tide = final && wave, urgent = !wave && !over && s.Countdown <= 10;
            panel.EnableInClassList("se-blight-panel--outbreak", outbreak);
            panel.EnableInClassList("se-blight-panel--wave", wave && !tide);
            panel.EnableInClassList("se-blight-panel--tide", tide);
            panel.EnableInClassList("se-blight-panel--urgent", urgent);
            panel.EnableInClassList("se-blight-panel--won", over && s.Won);
            panel.EnableInClassList("se-blight-panel--lost", over && !s.Won);
            sigil.Set(G.Kind.Sigil, wave ? G.Danger : over && !s.Won ? G.Danger : G.Rot);

            if (outbreak)
            {
                caption.text = SE.Runtime.UI.ModeNames.ModeUpper + " OUTBREAK";
                captionRight.text = $"{LiveHives(s)} HIVE{(LiveHives(s) == 1 ? "" : "S")}";
                Show(waveSlot, false); Show(countSlot, s.Live > 0);
                bool calmBefore = s.WaveNo == 0 && s.Hives.Count == 0;
                phaseKicker.text = calmBefore ? "BREAKS OUT IN" : wave ? "ON THE MOVE" : "NEXT SURGE IN";
                phaseValue.text = wave ? s.Live.ToString() : Countdown(s.Countdown);
                countKicker.text = "ON THE FIELD"; countValue.text = s.Live.ToString();
                Show(countSlot, !wave && s.Live > 0);
                SetBar(wave ? 1f : s.Countdown / (float)phaseLen, wave);
                SetObjective(G.Kind.Hive, G.Rot, "Burn a hive for a payout. They attack whoever is nearest.");
                Show(purgeRow, false); Show(versusRow, false); Show(laneRow, false);
                return;
            }

            // mire2: the mutations acting on this wave (and the standing modifier) in the caption
            int acting = wave ? s.Mutations | s.Modifier : s.Modifier;
            caption.text = $"{SE.Runtime.UI.ModeNames.ModeUpper} · {(s.Endless ? "ENDLESS" : s.ModeName.ToUpperInvariant())} · {s.TierName.ToUpperInvariant()}" +
                (acting != 0 ? " · " + HordeState.MutationList(acting, " + ").ToUpperInvariant() : "");
            bool survival = s.Mode == HordeState.Survival;   // blightcore: Survival's last wave is the last stand, not The Tide
            captionRight.text = $"SCORE {s.Score:N0}   ·   {Clock(s.Survived)}";
            Show(waveSlot, true);
            waveNo.text = s.WaveNo == 0 ? "0" : s.WaveNo.ToString();
            waveOf.text = s.FinalWave > 0 ? "/ " + s.FinalWave : "";
            Show(waveOf, s.FinalWave > 0);
            Show(countSlot, true);
            switch (s.Phase)
            {
                case HordeState.Prep:
                    phaseKicker.text = "FIRST WAVE IN"; phaseValue.text = Countdown(s.Countdown);
                    countKicker.text = "HIVES"; countValue.text = LiveHives(s).ToString();
                    break;
                case HordeState.Breather:
                    phaseKicker.text = final ? (survival ? "LAST STAND IN" : "THE TIDE IN") : s.BossNext ? "THE WORM IN" : "NEXT WAVE IN"; phaseValue.text = Countdown(s.Countdown);
                    // blightcore: the wave director's size of the next wave, unless stragglers are still on the field
                    countKicker.text = s.Live > 0 ? "STRAGGLERS" : s.NextSize > 0 ? "NEXT WAVE" : "HIVES";
                    countValue.text = s.Live > 0 ? s.Live.ToString() : s.NextSize > 0 ? Compact(s.NextSize) : LiveHives(s).ToString();
                    break;
                case HordeState.Wave:
                    phaseKicker.text = tide ? (survival ? "LAST STAND" : "THE TIDE") : "ON THE FIELD"; phaseValue.text = s.Live.ToString();
                    if (s.ReliefIn >= 0) { countKicker.text = "RELIEF IN"; countValue.text = Clock(s.ReliefIn); }
                    else { countKicker.text = "LEFT"; countValue.text = s.Left.ToString(); }
                    break;
                default:
                    phaseKicker.text = "RESULT"; phaseValue.text = s.Won ? "VICTORY" : "OVERRUN";
                    countKicker.text = "SCORE"; countValue.text = s.Score.ToString("N0");
                    break;
            }
            float fill = wave ? (s.Total > 0 ? 1f - s.Left / (float)s.Total : 0f) : over ? 1f : s.Countdown / (float)phaseLen;
            SetBar(fill, wave);

            // the mode's objective (a Worm warning takes the line in the breather before it)
            if (!over && s.BossNext && s.Phase == HordeState.Breather && !final) SetObjective(G.Kind.Skull, G.Danger, "The Worm comes with the next wave: it leaps your lines and burrows under them. Shell the mound.");
            // mire2: the next wave's mutation, through the whole breather, so the squad can prepare
            else if (!over && s.Phase == HordeState.Breather && s.MutationsNext != 0) SetObjective(G.Kind.Skull, G.Danger, "Next wave mutated: " + MutationBrief(s.MutationsNext));
            else if (!over && wave && s.Mutations != 0 && s.FlankLane < 0) SetObjective(G.Kind.Skull, G.Danger, MutationBrief(s.Mutations));
            else if (!over && wave && s.FlankLane >= 0) SetObjective(G.Kind.Skull, G.Danger, "Part of the wave is coming round another way. Move a reserve to meet it.");
            else switch (s.Mode)
            {
                case HordeState.Holdout:
                    int left = s.FinalWave - s.WaveNo + (wave ? 1 : 0);   // waves still to hold, the current one included
                    SetObjective(G.Kind.Trophy, G.Bone, over ? (s.Won ? "Relief has come. The line held." : "The line broke.") : left <= 1 ? "Hold through The Tide and the line is yours" : $"Survive {left} more waves until relief comes");
                    break;
                case HordeState.Purge:
                    SetObjective(G.Kind.Heart, G.Bone, s.HivesLeft > 0 ? "Burn the hives to break the Heart's shield" : s.HeartShield >= 0 ? "The Heart is exposed: burn it" : "Purge the last of the rot");
                    break;
                case HordeState.Versus:
                    SetObjective(G.Kind.Skull, G.Bone, "Outlast the other teams. Your kills feed the waves sent at them.");
                    break;
                default:
                    // blightcore: Survival holds to the relief wave; an endless run goes on past it
                    int toRelief = s.FinalWave - s.WaveNo + (wave ? 1 : 0);
                    SetObjective(over && s.Won ? G.Kind.Trophy : G.Kind.Clock, G.Bone,
                        over ? (s.Won ? "The relief column reached you. The line held." : SE.Runtime.UI.ModeNames.Enemy + " has taken the field.")
                        : s.RelievedOn > 0 ? $"Relieved on wave {s.RelievedOn}. Endless: hold as long as you can for score"
                        : s.FinalWave <= 0 ? "Endless waves: hold as long as you can"
                        : tide ? "The last stand: hold until the relief column arrives"
                        : toRelief <= 1 ? "Next is the last stand: hold it and the relief column reaches you"
                        : $"Hold {toRelief} more waves until the relief column comes");
                    break;
            }

            // Purge: hive pips and the Heart's shield, then its health
            bool purge = s.Mode == HordeState.Purge;
            Show(purgeRow, purge);
            if (purge)
            {
                int alive = s.HivesLeft, burned = 0;
                foreach (var h in s.Hives) if (h.Flag == 2) burned++;
                purgeTotal = Mathf.Max(purgeTotal, Mathf.Max(alive + s.HivesBurned, alive + burned));
                pips.Set(purgeTotal, alive);
                hivesText.text = alive > 0 ? $"{alive} of {purgeTotal} hives" : "hives burned";
                bool exposed = s.HivesLeft == 0 && s.HeartShield >= 0;
                Show(heartBox, s.HeartShield >= 0);
                float v = exposed ? s.HeartHp : s.HeartShield;
                shieldFill.style.width = Length.Percent(Mathf.Clamp(v, 0, 100));
                shieldTrack.EnableInClassList("se-blight-meter--hp", exposed);
                heartGlyph.Set(G.Kind.Heart, exposed ? G.Danger : G.Rot);
                heartText.text = exposed ? $"HEART {s.HeartHp}%" : $"SHIELD {s.HeartShield}%";
            }

            // Versus: one chip per team (yours marked), kills and spite
            bool versus = s.Mode == HordeState.Versus && s.Teams.Count > 0;
            Show(versusRow, versus);
            if (versus)
            {
                while (chips.Count < s.Teams.Count) chips.Add(new TeamChip(versusRow));
                for (int i = 0; i < chips.Count; i++)
                {
                    bool on = i < s.Teams.Count;
                    Show(chips[i].Root, on);
                    if (on) chips[i].Set(s.Teams[i], s.Teams[i].Team == MyTeam);
                }
            }

            LaneLine(s);
        }

        void SetObjective(G.Kind kind, Color c, string text)
        {
            objGlyph.Set(kind, c);
            objective.text = text;
            Show(objRow, !string.IsNullOrEmpty(text));
        }

        void SetBar(float fill, bool wave)
        {
            barFill.style.width = Length.Percent(Mathf.Clamp01(fill) * 100f);
            bar.EnableInClassList("se-blight-bar--wave", wave);
        }

        /// <summary>Lane maps: "Next wave through the North Pass" between waves, "Coming through …" during one.</summary>
        void LaneLine(HordeState s)
        {
            string text = "";
            if (s.Lanes.Count > 0 && s.Phase != HordeState.Over)
            {
                if (s.Phase == HordeState.Wave)
                {
                    string now = s.LaneNames(HordeState.LaneActive);
                    if (now.Length > 0) text = $"Coming through {now}";
                }
                else
                {
                    string next = s.LaneNames(HordeState.LaneNext);
                    if (next.Length > 0)
                    {
                        text = $"Next wave through {next}";
                        foreach (var l in s.Lanes) if (l.State == HordeState.LaneNext && l.Opens == s.WaveNo + 1 && l.Opens > 1) { text += "  ·  a new way in"; break; }
                    }
                }
            }
            laneText.text = text;
            Show(laneRow, text.Length > 0);
            laneRow.EnableInClassList("se-blight-lane--active", s.Phase == HordeState.Wave);
            laneGlyph.Set(G.Kind.Gate, s.Phase == HordeState.Wave ? G.Danger : G.Amber);
        }

        static int LiveHives(HordeState s)
        {
            int n = 0;
            foreach (var h in s.Hives) if (h.Flag == 0) n++;
            return n;
        }

        // ------------------------------------------------------------------ Purge pips and Versus chips

        /// <summary>One pip per hive: filled while it lives, a hollow ring once burned.</summary>
        sealed class HivePips : VisualElement
        {
            int total, alive;
            public HivePips()
            {
                pickingMode = PickingMode.Ignore;
                AddToClassList("se-blight-pips");
                generateVisualContent += Paint;
            }

            public void Set(int t, int a)
            {
                t = Mathf.Clamp(t, 0, 16);
                if (t == total && a == alive) return;
                total = t; alive = a;
                style.width = Mathf.Max(1, t) * 12f;
                MarkDirtyRepaint();
            }

            void Paint(MeshGenerationContext ctx)
            {
                var p = ctx.painter2D;
                var r = contentRect;
                for (int i = 0; i < total; i++)
                {
                    var c = new Vector2(r.xMin + 6f + i * 12f, r.center.y);
                    if (i < alive) G.Disc(p, c, 4f, G.Rot);
                    else
                    {
                        p.strokeColor = new Color(G.RotDim.r, G.RotDim.g, G.RotDim.b, .8f); p.lineWidth = 1.2f;
                        p.BeginPath(); p.Arc(c, 3.6f, 0f, 360f); p.ClosePath(); p.Stroke();
                        p.BeginPath(); p.MoveTo(c + new Vector2(-2.6f, 2.6f)); p.LineTo(c + new Vector2(2.6f, -2.6f)); p.Stroke();
                    }
                }
            }
        }

        sealed class TeamChip
        {
            public readonly VisualElement Root;
            readonly VisualElement dot;
            readonly Label name, kills, spite;
            public TeamChip(VisualElement parent)
            {
                Root = El("se-blight-team", parent);
                dot = El("se-blight-team-dot", Root);
                name = Txt("se-blight-team-name", Root);
                kills = Txt("se-blight-team-kills", Root);
                spite = Txt("se-blight-team-spite", Root);
            }

            public void Set(HordeState.VersusTeam t, bool mine)
            {
                Root.EnableInClassList("se-blight-team--mine", mine);
                Root.EnableInClassList("se-blight-team--fallen", t.Alive == 0);
                dot.style.backgroundColor = mine ? UiKit.Token("friendly") : UiKit.Token("neutral");
                name.text = mine ? $"TEAM {t.Team + 1} (YOU)" : $"TEAM {t.Team + 1}";
                kills.text = t.Alive == 0 ? "fallen" : t.Kills == 1 ? "1 kill" : $"{t.Kills:N0} kills";   // 0.8.1 polish: not "1 kills"
                spite.text = t.Spite > 0 ? $"spite +{t.Spite}%" : "";
                spite.style.display = t.Spite > 0 ? DisplayStyle.Flex : DisplayStyle.None;
            }
        }

        // ------------------------------------------------------------------ screen-edge threat markers

        /// <summary>
        /// Arrowheads on the screen edge toward off-screen creature masses (claw marks; a skull when heavies walk with them),
        /// tunnelling warnings (also on screen) and, between waves, the gate the next wave comes through. One Painter2D
        /// element, repainted only while something shows; the mass sizes are pooled labels whose text changes only with the number.
        /// </summary>
        sealed class EdgeLayer : VisualElement
        {
            struct Marker { public Vector2 At, Dir; public bool Inside; public G.Kind Glyph; public Color Col; public float Size; public int Count; }
            const int Max = 24;
            readonly Marker[] marks = new Marker[Max];
            readonly List<Label> counts = new List<Label>();
            readonly int[] shown = new int[Max];
            int used, drawn;
            float pulseTime;

            public EdgeLayer()
            {
                pickingMode = PickingMode.Ignore;
                AddToClassList("se-blight-edges");
                generateVisualContent += Paint;
            }

            float topLimit = 150f;

            public void Update(HordeState s, float time, Func<Vector3, Vector3> toScreen, Func<float, float, float> ground, VisualElement root, float panelBottom)
            {
                used = 0;
                if (!float.IsNaN(panelBottom)) topLimit = Mathf.Max(110f, panelBottom);
                var panelRef = root.panel;
                float w = root.resolvedStyle.width, h = root.resolvedStyle.height;
                if (Callouts && panelRef != null && w > 10 && h > 10)
                {
                    foreach (var t in s.Threats)
                    {
                        if (t.Count < 3 && t.Heavy == 0) continue;
                        var col = t.Heavy >= 2 ? G.Danger : t.Heavy == 1 ? G.Ember : G.Rot;
                        AddMark(panelRef, toScreen, new Vector3(t.X, ground(t.X, t.Z), t.Z), w, h, t.Heavy >= 1 ? G.Kind.Skull : G.Kind.Mass, col, Mathf.Clamp(26 + Mathf.Sqrt(t.Count) * 2.4f, 30, 46), t.Count, false);
                    }
                    foreach (var b in s.Burrows) AddMark(panelRef, toScreen, new Vector3(b.x, ground(b.x, b.y), b.y), w, h, G.Kind.Warn, G.Ember, 36, 0, true);
                    if (s.Phase == HordeState.Prep || s.Phase == HordeState.Breather)
                        foreach (var l in s.Lanes) if (l.State == HordeState.LaneNext) AddMark(panelRef, toScreen, new Vector3(l.X, ground(l.X, l.Z), l.Z), w, h, G.Kind.Gate, G.Amber, 34, 0, false);
                }
                pulseTime = time;
                // count labels: pooled, text set only when the number changes
                for (int i = 0; i < used; i++)
                {
                    ref var m = ref marks[i];
                    bool want = m.Count >= 3;
                    if (want && i >= counts.Count)
                    {
                        var l = new Label { pickingMode = PickingMode.Ignore };
                        l.AddToClassList("se-blight-edge-count");
                        Add(l); counts.Add(l);
                    }
                    if (i >= counts.Count) continue;
                    var lab = counts[i];
                    if (!want) { if (lab.style.display != DisplayStyle.None) lab.style.display = DisplayStyle.None; continue; }
                    if (shown[i] != m.Count) { shown[i] = m.Count; lab.text = m.Count.ToString(); }
                    if (lab.style.display != DisplayStyle.Flex) lab.style.display = DisplayStyle.Flex;
                    // inward of the badge, so it never leaves the screen
                    var at = m.At - m.Dir * (m.Size * 1.3f + 10f);
                    lab.style.translate = new Translate(at.x - 20f, at.y - 9f);
                    lab.style.color = m.Col;
                }
                for (int i = used; i < counts.Count; i++) if (counts[i].style.display != DisplayStyle.None) counts[i].style.display = DisplayStyle.None;
                if (used > 0 || drawn > 0) MarkDirtyRepaint();
                drawn = used;
            }

            void AddMark(IPanel panelRef, Func<Vector3, Vector3> toScreen, Vector3 map, float w, float h, G.Kind glyph, Color col, float size, int count, bool always)
            {
                if (used >= Max) return;
                // 0.8.1 crash fix: a point near the camera plane projects to huge or non-finite pixels; drop it rather
                // than feed Painter2D a NaN badge
                if (!PainterGuard.Finite(map)) return;
                var sp = toScreen(map);
                if (!PainterGuard.Finite(sp)) return;
                bool behind = sp.z < 0;
                var pp = RuntimePanelUtils.ScreenToPanel(panelRef, new Vector2(sp.x, Screen.height - sp.y));
                if (!PainterGuard.Finite(pp.x) || !PainterGuard.Finite(pp.y)) return;
                if (behind) pp = new Vector2(w - pp.x, h - pp.y);
                const float margin = 30f;
                // the top band (clock, wave panel) and the bottom corners (minimap, selection) keep their own space
                float top = topLimit, bottom = h - 120f;
                bool inside = !behind && pp.x > margin && pp.x < w - margin && pp.y > margin && pp.y < h - margin;
                if (inside && !always) return;
                var c = new Vector2(w * .5f, h * .5f);
                var d = pp - c;
                // only the direction matters off screen: rescale a far projection so the edge maths cannot overflow
                float span = Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
                if (span > 1e5f) d *= 1e4f / span;
                if (d.sqrMagnitude < 1e-4f) d = Vector2.up;
                Vector2 at;
                if (inside) at = pp;
                else
                {
                    float sx = Mathf.Abs(d.x) > 1e-3f ? (w * .5f - margin - size * .5f) / Mathf.Abs(d.x) : float.MaxValue;
                    float syTop = d.y < 0 ? (c.y - top) / -d.y : float.MaxValue, syBot = d.y > 0 ? (bottom - c.y) / d.y : float.MaxValue;
                    at = c + d * Mathf.Min(sx, Mathf.Min(syTop, syBot));
                }
                if (!PainterGuard.Ok(at) || !PainterGuard.OkDir(d.normalized)) return;
                // masses that land on the same stretch of edge merge into one marker (their counts add; a skull wins)
                bool creature = glyph == G.Kind.Mass || glyph == G.Kind.Skull;
                if (creature && !inside)
                    for (int i = 0; i < used; i++)
                    {
                        ref var o = ref marks[i];
                        if (o.Inside || (o.Glyph != G.Kind.Mass && o.Glyph != G.Kind.Skull) || (o.At - at).sqrMagnitude > (o.Size + size) * (o.Size + size) * .36f) continue;
                        o.Count += count; o.Size = Mathf.Max(o.Size, size);
                        if (glyph == G.Kind.Skull && o.Glyph != G.Kind.Skull) { o.Glyph = glyph; o.Col = col; }
                        return;
                    }
                marks[used++] = new Marker { At = at, Dir = d.normalized, Inside = inside, Glyph = glyph, Col = col, Size = size, Count = count };
            }

            void Paint(MeshGenerationContext ctx)
            {
                var p = ctx.painter2D;
                for (int i = 0; i < used; i++)
                {
                    ref var m = ref marks[i];
                    if (!PainterGuard.Ok(m.At) || !PainterGuard.OkDir(m.Dir) || !(m.Size > 0f && m.Size < 200f)) continue;   // 0.8.1 crash guard
                    float pulse = .78f + .22f * Mathf.Sin(pulseTime * 6f + i * 1.7f);
                    var col = new Color(m.Col.r, m.Col.g, m.Col.b, pulse);
                    float r = m.Size * .5f;
                    // the badge: a dark disc with a coloured rim and the glyph
                    var badge = m.Inside ? m.At : m.At - m.Dir * (r * .9f);
                    G.Disc(p, badge, r, new Color(.03f, .04f, .03f, .72f));
                    p.strokeColor = col; p.lineWidth = 1.6f;
                    p.BeginPath(); p.Arc(badge, r, 0f, 360f); p.ClosePath(); p.Stroke();
                    G.Draw(p, m.Glyph, badge, r * .62f, col);
                    if (m.Inside)
                    {
                        // on screen (a tunnel about to open): an expanding ring
                        float t = Mathf.Repeat(pulseTime * .8f + i * .3f, 1f);
                        p.strokeColor = new Color(m.Col.r, m.Col.g, m.Col.b, (1f - t) * .8f); p.lineWidth = 2f;
                        p.BeginPath(); p.Arc(badge, r * (1.1f + t * 1.2f), 0f, 360f); p.ClosePath(); p.Stroke();
                    }
                    else G.Arrow(p, badge + m.Dir * (r + 15f), m.Dir, 15f, col);
                }
            }
        }

        // ------------------------------------------------------------------ the end card and best runs

        const string BestKey = "se.blight.best.";
        /// <summary>The element name of the Blight end card while it is open (Hud.PostMatch waits for it to close).</summary>
        public const string EndCardName = "se-blight-end";

        /// <summary>Escape (Hud.Shell's back-chain): closes the Blight end card when one is open; true if it was.</summary>
        public static bool CloseEndCard(VisualElement anyRoot)
        {
            var card = anyRoot?.Q(EndCardName);
            if (card?.userData is Action close) { close(); return true; }
            return false;
        }

        /// <summary>The best-runs table of a map, mode and tier (survival on veteran keeps the old per-map key).</summary>
        static string BestTable(string map, JObject run)
        {
            string mode = ProtocolDecoder.Str(run["mode"], "survival"), diff = ProtocolDecoder.Str(run["diff"], "veteran");
            return mode == "survival" && diff == "veteran" ? map : $"{map}.{mode}.{diff}";
        }

        /// <summary>Saves a finished run in this table's local best-runs list; returns the list (best first) and the run's place.</summary>
        public static List<JObject> RecordBest(string map, JObject run, out int place)
        {
            var list = LoadBest(map);
            var entry = new JObject { ["score"] = run["score"], ["wave"] = run["wave"], ["seconds"] = run["seconds"], ["killed"] = run["killed"], ["players"] = run["players"], ["at"] = DateTime.Now.ToString("yyyy-MM-dd") };
            list.Add(entry);
            list.Sort((a, b) => ProtocolDecoder.Int(b["score"]).CompareTo(ProtocolDecoder.Int(a["score"])));
            if (list.Count > 5) list.RemoveRange(5, list.Count - 5);
            place = list.IndexOf(entry);
            PlayerPrefs.SetString(BestKey + map, new JArray(list).ToString(Newtonsoft.Json.Formatting.None));
            PlayerPrefs.Save();
            return list;
        }

        public static List<JObject> LoadBest(string map)
        {
            var list = new List<JObject>();
            try
            {
                var raw = PlayerPrefs.GetString(BestKey + map, "");
                if (!string.IsNullOrEmpty(raw)) foreach (var t in JArray.Parse(raw)) if (t is JObject o) list.Add(o);
            }
            catch (Exception) { list.Clear(); }
            return list;
        }

        /// <summary>The end card (Victory or Overrun): the run's numbers, kills by creature, losses and this map's best runs.</summary>
        public void ShowDefeat(JObject run, float time)
        {
            if (run == null) return;
            CloseEndCard(root);
            string map = BestTable(ProtocolDecoder.Str(run["map"], "random"), run);
            var best = RecordBest(map, run, out int place);
            bool won = run["won"]?.Type == JTokenType.Boolean ? (bool)run["won"] : ProtocolDecoder.Int(run["won"]) == 1;
            string how = ProtocolDecoder.Str(run["how"], "");
            string modeName = Cap(ProtocolDecoder.Str(run["mode"], "survival")), tierName = Cap(ProtocolDecoder.Str(run["diff"], "veteran"));
            // the result replaces any announcement still on screen
            announceLive = false; pending = null; ann.style.display = DisplayStyle.None;

            var wrap = new VisualElement { name = EndCardName, pickingMode = PickingMode.Ignore };
            wrap.AddToClassList("se-blight-end-wrap");
            root.Add(wrap);
            var card = UiKit.Fx(El("se-blight-end glass", wrap), "se-fx--pop");
            card.pickingMode = PickingMode.Position;
            card.EnableInClassList("se-blight-end--won", won);
            card.EnableInClassList("se-blight-end--lost", !won);
            void Close() { UiKit.HideAndRemove(wrap); if (endCard == wrap) endCard = null; }
            wrap.userData = (Action)Close;
            endCard = wrap;

            var top = El("se-blight-end-top", card);
            top.Add(new HordeGlyph(won ? G.Kind.Trophy : G.Kind.Skull, won ? G.Rot : G.Danger, "se-blight-end-glyph"));
            Txt("se-blight-end-result", top).text = won ? "VICTORY" : "OVERRUN";
            Txt("se-blight-end-how", card).text = !string.IsNullOrEmpty(how) ? how + "." : won ? "The line held." : SE.Runtime.UI.ModeNames.Enemy + " has taken the last of you.";
            var chipsRow = El("se-blight-end-chips", card);
            Txt("se-blight-end-chip", chipsRow).text = modeName.ToUpperInvariant();
            Txt("se-blight-end-chip", chipsRow).text = tierName.ToUpperInvariant();
            int players = ProtocolDecoder.Int(run["players"]);
            if (players > 1) Txt("se-blight-end-chip", chipsRow).text = $"{players} PLAYERS";

            int seconds = ProtocolDecoder.Int(run["seconds"]);
            var tiles = El("se-blight-end-tiles", card);
            Tile(tiles, "WAVE REACHED", ProtocolDecoder.Int(run["wave"]).ToString(), null);
            Tile(tiles, "SCORE", ProtocolDecoder.Int(run["score"]).ToString("N0"), place == 0 ? "NEW BEST" : place > 0 ? $"#{place + 1} HERE" : null);
            Tile(tiles, "SURVIVED", Clock(seconds), null);
            Tile(tiles, "SLAIN", ProtocolDecoder.Int(run["killed"]).ToString("N0"), null);

            var grid = El("se-blight-end-grid", card);
            var colA = El("se-blight-end-col", grid);
            var colB = El("se-blight-end-col", grid);
            Line(colA, "Waves cleared", ProtocolDecoder.Int(run["cleared"]).ToString());
            if (ProtocolDecoder.Int(run["bosses"]) > 0) Line(colA, "Colossi felled", ProtocolDecoder.Int(run["bosses"]).ToString());
            Line(colA, "Hives burned", ProtocolDecoder.Int(run["hives"]).ToString());
            Line(colB, "Largest horde", ProtocolDecoder.Int(run["peak"]).ToString());
            Line(colB, "Troops lost", ProtocolDecoder.Int(run["lost"]).ToString());
            Line(colB, "Fallen who rose", ProtocolDecoder.Int(run["risen"]).ToString());
            if (run["kills"] is JObject kills)
            {
                var parts = new List<string>();
                foreach (var p in kills) parts.Add($"{(p.Key == "blight_mire" ? "Tide" : p.Key == "blight_worm" ? "Worm" : p.Key == "blight_spire" ? "Spore Spire" : p.Key == "blight_brute" ? "Brute" : p.Key == "blight_spitter" ? "Spitter" : p.Key == "blight_bulwark" ? "Bulwark" : p.Key == "blight_delver" ? "Delver" : p.Key == "blight_swarm" ? "Swarm" : HordeTypes.Name(HordeTypes.KindOf(p.Key)))}\u00a0{ProtocolDecoder.Int(p.Value):N0}");   // a name never parts from its number
                if (parts.Count > 0) Txt("se-blight-end-kills", card).text = string.Join("   ·   ", parts);
            }

            Txt("se-blight-end-label", card).text = $"BEST RUNS ON THIS MAP · {modeName.ToUpperInvariant()}, {tierName.ToUpperInvariant()}";
            var table = El("se-blight-end-best", card);
            for (int i = 0; i < best.Count; i++)
            {
                var b = best[i];
                var row = El("se-blight-end-best-row", table);
                row.EnableInClassList("se-blight-end-best-row--this", i == place);
                Txt("se-blight-end-best-rank", row).text = (i + 1).ToString();
                Txt("se-blight-end-best-score", row).text = ProtocolDecoder.Int(b["score"]).ToString("N0");
                Txt("se-blight-end-best-cell", row).text = $"wave {ProtocolDecoder.Int(b["wave"])}";
                Txt("se-blight-end-best-cell", row).text = Clock(ProtocolDecoder.Int(b["seconds"]));
                Txt("se-blight-end-best-date", row).text = i == place ? "this run" : ProtocolDecoder.Str(b["at"], "");
            }

            var buttons = El("se-blight-end-buttons", card);
            Txt("se-blight-end-hint", buttons).text = "Esc";
            var go = UiKit.Button("Continue", Close, buttons, null, "primary se-blight-end-button");
            go.tooltip = "Close this card and open the match summary (Escape)";
            UiKit.Show(card);
        }

        static void Tile(VisualElement parent, string label, string value, string badge)
        {
            var t = El("se-blight-end-tile", parent);
            Txt("se-blight-end-tile-label", t).text = label;
            Txt("se-blight-end-tile-value", t).text = value;
            if (badge != null) Txt("se-blight-end-tile-badge", t).text = badge;
        }

        static string Cap(string s) => string.IsNullOrEmpty(s) ? s : char.ToUpperInvariant(s[0]) + s.Substring(1);

        static void Line(VisualElement parent, string label, string value)
        {
            var row = El("se-blight-end-line", parent);
            Txt("se-blight-end-line-label", row).text = label;
            Txt("se-blight-end-line-value", row).text = value;
        }

        public void Dispose() { root?.RemoveFromHierarchy(); }
    }
}
