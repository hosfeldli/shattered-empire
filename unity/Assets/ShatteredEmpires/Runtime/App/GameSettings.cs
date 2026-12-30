using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Player preferences that shape presentation and comfort (accessibility, camera, effects), saved
    /// in PlayerPrefs. Nothing here affects the game rules.
    /// </summary>
    public static class GameSettings
    {
        // Settings are read every frame by the HUD and camera: PlayerPrefs is read once per key, then cached
        // (a string concat plus a registry/plist lookup per read was a measurable per-frame cost).
        static readonly System.Collections.Generic.Dictionary<string, float> floats = new System.Collections.Generic.Dictionary<string, float>();
        static readonly System.Collections.Generic.Dictionary<string, bool> bools = new System.Collections.Generic.Dictionary<string, bool>();
        static float F(string k, float d) { if (!floats.TryGetValue(k, out var v)) floats[k] = v = PlayerPrefs.GetFloat("se.set." + k, d); return v; }
        static void SetF(string k, float v) { floats[k] = v; PlayerPrefs.SetFloat("se.set." + k, v); PlayerPrefs.Save(); }
        static bool B(string k, bool d) { if (!bools.TryGetValue(k, out var v)) bools[k] = v = PlayerPrefs.GetInt("se.set." + k, d ? 1 : 0) == 1; return v; }
        static void SetB(string k, bool v) { bools[k] = v; PlayerPrefs.SetInt("se.set." + k, v ? 1 : 0); PlayerPrefs.Save(); }

        /// <summary>Interface scale (0.75–1.6).</summary>
        public static float UiScale { get => F("uiScale", 1f); set => SetF("uiScale", Mathf.Clamp(value, 0.75f, 1.6f)); }
        /// <summary>Camera shake from nearby blasts.</summary>
        public static bool ScreenShake { get => B("shake", true); set => SetB("shake", value); }
        /// <summary>Reduced motion: no shake, no full-screen flashes, gentler camera glides.</summary>
        /// <summary>Trailer pass 4: the body cam's lens (corner focus, turn blur, lens dirt, film grain).</summary>
        public static bool BodyCamLens { get => B("bodycamLens", true); set => SetB("bodycamLens", value); }
        /// <summary>fb/cinecam: the battle camera's small captions ("Ashfall assaults Signal Point").</summary>
        public static bool BattleCamCaptions { get => B("battleCamCaptions", true); set => SetB("battleCamCaptions", value); }
        /// <summary>fb/cinecam: a spectated match plays its recap on its own when it ends (players start it from the summary).</summary>
        public static bool RecapAutoplay { get => B("recapAutoplay", true); set => SetB("recapAutoplay", value); }
        public static bool ReducedMotion { get => B("reducedMotion", false); set => SetB("reducedMotion", value); }
        /// <summary>How strongly weather is drawn (rain, cloud puffs, lightning flashes), 0–1.</summary>
        public static float WeatherIntensity { get => F("weather", 1f); set => SetF("weather", Mathf.Clamp01(value)); }
        /// <summary>daynight (2026-12-23): the match's light follows the server's day-night cycle; off is a fixed day.</summary>
        public static bool DayNightCycle { get => B("dayNight", true); set => SetB("dayNight", value); }
        /// <summary>Pan the camera when the mouse touches the screen edge.</summary>
        public static bool EdgePan { get => B("edgePan", true); set => SetB("edgePan", value); }
        /// <summary>Camera pan speed multiplier (0.5–2).</summary>
        public static float CameraSpeed { get => F("camSpeed", 1f); set => SetF("camSpeed", Mathf.Clamp(value, 0.5f, 2f)); }
        /// <summary>Unit and ownership markers in high contrast, with shapes as well as colour.</summary>
        public static bool HighContrastMarkers { get => B("contrast", false); set => SetB("contrast", value); }
        /// <summary>The faint ring under your and your allies' ground units (UnitRenderer.FriendlyRings; selected and hovered units always keep theirs).</summary>
        public static bool FriendlyUnitRings { get => B("friendlyRings", true); set => SetB("friendlyRings", value); }
        /// <summary>A faint, muted ring under enemy ground units (UnitRenderer.EnemyRings); off by default.</summary>
        public static bool EnemyUnitRings { get => B("enemyRings", false); set => SetB("enemyRings", value); }
        /// <summary>Open the unit command wheel automatically whenever units are selected (off: press C).</summary>
        public static bool OpenUnitWheelOnSelection { get => B("unitWheel", false); set => SetB("unitWheel", value); }
        /// <summary>
        /// Camera keys: false = Arrow keys (the default: arrows pan, orders on their natural letters), true = WASD
        /// (W/A/S/D pan, colliding orders move). Read and switched through <c>InputFacade.WasdScheme</c> /
        /// <c>InputFacade.SetWasdScheme</c>, which also migrate and re-derive the default key set.
        /// </summary>
        public static bool WasdCameraKeys { get => B("wasdKeys", false); set => SetB("wasdKeys", value); }
        /// <summary>Always show the digit labels on the defensive build bar (off: only while B arms it).</summary>

        /// <summary>
        /// Reduce UI motion: interface transitions (panel fades and slides, wheel blooms, counting numbers, the
        /// minimap zoom) become instant. Applied by <c>UiKit.ApplyMotion</c>.
        /// </summary>
        public static bool ReduceUiMotion { get => B("reduceUiMotion", false); set => SetB("reduceUiMotion", value); }
        /// <summary>Draw the weapon range of every defense in view (the minimap console toggle; selected defenses always show theirs).</summary>
        public static bool ShowDefenseRanges { get => B("defenseRanges", false); set => SetB("defenseRanges", value); }
        /// <summary>Share anonymous performance and gameplay diagnostics with the game server (ClientTelemetry, docs/TELEMETRY.md).</summary>
        public static bool ShareDiagnostics { get => B("shareDiagnostics", true); set => SetB("shareDiagnostics", value); }
        /// <summary>fb/intro (2026-12-25): play the trailer before the title screen on launch (IntroPlayer; Settings › Display).</summary>
        public static bool IntroVideo { get => B("introVideo", true); set => SetB("introVideo", value); }

        /// <summary>
        /// Team colours: 0 standard (you blue, allies teal, rivals red/orange/magenta/yellow/violet), 1 colourblind-safe
        /// (Okabe–Ito hues that stay apart under red-green and blue-yellow colour blindness). Read when the session builds
        /// its colour table (ClientSession.RebuildCivColors): it applies from the next match.
        /// </summary>
        public static int TeamColours { get => Mathf.RoundToInt(F("teamColours", 0)); set => SetF("teamColours", Mathf.Clamp(value, 0, 1)); }
        /// <summary>Play the alert sound when the under-attack banner is raised.</summary>
        public static bool AlertSounds { get => B("alertSounds", true); set => SetB("alertSounds", value); }
        /// <summary>One-time gameplay hints in the first matches (Hud.Onboarding.cs; each hint remembers it was shown).</summary>
        public static bool GameplayHints { get => B("gameplayHints", true); set => SetB("gameplayHints", value); }
        /// <summary>A quiet click when an order is acknowledged and a short buzz when one is refused (Hud.Tooltips.cs).</summary>
        public static bool OrderSounds { get => B("orderSounds", true); set => SetB("orderSounds", value); }

        /// <summary>Restore the Interface tab defaults (the interface scale and UI motion are applied by the caller).</summary>
        public static void ResetInterface()
        {
            UiScale = 1f; HighContrastMarkers = false; FriendlyUnitRings = true; EnemyUnitRings = false; OpenUnitWheelOnSelection = false; ReduceUiMotion = false; TeamColours = 0; AlertSounds = true; GameplayHints = true; OrderSounds = true;
        }

        /// <summary>Restore the Camera tab defaults.</summary>
        public static void ResetCamera()
        {
            EdgePan = true; CameraSpeed = 1f; ScreenShake = true; ReducedMotion = false;
        }

        // ------------------------------------------------------------------ graphics (Settings > Graphics)
        // A preset ("low", "medium", "high", "ultra") fills every knob below; changing one knob makes the preset "custom".
        // GameBootstrap.ApplyQuality applies the knobs to the URP asset, the camera and the renderers.
        static string S(string k, string d) => PlayerPrefs.GetString(k, d);

        /// <summary>The graphics preset: "low", "medium", "high", "ultra" or "custom" (PlayerPrefs "se.quality", as before).</summary>
        public static string GraphicsPreset { get => S("se.quality", "high"); set { PlayerPrefs.SetString("se.quality", value); PlayerPrefs.Save(); } }
        /// <summary>Sun shadows: 0 off, 1 low (1024 shadow map), 2 medium (2048), 3 high (4096).</summary>
        public static int ShadowQuality { get => Mathf.RoundToInt(F("gfx.shadows", 2)); set => SetF("gfx.shadows", Mathf.Clamp(value, 0, 3)); }
        /// <summary>How far shadows are drawn (world units, 20–250).</summary>
        public static float ShadowDistance { get => F("gfx.shadowDist", 130); set => SetF("gfx.shadowDist", Mathf.Clamp(value, 20, 250)); }
        /// <summary>Terrain detail: the distance the detailed ground mesh is used to (30–120; TerrainRenderer.LodDistance).</summary>
        public static float TerrainDetail { get => F("gfx.terrainLod", 70); set => SetF("gfx.terrainLod", Mathf.Clamp(value, 30, 120)); }
        /// <summary>Trees and groundcover per hex (0.25–1.5; TerrainRenderer.TreeDensity).</summary>
        public static float VegetationDensity { get => F("gfx.treeDensity", 1); set => SetF("gfx.treeDensity", Mathf.Clamp(value, .25f, 1.5f)); }
        /// <summary>How far trees are drawn in full (250–450; TerrainRenderer.TreeDistance).</summary>
        public static float VegetationDistance { get => F("gfx.treeDist", 380); set => SetF("gfx.treeDist", Mathf.Clamp(value, 250, 450)); }
        /// <summary>Explosions, smoke, debris and particles (0.25–1.25; EffectsRenderer.Intensity).</summary>
        public static float EffectsQuality { get => F("gfx.fx", 1); set => SetF("gfx.fx", Mathf.Clamp(value, .25f, 1.25f)); }
        /// <summary>Draw the high cloud deck of the weather systems (WeatherPresenter).</summary>
        public static bool CloudDeck { get => B("gfx.clouds", true); set => SetB("gfx.clouds", value); }
        /// <summary>Internal render resolution (0.5–1.25 of the screen; URP renderScale).</summary>
        public static float RenderScale { get => F("gfx.renderScale", 1); set => SetF("gfx.renderScale", Mathf.Clamp(value, .5f, 1.25f)); }
        /// <summary>Anti-aliasing: "off", "fxaa", "smaa", "msaa2", "msaa4" (the MSAA modes keep SMAA on top, as before).</summary>
        public static string AntiAliasing { get => S("se.set.gfx.aa", "msaa4"); set { PlayerPrefs.SetString("se.set.gfx.aa", value); PlayerPrefs.Save(); } }
        /// <summary>Post-processing (tone mapping, bloom, colour grading, vignette).</summary>
        public static bool PostProcessing { get => B("gfx.post", true); set => SetB("gfx.post", value); }
        /// <summary>Distance up to which units are drawn as detailed models (8–40; UnitRenderer.OperationalDistance).</summary>
        public static float UnitDetail { get => F("gfx.unitLod", 24); set => SetF("gfx.unitLod", Mathf.Clamp(value, 8, 40)); }
        /// <summary>
        /// Screen-space ambient occlusion (contact shade where buildings, vehicles and men meet the ground): 0 off,
        /// 1 on (half resolution, 4 samples), 2 high (full resolution, 8 samples). Players from before this knob get
        /// their preset's value (off on Low and Medium).
        /// </summary>
        public static int AmbientOcclusion { get => Mathf.RoundToInt(F("gfx.ao", PresetDefault(0, 0, 1, 2))); set => SetF("gfx.ao", Mathf.Clamp(value, 0, 2)); }
        /// <summary>Soft focus on the far background in the low battlefield view (close zoom only).</summary>
        public static bool DepthOfField { get => B("gfx.dof", PresetDefault(0, 0, 1, 1) > 0); set => SetB("gfx.dof", value); }
        static float PresetDefault(float low, float medium, float high, float ultra) => GraphicsPreset switch { "low" => low, "medium" => medium, "ultra" => ultra, _ => high };

        /// <summary>
        /// Large battle detail (scale phase 2), 0 low .. 3 ultra: how far from the camera squads are drawn man for man and
        /// vehicles in full detail, how many figures stand for a distant squad and how far units cast shadows
        /// (UnitRenderer.ApplyBattleDetail). Ultra keeps every unit in view at full detail, as before. Until saved it
        /// follows the preset (players from before the knob keep their preset's look).
        /// </summary>
        public static int BattleDetail { get => Mathf.RoundToInt(F("gfx.battle", PresetBattleDetail(GraphicsPreset))); set => SetF("gfx.battle", Mathf.Clamp(value, 0, 3)); }
        static int PresetBattleDetail(string preset) => preset == "low" ? 0 : preset == "medium" ? 1 : preset == "ultra" ? 3 : 2;
        /// <summary>fb/grassgpu: blade density of the GPU grass field (0.25–1.5; Rendering/GrassField.cs), a cost bound by the
        /// screen area the grass covers. Until saved it follows the preset (low .5, medium .75, high 1, ultra 1.25).</summary>
        public static float GrassDensity { get => F("gfx.grass", PresetDefault(.5f, .75f, 1f, 1.25f)); set => SetF("gfx.grass", Mathf.Clamp(value, .25f, 1.5f)); }
        /// <summary>Wait for the display's refresh (vertical sync).</summary>
        public static bool VSync { get => B("gfx.vsync", true); set => SetB("gfx.vsync", value); }
        /// <summary>Frame rate limit without vsync (0: unlimited).</summary>
        public static int FrameCap { get => Mathf.RoundToInt(F("gfx.frameCap", 0)); set => SetF("gfx.frameCap", Mathf.Max(0, value)); }

        /// <summary>Fill every graphics knob from a preset (unknown: "high"); vsync and the frame cap are left as they are.</summary>
        public static void ApplyGraphicsPreset(string preset)
        {
            switch (preset)
            {
                case "low": SetGraphics(1, 45, 45, .5f, 310, .5f, false, .85f, "smaa", true, 12, 0, false); break;
                case "medium": SetGraphics(2, 80, 60, .75f, 340, .75f, true, 1f, "msaa2", true, 18, 0, false); break;
                case "ultra": SetGraphics(3, 200, 100, 1.25f, 420, 1.2f, true, 1f, "msaa4", true, 31, 2, true); break;
                default: preset = "high"; SetGraphics(2, 130, 70, 1f, 380, 1f, true, 1f, "msaa4", true, 24, 1, true); break;
            }
            GraphicsPreset = preset;
            BattleDetail = PresetBattleDetail(preset);   // scale phase 2
            GrassDensity = PresetDefault(.5f, .75f, 1f, 1.25f);   // fb/grassgpu
        }

        static void SetGraphics(int shadows, float shadowDist, float terrainLod, float trees, float treeDist, float fx, bool clouds, float scale, string aa, bool post, float unitLod, int ao, bool dof)
        {
            ShadowQuality = shadows; ShadowDistance = shadowDist; TerrainDetail = terrainLod; VegetationDensity = trees; VegetationDistance = treeDist;
            EffectsQuality = fx; CloudDeck = clouds; RenderScale = scale; AntiAliasing = aa; PostProcessing = post; UnitDetail = unitLod;
            AmbientOcclusion = ao; DepthOfField = dof;
        }

        /// <summary>False until a knob was saved (players from before the knobs only have a preset: it is filled in on first use).</summary>
        public static bool HasGraphicsKnobs => PlayerPrefs.HasKey("se.set.gfx.aa");

        public static float ShakeScale => ReducedMotion || !ScreenShake ? 0f : 1f;
        public static float FlashScale => ReducedMotion ? 0.15f : 1f;
    }
}
