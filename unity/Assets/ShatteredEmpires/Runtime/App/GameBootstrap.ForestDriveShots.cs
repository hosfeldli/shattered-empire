using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/forestdrive (2026-12-29) captures (server staging server/sim/devForestDriveScenario.js; tools/fb-shots.mjs
    /// --scenario=forest): a tank column pushing through a wood ('fbforest': fd_column_close / _mid / _far as it enters,
    /// fd_push_close while the lead hull fells its way, fd_lane_* once the column is through, by day and night), then the
    /// same wood worn by a long match ('fbforestworn': fd_worn_close / _mid / _far, _night). "FB-SHOTS perf forest" lines
    /// give the frame rate and the track and felled-tree counts at each zoom.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator ForestDriveShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            IEnumerator Restage(string key)
            {
                bool done = false;
                net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = key }, r =>
                {
                    if (r.Raw?["scenario"]?["fb"] is JObject f) fbStage = f;
                    else Debug.Log("FB-SHOTS forest restage " + key + ": " + r.Raw);
                    done = true;
                });
                float until = Time.realtimeSinceStartup + 10f;
                while (!done && Time.realtimeSinceStartup < until) yield return null;
            }
            void Perf(string what)
            {
                Debug.Log($"FB-SHOTS perf forest {what} dt {Time.smoothDeltaTime * 1000f:0.0} ms tracks {terrain.TrackTiles} felled {terrain.TreesFelled}");
            }
            Debug.Log("FB-SHOTS forest staged " + battleKey + ": " + fbStage);
            var start = P(fbStage?["start"]); var end = P(fbStage?["end"]); var mid = P(fbStage?["mid"]);
            var along = end - start; float side = Mathf.Atan2(along.x, -along.z) * Mathf.Rad2Deg + 70f;
            float t0 = Time.realtimeSinceStartup;
            IEnumerator Until(float t) { while (Time.realtimeSinceStartup - t0 < t) yield return null; }

            cam(start, 2.4f, side, 30f); yield return settle(2f); yield return shot("fd_column_close"); Perf("close");
            cam(start, 7f, side, -1f); yield return settle(1f); yield return shot("fd_column_mid"); Perf("mid");
            cam(Vector3.Lerp(start, end, .5f), 20f, side, -1f); yield return settle(1f); yield return shot("fd_column_far"); Perf("far");
            yield return Until(14f);
            cam(Vector3.Lerp(start, end, .3f), 2.2f, side, 28f); yield return settle(.5f); yield return shot("fd_push_close");
            cam(Vector3.Lerp(start, end, .3f), 1.6f, side + 120f, 18f); yield return settle(.5f); yield return shot("fd_push_low");
            yield return Until(26f);
            cam(Vector3.Lerp(start, end, .55f), 2.4f, side, 30f); yield return settle(.5f); yield return shot("fd_push2_close");
            yield return Until(60f);
            cam(mid, 2.6f, side, 34f); yield return settle(1f); yield return shot("fd_lane_close"); Perf("lane_close");
            cam(mid, 7f, side, -1f); yield return settle(1f); yield return shot("fd_lane_mid"); Perf("lane_mid");
            cam(mid, 20f, side, -1f); yield return settle(1f); yield return shot("fd_lane_far"); Perf("lane_far");
            {
                int keepTod = atmosphere.TimeOfDay;
                atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                cam(mid, 7f, side, -1f); yield return settle(2f); yield return shot("fd_lane_mid_night");
                cam(mid, 2.6f, side, 34f); yield return settle(1f); yield return shot("fd_lane_close_night");
                atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
            }

            yield return Restage("fbforestworn");
            mid = P(fbStage?["mid"]);
            yield return settle(4f);
            cam(mid, 2.8f, side, 36f); yield return settle(1f); yield return shot("fd_worn_close"); Perf("worn_close");
            cam(mid, 7f, side, -1f); yield return settle(1f); yield return shot("fd_worn_mid"); Perf("worn_mid");
            cam(mid, 20f, side, -1f); yield return settle(1f); yield return shot("fd_worn_far"); Perf("worn_far");
            {
                int keepTod = atmosphere.TimeOfDay;
                atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                cam(mid, 7f, side, -1f); yield return settle(2f); yield return shot("fd_worn_mid_night");
                cam(mid, 20f, side, -1f); yield return settle(1f); yield return shot("fd_worn_far_night");
                atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
            }
        }
    }
}
