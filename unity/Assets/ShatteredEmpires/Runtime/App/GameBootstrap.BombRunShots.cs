using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/bombchevron (2026-12-29, user: "change the bombing run line to something more resembling the gradient chevrons for the
    /// tide attack lanes") captures (server staging server/sim/devBombRunScenario.js 'fbbombrun', on a Blight lane map;
    /// tools/fb-shots.mjs --scenario=bombrun). Two of your bombers on Strike orders, circling without bombing: one with its
    /// run on flat ground beside the Black Tide's gate lane for the first wave (running the same way), one over the steepest
    /// slope near the gate. Each is selected and its planned run framed at close, mid, far and wide (game default) zoom
    /// (bc_&lt;kind&gt;_&lt;zoom&gt;), the far and wide frames taking in the gate lane; the gate lane alone (bc_gate_close / _mid);
    /// the flat run by night; an "FB-SHOTS bombrun relief" line per run (the drawn ground's height range under it) and
    /// "FB-SHOTS bombrun fps &lt;zoom&gt;" lines (the flat run selected: chevrons against the old dashes, 3 s each, alternating twice). Before frames: --perf-off=bombchevron.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator BombRunShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            Debug.Log("FB-SHOTS bombrun staged " + fbStage + " (off: " + SE.Runtime.PerfFlags.DescribeOff() + ")");
            var w = session.World;
            var gateTok = fbStage?["gate"] as JObject;
            var gate = gateTok != null ? new Vector3((float)gateTok["x"], 0, (float)gateTok["z"]) : Vector3.zero;
            float gux = gateTok != null ? (float)gateTok["ux"] : 0f, guz = gateTok != null ? (float)gateTok["uz"] : 1f;
            var laneMid = gate - new Vector3(gux, 0, guz) * 5f;   // the middle of the drawn gate lane (its last 10 units)
            float YawAlong(float dx, float dz) => Mathf.Atan2(dx, -dz) * Mathf.Rad2Deg;
            float laneYaw = YawAlong(gux, guz);
            yield return settle(5f);
            var runs = fbStage?["runs"] as JArray;
            if (runs == null || runs.Count == 0) { Debug.Log("FB-SHOTS bombrun: no runs staged"); yield break; }
            // the frame rate with the chevrons and with the old dashes (PerfFlags.OffBombChevron flipped in place), alternating
            // 3 s each twice over, so the A/B shares one process, view and load
            var fpsSum = new float[2];
            IEnumerator Fps(string zoom)
            {
                bool keep = SE.Runtime.PerfFlags.OffBombChevron;
                fpsSum[0] = fpsSum[1] = 0f;
                for (int k = 0; k < 4; k++)
                {
                    SE.Runtime.PerfFlags.OffBombChevron = (k & 1) == 1;
                    yield return null; yield return null;
                    int frames = 0; float st = Time.realtimeSinceStartup;
                    while (Time.realtimeSinceStartup - st < 3f) { frames++; yield return null; }
                    fpsSum[k & 1] += frames / (Time.realtimeSinceStartup - st) * .5f;
                }
                SE.Runtime.PerfFlags.OffBombChevron = keep;
                Debug.Log($"FB-SHOTS bombrun fps {zoom}: chevrons {fpsSum[0]:0.0}, dashes {fpsSum[1]:0.0}");
            }
            bool measured = false;
            foreach (var run in runs)
            {
                int id = (int)run["id"];
                string kind = (string)run["kind"];
                var aim = new Vector3((float)run["x"], 0, (float)run["z"]);
                float h = (float)run["h"], fx = Mathf.Sin(h), fz = Mathf.Cos(h);
                var fwd = new Vector3(fx, 0, fz);
                commander?.SelectUnits(new[] { id });
                // the plan reaches the client with the bomber's air array (heading and aim codes)
                float t0 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t0 < 30f && !(session.Units.TryGet(id, out var u) && u.AirArea < 0 && u.AirUnit < -1)) yield return null;
                if (!(session.Units.TryGet(id, out var ur) && ur.AirArea < 0 && ur.AirUnit < -1)) { Debug.Log("FB-SHOTS bombrun: no plan for " + kind); continue; }
                // the drawn ground under the run: its height range along the centre line and across the stick's band
                float lo = float.MaxValue, hi = float.MinValue, maxStep = 0f, prev = float.NaN;
                for (float s = -7f; s <= 4.8f; s += .25f)
                {
                    var p = aim + fwd * s;
                    float y = w.GroundHeight(p.x, p.z);
                    lo = Mathf.Min(lo, y); hi = Mathf.Max(hi, y);
                    if (!float.IsNaN(prev)) maxStep = Mathf.Max(maxStep, Mathf.Abs(y - prev));
                    prev = y;
                }
                Debug.Log($"FB-SHOTS bombrun relief {kind}: ground {lo:0.000}..{hi:0.000} (range {hi - lo:0.000}, steepest {maxStep / .25f:0.00} per unit) server elev range {run["range"]}");
                var mid = aim + fwd * -1f;   // the run's middle (line-up 7 short of the aim, egress 4.8 past it)
                float side = YawAlong(fx, fz) + 55f;
                // between the run and the gate lane, for the frames that take in both
                var apart = new Vector3(w.Grid.DxWrap(laneMid.x, mid.x), 0, mid.z - laneMid.z);
                var both = laneMid + apart * .5f;
                float sep = apart.magnitude;
                cam(aim, 3.2f, side, 40f); yield return settle(1.5f); cam(aim, 3.2f, side, 40f);
                yield return shot("bc_" + kind + "_close");
                if (!measured) yield return Fps("close");
                cam(mid, 8f, side, 50f); yield return settle(.8f); cam(mid, 8f, side, 50f);
                yield return shot("bc_" + kind + "_mid");
                if (!measured) yield return Fps("mid");
                cam(kind == "flat" ? both : mid, Mathf.Max(18f, sep * 1.6f), side, 55f); yield return settle(.8f); cam(kind == "flat" ? both : mid, Mathf.Max(18f, sep * 1.6f), side, 55f);
                yield return shot("bc_" + kind + "_far");
                if (!measured) yield return Fps("far");
                cam(both, 40f, side, -1f); yield return settle(.8f); cam(both, 40f, side, -1f);
                yield return shot("bc_" + kind + "_wide");
                if (!measured) yield return Fps("wide");
                measured = true;
                // the run seen from behind the line-up point, down the run (the chevrons pointing away)
                cam(mid, 6f, YawAlong(fx, fz), 34f); yield return settle(.5f); cam(mid, 6f, YawAlong(fx, fz), 34f);
                yield return shot("bc_" + kind + "_along");
                if (kind == "flat")
                {
                    int keepTod = atmosphere.TimeOfDay;
                    atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                    cam(mid, 8f, side, 50f); yield return settle(2f); cam(mid, 8f, side, 50f);
                    yield return shot("bc_flat_mid_night");
                    atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                    yield return settle(1f);
                }
                commander?.ClearSelection();
            }
            // the gate lane alone at the same close and mid framing, for the comparison
            cam(laneMid, 3.2f, laneYaw + 55f, 40f); yield return settle(.8f); cam(laneMid, 3.2f, laneYaw + 55f, 40f);
            yield return shot("bc_gate_close");
            cam(laneMid, 8f, laneYaw + 55f, 50f); yield return settle(.5f); cam(laneMid, 8f, laneYaw + 55f, 50f);
            yield return shot("bc_gate_mid");
            rts.PitchOverride = -1f;
        }
    }
}
