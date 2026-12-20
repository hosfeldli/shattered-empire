using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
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
    /// rivers, strategic, burnt, mirevol: the Mire heap and the Worm, HordeBench scenes, 2026-12-20), e.g. "-fb-only jet" to re-capture the Fighter Jet alone. tools/fb-shots.mjs runs it in
    /// one command (server, player, cleanup).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        bool fbShotsStarted;
        JObject fbStage;
        float fbHimarsLaunch = -1f;   // the realtime of the last HIMARS launch the client presented (the "launch" event)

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
            if (battleKey != "fbshots") return false;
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
            bool Want(string group) => only == ",," || only.Contains("," + group + ",");
            float started = Time.realtimeSinceStartup;
            var g = session.World.Grid;
            rts.FollowTarget = null;
            rts.UserControl = false;
            reviewCapturing = true;
            Debug.Log("FB-SHOTS staged: " + fbStage);
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            int[] Ids(string key) { var a = fbStage?[key] as JArray; var r = new int[a?.Count ?? 0]; for (int i = 0; i < r.Length; i++) r[i] = (int)a[i]; return r; }
            var field = P(fbStage?["field"]);
            var fire = fbStage?["fire"] is JObject ? P(fbStage["fire"]) : (Vector3?)null;
            int barracks = fbStage?["barracks"]?.Type == JTokenType.Integer ? (int)fbStage["barracks"] : -1;
            fbHimarsLaunch = -1f;
            int[] himars = Ids("himars"), warthog = Ids("warthog"), jet = Ids("jet"), flamers = Ids("flamers");
            void Cam(Vector3 f, float d, float yaw, float pitch = -1f) { rts.PitchOverride = pitch; rts.Focus = f; rts.Distance = rts.TargetDistance = d; rts.Yaw = yaw; rts.Apply(); }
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
            if (Want("mirevol"))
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
                int k = 0;
                float giveUp = Time.realtimeSinceStartup + 75f;
                while (k < 16 && Time.realtimeSinceStartup < giveUp)
                {
                    float seen = fbHimarsLaunch, yaw = -30f + (k / 4) * 90f;
                    while (fbHimarsLaunch == seen && Time.realtimeSinceStartup < giveUp)
                    {
                        var p = UnitAt(himars[(k / 4) % himars.Length]) ?? UnitAt(himars[0]);
                        if (p.HasValue) Cam(p.Value, 1.9f, yaw, 34f);
                        yield return null;
                    }
                    if (fbHimarsLaunch == seen) break;
                    for (int s = 0; s < 4 && k < 16; s++) { yield return Wait(s == 0 ? .1f : .22f); Clean("himars_" + k++); }
                }
                if (k == 0) Debug.Log("FB-SHOTS no himars launch");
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
