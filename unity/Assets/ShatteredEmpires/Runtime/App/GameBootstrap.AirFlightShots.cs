using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    // airflight (2026-12-29): the 'fbairflight' staging (server devAirFlightScenario.js; tools/fb-shots.mjs --scenario=airflight).
    // User: "improve the flying paths of jets ... their nose doesn't lead and dog fight or jets doing anti-air don't look
    // correct ... the warthog doesn't shoot out of its nose" and "I also don't see any explosions for the sam site missiles".
    // A tour of the four ranges, each followed for some seconds (a screen recording of the run is the video): the dogfight,
    // a fighter jet on helicopters and a drone, the Warthog's gun runs on a column, and the SAM range (an AA Battery and a
    // SAM-armed air defense at the other side's base) with its detonations and shoot-downs. Shots at close, middle and far
    // zoom along the way, each logged with its frame rate.
    public sealed partial class GameBootstrap
    {
        float fbGunRunAt = -1f; int fbGunRunShooter;
        float fbShotDownAt = -1f; float3 fbShotDownP;

        IEnumerator AirFlightShots(Func<int, float, float, float, bool> aimAir, Action<Vector3, float, float, float> cam, Action<Vector3, float, float, float, float> aimAt,
            Func<string, IEnumerator> shot, Func<float, IEnumerator> settle, Func<float, IEnumerator> wait)
        {
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            int Id(string key) => fbStage?[key]?["id"] != null ? (int)fbStage[key]["id"] : 0;
            int[] Ids(string key) { var a = fbStage?[key] as JArray; var r = new int[a?.Count ?? 0]; for (int i = 0; i < r.Length; i++) r[i] = (int)a[i]; return r; }
            Debug.Log("FB-SHOTS airflight staged " + fbStage);
            var dog = P(fbStage?["dog"]); var hunt = P(fbStage?["hunt"]); var column = P(fbStage?["column"]); var foeBase = P(fbStage?["base"]);
            var samAt = fbStage?["launcher"] is JObject && fbStage?["battery"] is JObject ? (P(fbStage["launcher"]) + P(fbStage["battery"])) * .5f : foeBase;
            int[] mine = Ids("mine"), theirs = Ids("theirs"), prey = Ids("prey");
            int hog = Id("hog"), hunter = Id("hunter");
            float tour = Mathf.Max(4f, float.TryParse(opts.Get("fb-tour", "12"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var tv) ? tv : 12f);
            // the frame rate over the last follow or measured wait (the shot render itself excluded)
            float lastFps = 0f;
            void Perf(string what) => Debug.Log($"FB-SHOTS perf airflight {what} fps {lastFps:0.0} cam {rts.Distance:0.0} live {fx.Live} falls {fx.FallsLive} kills {fx.AirKillsDrawn} gunruns {gunRuns.Count} units {session.Units.Count} drawn {units.Drawn} lights {QualitySettings.pixelLightCount} t {Time.realtimeSinceStartup:0}");
            IEnumerator Meas(float secs) { float t0 = Time.realtimeSinceStartup; int n = 0; while (Time.realtimeSinceStartup - t0 < secs) { n++; yield return null; } lastFps = n / Mathf.Max(1e-3f, Time.realtimeSinceStartup - t0); }
            // the view yaw behind an aircraft's drawn nose (and a fixed offset round from there)
            float Behind(int id, float off)
            {
                if (units != null && units.TryLastAirPose(id, out _, out var nose, out _) && math.lengthsq(nose.xz) > 1e-4f) return Mathf.Atan2(nose.x, -nose.z) * Mathf.Rad2Deg + off;
                return off;
            }
            // follow an aircraft for secs, the camera easing round behind it (chase) or held at a yaw; a shot at the end
            IEnumerator Follow(int id, float d, float yawOff, float pitch, float secs, bool chase, string name)
            {
                float start = Time.realtimeSinceStartup, end = start + secs, yaw = Behind(id, yawOff); int frames = 0;
                // (d is the camera's distance from the aircraft: AimAir puts the focus on the ground behind it, so add its height along the view)
                float Dist() => units.TryGetDrawnPoint(session.Units, id, out _, out float alt) ? d + alt / Mathf.Max(.25f, Mathf.Sin(pitch * Mathf.Deg2Rad)) : d;
                while (Time.realtimeSinceStartup < end)
                {
                    if (chase) yaw = Mathf.LerpAngle(yaw, Behind(id, yawOff), 1f - Mathf.Exp(-1.6f * Time.unscaledDeltaTime));
                    frames++;
                    if (!aimAir(id, Dist(), yaw, pitch)) { Debug.Log("FB-SHOTS airflight: lost " + id + " for " + name); yield break; }
                    yield return null;
                }
                lastFps = frames / Mathf.Max(1e-3f, Time.realtimeSinceStartup - start);
                if (name != null && aimAir(id, Dist(), yaw, pitch)) { yield return shot(name); Perf(name); }
            }
            int Alive(int[] ids) { foreach (var i in ids) if (units.TryGetDrawnPoint(session.Units, i, out _, out _)) return i; return 0; }

            // 1. the dogfight: wide over the point, then chasing each of your jets, then from the side
            cam(dog, 12f, 30f, 50f); yield return settle(3f);
            yield return Meas(tour * .5f); yield return shot("airflight_dog_mid"); Perf("dog mid");
            cam(dog, 26f, 30f, 58f); yield return Meas(2f); yield return shot("airflight_dog_far"); Perf("dog far");
            for (int k = 0; k < mine.Length; k++)
            {
                int id = Alive(new[] { mine[k] });
                if (id == 0) continue;
                yield return Follow(id, 3.2f, 0f, 22f, tour, true, "airflight_dog_chase_" + k);
                yield return Follow(id, 5f, 90f, 28f, tour * .6f, true, "airflight_dog_side_" + k);
            }
            int foeJet = Alive(theirs);
            if (foeJet > 0) yield return Follow(foeJet, 2.2f, 30f, 18f, tour * .6f, true, "airflight_dog_close");

            // 2. a fighter jet on helicopters and a drone: its passes from behind and from wide, the prey with its flares
            if (hunter > 0)
            {
                cam(hunt, 9f, 30f, 45f); yield return settle(1f);
                yield return Follow(hunter, 3.6f, 0f, 24f, tour, true, "airflight_aa_chase");
                yield return Follow(hunter, 8f, 120f, 40f, tour, false, "airflight_aa_wide");
                int heli = Alive(prey);
                if (heli > 0) yield return Follow(heli, 2.4f, 200f, 20f, tour * .6f, false, "airflight_aa_prey");
            }

            // 3. the Warthog's gun run: chasing it in, side-on through the burst (the nose, the tracers, the impacts walking up the
            // column), and the column from above
            for (int k = 0; k < 3 && hog > 0; k++)
            {
                float since = Time.realtimeSinceStartup, until = since + 40f;
                while (Time.realtimeSinceStartup < until && !(fbGunRunAt >= since && fbGunRunShooter == hog))
                { float ha = units.TryGetDrawnPoint(session.Units, hog, out _, out float hAlt) ? hAlt : 0f; if (!aimAir(hog, 4f + ha / .44f, Behind(hog, k == 1 ? 70f : 0f), 26f)) cam(column, 8f, 30f, 45f); yield return null; }
                if (fbGunRunAt < since) { Debug.Log("FB-SHOTS airflight: no gun run"); break; }
                yield return Follow(hog, k == 1 ? 3f : 2.6f, k == 1 ? 80f : 10f, k == 2 ? 40f : 20f, .35f, k != 1, "airflight_gun_" + k + "_burst");
                yield return Follow(hog, 3f, k == 1 ? 80f : 10f, 22f, .4f, k != 1, "airflight_gun_" + k + "_walk");
                cam(column, 3.4f, 40f + k * 50f, 34f); yield return wait(.15f); yield return shot("airflight_gun_" + k + "_impacts");
            }
            cam(column, 7f, 30f, 45f); yield return Meas(2f); yield return shot("airflight_gun_mid"); Perf("gun mid");

            // 4. the SAM range: the launchers mid-frame for a while (the missiles' bursts in the air), each shoot-down framed as it
            // falls, close and middle zoom
            for (int k = 0; k < 4; k++)
            {
                float since = Time.realtimeSinceStartup, until = since + 45f;
                cam(samAt, k % 2 == 0 ? 9f : 14f, 30f + k * 60f, 40f);
                float shotFor = -1f;
                while (Time.realtimeSinceStartup < until && fbShotDownAt < since)
                {
                    // one frame of each missile on its way (1.2 s after its launch)
                    if (fbAAMissileAt >= since && fbAAMissileAt != shotFor && Time.realtimeSinceStartup - fbAAMissileAt > 1.2f) { shotFor = fbAAMissileAt; yield return shot("airflight_sam_" + k + "_flight"); }
                    yield return null;
                }
                if (fbShotDownAt < since) { Debug.Log("FB-SHOTS airflight: no shoot-down"); yield return shot("airflight_sam_" + k + "_none"); continue; }
                var down = new Vector3(fbShotDownP.x, 0, fbShotDownP.z); float h = fbShotDownP.y - session.World.GroundHeight(down.x, down.z);
                float d = k % 2 == 0 ? 3.6f : 7f;
                aimAt(down, h, d, 30f + k * 60f, 34f); yield return null; aimAt(down, h, d, 30f + k * 60f, 34f);
                yield return shot("airflight_sam_" + k + "_burst");
                yield return Meas(.6f); yield return shot("airflight_sam_" + k + "_fall"); Perf("sam fall " + d);
                aimAt(down, 0f, d, 30f + k * 60f, 34f); yield return wait(1.4f); yield return shot("airflight_sam_" + k + "_wreck");
            }
            cam(samAt, 30f, 30f, 56f); yield return Meas(3f); yield return shot("airflight_sam_far"); Perf("sam far");
            rts.PitchOverride = -1f;
        }
    }
}
