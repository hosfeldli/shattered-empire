using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Feedback-pass staged screenshots (perf lane, 2026-12-19; inert unless launched with -fb-shots FOLDER). Starts a
    /// sandbox (seed 3 unless -seed is given) on a local server, stages the server's 'fbshots' scenario
    /// (server/sim/devFeedbackScenario.js: a barracks on your base, two of your missile batteries and two Warthogs on an
    /// enemy group, a burning forest) and frames, as PNGs of the full window (interface included):
    ///   base_grid       your barracks selected: the 4x4 upgrade grid in the selection panel
    ///   himars_N        the batteries deploying and firing (a series, one every 1.5 s)
    ///   warthog_N       a close follow of a Warthog
    ///   wildfire_N      the burning forest, close and wide, as it chars
    ///   rivers_far / rivers_strategic, density_operational / density_battle   the map itself
    /// then quits. Launch at 1920x1080 windowed for 1920-px shots.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        bool fbShotsStarted;
        JObject fbStage;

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

        IEnumerator FeedbackShots()
        {
            string dir = opts.Get("fb-shots");
            if (string.IsNullOrEmpty(dir) || dir == "1") dir = Path.Combine(Application.persistentDataPath, "fb-shots");
            Directory.CreateDirectory(dir);
            var g = session.World.Grid;
            rts.FollowTarget = null;
            rts.UserControl = false;
            Debug.Log("FB-SHOTS staged: " + fbStage);
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            int[] Ids(string key) { var a = fbStage?[key] as JArray; var r = new int[a?.Count ?? 0]; for (int i = 0; i < r.Length; i++) r[i] = (int)a[i]; return r; }
            var home = P(fbStage?["home"]); var field = P(fbStage?["field"]);
            var fire = fbStage?["fire"] is JObject ? P(fbStage["fire"]) : (Vector3?)null;
            int barracks = fbStage?["barracks"]?.Type == JTokenType.Integer ? (int)fbStage["barracks"] : -1;
            int[] himars = Ids("himars"), warthog = Ids("warthog"), jet = Ids("jet");
            void Cam(Vector3 f, float d, float yaw) { rts.Focus = f; rts.Distance = rts.TargetDistance = d; rts.Yaw = yaw; rts.Apply(); }
            // an aircraft flies alt above its ground point: put the focus where the line of sight through it meets the
            // ground, so it sits in the middle of the frame (map z is Unity -z)
            void AirCam(Vector3 ground, float alt, float d, float yaw)
            {
                Cam(ground, d, yaw);
                var fw = rts.Cam.transform.forward; float down = Mathf.Max(.2f, -fw.y), flat = new Vector2(fw.x, fw.z).magnitude;
                if (flat < 1e-3f) return;
                Cam(ground + new Vector3(fw.x / flat, 0, -fw.z / flat) * (alt * flat / down), d, yaw);
            }
            IEnumerator Wait(float s) { float until = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < until) yield return null; }
            IEnumerator Shot(string name) { yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png")); Debug.Log("FB-SHOTS " + name); yield return null; yield return null; }
            Vector3? UnitAt(int id) => units.TryGetPosition(session.Units, id, out var xz) ? new Vector3(xz.x, 0, xz.y) : (Vector3?)null;

            yield return Wait(4f);
            while (terrain.DirtyCount > 0) yield return null;

            // 1. the barracks' 4x4 upgrade grid on a base you own
            if (barracks >= 0 && session.Structures.Buildings.TryGetValue(barracks, out var b))
            {
                var at = b.HasPosition ? new Vector3(b.X, 0, b.Z) : new Vector3(g.CenterX(b.Tile), 0, g.CenterZ(b.Tile));
                commander.SelectProduction(new[] { barracks });
                Cam(at, 5f, -25f);
                yield return Wait(2.5f);
                yield return Shot("base_grid");
                commander.SelectProduction(System.Array.Empty<int>());
            }
            else Debug.Log("FB-SHOTS no barracks");

            // 2. the missile batteries deploying and firing
            if (himars.Length > 0)
            {
                for (int k = 0; k < 14; k++)
                {
                    var p = UnitAt(himars[0]);
                    if (p.HasValue) Cam(p.Value, 2.6f, -30f + k * 2f);
                    yield return Wait(1.5f);
                    yield return Shot("himars_" + k);
                }
            }

            // 3. a close follow of a Warthog
            if (warthog.Length > 0)
            {
                // the camera's follow only runs under user control: track the aircraft by hand instead, pulled back far
                // enough that a jet at its cruise height (~2.1) stays in frame, and swinging round it between shots
                int id = warthog[0];
                for (int k = 0; k < 6; k++)
                {
                    float until = Time.realtimeSinceStartup + 1.2f;
                    while (Time.realtimeSinceStartup < until)
                    {
                        var p = UnitAt(id);
                        if (p.HasValue) AirCam(p.Value, 2.1f, k < 3 ? 2.2f : 3.2f, 40f + k * 35f);
                        yield return null;
                    }
                    yield return Shot("warthog_" + k);
                }
            }

            // 3b. a close look at the Fighter Jet (air-wing lane)
            if (jet.Length > 0)
            {
                int id = jet[0];
                for (int k = 0; k < 4; k++)
                {
                    float until = Time.realtimeSinceStartup + 1.2f;
                    while (Time.realtimeSinceStartup < until)
                    {
                        var p = UnitAt(id);
                        if (p.HasValue) AirCam(p.Value, 2.1f, k < 2 ? 2.2f : 3.2f, 20f + k * 60f);
                        yield return null;
                    }
                    yield return Shot("jet_" + k);
                }
            }

            // 4. the wildfire, as it chars
            if (fire.HasValue)
            {
                for (int k = 0; k < 4; k++)
                {
                    Cam(fire.Value, k % 2 == 0 ? 4.5f : 9f, -20f);
                    yield return Wait(k == 0 ? 2f : 6f);
                    yield return Shot("wildfire_" + k);
                }
            }

            // 5. the map: far rivers, and the new density and shrubs
            Vector3? river = null; float nearest = float.MaxValue;
            for (int tile = 0; tile < g.N; tile++)
            {
                if (!session.World.IsRiver(tile)) continue;
                float dx = g.DxWrap(home.x, g.CenterX(tile)), dz = g.CenterZ(tile) - home.z, dd = dx * dx + dz * dz;
                if (dd < nearest) { nearest = dd; river = new Vector3(g.CenterX(tile), 0, g.CenterZ(tile)); }
            }
            var mid = river ?? new Vector3(g.CenterX(g.N / 2), 0, g.CenterZ(g.N / 2));
            Cam(mid, 90f, 0f); yield return Wait(4f); while (terrain.DirtyCount > 0) yield return null; yield return Shot("rivers_far");
            Cam(mid, 160f, 0f); yield return Wait(4f); while (terrain.DirtyCount > 0) yield return null; yield return Shot("rivers_strategic");
            var wood = home + (field - home) * -.8f;
            Cam(wood, 16f, 30f); yield return Wait(3f); while (terrain.DirtyCount > 0) yield return null; yield return Shot("density_operational");
            Cam(wood, 6f, 30f); yield return Wait(3f); while (terrain.DirtyCount > 0) yield return null; yield return Shot("density_battle");
            if (fire.HasValue) { Cam(fire.Value, 6f, 160f); yield return Wait(2f); yield return Shot("wildfire_late"); }

            File.WriteAllText(Path.Combine(dir, "fb_done.txt"), "done");
            yield return Wait(1f);
            Application.Quit();
        }
    }
}
