using System;
using System.Collections;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/unitexit (2026-12-28) captures, group 'unitexit' of the feedback shots (tools/fb-shots.mjs --scenario=exit; server
    /// staging 'fbexit', server/sim/devExitScenario.js):
    ///   exit_base_tactical, exit_base_&lt;facility&gt;      your base and each facility's front (no decoration vehicles)
    ///   exit_&lt;unit&gt;_NN                                 a frame sequence of a unit coming out of its facility (doors opening,
    ///                                                    rolling or filing out, the door closing)
    ///   exit_gate_NN, exit_gate_hostile                  a column of yours out through a city gate; a hostile tank at another
    ///   exit_slope_NN, exit_slope_close                  a row of vehicles driving across a slope (the hull tilt)
    ///   FB-SHOTS exitperf lines                          frame time in a big army with the tilt / gates on and off (A/B in one run)
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator UnitExitShots(string dir, Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var g = session.World.Grid;
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            float YawAlong(float dx, float dz) => Mathf.Atan2(dx, -dz) * Mathf.Rad2Deg;
            IEnumerator Restage(string key)
            {
                bool done = false;
                net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = key }, r =>
                {
                    if (r.Raw?["scenario"]?["fb"] is JObject f) fbStage = f;
                    else Debug.Log("FB-SHOTS exit restage " + key + ": " + r.Raw);
                    done = true;
                });
                float until = Time.realtimeSinceStartup + 10f;
                while (!done && Time.realtimeSinceStartup < until) yield return null;
            }
            // a paced frame sequence: n frames, one every `every` seconds of real time
            IEnumerator Frames(string name, int n, float every, Action aim = null)
            {
                float next = Time.realtimeSinceStartup;
                for (int k = 0; k < n; k++)
                {
                    while (Time.realtimeSinceStartup < next) yield return null;
                    next += every;
                    aim?.Invoke();
                    yield return shot(name + "_" + k.ToString("00"));
                }
            }
            JObject Facility(string type)
            {
                if (fbStage?["facilities"] is JArray a) foreach (var f in a) if ((string)f["type"] == type) return (JObject)f;
                return null;
            }
            var home = P(fbStage?["home"]);
            Debug.Log("FB-SHOTS exit perf-off " + PerfFlags.DescribeOff());

            // 1. the base without its decoration vehicles
            cam(home, 6.5f, 35f, -1f); yield return settle(3f); cam(home, 6.5f, 35f, -1f); yield return shot("exit_base_tactical");
            foreach (var type in new[] { "barracks", "motor_works", "heavy_weapons", "airfield" })
            {
                var f = Facility(type); if (f == null) { Debug.Log("FB-SHOTS exit no " + type); continue; }
                float yaw = (float)f["yaw"], r = (float)f["r"];
                var front = P(f) + new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw)) * r * .4f;
                cam(front, 2.1f + r, YawAlong(-Mathf.Sin(yaw), -Mathf.Cos(yaw)) + 28f, 30f); yield return settle(1.2f);
                yield return shot("exit_base_" + type);
            }

            // 2. units coming out (the door opens, the unit rolls / files / taxis out, the door closes behind it)
            foreach (var (type, unit, n, every) in new[] { ("motor_works", "tank", 16, .3f), ("barracks", "rifle_squad", 18, .3f), ("heavy_weapons", "sp_artillery", 16, .3f), ("airfield", "helicopter", 14, .35f), ("motor_works", "armored_car", 12, .3f) })
            {
                var f = Facility(type); if (f == null) continue;
                float yaw = (float)f["yaw"], r = (float)f["r"];
                var front = P(f) + new Vector3(Mathf.Sin(yaw), 0, Mathf.Cos(yaw)) * r * .7f;
                cam(front, 1.5f + r * .8f, YawAlong(-Mathf.Sin(yaw), -Mathf.Cos(yaw)) + 35f, 22f); yield return settle(1f);
                yield return Restage("fbexit:" + type + ":" + unit);
                Debug.Log("FB-SHOTS exit " + unit + " at " + fbStage?["at"]);
                yield return Frames("exit_" + unit, n, every);
            }

            // 3. a column through a city gate (the gate opens for it and closes behind it); a hostile tank at another gate
            yield return Restage("fbexit:gate");
            if (fbStage?["gate"] is JObject)
            {
                var gate = P(fbStage["gate"]); var inward = P(fbStage["inward"]);
                float outward = YawAlong(-inward.x, -inward.z);
                cam(gate, 2.6f, outward + 40f, 28f); yield return settle(.5f);
                yield return Frames("exit_gate", 24, .45f);
                cam(gate, 1.8f, outward + 160f, 16f); yield return shot("exit_gate_outside");
                if (fbStage?["gate2"] is JObject)
                {
                    var g2 = P(fbStage["gate2"]);
                    float tw = YawAlong(g.DxWrap(g2.x, home.x), home.z - g2.z);
                    cam(g2, 2.4f, tw + 200f, 26f); yield return settle(1f); yield return shot("exit_gate_hostile");
                }
            }

            // 4. vehicles across a slope (pitch and roll with the ground)
            yield return Restage("fbexit:slope");
            if (fbStage?["slope"] is JObject s)
            {
                var at = P(s); float dx = (float)s["dx"], dz = (float)s["dz"];
                Debug.Log("FB-SHOTS exit slope rise " + s["rise"]);
                float side = YawAlong(dz, -dx);
                var row = fbStage?["row"] as JArray;
                Vector3 RowAt(int i) => row != null && row.Count > i && units.TryGetPosition(session.Units, (int)row[i], out var xz) ? new Vector3(xz.x, 0, xz.y) : at;
                cam(at, 2.4f, side, 14f); yield return settle(.6f); yield return shot("exit_slope_wide");
                // up the slope, side by side, from the side (pitch) as the row climbs
                yield return Frames("exit_slope_up", 6, .6f, () => cam(RowAt(2), 2.2f, side, 20f));
                for (int i = 0; row != null && i < row.Count; i++) { cam(RowAt(i), 1.4f, side + 15f, 18f); yield return shot("exit_slope_up_v" + i); }
                // along the slope, one behind another, from downhill looking up (roll)
                yield return Restage("fbexit:slope:across");
                row = fbStage?["row"] as JArray;
                float uphill = YawAlong(dx, dz);
                yield return Frames("exit_slope_across", 6, .6f, () => cam(RowAt(2), 1.8f, uphill, 10f));
                for (int i = 0; row != null && i < row.Count; i++) { cam(RowAt(i), 1.4f, uphill + 10f, 16f); yield return shot("exit_slope_across_v" + i); }
            }

            // 5. frame time in a big army walking across the base and through its gates, tilt and gates on and off
            yield return Restage("fbexit:mass:" + opts.Get("fb-exit-mass", "6000"));
            Debug.Log("FB-SHOTS exit mass " + fbStage?["mass"]);
            bool tilt0 = PerfFlags.OffTilt, gates0 = PerfFlags.OffGates;
            cam(home, 7f, 35f, -1f); yield return settle(4f); yield return shot("exit_mass_tactical");
            var log = new System.Text.StringBuilder();
            // the frame time is noisy (the local server walks the army too); the cost probes time the tilt (HullAttitude, the
            // new attitude against the old) and the gate animation themselves, per frame
            SE.Runtime.Military.UnitRenderer.CostProbe = true; SE.Runtime.Cities.CityRenderer.CostProbe = true;
            double tickMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            for (int round = 0; round < 4; round++)
                foreach (var (offTilt, offGates) in new[] { (false, false), (true, false), (false, true), (true, true) })
                {
                    PerfFlags.OffTilt = offTilt; PerfFlags.OffGates = offGates;
                    for (int k = 0; k < 30; k++) yield return null;   // settle after the switch
                    SE.Runtime.Military.UnitRenderer.TiltTicks = 0; SE.Runtime.Military.UnitRenderer.TiltCalls = 0; SE.Runtime.Cities.CityRenderer.GateTicks = 0;
                    float start = Time.realtimeSinceStartup; int frames = 0; float worst = 0f, last = start;
                    while (Time.realtimeSinceStartup - start < 4f)
                    {
                        yield return null; frames++;
                        float now = Time.realtimeSinceStartup; worst = Mathf.Max(worst, now - last); last = now;
                    }
                    float ms = (Time.realtimeSinceStartup - start) * 1000f / Mathf.Max(1, frames);
                    string line = "FB-SHOTS exitperf round " + round + " tilt " + (offTilt ? "off" : "on") + " gates " + (offGates ? "off" : "on") + " ms " + ms.ToString("0.00") + " worst " + (worst * 1000f).ToString("0.0") + " frames " + frames
                        + " | tilt " + (SE.Runtime.Military.UnitRenderer.TiltTicks * tickMs / Mathf.Max(1, frames)).ToString("0.000") + " ms/frame over " + (SE.Runtime.Military.UnitRenderer.TiltCalls / Mathf.Max(1, frames)) + " hulls, gates " + (SE.Runtime.Cities.CityRenderer.GateTicks * tickMs / Mathf.Max(1, frames)).ToString("0.000") + " ms/frame";
                    Debug.Log(line); log.AppendLine(line);
                }
            PerfFlags.OffTilt = tilt0; PerfFlags.OffGates = gates0;
            SE.Runtime.Military.UnitRenderer.CostProbe = false; SE.Runtime.Cities.CityRenderer.CostProbe = false;
            File.WriteAllText(Path.Combine(dir, "exitperf.txt"), log.ToString());
            rts.PitchOverride = -1f;
        }
    }
}
