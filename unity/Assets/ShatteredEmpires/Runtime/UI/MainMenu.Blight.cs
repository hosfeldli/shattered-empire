using System;
using Newtonsoft.Json.Linq;
using SE.Runtime.Social;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// Blight rules in the match setup (UI pass 2026-12-12; server matchRules.js RULE_CHOICES, docs/blight/DESIGN.md §2):
    /// with Victory = Blight, a Mode (Survival, Holdout, Purge, Versus) and a Difficulty (Recruit, Veteran, Nightmare,
    /// Apocalypse); with any other victory, an Outbreak (Off, Low, High) that adds The Blight as a third party. Shown in
    /// New Skirmish, Watch AI Match and the lobby host's rules, under Victory, with a one-line help under each row. Only
    /// non-default values are sent; switching the victory clears the pair that no longer applies.
    /// </summary>
    public sealed partial class MainMenuView
    {
        static readonly (string id, string label)[] BlightModeOptions =
        {
            ("survival", "Survival"), ("holdout", "Holdout"), ("purge", "Purge"), ("versus", "Versus"), ("endless", "Endless"),
        };
        static readonly (string id, string text)[] BlightModeHelp =
        {
            ("survival", "Waves that grow with your defence. Hold the last stand (wave 20 to 40 by difficulty) until the relief column arrives to win."),
            ("holdout", "Hold until relief comes: survive a set number of waves (12 to 25 by difficulty), then the final Tide."),
            ("purge", "Take the fight to the rot: burn every hive, then the " + ModeNames.Heart + ". Each burned hive enrages the rest."),
            ("versus", "Teams against the same horde: your kills strengthen the waves sent at your rivals. Last team standing wins. Needs two or more teams."),
            ("endless", "Survival without an end: the relief wave counts as a win and the waves keep coming. Hold as long as you can for score."),
        };
        static readonly (string id, string label)[] BlightDifficultyOptions =
        {
            ("recruit", "Recruit"), ("veteran", "Veteran"), ("nightmare", "Nightmare"), ("apocalypse", "Apocalypse"),
        };
        static readonly (string id, string text)[] BlightDifficultyHelp =
        {
            ("veteran", "The standard " + ModeNames.Mode + ": it learns your defence and adapts, sending strains that break a static wall."),
            ("recruit", "Smaller, weaker waves and longer breathers, for learning and relaxed co-op. Score ×0.6."),
            ("nightmare", "Bigger, tougher waves, shorter breathers and more of the fallen rise again. Score ×1.5."),
            ("apocalypse", "Overwhelming hordes with little time between them. Score ×2.2."),
        };
        // mire2 (2026-12-28; server mireMutations.js): how often a wave comes mutated, and one mutation held for every wave
        static readonly (string id, string label)[] BlightMutationOptions = { ("rolled", "Rolled"), ("every", "Every wave"), ("off", "Off") };
        static readonly (string id, string text)[] BlightMutationHelp =
        {
            ("rolled", "From wave 4 a wave may come mutated, more often as the waves grow and always on every fifth. The next wave's mutation is announced in the breather."),
            ("every", "Every wave from the second comes mutated, two at once on every fifth. For squads that want " + ModeNames.EnemyLower + " at its worst."),
            ("off", "No mutations: every wave is the plain " + ModeNames.Mode + "."),
        };
        static readonly (string id, string label)[] BlightModifierOptions =
        {
            ("none", "None"), ("fast", "Fast"), ("hides", "Hides"), ("swarm", "Swarm"), ("acid", "Acid"), ("split", "Split"), ("hives", "Hives"),
        };
        static readonly (string id, string text)[] BlightModifierHelp =
        {
            ("none", "No standing modifier."),
            ("fast", "Fast Tide, every wave: " + ModeNames.EnemyLower + " runs a fifth faster."),
            ("hides", "Armoured Hides, every wave: creatures and strains are a third tougher."),
            ("swarm", "Night of the Swarm, every wave from the 4th: three times the Swarms, in the dark. Bring anti-aircraft guns."),
            ("acid", "Acid Rain, every wave: structures wear down while a wave lasts. Keep engineers repairing."),
            ("split", "Splitting Dead, every wave: strains burst into more tar and Brutes split in two."),
            ("hives", "Swollen Hives, every wave: a quarter more strains, down every open approach."),
        };
        static readonly (string id, string label)[] BlightOutbreakOptions = { ("off", "Off"), ("low", "Low"), ("high", "High") };
        static readonly (string id, string text)[] BlightOutbreakHelp =
        {
            ("off", "No " + ModeNames.Mode + ": a normal war."),
            ("low", "Hives erupt in neutral land from minute 7 and send slow waves at whoever is nearest. Burning a hive pays out."),
            ("high", "Hives erupt from minute 5 and send bigger, faster waves at whoever is nearest. Burning a hive pays out."),
        };
        // map events (2026-12-22, server mapEvents.js): shown with the other victories, never with the Blight
        static readonly (string id, string label)[] MapEventOptions = { ("on", "On"), ("off", "Off") };
        static readonly (string id, string text)[] MapEventHelp =
        {
            ("on", "From minute 10, now and then: a storm front that grounds aircraft under it for about two minutes. Each is announced ahead."),
            ("off", "No storm fronts: aircraft can always fly."),
        };

        /// <summary>
        /// Builds the Blight rows into <paramref name="parent"/>. <paramref name="objective"/> returns the chosen victory;
        /// <paramref name="get"/> the current rules; <paramref name="set"/> receives a rule key and its value (null restores
        /// the default). Returns a refresh action that re-reads both and moves the highlights (victory change, lobby update).
        /// </summary>
        Action BlightOptions(VisualElement parent, Func<string> objective, Func<MatchRulesOptions> get, Action<string, string> set, Func<bool> laneMap = null, int part = 0)
        {
            var box = Box("se-menu-blight", parent);
            var hordeRows = Box("se-mire-rules", box);
            VisualElement Rule() => Box("se-mire-rule", hordeRows);   // one setting with its help (a 2x2 grid in the lobby's Mire head)
            var rDifficulty = Rule(); var rMode = Rule(); var rMutations = Rule(); var rModifier = Rule();
            var outbreakRows = Box(null, box);
            string Cur(Func<MatchRulesOptions, string> field, string[] values) { var r = get(); return (r != null ? MatchRulesOptions.Choice(field(r), values) : null) ?? values[0]; }

            Line("Difficulty", "se-menu-label se-mire-label", rDifficulty);
            Label difficultyHelp = null;
            var difficulty = UiKit.Segmented(Options(BlightDifficultyOptions), Cur(r => r.BlightDifficulty, MatchRulesOptions.BlightDifficulties),
                v => { set("blightDifficulty", MatchRulesOptions.Choice(v, MatchRulesOptions.BlightDifficulties)); difficultyHelp.text = HelpFor(BlightDifficultyHelp, v); }, rDifficulty, 96);
            difficulty.AddToClassList("se-mire-difficulty");
            difficultyHelp = Line(HelpFor(BlightDifficultyHelp, difficulty.Value), "se-menu-help-line", rDifficulty);

            Line("Mode", "se-menu-label se-mire-label", rMode);
            Label modeHelp = null;
            var mode = UiKit.Segmented(Options(BlightModeOptions), Cur(r => r.BlightMode, MatchRulesOptions.BlightModes),
                v => { set("blightMode", MatchRulesOptions.Choice(v, MatchRulesOptions.BlightModes)); modeHelp.text = HelpFor(BlightModeHelp, v); }, rMode, 76);   // five modes fit the 400-wide column
            modeHelp = Line(HelpFor(BlightModeHelp, mode.Value), "se-menu-help-line", rMode);


            Line("Mutations", "se-menu-label se-mire-label", rMutations);
            Label mutationsHelp = null;
            var mutations = UiKit.Segmented(Options(BlightMutationOptions), Cur(r => r.BlightMutations, MatchRulesOptions.BlightMutationChoices),
                v => { set("blightMutations", MatchRulesOptions.Choice(v, MatchRulesOptions.BlightMutationChoices)); mutationsHelp.text = HelpFor(BlightMutationHelp, v); }, rMutations, 120);
            mutationsHelp = Line(HelpFor(BlightMutationHelp, mutations.Value), "se-menu-help-line", rMutations);

            Line("Standing modifier", "se-menu-label se-mire-label", rModifier);
            Label modifierHelp = null;
            var modifier = UiKit.Segmented(Options(BlightModifierOptions), Cur(r => r.BlightModifier, MatchRulesOptions.BlightModifiers),
                v => { set("blightModifier", MatchRulesOptions.Choice(v, MatchRulesOptions.BlightModifiers)); modifierHelp.text = HelpFor(BlightModifierHelp, v); }, rModifier, 54);
            modifier.AddToClassList("se-mire-modifier");   // seven short words in a 380-wide row
            modifierHelp = Line(HelpFor(BlightModifierHelp, modifier.Value), "se-menu-help-line", rModifier);

            Line(ModeNames.Mode + " outbreak", "se-menu-label", outbreakRows);
            Label outbreakHelp = null;
            var outbreak = UiKit.Segmented(Options(BlightOutbreakOptions), Cur(r => r.BlightOutbreak, MatchRulesOptions.BlightOutbreaks),
                v => { set("blightOutbreak", MatchRulesOptions.Choice(v, MatchRulesOptions.BlightOutbreaks)); outbreakHelp.text = HelpFor(BlightOutbreakHelp, v); }, outbreakRows, 96);
            outbreakHelp = Line(HelpFor(BlightOutbreakHelp, outbreak.Value), "se-menu-help-line", outbreakRows);

            Line("Map events", "se-menu-label", outbreakRows);
            Label eventsHelp = null;
            var events = UiKit.Segmented(Options(MapEventOptions), Cur(r => r.MapEvents, MatchRulesOptions.MapEventChoices),
                v => { set("mapEvents", MatchRulesOptions.Choice(v, MatchRulesOptions.MapEventChoices)); eventsHelp.text = HelpFor(MapEventHelp, v); }, outbreakRows, 96);
            eventsHelp = Line(HelpFor(MapEventHelp, events.Value), "se-menu-help-line", outbreakRows);

            void Refresh()
            {
                bool horde = objective() == "horde";
                // a Blight lane map is co-op only: Versus is not offered there (blight-ui 2026-12-13)
                bool lanes = laneMap?.Invoke() == true;
                var versus = mode.Segment("versus");
                if (versus != null)
                {
                    versus.SetEnabled(!lanes);
                    versus.tooltip = lanes ? "Unavailable: this map is played co-op against " + ModeNames.EnemyLower + " (Survival, Holdout or Purge)" : null;
                }
                if (lanes && horde && Cur(r => r.BlightMode, MatchRulesOptions.BlightModes) == "versus") set("blightMode", null);
                // part 1: the Mire's threat rows only (the lobby's Mire head), 2: the outbreak rows only (mire2)
                hordeRows.style.display = horde && part != 2 ? DisplayStyle.Flex : DisplayStyle.None;
                outbreakRows.style.display = !horde && part != 1 ? DisplayStyle.Flex : DisplayStyle.None;
                mode.Value = Cur(r => r.BlightMode, MatchRulesOptions.BlightModes); modeHelp.text = HelpFor(BlightModeHelp, mode.Value);
                difficulty.Value = Cur(r => r.BlightDifficulty, MatchRulesOptions.BlightDifficulties); difficultyHelp.text = HelpFor(BlightDifficultyHelp, difficulty.Value);
                mutations.Value = Cur(r => r.BlightMutations, MatchRulesOptions.BlightMutationChoices); mutationsHelp.text = HelpFor(BlightMutationHelp, mutations.Value);
                modifier.Value = Cur(r => r.BlightModifier, MatchRulesOptions.BlightModifiers); modifierHelp.text = HelpFor(BlightModifierHelp, modifier.Value);
                outbreak.Value = Cur(r => r.BlightOutbreak, MatchRulesOptions.BlightOutbreaks); outbreakHelp.text = HelpFor(BlightOutbreakHelp, outbreak.Value);
                events.Value = Cur(r => r.MapEvents, MatchRulesOptions.MapEventChoices); eventsHelp.text = HelpFor(MapEventHelp, events.Value);
            }
            Refresh();
            return Refresh;
        }

        Segmented skirmishVictorySeg;
        Label skirmishVictoryHelp;
        Action skirmishBlightRefresh;

        /// <summary>
        /// A Blight lane map (catalog <c>hordeOnly</c>) is played only against the Blight, and the server forces that
        /// objective (matches.js): while one is picked, Victory switches to Blight and the other victories are locked, with
        /// the reason on hover and in the help line (blight-ui 2026-12-13, for the blight-maps request).
        /// </summary>
        void SkirmishBlightMapLock()
        {
            if (skirmishVictorySeg == null) return;
            bool lanes = FindMap(skirmish.Map)?.HordeOnly == true;
            LockVictory(skirmishVictorySeg, lanes);
            if (lanes && skirmish.Objective != "horde")
            {
                skirmish.Objective = "horde";
                skirmishVictorySeg.Value = "horde";
                ClearInapplicableBlight(skirmish.Rules, "horde");
            }
            if (skirmishVictoryHelp != null)
                skirmishVictoryHelp.text = lanes ? "This map is played only against " + ModeNames.EnemyLower + ": pick Survival, Holdout or Purge below." : HelpFor(VictoryHelp, skirmish.Objective);
            skirmishBlightRefresh?.Invoke();
        }

        /// <summary>Greys out every victory but Blight while a Blight lane map is picked (or frees them again).</summary>
        static void LockVictory(Segmented seg, bool lanes)
        {
            if (seg == null) return;
            foreach (var (id, _) in VictoryOptions)
            {
                var b = seg.Segment(id);
                if (b == null || id == "horde") continue;
                b.SetEnabled(!lanes);
                b.tooltip = lanes ? "Unavailable: this map is played only against " + ModeNames.EnemyLower : null;
            }
        }

        /// <summary>New Skirmish / Watch AI: a Blight rule into the local rules.</summary>
        static void SetBlightRule(MatchRulesOptions rules, string key, string value)
        {
            if (key == "blightMode") rules.BlightMode = value;
            else if (key == "blightDifficulty") rules.BlightDifficulty = value;
            else if (key == "blightOutbreak") rules.BlightOutbreak = value;
            else if (key == "mapEvents") rules.MapEvents = value;
            else if (key == "blightMutations") rules.BlightMutations = value;
            else if (key == "blightModifier") rules.BlightModifier = value;
        }

        /// <summary>The Blight pair that no longer applies after a victory change is cleared (local rules).</summary>
        static void ClearInapplicableBlight(MatchRulesOptions rules, string objective)
        {
            if (rules == null) return;
            if (objective == "horde") rules.BlightOutbreak = null;
            else { rules.BlightMode = null; rules.BlightDifficulty = null; rules.BlightMutations = null; rules.BlightModifier = null; }
        }

        /// <summary>Lobby host: one Blight rule to the server (null restores the default; the server merges it into the room's rules).</summary>
        void SendBlightRule(string key, string value) =>
            game.SendLobby(LobbyMessages.Rules(new JObject { [key] = value != null ? (JToken)value : JValue.CreateNull() }));

        /// <summary>Lobby host: after a victory change, clear the Blight rules that no longer apply (only those that are set).</summary>
        void ClearLobbyBlight(MatchRulesOptions current, string objective)
        {
            if (current == null) return;
            var o = new JObject();
            if (objective == "horde") { if (current.BlightOutbreak != null) o["blightOutbreak"] = JValue.CreateNull(); }
            else
            {
                if (current.BlightMode != null) o["blightMode"] = JValue.CreateNull();
                if (current.BlightDifficulty != null) o["blightDifficulty"] = JValue.CreateNull();
                if (current.BlightMutations != null) o["blightMutations"] = JValue.CreateNull();
                if (current.BlightModifier != null) o["blightModifier"] = JValue.CreateNull();
            }
            if (o.Count > 0) game.SendLobby(LobbyMessages.Rules(o));
        }

        /// <summary>"Black Tide: Holdout, Nightmare" or "Outbreak: High" for the lobby summary; empty when everything is default.</summary>
        static string BlightSummary(MatchRulesOptions r, string objective)
        {
            if (r == null) return "";
            if (objective == "horde")
            {
                string m = OptionLabel(BlightModeOptions, r.BlightMode ?? "survival"), d = OptionLabel(BlightDifficultyOptions, r.BlightDifficulty ?? "veteran");
                string mu = r.BlightMutations == "off" ? ", no mutations" : r.BlightMutations == "every" ? ", mutations every wave" : "";
                string md = r.BlightModifier != null ? ", " + OptionLabel(BlightModifierOptions, r.BlightModifier) + " every wave" : "";
                return $"{ModeNames.Mode}: {m}, {d}{mu}{md}";
            }
            var outbreak = r.BlightOutbreak != null ? ModeNames.Mode + " outbreak: " + OptionLabel(BlightOutbreakOptions, r.BlightOutbreak) : "";
            if (r.MapEvents == "off") outbreak = outbreak.Length > 0 ? outbreak + " · Map events: Off" : "Map events: Off";
            return outbreak;
        }
    }
}
