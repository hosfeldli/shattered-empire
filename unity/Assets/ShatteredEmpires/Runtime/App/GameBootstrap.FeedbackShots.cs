using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Military;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Feedback-pass staged screenshots (perf lane, 2026-12-19; visfix lane: clean frames, aircraft follow, fire stages;
    /// inert unless launched with -fb-shots FOLDER). Starts a sandbox (seed 3 unless -seed is given) on a local server,
    /// stages the server's 'fbshots' scenario (server/sim/devFeedbackScenario.js: a barracks on your base, two of your
    /// missile batteries, Warthogs and Fighter Jets on an enemy group, two flamethrower squads burning out an enemy pair,
    /// a burning forest) and frames, as PNGs:
    ///   base_grid                      your barracks selected: the 4x4 upgrade grid (full window, interface included)
    ///   flamer_N                       a flamethrower squad firing, close
    ///   himars_N                       the batteries deploying and launching (a rapid series: keep the launch frames)
    ///   warthog_N / jet_N              a close follow of a Warthog / a Fighter Jet in flight
    ///   wildfire_battle_N              the fire mid-spread at battle zoom; wildfire_close_N the burning ground close up
    ///   rivers_battle / rivers_operational / rivers_far   the map's rivers at three zooms
    ///   strategic_fire / operational_fire                the fire from far out
    ///   burnt_fresh / burnt_smoulder / burnt_border / burnt_cold   burnt ground: just out, smouldering, its edge, cooled
    /// then quits. Every frame but base_grid is the game camera alone (no interface), rendered at the window size (at least
    /// 1600 wide), and an aircraft is re-aimed at its drawn position and altitude in the same frame it is rendered, so a
    /// jet stays in frame. -fb-only a,b,c limits the run to those groups (base, flamer, himars, warthog, jet, wildfire,
    /// rivers, strategic, burnt, flares (fb/flares: a helicopter's flare salvos, close and far), benchmire: the Mire heap and the Worm, HordeBench scenes, 2026-12-20; benchpile: the Mire piled against a building, a wall and trees), e.g. "-fb-only jet" to re-capture the Fighter Jet alone. tools/fb-shots.mjs runs it in
    /// one command (server, player, cleanup).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        bool fbShotsStarted;
        JObject fbStage;
        float fbHimarsLaunch = -1f;   // the realtime of the last HIMARS launch the client presented (the "launch" event)
        float fbArtyLaunch = -1f; int fbArtyShooter = -1; string fbArtyWeapon;   // fb/jank: the last gun launch presented (group 'arty')
        int fbHimarsShooter = -1;     // airhimars: and the battery that fired it
        float fbRailLaunch = -1f; int fbRailShooter = -1;   // fb/heli: the last round the client launched from an aircraft's rail, and its shooter
        // shots2 (2026-12-20): the Mire run ('fbmire'): the last Worm event (rise / impact / erupt / swat / die) and Spore
        // Spire glob, as the client presented them (GameBootstrap.Horde.cs HordeEvents)
        float fbWormAt = -1f, fbGlobAt = -1f, fbGlobFlight;
        // fb/flares (2026-12-21): the last flare salvo the client presented (GameBootstrap.Air.cs PresentFlares): when, where
        // (map point at its drawn height) and the aircraft's heading
        float fbFlareAt = -1f, fbFlareHeading;
        float3 fbFlareP;
        string fbWormType = "";
        // blightfx (2026-12-22): the last shell blast in the Mire ('throw') and spire death, as presented
        float fbThrowAt = -1f, fbSpireDieAt = -1f;
        Vector3 fbThrowP, fbSpireDieP;
        Vector3 fbWormP, fbGlobFrom, fbGlobTo;

        void FbHordeEvent(CombatEvent e, float3 p)
        {
            if (e.Outcome == "throw") { fbThrowP = new Vector3(p.x, 0, p.z); fbThrowAt = Time.realtimeSinceStartup; }
            else if (e.Outcome == "spire" && (e.UnitType == "die" || e.UnitType == "wither")) { fbSpireDieP = new Vector3(p.x, 0, p.z); fbSpireDieAt = Time.realtimeSinceStartup; }
            if (e.Outcome == "worm") { fbWormType = e.UnitType ?? ""; fbWormP = new Vector3(p.x, 0, p.z); fbWormAt = Time.realtimeSinceStartup; }
            else if (e.Outcome == "glob" && e.HasDestination)
            {
                fbGlobFrom = e.HasOrigin ? new Vector3(e.Origin.X, 0, e.Origin.Z) : new Vector3(p.x, 0, p.z);
                fbGlobTo = new Vector3(e.Destination.X, 0, e.Destination.Z);
                fbGlobFlight = e.Flight; fbGlobAt = Time.realtimeSinceStartup;
            }
        }

        /// <summary>Awake: -fb-shots implies a sandbox match on seed 3 and the 'fbshots' staging.</summary>
        void PrepareFeedbackShots()
        {
            if (!opts.Has("fb-shots")) return;
            opts.Default("mode", "sandbox");
            opts.Default("seed", "3");
            opts.Default("battle", "fbshots");
        }

        /// <summary>StageBattle's reply for 'fbshots': keep the staging and run the capture instead of the battle orders.</summary>
        bool TakeFeedbackStage(JObject scenario)
        {
            if (battleKey != "fbshots" && battleKey != "fbart" && battleKey != "fbroads" && battleKey != "fbmire" && battleKey != "fbmoves" && battleKey != "fbfx" && battleKey != "fbclaim" && battleKey != "fbreward" && battleKey != "fbref" && battleKey != "fbridge" && battleKey != "fbveh" && battleKey != "fbruins" && battleKey != "fbrazed" && battleKey != "fbrazedold" && battleKey != "fbmev" && battleKey != "fbbldfire" && battleKey != "fbmevoff" && battleKey != "fbreport" && battleKey != "fbturret" && battleKey != "fbturretoff" && battleKey != "fbreadable" && battleKey != "fbbridges" && battleKey != "fbinfra" && battleKey != "fbwalls" && battleKey != "fbbase1" && battleKey != "fbrubble" && battleKey != "fbrubbleold" && battleKey != "fbbattlefx" && battleKey != "fbconstruct" && battleKey != "fbflames" && battleKey != "fbfirelate" && battleKey != "fbarty" && battleKey != "fbally" && battleKey != "fbupgrades" && battleKey != "fbqa" && battleKey != "fbair" && battleKey != "fbaircombat" && battleKey != "fbrecap" && battleKey != "fbexit" && battleKey != "fbsamroof2" && battleKey != "fbsitefog" && battleKey != "fbwallstide" && battleKey != "fbforest" && battleKey != "fbcrater" && battleKey != "fbairflight" && battleKey != "fbbombrun" && battleKey != "fbinfantry") return false;   // rcpolish: its three stagings
            fbStage = scenario?["fb"] as JObject;
            if (!fbShotsStarted && opts.Has("fb-shots")) { fbShotsStarted = true; StartCoroutine(FeedbackShots()); }
            return true;
        }

        /// <summary>The Mire shots' centre: open, dry, seen land within 12 units of a point (the most of it in a 4-unit disc, the flattest).</summary>
        Vector3 MireSpot(Vector3 near)
        {
            var w = session.World; var g = w.Grid;
            Vector3 best = near; float bestScore = float.MinValue;
            for (int iz = -4; iz <= 4; iz++)
                for (int ix = -4; ix <= 4; ix++)
                {
                    var c = near + new Vector3(ix * 3f, 0, iz * 3f);
                    if (c.z < 6f || c.z > g.H * 1.5f - 6f) continue;
                    int land = 0, n = 0; float lo = float.MaxValue, hi = float.MinValue;
                    for (int k = 0; k < 40; k++)
                    {
                        float a = k * 2.39996f, r = 4.5f * Mathf.Sqrt((k + .5f) / 40f);
                        float x = c.x + Mathf.Cos(a) * r, z = c.z + Mathf.Sin(a) * r;
                        int t = g.TileAt(x, z);
                        n++;
                        if (t < 0 || w.IsSea(t) || w.IsLake(t) || w.IsRiver(t) || w.IsUrban(t) || !w.IsSeen(t)) continue;
                        land++;
                        float y = w.GroundHeight(x, z); lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                    }
                    float score = land / (float)n - (land > 0 ? (hi - lo) * .5f : 0f) - (ix * ix + iz * iz) * .002f;
                    if (score > bestScore) { bestScore = score; best = c; }
                }
            return best;
        }

        IEnumerator FeedbackShots()
        {
            string dir = opts.Get("fb-shots");
            if (string.IsNullOrEmpty(dir) || dir == "1") dir = Path.Combine(Application.persistentDataPath, "fb-shots");
            Directory.CreateDirectory(dir);
            string only = "," + opts.Get("fb-only", "").Replace(" ", "") + ",";
            // the 'fbmire' staging (-battle fbmire -objective horde) runs the mire* groups, the 'fbshots' staging the others
            bool mireRun = battleKey == "fbmire";
            // claimunseen (2026-12-20): the 'fbclaim' staging (-battle fbclaim) runs the claim group alone
            // miremoves (2026-12-22): the 'fbmoves' staging (-battle fbmoves -objective horde) runs the moves group
            // mapevents (2026-12-22): the 'mev' group runs under either map-events staging ('fbmev' with the events, 'fbmevoff' without)
            string RunOf(string group) => group == "unitexit" ? "fbexit" : group == "aircombat" ? "fbaircombat" : group == "airctl" ? "fbair" : group == "upgrades" ? "fbupgrades" : group == "allybuild" ? "fbally" : group == "arty" ? "fbarty" : group == "flames" ? "fbflames" : group == "bldfire" ? "fbbldfire" : group == "construct" ? "fbconstruct" : group == "battlefx" || group == "fxweak" || group == "craters" ? "fbbattlefx" : group == "rubble" ? (battleKey == "fbrubbleold" ? "fbrubbleold" : "fbrubble") : group == "walls" ? "fbwalls" : group == "baseground" ? "fbbase1" : group == "mev" ? (battleKey == "fbmevoff" ? "fbmevoff" : "fbmev") : group == "turret" ? (battleKey == "fbturretoff" ? "fbturretoff" : "fbturret") : group.StartsWith("mire") ? "fbmire" : group == "claim" ? "fbclaim" : group == "moves" ? "fbmoves" : group == "blightfx" ? "fbfx" : group == "reward" ? "fbreward" : group == "ref" || group == "ocean" || group == "daynight" ? "fbref" : group == "roads" ? (battleKey == "fbroads" ? "fbroads" : "fbref") : group == "ridge" || group == "basewide" ? "fbridge" : group == "veh" || group == "bodycam" || group == "deaths" ? "fbveh" : group == "ruins" || group == "ruindrive" ? "fbruins" : group == "razed" ? (battleKey == "fbrazedold" ? "fbrazedold" : "fbrazed") : group == "counters" || group == "report" ? "fbreport" : group == "readable" || group == "icons" || group == "daynightfight" ? "fbreadable" : group == "art" ? "fbart" : group == "bridges" ? "fbbridges" : group == "infra" ? "fbinfra" : "fbshots";
            bool Want(string group) => RunOf(group) == battleKey && (only == ",," || only.Contains("," + group + ","));
            float started = Time.realtimeSinceStartup;
            var g = session.World.Grid;
            rts.FollowTarget = null;
            rts.UserControl = false;
            reviewCapturing = true;
            // fb/polishfx: -fb-weather clear|snowclear|snow|... forces a weather over the whole map for the run (Showcase.Weather)
            if (opts.Get("fb-weather", "").Length > 0) Debug.Log("FB-SHOTS " + ShowcaseWeather(opts.Get("fb-weather", "")));
            UnitRenderer.CaptureHideRings = true;   // no team / stance rings under the subjects
            Debug.Log("FB-SHOTS staged: " + fbStage);
            if (battleKey == "fbqa") yield return QaChecks(dir, only);   // fb/qamove: order and selection checks (GameBootstrap.QaChecks.cs)
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            int[] Ids(string key) { var a = fbStage?[key] as JArray; var r = new int[a?.Count ?? 0]; for (int i = 0; i < r.Length; i++) r[i] = (int)a[i]; return r; }
            var field = P(fbStage?["field"]);
            var fire = fbStage?["fire"] is JObject ? P(fbStage["fire"]) : (Vector3?)null;
            int barracks = fbStage?["barracks"]?.Type == JTokenType.Integer ? (int)fbStage["barracks"] : -1;
            fbHimarsLaunch = -1f;
            int[] himars = Ids("himars"), warthog = Ids("warthog"), jet = Ids("jet"), flamers = Ids("flamers"), burnt = Ids("burnt"), technical = Ids("technical");
            int himarsTarget = fbStage?["himarsTarget"]?.Type == JTokenType.Integer ? (int)fbStage["himarsTarget"] : -1;
            int[] turnBattery = Ids("himarsTurn"), foeAir = Ids("foeAir"), heliIds = Ids("heli"), bomberIds = Ids("bomber");   // airhimars
            int[] aaIds = Ids("aa"), aaAir = Ids("aaAir");   // aamodel: the two SPAAGs and the helicopter they fire at
            void Cam(Vector3 f, float d, float yaw, float pitch = -1f) { rts.PitchOverride = pitch; f.y = session.World.GroundHeight(f.x, f.z); rts.Focus = f; rts.Distance = rts.TargetDistance = d; rts.Yaw = yaw; rts.Apply(); }
            // flame2: each wait also measures the frame rate over it (logged with the next shot)
            float waitFps = 0f;
            IEnumerator Wait(float s) { float start = Time.realtimeSinceStartup, until = start + s; int frames = 0; while (Time.realtimeSinceStartup < until) { frames++; yield return null; } waitFps = frames / Mathf.Max(1e-3f, Time.realtimeSinceStartup - start); }
            IEnumerator FreshVolley(int id) { float start = Time.realtimeSinceStartup; while (units.FlameAge(id, time) > .15f && Time.realtimeSinceStartup - start < 5f) yield return null; }
            IEnumerator Settle(float s) { yield return Wait(s); while (terrain.DirtyCount > 0) yield return null; }
            // the full window, interface included (the upgrade grid)
            IEnumerator WindowShot(string name) { yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png")); Debug.Log("FB-SHOTS " + name); yield return null; yield return null; }
            // the game camera alone, rendered now at the window size (at least 1600 wide)
            void Clean(string name)
            {
                int w = Mathf.Max(1600, Screen.width), h = Mathf.Max(900, Mathf.RoundToInt(w * Screen.height / (float)Mathf.Max(1, Screen.width)));
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                var shotPx = RenderShot(w, h);
                tex.SetPixels32(shotPx); tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                // blightfx: in a Mire run, the same shot with the server's truth over it (GameBootstrap.MireTruth.cs)
                if (hordeState.IsMire && hordeState.Mire.HasMass)
                {
                    PaintMireTruth(shotPx, w, h, name);
                    tex.SetPixels32(shotPx); tex.Apply();
                    File.WriteAllBytes(Path.Combine(dir, name + "_truth.png"), tex.EncodeToPNG());
                }
                Destroy(tex);
                Debug.Log("FB-SHOTS " + name + " (particles live " + fx.Live + ", skipped so far " + fx.Skipped + ", fps " + waitFps.ToString("0.0") + ")");
            }
            IEnumerator Shot(string name) { yield return null; Clean(name); yield return null; }
            Vector3? UnitAt(int id) => units.TryGetPosition(session.Units, id, out var xz) ? new Vector3(xz.x, 0, xz.y) : (Vector3?)null;
            Vector3? Between(int a, int b) { var pa = UnitAt(a); var pb = b >= 0 ? UnitAt(b) : null; return pa.HasValue && pb.HasValue && (pa.Value - pb.Value).sqrMagnitude < 16f ? (pa.Value + pb.Value) * .5f : pa; }
            // an aircraft at its drawn point and altitude: the focus goes where the line of sight through it meets the
            // ground, so it sits mid-frame (map z is Unity -z)
            bool AimAir(int id, float d, float yaw, float pitch)
            {
                if (!units.TryGetDrawnPoint(session.Units, id, out var xz, out float alt)) return false;
                var ground = new Vector3(xz.x, 0, xz.y);
                Cam(ground, d, yaw, pitch);
                float y = session.World.GroundHeight(ground.x, ground.z) + alt - rts.Focus.y;
                var fw = rts.Cam.transform.forward; float down = Mathf.Max(.15f, -fw.y), flat = new Vector2(fw.x, fw.z).magnitude;
                if (flat > 1e-3f) Cam(ground + new Vector3(fw.x / flat, 0, -fw.z / flat) * (y * flat / down), d, yaw, pitch);
                return true;
            }
            // a point h above the ground at a map point, mid-frame (as AimAir): the focus goes where the line of sight meets the ground
            void AimAt(Vector3 at, float h, float d, float yaw, float pitch)
            {
                Cam(at, d, yaw, pitch);
                float y = session.World.GroundHeight(at.x, at.z) + h - rts.Focus.y;
                var fw = rts.Cam.transform.forward; float down = Mathf.Max(.15f, -fw.y), flat = new Vector2(fw.x, fw.z).magnitude;
                if (flat > 1e-3f) Cam(at + new Vector3(fw.x / flat, 0, -fw.z / flat) * (y * flat / down), d, yaw, pitch);
            }
            // the view yaw that looks along a map direction (map z is Unity -z)
            float YawAlong(float dx, float dz) => Mathf.Atan2(dx, -dz) * Mathf.Rad2Deg;
            IEnumerator FollowAir(string prefix, int[] ids, int shots, float near, float farD, float pitchA, float pitchB)
            {
                if (ids.Length == 0) { Debug.Log("FB-SHOTS no " + prefix); yield break; }
                int k = 0;
                for (int tries = 0; k < shots && tries < shots * 6; tries++)
                {
                    int id = ids[tries % ids.Length];
                    // in flight only (a plane still on its pad, or landing, is not the shot)
                    if (!units.TryGetDrawnPoint(session.Units, id, out _, out float flying) || flying < .5f) { yield return Wait(.7f); continue; }
                    float d = k % 2 == 0 ? near : farD, yaw = 30f + k * 47f, pitch = k % 3 == 2 ? pitchB : pitchA;
                    // track for a moment (the view settles), then aim and render in the same frame
                    float until = Time.realtimeSinceStartup + .8f;
                    bool ok = true;
                    while (Time.realtimeSinceStartup < until && (ok = AimAir(id, d, yaw, pitch))) yield return null;
                    if (!ok || !AimAir(id, d, yaw, pitch)) continue;
                    Clean(prefix + "_" + k++);
                    yield return null;
                }
            }
            Vector3 TileAt(int t) => new Vector3(g.CenterX(t), 0, g.CenterZ(t));
            bool Burning(int t) { foreach (var f in session.Battlefield.Burning) if (f.Tile == t) return true; return false; }
            // the burnt-out hex (ash, not burning) nearest a point, or -1
            int BurntNear(Vector3 at)
            {
                int best = -1; float bestD = float.MaxValue;
                foreach (var b in session.Battlefield.Burnt)
                {
                    if (b.Tile < 0 || b.Tile >= g.N || !b.Burnt || b.Stage != 1 || Burning(b.Tile)) continue;
                    float dx = g.DxWrap(at.x, g.CenterX(b.Tile)), dz = g.CenterZ(b.Tile) - at.z, dd = dx * dx + dz * dz;
                    if (dd < bestD) { bestD = dd; best = b.Tile; }
                }
                return best;
            }
            // the burning hex nearest a point (the front moves away from where it was lit)
            Vector3? BurningNear(Vector3 at)
            {
                Vector3? best = null; float bestD = float.MaxValue;
                foreach (var f in session.Battlefield.Burning)
                {
                    if (f.Tile < 0 || f.Tile >= g.N) continue;
                    float dx = g.DxWrap(at.x, g.CenterX(f.Tile)), dz = g.CenterZ(f.Tile) - at.z, dd = dx * dx + dz * dz;
                    if (dd < bestD) { bestD = dd; best = TileAt(f.Tile); }
                }
                return best;
            }

            yield return Wait(4f);
            while (terrain.DirtyCount > 0) yield return null;

            // R. shoreline (2026-12-22): the fixed reference views for visual reviews ('fbref' staging, server
            // devFeedbackScenario.js stageRef; tools/fb-shots.mjs --scenario=ref runs every biome). Names <biome>_<view>:
            // the countryside behind the coast at tactical, operational and strategic zoom, the coast close (with units of
            // yours on the beach), along the shore and further out, a river crossing and a mountain range close up, a lake
            // when the map has one; then the frame time at three zooms and a full terrain rebuild (FB-SHOTS perf lines).
            if (Want("ref"))
            {
                var wm = session.World;
                string tag = opts.Get("biome", "auto");
                var coastP = fbStage?["coast"] is JObject ? P(fbStage["coast"]) : (Vector3?)null;
                var seaward = fbStage?["seaward"] is JObject so ? new Vector2((float)so["x"], (float)so["z"]) : new Vector2(1f, 0f);
                var home = P(fbStage?["home"]);
                // the nearest tile to home that matches, within reach (or -1)
                int Nearest(System.Func<int, bool> ok, Vector3 from, float reach = 1e9f)
                {
                    int best = -1; float bestD = reach * reach;
                    for (int t = 0; t < g.N; t++)
                    {
                        if (wm.Known[t] == 0 || !ok(t)) continue;
                        float dx = g.DxWrap(from.x, g.CenterX(t)), dz = g.CenterZ(t) - from.z, dd = dx * dx + dz * dz;
                        if (dd < bestD) { bestD = dd; best = t; }
                    }
                    return best;
                }
                bool SeaNear(int t) { for (int d = 0; d < 6; d++) { int n = g.Nb[t * 6 + d]; if (n >= 0 && wm.Known[n] != 0 && wm.IsSea(n)) return true; } return false; }
                if (!coastP.HasValue)
                {
                    int ct = Nearest(t => !wm.IsSea(t) && !wm.IsLake(t) && SeaNear(t), home);
                    if (ct >= 0) coastP = TileAt(ct);
                }
                var coast = coastP ?? home;
                float seaYaw = YawAlong(seaward.x, seaward.y), alongYaw = YawAlong(-seaward.y, seaward.x);
                // the countryside: three hexes inland of the coast (toward home when the coast has no clear seaward side)
                var land = coast - new Vector3(seaward.x, 0, seaward.y) * 5.2f;
                Debug.Log($"FB-SHOTS ref {tag}: look {SE.Runtime.UI.Minimap.BiomeLook}, home {home}, coast {coast} seaward {seaward}");
                IEnumerator View(string name, Vector3 at, float d, float yaw, float pitch = -1f, float settle = 2.5f)
                {
                    Cam(at, d, yaw, pitch); yield return Settle(settle); Cam(at, d, yaw, pitch); yield return Shot(tag + "_" + name);
                }
                yield return View("tactical", land, 5f, seaYaw + 25f);
                yield return View("operational", land, 22f, seaYaw + 25f);
                yield return View("strategic", land, 110f, 0f, -1f, 4f);
                // forest masses (2026-12-23): the whole map from above, centred (the world generator's woods and open ground)
                yield return View("map_overview", TileAt((g.H / 2) * g.W + g.W / 2), g.W * 1.55f, 0f, -1f, 4f);
                yield return View("coast_close", coast + new Vector3(seaward.x, 0, seaward.y) * .6f, 2.4f, alongYaw + 35f, 26f);
                yield return View("coast_units", coast, 1.8f, seaYaw - 30f, 30f);
                // grain check (2026-12-22): the same view two frames later; a difference of the pair shows per-frame noise
                yield return Shot(tag + "_coast_units_next");
                yield return View("coast_low", coast + new Vector3(seaward.x, 0, seaward.y) * .8f, 3.2f, alongYaw - 20f, 14f);
                yield return View("coast_tactical", coast, 7f, alongYaw + 60f);
                yield return View("coast_operational", coast, 18f, seaYaw);
                yield return View("coast_far", coast, 48f, seaYaw, -1f, 3f);
                // a river crossing (a road over it: a bridge or a ford), else the nearest river
                int rt = Nearest(t => wm.IsRiver(t) && wm.Road[t] != 0, land, 60f);
                if (rt < 0) rt = Nearest(t => wm.IsRiver(t), land, 80f);
                if (rt >= 0)
                {
                    yield return View("river_close", TileAt(rt), 3.4f, 30f, 32f);
                    yield return View("river_tactical", TileAt(rt), 8f, 30f);
                }
                else Debug.Log("FB-SHOTS ref: no river");
                // the mountain range: the highest mountain or peak hex within 50 of the countryside, framed from below it
                int mt = -1; float topY = float.MinValue;
                for (int t = 0; t < g.N; t++)
                {
                    if (wm.Known[t] == 0 || wm.Biome[t] < 9 || wm.Biome[t] > 10) continue;
                    float dx = g.DxWrap(land.x, g.CenterX(t)), dz = g.CenterZ(t) - land.z;
                    if (dx * dx + dz * dz > 2500f) continue;
                    float y = wm.Height[t] - Mathf.Sqrt(dx * dx + dz * dz) * .02f;
                    if (y > topY) { topY = y; mt = t; }
                }
                if (mt >= 0)
                {
                    yield return View("mountain_close", TileAt(mt), 7f, 200f, 24f);
                    yield return View("mountain_tactical", TileAt(mt), 14f, 20f);
                }
                else Debug.Log("FB-SHOTS ref: no mountain");
                int lt = Nearest(t => wm.IsLake(t), land, 80f);
                if (lt >= 0) yield return View("lake_tactical", TileAt(lt), 8f, 40f, 40f);
                // foliage lane (2026-12-22): a wood's edge (a forest hex with open ground beside it) close up, at tactical and
                // operational zoom, and rocks on the nearest hill or fell close up; the tree counts go in the perf lines
                bool OpenNear(int t) { for (int d = 0; d < 6; d++) { int n = g.Nb[t * 6 + d]; if (n >= 0 && wm.Known[n] != 0 && (wm.Biome[n] == 2 || wm.Biome[n] == 3)) return true; } return false; }
                int ft = Nearest(t => wm.Biome[t] == 4 && OpenNear(t), land, 70f);
                if (ft >= 0)
                {
                    yield return View("forest_close", TileAt(ft), 2.2f, 150f, 22f);
                    yield return View("forest_low", TileAt(ft), 1.4f, 60f, 12f);
                    yield return View("forest_tactical", TileAt(ft), 5f, 150f);
                    yield return View("forest_operational", TileAt(ft), 16f, 150f);
                    // fb/forestfloor (2026-12-26, user: the forest ground cover is too dark against the grass when zoomed out):
                    // the same wood's edge from far and strategic zoom
                    yield return View("forest_far", TileAt(ft), 40f, 150f, -1f, 3f);
                    yield return View("forest_strategic", TileAt(ft), 85f, 150f, -1f, 4f);
                    // fb/treelook (2026-12-29): the middle and far bands (36-260 from the eye: the impostors), an oblique middle
                    // view along the wood, and the same at night; then the frame time over the wood at close, middle and far zoom
                    yield return View("treelook_mid60", TileAt(ft), 60f, 150f, -1f, 3f);
                    yield return View("treelook_mid110", TileAt(ft), 110f, 150f, -1f, 3f);
                    yield return View("treelook_far160", TileAt(ft), 160f, 150f, -1f, 4f);
                    yield return View("treelook_far260", TileAt(ft), 260f, 150f, -1f, 4f);
                    yield return View("treelook_oblique", TileAt(ft), 30f, 110f, 16f, 3f);
                    yield return View("treelook_tactical", TileAt(ft), 9f, 200f, 30f, 3f);
                    {
                        int keepTod = atmosphere.TimeOfDay;
                        atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                        yield return View("treelook_night_mid60", TileAt(ft), 60f, 150f, -1f, 3f);
                        yield return View("treelook_night_tactical", TileAt(ft), 9f, 200f, 30f, 3f);
                        atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                    }
                    foreach (var (zoomName, d) in new[] { ("close", 6f), ("middle", 60f), ("far", 200f) })
                    {
                        Cam(TileAt(ft), d, 150f); yield return Settle(1.5f);
                        yield return Wait(5f);
                        Debug.Log($"FB-SHOTS perf treelook {tag} {zoomName}: {waitFps:0.0} fps, {1000f / Mathf.Max(.1f, waitFps):0.00} ms/frame, trees {terrain.TreeInstancesDrawn} (shadows {terrain.TreeShadowInstances})");
                    }
                }
                else Debug.Log("FB-SHOTS ref: no forest edge");
                // trees2 (vehicles lane, 2026-12-23): units at a wood's edge (staged by stageRef), framed from the open ground
                // looking into the trees, at tactical zoom and closer: how much of the ground and the units stays in view
                if (fbStage?["forestEdge"] is JObject fe)
                {
                    var fp = new Vector3((float)fe["x"], 0, (float)fe["z"]);
                    var op = new Vector3((float)fe["ox"], 0, (float)fe["oz"]);
                    var mid = Vector3.Lerp(fp, op, .38f); mid.y = fp.y;
                    float into = YawAlong(g.DxWrap(op.x, fp.x), fp.z - op.z);
                    yield return View("forest_units", mid, 5f, into);
                    yield return View("forest_units_close", mid, 2.4f, into + 20f, 30f);
                    // fb/treelook: the same with the staged units selected (canopy cutout, x-ray silhouettes), from deeper in
                    if (fbStage?["edgeUnits"] is JArray selUs && selUs.Count > 0)
                    {
                        units.Selected.Clear();
                        foreach (var id in selUs) units.Selected.Add((int)id);
                        yield return View("forest_units_selected", Vector3.Lerp(fp, op, .1f), 4f, into + 180f, 34f);
                        yield return View("forest_units_selected_close", mid, 2.4f, into + 20f, 30f);
                        units.Selected.Clear();
                    }
                    // foliage round 2 (2026-12-23): the body cam on the first squad as it walks into the wood (bodycam2's
                    // lens dither: leaves within a few metres of the lens must dissolve, grass and trees still drawn and depth-primed)
                    if (fbStage?["edgeUnits"] is JArray eus && eus.Count > 0)
                    {
                        int bcId = (int)eus[0];
                        net.Command(new JObject { ["c"] = "move", ["units"] = new JArray(bcId), ["point"] = new JObject { ["x"] = fp.x, ["z"] = fp.z } }, r => { });
                        yield return Wait(2.5f);
                        if (EnterBodyCam(bcId))
                        {
                            yield return Wait(1.6f); yield return Shot(tag + "_forest_bodycam_a");
                            yield return Wait(2.2f); yield return Shot(tag + "_forest_bodycam_b");
                            Debug.Log("FB-SHOTS ref " + tag + " forest bodycam fps " + waitFps.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                            ToggleBodyCam(-1); yield return Wait(.6f);
                        }
                        else Debug.Log("FB-SHOTS ref " + tag + ": cannot open the body cam on " + bcId);
                    }
                }
                else Debug.Log("FB-SHOTS ref: no staged forest edge");
                int kt = Nearest(t => wm.Biome[t] == 8 || wm.Biome[t] == 9, land, 70f);
                if (kt >= 0) yield return View("rocks_close", TileAt(kt), 2.4f, 110f, 26f);
                else Debug.Log("FB-SHOTS ref: no hill");
                // foliage2 (2026-12-23): open meadow (a grass or plains hex with no wood beside it) close and low for the
                // grass, and the home base's edge for the shrubs and hedgerows round it
                bool WoodNear(int t) { for (int d = 0; d < 6; d++) { int n = g.Nb[t * 6 + d]; if (n >= 0 && wm.Biome[n] == 4) return true; } return false; }
                int mw = Nearest(t => (wm.Biome[t] == 2 || wm.Biome[t] == 3) && !WoodNear(t) && wm.Road[t] == 0 && !wm.IsRiver(t) && (new Vector2(g.DxWrap(home.x, g.CenterX(t)), g.CenterZ(t) - home.z)).sqrMagnitude > 36f, land, 70f);   // clear of the base
                if (mw >= 0)
                {
                    yield return View("meadow_close", TileAt(mw), 2.2f, 70f, 24f);
                    yield return View("meadow_low", TileAt(mw), 1.4f, 200f, 12f);
                }
                else Debug.Log("FB-SHOTS ref: no meadow");
                yield return View("base_edge", home + new Vector3(1.6f, 0, -1.2f), 3.2f, 300f, 28f);
                // lighting pass (2026-12-22): the biome's dawn, dusk and night presets (Atmosphere time of day), the
                // countryside at tactical zoom and the units on the coast; then back to the day for the perf lines
                {
                    int keepTod = atmosphere.TimeOfDay;
                    for (int tod = 0; tod < 4; tod++)
                    {
                        if (tod == 1) continue;
                        atmosphere.TimeOfDay = tod; atmosphere.GameplayMood();
                        string tn = SE.Runtime.Effects.Atmosphere.TimeOfDayNames[tod];
                        yield return View("tactical_" + tn, land, 5f, seaYaw + 25f, -1f, 4f);
                        yield return View("coast_units_" + tn, coast, 1.8f, seaYaw - 30f, 30f);
                    }
                    atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                }
                // the frame time at three zooms over the coast, and a full rebuild of every terrain chunk (the Burst jobs)
                foreach (var (zoomName, d) in new[] { ("tactical", 6f), ("operational", 22f), ("strategic", 110f) })
                {
                    Cam(coast, d, alongYaw + 60f); yield return Settle(1.5f);
                    yield return Wait(5f);
                    Debug.Log($"FB-SHOTS perf ref {tag} {zoomName}: {waitFps:0.0} fps, {1000f / Mathf.Max(.1f, waitFps):0.00} ms/frame, trees {terrain.TreeInstancesDrawn} (shadows {terrain.TreeShadowInstances}), rocks {terrain.RockInstancesDrawn}, grass {terrain.GrassInstancesDrawn}");
                }
                {
                    float t0 = Time.realtimeSinceStartup;
                    terrain.MarkAllDirty();
                    yield return null;
                    while (terrain.DirtyCount > 0) yield return null;
                    Debug.Log($"FB-SHOTS perf ref {tag} terrain rebuild: {(Time.realtimeSinceStartup - t0) * 1000f:0} ms for {terrain.ChunksFinished} chunks finished in total");
                }
                rts.PitchOverride = -1f;
            }

            // shoreline roads pass (2026-12-23): the open-country roads ('fbref' staging; only when asked for:
            // --scenario=ref --only=roads, any --seed). A measured audit first (CityRenderer.AuditCountryRoads: the road
            // surface against the ground, one-sided edges, class steps), then the problem spots it finds and the kinds of
            // road worth a look near home: a base's access roads, a country junction, a bend, the steepest road edge, a dead
            // end, a dirt lane close and low, a river crossing, and the network at operational zoom. Names roads_<biome>_<spot>.
            if (RunOf("roads") == battleKey && only.Contains(",roads,"))
            {
                var wm = session.World;
                string tag = "roads_" + opts.Get("biome", "auto");
                var home = P(fbStage?["home"]);
                var near = new float2(home.x, home.z);
                // artaudit 2026-12-23: -fb-roads-reach N widens the audit and the spot search (the sandbox maps have few country roads near home)
                float reach = float.TryParse(opts.Get("fb-roads-reach", "40"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var rr) ? rr : 40f;
                var audit = city.AuditCountryRoads(near, reach);
                Debug.Log($"FB-SHOTS roads audit {tag}: pieces {audit.Pieces}, compound lanes {audit.CompoundLanes}, samples {audit.Samples}, "
                    + $"sunk>{SE.Runtime.Cities.CityRenderer.AuditSink:0.000} {audit.Sunk} ({100f * audit.Sunk / Mathf.Max(1, audit.Samples):0.00}%) max {audit.MaxSink:0.000} at {audit.SinkAt}, "
                    + $"floating>{SE.Runtime.Cities.CityRenderer.AuditFloat:0.000} {audit.Floating} ({100f * audit.Floating / Mathf.Max(1, audit.Samples):0.00}%) max {audit.MaxFloat:0.000} at {audit.FloatAt}, "
                    + $"mean |road-ground| {audit.MeanAbs:0.0000}, one-sided edges {audit.OneSided}, class steps {audit.ClassSteps}, dead ends {audit.DeadEnds}, "
                    + $"kinks>{SE.Runtime.Cities.CityRenderer.AuditKink:0}deg {audit.Kinks} max {audit.MaxKink:0.0}");
                IEnumerator View(string name, Vector3 at, float d, float yaw, float pitch = -1f, float settle = 2.5f)
                {
                    Cam(at, d, yaw, pitch); yield return Settle(settle); Cam(at, d, yaw, pitch); yield return Shot(tag + "_" + name);
                }
                Vector3 V(float2 p) => new Vector3(p.x, 0, p.y);
                int Nearest(System.Func<int, bool> ok, float within = 0f)
                {
                    if (within <= 0f) within = reach;
                    int best = -1; float bestD = within * within;
                    for (int t = 0; t < g.N; t++)
                    {
                        if (wm.Known[t] == 0 || !ok(t)) continue;
                        float dx = g.DxWrap(home.x, g.CenterX(t)), dz = g.CenterZ(t) - home.z, dd = dx * dx + dz * dz;
                        if (dd < bestD) { bestD = dd; best = t; }
                    }
                    return best;
                }
                int Count(int t) { int c = 0; for (int d = 0; d < 6; d++) if (wm.RoadClass(t, d) != 0 && wm.RoadClass(t, d) != 4 && g.Nb[t * 6 + d] >= 0) c++; return c; }
                int First(int t) { for (int d = 0; d < 6; d++) if (wm.RoadClass(t, d) != 0 && wm.RoadClass(t, d) != 4 && g.Nb[t * 6 + d] >= 0) return d; return 0; }
                float RoadYaw(int t) { int d = First(t); return YawAlong(SE.Core.World.HexMath.DirX[d], SE.Core.World.HexMath.DirZ[d]); }
                bool Far(int t) { float dx = g.DxWrap(home.x, g.CenterX(t)), dz = g.CenterZ(t) - home.z; return dx * dx + dz * dz > 30f; }
                // the problem spots the audit found (worst first)
                for (int i = 0; i < audit.SinkSpots.Count && i < 2; i++) yield return View("sunk_" + i, V(audit.SinkSpots[i]), 2.2f, 35f + i * 90f, 24f);
                for (int i = 0; i < audit.FloatSpots.Count && i < 2; i++) yield return View("float_" + i, V(audit.FloatSpots[i]), 2.2f, 125f + i * 90f, 16f);
                for (int i = 0; i < audit.HardEndsAt.Count && i < 2; i++) yield return View("hardend_" + i, V(audit.HardEndsAt[i]), 2.2f, 60f + i * 90f, 30f);
                for (int i = 0; i < audit.KinkSpots.Count && i < 2; i++) yield return View("kink_" + i, V(audit.KinkSpots[i]), 3f, 20f + i * 90f, 55f);
                // a base's access roads, from just outside its foundation
                int access = Nearest(t => city.CountryRoadHex(t) && Far(t) && (g.CenterX(t) - home.x) * (g.CenterX(t) - home.x) + (g.CenterZ(t) - home.z) * (g.CenterZ(t) - home.z) < 64f);
                if (access >= 0)
                {
                    var mid = (TileAt(access) + home) * .5f;
                    yield return View("access_close", mid, 3f, YawAlong(g.DxWrap(home.x, g.CenterX(access)), g.CenterZ(access) - home.z) + 150f, 28f);
                    yield return View("access_tactical", mid, 7f, 40f);
                }
                int junction = Nearest(t => city.CountryRoadHex(t) && Far(t) && Count(t) >= 3);
                if (junction >= 0) { yield return View("junction_close", TileAt(junction), 2f, 20f, 30f); yield return View("junction_low", TileAt(junction), 1.4f, 200f, 14f); }
                int bend = Nearest(t => { if (!city.CountryRoadHex(t) || !Far(t) || Count(t) != 2) return false; int a = First(t); return wm.RoadClass(t, (a + 3) % 6) == 0; });
                if (bend >= 0) yield return View("bend_close", TileAt(bend), 2.2f, 75f, 34f);
                int slope = -1; float steepest = 0;
                for (int t = 0; t < g.N; t++)
                {
                    if (!city.CountryRoadHex(t) || !Far(t)) continue;
                    float dx = g.DxWrap(home.x, g.CenterX(t)), dz = g.CenterZ(t) - home.z;
                    if (dx * dx + dz * dz > reach * reach) continue;
                    for (int d = 0; d < 6; d++)
                    {
                        int n = g.Nb[t * 6 + d];
                        if (n < 0 || wm.RoadClass(t, d) == 0 || wm.RoadClass(t, d) == 4) continue;
                        float s = Mathf.Abs(wm.Height[n] - wm.Height[t]);
                        if (s > steepest) { steepest = s; slope = t; }
                    }
                }
                if (slope >= 0) { yield return View("slope_close", TileAt(slope), 2.6f, RoadYaw(slope) + 90f, 22f); yield return View("slope_tactical", TileAt(slope), 6f, RoadYaw(slope) + 60f); }
                int dead = Nearest(t => city.CountryRoadHex(t) && Far(t) && Count(t) == 1);
                if (dead >= 0) yield return View("deadend_close", TileAt(dead), 1.8f, 140f, 30f);
                int lane = Nearest(t => { if (!city.CountryRoadHex(t) || !Far(t) || Count(t) != 2) return false; int a = First(t); return wm.RoadClass(t, a) == 1 && wm.RoadClass(t, (a + 3) % 6) == 1; });
                if (lane >= 0)
                {
                    yield return View("dirt_close", TileAt(lane), 1.6f, RoadYaw(lane) + 20f, 26f);
                    yield return View("dirt_low", TileAt(lane), 1.2f, RoadYaw(lane) + 10f, 12f);
                    yield return View("dirt_tactical", TileAt(lane), 5f, RoadYaw(lane) + 35f);
                }
                int crossing = Nearest(t => wm.Road[t] != 0 && SE.Runtime.Cities.RoadCurve.IsWet(wm, t) && !wm.IsUrban(t), Mathf.Max(60f, reach));
                if (crossing >= 0) { yield return View("bridge_close", TileAt(crossing), 2.6f, 30f, 28f); yield return View("bridge_low", TileAt(crossing), 1.8f, 120f, 12f); }
                yield return View("network_operational", home, 18f, 20f);
                yield return View("network_tactical", home + new Vector3(4f, 0, 3f), 8f, 20f);
                Debug.Log($"FB-SHOTS roads {tag}: access {access}, junction {junction}, bend {bend}, slope {slope} ({steepest:0.00}), dead end {dead}, dirt {lane}, crossing {crossing}");
                rts.PitchOverride = -1f;
            }

            // artaudit 2026-12-23: the open sea at the map's edge, where the map's water meets the ocean beyond it ('fbref'
            // staging; only when asked for: --scenario=ref --only=ocean). The sea hex on the map's rim nearest home at close,
            // tactical, operational and strategic zoom (the seam reported on open sea), and its tactical view at dusk.
            if (RunOf("ocean") == battleKey && only.Contains(",ocean,"))
            {
                var wm = session.World;
                string tag = "ocean_" + opts.Get("biome", "auto");
                var home = P(fbStage?["home"]);
                int rim = -1; float bestD = float.MaxValue;
                for (int t = 0; t < g.N; t++)
                {
                    if (wm.Known[t] == 0 || !wm.IsSea(t) || wm.IsRiver(t)) continue;
                    bool edge = false;
                    for (int d = 0; d < 6; d++) if (g.Nb[t * 6 + d] < 0) edge = true;
                    if (!edge) continue;
                    float dx = g.DxWrap(home.x, g.CenterX(t)), dz = g.CenterZ(t) - home.z, dd = dx * dx + dz * dz;
                    if (dd < bestD) { bestD = dd; rim = t; }
                }
                Debug.Log($"FB-SHOTS ocean {tag}: rim hex {rim}");
                if (rim >= 0)
                {
                    var at = TileAt(rim);
                    float yaw = YawAlong(g.DxWrap(home.x, at.x), at.z - home.z);
                    foreach (var (oName, oDist, oPitch) in new[] { ("close", 2.5f, 55f), ("tactical", 7f, -1f), ("operational", 18f, -1f), ("strategic", 40f, -1f) })
                    {
                        Cam(at, oDist, yaw, oPitch); yield return Settle(2.5f); Cam(at, oDist, yaw, oPitch); yield return Shot(tag + "_" + oName);
                    }
                    int keepTod = atmosphere.TimeOfDay; atmosphere.TimeOfDay = 2; atmosphere.GameplayMood();
                    Cam(at, 7f, yaw); yield return Settle(2.5f); Cam(at, 7f, yaw); yield return Shot(tag + "_tactical_dusk");
                    atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                }
                rts.PitchOverride = -1f;
            }

            // daynight (2026-12-23): the day-night cycle (opt-in, 'fbref' staging: --scenario=ref --only=daynight). The units
            // on the coast and the home base at tactical zoom at dawn, noon, dusk and night (the clock pinned, fbDayTime), a
            // sequence through dusk, and the frame time (mean, p99, worst) with the fixed day and at noon, dusk and night.
            if (RunOf("daynight") == battleKey && only.Contains(",daynight,"))
            {
                string tag = "daynight_" + opts.Get("biome", "auto");
                var home = P(fbStage?["home"]);
                var coastAt = fbStage?["coast"] is JObject ? P(fbStage["coast"]) : home;
                var sea = fbStage?["seaward"] is JObject dnSea ? new Vector2((float)dnSea["x"], (float)dnSea["z"]) : new Vector2(1f, 0f);
                float seaYawD = YawAlong(sea.x, sea.y);
                float keepDay = fbDayTime;
                IEnumerator DayView(string name, Vector3 at, float d, float yaw, float settle = 2.5f)
                {
                    Cam(at, d, yaw); yield return Settle(settle); Cam(at, d, yaw); yield return Shot(tag + "_" + name);
                }
                foreach (var (pn, ps) in new[] { ("dawn", 15f), ("noon", 480f), ("dusk", 955f), ("night", 1080f) })
                {
                    fbDayTime = ps;
                    yield return DayView(pn + "_units", coastAt, 6f, seaYawD - 30f);
                    yield return DayView(pn + "_base", home, 7f, seaYawD + 150f);
                }
                for (int k = 0; k <= 8; k++)
                {
                    fbDayTime = 880f + 20f * k;
                    yield return DayView("dusk_seq_" + k, coastAt, 6f, seaYawD - 30f, k == 0 ? 2.5f : .6f);
                }
                // the frame time: a fixed day (the cycle off), then the cycle at noon, dusk and night, the clock running
                foreach (var (pn, ps) in new[] { ("fixedday", -1f), ("noon", 480f), ("dusk", 955f), ("night", 1080f) })
                {
                    fbDayTime = ps; float pinnedFrom = ps;
                    Cam(coastAt, 6f, seaYawD - 30f); yield return Settle(1.5f);
                    var dts = new System.Collections.Generic.List<float>(600);
                    float until = Time.realtimeSinceStartup + 6f, last = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup < until)
                    {
                        yield return null;
                        float now = Time.realtimeSinceStartup; dts.Add((now - last) * 1000f); last = now;
                        if (pinnedFrom >= 0f) fbDayTime = pinnedFrom + 20f * (6f - (until - now));   // the sun moving, 20x real time
                    }
                    dts.Sort();
                    float mean = 0f; foreach (var v in dts) mean += v; mean /= Mathf.Max(1, dts.Count);
                    Debug.Log($"FB-SHOTS perf {tag} {pn}: {1000f / Mathf.Max(.1f, mean):0.0} fps, mean {mean:0.00} ms, p99 {dts[Mathf.Min(dts.Count - 1, (int)(dts.Count * .99f))]:0.00} ms, worst {dts[dts.Count - 1]:0.00} ms over {dts.Count} frames");
                }
                fbDayTime = keepDay;
                rts.PitchOverride = -1f;
            }

            // ruins lane (2026-12-22): the ruin overhaul's views ('fbruins' staging, devFeedbackScenario.js stageRuins;
            // tools/fb-shots.mjs --scenario=ruins). Each ruined city (a tank and a rifle squad of yours beside it for scale)
            // at close, tactical and operational zoom, plus a low close-up; the point objective ruin; your base's four
            // damage bands and the facility lost outright; then the frame time over the biggest ruined city at three zooms.
            if (Want("ruins"))
            {
                var home = P(fbStage?["home"]);
                IEnumerator View(string name, Vector3 at, float d, float yaw, float pitch = -1f, float settle = 2.5f)
                {
                    Cam(at, d, yaw, pitch); yield return Settle(settle); Cam(at, d, yaw, pitch); yield return Shot("ruins_" + name);
                }
                var cities = fbStage?["cities"] as JArray;
                int n = 0;
                if (cities != null) foreach (var cj in cities)
                {
                    var c = P(cj);
                    string kind = (string)cj["kind"] ?? "city";
                    float toward = YawAlong(g.DxWrap(c.x, home.x), home.z - c.z);
                    string id = $"{n++}_{kind}";
                    yield return View(id + "_close", c, 2.6f, toward + 200f, 34f);
                    yield return View(id + "_low", c + Quaternion.Euler(0, toward, 0) * new Vector3(0, 0, -.6f), 1.6f, toward + 160f, 16f);
                    yield return View(id + "_tactical", c, 6.5f, toward + 210f);
                    yield return View(id + "_operational", c, 15f, toward + 210f);
                }
                if (fbStage?["point"] is JObject pj)
                {
                    var pp = P(pj);
                    yield return View("point_" + ((string)pj["kind"] ?? "site") + "_close", pp, 2.2f, 30f, 32f);
                    yield return View("point_" + ((string)pj["kind"] ?? "site") + "_tactical", pp, 6f, 30f);
                }
                if (fbStage?["damaged"] is JArray dmg)
                {
                    foreach (var dj in dmg)
                    {
                        var dp = P(dj);
                        yield return View("damage_" + (int)dj["hp"], dp, 2.2f, 40f, 30f, 3f);
                    }
                    yield return View("damage_base_tactical", home, 7f, 40f);
                }
                if (cities != null && cities.Count > 0)
                {
                    var c = P(cities[0]);
                    foreach (var (zoomName, d) in new[] { ("tactical", 6.5f), ("operational", 15f), ("strategic", 60f) })
                    {
                        Cam(c, d, 30f); yield return Settle(1.5f);
                        yield return Wait(5f);
                        Debug.Log($"FB-SHOTS perf ruins {zoomName}: {waitFps:0.0} fps, {1000f / Mathf.Max(.1f, waitFps):0.00} ms/frame");
                    }
                }
            }
            // combined-check (2026-12-23): the body cam drive guard (CityRenderer.DriveGuard.cs) against a ruined city's
            // destroyed compound ('fbruins'; -fb-only ruindrive). The first city's tank is ordered to a point just short of
            // the wrecked headquarters (so its hull faces it), then driven straight at it with W from its own view: the
            // log's distance to the centre must stop at the wreck's edge, not cross it.
            if (Want("ruindrive") && battleUnits != null && battleUnits.Count > 0 && fbStage?["cities"] is JArray rdCities && rdCities.Count > 0)
            {
                var rc = P(rdCities[0]);
                int tank = (int)battleUnits[0];
                string Dist() => units.TryGetPosition(session.Units, tank, out var q)
                    ? Mathf.Sqrt(Mathf.Pow(g.DxWrap(q.x, rc.x), 2) + Mathf.Pow(q.y - rc.z, 2)).ToString("F3", System.Globalization.CultureInfo.InvariantCulture) : "?";
                if (units.TryGetPosition(session.Units, tank, out var t0))
                {
                    var away = new Vector2(-g.DxWrap(t0.x, rc.x), t0.y - rc.z).normalized;   // from the centre toward the tank
                    var stop = new Vector2(rc.x, rc.z) + away * .85f;
                    net.Command(new JObject { ["c"] = "move", ["units"] = new JArray(tank), ["point"] = new JObject { ["x"] = g.BaseX(stop.x), ["z"] = stop.y } }, r => { });
                    Cam(rc, 3f, YawAlong(-away.x, -away.y) + 180f, 30f);
                    yield return Wait(6f);
                    Debug.Log("FB-SHOTS ruindrive start dist " + Dist());
                    if (EnterBodyCam(tank))
                    {
                        yield return Wait(1.2f);
                        bcSimDrive = new Vector2(0f, 1f);
                        for (int k = 0; k < 16; k++)
                        {
                            yield return Wait(.5f);
                            if (k % 4 == 3) yield return Shot("ruindrive_pov_" + k.ToString("00"));
                            Debug.Log("FB-SHOTS ruindrive " + k.ToString("00") + " dist " + Dist() + " clear " + bcDriveClear.ToString("F3") + " speed " + units.Pov.Speed.ToString("F3"));
                        }
                        bcSimDrive = Vector2.zero;
                        yield return Wait(2f);
                        Debug.Log("FB-SHOTS ruindrive end dist " + Dist());
                        ToggleBodyCam(-1);
                        yield return Wait(.6f);
                    }
                    else Debug.Log("FB-SHOTS ruindrive: cannot open the body cam");
                    Cam(rc, 3f, YawAlong(-away.x, -away.y) + 180f, 34f); yield return Settle(2f); yield return Shot("ruindrive_after");
                }
            }
            // destroyedbase (2026-12-23): a base whose headquarters was destroyed ('fbrazed', or 'fbrazedold' for the old rule's
            // city ruin; devFeedbackScenario.js stageRazed; tools/fb-shots.mjs --scenario=razed / razedold) at close, low and
            // tactical zoom; then the capture asks for 'fbrazedfix' (you take the site and stand a new HQ and a barracks) and
            // shoots the restored base the same way.
            if (Want("razed"))
            {
                var razedSite = P(fbStage?["site"]);
                var razedHome = P(fbStage?["home"]);
                float razedToward = YawAlong(g.DxWrap(razedSite.x, razedHome.x), razedHome.z - razedSite.z);
                IEnumerator RazedViews(string tag)
                {
                    foreach (var (name, d, yawOff, pitch) in new[] { ("close", 2.8f, 200f, 34f), ("low", 1.9f, 160f, 18f), ("tactical", 6.5f, 210f, -1f) })
                    {
                        Cam(razedSite, d, razedToward + yawOff, pitch); yield return Settle(3f); Cam(razedSite, d, razedToward + yawOff, pitch); yield return Shot("razed_" + tag + "_" + name);
                    }
                }
                yield return RazedViews("destroyed");
                bool razedFixed = false;
                // fixall: the clean-up as it happens (the base re-founded clears its compound: CleanSweep)
                Cam(razedSite, 2.8f, razedToward + 200f, 34f); yield return Settle(1f);
                net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = "fbrazedfix" }, r => razedFixed = true);
                float razedUntil = Time.realtimeSinceStartup + 10f;
                while (!razedFixed && Time.realtimeSinceStartup < razedUntil) yield return null;
                for (int f = 0; f < 3; f++) { yield return Wait(.55f); yield return Shot("razed_sweep_" + f); }
                yield return Wait(2f);
                yield return RazedViews("restored");
                rts.PitchOverride = -1f;
            }

            // fb/rubble (2026-12-25): the destruction captures ('fbrubble', or 'fbrubbleold' for the rules before; server
            // devRubbleScenario.js; tools/fb-shots.mjs --scenario=rubble / rubbleold). The fought-over field (burning, smouldering
            // and cold hulls, two crushed into scrap, craters), the rival's destroyed city (ruins on settled rubble aprons), the
            // facility you just lost (fresh dust), your damage bands, a breach when there are walls, the field later from above.
            if (Want("rubble"))
            {
                var rbHome = P(fbStage?["home"]);
                var rbField = P(fbStage?["field"]);
                var rbRuin = P(fbStage?["ruin"]);
                var rbLost = fbStage?["lost"] is JObject ? P(fbStage["lost"]) : rbHome;
                var rbTo = P(fbStage?["toward"]);
                float rbYaw = YawAlong(rbTo.x, rbTo.z);
                IEnumerator RubbleViews(string place, Vector3 at, (string, float, float, float)[] views)
                {
                    foreach (var (name, d, yawOff, pitch) in views)
                    {
                        Cam(at, d, rbYaw + yawOff, pitch); yield return Settle(2.5f); Cam(at, d, rbYaw + yawOff, pitch);
                        yield return Shot("rubble_" + place + "_" + name);
                    }
                }
                yield return Wait(2f);
                yield return RubbleViews("wreck", rbField, new[] { ("combat", 2.1f, 30f, 46f), ("low", 1.5f, 200f, 22f), ("tactical", 6f, 20f, -1f) });
                yield return RubbleViews("ruins", rbRuin, new[] { ("combat", 2.4f, 200f, 32f), ("low", 1.6f, 150f, 16f), ("tactical", 6.5f, 190f, -1f) });
                yield return RubbleViews("fresh", rbLost, new[] { ("combat", 2f, 160f, 32f), ("tactical", 6f, 180f, -1f) });
                yield return RubbleViews("cue", rbLost, new[] { ("above", 1.7f, 170f, 62f) });
                yield return RubbleViews("damage", rbHome, new[] { ("tactical", 5.5f, 170f, -1f), ("combat", 3f, 200f, 30f) });
                if (fbStage?["breach"] is JObject)
                    yield return RubbleViews("breach", P(fbStage["breach"]), new[] { ("combat", 1.8f, 180f, 28f), ("tactical", 5.5f, 180f, -1f) });
                yield return RubbleViews("battered", (rbField + rbHome) * .5f, new[] { ("operational", 13f, 10f, -1f) });
                rts.PitchOverride = -1f;
            }

            // fb/battlefx (2026-12-25): the destruction and battle captures ('fbbattlefx'; server devBattleFxScenario.js;
            // tools/fb-shots.mjs --scenario=battlefx). Fixed cameras (staged points, never unit positions) so a before build
            // and an after build frame the same ground: the big battle as it opens, a scripted heavy barrage on the enemy
            // line (the same effect entry points the event stream uses), the wreck field, the ruined city, damaged buildings,
            // a live collapse (sent as 'fbbattlefxcollapse'), the wall breach, then the battlefield again two minutes on.
            // Names bfx_<subject>_<zoom>; each shot logs its frame rate.
            if (Want("battlefx"))
            {
                var bxHome = P(fbStage?["home"]);
                var bxField = P(fbStage?["field"]);
                var bxRuin = P(fbStage?["ruin"]);
                var bxBattle = P(fbStage?["battle"]);
                var bxTo = P(fbStage?["toward"]);
                var bxDir = P(fbStage?["dir"]);
                float bxYaw = YawAlong(bxTo.x, bxTo.z);
                float bxAcross = YawAlong(-bxDir.z, bxDir.x) + 20f;
                var bxTheirs = bxBattle + bxDir * 3.2f;
                IEnumerator BxViews(string place, Vector3 at, float yaw, (string, float, float, float)[] views, float settle = 2f)
                {
                    foreach (var (name, d, yawOff, pitch) in views)
                    {
                        Cam(at, d, yaw + yawOff, pitch); yield return Settle(settle); Cam(at, d, yaw + yawOff, pitch);
                        yield return Shot("bfx_" + place + "_" + name);
                    }
                }
                var bxWorld = session.World;
                int BxBiome(Vector3 s) { int t = g.TileAt(s.x, s.z); return t >= 0 && t < g.N ? bxWorld.Biome[t] : 2; }
                yield return Wait(2f);
                yield return BxViews("battle", bxBattle, bxAcross, new[] { ("tactical", 6f, 0f, -1f), ("combat", 2.6f, 0f, 34f), ("operational", 13f, 0f, -1f) }, 1.5f);
                // the barrage: ten shells a second for eight seconds over the enemy line (seeded, so both builds see the same fall)
                var rnd = new System.Random(7);
                float bxT0 = Time.realtimeSinceStartup, nextShell = 0f;
                var bxShots = new[] { (1.2f, "tactical", 6f, -1f), (3.4f, "combat", 2.8f, 34f), (5.6f, "operational", 13f, -1f) };
                int bxShot = 0;
                Cam(bxTheirs, 6f, bxAcross, -1f);
                while (Time.realtimeSinceStartup - bxT0 < 8f)
                {
                    float el = Time.realtimeSinceStartup - bxT0;
                    while (nextShell <= el)
                    {
                        nextShell += .1f;
                        float a = (float)rnd.NextDouble() * 6.283f, rr = 2.6f * Mathf.Sqrt((float)rnd.NextDouble());
                        var sp = bxTheirs + new Vector3(Mathf.Cos(a) * rr, 0, Mathf.Sin(a) * rr);
                        bool heavy = rnd.NextDouble() < .55;
                        PresentBlastImpact(heavy ? "howitzer" : "mortar", new Unity.Mathematics.float3(sp.x, bxWorld.GroundHeight(sp.x, sp.z), sp.z), .92f, BxBiome(sp), false);
                    }
                    if (bxShot < bxShots.Length && el >= bxShots[bxShot].Item1)
                    {
                        var (_, name, d, pitch) = bxShots[bxShot++];
                        Cam(bxTheirs, d, bxAcross, pitch); yield return null; Cam(bxTheirs, d, bxAcross, pitch);
                        Clean("bfx_barrage_" + name);
                        if (bxShot < bxShots.Length) { var nx = bxShots[bxShot]; Cam(bxTheirs, nx.Item3, bxAcross, nx.Item4); }
                    }
                    yield return null;
                }
                yield return Wait(2.5f);
                Cam(bxTheirs, 6f, bxAcross, -1f); yield return Wait(.5f); yield return Shot("bfx_barrage_after_tactical");
                yield return BxViews("wreck", bxField, bxYaw, new[] { ("combat", 2.1f, 30f, 46f), ("tactical", 6f, 20f, -1f), ("operational", 13f, 20f, -1f) });
                yield return BxViews("ruin", bxRuin, bxYaw, new[] { ("combat", 2.4f, 200f, 32f), ("tactical", 6.5f, 190f, -1f), ("operational", 13f, 190f, -1f) });
                yield return BxViews("damaged", bxHome, bxYaw, new[] { ("combat", 3f, 200f, 30f), ("tactical", 5.5f, 170f, -1f) });
                if (fbStage?["damaged"] is JArray bxDam && bxDam.Count > 1)
                    yield return BxViews("damaged20", P(bxDam[1]), bxYaw, new[] { ("combat", 2f, 160f, 30f) });
                if (fbStage?["cityHq"] is JObject)
                    yield return BxViews("damagedhq", P(fbStage["cityHq"]), bxYaw, new[] { ("combat", 2.4f, 140f, 30f) });
                if (fbStage?["breach"] is JObject)
                    yield return BxViews("breach", P(fbStage["breach"]), bxYaw, new[] { ("combat", 1.8f, 180f, 28f), ("tactical", 5.5f, 180f, -1f) });
                if (fbStage?["collapse"] is JObject)
                {
                    var cAt = P(fbStage["collapse"]);
                    float cYaw = bxYaw + 150f;
                    Cam(cAt, 2.6f, cYaw, 30f); yield return Settle(2.5f); Cam(cAt, 2.6f, cYaw, 30f);
                    yield return Shot("bfx_collapse_0_before");
                    bool fell = false; float cSent = Time.realtimeSinceStartup;
                    net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = "fbbattlefxcollapse" }, r => fell = true);
                    while (!fell && Time.realtimeSinceStartup - cSent < 5f) yield return null;
                    float c0 = Time.realtimeSinceStartup;
                    foreach (var (t, name) in new[] { (.45f, "1_burst"), (1.3f, "2_debris"), (2.8f, "3_dust"), (6.5f, "4_settling"), (14f, "5_shell") })
                    {
                        while (Time.realtimeSinceStartup - c0 < t) yield return null;
                        Cam(cAt, 2.6f, cYaw, 30f); yield return Shot("bfx_collapse_" + name);
                    }
                    Cam(cAt, 6f, cYaw, -1f); yield return Wait(1f); yield return Shot("bfx_collapse_6_tactical");
                }
                // the battlefield again, two minutes after it opened: bodies, wrecks, craters and smoke built up
                while (Time.realtimeSinceStartup - bxT0 < 120f) yield return null;
                yield return BxViews("aftermath", bxBattle, bxAcross, new[] { ("tactical", 6f, 0f, -1f), ("combat", 2.6f, 0f, 34f), ("operational", 13f, 0f, -1f) }, 1.5f);
                rts.PitchOverride = -1f;
            }

            // fb/fxweak (2026-12-25): the weak spots the battlefx pass left ('fbbattlefx' staging; tools/fb-shots.mjs
            // --scenario=fxweak, group 'fxweak'): collapse dust on paving and on grass, craters on paving and grass, the
            // two-piece wall breach in a reinforced wall, brick rubble and the dust under heaps, and the wreck field and
            // battle aftermath at operational zoom. Fixed cameras on staged points; names fxw_<subject>_<zoom>.
            if (Want("fxweak"))
            {
                var fwHome = P(fbStage?["home"]);
                var fwField = P(fbStage?["field"]);
                var fwRuin = P(fbStage?["ruin"]);
                var fwBattle = P(fbStage?["battle"]);
                var fwTo = P(fbStage?["toward"]);
                var fwDir = P(fbStage?["dir"]);
                float fwYaw = YawAlong(fwTo.x, fwTo.z);
                float fwAcross = YawAlong(-fwDir.z, fwDir.x) + 20f;
                var fwWorld = session.World;
                IEnumerator FwViews(string place, Vector3 at, float yaw, (string, float, float, float)[] views, float settle = 2f)
                {
                    foreach (var (name, d, yawOff, pitch) in views)
                    {
                        Cam(at, d, yaw + yawOff, pitch); yield return Settle(settle); Cam(at, d, yaw + yawOff, pitch);
                        yield return Shot("fxw_" + place + "_" + name);
                    }
                }
                float fwT0 = Time.realtimeSinceStartup;
                yield return Wait(2f);
                // craters: the staged shell holes on the rival city's paving and in your yard, and the wreck field's on grass
                if (fbStage?["pavedCity"] is JObject)
                    yield return FwViews("crater_paved", P(fbStage["pavedCity"]), fwYaw, new[] { ("combat", 2.2f, 200f, 40f), ("tactical", 6f, 190f, -1f), ("operational", 13f, 190f, -1f) });
                if (fbStage?["pavedYard"] is JObject)
                    yield return FwViews("crater_yard", P(fbStage["pavedYard"]), fwYaw, new[] { ("combat", 2f, 160f, 40f), ("tactical", 6f, 170f, -1f) });
                yield return FwViews("crater_grass", fwField, fwYaw, new[] { ("combat", 2.2f, 30f, 44f), ("tactical", 6f, 20f, -1f) });
                // a live shelling on your yard's paving: the fresh marks as the shells land (client effects only)
                if (fbStage?["pavedYard"] is JObject)
                {
                    var yard = P(fbStage["pavedYard"]);
                    var rnd = new System.Random(11);
                    float s0 = Time.realtimeSinceStartup, nextShell = 0f;
                    Cam(yard, 2.4f, fwYaw + 160f, 40f);
                    while (Time.realtimeSinceStartup - s0 < 3f)
                    {
                        float el = Time.realtimeSinceStartup - s0;
                        while (nextShell <= el)
                        {
                            nextShell += .2f;
                            float a = (float)rnd.NextDouble() * 6.283f, rr = .9f * Mathf.Sqrt((float)rnd.NextDouble());
                            var sp = yard + new Vector3(Mathf.Cos(a) * rr, 0, Mathf.Sin(a) * rr);
                            PresentBlastImpact(rnd.NextDouble() < .5 ? "howitzer" : "mortar", new Unity.Mathematics.float3(sp.x, fwWorld.GroundHeight(sp.x, sp.z), sp.z), .92f, 2, false);
                        }
                        yield return null;
                    }
                    yield return Wait(3f);
                    Cam(yard, 2.4f, fwYaw + 160f, 40f); yield return Shot("fxw_shelled_yard_combat");
                    Cam(yard, 6f, fwYaw + 170f, -1f); yield return Wait(.6f); yield return Shot("fxw_shelled_yard_tactical");
                }
                // the breach: two pieces of a reinforced wall blown out
                if (fbStage?["breach"] is JObject)
                {
                    var br = P(fbStage["breach"]);
                    float inward = YawAlong(fwHome.x - br.x, fwHome.z - br.z);
                    yield return FwViews("breach", br, inward, new[] { ("combat", 1.8f, 180f, 30f), ("inside", 1.8f, 0f, 30f), ("low", 1.3f, 160f, 16f), ("tactical", 5.5f, 180f, -1f), ("operational", 13f, 180f, -1f) });
                    // the gap's broken ends close: the shattered end of the standing wall, its rebar and the spill at its foot
                    if (fbStage["breachEnds"] is JArray ends)
                        for (int e = 0; e < ends.Count && e < 2; e++)
                        {
                            var ep = P(ends[e]);
                            float toGap = YawAlong(br.x - ep.x, br.z - ep.z);
                            yield return FwViews("breach_end" + e, ep, toGap, new[] { ("combat", 1.1f, 200f, 24f), ("low", .8f, 230f, 12f) });
                        }
                }
                // brick rubble and the dust under heaps: the old ruins in the rival city (settled) and the barracks you just lost (fresh, on your base's paving)
                yield return FwViews("brick_ruin", fwRuin, fwYaw, new[] { ("combat", 2f, 200f, 36f), ("tactical", 6f, 190f, -1f) });
                if (fbStage?["lost"] is JObject)
                    yield return FwViews("brick_fresh", P(fbStage["lost"]), fwYaw, new[] { ("combat", 2f, 160f, 36f), ("tactical", 6f, 180f, -1f) });
                // the collapse on paving (the rival depot, brought down live) and a collapse's dust on open grass (client effect only)
                IEnumerator Collapse(string place, Vector3 cAt, float cYaw, System.Action fall)
                {
                    Cam(cAt, 2.6f, cYaw, 30f); yield return Settle(2f); Cam(cAt, 2.6f, cYaw, 30f);
                    yield return Shot("fxw_" + place + "_0_before");
                    fall();
                    float c0 = Time.realtimeSinceStartup;
                    foreach (var (t, name, d, pitch) in new[] { (.45f, "1_burst", 2.6f, 30f), (1.3f, "2_debris", 2.6f, 30f), (2.8f, "3_dust", 2.6f, 30f), (4.2f, "4_tactical", 6f, -1f), (6f, "5_operational", 13f, -1f), (9f, "6_settling", 2.6f, 30f) })
                    {
                        while (Time.realtimeSinceStartup - c0 < t - .05f) { Cam(cAt, d, cYaw, pitch); yield return null; }
                        Cam(cAt, d, cYaw, pitch); yield return Shot("fxw_" + place + "_" + name);
                    }
                }
                if (fbStage?["collapse"] is JObject)
                {
                    bool sent = false;
                    yield return Collapse("collapse_paved", P(fbStage["collapse"]), fwYaw + 150f, () =>
                        net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = "fbbattlefxcollapse" }, r => sent = true));
                    Debug.Log("FB-SHOTS fxweak collapse acknowledged " + sent);
                }
                if (fbStage?["grass"] is JObject)
                {
                    var gAt = P(fbStage["grass"]);
                    yield return Collapse("collapse_grass", gAt, fwYaw + 30f, () =>
                        fx.BuildingCollapse(new Unity.Mathematics.float3(gAt.x, fwWorld.GroundHeight(gAt.x, gAt.z), gAt.z), .42f));
                }
                // the wreck field (mostly cold or smouldering hulls) and the battle two minutes on, from operational zoom
                { float mw = 0f; foreach (var q in warzone.SmokeFields) mw = Mathf.Max(mw, q.w); Debug.Log("FB-SHOTS smoke fields " + warzone.SmokeFields.Count + " max weight " + mw); }
                // a longer settle: a field's lasting smoke takes several seconds to climb into a column, as it would while you watch
                yield return FwViews("wreck", fwField, fwYaw, new[] { ("tactical", 6f, 20f, -1f), ("operational", 13f, 20f, -1f), ("wide", 18f, 20f, -1f) }, 6f);
                while (Time.realtimeSinceStartup - fwT0 < 150f) yield return null;
                yield return FwViews("aftermath", fwBattle, fwAcross, new[] { ("tactical", 6f, 0f, -1f), ("combat", 2.6f, 0f, 34f), ("operational", 13f, 0f, -1f), ("wide", 18f, 0f, -1f) }, 1.5f);
                rts.PitchOverride = -1f;
            }

            // fb/craters (2026-12-26): shell craters only ('fbbattlefx' staging; tools/fb-shots.mjs --scenario=craters, group
            // 'craters'): the staged holes on the rival city's paving, in your yard and on the wreck field's grass at combat,
            // tactical and operational zoom, then a heavy live shelling of your yard and of open grass (many overlapping
            // craters), then the battle's aftermath. Names crt_<subject>_<zoom>.
            if (Want("craters"))
            {
                var ctField = P(fbStage?["field"]);
                var ctBattle = P(fbStage?["battle"]);
                var ctTo = P(fbStage?["toward"]);
                var ctDir = P(fbStage?["dir"]);
                float ctYaw = YawAlong(ctTo.x, ctTo.z);
                float ctAcross = YawAlong(-ctDir.z, ctDir.x) + 20f;
                var ctWorld = session.World;
                IEnumerator CtViews(string place, Vector3 at, float yaw, (string, float, float, float)[] views, float settle = 2f)
                {
                    foreach (var (name, d, yawOff, pitch) in views)
                    {
                        Cam(at, d, yaw + yawOff, pitch); yield return Settle(settle); Cam(at, d, yaw + yawOff, pitch);
                        yield return Shot("crt_" + place + "_" + name);
                        Debug.Log("FB-SHOTS crt_" + place + "_" + name + " " + SE.Runtime.Rendering.CraterField.Describe());
                    }
                }
                IEnumerator Shell(Vector3 at, float reach, float seconds, float every, int seed, float camD, float camYaw, float camPitch)
                {
                    var rnd = new System.Random(seed);
                    float s0 = Time.realtimeSinceStartup, nextShell = 0f;
                    Cam(at, camD, camYaw, camPitch);
                    while (Time.realtimeSinceStartup - s0 < seconds)
                    {
                        float el = Time.realtimeSinceStartup - s0;
                        while (nextShell <= el)
                        {
                            nextShell += every;
                            float a = (float)rnd.NextDouble() * 6.283f, rr = reach * Mathf.Sqrt((float)rnd.NextDouble());
                            var sp = at + new Vector3(Mathf.Cos(a) * rr, 0, Mathf.Sin(a) * rr);
                            PresentBlastImpact(rnd.NextDouble() < .5 ? "howitzer" : "mortar", new Unity.Mathematics.float3(sp.x, ctWorld.GroundHeight(sp.x, sp.z), sp.z), .92f, 2, false);
                        }
                        yield return null;
                    }
                }
                float ctT0 = Time.realtimeSinceStartup;
                yield return Wait(2f);
                var ctZooms = new[] { ("combat", 2.2f, 0f, 40f), ("tactical", 6f, -10f, -1f), ("operational", 13f, -10f, -1f) };
                (string, float, float, float)[] Turn(float off) { var v = ((string, float, float, float)[])ctZooms.Clone(); for (int i = 0; i < v.Length; i++) v[i].Item3 += off; return v; }
                if (fbStage?["pavedCity"] is JObject) yield return CtViews("crater_paved", P(fbStage["pavedCity"]), ctYaw, Turn(200f));
                if (fbStage?["pavedYard"] is JObject) yield return CtViews("crater_yard", P(fbStage["pavedYard"]), ctYaw, Turn(160f));
                yield return CtViews("crater_grass", ctField, ctYaw, Turn(30f));
                // a heavy shelling of your yard's paving: about 45 shells in 6 s, most of them landing on each other
                if (fbStage?["pavedYard"] is JObject)
                {
                    var yard = P(fbStage["pavedYard"]);
                    yield return Shell(yard, 1.1f, 6f, .13f, 11, 2.4f, ctYaw + 160f, 40f);
                    yield return Wait(12f);
                    yield return CtViews("shelled_yard", yard, ctYaw, new[] { ("combat", 2.4f, 160f, 40f), ("close", 1.3f, 150f, 34f), ("tactical", 6f, 170f, -1f), ("operational", 13f, 170f, -1f) }, .8f);
                }
                // the same on open grass beside the wreck field
                if (fbStage?["grass"] is JObject)
                {
                    var gr = P(fbStage["grass"]);
                    yield return Shell(gr, 1.3f, 6f, .13f, 23, 2.6f, ctYaw + 30f, 40f);
                    yield return Wait(12f);
                    yield return CtViews("shelled_grass", gr, ctYaw, new[] { ("combat", 2.6f, 30f, 40f), ("close", 1.4f, 40f, 34f), ("tactical", 6f, 20f, -1f), ("operational", 13f, 20f, -1f) }, .8f);
                }
                while (Time.realtimeSinceStartup - ctT0 < 120f) yield return null;
                yield return CtViews("aftermath", ctBattle, ctAcross, new[] { ("tactical", 6f, 0f, -1f), ("combat", 2.6f, 0f, 34f), ("operational", 13f, 0f, -1f) }, 1.5f);
                rts.PitchOverride = -1f;
            }

            // fb/construct (2026-12-26): buildings going up ('fbconstruct' staging; tools/fb-shots.mjs --scenario=construct, group
            // 'construct'). Your base expanding at operational and tactical zoom, the facility that completes during the run (just
            // before, the moment it finishes and the seconds after), then each facility under construction (10, 35, 60, 85 %), the
            // facility in a level upgrade and the finished one beside them, and each defence on the field line (a turret at 45 %, a
            // bunker at 70, an AA battery at 20, a guard post at 90 and a finished turret), at combat and tactical zoom. Names
            // cons_<subject>_<zoom>.
            // fb/jank (2026-12-27): the artillery ('fbarty', a firing line on a target group): an SP gun laying and firing close
            // from the side and the rear quarter, the line at tactical zoom, the shells in flight over the target, each as a
            // short frame sequence from a launch (arty_*_NN), plus the tank and field gun firing
            if (Want("arty"))
            {
                int[] line = Ids("line");
                var lineTypes = (fbStage?["lineTypes"] as JArray)?.ToObject<string[]>() ?? new string[0];
                var arField = P(fbStage?["field"]); var arTarget = P(fbStage?["target"]);
                float face = fbStage?["yaw"] != null ? (float)fbStage["yaw"] : 0f;
                float front = YawAlong(-Mathf.Sin(face), -Mathf.Cos(face));
                int Of(string type, int nth = 0) { for (int i = 0; i < line.Length && i < lineTypes.Length; i++) if (lineTypes[i] == type && nth-- == 0) return line[i]; return 0; }
                IEnumerator FromLaunch(int shooter, string weapon, float giveUp)
                {
                    float seen = fbArtyShooter == shooter ? fbArtyLaunch : -2f, until = Time.realtimeSinceStartup + giveUp;
                    while (!(fbArtyShooter == shooter && fbArtyLaunch != seen && fbArtyWeapon == weapon) && Time.realtimeSinceStartup < until) yield return null;
                }
                IEnumerator Sequence(string name, int frames, float every)
                {
                    for (int f = 0; f < frames; f++) { float t0 = Time.realtimeSinceStartup; yield return Shot(name + "_" + f.ToString("00")); while (Time.realtimeSinceStartup - t0 < every) yield return null; }
                }
                yield return Settle(4f);
                int gun = Of("sp_artillery"), gun2 = Of("sp_artillery", 1), tank = Of("tank"), fieldGun = Of("field_gun"), mortar = Of("mortar_team");
                var gp = gun > 0 ? UnitAt(gun) : null;
                if (gp.HasValue)
                {
                    // laid at rest, then the lay for the target (the barrel elevated before its first round)
                    AimAt(gp.Value, .1f, 1.3f, front - 90f, 8f); yield return Wait(.3f); yield return Shot("arty_sp_side_still");
                    // close from the side: the launch (flash, smoke ring, dust kick, recoil) and the shell leaving along the bore
                    AimAt(gp.Value, .1f, 1.6f, front - 90f, 8f);
                    yield return FromLaunch(gun, "howitzer", 12f);
                    yield return Sequence("arty_sp_side", 10, .06f);
                    // the rear quarter, wider: the shell's climb and its trail
                    AimAt(gp.Value + (arTarget - gp.Value) * .2f, .2f, 3.2f, front + 150f, 14f);
                    yield return FromLaunch(gun2 > 0 ? gun2 : gun, "howitzer", 12f);
                    yield return Sequence("arty_sp_rear", 14, .1f);
                }
                // the line at tactical zoom: launches readable, shells and trails across to the target
                AimAt((arField + arTarget) * .5f, .1f, 7f, front - 70f, 34f);
                yield return FromLaunch(gun, "howitzer", 12f);
                yield return Sequence("arty_tactical", 16, .12f);
                // the operational zoom: can the arcs still be tracked
                AimAt((arField + arTarget) * .5f, .1f, 14f, front - 60f, 46f);
                yield return FromLaunch(gun, "howitzer", 12f);
                yield return Sequence("arty_operational", 10, .15f);
                // the tank's main gun and the field gun (barrel-true muzzles), the mortar's lob
                var tp = tank > 0 ? UnitAt(tank) : null;
                if (tp.HasValue) { AimAt(tp.Value, .1f, 1.4f, front - 70f, 10f); yield return FromLaunch(tank, "cannon", 10f); yield return Sequence("arty_tank", 4, .05f); }
                var fp = fieldGun > 0 ? UnitAt(fieldGun) : null;
                if (fp.HasValue) { AimAt(fp.Value, .05f, 1.2f, front - 70f, 12f); yield return FromLaunch(fieldGun, "atgun", 10f); yield return Sequence("arty_fieldgun", 4, .05f); }
                var mp = mortar > 0 ? UnitAt(mortar) : null;
                if (mp.HasValue) { AimAt(mp.Value + (arTarget - mp.Value) * .3f, .2f, 3f, front - 80f, 14f); yield return FromLaunch(mortar, "mortar", 10f); yield return Sequence("arty_mortar", 10, .1f); }
            }
            // fb/upgrade1 (2026-12-28): the upgrades on the battlefield ('fbupgrades', tools/fb-shots.mjs --scenario=upgrades): the
            // upgraded line (each unit's kit), the tank and exo under rocket fire (reactive tiles, active protection), the smoke
            // screens, the star shell, then the headquarters' wheel (each unit's one upgrade beside it) and the barracks' wheel
            if (Want("upgrades"))
            {
                var ugField = P(fbStage?["field"]); var ugTarget = P(fbStage?["target"]); var ugHome = P(fbStage?["home"]);
                float ugFace = fbStage?["yaw"] != null ? (float)fbStage["yaw"] : 0f;
                float ugFront = YawAlong(-Mathf.Sin(ugFace), -Mathf.Cos(ugFace));
                int UgId(string k) => fbStage?[k] != null ? (int)fbStage[k] : 0;
                IEnumerator UgFrames(string name, int frames, float every)
                {
                    for (int f = 0; f < frames; f++) { float t0 = Time.realtimeSinceStartup; yield return Shot(name + "_" + f.ToString("00")); while (Time.realtimeSinceStartup - t0 < every) yield return null; }
                }
                yield return Settle(4f);
                // the line from the side and from behind: the kit on each unit
                AimAt(ugField, .1f, 3.4f, ugFront - 90f, 18f); yield return Wait(.6f); yield return Shot("ug_line_side");
                AimAt(ugField + (ugTarget - ugField) * .3f, .1f, 5.5f, ugFront + 160f, 26f); yield return Wait(.6f); yield return Shot("ug_line_rear");
                // the tank and the exo under the anti-armour squads' rockets: frames over a few seconds
                var tp = UgId("tank") > 0 ? UnitAt(UgId("tank")) : null;
                if (tp.HasValue) { AimAt(tp.Value, .08f, 1.5f, ugFront - 60f, 12f); yield return UgFrames("ug_tank", 14, .25f); }
                var xp = UgId("exo") > 0 ? UnitAt(UgId("exo")) : null;
                if (xp.HasValue) { AimAt(xp.Value, .08f, 1.5f, ugFront - 60f, 12f); yield return UgFrames("ug_exo", 14, .25f); }
                // the smoke screens (the armoured car's and the mortar's on the target) and the star shell over the target
                var cp = UgId("car") > 0 ? UnitAt(UgId("car")) : null;
                if (cp.HasValue) { AimAt(cp.Value, .1f, 2.4f, ugFront - 80f, 20f); yield return UgFrames("ug_car_smoke", 8, .6f); }
                AimAt(ugTarget, .1f, 3.6f, ugFront - 100f, 22f); yield return UgFrames("ug_target", 10, .6f);
                AimAt(ugTarget, .4f, 6f, ugFront - 100f, 16f); yield return UgFrames("ug_star", 8, .8f);
                AimAt((ugField + ugTarget) * .5f, .1f, 9f, ugFront - 70f, 40f); yield return Wait(.5f); yield return Shot("ug_tactical");
                // the wheels: the headquarters (militia, scout buggy and engineers, each upgrade beside its unit;
                // the centre gun, the tier upgrade and the walls along the bottom) and the barracks (one upgrade done, one researching)
                if (hud != null && UgId("site") != 0)
                {
                    Cam(ugHome, 7f, 35f, 45f); yield return Settle(1.5f);
                    hud.FbOpenBase(UgId("site")); yield return Wait(.6f);
                    hud.FbHover("ug:militia"); yield return Wait(.8f);
                    yield return WindowShot("ug_wheel_hq");
                    hud.FbClose(); yield return Wait(.3f);
                }
                if (hud != null && UgId("barracks") != 0)
                {
                    hud.FbOpenBuilding(UgId("barracks")); yield return Wait(.6f);
                    hud.FbHover("ug:mortar_team"); yield return Wait(.8f);
                    yield return WindowShot("ug_wheel_barracks");
                    hud.FbClose(); yield return Wait(.3f);
                }
                rts.PitchOverride = -1f;
            }
            if (Want("construct"))
            {
                var csHome = P(fbStage?["home"]);
                var csField = P(fbStage?["field"]);
                var csSites = fbStage?["sites"] as JArray ?? new JArray();
                var csDefs = fbStage?["defences"] as JArray ?? new JArray();
                float csOut(Vector3 p) => YawAlong(g.DxWrap(p.x, csHome.x), csHome.z - p.z);   // looking in toward the headquarters
                string csName(JToken t) => (string)t["type"] + ((bool?)t["upgrading"] == true ? "_upgrade" : "_" + (int)t["progress"]);
                IEnumerator CsViews(string subject, Vector3 csP, float yaw, (string, float, float, float)[] views, float settle = 2f)
                {
                    foreach (var (zoom, d, yawOff, pitch) in views)
                    {
                        Cam(csP, d, yaw + yawOff, pitch); yield return Settle(settle); Cam(csP, d, yaw + yawOff, pitch);
                        yield return Shot("cons_" + subject + "_" + zoom);
                    }
                }
                yield return Settle(3f);
                yield return CsViews("base", csHome, 30f, new[] { ("operational", 13f, 0f, -1f), ("tactical", 7f, 0f, -1f) }, 2.5f);
                // the finishing moment
                foreach (var csS in csSites)
                {
                    if ((bool?)csS["finisher"] != true) continue;
                    int fid = (int)csS["id"]; var fat = P(csS); float fyaw = csOut(fat) + 20f;
                    Cam(fat, 2.6f, fyaw, 36f); yield return Settle(2f); Cam(fat, 2.6f, fyaw, 36f);
                    yield return Shot("cons_finish_0_before");
                    float fw0 = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - fw0 < 120f && !(session.Structures.Buildings.TryGetValue(fid, out var csB) && csB.Done)) yield return null;
                    Debug.Log("FB-SHOTS construct finisher done after " + (Time.realtimeSinceStartup - fw0).ToString("0.0") + " s");
                    float fdone = Time.realtimeSinceStartup;
                    foreach (var (fname, ft) in new[] { ("1_done", .12f), ("2_puff", .6f), ("3_settle", 1.4f), ("3b_wake", 1.9f), ("3c_sweep", 2.5f), ("4_after", 3.2f) })   // fb/buildfeel: + the turret waking
                    {
                        while (Time.realtimeSinceStartup - fdone < ft) yield return null;
                        Cam(fat, 2.6f, fyaw, 36f); yield return Shot("cons_finish_" + fname);
                    }
                    yield return Wait(2f);
                    Cam(fat, 6f, fyaw, -1f); yield return Settle(1f); yield return Shot("cons_finish_5_tactical");
                }
                foreach (var csS in csSites)
                {
                    if ((bool?)csS["finisher"] == true) continue;
                    var csAt = P(csS);
                    yield return CsViews(csName(csS), csAt, csOut(csAt) + 20f, new[] { ("combat", 2.4f, 0f, 36f), ("tactical", 6f, 0f, -1f) });
                }
                foreach (var csS in csDefs)
                {
                    var csAt = P(csS);
                    yield return CsViews("def_" + csName(csS), csAt, csOut(csAt) + 200f, new[] { ("combat", 1.5f, 0f, 34f), ("close", 1.0f, 30f, 24f), ("tactical", 6f, 0f, -1f) });
                }
                var csRow = P(fbStage?["row"]);
                yield return CsViews("field", csField, YawAlong(-csRow.x, -csRow.z) + 30f, new[] { ("tactical", 6f, 0f, -1f), ("operational", 13f, 0f, -1f) });
                rts.PitchOverride = -1f;
            }

            // fb/citywalls (2026-12-23): the 'fbwalls' staging (server devWallsScenario.js; tools/fb-shots.mjs --scenario=walls). Your
            // city's wall at level 1 (walls_l1_*), a hostile squad and tank turned back at a gate (walls_gate_hostiles), the wall
            // raised to reinforced and fortress concrete (walls_l2_*, walls_l3_*), a breach, and the nearest large rock (rocks_*).
            // fb/citywalls2: a low shot per level, damaged pieces (walls_damage_*), mended pieces in their forms (walls_forms_*),
            // your troops leaving by several gates (walls_exit_*) and the breach's rubble close, low and tactical.
            if (Want("unitexit")) yield return UnitExitShots(dir, Cam, Shot, Settle);   // fb/unitexit (GameBootstrap.UnitExitShots.cs)
            if (battleKey == "fbsamroof2" || battleKey == "fbsitefog" || battleKey == "fbwallstide") yield return RcPolishShots(only, Cam, Shot, Settle);   // rcpolish (GameBootstrap.RcPolishShots.cs)
            if (battleKey == "fbforest" && !only.Contains(",treepush,")) yield return ForestDriveShots(Cam, Shot, Settle);   // fb/forestdrive (GameBootstrap.ForestDriveShots.cs)
            if (battleKey == "fbinfantry") yield return InfantryShots(Cam, Shot, Settle);   // fb/infantryanim (GameBootstrap.InfantryShots.cs)
            if (battleKey == "fbcrater") yield return GroundFixShots(Cam, Shot, Settle);   // fb/groundfix (GameBootstrap.GroundFixShots.cs)
            if (battleKey == "fbairflight") yield return AirFlightShots(AimAir, Cam, AimAt, Shot, Settle, Wait);   // airflight (GameBootstrap.AirFlightShots.cs)
            if (battleKey == "fbbombrun") yield return BombRunShots(dir, Cam, Shot, Settle);   // fb/bombchevron (GameBootstrap.BombRunShots.cs)
            if (only.Contains(",terrainlook,")) yield return TerrainLookShots(dir, Cam, Shot, Settle);   // fb/terrainlook (GameBootstrap.TerrainLookShots.cs), any staging
            if (only.Contains(",grassfull,")) yield return GrassFullShots(Cam, Shot, Settle);   // fb/grassfix: views full of grass (GameBootstrap.GrassShots.cs)
            if (only.Contains(",treepass,")) yield return TreePassShots(Cam, Shot, Settle);   // fb/treepass: today's oak and bush beside the new ones (GameBootstrap.TreePassShots.cs)
            if (only.Contains(",treeseason,")) yield return TreeSeasonShots(Cam, Shot, Settle);   // fb/treepass: a real wood through the seasons
            if (only.Contains(",treefire,")) yield return TreeFireShots(Cam, Shot, Settle, dir);   // fb/treepass: the crowns as a forest fire passes (the default staging)
            if (only.Contains(",treefront,")) yield return TreeFrontShots(Cam, Shot, Settle, dir);   // fb/treepass: the front through a mixed wood, and the count of trees that went black without burning (--scenario=flames)
            if (only.Contains(",firelate,")) yield return FireLateShots(Cam, Shot, Settle, dir);   // fb/firelook: a forest fire late in a match (GameBootstrap.FireFrontShots.cs, --scenario=firelate)
            if (only.Contains(",treefall,")) yield return TreeFallShots(Cam, Settle, dir);   // fb/treepass: every kind going over (clips)
            if (only.Contains(",treeburn,")) yield return TreeBurnShots(Cam, Shot, Settle, dir);   // fb/treepass: every kind burning and burnt out
            if (only.Contains(",treepush,")) yield return TreePushShots(Cam, Shot, Settle, dir);   // fb/treepass: a tank pushing through a wood (clips, --scenario=forest)
            if (only.Contains(",grassgpu,")) yield return GrassShots(dir, Cam, Shot, Settle);   // fb/grassgpu (GameBootstrap.GrassShots.cs), any staging
            if (only.Contains(",wrecks,")) yield return WreckShots(Cam, Shot, Settle);   // fb/wrecks (GameBootstrap.WreckShots.cs), the 'fbveh' staging
            if (Want("walls"))
            {
                var home = P(fbStage?["home"]);
                IEnumerator Restage(string key)
                {
                    bool done = false;
                    net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = key }, r => { if (r.Raw?["scenario"]?["fb"] is JObject f) fbStage = f; done = true; });
                    float until = Time.realtimeSinceStartup + 10f;
                    while (!done && Time.realtimeSinceStartup < until) yield return null;
                    yield return Wait(2.5f);
                }
                IEnumerator WallViews(string tag)
                {
                    var gate = P(fbStage?["gate"]);
                    float toward = YawAlong(g.DxWrap(gate.x, home.x), home.z - gate.z);
                    Cam(home, 8f, 30f, -1f); yield return Settle(3f); Cam(home, 8f, 30f, -1f); yield return Shot("walls_" + tag + "_tactical");
                    Cam(gate, 2.4f, toward + 180f, 30f); yield return Settle(1.5f); yield return Shot("walls_" + tag + "_gate");
                    Cam(gate, 2.4f, toward + 120f, 22f); yield return Settle(1f); yield return Shot("walls_" + tag + "_close");
                    Cam(gate, 1.7f, toward + 150f, 12f); yield return Settle(1f); yield return Shot("walls_" + tag + "_low");
                }
                IEnumerator Views(string tag, Vector3 at)
                {
                    float toward = YawAlong(g.DxWrap(at.x, home.x), home.z - at.z);
                    foreach (var (name, d, yawOff, pitch) in new[] { ("close", 2.2f, 160f, 30f), ("low", 1.6f, 200f, 13f), ("tactical", 6f, 190f, -1f) })
                    {
                        Cam(at, d, toward + yawOff, pitch); yield return Settle(1.5f); yield return Shot("walls_" + tag + "_" + name);
                    }
                }
                yield return WallViews("l1");
                var gate0 = P(fbStage?["gate"]);
                yield return Wait(6f);
                Debug.Log("FB-SHOTS walls hostiles " + fbStage?["hostile"]);
                Cam(gate0, 3.2f, YawAlong(g.DxWrap(gate0.x, home.x), home.z - gate0.z) + 200f, 34f); yield return Settle(1f); yield return Shot("walls_gate_hostiles");
                yield return Restage("fbwallsdamage");
                if (fbStage?["hurt"] is JObject) yield return Views("damage", P(fbStage["hurt"]));
                yield return Restage("fbwallsforms");
                if (fbStage?["forms"] is JObject) yield return Views("forms", P(fbStage["forms"]));
                yield return Restage("fbwalls2"); yield return WallViews("l2");
                yield return Restage("fbwalls3"); yield return WallViews("l3");
                yield return Restage("fbwallsexit");
                Debug.Log("FB-SHOTS walls exits " + fbStage?["exits"] + " gates " + fbStage?["gateList"]);
                Cam(home, 7f, 30f, -1f); yield return Settle(1.5f); yield return Shot("walls_exit_tactical_a");
                if (fbStage?["gateList"] is JArray gl)
                    for (int k = 0; k < Mathf.Min(2, gl.Count); k++)
                    {
                        var gk = P(gl[k]); float tw = YawAlong(g.DxWrap(gk.x, home.x), home.z - gk.z);
                        Cam(gk, 2.3f, tw + 150f, 26f); yield return Settle(.8f); yield return Shot("walls_exit_gate" + k + "_close");
                        Cam(gk, 1.6f, tw + 200f, 12f); yield return Settle(.6f); yield return Shot("walls_exit_gate" + k + "_low");
                    }
                Cam(home, 7f, 30f, -1f); yield return Settle(1f); yield return Shot("walls_exit_tactical_b");
                yield return Restage("fbwallsbreach");
                if (fbStage?["breach"] is JObject) { var br = P(fbStage["breach"]); Cam(br, 2.6f, 60f, 30f); yield return Settle(1.5f); yield return Shot("walls_breach"); yield return Views("breach", br); }
                if (fbStage?["rock"] is JObject) { var rk = P(fbStage["rock"]); Cam(rk, 1.6f, 40f, 28f); yield return Settle(2f); yield return Shot("rocks_close"); Cam(rk, 5f, 40f, -1f); yield return Settle(1f); yield return Shot("rocks_tactical"); }
                rts.PitchOverride = -1f;
            }

            // fb/allybuild (2026-12-28): the 'fbally' staging (server devAllyScenario.js; tools/fb-shots.mjs --scenario=ally). A2: your
            // teammate's base with its own wall; your AA Battery (its anti-aircraft cover), bunker, anti-armour emplacement and trench
            // on its land outside the wall line; the base selected (no wheel: it is the ally's); a bunker ghost inside it (refused) and
            // outside it (allowed). A1: your Tier III base, six slot turrets and no wall: its wheel's City perimeter "Build the city wall".
            // airctl (2026-12-28): the 'fbair' staging (server devAirScenario.js; tools/fb-shots.mjs --scenario=air): an air wing over
            // a ground column. The HUD with nothing selected (the air wing chip), the column and aircraft selected together (the
            // split buttons), the aircraft split off (their order lines: escort, patrol area, hover) and the whole wing selected.
            // With -perf-off airctl the same frames show the client as it was (the before shots).
            if (Want("airctl"))
            {
                var acHome = P(fbStage?["home"]); var acCol = P(fbStage?["column"]);
                var acGround = new System.Collections.Generic.List<int>(); var acAir = new System.Collections.Generic.List<int>();
                if (fbStage?["ground"] is JArray acG) foreach (var t in acG) acGround.Add((int)t);
                if (fbStage?["air"] is JArray acA) foreach (var t in acA) acAir.Add((int)t);
                var acMid = acHome + (acCol - acHome) * .9f;
                Cam(acMid, 6.5f, 42f, 46f); yield return Settle(6f); Cam(acMid, 6.5f, 42f, 46f);
                if (commander != null) commander.ClearSelection();
                yield return Wait(.6f); yield return WindowShot("airctl_hud");
                if (commander != null)
                {
                    var both = new System.Collections.Generic.List<int>(acGround); both.AddRange(acAir);
                    commander.SelectUnits(both); yield return Wait(.8f); yield return WindowShot("airctl_mixed");
                    commander.SplitSelection(true); yield return Wait(.8f); yield return WindowShot("airctl_split");
                    commander.ClearSelection(); yield return Wait(.3f);
                    commander.SelectAirWing(false); yield return Wait(.8f); yield return WindowShot("airctl_wing");
                    Cam(acCol, 3.4f, 40f, 38f); yield return Settle(1.5f); Cam(acCol, 3.4f, 40f, 38f); yield return WindowShot("airctl_wing_close");
                    commander.ClearSelection();
                }
                rts.PitchOverride = -1f;
            }

            // aircombat (2026-12-28): the 'fbaircombat' staging (server devAirCombatScenario.js; tools/fb-shots.mjs --scenario=aircombat).
            // The bomber selected (its run line, release bar and stick footprint) as it lines up on the column, then followed through
            // the release (bay open, bombs falling) and the stick walking across the column; a mobile air defense's missiles at a
            // fighter jet that flares (the missile veering off onto the flares); an AA Battery's radar SAMs at a helicopter that
            // answers with chaff; and the rebuilt helicopter close up and from the command view.
            if (Want("aircombat"))
            {
                var acCol = P(fbStage?["column"]); var acFl = P(fbStage?["flares"]);
                int AcId(string acKey) => fbStage?[acKey]?["id"] != null ? (int)fbStage[acKey]["id"] : 0;
                int acBomber = AcId("bomber"), acJet = AcId("jet"), acHeli = AcId("heli"), acAa = AcId("aa"), acBat = AcId("battery");
                var acBatP = fbStage?["battery"] is JObject ? P(fbStage["battery"]) : P(fbStage?["base"]);
                Debug.Log("FB-SHOTS aircombat staged " + fbStage);
                // an aircraft followed for secs (the view settles on it), then aimed and rendered in the same frame
                IEnumerator AcTrack(int acId, float acD, float acYaw, float acPitch, float acSecs, string acName)
                {
                    float acEnd = Time.realtimeSinceStartup + acSecs;
                    while (Time.realtimeSinceStartup < acEnd && AimAir(acId, acD, acYaw, acPitch)) yield return null;
                    if (!AimAir(acId, acD, acYaw, acPitch)) { Debug.Log("FB-SHOTS aircombat: lost " + acId + " for " + acName); yield break; }
                    Clean(acName); yield return null;
                }
                // 1. the bombing run
                Cam(acCol, 9f, 30f, 52f); yield return Settle(3f);
                if (commander != null && acBomber > 0) commander.SelectUnits(new[] { acBomber });
                float acStart = Time.realtimeSinceStartup, acUntil = acStart + 120f;
                bool acPlan = false;
                while (Time.realtimeSinceStartup < acUntil && fbBombAt < acStart)
                {
                    // the run planned (the bomber on its circuit, the line on the ground): one frame from high over the column
                    if (!acPlan && Time.realtimeSinceStartup > acStart + 12f) { Cam(acCol, 11f, 30f, 58f); yield return Settle(.4f); Cam(acCol, 11f, 30f, 58f); yield return Shot("aircombat_bomb_plan"); acPlan = true; }
                    if (acPlan && units.TryGetDrawnPoint(session.Units, acBomber, out var acBxz, out _))
                    {
                        var acB = new Vector3(acBxz.x, 0, acBxz.y);
                        if ((acB - acCol).sqrMagnitude < 64f) { AimAir(acBomber, 7f, 30f, 58f); }
                    }
                    yield return null;
                }
                if (fbBombAt >= acStart)
                {
                    // (the bomber flies high: the camera stays steep and back so it is above the drawn aircraft)
                    yield return AcTrack(acBomber, 7f, 30f, 58f, 0f, "aircombat_bomb_release");
                    yield return AcTrack(acBomber, 4.2f, 110f, 62f, .5f, "aircombat_bomb_bay");
                    yield return AcTrack(acBomber, 8f, 200f, 50f, .4f, "aircombat_bomb_fall");
                    Cam(acCol, 6.5f, 30f, 42f);
                    yield return Wait(.8f); yield return Shot("aircombat_bomb_stick");
                    yield return Wait(1.2f); yield return Shot("aircombat_bomb_after");
                    Cam(acCol, 3.2f, 60f, 38f); yield return Wait(.4f); yield return Shot("aircombat_bomb_close");
                }
                else Debug.Log("FB-SHOTS aircombat: no bomb released");
                if (commander != null) commander.ClearSelection();
                // 2. and 3. AA missiles against flares (the jet over the mobile air defense) and chaff (the helicopter over the battery)
                foreach (var (acTag, acShooter, acFocus, acTarget) in new[] { ("flares", acAa, acFl, acJet), ("chaff", acBat, acBatP, acHeli) })
                {
                    if (acShooter == 0) { Debug.Log("FB-SHOTS aircombat: no " + acTag + " launcher"); continue; }
                    Cam(acFocus, 5.5f, 35f, 30f); yield return Settle(2f);
                    for (int acK = 0; acK < 3; acK++)
                    {
                        float acSince = Time.realtimeSinceStartup, acWait = acSince + 25f;
                        // follow the aircraft at about the shot's zoom meanwhile, so the decoys are presented at that zoom's scale
                        while (Time.realtimeSinceStartup < acWait && !(fbAAMissileAt >= acSince && fbAAMissileShooter == acShooter && fbAAMissileTarget == acTarget))
                        { AimAir(acTarget, 4.5f, 35f + acK * 25f, 42f); yield return null; }
                        if (fbAAMissileAt < acSince) { Debug.Log("FB-SHOTS aircombat: no " + acTag + " launch"); break; }
                        // frame the launcher and the aircraft together, then the missile's flight, the veer and the burst
                        Vector3 acAir = acFocus;
                        if (units.TryGetDrawnPoint(session.Units, acTarget, out var acAxz, out _)) acAir = new Vector3(acAxz.x, 0, acAxz.y);
                        var acMid = (acFocus + acAir) * .5f;
                        float acSpan = Mathf.Clamp((acAir - acFocus).magnitude * 1.4f, 4f, 9f);
                        Cam(acMid, Mathf.Min(acSpan, 6f), 35f + acK * 25f, 40f);
                        yield return Wait(.1f); yield return Shot("aircombat_" + acTag + "_" + acK + "_launch");
                        // then on the decoys the aircraft left behind it (they hang where it was): the missile closing and, fooled,
                        // veering onto them and bursting there; else on the aircraft
                        if (fbFlareAt >= acSince)
                        {
                            var acD = new Vector3(fbFlareP.x, 0, fbFlareP.z); float acH = fbFlareP.y - session.World.GroundHeight(acD.x, acD.z);
                            AimAt(acD, acH, 3.6f, 35f + acK * 25f, 40f); yield return null; AimAt(acD, acH, 3.6f, 35f + acK * 25f, 40f); Clean("aircombat_" + acTag + "_" + acK + "_veer"); yield return null;
                            yield return Wait(.1f); AimAt(acD, acH, 3.6f, 35f + acK * 25f, 40f); yield return null; Clean("aircombat_" + acTag + "_" + acK + "_burst"); yield return null;
                            if (acK == 0) { yield return Wait(.35f); AimAt(acD, acH, 2.4f, 200f, 36f); yield return null; AimAt(acD, acH, 2.4f, 200f, 36f); Clean("aircombat_" + acTag + "_cloud"); yield return null; }
                        }
                        else
                        {
                            yield return AcTrack(acTarget, 3.2f, 35f + acK * 25f, 48f, .05f, "aircombat_" + acTag + "_" + acK + "_veer");
                            yield return AcTrack(acTarget, 3.2f, 35f + acK * 25f, 48f, .12f, "aircombat_" + acTag + "_" + acK + "_burst");
                        }
                    }
                }
                // 3b. rockets easy to track: the striker helicopter's rockets at the column, close behind it, then from the command view
                int acStriker = AcId("striker");
                for (int acR = 0; acR < 4 && acStriker > 0; acR++)
                {
                    bool acFar = acR >= 2;
                    float acRs = Time.realtimeSinceStartup, acRw = acRs + 20f;
                    while (Time.realtimeSinceStartup < acRw && !(fbRailLaunch >= acRs && fbRailShooter == acStriker))
                    { if (acFar) Cam(acCol, 34f, 30f, 56f); else AimAir(acStriker, 3.6f, 200f + acR * 40f, 30f); yield return null; }
                    if (fbRailLaunch < acRs) { Debug.Log("FB-SHOTS aircombat: no striker launch"); break; }
                    yield return Wait(acR % 2 == 0 ? .12f : .35f);
                    if (acFar) { Cam(acCol, 34f, 30f, 56f); yield return null; Clean("aircombat_rockets_command_" + acR); yield return null; }
                    else yield return AcTrack(acStriker, 3.6f, 200f + acR * 40f, 30f, 0f, "aircombat_rockets_close_" + acR);
                }
                // 4. the rebuilt helicopter: close from three sides, beside the column for scale, and from the command view
                if (acHeli > 0)
                {
                    float[] acHy = { 20f, 100f, 200f }, acHp = { 16f, 8f, 30f };
                    for (int acV = 0; acV < acHy.Length; acV++) yield return AcTrack(acHeli, 1.8f, acHy[acV], acHp[acV] + 14f, 1f, "aircombat_heli_close_" + acV);
                    yield return AcTrack(acHeli, 14f, 30f, 55f, 1.2f, "aircombat_heli_command");
                }
                rts.PitchOverride = -1f;
            }

            if (Want("allybuild"))
            {
                var abHome = P(fbStage?["home"]); var abAlly = P(fbStage?["ally"]);
                int abAllyId = fbStage?["ally"]?["id"] != null ? (int)fbStage["ally"]["id"] : 0, abHomeId = fbStage?["home"]?["id"] != null ? (int)fbStage["home"]["id"] : 0;
                Debug.Log("FB-SHOTS allybuild staged " + fbStage);
                Cam(abAlly, 7.5f, 35f, 40f); yield return Settle(3f); Cam(abAlly, 7.5f, 35f, 40f); yield return Shot("ally_base_tactical");
                foreach (var k in new[] { "aa", "bunker", "turret" })
                    if (fbStage?[k] is JObject abX) { var xp = P(abX); Cam(xp, 2f, 35f, 30f); yield return Settle(1.5f); Cam(xp, 2f, 35f, 30f); yield return Shot("ally_" + k + "_close"); }
                if (hud != null && commander != null && abAllyId != 0)
                {
                    Cam(abAlly, 7f, 35f, 45f); yield return Settle(1.5f);
                    commander.SelectObjective(abAllyId); yield return Wait(1f); yield return WindowShot("ally_base_selected");
                    commander.ClearSelection(); yield return Wait(.4f);
                    // a bunker ghost inside the ally's base (refused), then on its land outside the wall (allowed)
                    foreach (var (k, shot) in new[] { ("inside", "ally_ghost_inside"), ("free", "ally_ghost_outside") })
                    {
                        if (!(fbStage?[k] is JObject gp)) continue;
                        var gw = P(gp); gw.y = session.World.GroundHeight(gw.x, gw.z);
                        Cam(abAlly + (gw - abAlly) * .5f, 6f, 35f, 45f); yield return Settle(1f);
                        commander.BeginFieldConstruction("bunker");
                        var sp = rts.ToScreen(gw);   // map space (RtsCamera.ToScreen)
                        global::SE.Runtime.Input.InputFacade.FbMouse = new Vector2(sp.x, sp.y);
                        // the commander is not updated while capturing (GameBootstrap): drive its placement preview here
                        for (float until = Time.realtimeSinceStartup + 2f; Time.realtimeSinceStartup < until;) { commander.Update(Time.unscaledTime, false); yield return null; }
                        yield return WindowShot(shot);
                        commander.Cancel(); global::SE.Runtime.Input.InputFacade.FbMouse = null; yield return Wait(.4f);
                    }
                }
                if (hud != null && abHomeId != 0)
                {
                    Cam(abHome, 7f, 35f, 45f); yield return Settle(2f); Cam(abHome, 7f, 35f, 45f); yield return Shot("a1_tier3_base");
                    hud.FbOpenBase(abHomeId); yield return Wait(.6f);
                    hud.FbEnter("upgrades"); yield return Wait(.5f);
                    hud.FbHover("perimeter"); yield return Wait(.8f); yield return WindowShot("a1_tier3_wall_entry");
                    hud.FbClose(); yield return Wait(.3f);
                }
                rts.PitchOverride = -1f;
            }

            // fb/baseground (2026-12-26): the 'fbbase1' staging (server devBaseGroundScenario.js; tools/fb-shots.mjs --scenario=base,
            // per --biomes). Your base at Tier I, II and III (restaged 'fbbase2', 'fbbase3'): the compound at operational and
            // tactical zoom, the hub's ring road and spokes, a socket's pad and causeway, the edge where the base meets the land,
            // an entrance road and a close look at the paving. Names bg_<biome>_l<tier>_<view>.
            if (Want("baseground"))
            {
                string bgBiome = opts.Get("biome", "auto");
                IEnumerator BgRestage(string key)
                {
                    bool done = false;
                    net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = key }, r => { if (r.Raw?["scenario"]?["fb"] is JObject f) fbStage = f; done = true; });
                    float until = Time.realtimeSinceStartup + 10f;
                    while (!done && Time.realtimeSinceStartup < until) yield return null;
                    yield return Wait(2.5f);
                }
                IEnumerator BgViews(int tier)
                {
                    var home = P(fbStage?["home"]);
                    var pad = fbStage?["pad"] is JObject ? P(fbStage["pad"]) : home + new Vector3(1.4f, 0, 0);
                    var edge = fbStage?["edge"] is JObject ? P(fbStage["edge"]) : home + new Vector3(2.7f, 0, 0);
                    var toPad = new Vector3(g.DxWrap(home.x, pad.x), 0, pad.z - home.z); toPad = toPad.sqrMagnitude > 1e-4f ? toPad.normalized : Vector3.right;
                    var toEdge = new Vector3(g.DxWrap(home.x, edge.x), 0, edge.z - home.z); toEdge = toEdge.sqrMagnitude > 1e-4f ? toEdge.normalized : Vector3.right;
                    float padYaw = YawAlong(toPad.x, toPad.z), edgeYaw = YawAlong(toEdge.x, toEdge.z);
                    string tag = "bg_" + bgBiome + "_l" + tier + "_";
                    Cam(home, 13f, 30f); yield return Settle(3f); Cam(home, 13f, 30f); yield return Shot(tag + "operational");
                    Cam(home, 6.5f, 30f); yield return Settle(1.5f); yield return Shot(tag + "tactical");
                    Cam(home + toPad * .95f, 2.2f, padYaw + 150f, 38f); yield return Settle(1f); yield return Shot(tag + "combat_hub");
                    Cam(home + toPad * 1.15f, 2.0f, padYaw + 200f, 34f); yield return Settle(1f); yield return Shot(tag + "combat_pad");
                    Cam(edge, 2.4f, edgeYaw + 160f, 32f); yield return Settle(1f); yield return Shot(tag + "combat_edge");
                    Cam(home + toEdge * 1.6f, 1.15f, edgeYaw + 120f, 30f); yield return Settle(1f); yield return Shot(tag + "close");
                    if (fbStage?["entry"] is JObject)
                    {
                        var entry = P(fbStage["entry"]);
                        var toEntry = new Vector3(g.DxWrap(home.x, entry.x), 0, entry.z - home.z);
                        var at = home + toEntry.normalized * 3.1f;
                        float ey = YawAlong(toEntry.x, toEntry.z);
                        Cam(at, 3.0f, ey + 140f, 34f); yield return Settle(1f); yield return Shot(tag + "entry");
                    }
                }
                yield return BgViews(1);
                yield return BgRestage("fbbase2"); yield return BgViews(2);
                yield return BgRestage("fbbase3"); yield return BgViews(3);
                Cam(P(fbStage?["home"]), 6.5f, 30f); yield return Wait(3f);
                Debug.Log($"FB-SHOTS perf bg_{bgBiome} tactical: {waitFps:0.0} fps");
                Cam(P(fbStage?["home"]), 13f, 30f); yield return Wait(3f);
                Debug.Log($"FB-SHOTS perf bg_{bgBiome} operational: {waitFps:0.0} fps");
                rts.PitchOverride = -1f;
            }

            // fb/cleanup (2026-12-22): the 'fbridge' staging (server stageRidge; tools/fb-shots.mjs --scenario=ridge). First your
            // base close and wide (base_close, base_wide: no decorative buildings around it now). Then the ridge side-on and low,
            // while a Warthog, a helicopter and a bomber patrol across it (ridge_NN, every .6 s while one is within 5 of it).
            // With -perf-off airterrain the aircraft keep the old fixed height over the ground (the before shots). FB-ALT
            // lines log each aircraft's drawn height over the ground under it.
            // mapevents (2026-12-22): the 'fbmev' staging (server stageMapEvents; tools/fb-shots.mjs --scenario=mev, and
            // --scenario=mevoff for the same scene without events). Shots are named mev_after_* / mev_before_*: the warnings with
            // the interface (banner, minimap marks) and the storm at operational and strategic zoom. (The flood and the supply
            // drop were removed 2026-12-28, and their shots with them.)
            if (Want("mev"))
            {
                string tag = battleKey == "fbmev" ? "mev_after_" : "mev_before_";
                var ford = P(fbStage?["ford"]); var from = P(fbStage?["from"]);
                var fdir = fbStage?["dir"] is JObject fd ? new Vector2((float)fd["x"], (float)fd["z"]) : new Vector2(1f, 0f);
                float across = YawAlong(-fdir.y, fdir.x), along = YawAlong(fdir.x, fdir.y);
                float t0 = Time.realtimeSinceStartup;
                IEnumerator At(float s) { while (Time.realtimeSinceStartup - t0 < s) yield return null; }
                Cam(ford, 16f, along + 25f); yield return At(2.5f); Cam(ford, 16f, along + 25f);
                yield return WindowShot(tag + "warn_ui");
                Cam(ford, 16f, along + 25f); yield return At(19f); Cam(ford, 16f, along + 25f); yield return WindowShot(tag + "live_ui");
                Cam(ford, 22f, along); yield return Settle(1f); yield return Shot(tag + "storm_op");
                Cam(ford, 70f, along); yield return Settle(1.5f); yield return Shot(tag + "storm_far");
                Cam(ford + (from - ford) * .4f, 10f, across + 20f, 40f); yield return At(30f); Cam(ford + (from - ford) * .4f, 10f, across + 20f, 40f); yield return Shot(tag + "column");
                Cam(ford, 5f, across, 30f); yield return Wait(4f);
                Debug.Log($"FB-SHOTS perf {tag}ford tactical: {waitFps:0.0} fps");
                Cam(ford, 22f, along); yield return Wait(4f);
                Debug.Log($"FB-SHOTS perf {tag}storm operational: {waitFps:0.0} fps");
                rts.PitchOverride = -1f;
            }
            // mapevents turret pass (2026-12-23): the 'fbturret' staging (server stageTurrets; tools/fb-shots.mjs --scenario=turret, and
            // --scenario=turretoff for the base without the conversions and with -perf-off turretui: the before frames). Shots
            // turret_after_* / turret_before_*: the base, each turret close (the head and props by path and level), and the
            // perimeter wheel opened on a sandbag position, on a turret's upgrade and on a new turret's path choice.
            if (Want("turret"))
            {
                string tag = battleKey == "fbturret" ? "turret_after_" : "turret_before_";
                var home = P(fbStage?["home"]);
                int IdOf(string k) => fbStage?[k]?["id"] != null ? (int)fbStage[k]["id"] : 0;
                Cam(home, 6.5f, 35f, 38f); yield return Settle(3f); Cam(home, 6.5f, 35f, 38f); yield return Shot(tag + "base");
                // fb/turrets: the base's defences at tactical zoom too, and the flamethrower turret (slot 5) burning the riflemen
                // the staging walks at it (fb.hostile), three frames a moment apart
                Cam(home, 14f, 35f); yield return Settle(1.5f); yield return Shot(tag + "base_tactical");
                // fixall: the slots come up in full with the base selected (its wheel open), quiet otherwise
                if (fbStage?["bag"]?["site"] != null && commander != null)
                {
                    Cam(home, 6.5f, 35f, 38f); commander.SelectObjective((int)fbStage["bag"]["site"]); yield return Wait(1f);
                    yield return WindowShot(tag + "base_selected");
                    commander.ClearSelection(); yield return Wait(.4f);
                }
                if (fbStage?["ai3"] != null && fbStage?["hostile"] is JArray foes && foes.Count > 0)
                {
                    var fl = P(fbStage["ai3"]);
                    for (int f = 0; f < 3; f++) { Cam(fl, 2.6f, 35f, 34f); yield return Wait(.7f); yield return Shot(tag + "flame_" + f); }
                    Cam(fl, 6f, 35f, 40f); yield return Wait(.5f); yield return Shot(tag + "flame_wide");
                }
                foreach (var k in new[] { "conv", "open", "ai3", "aa1", "bag", "empty4" })
                {
                    if (fbStage?[k] == null) continue;
                    var at = P(fbStage[k]);
                    Cam(at, 1.7f, 35f, 32f); yield return Settle(1.5f); Cam(at, 1.7f, 35f, 32f); yield return Shot(tag + k);
                }
                IEnumerator Ui(string name, int id, string enter, string hover)
                {
                    if (id == 0 || hud == null) yield break;
                    var at = session.Structures.Buildings.TryGetValue(id, out var tb) && tb.HasPosition ? new Vector3(tb.X, 0f, tb.Z) : home;
                    Cam(home + (at - home) * .5f, 7f, 35f, 45f); yield return Settle(1.5f);
                    hud.FbOpenBuilding(id); yield return Wait(.6f);
                    if (enter != null) { hud.FbEnter(enter); yield return Wait(.5f); }
                    hud.FbHover(hover); yield return Wait(.8f);
                    yield return WindowShot(tag + name);
                    hud.FbClose(); yield return Wait(.3f);
                }
                if (IdOf("bag") != 0) yield return Ui("wheel_sandbag", IdOf("bag"), null, "sandbag:" + IdOf("bag"));
                else if (fbStage?["bag"]?["slot"] != null && hud != null)
                {
                    // fb/turrets: the perimeter wheel opened on an empty defence slot (a click on its blue outline)
                    int slot = (int)fbStage["bag"]["slot"], site = (int)fbStage["bag"]["site"];
                    var sp = P(fbStage["bag"]);
                    Cam(home + (sp - home) * .5f, 7f, 35f, 45f); yield return Settle(1.5f);
                    hud.FbOpenSlot(site, slot); yield return Wait(.6f);
                    hud.FbHover("dslot:" + slot); yield return Wait(.8f);
                    yield return WindowShot(tag + "wheel_slot");
                    hud.FbClose(); yield return Wait(.3f);
                }
                yield return Ui("wheel_upgrade", IdOf("aa1"), null, "turret:" + IdOf("aa1"));
                yield return Ui("wheel_paths", IdOf("open"), "turret:" + IdOf("open"), "path:av");
                rts.PitchOverride = -1f;
            }
            // fb/flames (2026-12-26): every fire in the 'fbflames' staging (tools/fb-shots.mjs --scenario=flames; before frames with
            // --perf-off=flames): the flamethrower turret at levels I-III close up mid-volley, the flame troopers, a burning building,
            // a burning wreck, the forest fire, and the base with all of them burning at mid and operational zoom (and at night)
            if (Want("flames"))
            {
                var flHome = P(fbStage?["home"]);
                var flFoes = new System.Collections.Generic.List<Vector3>();
                if (fbStage?["hostile"] is JArray flHostile) foreach (var h in flHostile) { var hp = UnitAt((int)h); if (hp.HasValue) flFoes.Add(hp.Value); }
                // fb/firelook: a motion clip (the user judges the fire's tempo): a fixed camera, the game clock locked to 30 frames a
                // second so the frames play back in real time whatever the capture costs (every shot is 2 frames: 15 a second), 6 s
                IEnumerator FireVideo(string tag, Vector3 at, float dist, float yaw, float pitch)
                {
                    Time.captureFramerate = 30;
                    for (int vf = 0; vf < 90; vf++) { Cam(at, dist, yaw, pitch); yield return Shot(tag + vf.ToString("000")); }
                    Time.captureFramerate = 0;
                }
                IEnumerator FreshTurret(int id) { float s0 = Time.realtimeSinceStartup; while ((!turretFlameAt.TryGetValue(id, out var ft) || time - ft > .12f) && Time.realtimeSinceStartup - s0 < 6f) yield return null; }
                // fb/firelook: the forest fire first, before it burns out
                if (fbStage?["fire"] is JObject flFire)
                {
                    var fp = P(flFire);
                    Cam(fp, 2.2f, 20f, 30f); yield return Settle(2f); Cam(fp, 2.2f, 20f, 30f); yield return Shot("flames_wildfire_close");
                    yield return FireVideo("flames_vidfire_", fp, 2.6f, 20f, 26f);
                    // fb/firelook: the forest fire by night while it still burns (taken with the other night shots it had burnt out)
                    {
                        int fireTod = atmosphere.TimeOfDay;
                        atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                        Cam(fp, 2.2f, 20f, 30f); yield return Settle(2f); yield return Shot("flames_wildfire_close_night");
                        yield return FireVideo("flames_vidfirenight_", fp, 2.6f, 20f, 26f);
                        Cam(fp, 12f, -20f, -1f); yield return Settle(2f); yield return Shot("flames_wildfire_operational_night");
                        atmosphere.TimeOfDay = fireTod; atmosphere.GameplayMood();
                    }
                    Cam(fp, 4.5f, -20f); yield return Settle(1.5f); yield return Shot("flames_wildfire_battle");
                    // fixall: the front and its smoke column from the wider zooms
                    Cam(fp, 12f, -20f, -1f); yield return Settle(3f); yield return Shot("flames_wildfire_operational");
                    Cam(fp, 40f, -20f, -1f); yield return Settle(2f); yield return Shot("flames_wildfire_strategic");
                    Cam(fp, 85f, -20f, -1f); yield return Settle(2f); yield return Shot("flames_wildfire_far");   // fb/firelook: the far cards
                    // fb/firelook: a low orbit round the forest fire (flames_orbitfire_###, for a video: do they read as sprites?)
                    Cam(fp, 1.7f, 0f, 18f); yield return Settle(1.5f);
                    for (int orbF = 0; orbF < 36; orbF++) { Cam(fp, 1.7f, orbF * 10f, 18f); yield return Shot("flames_orbitfire_" + orbF.ToString("000")); }
                }
                // fb/firelook (2026-12-29): the burning deaths. The staging's third flame squad burns an ordinary enemy squad; wait
                // for a man to fall burning, then follow him: stills at the run, the collapse and the char, and a frame sequence
                // (flames_burnvid_###, for a short video)
                if (fbStage?["victims"] is JArray flVic && flVic.Count > 0 && fbStage?["burners"] is JArray flBur && flBur.Count > 0)
                {
                    var bvp = Between((int)flBur[0], (int)flVic[0]);
                    if (bvp.HasValue) { Cam(bvp.Value, 2.4f, 80f, 30f); yield return Settle(1f); }
                    for (int bround = 0; bround < 2; bround++)
                    {
                        int bseen = units.BurnDeaths; float bs0 = Time.realtimeSinceStartup;
                        while (units.BurnDeaths == bseen && Time.realtimeSinceStartup - bs0 < 40f) yield return null;
                        if (units.BurnDeaths == bseen) break;
                        var bAt = new Vector3(units.LastBurnAt.x, 0, units.LastBurnAt.z); float tb = Time.realtimeSinceStartup;
                        float bYaw = 80f + bround * 120f;
                        if (bround == 0)
                        {
                            float bt0 = Time.realtimeSinceStartup; int bfno = 0;
                            while (Time.realtimeSinceStartup - bt0 < 7f && bfno < 90)
                            {
                                Cam(bAt, .75f, bYaw, 40f);
                                yield return Shot("flames_burnvid_" + bfno.ToString("000")); bfno++;
                            }
                        }
                        else
                        {
                            foreach (var (bt, btag) in new[] { (.35f, "run"), (1.3f, "fall"), (3.2f, "down"), (7f, "char") })
                            {
                                while (Time.realtimeSinceStartup - tb < bt) yield return null;
                                Cam(bAt, .75f, bYaw, 40f); yield return Shot("flames_burndeath_" + btag);
                            }
                        }
                    }
                    if (bvp.HasValue) { Cam(bvp.Value, 3.2f, 80f, 32f); yield return Shot("flames_burndeath_squad"); }
                }
                foreach (var key in new[] { "ai1", "ai2", "ai3" })
                {
                    if (!(fbStage?[key] is JObject tj)) continue;
                    var tp = P(tj); int tid = (int)tj["id"];
                    // the nearest staged hostile pair is this turret's: frame the gap, side-on to the jet
                    var foeAt = tp; float bestD = float.MaxValue;
                    foreach (var f in flFoes) { float dd = (f - tp).sqrMagnitude; if (dd < bestD) { bestD = dd; foeAt = f; } }
                    var mid = (tp + foeAt) * .5f; var flJet = foeAt - tp;
                    float side = YawAlong(-flJet.z, flJet.x);
                    Cam(mid, 2.4f, side, 30f); yield return Settle(1.5f);
                    yield return FreshTurret(tid); yield return Wait(.45f); Cam(mid, 2.4f, side, 30f); yield return Shot("flames_turret_" + key + "_side");
                    yield return FreshTurret(tid); yield return Wait(.7f); Cam(tp, 2.1f, YawAlong(flJet.x, flJet.z) + 35f, 28f); yield return Shot("flames_turret_" + key + "_behind");
                    if (key == "ai3") { yield return FreshTurret(tid); yield return Wait(.5f); Cam(mid, 5.5f, side, -1f); yield return Shot("flames_turret_ai3_tactical"); }
                }
                if (fbStage?["troopers"] is JArray flTroop && flTroop.Count > 0)
                {
                    int tg = fbStage?["targets"] is JArray flT && flT.Count > 0 ? (int)flT[0] : -1;
                    for (int k = 0; k < 3; k++)
                    {
                        int sq = (int)flTroop[k % flTroop.Count];
                        var p = Between(sq, tg);
                        if (p.HasValue) Cam(p.Value, k == 2 ? 3.6f : 2.2f, 60f + k * 70f, k == 2 ? 36f : 30f);
                        yield return FreshVolley(sq); yield return Wait(.35f);
                        if (p.HasValue) Cam(p.Value, k == 2 ? 3.6f : 2.2f, 60f + k * 70f, k == 2 ? 36f : 30f);
                        yield return Shot("flames_troopers_" + k);
                    }
                }
                if (fbStage?["burning"] is JArray flBurn && flBurn.Count > 0)
                {
                    var bp = P(flBurn[0]);
                    Cam(bp, 2.2f, 200f, 30f); yield return Settle(2f); Cam(bp, 2.2f, 200f, 30f); yield return Shot("flames_building_close");
                    yield return FireVideo("flames_vidbld_", bp, 2.2f, 200f, 28f);
                    Cam(bp, 5.5f, 200f, -1f); yield return Settle(1f); yield return Shot("flames_building_tactical");
                    // fb/firelook: a low orbit round the burning building (flames_orbitbld_###)
                    Cam(bp, 1.6f, 0f, 20f); yield return Settle(1.5f);
                    for (int orbB = 0; orbB < 36; orbB++) { Cam(bp, 1.6f, orbB * 10f, 20f); yield return Shot("flames_orbitbld_" + orbB.ToString("000")); }
                }
                if (fbStage?["wrecks"] is JArray flWreck && flWreck.Count > 0)
                {
                    var wp = P(flWreck[0]);
                    Cam(wp, 1.5f, 140f, 32f); yield return Settle(2f); Cam(wp, 1.5f, 140f, 32f); yield return Shot("flames_wreck_close");
                    yield return FireVideo("flames_vidwreck_", wp, 1.5f, 140f, 32f);
                    Cam(wp, 4f, 140f, -1f); yield return Settle(1f); yield return Shot("flames_wreck_tactical");
                }
                Cam(flHome, 9f, 30f, -1f); yield return Settle(2f); yield return Shot("flames_base_mid");
                Cam(flHome, 15f, 30f, -1f); yield return Settle(1.5f); yield return Shot("flames_base_operational");
                Debug.Log("FB-SHOTS perf flames_base fps " + waitFps.ToString("0.0") + " fx " + fx.Live + " lights " + fx.EffectLightsShown);
                {
                    int keepTod = atmosphere.TimeOfDay;
                    atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                    Cam(flHome, 9f, 30f, -1f); yield return Settle(3f); yield return Shot("flames_base_night");
                    // fb/firelook: the forest fire, a burning building and a burning tank by night

                    if (fbStage?["burning"] is JArray nb && nb.Count > 0) { Cam(P(nb[0]), 2.2f, 200f, 30f); yield return Settle(1.5f); yield return Shot("flames_building_close_night"); }
                    if (fbStage?["wrecks"] is JArray nw && nw.Count > 0) { Cam(P(nw[0]), 1.5f, 140f, 32f); yield return Settle(1.5f); yield return Shot("flames_wreck_close_night"); }
                    if (fbStage?["ai3"] is JObject n3)
                    {
                        yield return FreshTurret((int)n3["id"]); yield return Wait(.45f);
                        Cam(P(n3), 3f, 200f, 32f); yield return Shot("flames_turret_ai3_night");
                    }
                    atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                }
                rts.PitchOverride = -1f;
            }
            // fb/buildingfire (2026-12-29): the 'fbbldfire' staging (server devBuildingFireScenario.js; tools/fb-shots.mjs
            // --scenario=bldfire). Facilities held at damage bands 1-3 while burning, one burning through every band (the stage
            // time-lapse), one brought down by its fire and raised again after (a collapse by day and one by night), vehicles
            // smouldering and on fire, a burning wreck, the level-III flamethrower turret burning two made-to-last squads (its
            // jet, landing fire and napalm). Stills at close / mid / far by day and by night; for each subject (band 2, band 3,
            // the burning tank, the flamethrower, the napalm, the collapse) an 8 fps contact-sheet run (bf_sheet_*_###, a still
            // camera, a shot every 1/8 s of game time) and a real-tempo orbit (bf_orbit_*_###, 30 a second of game time: the
            // rework found the old clips ran the game clock at 30 frames a second over two-frame shots, so they played back at
            // twice the real speed); the stage time-lapse (bf_lapse_day_###). FB-SHOTS perf lines at the zooms.
            if (Want("bldfire"))
            {
                int Id(string role) => fbStage?[role] is JObject o && o["id"] != null ? (int)o["id"] : -1;
                Vector3 At(string role) => P(fbStage?[role]);
                bool Standing(int id) => id >= 0 && session.Structures.Buildings.TryGetValue(id, out var sb) && sb.State != "ruin" && sb.Hp > 0;
                int BandOf(int id) => session.Structures.Buildings.TryGetValue(id, out var sb) ? SE.Core.World.StructureStore.DamageBand(sb.Hp) : -1;
                var veh = fbStage?["vehicles"] as JObject;
                Vector3 VehAt(string key) { var id = veh?[key]; var p = id != null && id.Type == JTokenType.Integer ? UnitAt((int)id) : null; return p ?? P(veh?["field"]); }
                int[] targets = Ids("hostile");
                var flamerAt = P(fbStage?["flamer"]);
                Vector3 TargetAt() { foreach (var h in targets) { var p = UnitAt(h); if (p.HasValue) return p.Value; } return flamerAt + new Vector3(1.5f, 0, 0); }
                // each shot is two rendered frames: the game clock at 2 x fps frames a second gives one shot every 1/fps s
                IEnumerator Clip(string tag, Vector3 at, float dist, float yaw, float pitch, int frames, int fps, float spin = 0f)
                {
                    Time.captureFramerate = fps * 2;
                    for (int f = 0; f < frames; f++) { Cam(at, dist, yaw + spin * f, pitch); yield return Shot(tag + f.ToString("000")); }
                    Time.captureFramerate = 0;
                }
                // a subject: 32 shots at 8 fps (4 s) from a still camera, then a 5 s orbit through 90 degrees at 30 fps
                int flamerId = fbStage?["flamer"] is JObject fo && fo["id"] != null ? (int)fo["id"] : -1;
                // look-dev runs: SE_BF_ONLY (environment) names the parts to take: day / night (neither: both), stills, collapse,
                // lapse, subjects (all five) or band2 / band3 / tank / flamer / napalm; unset takes everything
                var bfOnly = (System.Environment.GetEnvironmentVariable("SE_BF_ONLY") ?? "").Split(',');
                bool bfAll = bfOnly.Length == 1 && bfOnly[0].Length == 0;
                bool BfHas(string p) => System.Array.IndexOf(bfOnly, p) >= 0;
                bool BfPart(string p) => bfAll || BfHas(p);
                bool BfTod(string tod) => bfAll || BfHas(tod) || !BfHas("day") && !BfHas("night");
                bool BfSubject(string name) => bfAll || BfHas(name) || BfHas("subjects");
                foreach (var role in new[] { "cycle", "band1", "band2", "band3", "doomed" })
                    Debug.Log("FB-SHOTS bldfire role " + role + " = " + (fbStage?[role] is JObject ro ? (string)ro["type"] + " #" + ro["id"] : "none"));
                IEnumerator Subject(string name, string tod, Vector3 at, float dist, float yaw, float pitch)
                {
                    if (!BfSubject(name)) yield break;
                    Cam(at, dist, yaw, pitch); yield return Settle(1.2f);
                    // the flamethrower's subjects start on a fresh volley (it fires in bursts)
                    if (name == "flamer" || name == "napalm")
                    {
                        float s0 = Time.realtimeSinceStartup;
                        while ((!turretFlameAt.TryGetValue(flamerId, out var ft) || time - ft > .12f) && Time.realtimeSinceStartup - s0 < 8f) { Cam(at, dist, yaw, pitch); yield return null; }
                    }
                    yield return Clip("bf_sheet_" + name + "_" + tod + "_", at, dist, yaw, pitch, 32, 8);
                    yield return Clip("bf_orbit_" + name + "_" + tod + "_", at, dist, yaw, pitch, 150, 30, .6f);
                }
                IEnumerator Subjects(string tod)
                {
                    if (Standing(Id("band2"))) yield return Subject("band2", tod, At("band2"), 2.2f, 200f, 28f);
                    if (Standing(Id("band3"))) yield return Subject("band3", tod, At("band3"), 2.2f, 200f, 28f);
                    yield return Subject("tank", tod, VehAt("burning"), 1.4f, 140f, 30f);
                    // the flamethrower from the side of its jet (yaw 0 looks along Unity +z, map -z)
                    var tp = TargetAt(); var jd = tp - flamerAt;
                    float side = Mathf.Atan2(-jd.z, -jd.x) * Mathf.Rad2Deg;
                    yield return Subject("flamer", tod, (flamerAt + tp) * .5f, Mathf.Clamp(jd.magnitude * 1.5f, 2.2f, 3.6f), side, 30f);
                    yield return Subject("napalm", tod, TargetAt(), 1.5f, side + 35f, 34f);
                }
                // the collapse: the burning facility held at 15 % (the server raises a new one after each fall) watched until
                // it comes down, from 5 s before the fall to 10 s after at 30 a second (the sheet is cut from it at 8), then
                // an orbit of the rubble fire and stills of the rubble 30, 70 and 120 s after the fall (the fire dying to a
                // smoulder: the wait runs ten times fast, no shots taken in it); framed on the building's own position, cached
                // before it falls. (A new one rises every ~204 s of real time: the search waits up to 220 s.)
                IEnumerator Collapse(string tod)
                {
                    int cyc = Id("cycle"); var home0 = P(fbStage?["home"]);
                    int Doomed(out Vector3 at)
                    {
                        at = Vector3.zero; int best = -1;
                        foreach (var kv in session.Structures.Buildings)
                        {
                            var sb = kv.Value;
                            if (kv.Key == cyc || !sb.HasPosition || sb.State == "ruin" || !sb.Fire || sb.Hp <= 0 || sb.Hp > 15) continue;
                            if ((new Vector2(sb.X - home0.x, sb.Z - home0.z)).sqrMagnitude > 25f) continue;
                            best = kv.Key; at = new Vector3(sb.X, 0, sb.Z);
                        }
                        return best;
                    }
                    float w0 = Time.realtimeSinceStartup; int dId = -1; var dp = home0;
                    while (dId < 0 && Time.realtimeSinceStartup - w0 < 220f) { dId = Doomed(out dp); if (dId < 0) { Cam(home0, 6f, 200f, -1f); yield return null; } }
                    if (dId < 0) { Debug.Log("FB-SHOTS bldfire collapse " + tod + ": no doomed building in 220 s"); yield break; }
                    // keep it in view (its flames only form near the view) until 5 s from the fall (1.2 % a second)
                    while (Standing(dId) && Time.realtimeSinceStartup - w0 < 300f && session.Structures.Buildings.TryGetValue(dId, out var db) && db.Hp > 6)
                    { if (db.HasPosition) dp = new Vector3(db.X, 0, db.Z); Cam(dp, 2.5f, 200f, 30f); yield return null; }
                    Time.captureFramerate = 60;
                    int f = 0, fell = -1; float fellT = -1f;
                    while (f < 600 && (fell < 0 || f - fell < 300))
                    {
                        if (fell < 0 && !Standing(dId)) { fell = f; fellT = Time.time; }
                        // (rework9: the lot showed a flat-black building half the time) what stands there and its burn record
                        if (f % 30 == 0)
                            foreach (var pkv in session.Structures.Buildings)
                            {
                                var pb = pkv.Value;
                                if (!pb.HasPosition || (pb.X - dp.x) * (pb.X - dp.x) + (pb.Z - dp.z) * (pb.Z - dp.z) > 1f) continue;
                                Debug.Log("FB-SHOTS collapse probe " + tod + " f" + f + " #" + pkv.Key + " " + pb.Type + " hp " + pb.Hp + " " + pb.State + " fire " + pb.Fire + " done " + pb.Done
                                    + " yaw " + (pb.HasYaw ? pb.Yaw.ToString("0.00") : "-") + " mem " + pb.Memory + " t " + time.ToString("0.0") + ": " + fx.BurnDebug(pkv.Key));
                            }
                        Cam(dp, 2.5f, 200f, 30f); yield return Shot("bf_collapse_" + tod + "_" + (f++).ToString("000"));
                    }
                    Time.captureFramerate = 0;
                    Debug.Log("FB-SHOTS bldfire collapse " + tod + " " + f + " frames, fell at " + fell + " (" + (Time.realtimeSinceStartup - w0).ToString("0") + " s)");
                    yield return Clip("bf_orbit_collapse_" + tod + "_", dp, 2.5f, 200f, 30f, 120, 30, -.75f);   // (away from the cycling building's column, which hid half the orbit)
                    if (fellT < 0f) yield break;
                    foreach (int age in new[] { 30, 70, 120 })
                    {
                        Time.captureFramerate = 10;
                        while (Time.time - fellT < age) { Cam(dp, 2.5f, 200f, 30f); yield return null; }
                        Time.captureFramerate = 0;
                        Cam(dp, 2.5f, 200f, 30f); yield return Shot("bf_rubble_" + tod + "_" + age.ToString("000"));
                    }
                }
                // fb/buildingfire anti-flash proof (the user saw flames flash, jump and clip live): once the match has run over ten
                // minutes, a burning building and then a burning tank at combat zoom, 300 shots each at 30 a second of game time (every
                // frame of a 30 fps clip: a shot takes two frames at 60), to be compared frame to frame
                IEnumerator Proof(string tod)
                {
                    float w0 = Time.realtimeSinceStartup;
                    while (session.ServerTime < 610f && Time.realtimeSinceStartup - w0 < 900f) { Cam(At("band3"), 3.5f, 200f, -1f); yield return null; }
                    Debug.Log("FB-SHOTS bldfire proof " + tod + " at match time " + session.ServerTime.ToString("0") + " s");
                    foreach (var (ptag, pat, pyaw) in new[] { ("bld", At("band3"), 200f), ("veh", VehAt("burning"), 140f) })
                    {
                        Cam(pat, 3.5f, pyaw, -1f); yield return Settle(2f);
                        Time.captureFramerate = 60;
                        for (int f = 0; f < 300; f++) { Cam(pat, 3.5f, pyaw, -1f); yield return Shot("bf_proof_" + ptag + "_" + tod + "_" + f.ToString("000")); }
                        Time.captureFramerate = 0;
                    }
                }
                IEnumerator Lapse(string tag, Vector3 at, float dist, float yaw, float pitch)
                {
                    int id = Id("cycle"); float t0 = Time.realtimeSinceStartup;
                    // from the start of a cycle (band 0 again after band 3) to its end
                    while (BandOf(id) != 0 && Time.realtimeSinceStartup - t0 < 110f) { Cam(at, dist, yaw, pitch); yield return null; }
                    bool hot = false; int f = 0; t0 = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - t0 < 100f)
                    {
                        int band = BandOf(id);
                        if (band == 3) hot = true; else if (hot && band == 0) break;
                        Cam(at, dist, yaw, pitch); yield return Shot(tag + (f++).ToString("000"));
                    }
                    Debug.Log("FB-SHOTS bldfire lapse " + tag + " " + f + " frames over " + (Time.realtimeSinceStartup - t0).ToString("0") + " s");
                }
                IEnumerator Stills(string tod)
                {
                    foreach (var role in new[] { "band1", "band2", "band3" })
                    {
                        if (!Standing(Id(role))) continue;
                        var bp = At(role);
                        Cam(bp, 2.2f, 200f, 30f); yield return Settle(1.5f); Cam(bp, 2.2f, 200f, 30f); yield return Shot("bf_" + role + "_close_" + tod);
                        Cam(bp, 3.5f, 200f, -1f); yield return Settle(1f); yield return Shot("bf_" + role + "_combat_" + tod);   // (the combat zoom)
                        Cam(bp, 5.5f, 200f, -1f); yield return Settle(1f); yield return Shot("bf_" + role + "_mid_" + tod);
                    }
                    var b3 = At("band3");
                    Cam(b3, 14f, 200f, -1f); yield return Settle(1.5f); yield return Shot("bf_far_" + tod);
                    Cam(b3, 30f, 200f, -1f); yield return Settle(1.5f); yield return Shot("bf_strategic_" + tod);
                    foreach (var key in new[] { "smoulder", "burning", "car" })
                    { var vp = VehAt(key); Cam(vp, 1.3f, 140f, 32f); yield return Settle(1.2f); Cam(vp, 1.3f, 140f, 32f); yield return Shot("bf_veh_" + key + "_" + tod); }
                    var wp = P(veh?["wreck"]);
                    Cam(wp, 1.3f, 140f, 32f); yield return Settle(1f); yield return Shot("bf_veh_wreck_" + tod);
                    Cam(P(veh?["field"]), 4f, 140f, -1f); yield return Settle(1f); yield return Shot("bf_veh_mid_" + tod);
                    var tq = TargetAt();
                    Cam(tq, 1.8f, 200f, 32f); yield return Settle(1f); yield return Shot("bf_napalm_" + tod);
                }
                // perf: the burning base at the three zooms
                var home = P(fbStage?["home"]);
                foreach (var (zd, zn) in new[] { (2.6f, "close"), (9f, "mid"), (40f, "far") })
                {
                    Cam(home, zd, 30f, -1f); yield return Settle(2f); yield return Wait(3f);
                    Debug.Log("FB-SHOTS perf bldfire " + zn + " " + waitFps.ToString("0.0") + " fps, fx " + fx.Live);
                }
                float r0 = Time.realtimeSinceStartup;
                if (BfTod("day"))
                {
                    if (BfPart("stills") || BfHas("daystills")) yield return Stills("day");
                    yield return Subjects("day");
                    Debug.Log("FB-SHOTS bldfire day subjects done at " + (Time.realtimeSinceStartup - r0).ToString("0") + " s");
                    if (BfPart("collapse")) yield return Collapse("day");
                    if (BfPart("lapse")) yield return Lapse("bf_lapse_day_", At("cycle"), 2.4f, 200f, 28f);
                }
                int keepTod = atmosphere.TimeOfDay;
                if (BfTod("night"))
                {
                    atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                    yield return Settle(2f);
                    if (BfPart("stills")) yield return Stills("night");
                    yield return Subjects("night");
                    if (BfPart("collapse")) yield return Collapse("night");
                }
                if (BfHas("proof")) { atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood(); yield return Settle(8f); yield return Proof("day"); }   // (rework17: the grade still stepped 3 s after night -> day)
                Debug.Log("FB-SHOTS bldfire done at " + (Time.realtimeSinceStartup - r0).ToString("0") + " s");
                atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                rts.PitchOverride = -1f;
            }
            if (Want("basewide"))
            {
                var home = P(fbStage?["home"]);
                Cam(home, 6.5f, 35f, 38f); yield return Settle(3f); Cam(home, 6.5f, 35f, 38f); yield return Shot("base_close");
                Cam(home, 12f, 35f); yield return Settle(1.5f); yield return Shot("base_wide");
                rts.PitchOverride = -1f;
            }
            if (Want("ridge"))
            {
                var ridge = P(fbStage?["ridge"]);
                var rdir = fbStage?["dir"] is JObject rd ? new Vector2((float)rd["x"], (float)rd["z"]) : new Vector2(1f, 0f);
                int[] flyers = Ids("ridgeAir");
                // side-on: the view looks across the flight line (square to it), from low
                float side = YawAlong(-rdir.y, rdir.x);
                int k = 0;
                float giveUp = Time.realtimeSinceStartup + 90f;
                while (k < 18 && Time.realtimeSinceStartup < giveUp)
                {
                    bool close = false;
                    var sb = new System.Text.StringBuilder("FB-ALT ridge_" + k.ToString("00"));
                    foreach (var id in flyers)
                        if (units.TryGetDrawnPoint(session.Units, id, out var xz, out float a))
                        {
                            float dx = g.DxWrap(ridge.x, xz.x), dz = xz.y - ridge.z;
                            if (dx * dx + dz * dz < 25f && a > .3f) close = true;
                            sb.Append($" {units.KindName(session.Units, id)}@{dx:0.0},{dz:0.0} drawn {a:0.00} server {(session.Units.TryGet(id, out var su) ? su.Motion.Altitude : 0f):0.00} ground {session.World.GroundHeight(xz.x, xz.y):0.00}");
                        }
                    if (!close) { yield return Wait(.4f); continue; }
                    Cam(ridge, 11f, side, 14f);
                    yield return Wait(.6f);
                    Cam(ridge, 11f, side, 14f);
                    Debug.Log(sb.ToString());
                    yield return Shot("ridge_" + (k++).ToString("00"));
                }
                if (k == 0) Debug.Log("FB-SHOTS ridge: no aircraft came near the ridge");
                rts.PitchOverride = -1f;
            }
            // fb/matchreport (2026-12-22): the 'fbreport' staging (server devReportScenario.js; tools/fb-shots.mjs --scenario=report,
            // or reportblight for the Blight report). 'counters': the staged counter battle side-on while the EFFECTIVE / RESISTED
            // markers come up (counters_NN; window shots, the markers are interface), then the adaptation notice (adapt_notice).
            // 'report': the staging ends the match at its endAt; the post-match card with the report (report, report_scrolled).
            // With -perf-off counters,matchreport: no markers, no notice and the old army-only chart (the before shots).
            if (Want("counters"))
            {
                var cf = P(fbStage?["field"]);
                var cd = fbStage?["dir"] is JObject cdo ? new Vector2((float)cdo["x"], (float)cdo["z"]) : new Vector2(1f, 0f);
                float side = YawAlong(-cd.y, cd.x);
                // the frame follows the fight: the middle of the staged units still standing (the field point if none are)
                var staged = new System.Collections.Generic.List<int>();
                foreach (var key in new[] { "mine", "theirs" }) if (fbStage?[key] is JArray ids) foreach (var id in ids) staged.Add((int)id);
                Vector3 Fight()
                {
                    Vector3 sum = Vector3.zero; int n = 0;
                    foreach (int id in staged) { var p = UnitAt(id); if (p.HasValue) { sum += p.Value; n++; } }
                    if (n > 0) Debug.Log("FB-SHOTS counters: " + n + " staged units around " + (sum / n) + ", field " + cf);
                    return n > 0 ? sum / n : cf;
                }
                cf = Fight();
                Cam(cf, 6.5f, side, 40f);
                yield return Settle(2.5f);
                for (int k = 0; k < 8; k++)
                {
                    Cam(Fight(), k % 2 == 0 ? 6.5f : 4.8f, side + (k % 3 - 1) * 14f, 40f);
                    yield return Wait(.9f);
                    yield return WindowShot("counters_" + k.ToString("00"));
                }
                yield return WindowShot("adapt_notice");
                rts.PitchOverride = -1f;
            }
            if (Want("report"))
            {
                float until = Time.realtimeSinceStartup + 150f;
                while (!session.MatchOver && Time.realtimeSinceStartup < until) yield return Wait(.5f);
                Debug.Log("FB-SHOTS report: match over " + session.MatchOver);
                yield return Wait(5.5f);   // the card opens 3.5 s after the game-over message, then fades in
                yield return WindowShot("report");
                if (hud != null && hud.DevScrollPostMatch()) { yield return Wait(.6f); yield return WindowShot("report_scrolled"); }
            }
            // fb/readable (2026-12-23): the 'fbreadable' staging (server devReadableScenario.js; tools/fb-shots.mjs --scenario=readable).
            // A big mixed fight (three sides) at every zoom, window shots (the icon counts are interface): readable_tactical, _mid,
            // _operational, _operational_far, _strategic, _strategic_far, _low; then the frame cost per zoom (FB-SHOTS perf
            // readable lines) and the counter tags over the fight's smoke (readable_tags_NN). With -perf-off readable: the same
            // frames with the old strategic badges, enemy glyphs and bare counter words (the before shots).
            // daynight follow-up (2026-12-23): units at night ('fbreadable' staging, opt-in: --scenario=readable
            // --only=daynightfight). The big fight with six of your tanks selected at noon, dusk and night (HUD on: the
            // time-of-day dial by the match clock; and the clean frame), the firefight close up at night, then the Settings
            // switch flipped live (off: a fixed day, the dial hidden; on: the night again) and the Settings page itself.
            if (RunOf("daynightfight") == battleKey && only.Contains(",daynightfight,"))
            {
                UnitRenderer.CaptureHideRings = false;
                var dnField = P(fbStage?["field"]);
                var dnDir = fbStage?["dir"] is JObject dnDo ? new Vector2((float)dnDo["x"], (float)dnDo["z"]) : new Vector2(1f, 0f);
                float dnAcross = YawAlong(-dnDir.y, dnDir.x);
                var dnStaged = new System.Collections.Generic.List<int>();
                foreach (var key in new[] { "mine", "theirs", "others" }) if (fbStage?[key] is JArray ids) foreach (var id in ids) dnStaged.Add((int)id);
                Vector3 DnMid()
                {
                    Vector3 sum = Vector3.zero; int n = 0;
                    foreach (int id in dnStaged) { var p = UnitAt(id); if (p.HasValue) { sum += p.Value; n++; } }
                    return n > 0 ? sum / n : dnField;
                }
                var dnMine = Ids("mine");
                for (int k = 0; k < Mathf.Min(6, dnMine.Length); k++) units.Selected.Add(dnMine[k]);
                bool keepCycle = GameSettings.DayNightCycle;
                GameSettings.DayNightCycle = true;
                Cam(DnMid(), 6f, dnAcross); yield return Settle(3f);
                foreach (var (pn, ps) in new[] { ("noon", 480f), ("dusk", 955f), ("night", 1080f) })
                {
                    fbDayTime = ps;
                    Cam(DnMid(), 6f, dnAcross); yield return Wait(1.5f);
                    Cam(DnMid(), 6f, dnAcross); yield return WindowShot("dnf_" + pn + "_selected");
                    yield return Shot("dnf_" + pn + "_selected_clean");
                }
                units.Selected.Clear();
                // the rifle squads (staged after 24 tanks and 8 exo infantry), half of them selected
                Vector3 inf = Vector3.zero; int infN = 0;
                for (int k = 32; k < Mathf.Min(42, dnMine.Length); k++) { var p = UnitAt(dnMine[k]); if (p.HasValue) { inf += p.Value; infN++; if (k < 37) units.Selected.Add(dnMine[k]); } }
                if (infN > 0)
                {
                    inf /= infN;
                    foreach (var (pn, ps) in new[] { ("noon", 480f), ("dusk", 955f), ("night", 1080f) })
                    {
                        fbDayTime = ps;
                        Cam(inf, 4.5f, dnAcross); yield return Wait(1.2f);
                        yield return WindowShot("dnf_" + pn + "_infantry");
                    }
                }
                units.Selected.Clear();
                fbDayTime = 1080f;
                for (int k = 0; k < 4; k++)
                {
                    Cam(DnMid(), k % 2 == 0 ? 5f : 4f, dnAcross + (k - 1.5f) * 12f, 40f);
                    yield return Wait(.7f);
                    yield return WindowShot("dnf_night_fight_" + k);
                }
                rts.PitchOverride = -1f;
                Cam(DnMid(), 7f, dnAcross);
                GameSettings.DayNightCycle = false; yield return Wait(1.2f);
                Debug.Log($"FB-SHOTS daynight switch off: cycle time {atmosphere.CycleTime:0}, dial shown {hud != null && hud.DevDayDialShown}");
                yield return WindowShot("dnf_switch_off");
                GameSettings.DayNightCycle = true; yield return Wait(1.2f);
                Debug.Log($"FB-SHOTS daynight switch on: cycle time {atmosphere.CycleTime:0}, dial shown {hud != null && hud.DevDayDialShown}");
                yield return WindowShot("dnf_switch_on");
                hud?.DevSettingsPage(true); yield return Wait(1f);
                yield return WindowShot("dnf_settings");
                hud?.DevSettingsPage(false); yield return Wait(.5f);
                GameSettings.DayNightCycle = keepCycle;
                fbDayTime = -1f;
            }

            // worldart (2026-12-23): the bridges ('fbbridges' staging, --scenario=bridges): every intact crossing close, low along
            // the deck and at tactical zoom, by day, then the first two close at night. Names bridge_<n>_<timber|paved>_<view>.
            if (Want("bridges") && fbStage?["bridges"] is JArray brs)
            {
                for (int k = 0; k < brs.Count; k++)
                {
                    var bp = P(brs[k]);
                    string bn = "bridge_" + k + "_" + ((int)brs[k]["type"] == 1 ? "timber" : "paved");
                    float by = 35f + k * 23f;
                    Cam(bp, 2.4f, by, 30f); yield return Settle(k == 0 ? 3f : 1.5f); Cam(bp, 2.4f, by, 30f); yield return Shot(bn + "_close");
                    Cam(bp, 1.7f, by + 95f, 12f); yield return Wait(.8f); yield return Shot(bn + "_low");
                    Cam(bp, 6f, by); yield return Wait(.8f); yield return Shot(bn + "_tactical");
                }
                rts.PitchOverride = -1f;
                fbDayTime = 1080f;
                for (int k = 0; k < Mathf.Min(2, brs.Count); k++)
                {
                    var bp = P(brs[k]);
                    Cam(bp, 2.4f, 35f + k * 23f, 30f); yield return Wait(1.2f);
                    yield return Shot("bridge_" + k + "_" + ((int)brs[k]["type"] == 1 ? "timber" : "paved") + "_night");
                }
                fbDayTime = -1f;
                rts.PitchOverride = -1f;
            }

            // fb/infra (2026-12-28): the 'fbinfra' staging (--scenario=infra; group 'infra'): the relief around your base low and at
            // operational zoom, a deep river and a ford close and at tactical zoom, each bridge type and road quality, then the
            // Infrastructure wheel and the tool's road and bridge previews (interface included). Names infra_*.
            if (Want("infra"))
            {
                var ih = P(fbStage?["home"]);
                // the relief on open ground past the levelled base apron (the same hex with the relief off)
                var ir = fbStage?["relief"] is JObject iro ? P(iro) : ih;
                Cam(ir, 9f, 30f, 14f); yield return Settle(4f); Cam(ir, 9f, 30f, 14f); yield return Shot("infra_relief_low_a");
                Cam(ir, 14f, 210f, 18f); yield return Settle(2f); yield return Shot("infra_relief_low_b");
                Cam(ir, 30f, 120f); yield return Settle(2f); yield return Shot("infra_relief_operational");
                rts.PitchOverride = -1f;
                foreach (var cls in new[] { "deep", "ford" })
                {
                    if (!(fbStage?[cls] is JObject rp)) { Debug.Log("FB-SHOTS no " + cls + " river"); continue; }
                    var rv = P(rp);
                    Cam(rv, 2.6f, 30f, 32f); yield return Settle(2f); Cam(rv, 2.6f, 30f, 32f); yield return Shot("infra_river_" + cls + "_close");
                    Cam(rv, 7f, 30f); yield return Wait(1f); yield return Shot("infra_river_" + cls + "_tactical");
                }
                rts.PitchOverride = -1f;
                if (fbStage?["bridges"] is JArray ibr)
                    for (int k = 0; k < ibr.Count; k++)
                    {
                        var bp = P(ibr[k]);
                        string bn = "infra_bridge_" + (string)ibr[k]["kind"] + (ibr[k]["main"] != null ? "_main" : "");
                        float by = 35f + k * 23f;
                        Cam(bp, 2.4f, by, 30f); yield return Settle(1.5f); Cam(bp, 2.4f, by, 30f); yield return Shot(bn + "_close");
                        Cam(bp, 1.7f, by + 95f, 12f); yield return Wait(.8f); yield return Shot(bn + "_low");
                        Cam(bp, 6f, by); yield return Wait(.8f); yield return Shot(bn + "_tactical");
                    }
                rts.PitchOverride = -1f;
                if (fbStage?["roads"] is JArray irs)
                    foreach (var rq in irs) { var rp2 = P(rq); Cam(rp2, 2.2f, 40f, 34f); yield return Settle(1.2f); Cam(rp2, 2.2f, 40f, 34f); yield return Shot("infra_road_" + (string)rq["q"]); }
                rts.PitchOverride = -1f;
                if (commander != null && hud != null)
                {
                    UnitRenderer.CaptureHideRings = false;
                    Cam(ih, 10f, 30f); yield return Settle(1f);
                    hud.OpenTerrainWheel(); yield return Wait(.6f);
                    hud.FbHover("infra:bridge:trestle"); yield return Wait(.8f); yield return WindowShot("infra_ui_wheel");
                    hud.FbClose(); yield return Wait(.3f);
                    IEnumerator Drive(float s) { for (float until = Time.realtimeSinceStartup + s; Time.realtimeSinceStartup < until;) { commander.Update(Time.unscaledTime, false); yield return null; } }
                    if (fbStage?["preview"] is JObject pv)
                    {
                        var pa = P(pv["from"]); var pb = P(pv["to"]);
                        foreach (var q in new[] { "gravel", "dirt", "paved" })
                        {
                            Cam((pa + pb) * .5f, Mathf.Max(9f, (pa - pb).magnitude * 1.25f), 30f, 52f); yield return Settle(1f);
                            commander.BeginInfrastructure("road:" + q); commander.FbInfraAnchor(pa);
                            var sp = rts.ToScreen(new Vector3(pb.x, session.World.GroundHeight(pb.x, pb.z), pb.z));
                            global::SE.Runtime.Input.InputFacade.FbMouse = new Vector2(sp.x, sp.y);
                            yield return Drive(2.5f);
                            yield return WindowShot("infra_ui_road_" + q);
                            commander.Cancel(); global::SE.Runtime.Input.InputFacade.FbMouse = null; yield return Wait(.3f);
                        }
                    }
                    if (fbStage?["deep"] is JObject dp)
                    {
                        var dv = P(dp);
                        foreach (var kind in new[] { "trestle", "foot", "girder" })
                        {
                            Cam(dv, 5f, 30f, 50f); yield return Settle(1f);
                            commander.BeginInfrastructure("bridge:" + kind);
                            var sp = rts.ToScreen(new Vector3(dv.x, session.World.GroundHeight(dv.x, dv.z), dv.z));
                            global::SE.Runtime.Input.InputFacade.FbMouse = new Vector2(sp.x, sp.y);
                            yield return Drive(2.5f);
                            yield return WindowShot("infra_ui_bridge_" + kind);
                            commander.Cancel(); global::SE.Runtime.Input.InputFacade.FbMouse = null; yield return Wait(.3f);
                        }
                    }
                    rts.PitchOverride = -1f;
                    UnitRenderer.CaptureHideRings = true;
                }
            }

            if (Want("readable"))
            {
                UnitRenderer.CaptureHideRings = false;   // the team rings are part of what is judged here
                var rf = P(fbStage?["field"]);
                var rd = fbStage?["dir"] is JObject rdo ? new Vector2((float)rdo["x"], (float)rdo["z"]) : new Vector2(1f, 0f);
                float across = YawAlong(-rd.y, rd.x);   // looking along the side axis: both lines in the frame
                var staged = new System.Collections.Generic.List<int>();
                foreach (var key in new[] { "mine", "theirs", "others" }) if (fbStage?[key] is JArray ids) foreach (var id in ids) staged.Add((int)id);
                Vector3 Mid()
                {
                    Vector3 sum = Vector3.zero; int n = 0;
                    foreach (int id in staged) { var p = UnitAt(id); if (p.HasValue) { sum += p.Value; n++; } }
                    return n > 0 ? sum / n : rf;
                }
                // a few of your tanks selected: the selection must stay readable on the icons
                var mineIds = Ids("mine");
                for (int k = 0; k < Mathf.Min(6, mineIds.Length); k++) units.Selected.Add(mineIds[k]);
                Cam(Mid(), 7f, across); yield return Settle(3f);
                foreach (var (name, d, pitch) in new[] { ("tactical", 6f, -1f), ("mid", 12f, -1f), ("operational", 22f, -1f), ("operational_far", 38f, -1f), ("strategic", 70f, -1f), ("strategic_far", 140f, -1f), ("low", 16f, 24f) })
                {
                    Cam(Mid(), d, across, pitch); yield return Wait(1.2f);
                    Cam(Mid(), d, across, pitch); yield return WindowShot("readable_" + name);
                }
                rts.PitchOverride = -1f;
                // the frame cost per zoom: frame rate and the unit renderer's build time (pass 2, icons included) over 3 s
                foreach (float d in new[] { 6f, 22f, 38f, 70f, 140f })
                {
                    Cam(Mid(), d, across); yield return Wait(1f);
                    float t0 = Time.realtimeSinceStartup; int frames = 0; double build = 0;
                    while (Time.realtimeSinceStartup - t0 < 3f) { build += units.BuildMs; frames++; yield return null; }
                    Debug.Log($"FB-SHOTS perf readable zoom {d:0}: fps {frames / Mathf.Max(1e-3f, Time.realtimeSinceStartup - t0):0.0}, unit build {build / Mathf.Max(1, frames):0.000} ms, drawn {units.Drawn}, instances {units.Instances}, off {SE.Runtime.PerfFlags.DescribeOff()}");
                }
                // the counter tags over smoke and fire: close on the lines while they trade fire
                units.Selected.Clear();
                for (int k = 0; k < 8; k++)
                {
                    Cam(Mid(), k % 2 == 0 ? 6.5f : 5f, across + (k % 3 - 1) * 15f, 40f);
                    yield return Wait(.8f);
                    yield return WindowShot("readable_tags_" + k.ToString("00"));
                }
                rts.PitchOverride = -1f;
                // the facility level badges (UnitRenderer.RankBadges.cs): each staged facility close up from two sides (the
                // badge faces the screen whichever way the camera turns), then the base at two zooms (the fade-out)
                if (fbStage?["facilities"] is JArray facilities && facilities.Count > 0)
                {
                    Vector3 sum = Vector3.zero;
                    foreach (var f in facilities) sum += P(f);
                    var baseMid = sum / facilities.Count;
                    foreach (var f in facilities)
                    {
                        string name = (string)f["type"] + "_lv" + (int)f["level"];
                        Cam(P(f), 4.5f, across); yield return Settle(1.5f); yield return WindowShot("readable_badge_" + name);
                        Cam(P(f), 4.5f, across + 120f); yield return Wait(1f); yield return WindowShot("readable_badge_" + name + "_turned");
                    }
                    foreach (var (name, d) in new[] { ("base_close", 9f), ("base_fade", 17f), ("base_far", 24f) })
                    {
                        Cam(baseMid, d, across + 30f); yield return Wait(1.2f); yield return WindowShot("readable_badge_" + name);
                    }
                }
                UnitRenderer.CaptureHideRings = true;
            }

            // fb/icons (2026-12-23; the user: "The icons in game are glitchy, smooth them out so they don't jolt, and increase the
            // level where they appear"). The 'fbreadable' fight (tools/fb-shots.mjs --scenario=icons; before: --perf-off=iconsmooth):
            // icons_zoom_<d> at several zooms; then frame sequences with the camera still, so a jolt shows as a jump between
            // frames: icons_move_NN (your army driving across), icons_split_NN (half of it peeling off), icons_merge_NN (it
            // rejoins), icons_zoomout_NN (a slow zoom out across the icons' fade). Each sequence logs FB-SHOTS icons <name>:
            // the frame-to-frame changes in the icon count (flicker: every merge or split that flips back and forth counts).
            if (Want("icons"))
            {
                UnitRenderer.CaptureHideRings = false;
                var rf = P(fbStage?["field"]);
                var rd = fbStage?["dir"] is JObject rdo ? new Vector2((float)rdo["x"], (float)rdo["z"]) : new Vector2(1f, 0f);
                float across = YawAlong(-rd.y, rd.x);
                var mine = Ids("mine");
                Vector3 MineMid()
                {
                    Vector3 sum = Vector3.zero; int n = 0;
                    foreach (int id in mine) { var p = UnitAt(id); if (p.HasValue) { sum += p.Value; n++; } }
                    return n > 0 ? sum / n : rf;
                }
                void Move(int[] ids, Vector3 to)
                {
                    var arr = new JArray(); foreach (int id in ids) arr.Add(id);
                    net?.Command(new JObject { ["c"] = "move", ["units"] = arr, ["point"] = new JObject { ["x"] = session.World.Grid.BaseX(to.x), ["z"] = to.z } }, r => { });
                }
                IEnumerator Sequence(string name, int frames, float every, System.Action<int> step = null)
                {
                    int flips = 0, last = units.IconCount, maxN = 0, minN = int.MaxValue;
                    for (int k = 0; k < frames; k++)
                    {
                        step?.Invoke(k);
                        float until = Time.realtimeSinceStartup + every;
                        while (Time.realtimeSinceStartup < until)
                        {
                            yield return null;
                            int n = units.IconCount; if (n != last) flips++; last = n; maxN = Mathf.Max(maxN, n); minN = Mathf.Min(minN, n);
                        }
                        yield return WindowShot("icons_" + name + "_" + k.ToString("00"));
                    }
                    Debug.Log($"FB-SHOTS icons {name}: icon count changes {flips} over {frames * every:0.0} s (icons {minN}..{maxN}), off {SE.Runtime.PerfFlags.DescribeOff()}");
                }
                var start = MineMid();
                Cam(start, 40f, across); yield return Settle(3f);
                foreach (float d in new[] { 14f, 22f, 30f, 38f, 46f, 60f, 100f })
                {
                    Cam(start, d, across); yield return Wait(1.2f);
                    Cam(start, d, across); yield return WindowShot("icons_zoom_" + d.ToString("0"));
                }
                // your army drives off across the field (the camera holds still over the start and the goal)
                var side = new Vector3(-rd.y, 0, rd.x);
                var goal = start - new Vector3(rd.x, 0, rd.y) * 6f + side * 3f;
                Cam(Vector3.Lerp(start, goal, .5f), 56f, across);
                Move(mine, goal);
                yield return Sequence("move", 16, .25f);
                yield return Wait(4f);
                // half of it peels off sideways (a split), then rejoins (a merge)
                var half = new int[mine.Length / 2]; System.Array.Copy(mine, half, half.Length);
                var aside = goal + side * 7f;
                Cam(Vector3.Lerp(goal, aside, .5f), 56f, across);
                Move(half, aside);
                yield return Sequence("split", 16, .25f);
                yield return Wait(3f);
                Move(half, goal);
                yield return Sequence("merge", 16, .25f);
                // a slow zoom out across the fade (24 to 60 over 8 s, the camera still otherwise)
                var held = MineMid();
                yield return Sequence("zoomout", 16, .5f, k => Cam(held, Mathf.Lerp(24f, 60f, k / 15f), across));
                // the cost: the unit renderer's build time (icons included) per zoom
                foreach (float d in new[] { 22f, 38f, 46f, 70f, 140f })
                {
                    Cam(held, d, across); yield return Wait(1f);
                    float t0 = Time.realtimeSinceStartup; int frames = 0; double build = 0;
                    while (Time.realtimeSinceStartup - t0 < 3f) { build += units.BuildMs; frames++; yield return null; }
                    Debug.Log($"FB-SHOTS perf icons zoom {d:0}: fps {frames / Mathf.Max(1e-3f, Time.realtimeSinceStartup - t0):0.0}, unit build {build / Mathf.Max(1, frames):0.000} ms, icons {units.IconCount}, drawn {units.Drawn}, off {SE.Runtime.PerfFlags.DescribeOff()}");
                }
                rts.PitchOverride = -1f;
                UnitRenderer.CaptureHideRings = true;
            }

            // 0. the Mire and the Worm (mirevol lane, 2026-12-20): the HordeBench heap and worm scenes (a synthetic field at
            // the densities a real wave reaches, a Worm cycling its phases) on open land near the staged field, at three
            // zooms, a short series for the motion, the thin fringe, and the bench measurements (logged as FB-SHOTS perf)
            // fb/tidemass (2026-12-29; the user: "it should hit 30FPS with 60,000 creatures"): the crowd (GPU, or the Burst one
            // with -perf-off tidegpu) at 7,800, 30,000 and 60,000 creatures in the flow and the pile scenes, each at close,
            // tactical and far zoom: "FB-SHOTS tideperf <n> <scene> <zoom>: <HordeBench result>" (frame, GPU, main and render
            // thread ms), with a still of each
            if (Want("tidebench"))
            {
                var c = MireSpot(field);
                IEnumerator Perf(string name, float s)
                {
                    HordeBenchMeasure(s);
                    while (hordeBench != null && (hordeBench.MeasureUntil >= 0f || hordeBench.Last == "measuring")) yield return null;
                    Debug.Log("FB-SHOTS tideperf " + name + ": " + HordeBenchResult() + "; crowd " + (mireBodies?.Crowd?.Count ?? -1) + " agents, visible " + (mireBodies?.Crowd?.Visible ?? -1) + " (" + (mireBodies?.Crowd?.GetType().Name ?? "none") + ")");
                }
                foreach (int nB in new[] { 7800, 30000, 60000 })
                    foreach (string scene in new[] { "flow", "pile" })
                    {
                        Cam(c, 6.5f, 20f); yield return Settle(.5f);
                        Debug.Log("FB-SHOTS " + HordeBenchStart(nB, 0f, "mire-" + scene));
                        yield return Wait(6f);
                        foreach (var (zoom, dist, pitch) in new[] { ("close", 2.2f, 26f), ("tactical", 6.5f, -1f), ("far", 17f, -1f), ("wide", 30f, -1f) })
                        {
                            // framed on the mass: its densest hex close up, its centre further out
                            var mf = hordeState.Mire; Vector3 at = c; float best = 0f, sx = 0f, sz = 0f, sm = 0f;
                            for (int ai = 0; ai < mf.ActiveCount; ai++)
                            {
                                int t = mf.Active[ai]; float m = mf.CreaturesOf(mf.Q[t]);
                                float hx = SE.Core.World.HexMath.CenterX(t, mf.W), hz = SE.Core.World.HexMath.CenterZ(t, mf.W);
                                sx += hx * m; sz += hz * m; sm += m;
                                if (m > best) { best = m; if (zoom == "close") at = new Vector3(hx, 0, hz); }
                            }
                            if (zoom != "close" && sm > 0f) at = new Vector3(sx / sm, 0, sz / sm);
                            Cam(at, dist, 20f, pitch); yield return Settle(1.5f);
                            yield return Perf($"{nB} {scene} {zoom}", 4f);
                            yield return Shot($"tideperf_{nB}_{scene}_{zoom}");
                        }
                    }
                HordeBenchStop();
            }
            if (Want("benchmire"))
            {
                var c = MireSpot(field);
                IEnumerator Until(float t) { while (hordeBench != null && time - hordeBench.StartedAt < t) yield return null; }
                IEnumerator Perf(string name, float s)
                {
                    HordeBenchMeasure(s);
                    while (hordeBench != null && (hordeBench.MeasureUntil >= 0f || hordeBench.Last == "measuring")) yield return null;
                    Debug.Log("FB-SHOTS perf " + name + ": " + HordeBenchResult());
                }
                Cam(c, 6f, 20f); yield return Settle(1f);
                Debug.Log("FB-SHOTS " + HordeBenchStart(20000, 0f, "mire-heap"));
                yield return Wait(4f);
                Cam(c, 14f, 20f); yield return Settle(1.5f); yield return Shot("mire_heap_op");
                Cam(c, 6f, 20f); yield return Settle(1f); yield return Shot("mire_heap_battle");
                Cam(c, 6f, 200f, 26f); yield return Settle(1f); yield return Shot("mire_heap_battle_low");
                Cam(c + new Vector3(.4f, 0, 0), 2.4f, 30f, 30f); yield return Settle(1f);
                for (int k = 0; k < 4; k++) { yield return Shot("mire_heap_close_" + k); yield return Wait(.12f); }
                Cam(c + new Vector3(.4f, 0, 0), 2.6f, 120f, 14f); yield return Settle(1f); yield return Shot("mire_heap_side");
                // the thin fringe: the disc's southern rim (the radius BenchHeap gives 20,000 creatures)
                float rim = Mathf.Sqrt(20000f / 260f * 2.598f / Mathf.PI) + 1.2f;
                Cam(c + new Vector3(0, 0, -rim * .95f), 2.4f, 0f, 32f); yield return Settle(1f); yield return Shot("mire_thin_close");
                Cam(c, 6f, 20f); yield return Settle(.5f);
                yield return Perf("heap 20k battle zoom", 6f);
                Cam(c, 14f, 20f); yield return Settle(.5f);
                yield return Perf("heap 20k operational zoom", 6f);
                Debug.Log("FB-SHOTS " + HordeBenchStart(100000, 0f, "mire-flow"));
                yield return Wait(3f);
                yield return Perf("flow 100k operational zoom", 6f);
                Cam(c, 6f, 20f); yield return Settle(.5f);
                yield return Perf("flow 100k battle zoom", 6f);
                // the Worm: gather 0-7 s at (cx - 2.2, cz + .3), arc 7-11 s east, under 11-14.5 s, arc back 14.5-18.5 s
                Cam(c, 6f, 20f); yield return Settle(.5f);
                Debug.Log("FB-SHOTS " + HordeBenchStart(20000, 0f, "mire-worm"));
                var wc = c + new Vector3(1f, 0, .3f);
                Cam(wc, 8f, 10f, 34f);
                yield return Until(5f); yield return Shot("worm_gather");
                yield return Until(8.6f); yield return Shot("worm_arc");
                yield return Until(10.7f); yield return Shot("worm_impact");
                yield return Until(12.6f); yield return Shot("worm_under");
                yield return Until(15.2f); yield return Shot("worm_erupt");
                yield return Until(16.5f); yield return Shot("worm_arc_back");
                // the second cycle, close
                Cam(c + new Vector3(-2.2f, 0, .3f), 3.2f, 30f, 22f);
                yield return Until(18.5f + 5.5f); yield return Shot("worm_gather_close");
                Cam(c + new Vector3(.2f, 0, .6f), 4.6f, 100f, 16f);
                yield return Until(18.5f + 8.4f);
                for (int k = 0; k < 3; k++) { yield return Shot("worm_arc_close_" + k); yield return Wait(.12f); }
                Cam(c + new Vector3(3.4f, 0, .1f), 3.2f, 60f, 26f);
                yield return Until(18.5f + 12.6f); yield return Shot("worm_under_close");
                yield return Until(18.5f + 15f); yield return Shot("worm_erupt_close");
                Cam(wc, 8f, 10f, 34f); yield return Settle(.3f);
                yield return Perf("worm + heap 20k", 5f);
                HordeBenchStop();
                rts.PitchOverride = -1f;
            }

            // 0b. the Mire piling against trees, walls and buildings (mirepile, 2026-12-20): the HordeBench heap at the same
            // spot; a building, a wall and a stand of trees found inside it from the drawn city and terrain, each at battle
            // and operational zoom, and the cost (FB-SHOTS perf, plus the obstacle field's own build). Run once more with
            // --perf-off=mirepile for the same shots without the piling.
            if (Want("benchpile"))
            {
                IEnumerator Perf(string name, float s)
                {
                    HordeBenchMeasure(s);
                    while (hordeBench != null && (hordeBench.MeasureUntil >= 0f || hordeBench.Last == "measuring")) yield return null;
                    Debug.Log("FB-SHOTS perf " + name + ": " + HordeBenchResult()
                        + (mireObst != null ? $"; obstacle field: {mireObst.Obstacles} obstacles + {mireObst.Trees} trees, collect {mireObst.CollectMs:0.00} ms, {mireObst.Builds} builds" : "; obstacle field off"));
                }
                // the subjects, from what is drawn within 25 units of the staged field: a building, a wall (or sandbags, a
                // fence) and the thickest stand of trees
                // (the city composes the cells round the camera: look over the area first and let it finish)
                Cam(field, 45f, 20f); yield return Settle(2f);
                { float until = Time.realtimeSinceStartup + 20f; while (city != null && city.DirtyCount > 0 && Time.realtimeSinceStartup < until) yield return null; }
                yield return Wait(1f);
                var obsList = new System.Collections.Generic.List<SE.Runtime.Cities.MireObstacle>();
                city?.CollectObstacles(field.x, field.z, 25f, obsList, 60000);
                var trees = new Unity.Mathematics.float3[8192];
                int nTrees = terrain != null ? terrain.TreePoints(field.x, field.z, 25f, trees) : 0;
                Vector3? building = null, wall = null, grove = null; float bestB = 0f, bestW = 0f, bestT = 0f;
                bool Dry(float x, float z) { int t = g.TileAt(x, z); var wm = session.World; return t >= 0 && !wm.IsSea(t) && !wm.IsLake(t) && !wm.IsRiver(t) && wm.IsSeen(t); }
                foreach (var o in obsList)
                {
                    float dx = g.DxWrap(field.x, o.C.x), dz = o.C.y - field.z, d = Mathf.Sqrt(dx * dx + dz * dz);
                    if (!Dry(o.C.x, o.C.y)) continue;
                    float big = Mathf.Max(o.Hw, o.Hd), small = Mathf.Min(o.Hw, o.Hd);
                    float sb = Mathf.Min(o.Height, .6f) * o.Hw * o.Hd / (1f + d * .05f);
                    if (o.Height > .2f && small > .1f && sb > bestB) { bestB = sb; building = new Vector3(o.C.x, 0, o.C.y); }
                    float sw = Mathf.Min(big, .4f) / Mathf.Max(.01f, small) / (1f + d * .05f);
                    if (o.Height > .03f && o.Height < .2f && big > .03f && big >= small * 2f && sw > bestW) { bestW = sw; wall = new Vector3(o.C.x, 0, o.C.y); }
                }
                for (int i = 0; i < nTrees; i += 2)
                {
                    if (!Dry(trees[i].x, trees[i].y)) continue;
                    int near = 0;
                    for (int j = 0; j < nTrees; j += 2) { float ax = trees[i].x - trees[j].x, az = trees[i].y - trees[j].y; if (ax * ax + az * az < .5f) near++; }
                    if (near > bestT) { bestT = near; grove = new Vector3(trees[i].x, 0, trees[i].y); }
                }
                Debug.Log($"FB-SHOTS pile subjects: {obsList.Count} obstacles, {nTrees} trees; building {building}, wall {wall}, trees {grove}");
                // each subject in the mid-density ring of a 20,000-creature heap (its centre 2.4 units off, where a real wave
                // stands at 200-400 a hex), at battle zoom from two sides and at operational zoom
                IEnumerator Subject(Vector3? at, string name)
                {
                    if (at == null) { Debug.Log("FB-SHOTS pile: no " + name + " found"); yield break; }
                    var p = at.Value;
                    Cam(p + new Vector3(-2.4f, 0, .4f), 6f, 20f); yield return Settle(.5f);
                    Debug.Log("FB-SHOTS " + HordeBenchStart(20000, 0f, "mire-heap"));
                    yield return Wait(3f);
                    Cam(p, 1.6f, 35f, 24f); yield return Settle(1.2f); yield return Shot("pile_" + name + "_battle");
                    Cam(p, 2.6f, 215f, 34f); yield return Settle(1f); yield return Shot("pile_" + name + "_battle_b");
                    Cam(p, 11f, 35f); yield return Settle(1.2f); yield return Shot("pile_" + name + "_op");
                    if (mireObst != null && mireBodies != null)
                    {
                        var sb = new System.Text.StringBuilder();
                        for (int k = 0; k < 5; k++)
                        {
                            var q = new Unity.Mathematics.float2(p.x + k * .04f, p.z);
                            var ob = SE.Runtime.Horde.MireObstacles.Sample(mireObst.Cells, mireObst.Params, q, out float fade);
                            sb.Append($" [{k}m: d {ob.x:0.0} h {ob.y:0.0} fade {fade:0.00} top {mireBodies.HeapTop(q.x, q.y, time) * 25f:0.0}]");
                        }
                        Debug.Log($"FB-SHOTS pile probe {name} (field N {mireObst.Params.N} at {mireObst.Params.Cx:0.0},{mireObst.Params.Cz:0.0}):{sb}");
                    }
                    HordeBenchStop();
                }
                yield return Subject(building, "building");
                yield return Subject(wall, "wall");
                yield return Subject(grove, "trees");
                var pc = (building ?? wall ?? grove ?? field) + new Vector3(-2.4f, 0, .4f);
                Cam(pc, 6f, 20f); yield return Settle(.5f);
                Debug.Log("FB-SHOTS " + HordeBenchStart(20000, 0f, "mire-heap"));
                yield return Wait(3f);
                Cam(pc + new Vector3(2.4f, 0, -.4f), 6f, 20f); yield return Settle(.8f);
                yield return Perf("pile heap 20k battle zoom", 6f);
                Cam(pc, 14f, 20f); yield return Settle(.8f);
                yield return Perf("pile heap 20k operational zoom", 6f);
                HordeBenchStop();
                rts.PitchOverride = -1f;
            }

            // M. shots2 (2026-12-20): the Mire ('fbmire' staging, server devFeedbackScenario.js stageMire): the Worm (its gather
            // column, leaps, impacts, mound and eruptions), Spore Spires and a glob at a helicopter, the tide at a base at
            // operational zoom, the defended edge at battle zoom, the creatures close, a hive
            if (mireRun)
            {
                var home = P(fbStage?["home"]); var tide = P(fbStage?["tide"]); var edge = P(fbStage?["edge"]); var dirM = P(fbStage?["dir"]);
                float yawOut = YawAlong(dirM.x, dirM.z);   // from the base out toward the tide
                if (Want("mireworm"))
                {
                    float giveUp = Time.realtimeSinceStartup + 110f, seenEv = fbWormAt, yawSide = yawOut + 90f, nextGather = 0f;
                    int gat = 0, arc = 0, imp = 0, eru = 0, mound = 0, arcKey = -1, arcShots = 0, moundKey = -1;
                    while (Time.realtimeSinceStartup < giveUp && (arc < 6 || imp < 3 || eru < 3))
                    {
                        if (fbWormAt != seenEv)
                        {
                            seenEv = fbWormAt;
                            string ty = fbWormType;
                            if ((ty == "impact" && imp < 3) || (ty == "erupt" && eru < 3))
                            {
                                var at = fbWormP;
                                int n = ty == "impact" ? imp++ : eru++;
                                for (int s = 0; s < 3; s++)
                                {
                                    AimAt(at, .35f, s == 2 ? 6f : 4.2f, yawSide, 22f);
                                    yield return s == 0 ? null : Wait(.3f);
                                    Clean("mire_worm_" + ty + "_" + n + "_" + s);
                                }
                                continue;
                            }
                        }
                        if (hordeState.Worms.Count == 0) { yield return null; continue; }
                        var w = hordeState.Worms[0];
                        float prog = (w.Elapsed + (time - w.At)) / Mathf.Max(.1f, w.Duration);
                        float ax = w.X1 - w.X0, az = w.Z1 - w.Z0, len = Mathf.Sqrt(ax * ax + az * az);
                        int key = w.Id * 100000 + Mathf.RoundToInt(w.X0 * 37f + w.Z0 * 101f);
                        if (w.Phase == 1)
                        {
                            if (len > .3f) yawSide = YawAlong(-az / len, ax / len);
                            var mid = new Vector3((w.X0 + w.X1) * .5f, 0, (w.Z0 + w.Z1) * .5f);
                            AimAt(mid, w.Apex * .55f, Mathf.Clamp(len * 1.3f, 4.5f, 10f), yawSide, 14f);
                            if (key != arcKey) { arcKey = key; arcShots = 0; }
                            if (arc < 6 && arcShots < 2 && prog > (arcShots == 0 ? .35f : .6f)) { Clean("mire_worm_arc_" + arc++); arcShots++; }
                        }
                        else if (w.Phase == 2)
                        {
                            var at = new Vector3(Mathf.Lerp(w.X0, w.X1, Mathf.Clamp01(prog)), 0, Mathf.Lerp(w.Z0, w.Z1, Mathf.Clamp01(prog)));
                            AimAt(at, .1f, 4.5f, yawSide, 26f);
                            if (mound < 2 && key != moundKey && prog > .45f) { moundKey = key; Clean("mire_worm_mound_" + mound++); }
                        }
                        else if (w.Phase == 0 && gat < 3 && Time.realtimeSinceStartup > nextGather && w.Mass > .3f)
                        {
                            var at = new Vector3(w.X0, 0, w.Z0);
                            AimAt(at, .5f * w.Mass, 3.6f, yawOut + 40f + gat * 50f, 20f);
                            yield return Wait(.8f);
                            AimAt(at, .5f * w.Mass, 3.6f, yawOut + 40f + gat * 50f, 20f);
                            yield return null;
                            Clean("mire_worm_gather_" + gat++);
                            nextGather = Time.realtimeSinceStartup + 2.5f;
                        }
                        yield return null;
                    }
                    Debug.Log("FB-SHOTS worm: gather " + gat + " arc " + arc + " impact " + imp + " erupt " + eru + " mound " + mound);
                }
                if (Want("mirespire"))
                {
                    float giveUp = Time.realtimeSinceStartup + 60f;
                    int standing = -1;
                    while (Time.realtimeSinceStartup < giveUp && standing < 0)
                    {
                        for (int i = 0; i < hordeState.Spires.Count; i++) if (hordeState.Spires[i].State == 1 && hordeState.Spires[i].Grown >= .99f) { standing = i; break; }
                        if (standing < 0) yield return null;
                    }
                    if (standing >= 0)
                    {
                        var sp = hordeState.Spires[standing];
                        var at = new Vector3(sp.X, 0, sp.Z);
                        for (int k = 0; k < 4; k++)
                        {
                            float d = k < 2 ? 2.2f : 3.2f, yaw = yawOut + 40f + k * 75f, pitch = k % 2 == 0 ? 28f : 36f;
                            AimAt(at, .45f, d, yaw, pitch); yield return Settle(1.2f); AimAt(at, .45f, d, yaw, pitch);
                            yield return Shot("mire_spire_" + k);
                        }
                        // a glob in flight at a held helicopter: framed side-on to its arc, a series over the flight
                        int globs = 0, gk = 0;
                        float seenGlob = fbGlobAt;
                        giveUp = Time.realtimeSinceStartup + 45f;
                        while (globs < 4 && Time.realtimeSinceStartup < giveUp)
                        {
                            if (fbGlobAt == seenGlob) { yield return null; continue; }
                            seenGlob = fbGlobAt;
                            var from = fbGlobFrom; var to = fbGlobTo;
                            float dx = to.x - from.x, dz = to.z - from.z, l = Mathf.Max(.1f, Mathf.Sqrt(dx * dx + dz * dz));
                            float yaw = YawAlong(-dz / l, dx / l) + (globs == 1 ? 180f : 0f);
                            var mid = (from + to) * .5f;
                            float dist = Mathf.Clamp(l * 1.05f, 2.6f, 5f), t0 = Time.realtimeSinceStartup;
                            foreach (float f in new[] { .1f, .35f, .6f, .85f, 1.1f })
                            {
                                while (Time.realtimeSinceStartup < t0 + f) { AimAt(mid, .6f, dist, yaw, globs == 2 ? 40f : 30f); yield return null; }
                                Clean("mire_glob_" + gk++);
                            }
                            globs++;
                        }
                    }
                    else Debug.Log("FB-SHOTS no standing spire");
                }
                // blightfx (2026-12-22): the Worm about to surface (the ground cracking and heaving in a ring) and its glowing core,
                // a Spore Spire swelling before a glob, and a spire dying if one is shot down
                if (Want("mirefx"))
                {
                    float giveUp = Time.realtimeSinceStartup + 120f, yawSide = yawOut + 90f;
                    int heave = 0, core = 0, heaveKey = -1;
                    float coreNext = 0f;
                    while (Time.realtimeSinceStartup < giveUp && (heave < 4 || core < 3))
                    {
                        if (hordeState.Worms.Count == 0) { yield return null; continue; }
                        var w = hordeState.Worms[0];
                        float el = w.Elapsed + (time - w.At), left = w.Duration - el;
                        int key = w.Id * 100000 + Mathf.RoundToInt(w.X0 * 37f + w.Z0 * 101f);
                        if (w.Phase == 2 && left < 1.4f && left > .1f && heave < 4 && key != heaveKey)
                        {
                            heaveKey = key;
                            var at = new Vector3(w.X1, 0, w.Z1);
                            AimAt(at, .1f, heave % 2 == 0 ? 4.5f : 9f, yawSide, heave % 2 == 0 ? 30f : 44f);
                            yield return null;
                            Clean("mirefx_heave_" + heave++);
                            continue;
                        }
                        if ((w.Phase == 0 || w.Phase == 1) && core < 3 && Time.realtimeSinceStartup > coreNext && w.Mass > .5f)
                        {
                            var at = w.Phase == 0 ? new Vector3(w.X0, 0, w.Z0) : new Vector3((w.X0 + w.X1) * .5f, 0, (w.Z0 + w.Z1) * .5f);
                            AimAt(at, w.Phase == 0 ? .5f * w.Mass : w.Apex * .55f, w.Phase == 0 ? 3.6f : 7f, yawOut + 60f + core * 60f, 18f);
                            yield return null;
                            Clean("mirefx_core_" + core++);
                            coreNext = Time.realtimeSinceStartup + 2f;
                        }
                        yield return null;
                    }
                    Debug.Log("FB-SHOTS mirefx worm: heave " + heave + " core " + core);
                    int standing = -1;
                    for (int i = 0; i < hordeState.Spires.Count; i++) if (hordeState.Spires[i].State == 1 && hordeState.Spires[i].Grown >= .99f) { standing = i; break; }
                    if (standing >= 0)
                    {
                        var sp = hordeState.Spires[standing];
                        var at = new Vector3(sp.X, 0, sp.Z);
                        for (int k = 0; k < 10; k++) { AimAt(at, .5f, 2.4f, yawOut + 40f, 24f); yield return Wait(.35f); AimAt(at, .5f, 2.4f, yawOut + 40f, 24f); yield return Shot("mirefx_spire_" + k); }
                    }
                    float seenDie = fbSpireDieAt; giveUp = Time.realtimeSinceStartup + 40f;
                    while (fbSpireDieAt == seenDie && Time.realtimeSinceStartup < giveUp) yield return null;
                    if (fbSpireDieAt != seenDie)
                    {
                        var at = fbSpireDieP; float t0 = Time.realtimeSinceStartup;
                        foreach (float f in new[] { .2f, .9f, 1.8f, 2.6f })
                        {
                            while (Time.realtimeSinceStartup < t0 + f) { AimAt(at, .4f, 2.6f, yawOut + 40f, 26f); yield return null; }
                            Clean("mirefx_spiredie_" + Mathf.RoundToInt(f * 10f));
                        }
                    }
                    else Debug.Log("FB-SHOTS mirefx: no spire died");
                    rts.PitchOverride = -1f;
                }
                if (Want("mire"))
                {
                    var wide = Vector3.Lerp(home, tide, .5f);
                    Cam(wide, 22f, yawOut); yield return Settle(3f); yield return Shot("mire_wide_0");
                    Cam(wide, 30f, yawOut + 35f); yield return Settle(3f); yield return Shot("mire_wide_1");
                    Cam(Vector3.Lerp(home, tide, .4f), 16f, yawOut - 40f); yield return Settle(3f); yield return Shot("mire_wide_2");
                    var front = edge + new Vector3(dirM.x, 0, dirM.z) * .8f;
                    Cam(front, 3.2f, yawOut, 30f); yield return Settle(2f); yield return Shot("mire_edge_0");
                    Cam(front, 2.6f, yawOut + 80f, 24f); yield return Settle(2f); yield return Shot("mire_edge_1");
                    Cam(front, 4.5f, yawOut - 60f, 34f); yield return Settle(2f); yield return Shot("mire_edge_2");
                    rts.PitchOverride = -1f;
                }
                // fb/mirescale (2026-12-24; the user: "the mire zoomed out are getting too large compared to their actual size"):
                // the tide on the defended line beside your units, and your base behind it, at close, tactical, operational
                // and strategic zoom (two passes 20 s apart), each logged with the bodies drawn per level
                if (Want("mirescale"))
                {
                    yield return Settle(25f);
                    var front = edge + new Vector3(dirM.x, 0, dirM.z) * .5f;
                    var mid = Vector3.Lerp(home, edge, .6f);
                    for (int pass = 0; pass < 2; pass++)
                    {
                        foreach (var (oName, at, oDist, oPitch) in new[] { ("close", front, 2.5f, 40f), ("tactical", front, 7f, -1f), ("operational", mid, 18f, -1f), ("strategic", mid, 40f, -1f) })
                        {
                            Cam(at, oDist, yawOut + 35f, oPitch); yield return Settle(2f); Cam(at, oDist, yawOut + 35f, oPitch);
                            yield return Shot("mirescale_" + oName + "_" + pass);
                            if (mireBodies != null) Debug.Log("FB-SHOTS mirescale " + oName + " bodies lod0 " + mireBodies.Drawn0 + " lod1 " + mireBodies.Drawn1 + " impostor " + mireBodies.DrawnImpostor);
                        }
                        if (pass == 0) yield return Wait(20f);
                    }
                    rts.PitchOverride = -1f;
                }
                if (Want("mirecreatures"))
                {
                    for (int k = 0; k < 8; k++)
                    {
                        var at = k < 4 && hordeState.Threats.Count > k ? new Vector3(hordeState.Threats[k].X, 0, hordeState.Threats[k].Z)
                            : edge + new Vector3(dirM.x, 0, dirM.z) * (.6f + .4f * (k % 2));
                        float d = k % 2 == 0 ? 2.2f : 3f, yaw = yawOut + (k % 2 == 0 ? 20f : -50f), pitch = k % 2 == 0 ? 32f : 40f;
                        AimAt(at, .05f, d, yaw, pitch);
                        yield return Settle(1.2f);
                        AimAt(at, .05f, d, yaw, pitch);
                        yield return Shot("mire_creatures_" + k);
                    }
                    rts.PitchOverride = -1f;
                }
                if (Want("mirehive") && hordeState.Hives.Count > 0)
                {
                    var hv = hordeState.Hives[0];
                    var at = new Vector3(hv.X, 0, hv.Z);
                    AimAt(at, .2f, 2.6f, yawOut + 30f, 26f); yield return Settle(2f); yield return Shot("mire_hive_0");
                    AimAt(at, .2f, 5f, yawOut + 150f, 34f); yield return Settle(2f); yield return Shot("mire_hive_1");
                    rts.PitchOverride = -1f;
                }
                // fb/mire (2026-12-28): the strains (MireStrains): a Brute and a Spitter close up and at play zoom
                if (Want("mirestrains") && mireStrains != null)
                {
                    // mire2: and the Bulwark, the Delver (once it has surfaced) and a Swarm (in the air)
                    string[] strainNames = { "brute", "spitter", "bulwark", "delver", "swarm" };
                    for (int k = 0; k < strainNames.Length; k++)
                    {
                        string sn = strainNames[k];
                        if (k == SE.Runtime.Horde.MireStrains.Delver) for (int wt = 0; wt < 40 && !mireStrains.TryFirst(k, out _, out _); wt++) yield return Wait(1f);   // it tunnels first
                        for (int wt = 0; wt < 15 && !mireStrains.TryFirst(k, out _, out _); wt++) yield return Wait(1f);
                        if (!mireStrains.TryFirst(k, out float sx, out float sz))
                        {
                            int inStore = 0; var st = session.Units;
                            for (int s2 = 0; s2 < st.SlotCount; s2++) if (st.Records[s2].InUse && st.Types.Name(st.Records[s2].TypeIndex) == "blight_" + sn) inStore++;
                            Debug.Log("FB-SHOTS no " + sn + " (in the store " + inStore + ", drawn " + mireStrains.Drawn + ")"); continue;
                        }
                        float closeD = k == SE.Runtime.Horde.MireStrains.Swarm ? 1.7f : .9f;   // the swarm flies: back off to keep it in frame
                        AimAt(new Vector3(sx, 0, sz), .04f, closeD, yawOut + 160f, 20f); yield return Settle(1.2f);
                        if (mireStrains.TryFirst(k, out sx, out sz)) AimAt(new Vector3(sx, 0, sz), .04f, closeD, yawOut + 160f, 20f);
                        yield return Shot("mire_strain_" + sn + "_close");
                        AimAt(new Vector3(sx, 0, sz), .04f, 3.2f, yawOut + 150f, 34f); yield return Settle(1f); yield return Shot("mire_strain_" + sn + "_tactical");
                    }
                    rts.PitchOverride = -1f;
                }
                // blightatmo (2026-12-22): the Blight's weather in the staged wave (the sky low over the tide, spore haze), a big
                // wave's arrival and a night wave (both forced: the staging holds one long wave), then the corruption of the land
                if (Want("mireatmo"))
                {
                    var wide = Vector3.Lerp(home, tide, .5f);
                    var front = edge + new Vector3(dirM.x, 0, dirM.z) * .8f;
                    Cam(wide, 18f, yawOut, 14f); yield return Settle(3f); yield return Shot("atmo_sky_wave");
                    Cam(front, 3.4f, yawOut, 30f); yield return Settle(2f); yield return Shot("atmo_haze_edge");
                    Cam(tide, 5f, yawOut + 30f, 26f); yield return Settle(3f); yield return Shot("atmo_haze_mass");
                    fbForceArrival = 1f; hordeAudio?.Arrival(1f);
                    Cam(wide, 18f, yawOut, 14f); yield return Settle(8f); yield return Shot("atmo_arrival_sky");
                    Cam(wide, 26f, yawOut + 20f); yield return Settle(1f); yield return Shot("atmo_arrival_wide");
                    fbForceArrival = -1f;
                    fbForceNight = 1f;
                    Cam(wide, 22f, yawOut); yield return Settle(12f); yield return Shot("atmo_night_wide");
                    Cam(front, 4f, yawOut, 32f); yield return Settle(6f); yield return Shot("atmo_night_edge");
                    Cam(front, 2.8f, yawOut + 70f, 24f); yield return Settle(3f); yield return Shot("atmo_night_close");
                    Cam(wide, 12f, yawOut - 30f, 22f); yield return Settle(4f); yield return Shot("atmo_night_op");
                    Debug.Log("FB-SHOTS night: flares " + (blightNight?.Burning ?? 0) + ", night " + nightBlend.ToString("0.00"));
                    // the flares themselves: the oldest one in the air, from beside and below its height, then a moment later
                    // (the swing and the shadows move), close and at play zoom
                    for (int k = 0; k < 3; k++)
                    {
                        if (blightNight == null || !blightNight.TryOldest(out var fp)) { Debug.Log("FB-SHOTS no flare in the air"); break; }
                        var fat = new Vector3(fp.x, 0, fp.z);
                        float fh = fp.y - session.World.GroundHeight(fp.x, fp.z);
                        float fd = k == 2 ? 9f : 4.5f;
                        AimAt(fat, fh * .6f, fd, yawOut + 20f, k == 2 ? 30f : 18f); yield return Settle(k == 1 ? 1.4f : .6f);
                        if (blightNight.TryOldest(out fp)) AimAt(new Vector3(fp.x, 0, fp.z), fh * .6f, fd, yawOut + 20f, k == 2 ? 30f : 18f);
                        yield return Shot("atmo_flare_" + k);
                        Debug.Log("FB-SHOTS flare " + k + ": height " + fh.ToString("0.00") + ", light " + blightNight.LightAmount.ToString("0.00"));
                    }
                    fbForceNight = -1f;
                    rts.PitchOverride = -1f;
                }
                if (Want("mirecorrupt"))
                {
                    // the corruption as if the tide had held a minute longer, then the same views with the slick hidden
                    mireCorruption?.Age(hordeState.Mire, 60f);
                    var wide = Vector3.Lerp(home, tide, .5f);
                    var front = edge + new Vector3(dirM.x, 0, dirM.z) * 1.6f;
                    Cam(front, 4.5f, yawOut - 40f, 34f); yield return Settle(2f); yield return Shot("corrupt_edge");
                    Cam(wide, 16f, yawOut); yield return Settle(2f); yield return Shot("corrupt_op");
                    fbHideMire = true;
                    Cam(wide, 16f, yawOut); yield return Settle(1f); yield return Shot("corrupt_under_op");
                    Cam(front, 4.5f, yawOut - 40f, 34f); yield return Settle(1f); yield return Shot("corrupt_under_edge");
                    fbHideMire = false;
                    Debug.Log("FB-SHOTS corrupt: hexes " + (mireCorruption?.Count ?? 0));
                    rts.PitchOverride = -1f;
                }
            }

            // BF. blightfx (2026-12-22, 'fbfx' staging, server devFeedbackScenario.js stageFx): the Mire hurt. The tide reaching a
            // line of machine guns and flamethrowers with guns shelling it: the front at operational zoom over time (lanes,
            // the fire line and its smoke, husks), shell craters as they open and close (blightfx_crater_<n>_<s>), the lanes
            // and the fire line at battle zoom, the dead and the scorch after
            if (Want("blightfx"))
            {
                var home = P(fbStage?["home"]); var edge = P(fbStage?["edge"]); var dirM = P(fbStage?["dir"]); var guns = P(fbStage?["guns"]);
                float yawOut = YawAlong(dirM.x, dirM.z);
                var front = edge + new Vector3(dirM.x, 0, dirM.z) * 1.2f;
                // wait for the mass to reach the guns (the front within 3 of the line), at most 90 s
                float until = Time.realtimeSinceStartup + 90f;
                Cam(Vector3.Lerp(home, front, .7f), 20f, yawOut);
                while (Time.realtimeSinceStartup < until)
                {
                    var f = hordeState.Mire; bool close = false;
                    if (f.HasMass)
                        for (int i = 0; i < f.ActiveCount && !close; i++)
                        {
                            int t = f.Active[i];
                            float x = SE.Core.World.HexMath.CenterX(t, f.W), z = SE.Core.World.HexMath.CenterZ(t, f.W);
                            float dx = g.DxWrap(edge.x, x), dz = z - edge.z;
                            if (dx * dx + dz * dz < 9f && f.Mass(t, 1f) > 30f) close = true;
                        }
                    if (close) break;
                    yield return Wait(.5f);
                }
                Debug.Log("FB-SHOTS blightfx engaged after " + (Time.realtimeSinceStartup - started).ToString("0") + " s");
                yield return Settle(6f);
                Cam(front, 18f, yawOut, 50f); yield return Settle(1f); yield return Shot("blightfx_op_0");
                Cam(front, 24f, yawOut + 30f, 55f); yield return Settle(1f); yield return Shot("blightfx_op_1");
                // craters: each new blast framed as it opens and as it closes
                int craters = 0; float seen = fbThrowAt; until = Time.realtimeSinceStartup + 50f;
                while (craters < 3 && Time.realtimeSinceStartup < until)
                {
                    if (fbThrowAt == seen) { yield return null; continue; }
                    seen = fbThrowAt;
                    var at = fbThrowP; float t0 = Time.realtimeSinceStartup;
                    float[] when = { .15f, .9f, 2.2f, 4.2f };
                    for (int s = 0; s < when.Length; s++)
                    {
                        while (Time.realtimeSinceStartup < t0 + when[s]) { AimAt(at, .2f, s == 0 ? 6f : 5f, yawOut + 30f, 42f); yield return null; }
                        Clean("blightfx_crater_" + craters + "_" + s);
                    }
                    AimAt(at, .2f, 14f, yawOut, 50f); yield return null; Clean("blightfx_crater_" + craters + "_op");
                    craters++;
                    seen = fbThrowAt;
                }
                // the lanes and the fire line at battle zoom, along and across the line
                for (int k = 0; k < 4; k++)
                {
                    var at = front + new Vector3(-dirM.z, 0, dirM.x) * ((k - 1.5f) * 1.6f);
                    AimAt(at, .2f, k % 2 == 0 ? 6f : 8f, yawOut + (k % 2 == 0 ? 15f : -35f), 38f);
                    yield return Settle(1.5f);
                    yield return Shot("blightfx_front_" + k);
                }
                AimAt(front, .2f, 3.2f, yawOut + 20f, 30f); yield return Settle(1f); yield return Shot("blightfx_close_0");
                AimAt(front, .2f, 3.2f, yawOut - 60f, 34f); yield return Settle(1f); yield return Shot("blightfx_close_1");
                // a minute on: the dead, the scorch and the smoke at operational zoom and close
                yield return Settle(25f);
                Cam(front, 18f, yawOut, 50f); yield return Settle(1f); yield return Shot("blightfx_op_2");
                AimAt(edge + new Vector3(dirM.x, 0, dirM.z) * .6f, .1f, 4f, yawOut + 40f, 40f); yield return Settle(1f); yield return Shot("blightfx_after_0");
                Cam(Vector3.Lerp(guns, front, .6f), 11f, yawOut + 90f, 35f); yield return Settle(1f); yield return Shot("blightfx_after_1");
                rts.PitchOverride = -1f;
            }

            // MV. miremoves (2026-12-22): the Mire's moves ('fbmoves' staging, server devFeedbackScenario.js stageMoves forces
            // them in turn): each move at operational zoom early in its tell, late in it and as it acts (moves_<kind>_<n>_<stage>,
            // stage 0-2 the tell, 3-5 acting, 6-8 after), a battle-zoom shot of each tell (…_close) and one window shot per kind
            // with the HUD (the first-appearance banner, the minimap ping)
            if (Want("moves"))
            {
                var dirM = P(fbStage?["dir"]);
                float yawOut = YawAlong(dirM.x, dirM.z);
                string[] kindName = { "flank", "breach", "lunge", "volley" };
                float giveUp = Time.realtimeSinceStartup + 300f;
                var taken = new System.Collections.Generic.Dictionary<int, int>();
                var nth = new System.Collections.Generic.Dictionary<int, int>();
                int[] perKind = new int[4];
                bool[] windowed = new bool[4];
                while (Time.realtimeSinceStartup < giveUp && (perKind[0] < 2 || perKind[1] < 2 || perKind[2] < 2 || perKind[3] < 2))
                {
                    if (hordeState.Moves.Count == 0) { yield return null; continue; }
                    var mv = hordeState.Moves[0];
                    if (mv.Kind < 0 || mv.Kind > 3) { yield return null; continue; }
                    float k = SE.Runtime.Horde.MireMoves.K(mv, time);
                    int stage = Mathf.Clamp(mv.Phase, 0, 2) * 3 + (k < .4f ? 0 : k < .85f ? 1 : 2);
                    int done = taken.TryGetValue(mv.Id, out var d0) ? d0 : 0;
                    if (!nth.TryGetValue(mv.Id, out int n)) { if (perKind[mv.Kind] >= 2) { yield return null; continue; } n = perKind[mv.Kind]++; nth[mv.Id] = n; }
                    if ((done & (1 << stage)) != 0) { yield return null; continue; }
                    taken[mv.Id] = done | (1 << stage);
                    var c = new Vector3((mv.SX + mv.X) * .5f, 0, (mv.SZ + mv.Z) * .5f);
                    float span = Mathf.Sqrt((mv.X - mv.SX) * (mv.X - mv.SX) + (mv.Z - mv.SZ) * (mv.Z - mv.SZ));
                    float dist = Mathf.Clamp(span * 1.2f + 8f, 13f, 22f);
                    string name = "moves_" + kindName[mv.Kind] + "_" + n + "_" + stage;
                    AimAt(c, .2f, dist, yawOut, 50f);
                    yield return null;
                    Clean(name);
                    if (stage == 1)
                    {
                        AimAt(new Vector3(mv.SX, 0, mv.SZ), .3f, 5.5f, yawOut + 25f, 30f);
                        yield return null;
                        Clean(name + "_close");
                    }
                    if (stage >= 1 && !windowed[mv.Kind])
                    {
                        windowed[mv.Kind] = true;
                        AimAt(c, .2f, dist, yawOut, 50f);
                        yield return WindowShot(name + "_hud");
                    }
                    yield return null;
                }
                Debug.Log("FB-SHOTS moves: flank " + perKind[0] + " breach " + perKind[1] + " lunge " + perKind[2] + " volley " + perKind[3]);
                rts.PitchOverride = -1f;
            }

            // R. blightally (2026-12-22, 'fbreward' staging, server devFeedbackScenario.js stageReward): the breather reward
            // picker under the wave panel (the window, interface included), then the second card chosen as the 2 key does.
            if (Want("reward"))
            {
                var home = P(fbStage?["home"]);
                reviewCapturing = false;
                Cam(home, 11f, 25f, 50f);
                float t0 = Time.realtimeSinceStartup;
                while (hordeState.RewardFor(session.CivId) == null && Time.realtimeSinceStartup - t0 < 20f) yield return null;
                var offer = hordeState.RewardFor(session.CivId);
                Debug.Log("FB-SHOTS reward offer " + (offer == null ? "none" : offer.Count + " options, wave " + offer.Wave));
                yield return Settle(2.5f);
                yield return WindowShot("reward_0_offer");
                hordeHud?.DevChooseReward(1);
                yield return Wait(.5f);
                yield return WindowShot("reward_1_chosen");
                yield return Wait(1.2f);
                Debug.Log("FB-SHOTS reward picked " + (hordeState.RewardFor(session.CivId)?.Picked ?? -9));
                yield return WindowShot("reward_2_confirmed");
                reviewCapturing = true;
                rts.PitchOverride = -1f;
            }

            // C. claimunseen (2026-12-20, 'fbclaim' staging, server devFeedbackScenario.js stageClaim): two rifle squads
            // right-click a site you have never seen (the map shows it as its match-start record), exactly as the player
            // does (Commander.DevRightClick -> ActionContextOrder). The log line FB-SHOTS claim order gives the order's kind
            // and the server's answer; then the squads are followed until the site is yours (or 150 s pass).
            if (Want("claim"))
            {
                int[] claim = Ids("claim");
                int claimId = fbStage?["claimSite"]?.Type == JTokenType.Integer ? (int)fbStage["claimSite"] : -1;
                float waitSite = Time.realtimeSinceStartup + 10f;
                while (claimId > 0 && !session.Objectives.ContainsKey(claimId) && Time.realtimeSinceStartup < waitSite) yield return null;
                if (claim.Length == 0 || claimId < 0 || !session.Objectives.TryGetValue(claimId, out var site)) Debug.Log("FB-SHOTS claim: nothing staged");
                else
                {
                    var at = new Vector3(site.X, 0, site.Z);
                    Debug.Log($"FB-SHOTS claim site {site.Id} '{site.Name}' memory={site.Memory} owner={site.Owner} hq={site.Headquarters} seen={session.World.IsSeen(site.Tile)}");
                    Cam(at, 9f, 20f, 50f); yield return Settle(2f);
                    yield return WindowShot("claim_0_unseen");
                    Cam(at, 9f, 20f, 50f); yield return Wait(.3f);
                    var order = commander.DevRightClick(claim, at);
                    float t0 = Time.realtimeSinceStartup;
                    while (order != null && order.State == "pending" && Time.realtimeSinceStartup - t0 < 10f) yield return null;
                    Debug.Log($"FB-SHOTS claim order kind={order?.Kind ?? "none"} state={order?.State ?? "none"} reason={order?.Reason ?? ""}");
                    yield return Wait(.5f);
                    yield return WindowShot("claim_1_ordered");
                    float deadline = Time.realtimeSinceStartup + 150f;
                    bool mine = false;
                    while (Time.realtimeSinceStartup < deadline && !(mine = session.Objectives.TryGetValue(claimId, out var now) && now.Owner == session.CivId)) yield return Wait(1f);
                    Debug.Log($"FB-SHOTS claim captured={mine} after {Time.realtimeSinceStartup - t0:0} s");
                    Cam(at, 6f, 20f, 45f); yield return Settle(2f);
                    yield return WindowShot("claim_2_" + (mine ? "captured" : "timeout"));
                }
                rts.PitchOverride = -1f;
            }

            // baseui (2026-12-28b): your base's info card with the wheel open (baseui_wheel_card); clicks round the
            // headquarters through the click's selection steps (Commander.DevLeftClick; logged as "FB-SHOTS baseui clicks"),
            // a click on open base ground (baseui_click_ground: nothing opens) and on the building (baseui_click_hq); a
            // free pad's facility ring with the processor wedge hovered (baseui_taper_wedge: the next one's yield).
            if (Want("baseui") && hud != null)
            {
                int homeId = 0, hqId = 0;
                var home = Vector3.zero;
                foreach (var s in session.Objectives.Values)
                    if (s.Owner == session.CivId && s.IsBase && s.Headquarters != 0 && s.Operational) { homeId = s.Id; hqId = s.Headquarters; home = new Vector3(s.X, 0, s.Z); break; }
                if (homeId == 0 || !session.Structures.Buildings.TryGetValue(hqId, out var hq)) Debug.Log("FB-SHOTS baseui: no own base");
                else
                {
                    reviewCapturing = false;
                    // one processor first (a tier I base has two free pads), so the card and the wedge on the pad left show the taper
                    if (session.Objectives.TryGetValue(homeId, out var hs) && hs.Slots != null)
                        for (int k = 0; k < 1 && k < hs.Slots.Length; k++) commander.BuildRingFacility(homeId, hs.Slots[k], "depot");
                    Cam(home, 9f, 30f, 52f); yield return Settle(26f);
                    commander.SelectObjective(homeId); yield return Wait(.4f);
                    hud.FbOpenBase(homeId); yield return Wait(2.5f);
                    yield return WindowShot("baseui_wheel_card");
                    // 2026-12-30: the bottom wedges and the engineers' upgrade in the hub (the walls are "perimeter" or "walls")
                    foreach (var (id, shot) in new[] { ("perimeter", "walls"), ("walls", "walls2"), ("upgrade:tier", "tier"), ("centre", "gun"), ("ug:engineer", "engineers") })
                    {
                        hud.FbHover(id); yield return Wait(.7f);
                        yield return WindowShot("baseui_wheel_" + shot);
                    }
                    hud.FbHover(null);
                    hud.FbClose(); commander.ClearSelection(); yield return Wait(.6f);
                    var clicks = new System.Text.StringBuilder("FB-SHOTS baseui clicks (radius@bearing=selected):");
                    Vector2 ground = Vector2.zero; bool haveGround = false;
                    foreach (float r in new[] { 0f, .25f, .45f, .8f, 1.2f, 1.6f, 2.2f })
                        foreach (float deg in new[] { 20f, 110f, 200f, 290f })
                        {
                            float a = deg * Mathf.Deg2Rad, x = hq.X + Mathf.Sin(a) * r, z = hq.Z + Mathf.Cos(a) * r;
                            var sp = commander.WorldToScreen(x, z);
                            var m = new Vector2(sp.x, sp.y);
                            global::SE.Runtime.Input.InputFacade.FbMouse = m;
                            string got = commander.DevLeftClick(m);
                            clicks.Append($" {r:0.00}@{deg:0}={(got.Length > 0 ? got : "none")}");
                            if (!haveGround && got.Length == 0 && r >= 1.2f) { ground = m; haveGround = true; }
                            if (r == 0f) break;
                        }
                    Debug.Log(clicks.ToString());
                    if (haveGround)
                    {
                        global::SE.Runtime.Input.InputFacade.FbMouse = ground;
                        Debug.Log("FB-SHOTS baseui ground click -> '" + commander.DevLeftClick(ground) + "'");
                        yield return Wait(1.5f); yield return WindowShot("baseui_click_ground");
                    }
                    var centre = commander.WorldToScreen(hq.X, hq.Z, .2f);
                    global::SE.Runtime.Input.InputFacade.FbMouse = new Vector2(centre.x, centre.y);
                    Debug.Log("FB-SHOTS baseui headquarters click -> '" + commander.DevLeftClick(new Vector2(centre.x, centre.y)) + "'");
                    yield return Wait(2f); yield return WindowShot("baseui_click_hq");
                    global::SE.Runtime.Input.InputFacade.FbMouse = null;
                    hud.FbClose(); commander.ClearSelection(); yield return Wait(.5f);
                    if (session.Objectives.TryGetValue(homeId, out hs) && hs.Slots != null && hs.Slots.Length > 0)
                    {
                        commander.SelectRingSlot(homeId, hs.Slots[0]); yield return Wait(.4f);
                        hud.FbOpenBase(homeId); yield return Wait(.3f);
                        commander.SelectRingSlot(homeId, hs.Slots[0]); yield return Wait(.6f);
                        hud.FbHover("facility:depot"); yield return Wait(1f);
                        yield return WindowShot("baseui_taper_wedge");
                        hud.FbClose(); commander.ClearSelection(); yield return Wait(.3f);
                    }
                    else Debug.Log("FB-SHOTS baseui: no free pad");
                    reviewCapturing = true;
                }
            }

            // hqlook (2026-12-30, the forward base): your headquarters at each tier, intact, damaged and heavily damaged, and its
            // ruin, close and at tactical zoom. Tier, health, gun and ruin are set on this client's copy only (the server's base
            // is untouched), so keep this group last in a run.
            if (Want("hqlook"))
            {
                int homeId = 0;
                foreach (var s in session.Objectives.Values)
                    if (s.Owner == session.CivId && s.IsBase && s.Headquarters != 0 && s.Operational) { homeId = s.Id; break; }
                if (homeId == 0 || !session.Structures.Buildings.TryGetValue(session.Objectives[homeId].Headquarters, out var hq0)) Debug.Log("FB-SHOTS hqlook: no own base");
                else
                {
                    var site0 = session.Objectives[homeId];
                    var at = new Vector3(site0.X, 0, site0.Z);
                    for (int tier = 1; tier <= 3; tier++)
                        foreach (var (hp, look) in new[] { (100, "ok"), (50, "hurt"), (25, "wreck"), (0, "ruin") })
                        {
                            var s = site0; s.Tier = tier;
                            if (hp > 0) { var b = hq0; b.Hp = hp; b.Gun = tier - 1; session.Structures.Buildings[hq0.Id] = b; }
                            else { s.Headquarters = 0; s.RazedTier = tier; session.Structures.Buildings.Remove(hq0.Id); }
                            // a server update of the site or the building (a fight near it, engineers) would put the real tier back:
                            // set the look again whenever that happened, until the picture is taken
                            var shown = hp > 0 ? session.Structures.Buildings[hq0.Id] : hq0;
                            int resets = 0; float lastReset = 0f;
                            void Hold()
                            {
                                bool lost = !session.Objectives.TryGetValue(homeId, out var now) || now.Tier != s.Tier || now.Headquarters != s.Headquarters || now.RazedTier != s.RazedTier;
                                bool has = session.Structures.Buildings.TryGetValue(hq0.Id, out var b1);
                                if (hp > 0 ? !has || b1.Hp != shown.Hp || b1.Gun != shown.Gun : has) lost = true;
                                if (!lost) return;
                                resets++; lastReset = Time.realtimeSinceStartup;
                                session.Objectives[homeId] = s;
                                if (hp > 0) session.Structures.Buildings[hq0.Id] = shown; else session.Structures.Buildings.Remove(hq0.Id);
                                city.DirtyAll();
                            }
                            session.Objectives[homeId] = s;
                            city.DirtyAll();
                            Cam(at, 4.6f, 25f, 46f);
                            for (float until = Time.realtimeSinceStartup + (hp == 100 ? 5f : 3f); Time.realtimeSinceStartup < until;) { Hold(); yield return null; }
                            // every reset redraws the city: wait for 2 quiet seconds (30 s at most), or the picture shows the server's tier
                            for (float give = Time.realtimeSinceStartup + 30f; resets > 0 && Time.realtimeSinceStartup < math.min(give, lastReset + 2f);) { Hold(); yield return null; }
                            Debug.Log($"FB-SHOTS hqlook t{tier}_{look}: set back by the server {resets} times");
                            yield return Shot($"hqlook_t{tier}_{look}");
                            if (hp == 100) { Cam(at, 11f, 25f); for (float until = Time.realtimeSinceStartup + 1.5f; Time.realtimeSinceStartup < until;) { Hold(); yield return null; } yield return Shot($"hqlook_t{tier}_tactical"); }
                        }
                    session.Objectives[homeId] = site0; session.Structures.Buildings[hq0.Id] = hq0; city.DirtyAll();
                }
            }

            // 1. the barracks' 4x4 upgrade grid on a base you own
            if (Want("base"))
            {
                if (barracks >= 0 && session.Structures.Buildings.TryGetValue(barracks, out var b))
                {
                    var at = b.HasPosition ? new Vector3(b.X, 0, b.Z) : new Vector3(g.CenterX(b.Tile), 0, g.CenterZ(b.Tile));
                    reviewCapturing = false;
                    commander.SelectProduction(new[] { barracks });
                    Cam(at, 5f, -25f);
                    yield return Wait(2.5f);
                    yield return WindowShot("base_grid");
                    commander.SelectProduction(System.Array.Empty<int>());
                    reviewCapturing = true;
                }
                else Debug.Log("FB-SHOTS no barracks");
            }

            // airhimars (2026-12-20): sequences. himarsturn_NN: the side-on battery's pod traversing on its turntable,
            // elevating and rippling two rockets out along its tubes (every .3 s from the start until 3 s after its first
            // launch), then himarsarc_NN a wider view of a later ripple curving over toward the mark
            if (Want("himarsturn") && turnBattery.Length > 0)
            {
                int k = 0, id = turnBattery[0];
                float firstLaunch = -1f, giveUp = Time.realtimeSinceStartup + 60f;
                var t = himarsTarget >= 0 ? UnitAt(himarsTarget) : null;
                while (k < 90 && Time.realtimeSinceStartup < giveUp)
                {
                    var p = UnitAt(id);
                    if (!p.HasValue) break;
                    float dx = t.HasValue ? g.DxWrap(p.Value.x, t.Value.x) : 1f, dz = t.HasValue ? t.Value.z - p.Value.z : 0f, l = Mathf.Max(.01f, Mathf.Sqrt(dx * dx + dz * dz));
                    dx /= l; dz /= l;
                    // a rear three-quarter view across the line of fire, low and close
                    Cam(p.Value + new Vector3(dx, 0, dz) * .15f, 2.1f, YawAlong(dz * .8f + dx * .6f, -dx * .8f + dz * .6f), 30f);
                    yield return Wait(.3f);
                    if (fbHimarsShooter == id && firstLaunch < 0f) firstLaunch = fbHimarsLaunch;
                    Cam(p.Value + new Vector3(dx, 0, dz) * .15f, 2.1f, YawAlong(dz * .8f + dx * .6f, -dx * .8f + dz * .6f), 30f);
                    Clean("himarsturn_" + (k++).ToString("00"));
                    if (firstLaunch > 0f && Time.realtimeSinceStartup - firstLaunch > 3f) break;
                }
                // the next ripple from further out, side-on, so the curve over onto the mark is in frame
                float seen = fbHimarsShooter == id ? fbHimarsLaunch : -1f;
                giveUp = Time.realtimeSinceStartup + 20f;
                var q = UnitAt(id);
                if (q.HasValue && t.HasValue)
                {
                    float dx = g.DxWrap(q.Value.x, t.Value.x), dz = t.Value.z - q.Value.z;
                    var mid = q.Value + new Vector3(dx, 0, dz) * .5f;
                    float yaw = YawAlong(-dz, dx);
                    while (!(fbHimarsShooter == id && fbHimarsLaunch != seen) && Time.realtimeSinceStartup < giveUp) { Cam(mid, 5.5f, yaw, 26f); yield return null; }
                    for (int s = 0; s < 14; s++) { Cam(mid, 5.5f, yaw, 26f); yield return Wait(.2f); Clean("himarsarc_" + s.ToString("00")); }
                }
            }

            // airhimars: a Warthog's attack dive and climb-out, seen side-on from a fixed point by its target (every .25 s for
            // 14 s: dive_NN), then the second Fighter Jet's dogfight with the enemy jet (dogfight_NN, every .35 s for 18 s, a
            // wide view that follows the pair from low down, so the climbs and dives read against the ground), then your
            // helicopter dropping down to fire (heli_NN), and the air over the field at battle zoom (airzoom_N). Each frame logs
            // the drawn altitudes (FB-ALT lines in the player log).
            void LogAlt(string tag, params int[] ids2)
            {
                var sb = new System.Text.StringBuilder("FB-ALT " + tag);
                foreach (var id2 in ids2) if (units.TryGetDrawnPoint(session.Units, id2, out _, out float a2))
                {
                    // drawn (zoom-compressed) height, then the server altitude
                    float srv = session.Units.TryGet(id2, out var r2) && r2.Motion.Present ? r2.Motion.Altitude : -1f;
                    sb.Append(' ').Append(id2).Append('=').Append(a2.ToString("0.00")).Append('/').Append(srv.ToString("0.00"));
                }
                Debug.Log(sb.ToString());
            }
            if (Want("dive") && warthog.Length > 0)
            {
                int[] enemies = Ids("enemy");
                var t = enemies.Length > 0 ? UnitAt(enemies[0]) : null;
                var w0 = UnitAt(warthog[0]);
                if (t.HasValue && w0.HasValue)
                {
                    float dx = g.DxWrap(w0.Value.x, t.Value.x), dz = t.Value.z - w0.Value.z;
                    float yaw = YawAlong(-dz, dx);
                    for (int k = 0; k < 56; k++)
                    {
                        AimAt(t.Value, 1.1f, 7f, yaw, 16f);
                        yield return Wait(.25f);
                        AimAt(t.Value, 1.1f, 7f, yaw, 16f);
                        LogAlt("dive_" + k.ToString("00"), warthog);
                        Clean("dive_" + k.ToString("00"));
                    }
                }
            }
            if (Want("dogfight") && jet.Length > 1 && foeAir.Length > 0)
            {
                for (int k = 0; k < 52; k++)
                {
                    if (!units.TryGetDrawnPoint(session.Units, jet[1], out var a, out float aAlt) || !units.TryGetDrawnPoint(session.Units, foeAir[0], out var b, out float bAlt)) { yield return Wait(.35f); continue; }
                    var mid = new Vector3(a.x + g.DxWrap(a.x, b.x) * .5f, 0, (a.y + b.y) * .5f);
                    AimAt(mid, (aAlt + bAlt) * .5f, 9f, 20f + k * 2f, 14f);
                    yield return Wait(.35f);
                    if (units.TryGetDrawnPoint(session.Units, jet[1], out a, out aAlt) && units.TryGetDrawnPoint(session.Units, foeAir[0], out b, out bAlt))
                        AimAt(new Vector3(a.x + g.DxWrap(a.x, b.x) * .5f, 0, (a.y + b.y) * .5f), (aAlt + bAlt) * .5f, 9f, 20f + k * 2f, 14f);
                    LogAlt("dogfight_" + k.ToString("00"), jet[1], foeAir[0]);
                    Clean("dogfight_" + k.ToString("00"));
                }
            }
            if (Want("heli") && heliIds.Length > 0)
            {
                for (int k = 0; k < 30; k++)
                {
                    if (!units.TryGetDrawnPoint(session.Units, heliIds[0], out var a, out float alt)) { yield return Wait(.4f); continue; }
                    AimAt(new Vector3(a.x, 0, a.y), alt * .5f, 4.5f, 90f, 14f);
                    yield return Wait(.4f);
                    if (units.TryGetDrawnPoint(session.Units, heliIds[0], out a, out alt)) AimAt(new Vector3(a.x, 0, a.y), alt * .5f, 4.5f, 90f, 14f);
                    LogAlt("heli_" + k.ToString("00"), heliIds);
                    Clean("heli_" + k.ToString("00"));
                }
            }
            // fb/heli (2026-12-23, user: "The helicopter should launch the missiles straight in front of it ... it can line up the
            // shots"): the staged helicopter on its made-to-last tank ('heliLine', 'heliMark'). First it is watched from wide
            // while it closes, hovers and yaws onto the tank (helilaunch_hover_NN, every .5 s; FB-HELI lines log its drawn
            // heading, the bearing to the tank and its speed), then three series begin on a launch, a frame every ~.07 s:
            // side-on (helilaunch_side_NN), from behind along its nose (helilaunch_behind_NN), and through its nose sight
            // (helilaunch_pov_NN), so the rounds are seen leaving the rails straight ahead before they turn onto the tank.
            int[] heliLine = Ids("heliLine"), heliMark = Ids("heliMark");
            if (Want("helilaunch") && heliLine.Length > 0 && heliMark.Length > 0)
            {
                int hid = heliLine[0];
                string HeliLine()
                {
                    if (!units.TryGetAirPose(session.Units, hid, out var hp, out float hh)) return " (not drawn)";
                    var tk = UnitAt(heliMark[0]);
                    float bearing = tk.HasValue ? Mathf.Atan2(g.DxWrap(hp.x, tk.Value.x), tk.Value.z - hp.z) : 0f;
                    float spd = session.Units.TryGet(hid, out var hr) && hr.Motion.Present ? Mathf.Sqrt(hr.Motion.Vx * hr.Motion.Vx + hr.Motion.Vz * hr.Motion.Vz) : -1f;
                    return string.Format(System.Globalization.CultureInfo.InvariantCulture, " heading {0:F1} bearing {1:F1} off {2:F1} speed {3:F2} alt {4:F2}",
                        hh * Mathf.Rad2Deg, bearing * Mathf.Rad2Deg, Mathf.DeltaAngle(hh * Mathf.Rad2Deg, bearing * Mathf.Rad2Deg), spd, hp.y);
                }
                for (int k = 0; k < 16; k++)
                {
                    var tk = UnitAt(heliMark[0]);
                    if (tk.HasValue) AimAt(tk.Value, .5f, 7.5f, 35f, 30f);
                    yield return Wait(.5f);
                    Clean("helilaunch_hover_" + k.ToString("00"));
                    Debug.Log("FB-HELI hover_" + k.ToString("00") + HeliLine());
                }
                // one frame per launch, each a little later into the round's flight (a frame takes ~.5 s to render at 1920, longer
                // than the whole flight), so the series reads as one launch: leaving the rail, straight out ahead, turning onto the tank
                float[] after = { 0f, .07f, .14f, .22f, .3f, .38f, .47f, .56f };
                void Frame(string name)
                {
                    if (name.StartsWith("pov") || !units.TryGetAirPose(session.Units, hid, out var ap, out float ah)) return;
                    var tk = UnitAt(heliMark[0]);
                    if (name == "side")
                    {
                        // side-on, looking along the airframe's right, centred between the helicopter and the tank
                        var mid = tk.HasValue ? new Vector3(ap.x + g.DxWrap(ap.x, tk.Value.x) * .45f, 0, ap.z + (tk.Value.z - ap.z) * .45f) : new Vector3(ap.x, 0, ap.z);
                        AimAt(mid, ap.y * .5f, 3.4f, YawAlong(Mathf.Cos(ah), -Mathf.Sin(ah)), 18f);
                    }
                    else AimAt(new Vector3(ap.x, 0, ap.z), ap.y * .85f, 2.2f, YawAlong(Mathf.Sin(ah), Mathf.Cos(ah)), 16f);   // from behind, along its nose
                }
                IEnumerator LaunchSeries(string name)
                {
                    for (int k = 0; k < after.Length; k++)
                    {
                        float seen = fbRailShooter == hid ? fbRailLaunch : -1f, giveUp = Time.realtimeSinceStartup + 9f;
                        while (!(fbRailShooter == hid && fbRailLaunch != seen) && Time.realtimeSinceStartup < giveUp) { Frame(name); yield return null; }
                        if (!(fbRailShooter == hid && fbRailLaunch != seen)) { Debug.Log("FB-HELI no launch for " + name); yield break; }
                        float at = fbRailLaunch + after[k];
                        while (Time.realtimeSinceStartup < at) { Frame(name); yield return null; }
                        Frame(name);
                        Clean("helilaunch_" + name + "_" + k.ToString("00"));
                        Debug.Log("FB-HELI " + name + "_" + k.ToString("00") + " since " + (Time.realtimeSinceStartup - fbRailLaunch).ToString("F2", System.Globalization.CultureInfo.InvariantCulture) + HeliLine());
                    }
                }
                yield return LaunchSeries("side");
                yield return LaunchSeries("behind");
                if (EnterBodyCam(hid))
                {
                    yield return Wait(1.2f);
                    yield return LaunchSeries("pov");
                    ToggleBodyCam(-1);
                    yield return Wait(.6f);
                }
                else Debug.Log("FB-HELI cannot open the body cam of " + hid);
                rts.PitchOverride = -1f;
            }
            if (Want("airzoom"))
            {
                // the default battle pitch (no override) at two battle zooms, over the field and the enemy group
                for (int k = 0; k < 6; k++)
                {
                    rts.PitchOverride = -1f;
                    var at = field + new Vector3(k % 2 == 0 ? 4f : 7f, 0, 0);
                    Cam(at, k < 3 ? 8f : 12f, 15f + k * 60f);
                    yield return Wait(1.2f);
                    var all = new int[warthog.Length + jet.Length + heliIds.Length];
                    warthog.CopyTo(all, 0); jet.CopyTo(all, warthog.Length); heliIds.CopyTo(all, warthog.Length + jet.Length);
                    LogAlt("airzoom_" + k, all);
                    Clean("airzoom_" + k);
                }
            }

            // airhimars (zoom-compressed heights): a jet and the bomber together at the default battle pitch and zoom (9), framed
            // on the point between them once they are within 5 of each other (airframe_NN), then a Warthog's dive onto the
            // enemy group from close in and low, side-on (diveclose_NN, every .2 s)
            if (Want("airframe") && bomberIds.Length > 0 && jet.Length > 0)
            {
                float giveUp = Time.realtimeSinceStartup + 50f;
                int k = 0;
                while (k < 16 && Time.realtimeSinceStartup < giveUp)
                {
                    if (!units.TryGetDrawnPoint(session.Units, bomberIds[0], out var b, out _)) { yield return Wait(.4f); continue; }
                    int best = -1; float bestD = 5f; Vector2 bj = default;
                    foreach (var j in jet)
                        if (units.TryGetDrawnPoint(session.Units, j, out var jp, out float ja) && ja > .5f)
                        {
                            float dd = new Vector2(g.DxWrap(b.x, jp.x), jp.y - b.y).magnitude;
                            if (dd < bestD) { bestD = dd; best = j; bj = jp; }
                        }
                    if (best < 0) { yield return Wait(.3f); continue; }
                    rts.PitchOverride = -1f;
                    Cam(new Vector3(b.x + g.DxWrap(b.x, bj.x) * .5f, 0, (b.y + bj.y) * .5f), 9f, 30f + k * 20f);
                    yield return Wait(.5f);
                    LogAlt("airframe_" + k.ToString("00"), bomberIds[0], best);
                    Clean("airframe_" + (k++).ToString("00"));
                }
            }
            if (Want("diveclose") && warthog.Length > 0)
            {
                int[] enemies = Ids("enemy");
                Vector3? t = null;   // the first of the enemy group still alive (the dive and the bomber runs thin it out)
                foreach (var e2 in enemies) { t = UnitAt(e2); if (t.HasValue) break; }
                var w0 = UnitAt(warthog[0]);
                Debug.Log("FB-SHOTS diveclose target " + t.HasValue + " warthog " + w0.HasValue);
                if (t.HasValue && w0.HasValue)
                {
                    // follow the first Warthog in the air, framed on the point between it and its target and side-on to that
                    // line (the camera yaw is set once per dive and held while it lasts, so the dive and climb read against the
                    // ground), close in at 5.5
                    float yaw = 0f; int held = 0;
                    for (int k = 0; k < 60; k++)
                    {
                        int wi = -1; Vector2 wp = default; float wa = 0f;
                        foreach (var w in warthog) if (units.TryGetDrawnPoint(session.Units, w, out wp, out wa) && wa > .3f) { wi = w; break; }
                        Vector3 aimT = t.Value;
                        foreach (var e2 in enemies) { var te = UnitAt(e2); if (te.HasValue) { aimT = te.Value; break; } }
                        if (wi < 0) { yield return Wait(.3f); continue; }
                        float dx = g.DxWrap(wp.x, aimT.x), dz = aimT.z - wp.y;
                        if (held-- <= 0) { yaw = YawAlong(-dz, dx); held = 14; }
                        var mid = new Vector3(wp.x + dx * .5f, 0, wp.y + dz * .5f);
                        AimAt(mid, wa * .45f, 5.5f, yaw, 22f);
                        yield return Wait(.2f);
                        AimAt(mid, wa * .45f, 5.5f, yaw, 22f);
                        LogAlt("diveclose_" + k.ToString("00"), warthog);
                        Clean("diveclose_" + k.ToString("00"));
                    }
                }
            }

            // 3. the missile batteries deploying and launching: a rapid series (keep the launch frames)
            if (Want("himars") && himars.Length > 0)
            {
                // wait on the client's own launch event (GameBootstrap "launch", weapon himars), then a quick burst while the
                // salvo leaves the rails; the view turns a quarter between salvos
                // shots2: side-on to the line of fire (from the battery to its mark) and low, 1.3-1.6 out, the focus a little
                // down range so the rockets climb across the frame; a frame on the launch itself, then the salvo leaving
                int k = 0;
                float giveUp = Time.realtimeSinceStartup + 90f;
                while (k < 20 && Time.realtimeSinceStartup < giveUp)
                {
                    int salvo = k / 5;
                    float seen = fbHimarsLaunch;
                    Vector3 aim = Vector3.zero; float yaw = 0f, pitch = salvo % 2 == 0 ? 30f : 38f, dist = salvo % 2 == 0 ? 1.6f : 2f;
                    while (fbHimarsLaunch == seen && Time.realtimeSinceStartup < giveUp)
                    {
                        var p = UnitAt(himars[salvo % himars.Length]) ?? UnitAt(himars[0]);
                        var t = himarsTarget >= 0 ? UnitAt(himarsTarget) : null;
                        if (p.HasValue)
                        {
                            float dx = t.HasValue ? g.DxWrap(p.Value.x, t.Value.x) : 1f, dz = t.HasValue ? t.Value.z - p.Value.z : 0f, l = Mathf.Max(.01f, Mathf.Sqrt(dx * dx + dz * dz));
                            dx /= l; dz /= l;
                            // salvo 0 side-on from the left, 1 from a rear three-quarter, 2 side-on from the right, 3 a front three-quarter
                            float side = salvo == 2 ? -1f : 1f, back = salvo == 1 ? .8f : salvo == 3 ? -.8f : 0f;
                            yaw = YawAlong(-dz * side + dx * back, dx * side + dz * back);
                            aim = p.Value + new Vector3(dx, 0, dz) * .35f;
                            AimAt(aim, .2f, dist, yaw, pitch);
                        }
                        yield return null;
                    }
                    if (fbHimarsLaunch == seen) break;
                    for (int s = 0; s < 5 && k < 20; s++) { yield return s == 0 ? null : Wait(s == 1 ? .08f : .18f); Clean("himars_" + k++); }
                }
                if (k == 0) Debug.Log("FB-SHOTS no himars launch");
            }

            // 3b. shots2: the technical (HQ pickup, pintle gun) parked by a scout buggy and an armoured car, close
            if (Want("technical") && technical.Length > 0)
            {
                for (int k = 0; k < 6; k++)
                {
                    var p = UnitAt(technical[0]);
                    if (!p.HasValue) break;
                    AimAt(p.Value, .05f, k % 2 == 0 ? 1.05f : 1.5f, 35f + k * 62f, k % 3 == 2 ? 30f : 19f);
                    yield return Settle(1.2f);
                    AimAt(p.Value, .05f, k % 2 == 0 ? 1.05f : 1.5f, 35f + k * 62f, k % 3 == 2 ? 30f : 19f);
                    yield return Shot("technical_" + k);
                }
                rts.PitchOverride = -1f;
            }

            // 3c. aamodel (2026-12-20): the two mobile air defenses (8x8 SPAAG) firing at a helicopter: turrets laid on it, guns
            // raised to it, tracers from the barrel tips; close (aa_close_N, orbiting) then at battle zoom with the target in frame
            // (aa_battle_N), every .35 s so bursts are caught
            if (Want("aa") && aaIds.Length > 0)
            {
                yield return Wait(4f);   // the turrets traverse and the guns come up
                for (int k = 0; k < 14; k++)
                {
                    var p = UnitAt(aaIds[k % 2 == 0 ? 0 : Mathf.Min(1, aaIds.Length - 1)]);
                    if (!p.HasValue) break;
                    AimAt(p.Value, .12f, k % 3 == 0 ? 1.1f : 1.5f, 20f + k * 31f, k % 2 == 0 ? 18f : 26f);
                    yield return Wait(.35f);
                    AimAt(p.Value, .12f, k % 3 == 0 ? 1.1f : 1.5f, 20f + k * 31f, k % 2 == 0 ? 18f : 26f);
                    yield return Shot("aa_close_" + k.ToString("00"));
                }
                for (int k = 0; k < 12; k++)
                {
                    var p = UnitAt(aaIds[0]);
                    if (!p.HasValue) break;
                    var q = aaAir.Length > 0 && units.TryGetDrawnPoint(session.Units, aaAir[0], out var hp, out float halt) ? new Vector3(hp.x, 0, hp.y) : p.Value;
                    var mid = new Vector3(p.Value.x + g.DxWrap(p.Value.x, q.x) * .5f, 0, (p.Value.z + q.z) * .5f);
                    float side = YawAlong(g.DxWrap(p.Value.x, q.x), q.z - p.Value.z) + (k % 2 == 0 ? 70f : -60f);
                    // back far enough that the SPAAG and the helicopter (which wanders while holding fire) are both in frame
                    float sep = new Vector2(g.DxWrap(p.Value.x, q.x), q.z - p.Value.z).magnitude, dist = Mathf.Clamp(sep * 1.3f + 1.6f, 3f, 12f) * (k < 6 ? 1f : 1.35f);
                    AimAt(mid, .5f, dist, side, k < 6 ? 26f : 40f);
                    yield return Wait(.35f);
                    AimAt(mid, .5f, dist, side, k < 6 ? 26f : 40f);
                    yield return Shot("aa_battle_" + k.ToString("00"));
                }
                rts.PitchOverride = -1f;
            }

            // fb/flares (2026-12-21, user: "make flares visually appear when used"): the enemy helicopter over the SPAAGs carries
            // Flares III (devFeedbackScenario.js): a SAM launched at it, or the first flak hit in 10 s, sets off a salvo. Each
            // salvo the client presents is framed side-on from where it left the helicopter, as a series over its ~3 s burn:
            // flares_close_S_K at tactical zoom (6) and flares_far_S_K at operational zoom (32), alternating salvos.
            if (Want("flares") && aaAir.Length > 0)
            {
                float[] after = { .12f, .45f, .9f, 1.6f, 2.6f };
                for (int salvo = 0; salvo < 4; salvo++)
                {
                    bool far = salvo % 2 == 1;
                    float d = far ? 32f : 6f, pitch = far ? 50f : 34f, seen = fbFlareAt, start = Time.realtimeSinceStartup;
                    // follow the helicopter at the zoom of the next series, so the salvo is presented at that zoom's scale
                    while (fbFlareAt <= seen && Time.realtimeSinceStartup - start < 40f) { AimAir(aaAir[0], d, 40f + salvo * 75f, pitch); yield return null; }
                    if (fbFlareAt <= seen) { Debug.Log("FB-SHOTS no flare salvo"); break; }
                    float at = fbFlareAt, side = YawAlong(Mathf.Cos(fbFlareHeading), -Mathf.Sin(fbFlareHeading)) + (salvo >= 2 ? 180f : 0f);
                    var p = new Vector3(fbFlareP.x, 0, fbFlareP.z);
                    float h = fbFlareP.y - session.World.GroundHeight(p.x, p.z);
                    for (int k = 0; k < after.Length; k++)
                    {
                        while (Time.realtimeSinceStartup - at < after[k]) yield return null;
                        AimAt(p, Mathf.Max(.1f, h - .3f * k / after.Length), d, side, pitch);
                        yield return Shot("flares_" + (far ? "far_" : "close_") + salvo + "_" + k);
                    }
                }
                rts.PitchOverride = -1f;
            }

            // 4. a close follow of a Warthog and a Fighter Jet
            if (Want("warthog")) yield return FollowAir("warthog", warthog, 6, 2.4f, 3.4f, 34f, 48f);
            // the jet lane (2026-12-19): a jet cruises at about 2.6, so a 2.2 camera sat below it; pitch 48, distance 4.2 to 6
            if (Want("jet")) yield return FollowAir("jet", jet, 6, 4.2f, 6f, 48f, 48f);
            // 4b. a flamethrower squad (after the air: the batteries launch at the start, the flamers take a while over the tanks) burning out the enemy pair (a volley every ~1.7 s: a quick series)
            if (Want("flamer") && flamers.Length > 0)
            {
                for (int k = 0; k < 10; k++)
                {
                    // flame2: frame the gap between the squad and its tank (the jet), not the squad centre
                    var p = Between(flamers[k / 5 % flamers.Length], burnt.Length > 0 ? burnt[k / 5 % burnt.Length] : -1);
                    if (p.HasValue) Cam(p.Value, k % 2 == 0 ? 2.2f : 2.8f, 75f + (k % 5) * 20f, 30f);
                    // flame2: catch a volley in flight (one every ~3.6 s): wait (up to 5 s) for a fresh one, then let the fuel travel
                    yield return FreshVolley(flamers[k / 5 % flamers.Length]);
                    yield return Wait(.3f);
                    yield return Shot("flamer_" + k);
                }
                // flame2: the same squads from battle and operational zoom (does the jet still read, and the rifles)
                for (int k = 10; k < 16; k++)
                {
                    var p = Between(flamers[k % flamers.Length], burnt.Length > 0 ? burnt[k % burnt.Length] : -1);
                    if (p.HasValue) Cam(p.Value, k < 12 ? 3.4f : k < 14 ? 7f : 16f, 70f + k * 25f, k < 12 ? 34f : 50f);
                    yield return Wait(.2f);
                    yield return FreshVolley(flamers[k % flamers.Length]);
                    yield return Wait(.3f);
                    yield return Shot("flamer_" + k);
                }
            }

            rts.PitchOverride = -1f;

            // 5. the wildfire mid-spread at battle zoom, and its burning ground close up
            if (Want("wildfire") && fire.HasValue)
            {
                for (int k = 0; k < 2; k++)
                {
                    var at = BurningNear(fire.Value + new Vector3(0, 0, k * 1.5f)) ?? fire.Value;
                    Cam(at, 4.5f, -20f + k * 140f); yield return Settle(3f); yield return Shot("wildfire_battle_" + k);
                }
                for (int k = 0; k < 2; k++)
                {
                    var at = BurningNear(fire.Value + new Vector3(k * 1.2f, 0, 0)) ?? fire.Value;
                    Cam(at, 1.8f, 20f + k * 90f, 30f); yield return Settle(2f); yield return Shot("wildfire_close_" + k);
                }
                // lighting pass (2026-12-22): the same fire at night, where its light carries the scene (new shots)
                {
                    int keepTod = atmosphere.TimeOfDay;
                    atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                    var at = BurningNear(fire.Value) ?? fire.Value;
                    Cam(at, 4.5f, -20f); yield return Settle(4f); yield return Shot("wildfire_battle_night");
                    Cam(at, 1.8f, 20f, 30f); yield return Settle(2f); yield return Shot("wildfire_close_night");
                    atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                }
                rts.PitchOverride = -1f;
            }

            // 6. the rivers at three zooms, and the far views with the fire burning
            if (Want("rivers") || Want("strategic"))
            {
                Vector3? river = null; float nearest = float.MaxValue;
                for (int tile = 0; tile < g.N; tile++)
                {
                    if (!session.World.IsRiver(tile) || session.World.Road[tile] != 0) continue;
                    float dx = g.DxWrap(field.x, g.CenterX(tile)), dz = g.CenterZ(tile) - field.z, dd = dx * dx + dz * dz;
                    if (dd < nearest) { nearest = dd; river = TileAt(tile); }
                }
                var mid = river ?? TileAt(g.N / 2);
                if (Want("rivers"))
                {
                    Cam(mid, 5f, 10f); yield return Settle(3f); yield return Shot("rivers_battle");
                    Cam(mid, 16f, 10f); yield return Settle(3f); yield return Shot("rivers_operational");
                    Cam(mid, 90f, 0f); yield return Settle(4f); yield return Shot("rivers_far");
                }
                if (Want("strategic"))
                {
                    var at = fire.HasValue ? (fire.Value + mid) * .5f : mid;
                    Cam(at, 160f, 0f); yield return Settle(4f); yield return Shot("strategic_fire");
                    Cam(at, 60f, 0f); yield return Settle(3f); yield return Shot("operational_fire");
                }
            }

            // 7. burnt ground close: just burnt out, smouldering a minute on, and cooled to dull ash a few minutes later
            if (Want("burnt") && fire.HasValue)
            {
                float deadline = started + 420f;
                int t;
                while ((t = BurntNear(fire.Value)) < 0 && Time.realtimeSinceStartup < deadline) yield return Wait(2f);
                if (t >= 0)
                {
                    Cam(TileAt(t), 1.9f, 40f, 32f); yield return Settle(2f); yield return Shot("burnt_fresh");
                    yield return Wait(45f);
                    Cam(TileAt(t), 1.9f, 40f, 32f); yield return Settle(1f); yield return Shot("burnt_smoulder");
                    Cam(TileAt(t), 3.6f, 200f); yield return Settle(1f); yield return Shot("burnt_border");
                    yield return Wait(150f);
                    Cam(TileAt(t), 1.9f, 40f, 32f); yield return Settle(1f); yield return Shot("burnt_cold");
                }
                else Debug.Log("FB-SHOTS no burnt ground in time");
                rts.PitchOverride = -1f;
            }

            // vehicles lane (2026-12-22): the 'fbveh' row (devFeedbackScenario.js stageVehicles): each vehicle close from a front
            // three-quarter, the side and a rear three-quarter (veh_<type>_front / _side / _rear), the row at tactical, battle,
            // operational and strategic zoom (veh_row_*), the scale end of the row (veh_scale), and each aircraft followed (veh_air_<type>_N)
            if (Want("veh"))
            {
                int[] vehIds = Ids("veh"), airIds = Ids("air"), scaleIds = Ids("scale");
                var vehTypes = fbStage?["vehTypes"] as JArray; var airTypes = fbStage?["airTypes"] as JArray;
                float face = fbStage?["yaw"] != null ? (float)fbStage["yaw"] : 0f;
                // the row faces map heading `face` (atan2(dx, dz)); the view from its front looks back along it
                float front = YawAlong(-Mathf.Sin(face), -Mathf.Cos(face));
                yield return Settle(3f);
                // 2026-12-23: the repair drone team's quadcopter welding the hurt tank (stageVehicles), close from two sides and at
                // battle zoom (veh_repair_drone_*), and the team with its launch case (veh_repair_team)
                {
                    int droneType = session.Units.Types.IndexOf("repair_drone"), droneId = 0;
                    for (float waited = 0; waited < 12f && droneId == 0; waited += .5f)
                    {
                        for (int s = 0; s < session.Units.SlotCount; s++) { var r = session.Units.Records[s]; if (r.InUse && r.TypeIndex == droneType && (r.Flags & 256) != 0) { droneId = r.Id; break; } }
                        if (droneId == 0) yield return Wait(.5f);
                    }
                    Debug.Log("FB-SHOTS repair drone " + (droneId > 0 ? "welding (id " + droneId + ")" : "not found"));
                    if (droneId > 0)
                    {
                        float[] dy = { front - 40f, front + 120f, front - 20f }, dd = { .9f, .9f, 4f }, dp = { 18f, 30f, 38f };
                        string[] dt = { "close", "rear", "battle" };
                        for (int v = 0; v < dy.Length; v++) { if (!AimAir(droneId, dd[v], dy[v], dp[v])) break; yield return Wait(.3f); AimAir(droneId, dd[v], dy[v], dp[v]); yield return Shot("veh_repair_drone_" + dt[v]); }
                    }
                    int teamIdx = vehTypes != null ? System.Array.IndexOf(vehTypes.ToObject<string[]>(), "repair_drone_team") : -1;
                    var tp = teamIdx >= 0 && teamIdx < vehIds.Length ? UnitAt(vehIds[teamIdx]) : null;
                    if (tp.HasValue) { AimAt(tp.Value, .05f, .9f, front - 35f, 22f); yield return Wait(.3f); AimAt(tp.Value, .05f, .9f, front - 35f, 22f); yield return Shot("veh_repair_team"); }
                }
                for (int i = 0; i < vehIds.Length; i++)
                {
                    var p = UnitAt(vehIds[i]);
                    if (!p.HasValue) continue;
                    string type = vehTypes != null && i < vehTypes.Count ? (string)vehTypes[i] : "v" + i;
                    float near = type == "scout_buggy" || type == "technical" || type == "field_gun" ? .8f : 1.05f;
                    for (int v = 0; v < 3; v++)
                    {
                        string tag = v == 0 ? "front" : v == 1 ? "side" : "rear";
                        float yaw = v == 0 ? front - 40f : v == 1 ? front - 90f : front + 140f, pitch = v == 0 ? 20f : v == 1 ? 9f : 26f, d = v == 1 ? near * 1.1f : near;
                        AimAt(p.Value, .07f, d, yaw, pitch);
                        yield return Wait(.25f);
                        AimAt(p.Value, .07f, d, yaw, pitch);
                        yield return Shot("veh_" + type + "_" + tag);
                    }
                }
                var mid = P(fbStage?["field"]);
                float[] rowD = { 4.5f, 8f, 18f, 34f }, rowPitch = { 24f, 38f, 50f, 58f };
                string[] rowTag = { "tactical", "battle", "operational", "strategic" };
                for (int r = 0; r < rowD.Length; r++) { AimAt(mid, .05f, rowD[r], front - 25f, rowPitch[r]); yield return Settle(1f); yield return Shot("veh_row_" + rowTag[r]); }
                if (scaleIds.Length > 0 && vehIds.Length > 0)
                {
                    var a = UnitAt(scaleIds[0]); var b = UnitAt(vehIds[vehIds.Length - 1]); var t = UnitAt(vehIds[0]);
                    if (a.HasValue && b.HasValue) { AimAt((a.Value + b.Value) * .5f, .05f, 2.2f, front - 30f, 18f); yield return Settle(.5f); yield return Shot("veh_scale"); }
                    if (t.HasValue && vehIds.Length > 1 && UnitAt(vehIds[1]).HasValue) { AimAt((t.Value + UnitAt(vehIds[1]).Value) * .5f, .05f, 2.4f, front - 50f, 22f); yield return Settle(.5f); yield return Shot("veh_tanks_pair"); }
                }
                rts.PitchOverride = -1f;
                for (int i = 0; i < airIds.Length; i++)
                {
                    string type = airTypes != null && i < airTypes.Count ? (string)airTypes[i] : "a" + i;
                    float d = type == "recon_drone" || type == "oneway_drone" ? 1.4f : type == "helicopter" ? 2.2f : 3.6f;
                    yield return FollowAir("veh_air_" + type, new[] { airIds[i] }, 2, d, d * 1.4f, 30f, 44f);
                }
                rts.PitchOverride = -1f;
            }
            // body cam (2026-12-23): the view through a rifleman's helmet, a tank's hatch, the helicopter's nose sight and the
            // Warthog's nose (the 'fbveh' staging; -fb-only bodycam), two frames each a second and a half apart
            if (Want("bodycam"))
            {
                int[] vehIds = Ids("veh"), airIds = Ids("air"), scaleIds = Ids("scale");
                var vehTypes = fbStage?["vehTypes"] as JArray; var airTypes = fbStage?["airTypes"] as JArray;
                var povs = new System.Collections.Generic.List<(string tag, int id)>();
                // the mount as recorded (map yaw of the mount and hull, gun elevation, deg) and the camera's own attitude
                string PovLine() => string.Format(System.Globalization.CultureInfo.InvariantCulture, " mount {0:F1} hull {1:F1} gun {2:F1} pitch {3:F1} roll {4:F1} turn {5:F2} fps {6:F0} pose {7} raise {8:F2} posture {9}",
                    units.Pov.Facing * Mathf.Rad2Deg, units.Pov.HullFacing * Mathf.Rad2Deg, units.Pov.GunElevation * Mathf.Rad2Deg, bodyCam.MountPitch, bodyCam.MountRoll, units.Pov.TurnRate, waitFps,
                    units.Pov.Pose, units.PovRaise, session.Units.TryGet(bodyCam.UnitId, out var plr) ? (int)((plr.Flags >> 17) & 7) : -1);
                if (scaleIds.Length > 0) povs.Add(("rifle", scaleIds[0]));
                for (int i = 0; i < vehIds.Length; i++)
                {
                    string type = vehTypes != null && i < vehTypes.Count ? (string)vehTypes[i] : "";
                    if (type == "tank" || type == "technical" || type == "apc" || type == "scout_buggy") povs.Add((type, vehIds[i]));
                }
                for (int i = 0; i < airIds.Length; i++)
                {
                    string type = airTypes != null && i < airTypes.Count ? (string)airTypes[i] : "";
                    if (type == "helicopter" || type == "fighter" || type == "recon_drone") povs.Add((type, airIds[i]));
                }
                yield return Settle(2f);
                // bodycam2 (2026-12-23): perf: the command view over the rows first (its frame rate is the one that must not
                // regress), then each body cam's below
                yield return Wait(3f);
                Debug.Log("FB-SHOTS bodycam perf command view fps " + waitFps.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                int bcTank = 0, bcRifle = 0;
                foreach (var (tag, id) in povs)
                {
                    if (!EnterBodyCam(id)) { Debug.Log("FB-SHOTS bodycam " + tag + ": cannot open " + id); continue; }
                    if (tag == "rifle")
                    {
                        // the squad walks a few metres up the field, so its men are seen moving (gaits locked to the ground)
                        bcRifle = id;
                        if (units.TryGetPosition(session.Units, id, out var bcRp))
                        {
                            float bcRf = units.Pov.HullFacing;
                            net.Command(new JObject { ["c"] = "move", ["units"] = new JArray(id), ["point"] = new JObject { ["x"] = session.World.Grid.BaseX(bcRp.x + Mathf.Sin(bcRf) * 1.6f), ["z"] = bcRp.y + Mathf.Cos(bcRf) * 1.6f } }, r => { });
                        }
                    }
                    if (tag == "tank") bcTank = id;
                    yield return Wait(1.4f);
                    yield return Shot("bodycam_" + tag + "_a");
                    yield return Wait(1.5f);
                    yield return WindowShot("bodycam_" + tag + "_b");   // the window: the burn-in overlay with it
                    Debug.Log("FB-SHOTS bodycam " + tag + " category " + bodyCam.Category + " kind " + bodyCam.Kind + " eye " + bodyCam.EyeMap + PovLine() + " close " + units.CloseDrawn);
                    ToggleBodyCam(-1);
                    yield return Wait(.6f);
                }
                // bodycam2: the mounts seen working, a frame every quarter second. The rifle squad ordered onto the staged
                // enemy tank (the men aim and fire; his own rifle kicks), then the tank: onto the same tank off its flank (the
                // turret traverses, the gun elevates and fires), and once its gun has let go of the target, driven off to its
                // rear quarter (the hull turns under the camera)
                int bcFoe = fbStage?["target"] != null ? (int)fbStage["target"] : 0;
                IEnumerator BcSequence(string name, int frames, float every = .25f)
                {
                    for (int k = 0; k < frames; k++) { yield return Wait(every); yield return Shot("bodycam_" + name + "_" + k.ToString("00")); Debug.Log("FB-SHOTS bodycam " + name + "_" + k.ToString("00") + PovLine() + " close " + units.CloseDrawn + " arms " + units.PovArmsAdded + " " + bodyCam.SightInfo); }
                }
                int bcRifleFoe = fbStage?["rifleTarget"] != null ? (int)fbStage["rifleTarget"] : 0;
                if (bcRifleFoe <= 0) bcRifleFoe = bcFoe;
                if (bcRifle > 0 && bcRifleFoe > 0 && EnterBodyCam(bcRifle))
                {
                    yield return BcSequence("rifle_ready", 3, .3f);   // low ready before the order
                    net.Command(new JObject { ["c"] = "stance", ["units"] = new JArray(bcRifle), ["stance"] = "aggressive" }, r => { });
                    net.Command(new JObject { ["c"] = "attack", ["units"] = new JArray(bcRifle), ["target"] = bcRifleFoe }, r => Debug.Log("FB-SHOTS bodycam rifle attack: " + r));
                    yield return BcSequence("rifle_fire", 24, .12f);   // the raise to the shoulder, the aim and the recoil, about 8 fps
                    net.Command(new JObject { ["c"] = "stance", ["units"] = new JArray(bcRifle), ["stance"] = "holdFire" }, r => { });
                    net.Command(new JObject { ["c"] = "hold", ["units"] = new JArray(bcRifle) }, r => { });
                    yield return BcSequence("rifle_lower", 8, .5f);   // the fight stops: back to low ready
                    Debug.Log("FB-SHOTS bodycam perf rifle fps " + waitFps.ToString("F1", System.Globalization.CultureInfo.InvariantCulture) + " close " + units.CloseDrawn);
                    ToggleBodyCam(-1);
                    yield return Wait(.6f);
                }
                if (bcTank > 0 && EnterBodyCam(bcTank))
                {
                    yield return Wait(1f);
                    if (bcFoe > 0)
                    {
                        net.Command(new JObject { ["c"] = "stance", ["units"] = new JArray(bcTank), ["stance"] = "aggressive" }, r => { });
                        net.Command(new JObject { ["c"] = "attack", ["units"] = new JArray(bcTank), ["target"] = bcFoe }, r => Debug.Log("FB-SHOTS bodycam attack: " + r));
                        yield return BcSequence("tank_trav", 16);
                        net.Command(new JObject { ["c"] = "stance", ["units"] = new JArray(bcTank), ["stance"] = "holdFire" }, r => { });
                        yield return Wait(6.5f);   // the turret holds a target for 6 s after its last shot (UnitRenderer wantTurret)
                    }
                    yield return Wait(3f);
                    Debug.Log("FB-SHOTS bodycam perf tank fps " + waitFps.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                    if (units.TryGetPosition(session.Units, bcTank, out var bcTp))
                    {
                        float bcHf = units.Pov.HullFacing + 2.3f;
                        float bcMx = bcTp.x + Mathf.Sin(bcHf) * 2.5f, bcMz = bcTp.y + Mathf.Cos(bcHf) * 2.5f;
                        net.Command(new JObject { ["c"] = "move", ["units"] = new JArray(bcTank), ["point"] = new JObject { ["x"] = session.World.Grid.BaseX(bcMx), ["z"] = bcMz } }, r => Debug.Log("FB-SHOTS bodycam move: " + r));
                        yield return BcSequence("tank_hull", 16);
                    }
                    ToggleBodyCam(-1);
                    yield return Wait(.6f);
                }
                // bodycam2 controls (2026-12-23, user: mouse look, WASD, overlays hidden in first person; and the rebuilt
                // scout buggy). The buggy in the command view and from its gunner's eye; the strategy overlays around a
                // selected squad with its order line before, inside and after the view; the mouse look on the rifleman,
                // the tank, the buggy and the drone (bodyCam.Look, as the mouse does); and WASD driving the buggy and the
                // rifle squad (bcSimDrive stands in for the keys), its position logged before and after
                int bcBuggy = 0, bcDrone = 0;
                for (int i = 0; i < vehIds.Length; i++) if (vehTypes != null && i < vehTypes.Count && (string)vehTypes[i] == "scout_buggy") bcBuggy = vehIds[i];
                for (int i = 0; i < airIds.Length; i++) if (airTypes != null && i < airTypes.Count && (string)airTypes[i] == "recon_drone") bcDrone = airIds[i];
                float bcFace = fbStage?["yaw"] != null ? (float)fbStage["yaw"] : 0f;
                float bcFront = YawAlong(-Mathf.Sin(bcFace), -Mathf.Cos(bcFace));
                string BcPos(int id) => units.TryGetPosition(session.Units, id, out var q) ? q.x.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) + "," + q.y.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) : "?";
                if (bcBuggy > 0 && UnitAt(bcBuggy) is Vector3 bcBp)
                {
                    for (int v = 0; v < 3; v++)
                    {
                        string tag = v == 0 ? "front" : v == 1 ? "side" : "rear";
                        float vy = v == 0 ? bcFront - 40f : v == 1 ? bcFront - 90f : bcFront + 140f, vp = v == 0 ? 20f : v == 1 ? 9f : 26f, vd = v == 1 ? .88f : .8f;
                        AimAt(bcBp, .07f, vd, vy, vp); yield return Wait(.3f); AimAt(bcBp, .07f, vd, vy, vp);
                        yield return Shot("bodycam_buggy_view_" + tag);
                    }
                    AimAt(bcBp, .05f, 4.5f, bcFront - 30f, 34f); yield return Wait(.3f); AimAt(bcBp, .05f, 4.5f, bcFront - 30f, 34f);
                    yield return Shot("bodycam_buggy_view_tactical");
                }
                if (bcRifle > 0 && bcBuggy > 0 && UnitAt(bcBuggy) is Vector3 bcOp)
                {
                    units.Selected.Clear(); units.Selected.Add(bcRifle); units.Selected.Add(bcBuggy);
                    if (units.TryGetPosition(session.Units, bcRifle, out var bcRq))
                        net.Command(new JObject { ["c"] = "move", ["units"] = new JArray(bcRifle), ["point"] = new JObject { ["x"] = session.World.Grid.BaseX(bcRq.x + 1.4f), ["z"] = bcRq.y - 1.4f } }, r => { });
                    AimAt(bcOp, .05f, 2.6f, bcFront - 30f, 30f); yield return Settle(.8f); AimAt(bcOp, .05f, 2.6f, bcFront - 30f, 30f);
                    yield return WindowShot("bodycam_overlay_before");
                    if (EnterBodyCam(bcBuggy))
                    {
                        yield return Wait(1.6f);
                        yield return WindowShot("bodycam_overlay_in");
                        Debug.Log("FB-SHOTS bodycam overlays hidden " + UnitRenderer.HideOverlays + " keys " + SE.Runtime.Input.InputFacade.BodyCamKeys + " cursor " + Cursor.lockState);
                        ToggleBodyCam(-1);
                        yield return Wait(.8f);
                    }
                    AimAt(bcOp, .05f, 2.6f, bcFront - 30f, 30f); yield return Settle(.5f); AimAt(bcOp, .05f, 2.6f, bcFront - 30f, 30f);
                    yield return WindowShot("bodycam_overlay_after");
                    Debug.Log("FB-SHOTS bodycam overlays after " + UnitRenderer.HideOverlays + " keys " + SE.Runtime.Input.InputFacade.BodyCamKeys + " cursor " + Cursor.lockState);
                    units.Selected.Clear();
                }
                IEnumerator BcLook(string tag, int id, float yawA, float pitchA, float yawB, float pitchB)
                {
                    if (id <= 0 || !EnterBodyCam(id)) yield break;
                    yield return Wait(1.2f);
                    yield return Shot("bodycam_look_" + tag + "_0");
                    for (int k = 1; k <= 2; k++)
                    {
                        float ty = k == 1 ? yawA : yawB, tp = k == 1 ? pitchA : pitchB;
                        // the mouse moving for a third of a second, as a hand would
                        for (int m = 0; m < 10; m++) { bodyCam.Look((ty - bodyCam.LookYaw) * .3f, (tp - bodyCam.LookPitch) * .3f); yield return Wait(.035f); }
                        yield return Wait(.15f);
                        yield return Shot("bodycam_look_" + tag + "_" + k);
                        Debug.Log("FB-SHOTS bodycam look " + tag + "_" + k + " yaw " + bodyCam.LookYaw.ToString("F0") + " pitch " + bodyCam.LookPitch.ToString("F0") + " body " + (units.PovBodyTurn * Mathf.Rad2Deg).ToString("F0"));
                    }
                    yield return Wait(3.2f);   // let go: it settles back to the mount
                    yield return Shot("bodycam_look_" + tag + "_settled");
                    Debug.Log("FB-SHOTS bodycam look " + tag + " settled yaw " + bodyCam.LookYaw.ToString("F1"));
                    ToggleBodyCam(-1);
                    yield return Wait(.6f);
                }
                yield return BcLook("rifle", bcRifle, 30f, -12f, 110f, 0f);
                yield return BcLook("tank", bcTank, -75f, 0f, 150f, -8f);
                yield return BcLook("buggy", bcBuggy, -120f, 5f, 90f, -10f);
                yield return BcLook("drone", bcDrone, 120f, 25f, -60f, -15f);
                IEnumerator BcDrive(string tag, int id, Vector2[] keys, int[] frames)
                {
                    if (id <= 0 || !EnterBodyCam(id)) yield break;
                    yield return Wait(1.2f);
                    Debug.Log("FB-SHOTS bodycam drive " + tag + " from " + BcPos(id) + " can " + bodyCam.CanDrive);
                    int n = 0;
                    for (int s = 0; s < keys.Length; s++)
                    {
                        bcSimDrive = keys[s];
                        for (int k = 0; k < frames[s]; k++) { yield return Wait(.35f); yield return Shot("bodycam_drive_" + tag + "_" + (n++).ToString("00")); }
                        Debug.Log("FB-SHOTS bodycam drive " + tag + " keys " + keys[s] + " at " + BcPos(id) + " speed " + units.Pov.Speed.ToString("F3") + " reply '" + bcDriveReply + "' clear " + bcDriveClear.ToString("F3"));
                    }
                    bcSimDrive = Vector2.zero;
                    yield return Wait(2f);
                    Debug.Log("FB-SHOTS bodycam drive " + tag + " released at " + BcPos(id) + " speed " + units.Pov.Speed.ToString("F3"));
                    yield return Wait(1f);
                    Debug.Log("FB-SHOTS bodycam drive " + tag + " stopped at " + BcPos(id) + " speed " + units.Pov.Speed.ToString("F3"));
                    ToggleBodyCam(-1);
                    yield return Wait(.6f);
                }
                yield return BcDrive("buggy", bcBuggy, new[] { new Vector2(0f, 1f), new Vector2(-1f, 1f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -1f) }, new[] { 3, 3, 2, 4, 3 });   // short legs: the field past the row has ruins (a buggy driven into one stops there) and a long left turn swings it back into the parked row
                yield return BcDrive("rifle", bcRifle, new[] { new Vector2(0f, 1f), new Vector2(1f, 0f) }, new[] { 5, 4 });
                rts.PitchOverride = -1f;
            }
            // fb/deaths (2026-12-24): men falling through the body cam and the field after the fight ('fbveh' staging; only when
            // asked for by name, -fb-only deaths). Our rifle squad on the enemy squad 1.7 ahead, seen through the body cam of one of the
            // enemy men turned toward his mates: ten frames .1 s apart from each new body (deaths_cam_NN); then the tank's shells finish the squad and the bodies are framed close, at tactical, battle,
            // operational, far and strategic zoom (deaths_field_*)
            if (RunOf("deaths") == battleKey && only.Contains(",deaths,"))
            {
                int[] dScale = Ids("scale"), dVeh = Ids("veh");
                var dTypes = fbStage?["vehTypes"] as JArray;
                int dRifle = dScale.Length > 0 ? dScale[0] : 0, dFoe = fbStage?["rifleTarget"] != null ? (int)fbStage["rifleTarget"] : 0, dTank = 0;
                for (int i = 0; i < dVeh.Length; i++) if (dTypes != null && i < dTypes.Count && (string)dTypes[i] == "tank") dTank = dVeh[i];
                float dFace = fbStage?["yaw"] != null ? (float)fbStage["yaw"] : 0f;
                float dFront = YawAlong(-Mathf.Sin(dFace), -Mathf.Cos(dFace));
                yield return Settle(2f);
                var foeAt = dFoe > 0 ? UnitAt(dFoe) : null;
                void Engage(int who, int foe, string stance)
                {
                    if (who <= 0) return;
                    net.Command(new JObject { ["c"] = "stance", ["units"] = new JArray(who), ["stance"] = stance }, r => { });
                    if (stance == "aggressive") net.Command(new JObject { ["c"] = "attack", ["units"] = new JArray(who), ["target"] = foe }, r => Debug.Log("FB-SHOTS deaths attack " + who + ": " + r));
                    else net.Command(new JObject { ["c"] = "hold", ["units"] = new JArray(who) }, r => { });
                }
                if (dRifle > 0 && dFoe > 0 && EnterBodyCam(dFoe))
                {
                    Engage(dRifle, dFoe, "aggressive");
                    bodyCam.Look(95f, 6f);
                    int seen = units.CasualtyCount, bursts = 0, frame = 0;
                    for (float waited = 0; waited < 30f && bursts < 3 && UnitAt(dFoe).HasValue; )
                    {
                        bodyCam.Look(0f, 0f);   // keep the turned look
                        if (units.CasualtyCount > seen)
                        {
                            seen = units.CasualtyCount; bursts++;
                            for (int k = 0; k < 10; k++) { yield return Shot("deaths_cam_" + (frame++).ToString("00")); yield return Wait(.1f); waited += .15f; }
                            Debug.Log("FB-SHOTS deaths cam burst " + bursts + " bodies " + units.CasualtyCount + " fps " + waitFps.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                        }
                        else { yield return Wait(.1f); waited += .1f; }
                        foeAt = UnitAt(dFoe) ?? foeAt;
                    }
                    ToggleBodyCam(-1);
                    yield return Wait(.6f);
                }
                Engage(dRifle, dFoe, "aggressive"); Engage(dTank, dFoe, "aggressive");
                // the rest fall seen close from beside the squad (deaths_close_NN, ten frames .1 s apart from each new body)
                {
                    int seen = units.CasualtyCount, frame = 0, bursts = 0;
                    for (float waited = 0; waited < 40f && dFoe > 0 && UnitAt(dFoe).HasValue; )
                    {
                        foeAt = UnitAt(dFoe) ?? foeAt;
                        if (foeAt.HasValue) AimAt(foeAt.Value, .03f, .5f, dFront + 60f, 14f);
                        if (units.CasualtyCount > seen && bursts < 4)
                        {
                            seen = units.CasualtyCount; bursts++;
                            for (int k = 0; k < 10; k++) { yield return Shot("deaths_close_" + (frame++).ToString("00")); yield return Wait(.1f); waited += .15f; }
                        }
                        else { yield return Wait(.1f); waited += .1f; }
                    }
                }
                Engage(dRifle, dFoe, "holdFire"); Engage(dTank, dFoe, "holdFire");
                yield return Wait(4f);
                Debug.Log("FB-SHOTS deaths bodies " + units.CasualtyCount + " foe " + (dFoe > 0 && UnitAt(dFoe).HasValue ? "alive" : "down"));
                if (foeAt.HasValue)
                {
                    float[] dd = { .9f, 3f, 8f, 20f, 36f, 60f }, dp = { 24f, 34f, 42f, 52f, 58f, 62f };
                    string[] dt = { "close", "tactical", "battle", "operational", "far", "strategic" };
                    for (int v = 0; v < dd.Length; v++)
                    {
                        AimAt(foeAt.Value, .03f, dd[v], dFront - 30f, dp[v]);
                        yield return Settle(1f);
                        AimAt(foeAt.Value, .03f, dd[v], dFront - 30f, dp[v]);
                        yield return Shot("deaths_field_" + dt[v]);
                        Debug.Log("FB-SHOTS deaths field " + dt[v] + " fps " + waitFps.ToString("F1", System.Globalization.CultureInfo.InvariantCulture));
                    }
                }
                rts.PitchOverride = -1f;
            }
            // explosions lane (2026-12-22): every kind of blast framed mid-explosion, and a timed barrage (GameBootstrap.ExplosionShots.cs);
            // only when asked for by name (-fb-only explosions), so a full run keeps its length
            if (battleKey == "fbshots" && only.Contains(",explosions,")) yield return ExplosionShots(field, Cam, Wait, Shot);

            // base kit (2026-12-30): every facility close, front, back and damaged (GameBootstrap.FacilityShots.cs)
            if (battleKey == "fbart" && only.Contains(",faclook,")) yield return FacilityLookShots(Cam, Shot, Settle);
            if (battleKey == "fbwalls" && only.Contains(",walllook,")) yield return WallLookShots(Cam, Shot, Settle);   // GameBootstrap.WallShots.cs
            if (battleKey == "fbart" && only.Contains(",silolaunch,")) yield return SiloLaunchShots(Cam, Shot, Settle);   // the silo's doors and a launch (GameBootstrap.SiloShots.cs)

            // artaudit (2026-12-23): the art audit's line-up ('fbart' staging, devFeedbackScenario.js stageArt; tools/fb-shots.mjs
            // --scenario=art). Your base at three zooms and low, each ring facility close and low, each field structure close, the
            // structure line, each infantry type close and the row, the nearest neutral settlements and point sites, a road
            // bridge and a plain road, the aircraft followed, then the frame time over the base at three zooms. Names art_<what>.
            if (Want("art"))
            {
                var wm = session.World;
                var home = P(fbStage?["home"]);
                var mid = P(fbStage?["field"]);
                float face = fbStage?["yaw"] != null ? (float)fbStage["yaw"] : 0f;
                float front = YawAlong(Mathf.Sin(face), Mathf.Cos(face));
                IEnumerator View(string name, Vector3 at, float d, float yaw, float pitch = -1f, float settle = 2f)
                {
                    Cam(at, d, yaw, pitch); yield return Settle(settle); Cam(at, d, yaw, pitch); yield return Shot("art_" + name);
                }
                yield return Settle(3f);
                yield return View("base_close", home, 3.2f, 35f, 36f, 3f);
                yield return View("base_low", home, 2.2f, 125f, 15f);
                yield return View("base_tactical", home, 7f, 35f);
                yield return View("base_operational", home, 16f, 35f);
                if (fbStage?["facilities"] is JArray facs)
                    foreach (var fj in facs)
                    {
                        var fp = P(fj); string type = (string)fj["type"] ?? "facility";
                        float toward = YawAlong(g.DxWrap(fp.x, home.x), home.z - fp.z);
                        yield return View("fac_" + type, fp, 1.5f, toward + 200f, 32f, 1.2f);
                        yield return View("fac_" + type + "_low", fp, 1.1f, toward + 150f, 14f, .6f);
                    }
                if (fbStage?["fieldworks"] is JArray works)
                {
                    foreach (var wj in works) yield return View("field_" + ((string)wj["type"] ?? "structure"), P(wj), .9f, front - 35f, 26f, .8f);
                    yield return View("field_line", mid, 5f, front - 20f, 30f);
                }
                // fb/nooutpost (2026-12-24): the Field Repair in the Outpost's place: two damaged vehicles mending in front of it
                // (art_fieldrepair_close / _later / _tactical), then the build wheel with its segment hovered (art_fieldrepair_wheel)
                if (fbStage?["fieldRepair"] is JObject frj)
                {
                    var fr = P(frj);
                    yield return View("fieldrepair_close", fr, 1.5f, front - 25f, 24f, 1f);
                    yield return View("fieldrepair_later", fr, 1.5f, front - 25f, 24f, 8f);
                    yield return View("fieldrepair_tactical", fr, 4f, front - 25f, 34f, .5f);
                    if (hud != null)
                    {
                        Cam(fr, 4f, front - 25f, 34f);
                        hud.OpenBuildWheel(); yield return Wait(.6f);
                        hud.FbHover("build:repair_point"); yield return Wait(.8f);
                        yield return WindowShot("art_fieldrepair_wheel");
                        hud.FbClose(); yield return Wait(.3f);
                    }
                }
                // fb/aitrench (2026-12-24): another side's rifle squads in the trench line its AI code posted them to, facing
                // your squads (art_aitrench_close / _low / _tactical, and art_aitrench_squad on one of them)
                if (fbStage?["aiTrench"] is JObject atj)
                {
                    var tp = P(atj);
                    float ty = atj["yaw"] != null ? (float)atj["yaw"] : 0f;
                    float tFront = YawAlong(Mathf.Sin(ty), Mathf.Cos(ty));
                    yield return View("aitrench_close", tp, 1.6f, tFront + 150f, 28f, 1.5f);
                    yield return View("aitrench_low", tp, 1.1f, tFront + 200f, 14f, .6f);
                    yield return View("aitrench_tactical", tp, 4.5f, tFront + 160f, 36f, .6f);
                    if (atj["units"] is JArray tus && tus.Count > 0)
                    {
                        var sq = UnitAt((int)tus[tus.Count / 2]);
                        if (sq.HasValue) { AimAt(sq.Value, .03f, .7f, tFront + 160f, 20f); yield return Wait(.4f); AimAt(sq.Value, .03f, .7f, tFront + 160f, 20f); yield return Shot("art_aitrench_squad"); }
                    }
                }
                int[] infIds = Ids("inf"), airIds = Ids("air");
                var infTypes = fbStage?["infTypes"] as JArray; var airTypes = fbStage?["airTypes"] as JArray;
                for (int i = 0; i < infIds.Length; i++)
                {
                    var p = UnitAt(infIds[i]); if (!p.HasValue) continue;
                    string type = infTypes != null && i < infTypes.Count ? (string)infTypes[i] : "u" + i;
                    float d = type == "tank" ? 1.1f : .6f;
                    AimAt(p.Value, .03f, d, front - 40f, 18f); yield return Wait(.3f);
                    AimAt(p.Value, .03f, d, front - 40f, 18f); yield return Shot("art_inf_" + type);
                }
                if (infIds.Length > 0 && UnitAt(infIds[infIds.Length / 2]).HasValue)
                {
                    var c = UnitAt(infIds[infIds.Length / 2]).Value;
                    AimAt(c, .03f, 2.6f, front - 30f, 24f); yield return Settle(.5f); yield return Shot("art_inf_row");
                    AimAt(c, .03f, 7f, front - 30f, 40f); yield return Settle(.5f); yield return Shot("art_inf_row_tactical");
                }
                if (fbStage?["cities"] is JArray cities)
                {
                    int n = 0;
                    foreach (var cj in cities)
                    {
                        var c = P(cj); string id = $"city{n++}_{(string)cj["kind"] ?? "city"}";
                        float toward = YawAlong(g.DxWrap(c.x, home.x), home.z - c.z);
                        yield return View(id + "_close", c, 2.6f, toward + 200f, 34f, 2.5f);
                        yield return View(id + "_low", c, 1.6f, toward + 160f, 15f);
                        yield return View(id + "_tactical", c, 6.5f, toward + 210f);
                    }
                }
                if (fbStage?["points"] is JArray points)
                    foreach (var pj in points)
                    {
                        var pp = P(pj); string kind = (string)pj["kind"] ?? "site";
                        yield return View("point_" + kind + "_close", pp, 1.8f, 30f, 30f, 2.5f);
                        yield return View("point_" + kind + "_tactical", pp, 5.5f, 30f);
                    }
                if (fbStage?["second"] is JObject sj) yield return View("base2_close", P(sj), 3.2f, 35f, 36f, 2.5f);
                // a road bridge (a road over a river hex) and a plain road away from the base, the nearest to home within reach
                float HomeD2(int t) { float dx = g.DxWrap(home.x, g.CenterX(t)), dz = g.CenterZ(t) - home.z; return dx * dx + dz * dz; }
                int NearestTile(System.Func<int, bool> ok, float reach)
                {
                    int best = -1; float bestD = reach * reach;
                    for (int t = 0; t < g.N; t++)
                    {
                        if (wm.Known[t] == 0 || !ok(t)) continue;
                        float dd = HomeD2(t);
                        if (dd < bestD) { bestD = dd; best = t; }
                    }
                    return best;
                }
                int bt = NearestTile(t => wm.IsRiver(t) && wm.Road[t] != 0, 70f);
                if (bt >= 0)
                {
                    yield return View("bridge_close", TileAt(bt), 2.2f, 30f, 30f, 2.5f);
                    yield return View("bridge_low", TileAt(bt), 1.4f, 120f, 14f);
                    yield return View("bridge_tactical", TileAt(bt), 6f, 30f);
                }
                else Debug.Log("FB-SHOTS art: no bridge");
                int rd = NearestTile(t => !wm.IsRiver(t) && !wm.IsSea(t) && wm.Road[t] != 0 && HomeD2(t) > 25f, 40f);
                if (rd >= 0) yield return View("road_close", TileAt(rd), 1.8f, 60f, 32f, 2.5f);
                rts.PitchOverride = -1f;
                for (int i = 0; i < airIds.Length; i++)
                {
                    string type = airTypes != null && i < airTypes.Count ? (string)airTypes[i] : "a" + i;
                    float d = type == "recon_drone" || type == "oneway_drone" ? 1.4f : type == "helicopter" ? 2.2f : 3.6f;
                    yield return FollowAir("art_air_" + type, new[] { airIds[i] }, 2, d, d * 1.4f, 30f, 44f);
                }
                rts.PitchOverride = -1f;
                foreach (var (zoomName, d) in new[] { ("tactical", 7f), ("operational", 16f), ("strategic", 60f) })
                {
                    Cam(home, d, 35f); yield return Settle(1.5f);
                    yield return Wait(5f);
                    Debug.Log($"FB-SHOTS perf art {zoomName}: {waitFps:0.0} fps, {1000f / Mathf.Max(.1f, waitFps):0.00} ms/frame");
                }
            }

            Debug.Log("FB-SHOTS particles live " + fx.Live + " skipped " + fx.Skipped);   // GPU ring overflow over the whole run (wildfire, flamers, smoke)
            File.WriteAllText(Path.Combine(dir, "fb_done.txt"), "done");
            reviewCapturing = false;
            yield return Wait(1f);
            Application.Quit();
        }
    }
}
