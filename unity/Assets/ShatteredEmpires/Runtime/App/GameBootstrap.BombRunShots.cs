using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/bombchevron (2026-12-29, user: "change the bombing run line to something more resembling the gradient chevrons for the
    /// tide attack lanes") captures (server staging server/sim/devBombRunScenario.js 'fbbombrun', on a Blight lane map;
    /// tools/fb-shots.mjs --scenario=bombrun [--map-id=...]). Two of your bombers on Strike orders, circling without bombing,
    /// their runs beside the Black Tide's gate lane for the first wave: one on flat ground running the same way as the lane,
    /// one on the steepest slope on the lane's other side. Each is selected and framed (bc_&lt;map&gt;_&lt;kind&gt;_&lt;zoom&gt;):
    /// close (3.2, the run alone), then combat (6), middle (14) and far (40, the game's default view) looking down the lane, so
    /// the Tide's lane and the bomb run stand side by side; the run seen from behind its line-up point (along); combat and far
    /// again by night; a third run along a shore when there is one (the beach sand: close and combat, day and night). With
    /// -look-biome boreal -look-season winter, the same on snow; -fb-bombrun-quick: stills only. An "FB-SHOTS bombrun relief" line per run (the drawn ground's height range under it). On the first
    /// map also real-speed clips (frames at 24 fps of game time, clip_&lt;name&gt;/, game time locked to the capture clock) and
    /// "FB-SHOTS bombrun fps &lt;zoom&gt;" lines (the flat run selected: chevrons against the old dashes, alternating 2.5 s each
    /// six times). Before frames: --perf-off=bombchevron.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator BombRunShots(string dir, Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            Debug.Log("FB-SHOTS bombrun staged " + fbStage + " (off: " + SE.Runtime.PerfFlags.DescribeOff() + ")");
            var w = session.World;
            string map = (string)fbStage?["map"] ?? "map";
            string tag = map == "hollow_vale" ? "hv" : map == "citadel_hill" ? "ch" : map.Length > 4 ? map.Substring(0, 4) : map;
            bool first = (map == "hollow_vale" || opts.Has("fb-bombrun-clips")) && !opts.Has("fb-bombrun-quick");   // quick: stills only
            var gateTok = fbStage?["gate"] as JObject;
            var gate = gateTok != null ? new Vector3((float)gateTok["x"], 0, (float)gateTok["z"]) : Vector3.zero;
            float gux = gateTok != null ? (float)gateTok["ux"] : 0f, guz = gateTok != null ? (float)gateTok["uz"] : 1f;
            float YawAlong(float dx, float dz) => Mathf.Atan2(dx, -dz) * Mathf.Rad2Deg;
            float laneYaw = YawAlong(gux, guz);   // looking down the lane, toward the gate
            yield return settle(5f);
            var runs = fbStage?["runs"] as JArray;
            if (runs == null || runs.Count == 0) { Debug.Log("FB-SHOTS bombrun: no runs staged"); yield break; }

            // the frame rate with the chevrons and with the old dashes (PerfFlags.OffBombChevron flipped in place), alternating,
            // so the A/B shares one process, view and load
            var fpsSum = new float[2];
            IEnumerator Fps(string zoom)
            {
                bool keep = SE.Runtime.PerfFlags.OffBombChevron;
                fpsSum[0] = fpsSum[1] = 0f;
                for (int k = 0; k < 12; k++)
                {
                    SE.Runtime.PerfFlags.OffBombChevron = (k & 1) == 1;
                    yield return null; yield return null;
                    int frames = 0; float st = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - st < 2.5f) { frames++; yield return null; }
                    fpsSum[k & 1] += frames / (Time.realtimeSinceStartup - st) / 6f;
                }
                SE.Runtime.PerfFlags.OffBombChevron = keep;
                Debug.Log($"FB-SHOTS bombrun fps {zoom}: chevrons {fpsSum[0]:0.0}, dashes {fpsSum[1]:0.0}");
            }
            // a real-speed clip: every frame of the game camera alone (no interface, 1280 x 720) saved while game time steps
            // 1/24 s a frame (the trailer's frame lock)
            IEnumerator Clip(string name, float seconds)
            {
                string cd = Path.Combine(dir, "clip_" + name);
                Directory.CreateDirectory(cd);
                const int Rate = 24, W = 1280, H = 720;
                int keep = Time.captureFramerate, n = Mathf.RoundToInt(seconds * Rate);
                Time.captureFramerate = Rate;
                yield return null; yield return null;   // the frame lock and any flag the A/B left are in effect
                var tex = new Texture2D(W, H, TextureFormat.RGB24, false);
                for (int k = 0; k < n; k++)
                {
                    tex.SetPixels32(RenderShot(W, H)); tex.Apply();
                    File.WriteAllBytes(Path.Combine(cd, $"f_{k:000}.jpg"), tex.EncodeToJPG(90));
                    yield return null;
                }
                Destroy(tex);
                Time.captureFramerate = keep;
                Debug.Log($"FB-SHOTS bombrun clip {name}: {n} frames, {Rate} fps of game time");
            }
            IEnumerator View(string name, Vector3 at, float d, float yaw, float pitch)
            {
                cam(at, d, yaw, pitch); yield return settle(.8f); cam(at, d, yaw, pitch);
                yield return shot(name);
            }

            bool measured = false;
            foreach (var run in runs)
            {
                int id = (int)run["id"];
                string kind = (string)run["kind"], pre = "bc_" + tag + "_" + kind;
                var aim = new Vector3((float)run["x"], 0, (float)run["z"]);
                float h = (float)run["h"], fx = Mathf.Sin(h), fz = Mathf.Cos(h);
                var fwd = new Vector3(fx, 0, fz);
                commander?.SelectUnits(new[] { id });
                // the plan reaches the client with the bomber's air array (heading and aim codes)
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 30f && !(session.Units.TryGet(id, out var u) && u.AirArea < 0 && u.AirUnit < -1)) yield return null;
                if (!(session.Units.TryGet(id, out var ur) && ur.AirArea < 0 && ur.AirUnit < -1)) { Debug.Log("FB-SHOTS bombrun: no plan for " + kind); continue; }
                // the drawn ground under the run: its height range along the centre line
                float lo = float.MaxValue, hi = float.MinValue, maxStep = 0f, prev = float.NaN;
                for (float s = -7f; s <= 4.8f; s += .25f)
                {
                    var p = aim + fwd * s;
                    float y = w.GroundHeight(p.x, p.z);
                    lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                    if (!float.IsNaN(prev)) maxStep = Mathf.Max(maxStep, Mathf.Abs(y - prev));
                    prev = y;
                }
                Debug.Log($"FB-SHOTS bombrun relief {tag} {kind}: ground {lo:0.000}..{hi:0.000} (range {hi - lo:0.000}, steepest {maxStep / .25f:0.00} per unit) server elev range {run["range"]}");
                var mid = aim + fwd * -1f;   // the run's middle (line-up 7 short of the aim, egress 4.8 past it)
                // side by side: halfway between the run's middle and the lane's axis beside it (on the drawn 10 units)
                float along = Mathf.Clamp(w.Grid.DxWrap(gate.x, mid.x) * gux + (mid.z - gate.z) * guz, -9f, -1f);
                var lanePt = gate + new Vector3(gux, 0, guz) * along;
                var both = lanePt + new Vector3(w.Grid.DxWrap(lanePt.x, mid.x), 0, mid.z - lanePt.z) * .5f;
                float side = YawAlong(fx, fz) + 55f;
                if (kind == "shore")
                {
                    // the run over the beach sand: close and combat on the run itself, by day and by night
                    yield return View(pre + "_close", aim, 3.2f, side, 40f);
                    yield return View(pre + "_combat", mid, 6f, side, 50f);
                    int keepShore = atmosphere.TimeOfDay;
                    atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                    yield return settle(1.5f);
                    yield return View(pre + "_combat_night", mid, 6f, side, 50f);
                    atmosphere.TimeOfDay = keepShore; atmosphere.GameplayMood();
                    yield return settle(1f);
                    commander?.ClearSelection();
                    continue;
                }
                yield return View(pre + "_close", aim, 3.2f, side, 40f);
                if (first && !measured) yield return Fps("close");
                yield return View(pre + "_combat", both, 6f, laneYaw, 50f);
                if (first && !measured) yield return Fps("combat");
                if (first) yield return Clip(tag + "_" + kind + "_combat", 4.8f);
                yield return View(pre + "_mid", both, 14f, laneYaw, 55f);
                if (first && !measured) yield return Fps("mid");
                yield return View(pre + "_far", both, 40f, laneYaw, -1f);
                if (first && !measured) yield return Fps("far");
                if (first && kind == "flat") yield return Clip(tag + "_flat_far", 4.8f);
                if (first) measured = true;
                // the run seen from behind its line-up point, down the run (the chevrons pointing away)
                yield return View(pre + "_along", mid, 6f, YawAlong(fx, fz), 34f);
                // by night: the same combat and far frames
                int keepTod = atmosphere.TimeOfDay;
                atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                yield return settle(1.5f);
                yield return View(pre + "_combat_night", both, 6f, laneYaw, 50f);
                yield return View(pre + "_far_night", both, 40f, laneYaw, -1f);
                atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                yield return settle(1f);
                commander?.ClearSelection();
            }
            rts.PitchOverride = -1f;
        }
    }
}
