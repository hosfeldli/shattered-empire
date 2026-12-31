using System.Collections.Generic;
using System;
using System.Diagnostics;
using System.Text;
using Newtonsoft.Json.Linq;
using SE.Core.Diagnostics;
using SE.Core.Protocol;
using SE.Core.Stress;
using SE.Net;
using SE.Runtime.Audio;
using SE.Runtime.Battlefields;
using SE.Runtime.CameraControl;
using SE.Runtime.Cities;
using SE.Runtime.Effects;
using SE.Runtime.Input;
using SE.Runtime.Landscape;
using SE.Runtime.Military;
using SE.Runtime.Rendering;
using SE.Runtime.Session;
using SE.Runtime.Social;
using SE.Runtime.UI;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UIElements;
using Debug = UnityEngine.Debug;

namespace SE.Runtime.App
{
    /// <summary>
    /// The client's single entry point and frame loop. Order each frame: network (bounded apply, acks
    /// first) → playback clock → camera and input → effects and sound from combat events → incremental
    /// world rebuilds (jobs) → instance buffers → draw calls → interface. No per-object Update anywhere.
    /// </summary>
    public sealed partial class GameBootstrap : MonoBehaviour, IGameActions
    {
        enum Phase { Menu, Connecting, Playing, Stress }

        LaunchOptions opts;
        static readonly int Soldier2Id = Shader.PropertyToID("_SE_Soldier2");   // trailer pass 4 (InstancedLit)
        static readonly int MireWetId = Shader.PropertyToID("_SE_MireWet"), SmokeLightId = Shader.PropertyToID("_SE_SmokeLight"), TacticalId = Shader.PropertyToID("_SE_Tactical");   // trailer pass 4 (MireSlick, MireCreature)
        Phase phase = Phase.Menu;
        ClientSession session;
        GameConnection net;
        TerrainRenderer terrain;
        FogField fog;
        Shroud shroud;
        GroundField ground;
        ReliefField relief;   // fb/terrainlook: the lie of the land for the terrain shading
        CityRenderer city;
        WarzoneRenderer warzone;
        UnitRenderer units;
        EffectsRenderer fx;
        Wildlife wildlife;
        Atmosphere atmosphere;
        WeatherPresenter weather;   // regional clouds, storm shade, lightning, thunder, storm notices (WEATHER_VISUALS.md)
        int weatherMinimapRev = -1;
        AudioDirector audioDirector;
        RtsCamera rts;
        Commander commander;
        Hud hud;
        UIDocument uiDocument;
        readonly WrapImages images = new WrapImages();
        readonly PerfRecorder perf = new PerfRecorder();
        readonly FrameStats recent = new FrameStats();
        Light sun;
        readonly Stopwatch clock = Stopwatch.StartNew();
        double Now => clock.Elapsed.TotalSeconds;
        float time;
        string serverUrl = LaunchOptions.PublicServer, playerName = "Commander";
        string pendingMode;
        bool showDiag, hideUi;
        int ruinRev = -1, buildingRev = -1;
        readonly HashSet<int> buildingTiles = new HashSet<int>();

        // benchmarks
        StressScenario stress;
        CameraTour tour;
        float stressSeconds;
        string perfOut;
        string battleKey;
        JArray battleUnits;
        int arena = -1;
        float[] perfZooms;
        float perfSeconds;
        bool perfRunning;
        float probeAt;
        string shotSegment = "";
        float shotAt;
        double stallNet, stallPresent, stallTerrain, stallCity, stallUnits, lastBootMs;
        int stallMsgs, gcLast, gc1Last;
        static double Ms(long since) => (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;

        // ------------------------------------------------------------------ IGameActions
        public string Server { get => serverUrl; set => serverUrl = value; }
        public string PlayerName { get => playerName; set => playerName = value; }
        public AudioDirector Audio => audioDirector;
        public bool CanInvite => (phase == Phase.Playing || phase == Phase.Connecting) && !string.IsNullOrEmpty(net?.SessionMatch) && SocialPlatform.Current.Available;
        public void InviteFriends()
        {
            var sp = SocialPlatform.Current;
            if (sp.Lobby != null) sp.InviteFriends();
            else sp.InviteFriends(net?.SessionMatch, "");
        }
        public ISocialPlatform Social => SocialPlatform.Current;
        public bool CanPause => phase == Phase.Playing && session.Welcome != null && session.Welcome.CanPause && !session.Spectator;
        public void SetPaused(bool on)
        {
            if (net == null || on && !CanPause) return;
            net.Command(new JObject { ["c"] = "pause", ["on"] = on });
        }
        /// <summary>Host in the match lobby: start now (open human seats become AI).</summary>
        public void StartLobbyMatch() => net?.Send(LobbyMessages.Start());
        /// <summary>A lobby edit (seat, team, AI seats, format, map); the server answers with a fresh 'room'.</summary>
        public void SendLobby(JObject message) { if (message != null) net?.Send(message); }
        public void SetLobbyReady(bool ready)
        {
            net?.Send(LobbyMessages.Ready(ready));
            SocialPlatform.Current.SetReady(ready);
        }
        /// <summary>Leave the match lobby: tell the server (a guest frees the seat, the host closes it), drop the connection, leave the Steam lobby.</summary>
        public void LeaveLobby()
        {
            var old = net;
            net = null;
            if (old != null)
            {
                old.Send(LobbyMessages.Leave());
                StartCoroutine(DisposeLater(old));   // let the 'leave' reach the server first
            }
            SocialPlatform.Current.LeaveLobby();
            ShowMenu("", false);
        }

        static System.Collections.IEnumerator DisposeLater(GameConnection connection)
        {
            yield return new WaitForSecondsRealtime(0.6f);
            connection.Dispose();
        }

        /// <summary>The main menu view (built by the Hud); null without an interface.</summary>
        MainMenuView MenuView => uiDocument != null ? uiDocument.rootVisualElement?.Q<MainMenuView>() : null;
        public void Quit() => Application.Quit();
        public void FocusTile(int tile, float distance) => rts.FocusTile(tile, distance);

        // ------------------------------------------------------------------ start-up
        void Awake()
        {
            opts = LaunchOptions.FromCommandLine();
            PrepareReleaseShots();   // GameBootstrap.ReleaseShots.cs (-release-shots)
            PrepareFeedbackShots();   // GameBootstrap.FeedbackShots.cs (-fb-shots, perf lane 2026-12-19)
            PrepareAudioProbe();      // GameBootstrap.AudioProbe.cs (-audio-probe, blightaudio 2026-12-20)
            PrepareCineShots();       // GameBootstrap.CineShots.cs (-cine-shots, fb/cinecam 2026-12-28)
            PrepareMusicShots();      // GameBootstrap.MusicShots.cs (-music-shots, fb/music 2026-12-28)
            PerfFlags.Parse(opts.Get("perf-legacy"));
            PerfFlags.ParseOff(opts.Get("perf-off"));   // 2026-12-19: feature switches for bisecting frame cost
            // Review/benchmark launches can explicitly choose a small window. Ordinary
            // desktop startup always fills the current display without an exclusive mode switch.
            if (!Application.isEditor && !opts.Has("screen-fullscreen") && !opts.Has("review") && !opts.Has("perf"))
                Screen.SetResolution(Display.main.systemWidth, Display.main.systemHeight, FullScreenMode.FullScreenWindow);
            Application.runInBackground = true;
            bool bench = opts.Has("perf") || opts.Get("mode") == "stress";
            QualitySettings.vSyncCount = opts.Int("vsync", bench ? 0 : 1);
            Application.targetFrameRate = QualitySettings.vSyncCount == 0 ? 1000 : -1;
            var cam = Camera.main;
            if (cam == null) cam = new GameObject("Main Camera") { tag = "MainCamera" }.AddComponent<Camera>();
            if (cam.GetComponent<UniversalAdditionalCameraData>() == null) cam.gameObject.AddComponent<UniversalAdditionalCameraData>();
            cam.fieldOfView = 40f;
            sun = FindFirstObjectByType<Light>();
            if (sun == null) sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.transform.rotation = Quaternion.Euler(47f, -32f, 0f);
            sun.shadows = LightShadows.Soft;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            GraphicsSettings.lightsUseLinearIntensity = true;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;

            RenderResources.Load();
            session = new ClientSession();
            terrain = new TerrainRenderer(session.World);
            fog = new FogField();
            shroud = new Shroud();
            ground = new GroundField();
            relief = new ReliefField();
            city = new CityRenderer(session.World, session.Structures) { CivColor = session.CivColor };   // a method group, so TeamPalette can find the session
            city.GateUnits = session.Units; city.GateFriends = session.SameSide;   // fb/unitexit: the wall gates open for friendly units (CityRenderer.Gates.cs)
            warzone = new WarzoneRenderer(session.World)
            {
                DefenceAt = t => buildingByTile.TryGetValue(t, out var b) && IsDefence(b.type) ? b.type : null,
                BuildingOwnerAt = t => buildingByTile.TryGetValue(t, out var b) ? b.owner : -1,
            };
            units = new UnitRenderer();
            units.InTrench = t => warzone.HasTrench(t);
            units.IsHostile = owner => session.IsHostile(owner);   // enemy role glyphs (J)
            units.IsOwn = owner => owner == session.CivId;   // 0.8.1 friendly rings: yours vs allies
            units.Trees = terrain;   // men step round tree trunks (motion pass 3, UnitRenderer.Formation.cs)
            fx = new EffectsRenderer();
            if (opts.Float("fx-clock", 0f) > 0f) fx.StartClock(opts.Float("fx-clock", 0f));   // fb/treepass: captures late in a match
            units.BurningBody = fx.BurningMan;   // fb/firelook: the flames on a man dying burning (UnitRenderer.BurnDeath.cs)
            wildlife = new Wildlife();
            fx.Blast += wildlife.Disturb;
            fx.Blast += SE.Runtime.Rendering.TreeInteraction.Blast;   // fb/treelook: trees lean from the shock front
            atmosphere = new Atmosphere(cam, sun);
            weather = new WeatherPresenter();
            atmosphere.RegionalWeather = true;
            weather.Notice += (text, level, tile) => session.LocalNote(text, level, tile);
            Hud.StormAt = weather.StormAtTile; Hud.StormInfo = weather.SystemInfo;
            rts = new RtsCamera(cam);
            rts.Bind(session.World);
            commander = new Commander(session, rts, units);
            InitBodyCam();   // body cam (GameBootstrap.BodyCam.cs)
            InitBattleCam();   // fb/cinecam: the battle camera and the match recap (GameBootstrap.BattleCam.cs, .Recap.cs)
            session.BeforeGeometryChange = terrain.CompleteAll;
            session.GeometryBusy = terrain.PollBusy;
            session.Welcomed += OnWelcomed;
            session.Other += OnOther;
            if (!bench) { audioDirector = new AudioDirector(cam); audioDirector.NearestEffectFire = focus => fx?.NearestFire(focus, 6f); audioDirector.Hostile = o => session != null && session.IsHostile(o); }   // fb/music: hostile troops in view   // world: crackle near effect fires
            if (audioDirector != null) atmosphere.Thunder += delay => audioDirector.Play("thunder", new float3(rts.Focus.x, 4, rts.Focus.z), 0.8f, 30f, 3, rts.Distance, delay);
            if (audioDirector != null) weather.Strike += (at, delay, loudness) => audioDirector.Thunder(at, delay, loudness, rts.Distance);
            if (!opts.Has("no-ui")) BuildInterface();
            ApplyQuality(opts.Get("quality", PlayerPrefs.GetString("se.quality", "high")));
            serverUrl = LaunchOptions.ResolveServer(opts.Has("server") ? opts.Get("server") : PlayerPrefs.GetString("se.server", LaunchOptions.PublicServer),
                opts.Has("server") || Application.isEditor || Debug.isDebugBuild);
            playerName = opts.Get("name", PlayerPrefs.GetString("se.name", "Commander"));
        }

        void BuildInterface()
        {
            var go = new GameObject("SE Interface");
            uiDocument = go.AddComponent<UIDocument>();
            var ps = ScriptableObject.CreateInstance<PanelSettings>();
            ps.themeStyleSheet = Resources.Load<ThemeStyleSheet>("UI/SETheme");
            ps.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            ps.referenceResolution = new Vector2Int(1920, 1080);
            ps.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            ps.match = 0.5f;
            ps.scale = GameSettings.UiScale;
            uiDocument.panelSettings = ps;
            hud = new Hud(uiDocument.rootVisualElement, session, commander, units, this);
            Hud.UnitFuel = id => session.Units.TryGet(id, out var air) ? air.Fuel : -1;   // aircraft fuel 0-255 on the hover card (D)
            // squads draw exactly the living men the server sends (unit extra[8]); -1 falls back to the hp estimate
            units.MenOf = id => session.Units.TryGet(id, out var squad) && squad.Motion.Present ? squad.Motion.Men : -1;
            hud.TileScreen = tile =>
            {
                var g = session.World.Grid;
                float x = g.NearX(g.CenterX(tile), rts.Focus.x), z = g.CenterZ(tile);
                return rts.ToScreen(new Vector3(x, session.World.GroundHeight(x, z), z));
            };
            hud.CameraFocus = () => rts.Focus;
            hud.Map.FocusMap = (x, z) => { int t = session.World.Grid.TileAt(x, z); if (t >= 0) rts.FocusTile(t, rts.Distance); };
            // both arrays are reused: the minimap asks every frame
            var corners = new Vector2[4];
            var screen = new Vector2[4];
            hud.Map.ViewCorners = () =>
            {
                // where the screen's corners meet the ground (a little inside the top edge, which may see sky)
                screen[0] = new Vector2(0, 0); screen[1] = new Vector2(Screen.width, 0);
                screen[2] = new Vector2(Screen.width, Screen.height * 0.92f); screen[3] = new Vector2(0, Screen.height * 0.92f);
                for (int k = 0; k < 4; k++)
                {
                    if (!rts.TryGround(screen[k], out var gp)) return null;
                    corners[k] = new Vector2(gp.x, gp.z);
                }
                return corners;
            };
        }

        void Start()
        {
            var mode = opts.Get("mode");
            if (mode == "stress") StartStress();
            else if (mode != "") StartMatch(mode, opts.Get("match"));
            else
            {
                // fb/intro: the trailer covers the screen while the menu world and the title screen build behind it; the
                // title music waits for the handoff (IntroPlayer decides, and logs, when it does not play)
                if (hud != null && IntroPlayer.TryStart(opts, OnIntroHandoff) != null && audioDirector != null) audioDirector.ScoreHeld = true;
                ShowMenu("");
            }
            if (opts.Has("audio-probe")) StartCoroutine(AudioProbe());
            if (opts.Has("music-shots")) StartCoroutine(MusicShots());   // fb/music
            if (opts.Has("mix-rec")) StartCoroutine(MixRec());   // rc check: the whole session's mix to a WAV (GameBootstrap.MusicShots.cs)
            CrashReportStart();   // automatic crash reports (GameBootstrap.CrashReport.cs)
            // a Steam invite accepted, "Join Game" in the friends list, or +connect_lobby: join that match
            SocialPlatform.Current.JoinRequested += code =>
            {
                if (string.IsNullOrEmpty(code) || phase == Phase.Stress) return;
                if (net != null && net.SessionMatch == code && phase != Phase.Menu) return;   // already there
                var j = SocialPlatform.Current.LastJoin;
                if (j != null && !string.IsNullOrEmpty(j.Server))
                    serverUrl = LaunchOptions.ResolveServer(j.Server, opts.Has("server") || Application.isEditor || Debug.isDebugBuild);
                if (phase == Phase.Connecting && net != null)
                {
                    // waiting in another match lobby: free that seat first
                    var old = net;
                    net = null;
                    old.Send(LobbyMessages.Leave());
                    StartCoroutine(DisposeLater(old));
                }
                StartMatch("join", code);
            };
        }

        void OnIntroHandoff()
        {
            if (audioDirector != null) audioDirector.ScoreHeld = false;
            if (phase == Phase.Menu) hud?.ReplayMenuEntrance();
        }

        public void ApplyUiScale(float scale)
        {
            if (uiDocument != null && uiDocument.panelSettings != null) uiDocument.panelSettings.scale = Mathf.Clamp(scale, 0.75f, 1.6f);
        }

        /// <summary>
        /// Applies the graphics settings (GameSettings graphics knobs). A preset name ("low", "medium", "high", "ultra")
        /// first fills every knob from that preset; "custom" (or any other value) re-applies the saved knobs as they are.
        /// </summary>
        public void ApplyQuality(string preset)
        {
            if (preset == "low" || preset == "medium" || preset == "high" || preset == "ultra") GameSettings.ApplyGraphicsPreset(preset);
            else if (!GameSettings.HasGraphicsKnobs) GameSettings.ApplyGraphicsPreset("high");
            else if (preset == "custom") GameSettings.GraphicsPreset = "custom";   // other values (vsync changes) just re-apply
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            string aa = GameSettings.AntiAliasing;
            if (urp)
            {
                int shadows = GameSettings.ShadowQuality;
                if (shadows > 0) urp.mainLightShadowmapResolution = shadows == 1 ? 1024 : shadows == 2 ? 2048 : 4096;
                urp.shadowDistance = GameSettings.ShadowDistance;
                // client phase 3: 4 cascades on the 4096 shadow tier (Ultra), 2 otherwise; the splits follow the telephoto
                // offset (Atmosphere.FollowCascadeSplits), so the near cascades cover visible ground
                urp.shadowCascadeCount = shadows >= 3 && !PerfFlags.LegacyCascades ? 4 : 2;
                urp.msaaSampleCount = aa == "msaa4" ? 4 : aa == "msaa2" ? 2 : 1;
                urp.renderScale = GameSettings.RenderScale;
            }
            if (sun != null) sun.shadows = GameSettings.ShadowQuality > 0 ? LightShadows.Soft : LightShadows.None;
            var camData = rts?.Cam != null ? rts.Cam.GetUniversalAdditionalCameraData() : null;
            if (camData != null)
            {
                camData.antialiasing = aa == "off" ? AntialiasingMode.None : aa == "fxaa" ? AntialiasingMode.FastApproximateAntialiasing : AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                camData.renderPostProcessing = GameSettings.PostProcessing;
            }
            atmosphere?.ApplyQuality(GameSettings.AmbientOcclusion, GameSettings.PostProcessing && GameSettings.DepthOfField, GameSettings.ShadowQuality);
            terrain.TreeDensity = GameSettings.VegetationDensity; terrain.TreeDistance = GameSettings.VegetationDistance; terrain.LodDistance = GameSettings.TerrainDetail;
            ApplyGrassQuality();   // fb/grassgpu (GameBootstrap.GrassField.cs)
            fx.Intensity = GameSettings.EffectsQuality;
            units.OperationalDistance = GameSettings.UnitDetail;
            units.ApplyBattleDetail(opts.Has("battle-detail") ? Mathf.Clamp(opts.Int("battle-detail", GameSettings.BattleDetail), 0, 3) : GameSettings.BattleDetail);   // scale phase 2
            // launch options (-vsync, benchmarks) keep their own timing
            if (!(opts.Has("vsync") || opts.Has("perf") || opts.Get("mode") == "stress"))
            {
                QualitySettings.vSyncCount = GameSettings.VSync ? 1 : 0;
                Application.targetFrameRate = GameSettings.VSync ? -1 : GameSettings.FrameCap > 0 ? GameSettings.FrameCap : 1000;
            }
            terrain.MarkAllDirty();
        }

        // ------------------------------------------------------------------ menu with a living world behind it
        void ShowMenu(string status, bool rootPage = true)
        {
            ResetBodyCam();
            ResetBattleCam();
            EndMatchAudio();   // the last match's sound stops here (GameBootstrap.Horde.cs; blightaudio 2026-12-20)
            audioDirector?.MenuScore(true);
            // back from a match or a lobby: leave the Steam lobby too (never on the first menu, where an
            // accepted invite may be joining one right now)
            if (net != null || phase == Phase.Playing || phase == Phase.Connecting) SocialPlatform.Current.LeaveLobby();
            if (rootPage) MenuView?.ResetToRoot();
            phase = Phase.Menu;
            rts.Cam.orthographic = false; rts.Telephoto = false;
            net?.Dispose(); net = null;
            stress = null; perfRunning = false;
            var gen = StressWorld.Generate(80, 3, bounded: true);
            session.ApplyWelcome(new WelcomeMessage { W = 80, H = 80, Wrap = false, CivId = 0, Seed = 3, Match = "menu", Civs = new[] { new CivInfo { Id = 0, Name = "Reclamation Command", Color = 0x8a9276 } } });
            session.World.ActionLandscape = true;
            city.ActionRts = false;
            city.SetObjectives(Array.Empty<ObjectiveSite>());
            session.ApplyGeo(gen.Geo);
            for (int i = 0; i < session.World.Visible.Length; i++) session.World.Visible[i] = 0xff;
            session.World.ApplyVisibility(session.World.Visible);
            fog.Enabled = false;
            rts.UserControl = false;
            rts.PitchOverride = 34f;
            StageMenuWorld();
            hud?.ShowMenu(true, status);
        }

        // ------------------------------------------------------------------ matches
        public void StartMatch(string mode, string match)
        {
            if (string.IsNullOrEmpty(mode)) { ShowMenu(""); return; }
            IntroPlayer.SkipNow("a match is starting");   // fb/intro: a Steam invite accepted during the intro
            EndMatchAudio();   // a new match starts from silence, whatever the last one was (GameBootstrap.Horde.cs)
            audioDirector?.MenuScore(false);
            serverUrl = LaunchOptions.ResolveServer(serverUrl, opts.Has("server") || Application.isEditor || Debug.isDebugBuild);
            if (!opts.Has("review"))
            { PlayerPrefs.SetString("se.server", serverUrl); PlayerPrefs.SetString("se.name", playerName); PlayerPrefs.Save(); }
            net?.Dispose();
            net = new GameConnection(() => Now);
            session.Attach(net);
            pendingMode = mode;
            phase = Phase.Connecting;
            fog.Enabled = true;
            rts.PitchOverride = -1f;
            hud?.ShowMenu(false, null);
            hud?.ShowLoading(0);
            battleKey = opts.Get("battle", mode == "sandbox" ? "mixed" : "");
            perfZooms = opts.Floats("perf-zooms", 14f, 40f);
            perfSeconds = opts.Float("perf", 0);
            perfOut = opts.Get("perf-out");
            arena = -1;
            if (mode == "rejoin")
            {
                net.SessionMatch = PlayerPrefs.GetString("se.match", "");
                net.SessionToken = PlayerPrefs.GetString("se.token", "");
                if (net.SessionMatch == "") { ShowMenu("No earlier match to return to."); return; }
            }
            else if (mode == "join" || mode == "spectate")
                net.Send(new JObject { ["t"] = mode, ["match"] = match, ["name"] = playerName });
            else
            {
                string ruleset = opts.Get("ruleset", "action-v2");
                var msg = new JObject { ["t"] = "create", ["mode"] = mode, ["name"] = playerName, ["ruleset"] = ruleset, ["ais"] = mode == "observe" ? 4 : mode == "pvp" ? 0 : 1 };
                if (mode == "pvp")
                {
                    msg["teamSize"] = pendingTeamSize;
                    msg["humans"] = pendingTeamSize * 2;
                    if (!string.IsNullOrEmpty(pendingFormat)) { msg["format"] = pendingFormat; msg["humans"] = MapPreview.Seats(pendingFormat); }
                    // this client's lobby starts when everyone is ready (or the host presses Start), not when the last seat fills
                    msg["waitForReady"] = true;
                    // listed in the in-game lobby browser (and publicly on Steam) when the host chose Public
                    msg["public"] = PlayerPrefs.GetInt("se.lobby.public", 0) == 1;
                    if (pendingMap != "random") msg["map"] = pendingMap;
                    pendingTeamSize = 1; pendingMap = "random"; pendingFormat = null;
                }
                if (opts.Has("seed")) msg["seed"] = opts.Int("seed", 0);
                if (opts.Has("map")) msg["mapSize"] = opts.Get("map");
                if (opts.Has("objective")) msg["objective"] = opts.Get("objective");
                if (opts.Has("wrap")) msg["wrap"] = true;
                // shoreline 2026-12-22: -biome temperate|autumn|boreal|... picks a random map's look (the reference views per biome)
                if (opts.Has("biome")) msg["mapGen"] = new JObject { ["biome"] = opts.Get("biome") };
                // mapbiome 2026-12-23 (captures): -map-id <catalog id> plays an authored map; -look-biome / -look-season override its look
                if (opts.Has("map-id")) msg["map"] = opts.Get("map-id");
                if (opts.Has("look-biome") || opts.Has("look-season"))
                {
                    var look = new JObject();
                    if (opts.Has("look-biome")) look["biome"] = opts.Get("look-biome");
                    if (opts.Has("look-season")) look["season"] = opts.Get("look-season");
                    msg["look"] = look;
                }
                // the New Campaign screen's choices (server options: style, mapSize, ais, difficulty, seed); Watch AI
                // Match sends the same setup with every seat an AI (no seat of yours: AI entry i is seat i)
                if (pendingCampaign != null && (mode == "ai" || mode == "observe"))
                {
                    var c = pendingCampaign;
                    bool watch = mode == "observe";
                    msg["style"] = c.Style; msg["mapSize"] = c.MapSize; msg["ais"] = c.Rivals; msg["difficulty"] = "adaptive";   // 2026-12-19: the server accepts only "adaptive"
                    msg["objective"] = c.Objective; msg["wrap"] = c.Wrap; msg["tutorial"] = c.Tutorial;
                    if (!string.IsNullOrEmpty(c.StartRes)) msg["startRes"] = c.StartRes;
                    if (!string.IsNullOrEmpty(c.Map) && c.Map != "random") msg["map"] = c.Map;
                    if (c.Map == "custom" && c.Sketch != null) msg["sketch"] = c.Sketch;   // the map builder's sketch
                    if ((string.IsNullOrEmpty(c.Map) || c.Map == "random") && c.MapGen != null && c.MapGen.Count > 0) msg["mapGen"] = c.MapGen;   // random-map generation options (MainMenu.Generation.cs)
                    if (c.Look != null && c.Look.Count > 0) msg["look"] = c.Look;   // mapbiome: any map's biome / season look (MainMenu.Look.cs)
                    if (int.TryParse(c.Seed, out int s)) msg["seed"] = s;
                    msg["title"] = c.Tutorial ? "Tutorial" : $"{playerName} · {c.Style}";
                    // New Skirmish: a format (teams or free-for-all) and each AI's difficulty and personality, in seat order
                    if (!string.IsNullOrEmpty(c.Format) && !c.Tutorial)
                    {
                        msg["format"] = c.Format;
                        msg["ais"] = watch ? MapPreview.Seats(c.Format) : Mathf.Max(1, MapPreview.Seats(c.Format) - 1);
                        msg["title"] = $"{playerName} · {MapPreview.FormatLabel(c.Format)}";
                    }
                    if (watch)
                    {
                        msg.Remove("title");   // the server names an exhibition by its nations
                        msg["speed"] = c.Speed;
                        msg["fog"] = c.ObserverFog;
                    }
                    if (c.Ais != null && c.Ais.Count > 0 && !c.Tutorial)
                    {
                        var rivals = new JArray();
                        foreach (var ai in c.Ais)
                        {
                            var rv = new JObject { ["difficulty"] = "adaptive" };   // whatever an older saved setup held
                            if (!string.IsNullOrEmpty(ai.Personality) && ai.Personality != "random") rv["personality"] = ai.Personality;
                            rivals.Add(rv);
                        }
                        msg["rivals"] = rivals;
                        // seats left empty (uneven sides, on a random world or a catalog map): seat i + 1 for AI entry i
                        var closed = new JArray();
                        for (int i = 0; i < c.Ais.Count; i++) if (c.Ais[i].Closed) closed.Add(watch ? i : i + 1);
                        if (closed.Count > 0) msg["closed"] = closed;
                    }
                    // Ticket 4: custom match rules and each seat's resource multiplier (server matchRules.js; validated there)
                    var rules = c.Rules?.ToJson() ?? new JObject();
                    if (!c.Tutorial)
                    {
                        var income = new JArray();
                        bool custom = false;
                        if (!watch) { income.Add(c.PlayerIncome); custom |= !Mathf.Approximately(c.PlayerIncome, 1f); }
                        if (c.Ais != null) foreach (var ai in c.Ais) { income.Add(ai.Income); custom |= !Mathf.Approximately(ai.Income, 1f); }
                        if (custom) rules["income"] = income;
                    }
                    if (rules.Count > 0) msg["rules"] = rules;
                }
                pendingCampaign = null;
                if (opts.Has("perf") || opts.Has("bench"))
                    msg["rivals"] = new JArray(new JObject { ["personality"] = "warlord" }, new JObject { ["personality"] = "merchant" }, new JObject { ["personality"] = "builder" });
                var connection = net;
                connection.Ready += () =>
                {
                    if (connection != net || connection.SessionMatch != null) return;
                    if (ruleset == "action-v2" && (Array.IndexOf(connection.Capabilities, "action-rts") < 0 || Array.IndexOf(connection.Capabilities, "ring-cities-v1") < 0))
                    {
                        hud?.ShowMenu(true, "This server needs the ring-city RTS update. Restart your local server or select an updated server in Multiplayer.");
                        return;
                    }
                    connection.Send(msg);
                };
            }
            net.Connect(serverUrl);
        }

        // Startup markers (IL2CPP step, 2026-12-23): one log line at the first frame and one at the first frame with a world on
        // screen (the menu world, or a match's), in seconds since the engine started. tools/startup-time.mjs times them from
        // the process launch, so Mono and IL2CPP players can be compared.
        bool startupFirstLogged, startupWorldLogged;
        void LogStartup()
        {
            if (startupWorldLogged) return;
            if (!startupFirstLogged) { startupFirstLogged = true; Debug.Log($"SE startup: first frame at {Time.realtimeSinceStartupAsDouble:F2} s"); }
            if (session.Ready) { startupWorldLogged = true; Debug.Log($"SE startup: world ready ({phase}) at {Time.realtimeSinceStartupAsDouble:F2} s"); }
        }

        void OnWelcomed()
        {
            if (phase == Phase.Connecting) phase = Phase.Playing;
            if (session.Rejoined && phase == Phase.Playing)
            {
                // a reconnect: everything stays on screen, the selection and orders in progress included
                commander.Say("Reconnected", true, time);
                hud?.ShowLoading(-1);   // a reconnect started from StartMatch shows the loading card: close it
                return;
            }
            terrain.SetSeed(session.Welcome.Seed);
            // Ticket 4: a custom map's tree season and height (server defs.MAP_STYLE; summer, standard height elsewhere)
            var mapStyle = session.Welcome.Defs?["MAP_STYLE"];
            string season = opts.Get("season", ProtocolDecoder.Str(mapStyle?["season"], "summer"));   // fb/polishfx: -season for captures (visual only)
            // R13: and every map's biome look (an 'auto' biome is resolved from the seed on the server)
            int biomeLook = SE.Runtime.Landscape.BiomeLook.Parse(ProtocolDecoder.Str(mapStyle?["biome"], "temperate"));
            SE.Runtime.UI.Minimap.BiomeLook = biomeLook;
            atmosphere.Biome = biomeLook;   // R2: the biome's light and air (applied by GameplayMood below)
            // lighting pass (2026-12-22): the time of day (defs.MAP_STYLE.timeOfDay when a map names one; -tod dawn|day|dusk|night overrides)
            atmosphere.TimeOfDay = Atmosphere.ParseTimeOfDay(opts.Get("tod", ProtocolDecoder.Str(mapStyle?["timeOfDay"], "day")));
            ReadDayCycle(session.Welcome.Defs?["DAY_CYCLE"]);   // daynight: the server's cycle (none in Blight matches)
            DayNightFrame();
            terrain.SetMapStyle(season == "autumn" ? 1 : season == "winter" ? 2 : season == "spring" ? 3 : 0, ProtocolDecoder.Float(mapStyle?["treeHeight"], 1f), biomeLook);
            atmosphere.Season = season == "autumn" ? 1 : season == "winter" ? 2 : season == "spring" ? 3 : 0;   // fb/polishfx: the clear spring and winter grades
            city.Seed = session.Welcome.Seed;
            city.ActionRts = session.ActionRts;
            city.SetShowcaseRoads(null);
            if (phase != Phase.Menu) atmosphere.GameplayMood();
            rts.Cam.orthographic = false; rts.Telephoto = session.ActionRts;   // telephoto perspective (workstream A)
            fx.ClearPersistent();
            units.Selected.Clear();
            commander.Cancel();
            commander.ResetAction();
            if (phase != Phase.Playing) return;
            // the lobby became a match: no more joins from the Steam friends list (no-op without a lobby)
            SocialPlatform.Current.SetLobbyStatus("running");
            MenuView?.ResetToRoot();
            hud?.ShowMenu(false, null);
            // a new match opens with the descent onto the capital (visual design bible §9); a sandbox,
            // a benchmark or a spectator starts straight away
            bool descend = pendingMode != "rejoin-same" && session.Welcome.Start >= 0 && !session.Welcome.Sandbox && !session.Spectator && !perfRunning && !opts.Has("perf");
            if (descend) BeginDescent();
            else { rts.UserControl = true; hud?.ShowGame(true); hud?.ShowLoading(-1); }
            if (net != null && !opts.Has("review"))
            {
                PlayerPrefs.SetString("se.match", net.SessionMatch ?? "");
                PlayerPrefs.SetString("se.token", net.SessionToken ?? "");
                // fb/titlescreen: what Continue rejoins, in words ("1v1 vs Adaptive AI · Twin Rivers"), and when it started
                if (pendingMode != "rejoin" && pendingMode != "rejoin-same")
                { PlayerPrefs.SetString("se.match.label", MainMenuView.LaunchLabel ?? ""); PlayerPrefs.SetString("se.match.at", DateTime.Now.ToString("o")); }
                PlayerPrefs.Save();
            }
            // a rejoin of the same match keeps the camera where it was; a new match starts at home
            if (session.Welcome.Start >= 0 && pendingMode != "rejoin-same" && !descend) rts.FocusTile(session.Welcome.Start, 30f);
            pendingMode = "rejoin-same";
            if (!string.IsNullOrEmpty(battleKey) && session.Welcome.Sandbox && arena < 0) StageBattle();
        }

        // ------------------------------------------------------------------ campaign start, loading and the descent
        CampaignOptions pendingCampaign;
        int pendingTeamSize = 1;
        string pendingMap = "random";
        string pendingFormat;

        public void HostMultiplayer(int teamSize, string map = "random", string format = null)
        {
            pendingTeamSize = Mathf.Clamp(teamSize, 1, 4);
            pendingMap = string.IsNullOrEmpty(map) ? "random" : map;
            pendingFormat = string.IsNullOrEmpty(format) ? null : format;
            StartMatch("pvp", "");
        }

        public void StartCampaign(CampaignOptions options)
        {
            pendingCampaign = new CampaignOptions { Style = options.Style, MapSize = options.MapSize, Difficulty = options.Difficulty,
                Seed = options.Seed, Rivals = options.Rivals, Tutorial = options.Tutorial, Wrap = options.Wrap, Objective = options.Objective, Map = options.Map,
                Format = options.Format, StartRes = options.StartRes, Sketch = options.Sketch,
                Observe = options.Observe, Speed = options.Speed, ObserverFog = options.ObserverFog,
                // blight-ui 2026-12-13: the rules (Blight mode and difficulty, stockpiles, speeds), the generation options and the
                // incomes were dropped here, so the menu's choices never reached the server
                Rules = options.Rules?.Clone() ?? new MatchRulesOptions(), MapGen = options.MapGen, PlayerIncome = options.PlayerIncome };
            if (options.Ais != null)
                foreach (var ai in options.Ais) pendingCampaign.Ais.Add(new AiSeatOption { Difficulty = ai.Difficulty, Personality = ai.Personality, Closed = ai.Closed, Income = ai.Income });
            // Watch AI Match uses the same setup with every seat an AI (server mode 'observe', WATCH_SETUP.md)
            StartMatch(options.Observe ? "observe" : "ai", "");
        }

        /// <summary>
        /// Loading stages, reported honestly (bible §8): each lights when that work has really happened,
        /// never a fabricated percentage.
        /// </summary>
        int LoadingStage()
        {
            if (net == null || net.State != GameConnection.Status.Ready) return 0;          // connecting
            if (!session.Ready || session.Welcome == null) return 1;                          // the server generates the world
            if (session.GeoMessages == 0 || session.Snapshots < 2) return 2;                  // synchronising terrain and state
            if (terrain.DirtyCount > 0) return 3;                                             // building the landscape
            return 4;                                                                         // entering the match
        }

        float descentT = -1f;
        Vector3 descentTarget;

        void BeginDescent()
        {
            int start = session.Welcome.Start;
            var g = session.World.Grid;
            descentTarget = new Vector3(g.CenterX(start), 0, g.CenterZ(start));
            rts.UserControl = false;
            rts.Focus = descentTarget + new Vector3(0, 0, 6f);
            rts.Distance = rts.TargetDistance = 230f;
            rts.Apply();
            descentT = 0f;
            hud?.ShowGame(false);
            string eraName = ProtocolDecoder.Str((session.Defs?["AGES"] as JArray)?[0]?["name"], "The Reclamation");
            string nation = "";
            foreach (var c in session.Welcome.Civs) if (c.Id == session.CivId) nation = c.Name;
            hud?.ShowTitleCard(session.ActionRts ? "Secure the surrounding ruins" : $"{eraName} · Year One", nation);
        }

        /// <summary>
        /// The opening descent: the continent from high above, a smooth fall toward the capital while the
        /// landscape builds, the camera settling at the gameplay angle, then the interface enters.
        /// It waits (honestly) while the terrain is still being built, and any key or click ends it.
        /// </summary>
        void StepDescent(float dt)
        {
            if (descentT < 0) return;
            bool ready = LoadingStage() >= 4;
            hud?.ShowLoading(ready ? -1 : LoadingStage());
            if (ready) descentT += dt;
            float u = Mathf.Clamp01(descentT / (session.ActionRts ? 4.5f : 6.5f)), e = Mathf.SmoothStep(0, 1, u);
            rts.Focus = Vector3.Lerp(descentTarget + new Vector3(0, 0, 6f), descentTarget, e);
            rts.Distance = rts.TargetDistance = Mathf.Lerp(230f, 30f, e * e * (3f - 2f * e));
            rts.Yaw = Mathf.Lerp(-12f, 0f, e);
            rts.Apply();
            hud?.TitleCardOpacity(Mathf.Clamp01(u * 4f) * Mathf.Clamp01((1f - u) * 3f));
            bool skip = ready && descentT > 0.3f && (InputFacade.LeftDown || InputFacade.Pressed(KeyCode.Escape) || InputFacade.Pressed(KeyCode.Space));
            if (u >= 1f || skip)
            {
                descentT = -1f;
                rts.Focus = descentTarget; rts.Distance = rts.TargetDistance = 30f; rts.Yaw = 0f; rts.Apply();
                rts.UserControl = true;
                hud?.TitleCardOpacity(0f);
                hud?.ShowGame(true);
            }
        }

        void OnOther(ServerMessage m)
        {
            if (m.T == "error" && phase == Phase.Connecting) hud?.ShowMenu(true, m.Error);
            // a skirmish (ai), exhibition or sandbox is seated in a lobby for an instant before it starts: no lobby
            // page for those (with the menu's fade it flashed an empty lobby frame over the descent)
            if (m.T == "joined" && ProtocolDecoder.Str(m.Raw["status"]) == "lobby" && pendingMode != "ai" && pendingMode != "observe" && pendingMode != "sandbox")
            {
                string code = ProtocolDecoder.Str(m.Raw["match"], "");
                hud?.ShowMenu(true, "Waiting in the match lobby: share the code " + code + ", or invite friends on Steam");
                MenuView?.ShowLobbyJoining(code);
            }
            if (m.T == "room") OnRoom(m.Raw);
            // handled after this frame's messages (the connection is dropped)
            if (m.T == "lobbyClosed") lobbyClosed = ProtocolDecoder.Str(m.Raw["error"], "The host closed the lobby");
            if (m.T == "over" && phase == Phase.Playing)
            {
                hud?.MatchEnded(m.Raw?["winner"] as JObject);
                { int won = ProtocolDecoder.Int((m.Raw?["winner"] as JObject)?["civ"], -1); if (!session.Spectator) audioDirector?.Stinger(won >= 0 && !session.IsHostile(won) ? "victory" : "defeat"); }   // fb/music
                // fb/titlescreen: a finished match is nothing to continue (the title screen offers Continue for a live one only)
                if (!opts.Has("review")) { PlayerPrefs.DeleteKey("se.match"); PlayerPrefs.Save(); }
            }
        }

        string lobbyClosed;

        /// <summary>
        /// The server's pre-game lobby changed (a 'room' message): the host opens the friends-only Steam lobby
        /// for this match code as soon as it exists, and the menu shows the lobby page.
        /// </summary>
        string steamAdvert = "";

        void OnRoom(JObject raw)
        {
            var room = MatchRoom.Parse(raw);
            if (room == null || room.Status != "lobby" || phase != Phase.Connecting) return;
            var sp = SocialPlatform.Current;
            // the Steam lobby advertises the room (format, map, human seats, visibility); re-applied when that changes
            int humanSeats = 0;
            foreach (var seat in room.Seats) if (seat.Human) humanSeats++;
            bool listPublic = room.Public;   // the host's Public / Private choice, kept by the server
            string mapName = room.Map == "random" || string.IsNullOrEmpty(room.MapName) ? "Random world" : room.MapName;
            string advert = room.Code + "|" + room.Format + "|" + mapName + "|" + humanSeats + "|" + listPublic + "|" + room.MapSize;
            if (room.IsHost && room.Mode == "pvp" && sp.Available && !sp.Busy && (sp.Lobby?.MatchCode != room.Code || advert != steamAdvert))
            {
                steamAdvert = advert;
                sp.HostLobby(new LobbyRequest
                {
                    MatchCode = room.Code, Server = LocalServerHost.AdvertisedUrl(serverUrl), Name = room.Name, Ruleset = room.Ruleset,
                    MapSize = room.MapSize > 0 ? room.MapSize.ToString() : "", TeamSize = room.TeamSize,
                    MaxMembers = Mathf.Max(2, humanSeats),
                    Format = room.Format, MapName = mapName, Public = listPublic,
                });
            }
            if (hud != null && !hud.MenuVisible) hud.ShowMenu(true, null);
            MenuView?.ShowLobby(raw);
        }

        void StepLobbyClosed()
        {
            if (lobbyClosed == null) return;
            string why = lobbyClosed;
            lobbyClosed = null;
            if (phase != Phase.Connecting) return;
            net?.ForgetSession();
            // a skirmish, exhibition or sandbox whose world could not be built (server startFailed) has no lobby
            // to go back to: the root menu with the reason; a closed lobby goes back to Multiplayer
            bool solo = pendingMode == "ai" || pendingMode == "observe" || pendingMode == "sandbox";
            ShowMenu(why, solo);   // drops the connection and leaves the Steam lobby
            if (!solo) MenuView?.ShowMultiplayer();
        }

        void StageBattle()
        {
            net.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = battleKey }, r =>
            {
                var sc = r.Raw?["scenario"] as JObject;
                if (sc == null) { Debug.LogWarning("battle: " + (r.Error ?? r.Raw?.ToString())); return; }
                battleUnits = sc["A"] as JArray;
                arena = ProtocolDecoder.Int(sc["arena"], -1);
                rts.FocusTile(arena, 24f);
                if (TakeFeedbackStage(sc)) return;   // -fb-shots: its own captures, no battle orders
                var all = new List<int>();
                foreach (var t in battleUnits) all.Add((int)t);
                net.Command(new JObject { ["c"] = "fortify", ["units"] = new JArray(all.GetRange(0, all.Count / 3).ToArray()) });
                Invoke(nameof(Advance), 6f);
                if (perfSeconds > 0 && !perfRunning) StartCoroutine(LivePerf());
            });
        }

        /// <summary>Diagnostics: barracks-kit effects presented (0 grenade, 1 rocket, 2 marksman, 3 armour save) and where the last one was (map space).</summary>
        public static readonly int[] UpgradeFxCount = new int[4];
        public static readonly Vector3[] UpgradeFxLast = new Vector3[4];
        static void NoteUpgradeFx(int kind, float3 p) { UpgradeFxCount[kind]++; UpgradeFxLast[kind] = new Vector3(p.x, p.y, p.z); }

        void Advance()
        {
            if (battleUnits == null || net == null) return;
            var all = new List<int>();
            foreach (var t in battleUnits) all.Add((int)t);
            int third = all.Count / 3;
            net.Command(new JObject { ["c"] = "move", ["units"] = new JArray(all.GetRange(third, all.Count - third).ToArray()), ["tile"] = arena, ["attackMove"] = true });
        }

        System.Collections.IEnumerator LivePerf()
        {
            perfRunning = true;
            while (session.Snapshots < 8) yield return null;
            yield return new WaitForSecondsRealtime(10f);
            foreach (var zoom in perfZooms)
            {
                rts.FocusTile(arena, zoom);
                yield return new WaitForSecondsRealtime(1f);
                perf.Begin("zoom_" + (int)zoom);
                yield return new WaitForSecondsRealtime(perfSeconds);
                perf.Pause();
            }
            PerfRecorder.Save(perfOut, perf.Report(j =>
            {
                j.Str("scenario", "live-sandbox-" + battleKey).Num("units_visible", session.Units.Count).Str("server", serverUrl)
                 .Dist("command_ack_ms", net.Commands.AckMs).Num("command_timeouts", net.Commands.Timeouts).Num("rtt_ms", net.RttMs)
                 .Num("particles_live", fx.Live).Num("particles_skipped", fx.Skipped);
            }));
            Application.Quit();
        }

        // ------------------------------------------------------------------ offline stress scene (M2)
        public void StartStress()
        {
            if (opts.Has("stress-scale")) { StartStressScale(opts.Int("stress-civs", 8), opts.Int("stress-units", 1000), opts.Int("stress-buildings", 4000)); return; }   // GameBootstrap.Scale.cs
            hud?.ShowMenu(false, null);
            hud?.ShowGame(false);
            phase = Phase.Stress;
            rts.PitchOverride = -1f;
            int seed = opts.Int("seed", 7);
            int size = opts.Int("stress-size", 256);
            stressSeconds = opts.Float("stress-seconds", 60);
            perfOut = opts.Get("perf-out");
            var gen = StressWorld.Generate(size, seed);
            session.ApplyWelcome(new WelcomeMessage
            {
                W = size, H = size, Wrap = true, CivId = 0, Seed = seed, Match = "stress", Ruleset = "native-v4",
                Civs = new[] { new CivInfo { Id = 0, Name = "Meridian Reclamation", Color = 0x3f7fbf, Human = true }, new CivInfo { Id = 1, Name = "Ashfall Directorate", Color = 0xbf4a3a } },
            });
            session.ApplyGeo(gen.Geo);
            stress = new StressScenario(seed);
            stress.Setup(session.World, opts.Int("stress-units", 1000), opts.Int("stress-buildings", 450));
            session.World.MarkRoadsChanged();
            session.Age = opts.Int("stress-age", 3);
            fog.Enabled = false;
            rts.UserControl = false;
            int city0 = stress.CityTile, front = stress.ArenaTile;
            tour = new CameraTour(session.World.Grid)
                .Add("city_strategic", city0, city0, 150, 120, 0, 6)
                .Add("city_tactical", city0, city0, 14, 12, 18, 8, () => stress.BurstBuild(10))
                .Add("fast_pan", city0, front, 35, 35, 0, 4)
                .Add("battle_tactical", front, front, 12, 12, 22, 10)
                .Add("battle_operational", front, front, 40, 40, 6, 6)
                .Add("strategic_sweep", front, -1, 240, 240, 0, 8)
                .Add("zoom_dive", front, front, 240, 10, 0, 4);
        }

        void StepStress(float dt)
        {
            var snap = stress.Step(dt);
            if (snap != null) session.ApplySnapshot(snap);
            tour.Update(dt, rts, out string segment);
            if (time > 4f) perf.Begin(segment);
            if (opts.Has("shots") && segment != shotSegment && time > 4f) { shotSegment = segment; shotAt = time + 1.5f; }
            if (shotAt > 0 && time >= shotAt)
            {
                shotAt = 0;
                var dir = opts.Get("shots");
                System.IO.Directory.CreateDirectory(dir);
                ScreenCapture.CaptureScreenshot(System.IO.Path.Combine(dir, shotSegment + ".png"));
            }
            if (time >= stressSeconds + 4f)
            {
                Debug.Log("PHASES avg/max ms: " + PhaseSummary(false));
                PerfRecorder.Save(perfOut, perf.Report(j =>
                {
                    j.Str("scenario", "offline-stress").Num("map", session.World.Grid.W).Num("units", stress.UnitCount).Num("buildings", stress.BuildingCount)
                     .Num("terrain_chunks_built", terrain.ChunksBuilt).Num("city_cells", city.CellCount).Num("particles_skipped", fx.Skipped);
                }));
                if (!Application.isEditor) Application.Quit();
                ShowMenu("");
            }
        }

        // ------------------------------------------------------------------ frame
        void Update()
        {
            long t0 = Stopwatch.GetTimestamp();
            float dt = Mathf.Min(Time.captureDeltaTime > 0f ? Time.captureDeltaTime : Time.unscaledDeltaTime, 0.25f);   // frame-locked recording (trailer): game time follows the capture clock
            if (rigAbStep > 0) dt = 0f;   // fb/squadjob: -stress-ab-rig holds the stress scene still for its paired captures (GameBootstrap.Scale.cs)
            time += dt;
            double lastFrameMs = Time.unscaledDeltaTime * 1000.0;
            int gcNow = System.GC.CollectionCount(0);
            if (lastFrameMs > 50 && time > 2f && (phase == Phase.Stress || perfRunning))
                Debug.Log($"STALL {lastFrameMs:F0} ms: net {stallNet:F1} present {stallPresent:F1} [{PhaseSummary(true)}] units pos {units.PositionsMs:F1} build {units.BuildMs:F1} upload {units.UploadMs:F1} gc0 +{gcNow - gcLast} gc1 +{System.GC.CollectionCount(1) - gc1Last} msgs {stallMsgs} particles {fx.Live}");
            SoakHitch(lastFrameMs, gcNow - gcLast);   // fb/lateperf2: a long frame's breakdown into the soak log
            gcLast = gcNow; gc1Last = System.GC.CollectionCount(1);
            long tn = Stopwatch.GetTimestamp();
            int before = session.Snapshots + session.GeoMessages;
            using (NetMarker.Auto()) net?.Update(4.0);
            stallNet = Ms(tn); stallMsgs = session.Snapshots + session.GeoMessages - before;
            StepShowcase();   // GameBootstrap.Showcase.cs (inert unless the visual showcase is running)
            if (phase == Phase.Connecting && net != null && net.State == GameConnection.Status.Retrying) hud?.ShowMenu(true, "Cannot reach " + serverUrl + "; retrying…");
            else if (phase == Phase.Connecting && !(hud?.MenuVisible ?? true)) hud?.ShowLoading(LoadingStage());
            StepDescent(dt);
            StepLobbyClosed();
            if (stress != null) StepStress(dt);
            StepStressScale(dt);   // scale pass: 8k-unit stress scene (GameBootstrap.Scale.cs)
            StepInterest();        // Scale Phase 2: camera rect for snapshot interest (GameBootstrap.Interest.cs)
            if (phase == Phase.Menu) AnimateMenuWorld(dt); else MenuRingsBack();   // the title backdrop and its camera (GameBootstrap.MenuDistrict.cs)
            if (InputFacade.Action("diagnostics")) showDiag = !showDiag;   // rebindable (Settings › Controls), default F3
            hideUi = hud != null && hud.InterfaceHidden;            // the HUD's hide-interface key (F10) also hides the readout
            long tp = Stopwatch.GetTimestamp();
            if (session.Ready) Present(dt);
            LogStartup();
            if (!reviewStarted && opts.Has("review") && time > 5 && (phase == Phase.Menu || phase == Phase.Playing && session.Snapshots >= 8))
            { reviewStarted = true; StartCoroutine(ReviewScenes()); }
            if (!tlMenuStarted && opts.Has("tl-menu") && time > 8 && phase == Phase.Menu) { tlMenuStarted = true; StartCoroutine(TerrainLookMenuShots()); }   // fb/terrainlook
            stallPresent = Ms(tp);
            long th = Stopwatch.GetTimestamp();
            using (HudMarker.Auto()) hud?.Update(time);
            stallHud = Ms(th);
            StepSoak();
            StepReleaseShots();
            StepCineShots();
            if (perfRunning && net != null && net.State == GameConnection.Status.Ready && time > probeAt)
            {
                probeAt = time + 0.5f;
                net.Command(new JObject { ["c"] = "stance", ["units"] = new JArray(), ["stance"] = "defensive" });
            }
            double frameMs = Time.unscaledDeltaTime * 1000.0;
            recent.Add(frameMs);
            double mainMs = (Stopwatch.GetTimestamp() - t0) * 1000.0 / Stopwatch.Frequency;
            perf.Sample(frameMs, mainMs);
            lastBootMs = mainMs;   // fb/farfps: the stress report's bootstrap share (GameBootstrap.Scale.cs)
            SoakSample(frameMs, mainMs);
            SoakFrameEnd(mainMs);   // fb/lateperf2
            TelemetryFrame(frameMs, mainMs);   // diagnostics (GameBootstrap.Telemetry.cs, docs/TELEMETRY.md)
        }

        void Present(float dt)
        {
            var world = session.World;
            session.Units.AdvanceClock(dt, session.Replaying ? 1f : session.ClockRate, session.Paused && !session.Replaying);   // fb/cinecam: recap footage plays at its own pace
            // queued geometry (craters, trenches, heights) goes in once the terrain jobs reading it are done;
            // meanwhile no new jobs start, so the queue drains within a few frames without a blocking wait
            session.FlushGeometry(false);
            terrain.HoldScheduling = session.GeometryDeferred;
            if (session.DirtyChunks.Count > 0) { terrain.MarkDirty(session.DirtyChunks); session.DirtyChunks.Clear(); }
            if (session.DirtyCells.Count > 0) { city.MarkDirty(session.DirtyCells); session.DirtyCells.Clear(); }
            if (ruinRev != session.RuinRevision)
            {
                ruinRev = session.RuinRevision;
                city.Ruins.Clear();
                foreach (var r in session.Ruins) if (r.Tile >= 0 && r.Tile < world.Grid.N) { city.Ruins[r.Tile] = r; city.MarkDirty(new[] { world.ChunkOf(r.Tile) }); }
            }
            bool overUi = hud != null && hud.IsPointerOverUi(InputFacade.MousePosition);
            rts.PointerOverUi = overUi;
            if (phase == Phase.Playing && !(hud?.MenuVisible ?? false))
            { if (reviewCapturing) rts.UserControl = false; if (!BattleCamDriving) rts.Update(dt); }
            BodyCamBegin(dt);
            StepBattleCam(dt);   // fb/cinecam: drives rts in place of its update while on
            hud?.CineFrame();
            // comfort settings: shake, flashes, edge pan, pan speed, weather, marker contrast
            rts.Shake = fx.Shake * GameSettings.ShakeScale;
            fx.ViewFocus = new float3(rts.Focus.x, rts.Focus.y, rts.Focus.z); fx.ViewDistance = rts.Distance;   // blasts shake by proximity to the view
            if (atmosphere != null) fx.Gloom = atmosphere.Gloom;   // fb/jank: shell trails glow brighter at dusk and night
            if (rts.Cam != null) { fx.EyeMap = MapSpace.ToMap(rts.Cam.transform.position); fx.PixelAngle = 2f * Mathf.Tan(rts.Cam.fieldOfView * .5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height); }   // fb/polishfx: trails a steady few pixels wide
            fx.CloseView = (bodyCam != null && bodyCam.Active) || rts.Distance < 6f;   // trailer pass 4: close-camera effects (blast2, splash)
            fx.CloseEye = bodyCam != null && bodyCam.Active ? (float3)bodyCam.EyeMap : fx.ViewFocus;
            if (GameSettings.ReducedMotion) fx.Flash = Mathf.Min(fx.Flash, 0.15f);
            rts.EdgePan = GameSettings.EdgePan;
            rts.PanSpeed = GameSettings.CameraSpeed;
            atmosphere.VisualIntensity = GameSettings.WeatherIntensity;
            units.HighContrast = GameSettings.HighContrastMarkers;
            if (phase == Phase.Playing && !reviewCapturing) commander.Update(time, overUi || BodyCamTakesPointer || BattleCamTakesPointer);
            long tq = Stopwatch.GetTimestamp();
            PhaseAllocMark(-1);
            phaseCyc = ThreadCycles.Now();   // fb/farfps
            PhaseMarkers[0].Begin();
            PresentHorde(dt);   // BLIGHT survival mode (GameBootstrap.Horde.cs); reads this frame's events first
            NoteBattleEvents();   // fb/cinecam: the battle camera's interest field
            PresentEvents();
            Mark(0, ref tq);
            fog.Update(world);
            relief.Update(world);
            ground.SimRate = phase == Phase.Playing ? session.Paused ? 0 : session.PlayRate : 1;   // fb/firelook: the char on the game's clock
            if (ground.Update(world, session.Battlefield, session.BattlefieldRevision, session.Weather, session.WeatherRevision, world.UrbanRevision))
            {
                for (int i = 0; i < world.Grid.N; i++) if (ground.IsWasteland(i)) terrain.SetWasteland(i, true);   // its own bit: city recomposes no longer clear it (perf pass 2)
                terrain.SetGrowth(session.Battlefield?.Burnt, session.Battlefield?.Burning);   // R1/R15/R52: burnt and felled woods
            }
            fx.SetWildfire(session.Battlefield?.Burning, session.BattlefieldRevision, world.Grid);   // R1: the burning front (EffectsRenderer.Wildfire)
            fx.SetSmoulder(ground.SmoulderTiles, ground.SmoulderLevel, world.Grid);   // visfix: wisps and glints over ground that just burnt out
            if (fx.HexChar == null) { fx.HexChar = ground.CharAt; fx.HexAsh = ground.AshAt; }   // fb/firelook: the crown fires' window, the burnt ground behind the front
            Mark(1, ref tq);
            var camMap = rts.MapPosition;
            if (world.Ready) SE.Runtime.Rendering.ViewPriority.Begin(rts.Cam, rts.Focus, rts.Distance, world.Grid.Period, world.Grid.Wrap, dt);   // R37/R41: build what the view will show first
            long ts = Stopwatch.GetTimestamp();
            terrain.Update(camMap);
            stallTerrain = Ms(ts); ts = Stopwatch.GetTimestamp();
            Mark(2, ref tq);
            city.Age = session.Age;
            city.SimulationTime = session.Units.RenderTime;
            if (city.ActionRts) city.SetObjectives(session.Objectives.Values);
            city.SetPickups(session.Pickups.Values);
            // ring of influence edge (TerritoryField, 2026-11-18): our ring, drawn faintly always and fully while placing a defense
            city.Territory.InfluenceCiv = city.ActionRts ? session.CivId : -1;
            city.Territory.InfluenceReach = city.ActionRts ? ProtocolDecoder.Int(session.Defs?["RULESET"]?["influence"]?["reach"], 0) : 0;
            city.Territory.SetInfluenceStrength(BodyCamViewing ? 0f : phase == Phase.Playing && commander.PlacingInfluencedStructure ? 1f : .3f);   // bodycam2: no strategy lines at eye level
            city.Update(camMap, terrain);
            // the building being placed, drawn where it would stand (green: allowed, red: not)
            if (BodyCamViewing) city.ClearGhost();   // bodycam2: no placement ghost in first person
            else if (phase == Phase.Playing && commander.RingPreviewParcel is BaseParcel ringParcel) city.SetGhost(commander.RingPreviewType, ringParcel.Tile, session.CivId, true, ringParcel);
            else if (phase == Phase.Playing && commander.FieldPreviewParcel is BaseParcel fieldParcel) city.SetGhost(commander.Option, fieldParcel.Tile, session.CivId, commander.FieldPreviewValid, fieldParcel);
            else if (phase == Phase.Playing && commander.PlacementTile >= 0) city.SetGhost(commander.Option, commander.PlacementTile, session.CivId, commander.PlacementLegal && (commander.PlacementSite == null || ProtocolDecoder.Bool(commander.PlacementSite["valid"], true)), commander.PlacementParcel);
            else city.ClearGhost();
            Mark(3, ref tq);
            warzone.ServerTime = session.ServerTime;
            warzone.Update(session.Trenches, session.TrenchRevision, session.Battlefield, session.BattlefieldRevision, DefenceSignature(), ground.IsWasteland);
            ForestDriveFrame(dt);   // fb/forestdrive: worn lanes to the terrain, trees felled ahead of hulls and bent beside them
            Mark(4, ref tq);
            Mark(5, ref tq);
            stallCity = Ms(ts); ts = Stopwatch.GetTimestamp();
            var cam = rts.Cam;
            float camX = SE.Runtime.Rendering.ViewLod.EyeOr(cam).x;   // the logical eye: the telephoto camera stands far back
            units.CasualtyBudget = hordeState.IsMire ? 1500 : 3000;   // fb/deaths: a Mire match kills far more men; fewer bodies kept
            // trailer pass 4: men right under a close command camera get the close figure (UnitRenderer.CloseSoldier.cs);
            // nothing changes past a distance of 2.5 (every tactical and strategic zoom)
            units.OrbitRange = !SE.Runtime.PerfFlags.OffSoldier2 && rts.Distance < 2.5f && rts.Cam != null ? Mathf.Lerp(.9f, .45f, Mathf.InverseLerp(.8f, 2.5f, rts.Distance)) + (rts.Cam.transform.position - MapSpace.ToUnity(rts.Focus)).magnitude * .5f : 0f;
            Shader.SetGlobalFloat(Soldier2Id, SE.Runtime.PerfFlags.OffSoldier2 ? 0f : 1f);
            // trailer pass 4: smoke lit by fires, shafts thickened by battle haze; the tactical-zoom readability ramp (the
            // team rim on troops and vehicles, strongest between combat and tactical zoom, gone up close and at strategic)
            fx.SettleHaze(dt);
            Shader.SetGlobalFloat(SmokeLightId, SE.Runtime.PerfFlags.OffSmokeLight ? 0f : 1f);
            atmosphere.ShaftBoost = SE.Runtime.PerfFlags.OffSmokeLight ? 1f : 1f + .9f * Mathf.Min(1f, fx.BattleHaze);
            Shader.SetGlobalFloat(TacticalId, SE.Runtime.PerfFlags.OffTactical ? 0f : Mathf.InverseLerp(1.2f, 4f, rts.Distance) * (1f - Mathf.InverseLerp(45f, 80f, rts.Distance)));
            Shader.SetGlobalFloat(MireWetId, SE.Runtime.PerfFlags.OffMireWet ? 0f : 1f);
            if (units.OrbitRange > 0f) units.OrbitEye = Vector3.Lerp(rts.Cam.transform.position, MapSpace.ToUnity(rts.Focus), .5f);
            long tu = Stopwatch.GetTimestamp();
            using (UnitsMarker.Auto()) units.Update(session.Units, world, session.CivColor, camX, rts.Focus, rts.Distance, time, dt, session.Structures);
            BodyCamEnd(dt);
            SplitMark(0, ref tu);
            using (AnimateMarker.Auto()) city.Animate(time, session.Units.RenderTime, rts.Focus, rts.Distance, atmosphere.WindMap);
            SplitMark(1, ref tu);
            HudOverlayMarker.Begin();
            hud?.BadgeCounts(units.Badges, p => rts.ToScreen(new Vector3(p.x, p.y, p.z)));
            hud?.DrawObjectives(s =>
            {
                float x = world.Grid.NearX(s.X, rts.Focus.x);
                return rts.ToScreen(new Vector3(x, world.GroundHeight(x, s.Z) + .55f, s.Z));
            }, rts.Distance);
            hud?.DrawPickupRewards(p => rts.ToScreen(p), time);
            hud?.DrawPickupProgress(p =>
            {
                float x = world.Grid.NearX(p.X, rts.Focus.x);
                return rts.ToScreen(new Vector3(x, world.GroundHeight(x, p.Z) + .36f, p.Z));
            });
            hud?.DrawBattleOverlay(p => rts.ToScreen(new Vector3(world.Grid.NearX(p.x, rts.Focus.x), p.y, p.z)), id =>
            {
                if (!units.TryGetPosition(session.Units, id, out var up)) return null;
                float ux = world.Grid.NearX(up.x, rts.Focus.x);
                return new Vector3(ux, world.GroundHeight(ux, up.y), up.y);
            }, time, rts.Distance);
            HudOverlayMarker.End();
            SplitMark(2, ref tu);
            stallUnits = Ms(ts);
            Mark(6, ref tq);
            float weatherRate = phase == Phase.Playing ? session.Paused ? 0 : session.PlayRate : 1;
            weather.Update(world, phase == Phase.Playing || phase == Phase.Stress ? session.Weather : null, session.WeatherRevision, new float3(rts.Focus.x, rts.Focus.y, rts.Focus.z),
                rts.Cam.transform.position, rts.Distance, time, dt, weatherRate, GameSettings.WeatherIntensity);
            if (phase == Phase.Playing) weather.WatchBases(session.Structures, session.Units, session.CivId, time);
            atmosphere.StrikeFlash = weather.ViewFlash * (GameSettings.ReducedMotion ? .3f : 1f); atmosphere.ExtraWind = weather.SystemWind;
            if (audioDirector != null) audioDirector.StormNear = weather.StormNear;
            if (hud != null && weather.MinimapRevision != weatherMinimapRev)
            {
                weatherMinimapRev = weather.MinimapRevision;
                hud.Map.Weather = weather.MinimapTexture;
                hud.Map.Storms = weather.Systems;
                hud.Map.WeatherChanged();
            }
            DayNightFrame();
            atmosphere.Update(world, session.Weather, new float3(rts.Focus.x, rts.Focus.y, rts.Focus.z), rts.Distance, fx, time, dt);
            BodyCamPresent();
            Mark(7, ref tq);
            fx.Wind = atmosphere.WindMap; fx.GroundSnow = atmosphere.SnowCover; fx.GroundWet = atmosphere.Wet;   // trailer pass 3: tread marks in snow
            if (fx.GroundAt == null) fx.GroundAt = world.GroundHeight;
            if (fx.TreesNear == null && terrain != null) { fx.TreesNear = terrain.TreeCrowns; fx.LateTrees = terrain.LateTrees; }
            if (phase == Phase.Playing) RepairDroneFx(dt);   // 2026-12-23: welding sparks and launch sounds (GameBootstrap.RepairDrones.cs)
            fx.Update(dt, camX, world.Grid.Period, world.Grid.Wrap, phase == Phase.Playing ? session.Paused ? 0 : session.PlayRate : 1);
            // birds freeze with the game while it is paused (workstream A)
            if (world.Ready) wildlife?.Update(phase == Phase.Playing && session.Paused ? 0f : dt, new float3(rts.Focus.x, rts.Focus.y, rts.Focus.z), rts.Distance, world.GroundHeight);
            Mark(8, ref tq);
            if (audioDirector != null) UpdateAudio(dt);
            images.Begin(cam, world.Grid.Period, world.Grid.Wrap);
            long td = Stopwatch.GetTimestamp();
            SE.Runtime.Rendering.InstanceBatch.ProbeNoShadows = (gpuProbeShadow & 1) != 0;   // fb/lateperf2: -perf-probe, one category's shadows off
            if ((gpuProbeSkip & 1) == 0) terrain.Draw(images, cam.transform.position);   // fb/squadjob: -stress-gpu-probe skips a category at a time
            if ((gpuProbeSkip & 1) == 0) DrawGrassField(dt);   // fb/grassgpu (GameBootstrap.GrassField.cs)
            DrawMark(0, ref td);
            shroud?.Draw(cam, phase == Phase.Playing && world.Ready, fog.Enabled, world.Grid.Wrap, new Vector2(atmosphere.WindMap.x, atmosphere.WindMap.z), dt, atmosphere.Dim);
            atmosphere.NeedsDepth = shroud != null && shroud.Active;
            Shader.SetGlobalFloat("_SE_SoftParticles", atmosphere.DepthAvailable ? 1 : 0);   // the shroud or ambient occlusion keeps the depth copy
            if ((gpuProbeSkip & 2) == 0) city.Draw(images);
            DrawMark(1, ref td);
            if ((gpuProbeSkip & 4) == 0) warzone.Draw(images);
            DrawMark(2, ref td);
            if ((gpuProbeSkip & 8) == 0) units.Draw();
            DrawHorde();
            DrawMark(3, ref td);
            if ((gpuProbeSkip & 16) == 0) { fx.Draw(images); wildlife?.Draw(images); weather.Draw(); }
            if (phase == Phase.Playing && !BodyCamViewing) commander.DrawOverlay(images, time);   // bodycam2: order lines, markers, rings and grids stay off in first person
            DrawMark(4, ref td);
            Mark(9, ref tq);
            phaseFrames++;
        }

        // per-phase cost of Present (diagnostics: logged with stalls and summarised after a benchmark)
        static readonly string[] PhaseNames = { "events", "fog+ground", "terrain", "city", "warzone", "traffic", "units", "atmosphere", "fx", "draw" };
        readonly double[] phaseMs = new double[10], phaseSum = new double[10], phaseMax = new double[10];
        long phaseFrames;
        // split of the "draw" phase (perf pass 2): terrain, city, warzone, units, fx+overlay submission
        static readonly string[] DrawNames = { "terrain", "city", "warzone", "units", "fx" };
        readonly double[] drawMs = new double[5];
        /// <summary>fb/midfps: the "units" phase split: units.Update (with the body cam), city.Animate, HUD overlays.</summary>
        readonly double[] unitsSplitMs = new double[3];
        void SplitMark(int k, ref long since)
        {
            long now = Stopwatch.GetTimestamp();
            unitsSplitMs[k] = (now - since) * 1000.0 / Stopwatch.Frequency;
            since = now;
        }
        void DrawMark(int k, ref long since)
        {
            long now = Stopwatch.GetTimestamp();
            drawMs[k] = (now - since) * 1000.0 / Stopwatch.Frequency;
            SE.Runtime.Rendering.InstanceBatch.ProbeNoShadows = (gpuProbeShadow & (2 << k)) != 0;   // fb/lateperf2: the next category's (-perf-probe)
            since = now;
        }
        // profiler markers per phase (perf pass 2: GC attribution in a profiler capture); free without a profiler
        static readonly Unity.Profiling.ProfilerMarker[] PhaseMarkers = System.Array.ConvertAll(PhaseNames, n => new Unity.Profiling.ProfilerMarker("SE.Present." + n));
        static readonly Unity.Profiling.ProfilerMarker NetMarker = new Unity.Profiling.ProfilerMarker("SE.Net"), HudMarker = new Unity.Profiling.ProfilerMarker("SE.Hud"),
            UnitsMarker = new Unity.Profiling.ProfilerMarker("SE.Units.Update"), AnimateMarker = new Unity.Profiling.ProfilerMarker("SE.City.Animate"), HudOverlayMarker = new Unity.Profiling.ProfilerMarker("SE.Hud.Overlays");
        /// <summary>fb/farfps: main-thread CPU cycles per phase this frame (ThreadCycles: a phase that waits on another thread
        /// shows far fewer cycles per ms than one that computes; the stress report's "SCALE loop" line).</summary>
        readonly double[] phaseMc = new double[10];
        ulong phaseCyc;
        void Mark(int k, ref long since)
        {
            ulong cyc = ThreadCycles.Now();
            phaseMc[k] = phaseCyc == 0 || cyc < phaseCyc ? 0 : (cyc - phaseCyc) * 1e-6;
            phaseCyc = cyc;
            PhaseMarkers[k].End();
            if (k + 1 < PhaseMarkers.Length) PhaseMarkers[k + 1].Begin();
            long now = Stopwatch.GetTimestamp();
            double ms = (now - since) * 1000.0 / Stopwatch.Frequency;
            since = now;
            phaseMs[k] = ms; phaseSum[k] += ms; if (ms > phaseMax[k]) phaseMax[k] = ms;
            PhaseAllocMark(k);   // fb/lateperf2: managed allocations and collections per phase (GameBootstrap.Bench.cs)
        }

        string PhaseSummary(bool last)
        {
            var sb = new StringBuilder();
            for (int k = 0; k < PhaseNames.Length; k++)
                sb.Append(PhaseNames[k]).Append(' ').Append((last ? phaseMs[k] : phaseSum[k] / Mathf.Max(1, phaseFrames)).ToString("0.00"))
                  .Append(last ? "" : "/" + phaseMax[k].ToString("0.0")).Append("  ");
            return sb.ToString();
        }

        // Trenches join the defences beside them: rebuild them only when the defences themselves change,
        // not whenever any building's health or progress ticks.
        int defenceRev = -1, defenceSig;
        readonly Dictionary<int, (string type, int owner)> buildingByTile = new Dictionary<int, (string, int)>();
        int DefenceSignature()
        {
            if (defenceRev == session.Structures.Revision) return defenceSig;
            defenceRev = session.Structures.Revision;
            buildingByTile.Clear();
            unchecked
            {
                int sig = 17;
                foreach (var b in session.Structures.Buildings.Values)
                {
                    if (b.Tile < 0) continue;
                    buildingByTile[b.Tile] = (b.Type, b.Owner);
                    if (IsDefence(b.Type)) sig = sig * 31 + b.Tile * 7 + b.Owner + (b.Done ? 1 : 0);
                }
                defenceSig = sig;
            }
            return defenceSig;
        }

        static bool IsDefence(string type) => type == "bunker" || type == "guard_post" || type == "fort" || type == "aa_battery";
        static bool IsWallPiece(string type) => type == "city_wall" || type == "city_gate" || type == "wall_tower";   // trailer pass 3

        void UpdateAudio(float dt)
        {
            var w = session.World;
            int focusTile = w.Grid.TileAt(rts.Focus.x, rts.Focus.z);
            float urban = 0, river = 0; int n = 0;
            if (focusTile >= 0)
                for (int d = -1; d < 6; d++)
                {
                    int t = d < 0 ? focusTile : w.Grid.Nb[focusTile * 6 + d];
                    if (t < 0) continue;
                    n++;
                    if (w.IsUrban(t) || HasBuilding(t)) urban++;
                    if (w.IsRiver(t) || (w.GeoFlags[t] & 128) != 0) river = 1;
                }
            // world pass 2026-12-12: gusts lift the wind bed; falling snow is quiet (no rain bed); the distant-battle bed
            // follows the fighting around the view (EffectsRenderer.BattleIntensityNear)
            float wind = Mathf.Clamp01(atmosphere.WindMap.x * atmosphere.WindMap.x + atmosphere.WindMap.z * atmosphere.WindMap.z + atmosphere.Gust * .25f);
            var audioFocus = new float3(rts.Focus.x, rts.Focus.y, rts.Focus.z);
            audioDirector.BattleNear = fx.BattleIntensityNear(audioFocus, Mathf.Max(12f, rts.Distance * .8f));
            audioDirector.BattleView = fx.BattleIntensityNear(audioFocus, Mathf.Max(7f, rts.Distance * .4f));   // fb/music: the score's view-local heat
            audioDirector.MyCiv = session.Spectator ? -1 : session.CivId; audioDirector.MireMatch = hordeState.Active && phase == Phase.Playing;   // fb/music
            audioDirector.Update(dt, session.Units, id => units.TryGetPosition(session.Units, id, out var p) ? p : (Vector2?)null, w,
                audioFocus, rts.Distance, n > 0 ? urban / n : 0, river, atmosphere.Rain * (1f - Mathf.Clamp01((atmosphere.Cold - .4f) * 5f)), wind, session.Structures, warzone.BurningWrecks);
        }

        bool HasBuilding(int tile)
        {
            if (buildingRev != session.Structures.Revision)
            {
                buildingRev = session.Structures.Revision;
                buildingTiles.Clear();
                foreach (var b in session.Structures.Buildings.Values) buildingTiles.Add(b.Tile);
            }
            return buildingTiles.Contains(tile);
        }

        float fireAt;
        System.Func<int, bool> burnStands;   // fb/buildingfire: a burned building still in the store (SweepBurnRecords)
        float constructionFxAt;   // fb/construct: the next building-completion burst allowed
        void PresentEvents()
        {
            var world = session.World;
            var store = session.Units;
            float reach = Mathf.Max(60f, rts.Distance * 3f);
            foreach (var e in session.Events)
            {
                switch (e.Kind)
                {
                    case "pickup":
                        // gradual collection (2026-11-19): one event per 5 supplies; the burst and sound only as the cache empties
                        var pickupPoint = EventPoint(e, true, .11f);
                        bool pickupEnergy = e.Resource == "energy";
                        if (e.Outcome == "empty" || e.Outcome == null && e.Amount > 5)
                        {
                            fx.Capture(pickupPoint, pickupEnergy ? new float3(.35f, .78f, .92f) : new float3(.73f, .62f, .40f));
                            audioDirector?.Play("pickup", pickupPoint, .45f, 4, 0, rts.Distance);
                        }
                        if (e.Owner == session.CivId) hud?.ShowPickupReward(pickupPoint, e.Amount, time, pickupEnergy ? "energy" : "materials");
                        break;
                    case "emerge":
                        // a unit just produced slides out of its facility's door (UnitStore.Emerge). fb/unitexit: the door opens and
                        // the unit rolls (or its men file) out from inside, at its own pace (CityRenderer.FacilityDoors.cs)
                        if (!e.HasOrigin) break;
                        if (SE.Runtime.PerfFlags.OffDoors || !e.HasDestination) { session.Units.Emerge(e.Shooter, e.Origin.X, e.Origin.Z); break; }
                        int exitClass = UnitRenderer.ExitClass(e.UnitType);
                        session.Units.Emerge(e.Shooter, e.Origin.X, e.Origin.Z, e.Destination.X, e.Destination.Z, e.Flight, exitClass);
                        city?.FacilityExit(e.Target, e.Origin.X, e.Origin.Z, exitClass);
                        break;
                    case "capture":
                        var capturePoint = EventPoint(e, false, 0);
                        fx.Capture(capturePoint, session.CivColor(e.Owner).xyz);
                        // trailer pass 3: the side's flag goes up a pole by the capture point and its men there cheer
                        fx.FlagRaise(capturePoint, session.CivColor(e.Owner).xyz);
                        units.NoteCapture(capturePoint.x, capturePoint.z, e.Owner, time);
                        audioDirector?.Play("capture", capturePoint, .75f, 8, 0, rts.Distance);
                        audioDirector?.Play("cheer", capturePoint, .8f, 6, 1, rts.Distance, .3f);   // fb/polishmove (jank 29): and they cheer
                        if (e.Owner == session.CivId && Near(capturePoint, Mathf.Max(30f, rts.Distance * 1.5f))) audioDirector?.Stinger("captured");   // fb/music
                        break;
                    case "fire":
                    {
                        var p = EventPoint(e, true, .06f);
                        if (!Near(p, reach)) break;
                        bool heavy = false, aa = false; string sound = "rifle";
                        if (store.TryGet(e.Shooter, out var shooter))
                        {
                            var type = store.Types.Name(shooter.TypeIndex);
                            heavy = type.Contains("tank") || type == "field_gun" || type == "sp_artillery" || type == "armored_car" || type == "exo_infantry";   // exo_infantry: the IFV autocannon (2026-11-18)
                            aa = type == "air_defense";
                            sound = type == "engineer" ? "pistol" : type.Contains("tank") || type == "field_gun" ? "cannon" : type == "armored_car" || type == "scout_buggy" || type == "technical" ? "mg" : type == "mech_infantry" || type == "exo_infantry" ? "autocannon" : aa ? "flak" : "rifle";
                        }
                        else if (session.Structures.Buildings.TryGetValue(e.Shooter, out var emplacement))
                        {
                            heavy = emplacement.Type == "turret" || emplacement.Type == "artillery_post" || emplacement.Type == "fort";
                            aa = emplacement.Type == "aa_battery";
                            sound = aa ? "flak" : heavy ? "cannon" : "mg";
                        }
                        var target = EventPoint(e, false, .05f);
                        // blightfx: a round at the Mire ends on the mass where the line of fire meets it, not on the ground
                        // under the heap at its knot's centre (GameBootstrap.MireTruth.cs MireImpact)
                        if (MireImpact(e, p, out var onMire)) target = onMire;
                        p = WeaponMuzzle(e.Shooter, p, target);
                        // blight-client 2026-12-14: a Flame Squad's volley, a jet of fire over its cone (GameBootstrap.Horde.cs Flamer)
                        if (e.Weapon >= 0 && ProtocolDecoder.Str(session.Defs?["WEAPON_KEYS"]?[e.Weapon], "") == "flamer") { Flamer(e, p, target); break; }
                        // a tank's coaxial machine gun (2026-11-20, server weapon 'coax'): light MG tracers from beside the
                        // main gun's mantlet; the turret and the gun's recoil stay on the main gun's target
                        if (e.Weapon >= 0 && ProtocolDecoder.Str(session.Defs?["WEAPON_KEYS"]?[e.Weapon], "") == "coax")
                        {
                            var along = math.normalizesafe(new float3(target.x - p.x, 0, target.z - p.z));
                            var coax = p - along * .09f + new float3(along.z, -.012f, -along.x) * .028f;
                            fx.Muzzle(coax, false, target - coax);
                            fx.Tracer(coax, target, false);
                            var second = new float3(UnityEngine.Random.value - .5f, UnityEngine.Random.value * .4f, UnityEngine.Random.value - .5f) * .05f;
                            fx.Tracer(coax + (target - coax) * .04f, target + second, false);
                            units.NoteShot(0, e.Target, time, null);
                            audioDirector?.Play("mg", coax, 0.55f, 2f, 1, rts.Distance);
                            break;
                        }
                        // battle feel (2026-12-12): a rifle squad's shot event is the whole squad firing: a volley spread over its
                        // men and a third of a second, with dust where misses land (EffectsRenderer.Combat.cs Volley)
                        if (!e.Marksman && e.BurstRound <= 0 && store.TryGet(e.Shooter, out var squad)
                            && store.Types.Name(squad.TypeIndex) is "rifle_squad" or "militia" or "special_forces" or "anti_armor")
                        {
                            int men = squad.Motion.Present && squad.Motion.Men > 0 ? squad.Motion.Men : 6;
                            fx.Volley(p, target, Mathf.Clamp(men / 2 + 1, 2, 7), .32f, .6f, world.GroundHeight(target.x, target.z));
                            units.NoteShot(e.Shooter, e.Target, time, new Vector2(target.x, target.z));
                            audioDirector?.Play(sound, p, 0.5f, 1.5f, 1, rts.Distance);
                            break;
                        }
                        // R32: anti-aircraft fire at an aircraft climbs as a twin tracer stream to where it is drawn (GameBootstrap.Air.cs)
                        if (aa && session.ActionRts && IsAirTarget(e.Target))
                        {
                            PresentAAVolley(p, e.Target, target, false, e.Shooter);
                            units.NoteShot(e.Shooter, e.Target, time, new Vector2(target.x, target.z));
                            audioDirector?.Play(sound, p, 0.6f, 4f, 2, rts.Distance);
                            break;
                        }
                        // aamodel (2026-12-20): the SPAAG's twin guns at a ground target: both barrels flash and fire
                        if (aa && units != null && units.TryAirDefenseMuzzle(session.Units, e.Shooter, out _, out var adRight))
                        {
                            fx.Muzzle(p + adRight, true, target - p); fx.Muzzle(p - adRight, true, target - p);
                            fx.Tracer(p + adRight, target, true);
                            fx.Tracer(p - adRight, target + new float3(UnityEngine.Random.value - .5f, 0, UnityEngine.Random.value - .5f) * .04f, true);
                            units.NoteShot(e.Shooter, e.Target, time, new Vector2(target.x, target.z));
                            audioDirector?.Play(sound, p, 0.6f, 4f, 2, rts.Distance);
                            fx.AirBurst(target);   // its shells burst over the target, as before
                            audioDirector?.Play("flak", target, 0.7f, 5f, 2, rts.Distance);
                            break;
                        }
                        fx.Muzzle(p, heavy, target-p);
                        if (e.Marksman) { NoteUpgradeFx(2, p); fx.MarksmanShot(p, target); }   // Designated Marksmen: one long precision shot (J)
                        else if (e.BurstRound > 0)
                        {
                            // a bunker MG burst (server def.burst; R24 2026-12-18: 12 rounds .2 s apart): each server round is drawn
                            // as a stream of rounds over its .2 s, every third a tracer, with brass and dust (EffectsRenderer.Combat MgStream)
                            fx.MgStream(p, target, e.BurstRound, .2f, world.GroundHeight(target.x, target.z), world.GroundHeight(p.x, p.z));
                        }
                        // battle feel: machine guns and autocannons fire bursts, not single rounds
                        else if (sound == "mg" || sound == "autocannon") fx.Burst(p, target, sound == "mg" ? 5 : 3, sound == "mg" ? .45f : .5f, sound == "autocannon", world.GroundHeight(target.x, target.z));
                        else fx.Tracer(p, target, heavy);
                        units.NoteShot(e.Shooter, e.Target, time, new Vector2(target.x, target.z));
                        audioDirector?.Play(sound, p, heavy ? 0.9f : 0.5f, heavy ? 4f : 1.5f, heavy ? 2 : 1, rts.Distance);
                        if ((aa || IsAirTarget(e.Target)) && !(session.ActionRts && aa && IsAirTarget(e.Target)))   // action RTS AA volleys come as 'flak' events (D)
                        {
                            // anti-aircraft fire bursts in the sky around the target
                            fx.AirBurst(target);
                            audioDirector?.Play("flak", target, 0.7f, 5f, 2, rts.Distance);
                        }
                        break;
                    }
                    case "launch":
                    {
                        var p = EventPoint(e, true, .08f);
                        bool warheadLaunch = ProtocolDecoder.Str(session.Defs?["WEAPON_KEYS"]?[e.Weapon]) == "warhead" && e.Flight > 3f;   // nuke pass: a strategic launch is always presented (its arc crosses the map)
                        if (!warheadLaunch && !Near(p, reach)) break;
                        if (warheadLaunch && session.Structures.Buildings.ContainsKey(e.Shooter)) { city?.SiloLaunched(e.Shooter); fx.SiloLaunchPrep(city != null && city.TrySiloShaftTop(e.Shooter, out var mouth) ? mouth : p); audioDirector?.Play("explosion_big", p, 1f, 20f, 4, rts.Distance); }
                        var target = EventPoint(e, false, .05f);
                        var launchGround = p - new float3(0, .08f, 0);   // airhimars: the battery's ground point (the event point carries a .08 lift)
                        p = WeaponMuzzle(e.Shooter, p, target);
                        // R18: a strategic missile leaves from the top of the silo's shaft (it starts down inside it, under the
                        // doors); from an unknown silo, from just above the ground at the launch point, never from below it
                        if (warheadLaunch) p = city != null && city.TrySiloShaftTop(e.Shooter, out var shaft) ? shaft
                            : e.HasOrigin ? new float3(e.Origin.X, world.GroundHeight(e.Origin.X, e.Origin.Z) + .45f, e.Origin.Z) : p;
                        string weapon = ProtocolDecoder.Str(session.Defs?["WEAPON_KEYS"]?[e.Weapon], "cannon");
                        if (weapon == "himars") { fbHimarsLaunch = Time.realtimeSinceStartup; fbHimarsShooter = e.Shooter; }
                        if (fbStage != null) { fbArtyLaunch = Time.realtimeSinceStartup; fbArtyShooter = e.Shooter; fbArtyWeapon = weapon; }   // fb/jank: -fb-shots 'arty' frames from a launch   // visfix: -fb-shots frames its HIMARS shots on a launch
                        // airhimars: a HIMARS rocket leaves the next tube of its pod along the pod's axis (UnitRenderer.Launcher.cs)
                        float3 launchAxis = default;
                        if (weapon == "himars" && units != null && units.TryLauncherTube(session.Units, e.Shooter, out var tube, out launchAxis)) p = launchGround + tube;
                        // fb/heli: a round from an aircraft's weapon rail (helicopter pods and missile racks, Warthog pods, jet rails)
                        // leaves the rail as drawn, along the nose, then curves onto the target (UnitRenderer.TryAirRail, EffectsRenderer.Rails)
                        float3 railMouth = default;
                        bool rail = (weapon == "rockets" || weapon == "aam" || weapon == "missile" || e.Rocket) && units != null
                            && units.TryAirRail(session.Units, e.Shooter, weapon == "missile", out railMouth, out launchAxis);
                        if (rail) { p = railMouth; fbRailLaunch = Time.realtimeSinceStartup; fbRailShooter = e.Shooter; }   // (-fb-shots 'helilaunch' frames its series on this)
                        // R31: a one-way drone diving in: a short bright streak onto the target (its blast is the impact event)
                        if (weapon == "drone_charge") { fx.Tracer(p, target, true); audioDirector?.Play("launch", p, .5f, 3f, 1, rts.Distance); break; }
                        // R42: the autonomous tank's railgun: an instant blue beam, ion trail and shock ring (EffectsRenderer.Railgun.cs)
                        if (weapon == "railgun")
                        {
                            fx.RailgunShot(p, target);
                            units.NoteShot(e.Shooter, e.Target, time, new Vector2(target.x, target.z));
                            audioDirector?.Play("cannon", p, 1f, 5f, 2, rts.Distance);
                            break;
                        }
                        // barracks kit (server event flags, J): a lobbed grenade, or a squad's anti-tank rocket
                        if (e.Grenade) { weapon = "grenade"; NoteUpgradeFx(0, p); }
                        else if (e.Rocket) { weapon = "at_rocket"; NoteUpgradeFx(1, p); if (!rail) fx.RocketBackBlast(p, target); }
                        else if (e.Tow && !rail) fx.RocketBackBlast(p, target);   // the IFV anti-tank missile (server fireAtgm, 2026-11-18)
                        // a guided missile leaves its rail with a motor flare and exhaust (fx.MissileLaunch, called by
                        // Projectile), never a gun's muzzle flash (2026-11-18: missile trucks read as shooting)
                        // R32: an AA battery's airburst volley climbs to the aircraft as a tracer stream (its shells burst in the 'flak' event)
                        // aircombat (2026-12-28): every AA weapon launches a small guided missile at aircraft (GameBootstrap.Air.cs PresentAAMissile)
                        if (session.ActionRts && (weapon == "flak" || weapon == "airburst" || weapon == "aam") && IsAirTarget(e.Target))
                        {
                            PresentAAMissile(e, p, target, rail ? launchAxis : default);
                            units.NoteShot(e.Shooter, e.Target, time, new Vector2(target.x, target.z));
                            audioDirector?.Play("launch", p, e.Sam || weapon == "airburst" ? .65f : .5f, 4f, 2, rts.Distance);
                            break;
                        }
                        if (weapon == "airburst" && session.ActionRts && IsAirTarget(e.Target))
                        {
                            PresentAAVolley(p, e.Target, target, true);
                            audioDirector?.Play("flak", p, 0.7f, 4f, 2, rts.Distance);
                            break;
                        }
                        // aircombat: a bomb drops out of the bomber's bay as drawn (no muzzle flash), the bay just under the fuselage
                        if (weapon == "bombs" && units != null && units.TryGetAirPose(session.Units, e.Shooter, out var bay, out _))
                        { p = new float3(bay.x, world.GroundHeight(bay.x, bay.z) + bay.y - .05f, bay.z); fbBombAt = Time.realtimeSinceStartup; fbBombShooter = e.Shooter; }
                        if (!e.Grenade && !rail && weapon != "missile" && weapon != "himars" && weapon != "bombs") fx.Muzzle(p, true, target-p);
                        // a structure's gun (the Artillery Emplacement's howitzer): a heavy shell and a bigger blast (2026-11-19)
                        bool emplacement = !session.Units.TryGet(e.Shooter, out _);
                        // fb/jank: the howitzer's launch, out along the bore as drawn, much heavier (EffectsRenderer.Shells.cs HowitzerLaunch)
                        bool heavyLaunch = weapon == "howitzer" && !PerfFlags.OffGunBlast;
                        if (heavyLaunch) fx.HowitzerLaunch(p, lastBore, target, world.GroundHeight(p.x, p.z), emplacement);
                        else if (emplacement && weapon == "howitzer") fx.ArtilleryBlast(p, target - p);
                        // a tank's main gun (2026-11-20 tank pass): a big muzzle blast, cyan-white on the autonomous tank
                        else if (weapon == "cannon" && session.Units.TryGet(e.Shooter, out var gunner) && session.Units.Types.Name(gunner.TypeIndex).Contains("tank"))
                            fx.TankGunBlast(p, target - p, session.Units.Types.Name(gunner.TypeIndex) == "autonomous_tank", ((gunner.Flags >> 17) & 7) == 6);   // world: hull-down (posture 6) dust only at the crest
                        // fb/flares: a missile the target's flares decoyed (server dc) closes on the aircraft, then swings onto the flares
                        if (e.Decoy && IsAirTarget(e.Target)) fx.DecoyedMissile(p, AirAim(e.Target, target), target, weapon, e.Flight);
                        else fx.Projectile(e.Grenade ? p + new float3(0, .02f, 0) : p, target, weapon, e.Flight, emplacement, weapon == "howitzer" || weapon == "mortar" || weapon == "atgun" ? lastBore : launchAxis, e.Delay, rail);   // fb/polishmove: the mortar and field gun along their bores too
                        units.NoteShot(e.Shooter, e.Target, time, new Vector2(target.x, target.z));
                        audioDirector?.Play(weapon == "cannon" || weapon == "howitzer" || weapon == "atgun" || weapon == "fortgun" ? "cannon" : "launch", p, 0.9f, 5f, 2, rts.Distance, weapon == "himars" ? e.Delay : 0f);
                        // R29: mortars, field guns and SP guns throw a dust ring as they fire; their rounds whistle in over the
                        // last ~1.2 s of a long flight (AudioSynth.ShellWhistle), heard round the impact point
                        if (!emplacement && !heavyLaunch && (weapon == "mortar" || weapon == "howitzer" || weapon == "atgun"))
                            fx.GunDustRing(p, target - p, weapon == "mortar", world.GroundHeight(p.x, p.z));
                        if (heavyLaunch) audioDirector?.Play("rumble", p, .5f, 6f, 0, rts.Distance);   // the report's low thump
                        if ((weapon == "mortar" || weapon == "howitzer") && e.Flight > 1.4f)
                            audioDirector?.Play("whistle", target, .45f, 3f, 0, rts.Distance, e.Flight - 1.25f);
                        break;
                    }
                    case "flak": PresentFlak(e); break;   // GameBootstrap.Air.cs (D)
                    case "flare": PresentFlares(e); break;   // R50: decoy flares (GameBootstrap.Air.cs)
                    case "smoke":   // fb/upgrade1: smoke dischargers and smoke rounds (server afterHit / shellBurst): the screen for its f seconds
                    {
                        var p = EventPoint(e, false, 0f);
                        if (Near(p, reach)) fx.SmokeScreen(p, e.Flight > 0 ? e.Flight : 10f, e.Radius > 0);
                        break;
                    }
                    case "star":   // fb/upgrade1: an SP gun's star shell lights its target area (server shellBurst)
                    {
                        var p = EventPoint(e, false, 0f);
                        if (Near(p, Mathf.Max(reach, 40f))) fx.StarShell(p, e.Flight > 0 ? e.Flight : 12f, e.Radius > 0 ? e.Radius : 3f);
                        break;
                    }
                    case "strafe": PresentStrafe(e); break;   // the Warthog's gun runs (GameBootstrap.GunRun.cs)
                    case "charge":   // R42: a railgun charging (server def.charge): the glow gathers at the muzzle
                    {
                        var p = EventPoint(e, true, .08f);
                        if (!Near(p, reach)) break;
                        var target = EventPoint(e, false, .05f);
                        p = WeaponMuzzle(e.Shooter, p, target);
                        fx.RailCharge(p, target - p, e.Flight > 0 ? e.Flight : .6f);
                        break;
                    }
                    case "clean":   // fixall: a base founded or re-founded clears its compound (server battlefield.clearBaseGround)
                    {
                        var c = new float3(e.Destination.X, 0, e.Destination.Z);
                        c.y = session.World.GroundHeight(c.x, c.z);
                        fx.CleanSweep(c, e.Radius > 0 ? e.Radius : 2.6f);
                        break;
                    }
                    case "impact":
                    {
                        var p = EventPoint(e, false, .01f);
                        if (!e.Airburst) units.NoteBlast(p, e.Radius, time);   // fb/deaths: men it kills are thrown away from it
                        if (!Near(p, reach)) break;
                        if (session.ActionRts && e.Weapon >= 0 && ProtocolDecoder.Str(session.Defs?["WEAPON_KEYS"]?[e.Weapon], "") is "airburst" or "flak" or "aam") { }   // aircombat: an AA missile bursts where its flight ends (EffectsRenderer.AAMissiles.cs)
                        else if (e.Airburst) { fx.AirBurst(p + new float3(0, IsAirTarget(e.Target) ? 0 : 1.6f, 0)); audioDirector?.Play("flak", p, 0.8f, 5f, 2, rts.Distance); }
                        // R48: a squad's hand grenade is drawn where the lob lands (EffectsRenderer GrenadeBurst), never as a shell's blast;
                        // its shoulder-fired rocket bursts at man scale
                        else if (e.Grenade) audioDirector?.Play("explosion", p, .45f, 3f, 2, rts.Distance);
                        // explosions lane (2026-12-22): the blast itself, by calibre, shared with the -fb-shots explosions lab
                        // (GameBootstrap.ExplosionShots.cs PresentBlastImpact)
                        else PresentBlastImpact(e.Weapon >= 0 ? ProtocolDecoder.Str(session.Defs?["WEAPON_KEYS"]?[e.Weapon], "") : "", p, e.Radius,
                            e.To >= 0 && e.To < world.Grid.N ? world.Biome[e.To] : 2, e.Rocket);
                        break;
                    }
                    case "hit":
                        if (store.TryGet(e.Target, out var victim) && victim.Owner == session.CivId)
                        { var vp = EventPoint(e, false, 0); hud?.NoteUnderFire(e.Target, new Vector3(vp.x, vp.y, vp.z), false, time); }
                    {
                        string struckType = store.TryGet(e.Target, out var struck) ? store.Types.Name(struck.TypeIndex) : "";
                        bool armour = struckType.Contains("tank") || struckType.Contains("car") || struckType.Contains("truck") || struckType.Contains("artillery")
                            || struckType == "mech_infantry" || struckType == "air_defense" || struckType == "missile_battery" || struckType == "exo_infantry";
                        // armour results on vehicles (server 'ar', world pass 2026-12-12): 1 bounced, 2 frontal, 3 side/rear penetration
                        // fb/upgrade1: a reactive tile blowing off (ra 1) or active protection shooting a rocket down (ra 2)
                        if (e.Reactive > 0)
                        {
                            var ap = EventPoint(e, false, .05f);
                            if (Near(ap, reach)) { var from = EventPoint(e, true, .05f); if (e.Reactive == 1) fx.ReactivePop(ap, from); else fx.ApsIntercept(ap, from); }
                        }
                        else if (armour && e.ArmourResult > 0)
                        {
                            var ap = EventPoint(e, false, .035f);
                            if (Near(ap, reach))
                            {
                                var from = EventPoint(e, true, .05f);
                                if (e.ArmourResult == 1) fx.Ricochet(ap, from); else fx.Penetration(ap, from, e.ArmourResult == 3);
                            }
                        }
                        else if (e.Armoured) { var ap = EventPoint(e, false, .035f); NoteUpgradeFx(3, ap); if (Near(ap, reach)) fx.ArmourSave(ap); }   // body armour saved a man (J)
                        if (e.Damage >= 8 && !(armour && e.ArmourResult == 1) && UnityEngine.Random.value < 0.5f)
                        {
                            var p = EventPoint(e, false, .035f);
                            if (Near(p, reach)) fx.BulletStrike(p, armour);   // R48: a round striking home never explodes (blasts come with 'impact')
                        }
                        if (UnityEngine.Random.value < .35f)
                        {
                            // Rounds striking home: ricochets off armour, thuds into earth or masonry.
                            var p = EventPoint(e, false, .03f);
                            bool masonry = e.To >= 0 && e.To < world.Grid.N && (e.To >> 3) < world.Urban.Length && world.IsUrban(e.To);
                            audioDirector?.Strike(p, armour, masonry, rts.Distance);
                        }
                        break;
                    }
                    case "bhit":
                    {
                        bool knownBuilding = session.Structures.Buildings.TryGetValue(e.Target, out var struckBuilding);
                        if (knownBuilding && struckBuilding.Owner == session.CivId)
                        { var bp = EventPoint(e, false, 0); hud?.NoteUnderFire(e.Target, new Vector3(bp.x, bp.y, bp.z), true, time); }
                        var p = EventPoint(e, false, .1f);
                        if (!Near(p, reach)) break;
                        // collapse as wide as the building really is (its recorded footprint; world pass 2026-12-12)
                        float collapseRadius = EffectsRenderer.BuildingRadius(knownBuilding ? struckBuilding.Type : null, .35f);
                        // R48: a hit is masonry dust and chips; a shell's or rocket's blast on the building comes with its own 'impact'
                        if (e.Outcome == "destroyed") fx.BuildingCollapse(p, collapseRadius); else fx.BulletStrike(p, false, true);
                        // trailer pass 3 (user: "a wall that crumbles in stages, not in one step"): a shell's hit on a wall piece
                        // brings a section of it down (a short dust fall at the hit) as its faces crack and its top breaks away
                        // (CityRenderer.Walls.cs damage bands), before the last hit drops the piece into rubble
                        if (e.Outcome != "destroyed" && knownBuilding && e.Damage >= 30 && IsWallPiece(struckBuilding.Type)) fx.BuildingCollapse(p, collapseRadius * .4f);
                        if (e.Outcome == "destroyed") audioDirector?.Collapse(p, collapseRadius, rts.Distance);   // world: crack, fall, settle
                        if (e.Outcome == "destroyed" && knownBuilding && IsWallPiece(struckBuilding.Type) && Near(p, Mathf.Max(30f, rts.Distance * 1.5f))) audioDirector?.Stinger("breach");   // fb/music
                        else audioDirector?.Strike(p, false, true, rts.Distance);
                        break;
                    }
                    case "kill":
                    {
                        if (HordeKill(e)) break;   // a Blight creature: ichor, not a soldier's fall (GameBootstrap.Horde.cs)
                        var p = EventPoint(e, false, 0);
                        p.y = world.GroundHeight(p.x, p.z);
                        var t = e.UnitType ?? "";
                        units.NoteCasualty(e.Target, t, e.Owner, p, world.Epoch, time, e.DeathVariant, e.Shooter > 0 || e.From >= 0 ? EventPoint(e, true, 0) : (float3?)null);   // art: death clip by cause; fb/deaths: away from the shooter
                        if (t.Contains("tank") || t.Contains("car") || t.Contains("truck") || t.Contains("buggy") || t.Contains("artillery") || t == "mech_infantry" || t == "exo_infantry" || t == "air_defense" || t == "missile_battery")
                        {
                            if (!session.ActionRts) fx.Wreck(p, UnityEngine.Random.value * 6.28f, 0.16f);
                            if (Near(p, reach))
                            {
                                float size = t.Contains("tank") || t.Contains("artillery") || t == "missile_battery" ? .22f : t.Contains("buggy") ? .12f : .17f;
                                fx.VehicleDestroyed(p, UnityEngine.Random.value * 6.28f, size, e.DeathVariant);   // dv: 2 burning wreck, 4 turret pop
                                audioDirector?.Play("explosion_big", p, 1f, 6f, 3, rts.Distance);
                                audioDirector?.Loss(p, e.Owner == session.CivId, rts.Distance);   // fb/music
                            }
                        }
                        else if (IsAircraftType(t)) PresentShotDown(e, t, p, reach);   // airflight: an aircraft destroyed in the air (GameBootstrap.Air.cs)
                        else if (!t.Contains("drone") && t != "fighter" && t != "jet_fighter" && t != "bomber" && t != "helicopter" && Near(p, reach))
                        {
                            fx.Blood(p, .075f);
                            audioDirector?.Casualty(p, rts.Distance);
                            audioDirector?.Loss(p, e.Owner == session.CivId, rts.Distance);   // fb/music: losses near the view drive the score
                        }
                        break;
                    }
                    case "demolish":
                    {
                        var p = EventPoint(e, false, 0);
                        string razedType = session.Structures.Buildings.TryGetValue(e.Target, out var razed) ? razed.Type : e.UnitType;
                        if (Near(p, reach)) { float rr = EffectsRenderer.BuildingRadius(razedType, .3f); fx.BuildingCollapse(p, rr); audioDirector?.Collapse(p, rr, rts.Distance); }
                        break;
                    }
                    case "mimpact":
                    {
                        // a strategic warhead or (half strength) a destroyed reactor: seen and heard from afar
                        var p = EventPoint(e, false, 0);
                        fx.Strategic(p, e.Half ? 0.5f : 1f, e.Half ? 0f : e.Radius);   // sized to the blast radius (r, NUKES.md)
                        KnockTrees(fx.LastShock);   // GameBootstrap.Shock.cs (effects pass)
                        if (e.Half) audioDirector?.Play("strategic", p, 1f, 60f, 5, rts.Distance);
                        else
                        {
                            // nuke pass (2026-12-13): the sound and the shock arrive after their travel time; the ground keeps the scars
                            float delay = audioDirector != null ? audioDirector.Nuke(p, fx.ViewFocus, rts.Distance) : 0f;
                            fx.NukeAftermath(p, e.Radius > 0 ? e.Radius : 7.5f, delay);
                        }
                        break;
                    }
                    case "mintercept": PresentIntercept(e); break;   // GameBootstrap.Shock.cs (effects pass)
                }
            }
            session.Events.Clear();
            UpdateGunRuns(Time.deltaTime);   // bursts in progress walk their impacts (GameBootstrap.GunRun.cs)
            UpdateNuke(Time.deltaTime);   // inbound sirens, fallout haze, armed silo steam (GameBootstrap.Nuke.cs)
            UpdateMapEvents(Time.deltaTime);   // storm fronts: minimap marks (GameBootstrap.MapEvents.cs)
            // a building model dropping to a worse destruction stage: a dust burst over the swap (CityRenderer.StagedModels.cs)
            if (city.StageDust.Count > 0)
            {
                foreach (var d in city.StageDust)
                {
                    var dustAt = new float3(world.Grid.NearX(d.x, rts.Focus.x), d.y, d.z);
                    if (Near(dustAt, reach)) fx.StageDust(dustAt, d.w);
                }
                city.StageDust.Clear();
            }
            // fb/construct: building sites (CityRenderer.Construction.cs): weld sparks and digging dust close up, and a structure's
            // completion (the scaffold struck: dust rolls off the site and a flash in the owner's colour)
            if (city.ConstructionFx.Count > 0)
            {
                foreach (var e in city.ConstructionFx)
                {
                    var at = new float3(world.Grid.NearX(e.At.x, rts.Focus.x), e.At.y, e.At.z);
                    if (e.Kind == 2)
                    {
                        // at most a few a second, and not from the operational view (a battle completes many at once)
                        if (rts.Distance < 40f && Time.unscaledTime >= constructionFxAt && Near(at, Mathf.Min(reach, 45f)))
                        {
                            constructionFxAt = Time.unscaledTime + .3f;
                            fx.CompletionDust(at, e.Radius); fx.UpgradeFlash(at, e.Radius, session.CivColor(e.Owner).xyz);   // fb/jank: pale settling dust, not the destruction burst
                            audioDirector?.Construction(2, at, rts.Distance);   // fixall: construction sounds
                        }
                    }
                    else if (e.Kind >= 3)
                    {
                        audioDirector?.Construction(e.Kind, at, rts.Distance);   // fixall: hammering, the crane; fb/buildfeel: 5 a placement, 6 a turret waking
                        if (e.Kind == 5 && rts.Distance < 40f) fx.CompletionDust(at, e.Radius);   // fb/buildfeel: a puff as the placed footprint settles
                    }
                    else if (rts.Distance < 16f && Near(at, Mathf.Min(reach, 30f)))
                    {
                        if (e.Kind == 0) fx.WeldSparks(at, .55f);
                        else fx.RubbleDust(at, atmosphere.WindMap, .1f);
                        audioDirector?.Construction(e.Kind, at, rts.Distance);   // fixall: the welder, the excavator
                    }
                }
                city.ConstructionFx.Clear();
            }
            // R23: an upgrade landing: a flash and settling scaffold dust over the new look
            if (session.Structures.Upgraded.Count > 0)
            {
                foreach (int raisedId in session.Structures.Upgraded)
                    if (session.Structures.Buildings.TryGetValue(raisedId, out var raisedB) && raisedB.HasPosition)
                    {
                        var raisedAt = new float3(world.Grid.NearX(raisedB.X, rts.Focus.x), 0, raisedB.Z);
                        if (Near(raisedAt, reach)) fx.UpgradeFlash(raisedAt, EffectsRenderer.BuildingRadius(raisedB.Type, .3f), session.CivColor(raisedB.Owner).xyz);
                    }
                session.Structures.Upgraded.Clear();
            }
            // burning buildings and burning wrecks
            fireAt -= Time.unscaledDeltaTime;
            if (fireAt <= 0)
            {
                fireAt = 0.15f;
                bool closeEnough = rts.Distance < 70f;
                foreach (var b in session.Structures.Buildings.Values)
                {
                    if (b.Tile < 0) continue;
                    // (workstream I) damage stages smoke and burn from the building's breaches
                    if (!b.Memory && city.DamageEmitters.TryGetValue(b.Id, out var hurtList) && UnityEngine.Random.value < .6f)
                        for (int hk = 0; hk < hurtList.Count; hk++)
                        {
                            var hurt = hurtList[hk];
                            var hurtAt = hurt.Pos; hurtAt.x = world.Grid.NearX(hurtAt.x, rts.Focus.x);
                            if (!Near(hurtAt, reach)) break;
                            // fb/battlefx: the breach pours a standing column (EffectsRenderer.Plumes.cs) instead of a thin puff
                            if (hurt.Fire) { fx.BreachFire(b.Id, hk, hurtAt, hurt.Size, b.Fire);   // fb/buildingfire: one lasting flame (EffectsRenderer.BuildingFire.cs)
                                fx.Plume(hurtAt + new float3(0, hurt.Size * .3f, 0), hurt.Size * .8f, EffectsRenderer.PlumeAsh); }
                            else if (SE.Runtime.PerfFlags.OffPlumes) fx.Smoke(hurtAt, atmosphere.WindMap, false, hurt.Size);
                            else fx.Plume(hurtAt, hurt.Size, EffectsRenderer.PlumeAsh);
                        }
                    if (b.Fire)
                    {
                        // a city wall or gate burns at its foot: the generic .12 lift hung a row of flames in the air over a gateway
                        // or a fallen section (fb/trailer2)
                        float lift = b.WallRadius > 0f ? .015f : .12f;
                        var p = b.HasPosition ? new float3(b.X, world.GroundHeight(b.X, b.Z) + lift, b.Z) : TileCentre(b.Tile, lift);
                        // fb/firelook: in stages by its damage, over its footprint (EffectsRenderer.BuildingFire.cs)
                        if (Near(p, reach)) { if (b.WallRadius > 0f) fx.Fire(p + Jitter(0.25f), 0.35f); else fx.BuildingFire(p, EffectsRenderer.FireRadius(city.FireKey(b), .3f), SE.Core.World.StructureStore.DamageBand(b.Hp), b.Id, b.HasPosition ? city.FireKey(b) : null, b.HasYaw ? b.Yaw : 0f); }
                        continue;
                    }
                    // working industry breathes: soot from stacks, steam from cooling towers
                    if (!closeEnough || !b.Done || b.Staffed == 0 && b.Owner == session.CivId) continue;
                    if (!city.Stacks.TryGetValue(b.Id, out var stacks) || UnityEngine.Random.value > 0.45f) continue;
                    var c = TileCentre(b.Tile, 0f);
                    if (!Near(c, Mathf.Min(reach, 45f))) continue;
                    foreach (var s in stacks)
                    {
                        // stacks are composed in the base image; bring them next to the camera
                        var sp = s.Pos; sp.x = world.Grid.NearX(sp.x, rts.Focus.x);
                        fx.Smoke(sp, atmosphere.WindMap, s.Steam, s.Size);
                    }
                }
                // fb/buildingfire: a building burned to the ground (the server's 'bkill', no 'bhit') comes down (EffectsRenderer.BurnSurface.cs)
                fx.SweepBurnRecords(burnStands ??= id => session.Structures.Buildings.ContainsKey(id));
                for (int wi = 0; wi < warzone.BurningWrecks.Count; wi++)   // fb/battlefx: fuel fires and an oily column (Plumes.cs); fb/buildingfire: from its own heading and type
                {
                    var p = warzone.BurningWrecks[wi];
                    if (Near(p, reach)) fx.WreckBurn(p, math.frac(p.x * 13.17f + p.z * 7.71f), wi < warzone.BurningWreckYaws.Count ? warzone.BurningWreckYaws[wi] : float.NaN, wi < warzone.BurningWreckTypes.Count ? warzone.BurningWreckTypes[wi] : null);
                }
                // fb/rubble: burnt-out wrecks smoulder a while (a thin grey thread), and fresh rubble drifts dust as it settles
                foreach (var p in warzone.SmoulderingWrecks) if (UnityEngine.Random.value < .35f && Near(p, Mathf.Min(reach, 50f))) { if (SE.Runtime.PerfFlags.OffPlumes) fx.Smoke(p, atmosphere.WindMap, false, .16f); else fx.Plume(p, .16f, EffectsRenderer.PlumeThread); }
                // fb/battlefx: fresh ruins smoke and drift masonry dust for their first four minutes (WarzoneRenderer.Rubble.cs SmokingRubble)
                if (!SE.Runtime.PerfFlags.OffPlumes) foreach (var p in warzone.SmokingRubble) if (UnityEngine.Random.value < .7f && Near(p.xyz, Mathf.Min(reach, 60f))) fx.Plume(p.xyz, p.w, EffectsRenderer.PlumeRuin, p.w > .3f ? 1f : .7f);
                if (!SE.Runtime.PerfFlags.OffFieldSmoke) foreach (var sf in warzone.SmokeFields) if (Near(sf.xyz, Mathf.Min(reach, 60f))) fx.FieldSmoke(sf.xyz, sf.w);   // fb/fxweak: a fought-over area's lasting smoke (visual only)
                foreach (var p in warzone.DustingRubble) if (UnityEngine.Random.value < .3f && Near(p, Mathf.Min(reach, 45f))) fx.RubbleDust(p, atmosphere.WindMap, .3f);
                if (rts.Distance < 32)
                {
                    int budget = 0, kicks = 0;
                    for (int slot = 0; slot < store.SlotCount && budget < 24; slot++)
                    {
                        ref var unit = ref store.Records[slot];
                        if (!unit.InUse) continue;
                        string type = store.Types.Name(unit.TypeIndex);
                        // fb/infantryanim (user: "the infantry leave wheels tracks, they should not"): foot units by the server's move
                        // class 'infantry' (the repair drone team too; the IFVs mech_infantry and exo_infantry are vehicles). Foot units
                        // lay no tread or tyre marks and no exhaust: where troops walked shows in the GPU grass trample (GrassTrample.cs).
                        // -perf-off footmarks: the old rule (squads trampled a line of marks, the IFVs too; the before frames)
                        bool oldMarks = SE.Runtime.PerfFlags.OffFootMarks;
                        bool foot = oldMarks ? type.Contains("squad") || type.Contains("infantry") || type == "engineer" || type == "militia" || type == "anti_armor" || type == "special_forces" || type == "mortar_team" : IsFoot(unit.TypeIndex, type);
                        if ((oldMarks || !foot) && IsAirTarget(unit.Id)) continue;
                        if (foot)
                        {
                            // a pinned squad (server suppression 2-3, unit flag bits 20-21): rounds kicking up the dirt around it
                            int suppression = (unit.Flags >> 20) & 3;
                            // R51: a squad dug in leaves its foxholes (EffectsRenderer.Foxholes.cs; stamped once per level and spot)
                            int dug = SE.Core.Units.UnitFlags.Dug(unit.Flags);
                            if (oldMarks && unit.Motion.Present && budget < 24 && units.TryGetPosition(store, unit.Id, out var walk)) { var wp = new float3(walk.x, world.GroundHeight(walk.x, walk.y), walk.y); if (Near(wp, 12)) { fx.TrampleMark(unit.Id, wp, new float3(unit.Motion.Vx, 0, unit.Motion.Vz), atmosphere.Wet); budget++; } }
                            if (dug > 0 && units.TryGetDigFrame(store, unit.Id, out var hole, out float digYaw, out int digMen) && Near(new float3(hole.x, 0, hole.y), 24)) fx.Foxholes(unit.Id, hole, dug, atmosphere.Wet, digYaw, digMen, UnitRenderer.SandyGround(world, hole.x, hole.y));
                            if (suppression >= 2 && kicks < 12 && units.TryGetPosition(store, unit.Id, out var sq))
                            {
                                var at = new float3(sq.x, world.GroundHeight(sq.x, sq.y), sq.y);
                                if (Near(at, 17)) { fx.SuppressionKicks(at, suppression, at.y); audioDirector?.SuppressionCrack(at, suppression, rts.Distance); kicks++; }
                            }
                            continue;
                        }
                        if (!unit.Motion.Present || !oldMarks && type.StartsWith("blight_", StringComparison.Ordinal)) continue;   // the Blight's creatures walk too: no exhaust or ruts
                        if (!units.TryGetPosition(store, unit.Id, out var xz)) continue;
                        var position = new float3(xz.x, world.GroundHeight(xz.x, xz.y), xz.y);
                        if (!Near(position, 17)) continue;
                        fx.EngineTrail(position, new float3(unit.Motion.Vx, 0, unit.Motion.Vz), unit.Hp < 35, atmosphere.Rain < .35f);
                        fx.VehicleFx(position, new float3(unit.Motion.Vx, 0, unit.Motion.Vz), unit.Hp, atmosphere.Rain < .35f, unit.Id, units.HullYaw(store, unit.Id), type);   // trailer pass 4 vehfx (fb/buildingfire: id, heading, type)
                        fx.TrackMark(unit.Id, position, new float3(unit.Motion.Vx, 0, unit.Motion.Vz), type.Contains("tank") || type.Contains("artillery") ? .16f : .12f, atmosphere.Wet);   // tracks and ruts (world pass)
                        budget++;
                    }
                }
            }
        }

        /// <summary>fb/infantryanim: a foot unit (the server's move class 'infantry', actionDefinitions.js: the squads, the engineer, the
        /// repair drone team; the IFVs are 'tracked'), which leaves no vehicle marks. Cached per type index once the definitions are in.</summary>
        bool IsFoot(int typeIndex, string type)
        {
            if (typeIndex >= 0 && typeIndex < footMove.Length && footMove[typeIndex] != 0) return footMove[typeIndex] > 0;
            var defs = session.Defs?["UNITS"];
            if (defs == null) return type == "rifle_squad" || type == "militia" || type == "engineer" || type == "anti_armor" || type == "mortar_team" || type == "special_forces" || type == "repair_drone_team";
            bool foot = ProtocolDecoder.Str(defs[type]?["move"]) == "infantry";
            if (typeIndex >= 0) { if (typeIndex >= footMove.Length) Array.Resize(ref footMove, typeIndex + 16); footMove[typeIndex] = (sbyte)(foot ? 1 : -1); }
            return foot;
        }
        sbyte[] footMove = new sbyte[0];   // per type index: 1 foot, -1 not, 0 not looked up yet

        bool IsAirTarget(int id)
        {
            var store = session.Units;
            if (!store.TryGet(id, out var r)) return false;
            var t = store.Types.Name(r.TypeIndex);
            return t == "helicopter" || t == "fighter" || t == "jet_fighter" || t == "bomber" || t.Contains("drone");
        }

        float3 Jitter(float r) => new float3(UnityEngine.Random.Range(-r, r), 0, UnityEngine.Random.Range(-r, r));

        float3 TileCentre(int tile, float lift)
        {
            var g = session.World.Grid;
            if (tile < 0 || tile >= g.N) return new float3(rts.Focus.x, -100, rts.Focus.z);
            float x = g.CenterX(tile), z = g.CenterZ(tile);
            return new float3(x, session.World.GroundHeight(x, z) + lift, z);
        }

        float3 UnitOrTile(int id, int tile, float lift)
        {
            if (id > 0 && units.TryGetPosition(session.Units, id, out var xz))
                return new float3(xz.x, session.World.GroundHeight(xz.x, xz.y) + lift, xz.y);
            return TileCentre(tile, lift);
        }

        bool Near(float3 p, float reach)
        {
            float dx = session.World.Grid.DxWrap(rts.Focus.x, p.x), dz = p.z - rts.Focus.z;
            return dx * dx + dz * dz < reach * reach;
        }

        void OnDestroy()
        {
            terrain?.Dispose(); grassField?.Dispose(); city?.Dispose(); warzone?.Dispose(); units?.Dispose(); fx?.Dispose(); wildlife?.Dispose(); fog?.Dispose(); shroud?.Dispose(); ground?.Dispose(); relief?.Dispose();
            atmosphere?.Dispose(); weather?.Dispose(); audioDirector?.Dispose(); commander?.Dispose(); DisposeHorde();
            net?.Dispose();
            session?.World.Dispose();
        }

        void OnApplicationQuit() { if (phase != Phase.Stress) SocialPlatform.Current.Shutdown(); }

        // ------------------------------------------------------------------ diagnostics overlay (F3)
        GUIStyle small, box;
        string diagText = "";
        float diagAt;

        void OnGUI()
        {
            if (!(showDiag || phase == Phase.Stress) || hideUi) return;
            if (small == null)
            {
                small = new GUIStyle(GUI.skin.label) { fontSize = 12, wordWrap = true, normal = { textColor = new Color(0.85f, 0.88f, 0.84f) } };
                var bg = new Texture2D(1, 1); bg.SetPixel(0, 0, new Color(0.05f, 0.08f, 0.09f, 0.8f)); bg.Apply();
                box = new GUIStyle(GUI.skin.box) { normal = { background = bg } };
            }
            if (time > diagAt) { diagAt = time + 0.25f; diagText = Diagnostics(); }
            GUI.Box(new Rect(Screen.width - 446, 48, 438, 236), GUIContent.none, box);
            GUI.Label(new Rect(Screen.width - 438, 54, 424, 226), diagText, small);
            PerfReadoutGUI();   // scale pass: performance readout (GameBootstrap.Scale.cs)
        }

        string Diagnostics()
        {
            var sb = new StringBuilder(256);
            var f = recent.Frames;
            sb.Append("FPS ").Append((1000.0 / Mathf.Max(0.01f, (float)f.Average())).ToString("0")).Append("   frame p50 ").Append(f.Percentile(0.5).ToString("0.0"))
              .Append(" p95 ").Append(f.Percentile(0.95).ToString("0.0")).Append(" p99 ").Append(f.Percentile(0.99).ToString("0.0")).Append(" ms   stalls>100ms ").Append(recent.Over100).Append('\n');
            sb.Append("units ").Append(session.Units.Count).Append(" drawn ").Append(units.Drawn).Append(" instances ").Append(units.Instances)
              .Append("   buildings ").Append(session.Structures.Buildings.Count).Append(" cells ").Append(city.CellCount).Append('\n');
            sb.Append("terrain chunks built ").Append(terrain.ChunksBuilt).Append(" dirty ").Append(terrain.DirtyCount).Append(" drawn ").Append(terrain.DrawnChunks)
              .Append("   particles ").Append(fx.Live).Append('\n');
            sb.Append("camera ").Append(rts.Distance.ToString("0")).Append("   snapshots ").Append(session.Snapshots).Append(" apply ").Append(session.ApplyMs.ToString("0.00")).Append(" ms\n");
            sb.Append("weather cloud ").Append(atmosphere.Cloud.ToString("0.00")).Append(" rain ").Append(atmosphere.Rain.ToString("0.00")).Append("   trenches ").Append(session.Trenches.Length).Append('\n');
            if (net != null)
            {
                sb.Append("net ").Append(net.State).Append(" proto ").Append(net.ProtocolVersion).Append(" [").Append(string.Join(",", net.Capabilities)).Append("] rtt ").Append(net.RttMs.ToString("0")).Append(" ms\n");
                sb.Append("backlog ").Append(net.Link.Backlog).Append(" decode ").Append(net.Link.LastDecodeMs.ToString("0.0")).Append(" ms  in ").Append((net.Link.BytesIn / 1048576.0).ToString("0.0")).Append(" MB\n");
                sb.Append("commands in flight ").Append(net.Commands.InFlight).Append("  ack p95 ").Append(net.Commands.AckMs.Percentile(0.95).ToString("0")).Append(" ms  timeouts ").Append(net.Commands.Timeouts).Append('\n');
            }
            sb.Append("GPU ").Append(SystemInfo.graphicsDeviceName).Append("  ").Append(InputFacade.KeyLabel("diagnostics")).Append(" readout  ").Append(InputFacade.KeyLabel("toggle_hud")).Append(" hide");
            return sb.ToString();
        }
    }

    /// <summary>A scripted camera path for repeatable benchmarks (pan, zoom, orbit, seam crossing).</summary>
    public sealed class CameraTour
    {
        struct Leg { public string Name; public int From, To; public float D0, D1, YawSpeed, Seconds; public System.Action OnStart; }
        readonly List<Leg> legs = new List<Leg>();
        readonly SE.Core.World.HexGrid grid;
        int index = -1;
        float t;

        public CameraTour(SE.Core.World.HexGrid g) { grid = g; }

        /// <summary>to = -1 sweeps east by 1.2 world periods (crossing the wrap seam).</summary>
        public CameraTour Add(string name, int from, int to, float d0, float d1, float yawSpeed, float seconds, System.Action onStart = null)
        {
            legs.Add(new Leg { Name = name, From = from, To = to, D0 = d0, D1 = d1, YawSpeed = yawSpeed, Seconds = seconds, OnStart = onStart });
            return this;
        }

        public void Update(float dt, RtsCamera cam, out string segment)
        {
            if (index < 0 || t >= legs[index].Seconds)
            {
                index = (index + 1) % legs.Count;
                t = 0;
                legs[index].OnStart?.Invoke();
            }
            var leg = legs[index];
            t += dt;
            float k = Mathf.SmoothStep(0, 1, Mathf.Clamp01(t / leg.Seconds));
            float ax = grid.CenterX(leg.From), az = grid.CenterZ(leg.From);
            float bx, bz;
            if (leg.To < 0) { bx = ax + grid.Period * 1.2f; bz = az; }
            else { bx = ax + grid.DxWrap(ax, grid.CenterX(leg.To)); bz = grid.CenterZ(leg.To); }
            cam.Focus = new Vector3(Mathf.Lerp(ax, bx, k), cam.Focus.y, Mathf.Lerp(az, bz, k));
            cam.Distance = cam.TargetDistance = Mathf.Lerp(leg.D0, leg.D1, k);
            cam.Yaw += leg.YawSpeed * dt;
            cam.Apply();
            segment = leg.Name;
        }
    }
}
