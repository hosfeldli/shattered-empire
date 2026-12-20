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
    /// rivers, strategic, burnt, benchmire: the Mire heap and the Worm, HordeBench scenes, 2026-12-20; benchpile: the Mire piled against a building, a wall and trees), e.g. "-fb-only jet" to re-capture the Fighter Jet alone. tools/fb-shots.mjs runs it in
    /// one command (server, player, cleanup).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        bool fbShotsStarted;
        JObject fbStage;
        float fbHimarsLaunch = -1f;   // the realtime of the last HIMARS launch the client presented (the "launch" event)
        // shots2 (2026-12-20): the Mire run ('fbmire'): the last Worm event (rise / impact / erupt / swat / die) and Spore
        // Spire glob, as the client presented them (GameBootstrap.Horde.cs HordeEvents)
        float fbWormAt = -1f, fbGlobAt = -1f, fbGlobFlight;
        string fbWormType = "";
        Vector3 fbWormP, fbGlobFrom, fbGlobTo;

        void FbHordeEvent(CombatEvent e, float3 p)
        {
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
            if (battleKey != "fbshots" && battleKey != "fbmire") return false;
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
            bool Want(string group) => group.StartsWith("mire") == mireRun && (only == ",," || only.Contains("," + group + ","));
            float started = Time.realtimeSinceStartup;
            var g = session.World.Grid;
            rts.FollowTarget = null;
            rts.UserControl = false;
            reviewCapturing = true;
            UnitRenderer.CaptureHideRings = true;   // no team / stance rings under the subjects
            Debug.Log("FB-SHOTS staged: " + fbStage);
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            int[] Ids(string key) { var a = fbStage?[key] as JArray; var r = new int[a?.Count ?? 0]; for (int i = 0; i < r.Length; i++) r[i] = (int)a[i]; return r; }
            var field = P(fbStage?["field"]);
            var fire = fbStage?["fire"] is JObject ? P(fbStage["fire"]) : (Vector3?)null;
            int barracks = fbStage?["barracks"]?.Type == JTokenType.Integer ? (int)fbStage["barracks"] : -1;
            fbHimarsLaunch = -1f;
            int[] himars = Ids("himars"), warthog = Ids("warthog"), jet = Ids("jet"), flamers = Ids("flamers"), technical = Ids("technical");
            int himarsTarget = fbStage?["himarsTarget"]?.Type == JTokenType.Integer ? (int)fbStage["himarsTarget"] : -1;
            void Cam(Vector3 f, float d, float yaw, float pitch = -1f) { rts.PitchOverride = pitch; f.y = session.World.GroundHeight(f.x, f.z); rts.Focus = f; rts.Distance = rts.TargetDistance = d; rts.Yaw = yaw; rts.Apply(); }
            IEnumerator Wait(float s) { float until = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < until) yield return null; }
            IEnumerator Settle(float s) { yield return Wait(s); while (terrain.DirtyCount > 0) yield return null; }
            // the full window, interface included (the upgrade grid)
            IEnumerator WindowShot(string name) { yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png")); Debug.Log("FB-SHOTS " + name); yield return null; yield return null; }
            // the game camera alone, rendered now at the window size (at least 1600 wide)
            void Clean(string name)
            {
                int w = Mathf.Max(1600, Screen.width), h = Mathf.Max(900, Mathf.RoundToInt(w * Screen.height / (float)Mathf.Max(1, Screen.width)));
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.SetPixels32(RenderShot(w, h)); tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                Destroy(tex);
                Debug.Log("FB-SHOTS " + name + " (particles live " + fx.Live + ", skipped so far " + fx.Skipped + ")");
            }
            IEnumerator Shot(string name) { yield return null; Clean(name); yield return null; }
            Vector3? UnitAt(int id) => units.TryGetPosition(session.Units, id, out var xz) ? new Vector3(xz.x, 0, xz.y) : (Vector3?)null;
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

            // 0. the Mire and the Worm (mirevol lane, 2026-12-20): the HordeBench heap and worm scenes (a synthetic field at
            // the densities a real wave reaches, a Worm cycling its phases) on open land near the staged field, at three
            // zooms, a short series for the motion, the thin fringe, and the bench measurements (logged as FB-SHOTS perf)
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

            // 4. a close follow of a Warthog and a Fighter Jet
            if (Want("warthog")) yield return FollowAir("warthog", warthog, 6, 2.4f, 3.4f, 34f, 48f);
            // the jet lane (2026-12-19): a jet cruises at about 2.6, so a 2.2 camera sat below it; pitch 48, distance 4.2 to 6
            if (Want("jet")) yield return FollowAir("jet", jet, 6, 4.2f, 6f, 48f, 48f);
            // 4b. a flamethrower squad (after the air: the batteries launch at the start, the flamers take a while over the tanks) burning out the enemy pair (a volley every ~1.7 s: a quick series)
            if (Want("flamer") && flamers.Length > 0)
            {
                for (int k = 0; k < 10; k++)
                {
                    var p = UnitAt(flamers[k / 5 % flamers.Length]);
                    if (p.HasValue) Cam(p.Value + new Vector3(.5f, 0, 0), k % 2 == 0 ? 1.7f : 2.3f, 75f + (k % 5) * 10f, 26f);
                    yield return Wait(.45f);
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

            Debug.Log("FB-SHOTS particles live " + fx.Live + " skipped " + fx.Skipped);   // GPU ring overflow over the whole run (wildfire, flamers, smoke)
            File.WriteAllText(Path.Combine(dir, "fb_done.txt"), "done");
            reviewCapturing = false;
            yield return Wait(1f);
            Application.Quit();
        }
    }
}
