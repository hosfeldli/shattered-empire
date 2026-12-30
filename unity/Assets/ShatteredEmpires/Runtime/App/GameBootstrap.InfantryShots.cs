using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using SE.Core.Units;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/infantryanim (2026-12-29) captures (server staging server/sim/devInfantryScenario.js; tools/fb-shots.mjs
    /// --scenario=infantry; the before frames with --perf-off=infantryanim,footmarks). Clips (logged as "FB-SHOTS clip
    /// begin/end ia_name_tag utc ..." for cutting a window recording): ia_walk_halt (a squad moving and halting, from the
    /// side), ia_dig_in (a squad digging its foxholes), ia_stance_round (a squad through stand, kneel, prone, kneel, stand and
    /// a dive, flinching at small hits), ia_lane_grass / _mud / _snow (a squad, the repair drone team and an IFV crossing),
    /// ia_stance_night. Stills: ia_dig_close / _low / _mid / _far, ia_kneel_close / _side, ia_prone_close / _side,
    /// ia_stand_close, ia_slope_kneel / _side, ia_lane_*_close / _mid and the night set; "FB-SHOTS perf infantry" lines
    /// give the frame time at close, middle and far zoom.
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
            var slope = fbStage?["slope"] as JObject;
            int stance = Id("stance");
            float t0 = Time.realtimeSinceStartup;
            void Mark(string name, bool begin) => Debug.Log($"FB-SHOTS clip {(begin ? "begin" : "end")} ia_{name}_{tag} utc {DateTime.UtcNow:O} t {Time.realtimeSinceStartup - t0:0.00}");
            IEnumerator Hold(string name, float s) { Mark(name, true); float until = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < until) yield return null; Mark(name, false); }
            IEnumerator Still(string name) => shot("ia_" + name + "_" + tag);
            UnitFlags.Posture PostureOf(int id) => session.Units.TryGet(id, out var r) ? UnitFlags.PostureOf(r.Flags) : UnitFlags.Posture.Stand;
            // until the stance squad has held a posture `held` seconds (its transition played out), at most `max`
            IEnumerator WhenPosture(UnitFlags.Posture p, float held, float max)
            {
                float until = Time.realtimeSinceStartup + max, since = -1f;
                while (Time.realtimeSinceStartup < until)
                {
                    if (PostureOf(stance) == p) { if (since < 0f) since = Time.realtimeSinceStartup; if (Time.realtimeSinceStartup - since >= held) yield break; }
                    else since = -1f;
                    yield return null;
                }
                Debug.Log("FB-SHOTS infantry: no " + p + " within " + max + " s");
            }
            void Perf(string what) => Debug.Log($"FB-SHOTS perf infantry {what} dt {Time.smoothDeltaTime * 1000f:0.0} ms off {SE.Runtime.PerfFlags.DescribeOff()}");
            Debug.Log("FB-SHOTS infantry staged " + battleKey + " (" + tag + "): " + fbStage);
            Debug.Log("FB-SHOTS " + ShowcaseWeather("clear"));
            int keepTod = atmosphere.TimeOfDay;
            atmosphere.TimeOfDay = 1; atmosphere.GameplayMood();

            // a squad moving and halting, from the side (it walks 1.2 sideways and back every 8 s)
            cam(walkAt, 1.4f, face + 90f, 16f); yield return settle(1.5f);
            yield return Hold("walk_halt", 17f);
            // the dig squad's first foxholes come about 18 s in: the men walk to their holes and dig
            cam(digAt, 1.2f, face + 25f, 26f); yield return settle(.5f);
            yield return Hold("dig_in", 16f);
            // the stance squad, one 24 s round
            cam(stanceAt, 1.15f, face + 35f, 20f); yield return settle(.5f);
            yield return Hold("stance_round", 25f);

            // the dug squad (deeper holes from about 48 s) close, low, middle and far
            cam(digAt, 1.0f, face + 25f, 30f); yield return settle(1f); yield return Still("dig_close"); Perf("close");
            cam(digAt, .8f, face + 70f, 12f); yield return settle(.5f); yield return Still("dig_low");
            cam(digAt, 3.5f, face + 25f, -1f); yield return settle(1f); yield return Still("dig_mid"); Perf("mid");
            cam(digAt, 12f, face + 25f, -1f); yield return settle(1f); yield return Still("dig_far"); Perf("far");
            // the stance squad in each posture once it has settled in it
            cam(stanceAt, 1.0f, face + 35f, 20f); yield return settle(.5f);
            yield return WhenPosture(UnitFlags.Posture.Cover, 1.4f, 30f);
            yield return Still("kneel_close");
            cam(stanceAt, .9f, face + 90f, 8f); yield return settle(.2f); yield return Still("kneel_side");
            yield return WhenPosture(UnitFlags.Posture.Prone, 1.6f, 30f);
            cam(stanceAt, 1.0f, face + 35f, 20f); yield return settle(.2f); yield return Still("prone_close");
            cam(stanceAt, .9f, face + 90f, 8f); yield return settle(.2f); yield return Still("prone_side");
            yield return WhenPosture(UnitFlags.Posture.Stand, 1.2f, 30f);
            cam(stanceAt, 1.0f, face + 35f, 20f); yield return settle(.2f); yield return Still("stand_close");
            // a squad held kneeling on the steepest open ground near the HQ
            if (slope != null)
            {
                var sp = P(slope); float sf = (float)slope["facing"];
                float sface = Mathf.Atan2(-Mathf.Sin(sf), Mathf.Cos(sf)) * Mathf.Rad2Deg;
                cam(sp, 1.1f, sface + 35f, 18f); yield return settle(2f); yield return Still("slope_kneel");
                cam(sp, .9f, sface + 90f, 6f); yield return settle(.5f); yield return Still("slope_kneel_side");
            }

            // the foot-marks lane (a squad, the repair drone team, an IFV; 15 s a leg) on grass, in rain (mud) and on lying snow
            foreach (var (weather, ground) in new[] { ("clear", "grass"), ("rain", "mud"), ("snowclear", "snow") })
            {
                Debug.Log("FB-SHOTS " + ShowcaseWeather(weather));
                cam(laneAt, 3.2f, across + 25f, 30f); yield return settle(2f);
                yield return Hold("lane_" + ground, 16f);
                cam(laneAt, 1.6f, across + 25f, 34f); yield return settle(.5f); yield return Still("lane_" + ground + "_close");
                cam(laneAt, 3.2f, across + 25f, 30f); yield return settle(.5f); yield return Still("lane_" + ground + "_mid");
            }
            Debug.Log("FB-SHOTS " + ShowcaseWeather("clear"));

            // night
            atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
            cam(stanceAt, 1.15f, face + 35f, 20f); yield return settle(2f);
            yield return Hold("stance_night", 12f);
            yield return WhenPosture(UnitFlags.Posture.Cover, 1.4f, 30f);
            cam(stanceAt, 1.0f, face + 35f, 20f); yield return settle(.2f); yield return Still("kneel_close_night");
            cam(digAt, 1.0f, face + 25f, 30f); yield return settle(.5f); yield return Still("dig_close_night");
            cam(digAt, 3.5f, face + 25f, -1f); yield return settle(.5f); yield return Still("dig_mid_night");
            cam(laneAt, 1.6f, across + 25f, 34f); yield return settle(.5f); yield return Still("lane_grass_close_night");
            atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
        }
    }
}
