using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Video;
#if SE_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
#endif

namespace SE.Runtime.App
{
    /// <summary>
    /// The boot intro (fb/intro 2026-12-25): on an ordinary launch the trailer plays full-screen on black, letterboxed,
    /// before the title screen, while the menu world and the title screen build behind it. Any key, mouse button or
    /// controller button skips at once; a subtle "Press any key to skip" hint fades in after a second. At the end the
    /// overlay cross-fades into the live title screen and the menu music fades in after the trailer's sound has gone.
    /// <para>The video is <c>StreamingAssets/Intro/intro.mp4</c>, made by <c>tools/make-intro-video.mjs</c>. It is git-ignored
    /// (the trailer's music may ship in builds among friends, not in the public repository), so lane and CI builds have
    /// none: then, as on any load or decode failure, the title screen opens directly with one log line.</para>
    /// <para>Never on automated runs: the editor, batch mode, any -mode, the capture, review, perf, stress, bench and
    /// audio-probe options, -no-ui, -no-intro, or Settings › Display › "Play intro video on launch" off. -intro forces it
    /// (with -intro-shots DIR it saves proof frames).</para>
    /// </summary>
    public sealed class IntroPlayer : MonoBehaviour
    {
        public const string RelativePath = "Intro/intro.mp4";
        public static string FilePath => Path.Combine(Application.streamingAssetsPath, RelativePath);

        /// <summary>True while the intro covers the screen (and while it fades out): the menu takes no input.</summary>
        public static bool Blocking => current != null;
        static IntroPlayer current;

        // launch options that mean an automated or developer run: the intro never holds those up
        static readonly string[] AutomationKeys = { "no-ui", "perf", "review", "release-shots", "fb-shots", "fb-only", "shots", "audio-probe", "battle", "bench", "whats-new", "cine-shots" };
        static readonly string[] AutomationPrefixes = { "perf-", "stress-", "review-", "release-shots", "fb-", "showcase" };

        /// <summary>Why the intro should not play on this launch, or null when it should.</summary>
        public static string SkipReason(LaunchOptions opts)
        {
            if (opts.Has("no-intro")) return "-no-intro";
            if (Application.isBatchMode) return "batch mode";
            bool forced = opts.Has("intro");
            if (!forced)
            {
                if (Application.isEditor) return "editor";
                if (opts.Get("mode") != "") return "-mode " + opts.Get("mode");
                foreach (var k in AutomationKeys) if (opts.Has(k)) return "automated run (-" + k + ")";
                foreach (var k in opts.Keys)
                    foreach (var p in AutomationPrefixes)
                        if (k.StartsWith(p, StringComparison.OrdinalIgnoreCase)) return "automated run (-" + k + ")";
                if (!GameSettings.IntroVideo) return "setting off";
            }
            if (!File.Exists(FilePath)) return "no video at " + FilePath;
            return null;
        }

        /// <summary>
        /// Starts the intro when this launch should play it (call before the menu opens). <paramref name="handoff"/> runs once
        /// when the title screen is uncovered (cross-fade start), however the intro ends; null is returned (and nothing
        /// happens) when the intro does not play.
        /// </summary>
        public static IntroPlayer TryStart(LaunchOptions opts, Action handoff)
        {
            string why = SkipReason(opts);
            if (why != null) { Debug.Log("SE intro: not played (" + why + ")"); return null; }
            var go = new GameObject("SE Intro");
            var intro = go.AddComponent<IntroPlayer>();
            intro.handoff = handoff;
            intro.shotDir = opts.Get("intro-shots");
            intro.opts = opts;
            intro.Begin();
            return intro;
        }

        /// <summary>Ends the intro at once (a match or the showcase is starting).</summary>
        public static void SkipNow(string why)
        {
            if (current != null) current.Finish(true, why);
        }

        enum State { Preparing, Playing, Fading }
        const float HintDelay = 1f, HintFade = .6f, HintAlpha = .55f, EndFade = 1.1f, SkipFade = .28f, PrepareTimeout = 8f, StallTimeout = 3f;

        State state;
        Action handoff;
        VideoPlayer video;
        AudioSource sound;
        RenderTexture target;
        UIDocument document;
        PanelSettings panel;
        VisualElement overlay;
        Image picture;
        Label hint;
        float startedAt, playingAt, fadeAt, fadeLength, listenerFrom, soundFrom, lastFrameAt;
        long lastFrame = -1;
        int dropped, droppedLate, frames, shown, longFrames;
        float worstFrame;
        float nextTrace, preparedAt = -1f;
        int settled;
        double dspAt, driftBase = double.NaN, driftMin, driftMax;
        Camera heldCamera;
        bool cursorWas, skipped;
        string shotDir;
        LaunchOptions opts;
        int shotStep;

        void Begin()
        {
            current = this;
            DontDestroyOnLoad(gameObject);
            startedAt = Time.realtimeSinceStartup;
            BuildOverlay();
            // the menu world's ambience and the title music stay silent under the trailer (ignoreListenerVolume below)
            listenerFrom = AudioListener.volume;
            AudioListener.volume = 0f;
            cursorWas = UnityEngine.Cursor.visible;
            UnityEngine.Cursor.visible = false;

            sound = gameObject.AddComponent<AudioSource>();
            sound.playOnAwake = false; sound.spatialBlend = 0f; sound.priority = 0;
            sound.ignoreListenerVolume = true; sound.ignoreListenerPause = true;
            // the trailer is mixed music and effects: Master scales it, the Music slider at 40 % or above (the default is 60 %) plays
            // it at full level and below that turns it down to silence
            float master = PlayerPrefs.GetFloat("se.vol.master", 1f), music = PlayerPrefs.GetFloat("se.vol.music", .6f);
            sound.volume = soundFrom = Mathf.Clamp01(master) * Mathf.Clamp01(music / .4f);

            video = gameObject.AddComponent<VideoPlayer>();
            video.playOnAwake = false;
            video.source = VideoSource.Url;
            video.url = opts != null && opts.Has("intro-url") ? opts.Get("intro-url") : FilePath;
            video.isLooping = false;
            video.skipOnDrop = true;
            video.waitForFirstFrame = true;
            // the unscaled game clock: on the DSP clock the decoder dropped about a fifth of the 60 fps frames in the Windows
            // player (895 of 4110); on this one it drops under ten and the sound stays on the picture (drift logged at the end)
            string clock = opts?.Get("intro-clock", "unscaled") ?? "unscaled";
            video.timeUpdateMode = clock == "game" ? VideoTimeUpdateMode.GameTime : clock == "dsp" ? VideoTimeUpdateMode.DSPTime : VideoTimeUpdateMode.UnscaledGameTime;
            video.renderMode = VideoRenderMode.RenderTexture;
            video.aspectRatio = VideoAspectRatio.FitInside;
            video.audioOutputMode = VideoAudioOutputMode.AudioSource;   // through an AudioSource: the game volume settings apply
            video.controlledAudioTrackCount = 1;
            video.EnableAudioTrack(0, true);
            video.SetTargetAudioSource(0, sound);
            video.prepareCompleted += OnPrepared;
            video.errorReceived += (_, message) => Finish(true, "could not play: " + message);
            video.loopPointReached += _ => Finish(false, "ended");
            video.frameDropped += _ => { dropped++; if (Time.realtimeSinceStartup - playingAt > 5f) droppedLate++; };
            video.Prepare();
            Debug.Log($"SE intro: preparing {video.url} (clock {video.timeUpdateMode})");
        }

        void BuildOverlay()
        {
            panel = ScriptableObject.CreateInstance<PanelSettings>();
            panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/SETheme");
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1920, 1080);
            panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            panel.match = .5f;
            panel.sortingOrder = 1000;   // above the HUD and the menu (their panel is at 0)
            document = gameObject.AddComponent<UIDocument>();
            document.panelSettings = panel;
            var root = document.rootVisualElement;
            overlay = new VisualElement { name = "se-intro", pickingMode = PickingMode.Position };   // swallows clicks meant for the menu
            Fill(overlay.style);
            overlay.style.backgroundColor = Color.black;
            root.Add(overlay);
            picture = new Image { scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            Fill(picture.style);
            overlay.Add(picture);
            hint = new Label("Press any key to skip") { pickingMode = PickingMode.Ignore };
            hint.style.position = Position.Absolute;
            hint.style.right = 44; hint.style.bottom = 34;
            hint.style.fontSize = 17;
            hint.style.letterSpacing = 1.2f;
            hint.style.color = new Color(.92f, .88f, .78f);
            hint.style.opacity = 0f;
            overlay.Add(hint);
        }

        static void Fill(IStyle s)
        {
            s.position = Position.Absolute;
            s.left = 0; s.top = 0; s.right = 0; s.bottom = 0;
        }

        void OnPrepared(VideoPlayer vp)
        {
            if (state != State.Preparing) return;
            int w = (int)Mathf.Max(16, vp.width), h = (int)Mathf.Max(16, vp.height);
            target = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { name = "SE intro" };
            target.Create();
            var was = RenderTexture.active; RenderTexture.active = target; GL.Clear(true, true, Color.black); RenderTexture.active = was;
            vp.targetTexture = target;
            picture.image = target;
            preparedAt = Time.realtimeSinceStartup;
        }

        /// <summary>Starts the picture once the boot's heaviest frames (the menu world staging) are over, so the trailer
        /// opens smoothly instead of catching up over its first second: ten frames under 50 ms, or 4 s after it was ready.</summary>
        void StartPlaying()
        {
            var vp = video;
            int w = target.width, h = target.height;
            vp.Play();
            state = State.Playing;
            playingAt = lastFrameAt = Time.realtimeSinceStartup;
            dspAt = AudioSettings.dspTime;
            // nothing of the world shows under the opaque intro: the main camera rests so the decoder has the GPU and the
            // frame time to itself, and wakes two seconds before the end (shaders warm under the last frames)
            heldCamera = Camera.main;
            if (heldCamera != null && heldCamera.enabled) heldCamera.enabled = false; else heldCamera = null;
            Debug.Log($"SE intro: playing {w}x{h} {vp.frameRate:F0} fps, {vp.length:F1} s (prepared in {preparedAt - startedAt:F2} s, started at {playingAt - startedAt:F2} s), volume {sound.volume:F2}");
        }

        void Update()
        {
            float now = Time.realtimeSinceStartup;
            if (state != State.Fading)
            {
                if (SkipPressed()) { Finish(true, "skipped"); return; }
                if (state == State.Preparing && preparedAt < 0 && now - startedAt > PrepareTimeout) { Finish(true, "not ready after " + PrepareTimeout + " s"); return; }
                if (state == State.Preparing && preparedAt >= 0)
                {
                    settled = Time.unscaledDeltaTime < .05f ? settled + 1 : 0;
                    if (settled >= 10 || now - preparedAt > 4f) StartPlaying();
                }
            }
            if (state == State.Playing)
            {
                frames++;
                picture.MarkDirtyRepaint();
                float t = now - playingAt;
                if (t > .5f) { float dt = Time.unscaledDeltaTime; if (dt > .034f) longFrames++; worstFrame = Mathf.Max(worstFrame, dt); }
                if (heldCamera != null && video.length > 0 && video.time > video.length - 2.0) WakeCamera();
                hint.style.opacity = HintAlpha * Mathf.SmoothStep(0, 1, (t - HintDelay) / HintFade);
                if (video.frame != lastFrame) { lastFrame = video.frame; lastFrameAt = now; shown++; }
                if (t > 2f && video.isPlaying)
                {
                    // the picture's clock against the sound card's: the trailer's sound is mixed on the DSP clock
                    double drift = video.time - (AudioSettings.dspTime - dspAt);
                    if (double.IsNaN(driftBase)) driftBase = drift;
                    driftMin = Math.Min(driftMin, drift - driftBase); driftMax = Math.Max(driftMax, drift - driftBase);
                    if (opts != null && opts.Has("intro-trace") && t >= nextTrace) { nextTrace = t + 2f; Debug.Log($"SE intro trace: wall {t:F2} video {video.time:F3} frame {video.frame} dsp {AudioSettings.dspTime - dspAt:F3} clock {video.clockTime:F3}"); }
                }
                else if (now - lastFrameAt > StallTimeout) { Finish(true, "stalled at frame " + lastFrame); return; }
                if (video.length > 0 && video.time >= video.length - .02 && !video.isPlaying) { Finish(false, "ended"); return; }
                Shots(t);
            }
            else if (state == State.Fading)
            {
                float k = Mathf.Clamp01((now - fadeAt) / fadeLength);
                overlay.style.opacity = 1f - Mathf.SmoothStep(0, 1, k);
                if (sound != null) sound.volume = soundFrom * (1f - Mathf.Clamp01(k * 4f));   // a skip cuts the trailer's sound within a few frames
                AudioListener.volume = listenerFrom * Mathf.Clamp01(k);
                Shots(-1);
                if (k >= 1f && current == this) { current = null; AudioListener.volume = listenerFrom; UnityEngine.Cursor.visible = cursorWas; }   // the menu is live
                if (k >= 1f && (string.IsNullOrEmpty(shotDir) || shotStep >= 4)) Destroy(gameObject);
            }
        }

        static bool SkipPressed()
        {
            if (!Application.isFocused) return false;
#if SE_INPUT_SYSTEM && ENABLE_INPUT_SYSTEM
            var k = Keyboard.current;
            // Alt / Windows held (Alt+Tab away) do not skip
            if (k != null && k.anyKey.wasPressedThisFrame && !k.altKey.isPressed && !k.leftMetaKey.isPressed && !k.rightMetaKey.isPressed) return true;
            var m = Mouse.current;
            if (m != null && (m.leftButton.wasPressedThisFrame || m.rightButton.wasPressedThisFrame || m.middleButton.wasPressedThisFrame)) return true;
            foreach (var pad in Gamepad.all)
                foreach (var c in pad.allControls)
                    if (c is ButtonControl b && b.wasPressedThisFrame) return true;
            foreach (var stick in Joystick.all)
                foreach (var c in stick.allControls)
                    if (c is ButtonControl b && b.wasPressedThisFrame) return true;
#endif
            // the legacy input manager too (both are enabled): it also sees synthesised input (remote desktop, test drivers)
            // and joystick buttons the Input System has no layout for
            try
            {
                if (UnityEngine.Input.anyKeyDown && !UnityEngine.Input.GetKey(KeyCode.LeftAlt) && !UnityEngine.Input.GetKey(KeyCode.RightAlt)
                    && !UnityEngine.Input.GetKey(KeyCode.LeftWindows) && !UnityEngine.Input.GetKey(KeyCode.RightWindows)) return true;
            }
            catch (InvalidOperationException) { }   // a player set to the Input System only
            return false;
        }

        void Finish(bool skip, string why)
        {
            if (state == State.Fading) return;
            bool wasPlaying = state == State.Playing;
            float played = wasPlaying ? Time.realtimeSinceStartup - playingAt : 0f;
            skipped = skip;
            state = State.Fading;
            fadeAt = Time.realtimeSinceStartup;
            fadeLength = skip ? SkipFade : EndFade;
            soundFrom = sound != null ? sound.volume : 0f;
            if (video != null && video.isPlaying) video.Pause();   // the last frame holds through the fade
            WakeCamera();
            hint.style.opacity = 0f;
            overlay.pickingMode = PickingMode.Ignore;
            string stats = wasPlaying ? $" after {played:F1} s (video {video.time:F1} s, {shown} video frames shown, {dropped} dropped ({droppedLate} after 5 s); {frames} game frames, {(played > 0 ? frames / played : 0):F0} fps, {longFrames} over 34 ms, worst {worstFrame * 1000:F0} ms; picture vs sound clock {driftMin * 1000:F0}..{driftMax * 1000:F0} ms)" : "";
            Debug.Log($"SE intro: {why}{stats}; to the title screen");
            var h = handoff; handoff = null;
            try { h?.Invoke(); } catch (Exception e) { Debug.LogException(e); }
        }

        void WakeCamera()
        {
            if (heldCamera != null) heldCamera.enabled = true;
            heldCamera = null;
        }

        void Shots(float t)
        {
            if (string.IsNullOrEmpty(shotDir)) return;
            string name = null;
            if (state == State.Playing && shotStep == 0 && t > .7f) name = "1_intro_playing";
            else if (state == State.Playing && shotStep == 1 && t > 3f) name = "2_skip_hint";
            else if (state == State.Fading && shotStep <= 2 && Time.realtimeSinceStartup - fadeAt > fadeLength * .45f) { shotStep = 2; name = "3_handoff"; }
            else if (state == State.Fading && shotStep == 3 && Time.realtimeSinceStartup - fadeAt > fadeLength + 1.5f) name = "4_title";
            if (name == null) return;
            Directory.CreateDirectory(shotDir);
            ScreenCapture.CaptureScreenshot(Path.Combine(shotDir, name + ".png"));
            Debug.Log("SE intro: shot " + name);
            shotStep++;
        }

        void OnDestroy()
        {
            if (current == this) current = null;
            WakeCamera();
            if (state != State.Fading) { var h = handoff; handoff = null; try { h?.Invoke(); } catch (Exception e) { Debug.LogException(e); } }
            AudioListener.volume = listenerFrom > 0 ? listenerFrom : 1f;
            UnityEngine.Cursor.visible = cursorWas;
            if (video != null) { video.Stop(); video.targetTexture = null; }
            if (picture != null) picture.image = null;
            if (target != null) { target.Release(); Destroy(target); target = null; }
            if (panel != null) Destroy(panel);
            Debug.Log("SE intro: released" + (skipped ? " (skipped)" : ""));
        }
    }
}
