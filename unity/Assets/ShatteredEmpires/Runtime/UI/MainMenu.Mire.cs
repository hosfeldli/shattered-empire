using System;
using SE.Runtime.Audio;
using UnityEngine;
using UnityEngine.UIElements;

namespace SE.Runtime.UI
{
    /// <summary>
    /// The Mire's own screen (fb/titlescreen 2026-12-24, user: "when Mire mode is selected the setup UI switches to a
    /// different, spooky view ... a separate mode screen, not the same panel recoloured"). While the Blight's setup, a
    /// Blight lobby or Watch AI against the Blight is open, the menu root carries se-mire:
    /// <list type="bullet">
    /// <item>behind the frame the world sinks into a green-black murk and tar creeps in from the edges: tendrils that reach
    /// and pull back, a tar mass along the bottom with embers for eyes that open and close (MireSwarm, Painter2D);</item>
    /// <item>the panel turns tar-dark with ember accents (SE.Menu.uss "Mire"), the page opens on THE MIRE with a flickering
    /// title, a line of threat that follows the mode and difficulty, and the Mire's options first;</item>
    /// <item>the swarm is heard far off (blight_swarm_far / near, faded in and out with the view).</item>
    /// </list>
    /// "Reduce UI motion" keeps the colours and the still tar, without the creeping and the flicker.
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
            mireBackdrop = Box("se-mire-backdrop", this);
            mireBackdrop.pickingMode = PickingMode.Ignore;
            Layer("se-mire-shade", mireBackdrop, null);
            Layer("se-mire-murk", mireBackdrop, Ramp(false, new[] { (0f, .92f), (.5f, .45f), (1f, .1f) }));
            var swarm = new MireSwarm();
            swarm.AddToClassList("se-mire-swarm");
            mireBackdrop.Add(swarm);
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
            bool on = mireOn && Visible;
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

        /// <summary>The top of the Blight's page: THE MIRE, a line of what it is, and the threat as set.</summary>
        void MireHero(VisualElement parent)
        {
            var hero = Box("se-mire-hero", parent);
            mireTitle = Line("THE MIRE", "se-mire-title", hero);
            Line("It came up through the cracks of a broken world. It does not sleep, it does not stop, and it is coming for your walls.", "se-mire-tagline", hero);
            mireThreat = Line("", "se-mire-threat", hero);
            RefreshMireHero();
            // the title shivers now and then: a flicker of light and a small slip, never while reading is asked to be calm
            var rng = new System.Random(7);
            mireTitle.schedule.Execute(() =>
            {
                if (mireTitle == null) return;
                bool glitch = !UiKit.Calm && rng.NextDouble() < .08;
                mireTitle.style.opacity = glitch ? .55f + (float)rng.NextDouble() * .3f : 1f;
                mireTitle.style.translate = glitch ? new Translate((float)(rng.NextDouble() * 4 - 2), (float)(rng.NextDouble() * 2 - 1)) : new Translate(0, 0);
            }).Every(90);
        }

        void RefreshMireHero()
        {
            if (mireThreat == null) return;
            var r = blightSetup.Rules;
            string mode = r?.BlightMode ?? "survival", diff = r?.BlightDifficulty ?? "veteran";
            mireThreat.text = (OptionLabel(BlightModeOptions, mode) + " · " + OptionLabel(BlightDifficultyOptions, diff)).ToUpperInvariant() +
                (diff == "apocalypse" ? "  ·  NO RESPITE" : diff == "nightmare" ? "  ·  THE DEAD RISE" : diff == "recruit" ? "  ·  A SLOWER TIDE" : "  ·  IT LEARNS YOUR WALLS");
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
            }
            b.Objective = "horde";
            s.Objective = "domination";
            ClearInapplicableBlight(s.Rules, "domination");
            if (FindMap(s.Map)?.HordeOnly == true) s.Map = "random";   // a Blight lane map stays with the Blight
            SetStatus("The Blight has its own screen: the Mire's mode and difficulty are at the top");
            schedule.Execute(() =>
            {
                if (pages.Top == "skirmish") pages.Pop();
                Go("blight");
            }).ExecuteLater(1);
        }
    }

    /// <summary>
    /// Tar creeping in from the edges behind the Blight's pages: a mass along the bottom, tendrils that reach in and pull
    /// back, ember eyes that open and close, spores drifting up. Painter2D at 30 frames a second while shown; still with
    /// "Reduce UI motion". No allocation per frame.
    /// </summary>
    public sealed class MireSwarm : VisualElement
    {
        const int Tendrils = 30, Eyes = 9, Spores = 34, Segments = 8;
        static readonly float[] seeds = Seeds(Tendrils * 6 + Eyes * 4 + Spores * 4);
        static readonly Color Tar = new Color(.018f, .03f, .022f, .98f), TarSheen = new Color(.36f, .48f, .24f, .32f), Rim = new Color(.85f, .32f, .10f, .16f), Ember = new Color(1f, .45f, .15f);
        IVisualElementScheduledItem ticker;

        static float[] Seeds(int n)
        {
            var rng = new System.Random(1313);
            var s = new float[n];
            for (int i = 0; i < n; i++) s[i] = (float)rng.NextDouble();
            return s;
        }

        public MireSwarm()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Paint;
            RegisterCallback<AttachToPanelEvent>(_ => { ticker ??= schedule.Execute(Tick).Every(33); ticker.Resume(); });
            RegisterCallback<DetachFromPanelEvent>(_ => ticker?.Pause());
        }

        void Tick()
        {
            if (parent?.resolvedStyle.display == DisplayStyle.None || parent?.parent?.resolvedStyle.display == DisplayStyle.None) return;
            if (UiKit.Calm && still) return;
            MarkDirtyRepaint();
        }

        bool still;
        readonly Vector2[] pts = new Vector2[Segments + 1];
        readonly float[] wid = new float[Segments + 1];

        void Paint(MeshGenerationContext ctx)
        {
            var r = contentRect;
            if (r.width < 32 || r.height < 32 || !PainterGuard.Usable(r)) return;
            var p = ctx.painter2D;
            float t = UiKit.Calm ? 3f : Time.realtimeSinceStartup;
            still = UiKit.Calm;
            float W = r.width, H = r.height;

            // the mass along the bottom: overlapping blobs that swell and settle, rimmed in ember light, a wet sheen on top
            for (int pass = 0; pass < 3; pass++)
                for (int i = 0; i < 22; i++)
                {
                    float u = i / 21f;
                    float swell = Mathf.Sin(t * (.35f + (i % 5) * .07f) + i * 1.7f) * .5f + .5f;
                    float rad = H * (.08f + .06f * swell) * (1f + .7f * Mathf.Abs(u - .5f) * 2f);
                    var c0 = new Vector2(r.x + u * W, r.yMax + rad * .3f);
                    if (pass == 0) { p.fillColor = Rim; p.BeginPath(); p.Arc(c0, rad + 4f, 0f, 360f); p.Fill(); }
                    else if (pass == 1) { p.fillColor = Tar; p.BeginPath(); p.Arc(c0, rad, 0f, 360f); p.Fill(); }
                    else { p.strokeColor = TarSheen; p.lineWidth = 2f; p.lineCap = LineCap.Round; p.BeginPath(); p.Arc(c0, rad * .82f, 215f, 260f + swell * 30f); p.Stroke(); }
                }

            // tendrils: from the bottom (most), the right edge and the top-right corner, reaching in and pulling back
            for (int k = 0; k < Tendrils; k++)
            {
                int o = k * 6;
                float a = seeds[o], b = seeds[o + 1], c = seeds[o + 2], d = seeds[o + 3], e = seeds[o + 4], f = seeds[o + 5];
                Vector2 root, dir;
                if (k < 20) { root = new Vector2(r.x + a * W, r.yMax + 4); dir = new Vector2((b - .5f) * .7f, -1f); }
                else if (k < 26) { root = new Vector2(r.xMax + 4, r.y + (.25f + a * .7f) * H); dir = new Vector2(-1f, (b - .5f) * .6f); }
                else { root = new Vector2(r.xMax - a * W * .25f, r.y - 4); dir = new Vector2(-.5f - b * .5f, 1f); }
                dir.Normalize();
                var side = new Vector2(-dir.y, dir.x);
                float reach = H * (.16f + c * .26f) * (.55f + .45f * (Mathf.Sin(t * (.12f + d * .1f) + e * 6.28f) * .5f + .5f));
                float width = 16f + f * 26f;
                // the tendril's points, then three passes over them: a faint ember rim, the tar, a wet line of sheen
                pts[0] = root; wid[0] = width;
                for (int sgm = 1; sgm <= Segments; sgm++)
                {
                    float s = sgm / (float)Segments;
                    float wave = Mathf.Sin(s * 5f + t * (.8f + d) + e * 9f) * (10f + c * 18f) * s;
                    pts[sgm] = root + dir * (reach * s) + side * wave;
                    wid[sgm] = Mathf.Lerp(width, 2f, s * s);
                }
                p.lineCap = LineCap.Round; p.lineJoin = LineJoin.Round;
                for (int pass = 0; pass < 2; pass++)
                    for (int sgm = 1; sgm <= Segments; sgm++)
                    {
                        p.strokeColor = pass == 0 ? Rim : Tar; p.lineWidth = wid[sgm - 1] + (pass == 0 ? 4f : 0f);
                        p.BeginPath(); p.MoveTo(pts[sgm - 1]); p.LineTo(pts[sgm]); p.Stroke();
                    }
                p.strokeColor = TarSheen; p.lineWidth = 1.6f;
                p.BeginPath(); p.MoveTo(pts[0] + side * (wid[0] * .25f));
                for (int sgm = 1; sgm < Segments; sgm++) p.LineTo(pts[sgm] + side * (wid[sgm] * .25f));
                p.Stroke();
            }

            // ember eyes in the mass: pairs that open slowly, glow and close
            int eo = Tendrils * 6;
            for (int i = 0; i < Eyes; i++)
            {
                float a = seeds[eo + i * 4], b = seeds[eo + i * 4 + 1], c = seeds[eo + i * 4 + 2], d = seeds[eo + i * 4 + 3];
                float open = Mathf.Clamp01(Mathf.Sin(t * (.18f + c * .2f) + d * 6.28f) * 1.6f - .4f);
                if (open <= .02f) continue;
                var at = new Vector2(r.x + (.04f + a * .92f) * W, r.yMax - H * (.03f + b * .07f));
                float gap = 5f + c * 4f, size = 3f + d * 3f;
                for (int side2 = -1; side2 <= 1; side2 += 2)
                {
                    // a slit, slanted inward like a frown, with a faint glow
                    var e2 = at + new Vector2(side2 * gap, 0);
                    var half = new Vector2(size, side2 * size * .28f);
                    p.lineCap = LineCap.Round;
                    p.strokeColor = new Color(Ember.r, Ember.g * .7f, Ember.b, .10f * open); p.lineWidth = 7f;
                    p.BeginPath(); p.MoveTo(e2 - half); p.LineTo(e2 + half); p.Stroke();
                    p.strokeColor = new Color(Ember.r, Ember.g + .25f, Ember.b + .15f, .95f * open); p.lineWidth = 1.2f + 1.3f * open;
                    p.BeginPath(); p.MoveTo(e2 - half); p.LineTo(e2 + half); p.Stroke();
                }
            }

            // spores drifting up out of the murk
            int so = eo + Eyes * 4;
            for (int i = 0; i < Spores; i++)
            {
                float a = seeds[so + i * 4], b = seeds[so + i * 4 + 1], c = seeds[so + i * 4 + 2], d = seeds[so + i * 4 + 3];
                float phase = (t / (14f + a * 10f) + b) % 1f;
                float x = r.x + c * W + Mathf.Sin(t * .4f + i) * 14f, y = r.yMax - phase * H * (.35f + d * .4f);
                float alpha = Mathf.Sin(phase * Mathf.PI) * (.18f + a * .25f);
                p.fillColor = i % 5 == 0 ? new Color(1f, .5f, .2f, alpha) : new Color(.55f, .70f, .40f, alpha * .8f);
                p.BeginPath(); p.Arc(new Vector2(x, y), .9f + d * 1.6f, 0f, 360f); p.Fill();
            }
        }
    }
}
