using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using SE.Core.Units;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/infantryanim (2026-12-29) captures (server staging server/sim/devInfantryScenario.js; tools/fb-shots.mjs
    /// --scenario=infantry; the before frames with --perf-off=infantryanim,footmarks, same cameras). Real-speed clips for a
    /// window recording, logged as "FB-SHOTS clip begin/end ia_name_tag utc ..." with every posture change and hit of the squad
    /// they frame as "FB-SHOTS event ia_name_tag posture|hit ... utc ..." (for frame-by-frame sheets): ia_walk_halt,
    /// ia_dig_in, ia_stance_front / _side (flat ground), ia_slope_side / _front (a slope), ia_lane_grass / _mud / _snow (a
    /// squad, the repair drone team and an IFV crossing), ia_stance_night. Stills of the foxholes at close, combat, middle and
    /// far zoom in grass, mud, snow and sand, of each posture front and side, flat and on the slope, and the lane; day and
    /// night. "FB-SHOTS perf infantry" lines give the frame time at each zoom.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator InfantryShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            int Id(string k) => fbStage?[k]?.Type == JTokenType.Integer ? (int)fbStage[k] : -1;
            string tag = SE.Runtime.PerfFlags.OffInfantryAnim || SE.Runtime.PerfFlags.OffFootMarks ? "before" : "after";
            var row = P(fbStage?["row"]);   // the heading the squads face (map x, z)
            float face = Mathf.Atan2(-row.x, row.z) * Mathf.Rad2Deg;     // the camera looking back at their faces
            float across = Mathf.Atan2(row.x, -row.z) * Mathf.Rad2Deg;   // looking along it: the lane runs across the frame
            var digAt = P(fbStage?["digAt"]); var stanceAt = P(fbStage?["stanceAt"]); var walkAt = P(fbStage?["walkAt"]); var laneAt = P(fbStage?["laneAt"]);
            var slope = fbStage?["slope"] as JObject; var sand = fbStage?["sand"] as JObject;
            int stance = Id("stance"), slopeSquad = Id("kneel");
            float t0 = Time.realtimeSinceStartup;
            string Full(string name) => "ia_" + name + "_" + tag;
            void Mark(string name, bool begin) => Debug.Log($"FB-SHOTS clip {(begin ? "begin" : "end")} {Full(name)} utc {DateTime.UtcNow:O} t {Time.realtimeSinceStartup - t0:0.00}");
            // hold the camera s seconds (a clip); with a squad id, log its posture changes and hits as they show
            IEnumerator Hold(string name, float s, int watch = -1)
            {
                Mark(name, true);
                float until = Time.realtimeSinceStartup + s;
                int lastPosture = -1, lastHp = -1;
                while (Time.realtimeSinceStartup < until)
                {
                    if (watch >= 0 && session.Units.TryGet(watch, out var r))
                    {
                        int p = (int)UnitFlags.PostureOf(r.Flags);
                        if (lastPosture >= 0 && p != lastPosture) Debug.Log($"FB-SHOTS event {Full(name)} posture {(UnitFlags.Posture)lastPosture}>{(UnitFlags.Posture)p} utc {DateTime.UtcNow:O}");
                        if (lastHp >= 0 && r.Hp < lastHp) Debug.Log($"FB-SHOTS event {Full(name)} hit {lastHp - r.Hp} utc {DateTime.UtcNow:O}");
                        lastPosture = p; lastHp = r.Hp;
                    }
                    yield return null;
                }
                Mark(name, false);
            }
            IEnumerator Still(string name) => shot(Full(name));
            UnitFlags.Posture PostureOf(int id) => session.Units.TryGet(id, out var r) ? UnitFlags.PostureOf(r.Flags) : UnitFlags.Posture.Stand;
            // until squad id has held a posture `held` seconds (its transition played out), at most `max`
            IEnumerator WhenPosture(int id, UnitFlags.Posture p, float held, float max)
            {
                float until = Time.realtimeSinceStartup + max, since = -1f;
                while (Time.realtimeSinceStartup < until)
                {
                    if (PostureOf(id) == p) { if (since < 0f) since = Time.realtimeSinceStartup; if (Time.realtimeSinceStartup - since >= held) yield break; }
                    else since = -1f;
                    yield return null;
                }
                Debug.Log("FB-SHOTS infantry: no " + p + " within " + max + " s");
            }
            void Perf(string what) => Debug.Log($"FB-SHOTS perf infantry {what} dt {Time.smoothDeltaTime * 1000f:0.0} ms off {SE.Runtime.PerfFlags.DescribeOff()}");
            // the foxholes at close, combat, middle and far zoom
            IEnumerator Zooms(string name, Vector3 at, float yaw, bool perf)
            {
                cam(at, 1.0f, yaw, 30f); yield return settle(1f); yield return Still(name + "_close"); if (perf) Perf("close");
                cam(at, 2.4f, yaw, 36f); yield return settle(.5f); yield return Still(name + "_combat"); if (perf) Perf("combat");
                cam(at, 6f, yaw, -1f); yield return settle(1f); yield return Still(name + "_middle"); if (perf) Perf("middle");
                cam(at, 16f, yaw, -1f); yield return settle(1f); yield return Still(name + "_far"); if (perf) Perf("far");
            }
            // a squad on the stance round: each posture front-quarter and side, once it has settled in it
            IEnumerator Postures(string name, int id, Vector3 at, float faceYaw)
            {
                foreach (var (p, pname, held) in new[] { (UnitFlags.Posture.Cover, "kneel", 1.4f), (UnitFlags.Posture.Prone, "prone", 1.6f), (UnitFlags.Posture.Stand, "stand", 1.2f) })
                {
                    cam(at, 1.0f, faceYaw + 35f, 20f);
                    yield return WhenPosture(id, p, held, 30f);
                    yield return Still(name + "_" + pname + "_front");
                    cam(at, .85f, faceYaw + 90f, 6f); yield return settle(.2f); yield return Still(name + "_" + pname + "_side");
                }
            }
            Debug.Log("FB-SHOTS infantry staged " + battleKey + " (" + tag + "): " + fbStage);
            Debug.Log("FB-SHOTS " + ShowcaseWeather("clear"));
            int keepTod = atmosphere.TimeOfDay;
            atmosphere.TimeOfDay = 1; atmosphere.GameplayMood();

            // a squad moving and halting, from the side (it walks 1.2 sideways and back every 8 s)
            cam(walkAt, 1.4f, face + 90f, 14f); yield return settle(1.5f);
            yield return Hold("walk_halt", 17f);
            // the dig squad's first foxholes come about 18 s in: the men walk to their holes and dig
            cam(digAt, 1.2f, face + 25f, 26f); yield return settle(.5f);
            yield return Hold("dig_in", 16f);
            // the stance squad on flat ground, one 24 s round front-quarter and one from the side
            cam(stanceAt, 1.15f, face + 35f, 20f); yield return settle(.5f);
            yield return Hold("stance_front", 25f, stance);
            cam(stanceAt, .85f, face + 90f, 6f); yield return settle(.3f);
            yield return Hold("stance_side", 25f, stance);
            // the same round on the slope
            float sface = face;
            Vector3 sp = stanceAt;
            if (slope != null)
            {
                sp = P(slope); float sf = (float)slope["facing"];
                sface = Mathf.Atan2(-Mathf.Sin(sf), Mathf.Cos(sf)) * Mathf.Rad2Deg;
                Debug.Log($"FB-SHOTS infantry slope rise {(float)slope["rise"]:0.000} a hex");
                cam(sp, .85f, sface + 90f, 6f); yield return settle(2f);
                yield return Hold("slope_side", 25f, slopeSquad);
                cam(sp, 1.15f, sface + 35f, 18f); yield return settle(.3f);
                yield return Hold("slope_front", 25f, slopeSquad);
            }

            // stills: the grass foxholes (deeper since ~48 s) at four zooms and low, each posture flat and on the slope
            yield return Zooms("dig_grass", digAt, face + 25f, true);
            cam(digAt, .8f, face + 70f, 12f); yield return settle(.5f); yield return Still("dig_grass_low");
            yield return Postures("flat", stance, stanceAt, face);
            if (slope != null) yield return Postures("slope", slopeSquad, sp, sface);
            if (sand != null)
            {
                var sa = P(sand);
                Debug.Log("FB-SHOTS infantry sand: " + (string)sand["kind"]);
                cam(sa, 1.0f, face + 25f, 30f); yield return settle(2f); yield return Still("dig_sand_close");
                cam(sa, 2.4f, face + 25f, 36f); yield return settle(.5f); yield return Still("dig_sand_combat");
                cam(sa, .8f, face + 70f, 12f); yield return settle(.5f); yield return Still("dig_sand_low");
            }

            // the foot-marks lane (a squad, the repair drone team, an IFV; 15 s a leg) and the foxholes on grass, mud and snow
            foreach (var (weather, ground) in new[] { ("clear", "grass"), ("rain", "mud"), ("snowclear", "snow") })
            {
                Debug.Log("FB-SHOTS " + ShowcaseWeather(weather));
                cam(laneAt, 3.2f, across + 25f, 30f); yield return settle(2f);
                yield return Hold("lane_" + ground, 16f);
                cam(laneAt, 1.6f, across + 25f, 34f); yield return settle(.5f); yield return Still("lane_" + ground + "_close");
                cam(laneAt, 3.2f, across + 25f, 30f); yield return settle(.5f); yield return Still("lane_" + ground + "_combat");
                if (ground != "grass")
                {
                    cam(digAt, 1.0f, face + 25f, 30f); yield return settle(1f); yield return Still("dig_" + ground + "_close");
                    cam(digAt, 2.4f, face + 25f, 36f); yield return settle(.5f); yield return Still("dig_" + ground + "_combat");
                }
            }
            Debug.Log("FB-SHOTS " + ShowcaseWeather("clear"));

            // night
            atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
            cam(stanceAt, 1.15f, face + 35f, 20f); yield return settle(2f);
            yield return Hold("stance_night", 25f, stance);
            yield return WhenPosture(stance, UnitFlags.Posture.Cover, 1.4f, 30f);
            yield return Still("flat_kneel_front_night");
            yield return Zooms("dig_grass_night", digAt, face + 25f, false);
            cam(laneAt, 1.6f, across + 25f, 34f); yield return settle(.5f); yield return Still("lane_grass_close_night");
            atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
        }
    }
}
