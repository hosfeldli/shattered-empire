using System;
using SE.Runtime.Audio;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// The Mire's own screen (fb/titlescreen 2026-12-24; restyled by mire2 2026-12-28, the user: "the UI is so cheesy").
    /// While the Blight's setup, a Blight lobby or Watch AI against the Blight is open, the menu root carries se-mire: a
    /// restrained field-briefing look (SE.Menu.uss "Mire": a dark olive-grey panel, a thin rust rule, plain capitals, no
    /// flicker, no creeping tar), the page opens on the threat as set (difficulty first, then mode and mutations) and the
    /// swarm is heard far off (blight_swarm_far / near, faded in and out with the view). Names come from ModeNames.
    /// </summary>
    public sealed partial class MainMenuView
    {
        VisualElement mireBackdrop;
        Label mireTitle, mireThreat;
        AudioSource mireFar, mireNear;
        float mireLevel;
        bool mireOn;

        bool MireView
        {
            get
            {
                string top = pages?.Top;
                if (top == "blight") return true;
                if (top == "watch") return watchSetup.Objective == "horde";
                if (top == "lobby") return lobby?.Objective == "horde";
                return false;
            }
        }

        void BuildMireBackdrop()
        {
            // a still vignette behind the frame: the world dims toward the edges (no animated tar: mire2)
            mireBackdrop = Box("se-mire-backdrop", this);
            mireBackdrop.pickingMode = PickingMode.Ignore;
            Layer("se-mire-shade", mireBackdrop, null);
            Layer("se-mire-murk", mireBackdrop, Ramp(false, new[] { (0f, .7f), (.55f, .3f), (1f, .05f) }));
            schedule.Execute(TickMire).Every(50);
        }

        /// <summary>The Mire's look on or off with the page (and the lobby's victory); the sound follows in TickMire.</summary>
        void SyncMire()
        {
            bool on = MireView;
            if (on == mireOn) return;
            mireOn = on;
            EnableInClassList("se-mire", on);
        }

        void TickMire()
        {
            bool on = false && mireOn && Visible;   // fb/tidemass: the swarm loops are gone (the user: the tide's chittering is annoying); the ambience stays silent
            float target = on ? 1f : 0f;
            mireLevel = Mathf.MoveTowards(mireLevel, target, on ? .05f : .08f);   // about a second in, under one out
            if (mireLevel <= 0f && mireFar == null) return;
            if (mireFar == null)
            {
                var root = new GameObject("SE menu Mire ambience");
                UnityEngine.Object.DontDestroyOnLoad(root);
                mireFar = Loop(root, "blight_swarm_far");
                mireNear = Loop(root, "blight_swarm_near");
            }
            float gain = PlayerPrefs.GetFloat("se.vol.master", 1f) * PlayerPrefs.GetFloat("se.vol.amb", .65f);
            Fade(mireFar, mireLevel * .30f * gain);
            Fade(mireNear, mireLevel * .07f * gain);

            static AudioSource Loop(GameObject root, string key)
            {
                var s = root.AddComponent<AudioSource>();
                s.spatialBlend = 0; s.loop = true; s.playOnAwake = false; s.volume = 0; s.dopplerLevel = 0;
                s.clip = RecordedAudio.Loops.TryGetValue(key, out var c) ? c : null;
                return s;
            }
            static void Fade(AudioSource s, float v)
            {
                if (s == null || s.clip == null) return;
                s.volume = v;
                if (v > 0f && !s.isPlaying) s.Play();
                else if (v <= 0f && s.isPlaying) s.Stop();
            }
        }

        /// <summary>The top of the Blight's page: the enemy's name, a plain briefing, the threat as set and a way back to a normal war.</summary>
        void MireHero(VisualElement parent)
        {
            var hero = Box("se-mire-hero", parent);
            var top = Box("se-mire-hero-top", hero);
            mireTitle = Line(ModeNames.EnemyUpper, "se-mire-title", top);
            Box("se-menu-spacer", top);
            var back = Btn("Normal war", () => { if (pages.Top == "blight") pages.Pop(); Go("skirmish"); }, top);
            back.AddToClassList("se-mire-back");
            back.tooltip = "New Skirmish against nations instead of " + ModeNames.EnemyLower;
            Line("Co-op survival. A mass of tar comes in waves and grows with each one. It reads your defence: a wall that loses nothing is flanked, tunnelled under and flown over.", "se-mire-tagline", hero);
            mireThreat = Line("", "se-mire-threat", hero);
            RefreshMireHero();
        }

        void RefreshMireHero()
        {
            if (mireThreat == null) return;
            mireThreat.text = MireThreat(blightSetup.Rules);
        }

        /// <summary>"VETERAN · SURVIVAL · MUTATIONS ROLLED": the threat as set, for the Mire's page and lobby.</summary>
        static string MireThreat(MatchRulesOptions r)
        {
            string mode = r?.BlightMode ?? "survival", diff = r?.BlightDifficulty ?? "veteran";
            string mu = r?.BlightMutations == "off" ? "NO MUTATIONS" : r?.BlightMutations == "every" ? "MUTATIONS EVERY WAVE" : "MUTATIONS ROLLED";
            string md = r?.BlightModifier != null ? "  ·  " + OptionLabel(BlightModifierOptions, r.BlightModifier).ToUpperInvariant() + " EVERY WAVE" : "";
            return (OptionLabel(BlightDifficultyOptions, diff) + "  ·  " + OptionLabel(BlightModeOptions, mode)).ToUpperInvariant() + "  ·  " + mu + md;
        }

        /// <summary>
        /// New Skirmish's Victory set to the Blight: the Blight's own screen opens with this skirmish's map, sides and rules
        /// (New Skirmish goes back to a normal war for next time).
        /// </summary>
        void OpenBlightFromSkirmish()
        {
            var s = soloSetup; var b = blightSetup;
            b.Format = s.Format; b.Style = s.Style; b.MapSize = s.MapSize; b.Seed = s.Seed; b.StartRes = s.StartRes;
            b.Map = s.Map; b.MapGen = s.MapGen; b.Look = s.Look; b.PlayerIncome = s.PlayerIncome;
            b.Ais.Clear();
            foreach (var ai in s.Ais) b.Ais.Add(new AiSeatOption { Difficulty = ai.Difficulty, Personality = ai.Personality, Income = ai.Income });
            var keep = b.Rules;
            b.Rules = s.Rules != null ? MatchRulesOptions.FromJson(s.Rules.ToJson()) : new MatchRulesOptions();
            if (b.Rules != null && keep != null)
            {
                b.Rules.BlightMode ??= keep.BlightMode;
                b.Rules.BlightDifficulty ??= keep.BlightDifficulty;
                b.Rules.BlightMutations ??= keep.BlightMutations;
                b.Rules.BlightModifier ??= keep.BlightModifier;
            }
            b.Objective = "horde";
            s.Objective = "domination";
            ClearInapplicableBlight(s.Rules, "domination");
            if (FindMap(s.Map)?.HordeOnly == true) s.Map = "random";   // a Blight lane map stays with the Blight
            SetStatus(ModeNames.Mode + " has its own screen: the mode and difficulty are at the top");
            schedule.Execute(() =>
            {
                if (pages.Top == "skirmish") pages.Pop();
                Go("blight");
            }).ExecuteLater(1);
        }
    }
}
