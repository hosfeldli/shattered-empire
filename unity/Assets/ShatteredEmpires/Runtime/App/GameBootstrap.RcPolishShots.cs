using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// rcpolish (2026-12-28) captures for the pre-release check's open items (server staging server/sim/devRcPolishScenario.js;
    /// tools/fb-shots.mjs --scenario=samroof / sitefog / tidewalls):
    ///   samroof   rc_samroof_l2_close / _low / _tactical, then _l3_*: the city AA launcher on your headquarters' roof at
    ///             perimeter defence level 2 and 3 ('fbsamroof2', 'fbsamroof3')
    ///   sitefog   rc_sitefog_before_* (a guard post site 40 % built out in the fog: no vision round it) and
    ///             rc_sitefog_after_* (the same post finished: the fog lifts round it) ('fbsitefog', 'fbsitefogdone')
    ///   tidewalls a ~70 s camera run for a recording (no stills): inside your reinforced wall looking out as the Black Tide
    ///             comes in, the army's line, the tide breaking on the wall from the side, then the base at tactical zoom
    ///             ('fbwallstide', -objective horde). "FB-SHOTS tide <segment> <seconds>" lines mark the segments.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator RcPolishShots(string only, Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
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
                    else Debug.Log("FB-SHOTS rcpolish restage " + key + ": " + r.Raw);
                    done = true;
                });
                float until = Time.realtimeSinceStartup + 10f;
                while (!done && Time.realtimeSinceStartup < until) yield return null;
            }
            Debug.Log("FB-SHOTS rcpolish staged " + battleKey + ": " + fbStage);

            if (battleKey == "fbsamroof2")
            {
                foreach (var level in new[] { 2, 3 })
                {
                    if (level == 3) { yield return Restage("fbsamroof3"); yield return settle(2.5f); }
                    var hq = P(fbStage?["hq"]);
                    cam(hq, 6.5f, 35f, -1f); yield return settle(3f); cam(hq, 6.5f, 35f, -1f);
                    yield return shot($"rc_samroof_l{level}_tactical");
                    cam(hq, 2.1f, 35f, 34f); yield return settle(1.5f); yield return shot($"rc_samroof_l{level}_close");
                    cam(hq, 1.4f, 200f, 22f); yield return settle(1.2f); yield return shot($"rc_samroof_l{level}_back");
                    cam(hq, 1.7f, 120f, 12f); yield return settle(1.2f); yield return shot($"rc_samroof_l{level}_low");
                }
            }

            if (battleKey == "fbsitefog")
            {
                var site = P(fbStage?["site"]);
                Debug.Log("FB-SHOTS sitefog site " + fbStage?["site"] + " visible " + fbStage?["visible"]);
                cam(site, 7f, 30f, -1f); yield return settle(4f); cam(site, 7f, 30f, -1f);
                yield return shot("rc_sitefog_before_tactical");
                cam(site, 3.2f, 30f, 36f); yield return settle(1.5f); yield return shot("rc_sitefog_before_close");
                yield return Restage("fbsitefogdone");
                Debug.Log("FB-SHOTS sitefog done, visible " + fbStage?["visible"]);
                yield return settle(4f);
                cam(site, 7f, 30f, -1f); yield return settle(1.5f); yield return shot("rc_sitefog_after_tactical");
                cam(site, 3.2f, 30f, 36f); yield return settle(1.5f); yield return shot("rc_sitefog_after_close");
            }

            if (battleKey == "fbwallstide")
            {
                var home = P(fbStage?["home"]); var wall = P(fbStage?["wall"]);
                var dirT = fbStage?["dir"] as JObject;
                var dir = dirT != null ? new Vector3((float)dirT["x"], 0, (float)dirT["z"]) : new Vector3(0, 0, 1);
                float outward = YawAlong(dir.x, dir.z);
                float t0 = Time.realtimeSinceStartup;
                // one segment: the camera eased from a to b over `seconds` (focus along the outward axis, distance, yaw, pitch)
                IEnumerator Move(string name, float seconds, float alongA, float alongB, float dA, float dB, float yawA, float yawB, float pitchA, float pitchB)
                {
                    Debug.Log($"FB-SHOTS tide {name} {Time.realtimeSinceStartup - t0:0.0}");
                    float start = Time.realtimeSinceStartup;
                    while (true)
                    {
                        float k = Mathf.Clamp01((Time.realtimeSinceStartup - start) / seconds), e = k * k * (3 - 2 * k);
                        cam(wall + dir * Mathf.Lerp(alongA, alongB, e), Mathf.Lerp(dA, dB, e), outward + Mathf.Lerp(yawA, yawB, e), Mathf.Lerp(pitchA, pitchB, e));
                        if (k >= 1f) break;
                        yield return null;
                    }
                }
                // fb/tidemass (2026-12-29): the crowd tide (MireCrowd) on the same staging; stills tagged _after, or _before with
                // -perf-off tidecrowd (the old heap and its invented bodies)
                string tag = PerfFlags.OffTideCrowd ? "before" : "after";
                bool Has(string k) => !string.IsNullOrEmpty(only) && only.Contains(k);
                const float postA = 5.4f;   // the outworks (server stageTide: R + 4.2 .. R + 7.6 out from the wall's centre)
                IEnumerator Trio(string place, Vector3 at, float yaw)
                {
                    cam(at, 1.5f, yaw, 24f); yield return settle(1.2f); cam(at, 1.5f, yaw, 24f); yield return shot($"rc_tidemass_{place}_close_{tag}");
                    cam(at, 6.5f, yaw, -1f); yield return settle(1f); yield return shot($"rc_tidemass_{place}_tactical_{tag}");
                    cam(at, 17f, yaw, -1f); yield return settle(1.2f); yield return shot($"rc_tidemass_{place}_far_{tag}");
                    Debug.Log($"FB-SHOTS tidemass {place} crowd {mireBodies?.Crowd?.Count ?? -1} visible {mireBodies?.Crowd?.Visible ?? -1} t {Time.realtimeSinceStartup - t0:0.0}");
                }
                if (Has("tidemass"))
                {
                    // open ground ahead of the outworks as the front crosses it, the outworks (bunkers, the SAM site) as it breaks
                    // round them, then the wall once it piles on it
                    yield return settle(5f);
                    yield return Trio("open", wall + dir * 9.5f, outward + 20f);
                    yield return settle(4f);
                    yield return Trio("outworks", wall + dir * postA, outward + 35f);
                    yield return settle(6f);
                    yield return Trio("wall", wall + dir * .5f, outward + 70f);
                    yield break;
                }
                // fb/tideclean (2026-12-29; the user on a Brute at a base: the red-orange glow and the red rings "should be
                // removed"): the first Brute followed as in tidespecials, then held at close, mid and far zoom with the frame
                // rate over 4 s at each ("FB-SHOTS tideclean fps <zoom> <fps>"), then the same by night (forced)
                if (Has("tideclean"))
                {
                    yield return settle(6f);
                    float bx = 0, bz = 0;
                    for (int wt = 0; wt < 60 && (mireStrains == null || !mireStrains.TryFirst(0, out bx, out bz)); wt++) yield return settle(.25f);
                    if (mireStrains == null || !mireStrains.TryFirst(0, out bx, out bz)) { Debug.Log("FB-SHOTS tideclean no brute"); yield break; }
                    var bf = new Vector3(bx, 0, bz);
                    IEnumerator Follow(float seconds, float d0, float pitch0)
                    {
                        float st = Time.realtimeSinceStartup;
                        while (Time.realtimeSinceStartup - st < seconds)
                        {
                            if (mireStrains.TryFirst(0, out bx, out bz)) bf = Vector3.Lerp(bf, new Vector3(bx, 0, bz), Mathf.Min(1f, Time.deltaTime * 3f));
                            float e = (Time.realtimeSinceStartup - st) / seconds;
                            cam(bf, d0 * (1.15f - .25f * e), outward + 150f + 40f * e, pitch0 + 6f * e);
                            yield return null;
                        }
                    }
                    IEnumerator Fps(string zoom)
                    {
                        int frames = 0; float st = Time.realtimeSinceStartup;
                        while (Time.realtimeSinceStartup - st < 4f) { frames++; yield return null; }
                        Debug.Log($"FB-SHOTS tideclean fps {zoom} {frames / (Time.realtimeSinceStartup - st):0.0}");
                    }
                    foreach (var night in new[] { false, true })
                    {
                        string nt = night ? "_night" : "";
                        if (night) { fbForceNight = 1f; yield return settle(12f); }
                        yield return Follow(6.5f, 1.1f, 18f);
                        yield return shot("tc_brute_close" + nt);
                        if (!night) yield return Fps("close");
                        if (mireStrains.TryFirst(0, out bx, out bz)) bf = new Vector3(bx, 0, bz);
                        cam(bf, 5.5f, outward + 150f, 48f); yield return settle(.5f);
                        yield return shot("tc_brute_mid" + nt);
                        if (!night) yield return Fps("mid");
                        cam(bf, 14f, outward + 150f, 55f); yield return settle(.5f);
                        yield return shot("tc_brute_far" + nt);
                        if (!night) yield return Fps("far");
                    }
                    fbForceNight = -1f;
                    // the wind-up markers (HordeTelegraphs): the next ones filling, close and at play zoom
                    for (int ti = 0; ti < 3 && hordeTelegraphs != null; ti++)
                    {
                        float tx = 0, tz = 0, ts = Time.realtimeSinceStartup;
                        while (!hordeTelegraphs.TryFilling(time, out tx, out tz) && Time.realtimeSinceStartup - ts < 15f) yield return null;
                        if (!hordeTelegraphs.TryFilling(time, out tx, out tz)) { Debug.Log("FB-SHOTS tideclean no windup"); break; }
                        cam(new Vector3(tx, 0, tz), ti == 2 ? 4.5f : 1.6f, outward + 150f + ti * 40f, ti == 2 ? 45f : 30f);
                        yield return null; yield return null;
                        yield return shot("tc_tele_" + ti);
                    }
                    Debug.Log($"FB-SHOTS tide end {Time.realtimeSinceStartup - t0:0.0}");
                    yield break;
                }
                if (Has("tidespecials"))
                {
                    // from strain to strain, close, following each for ~6.5 s (Brute, Spitter, Bulwark, Delver once surfaced, Swarm)
                    yield return settle(6f);
                    string[] names = { "brute", "spitter", "bulwark", "delver", "swarm" };
                    float[] dist = { 1.1f, .9f, 1.2f, 1f, 1.8f };
                    for (int k = 0; k < names.Length; k++)
                    {
                        float x = 0, z = 0;
                        for (int wt = 0; wt < 40 && (mireStrains == null || !mireStrains.TryFirst(k, out x, out z)); wt++) yield return settle(.25f);
                        if (mireStrains == null || !mireStrains.TryFirst(k, out x, out z)) { Debug.Log("FB-SHOTS tidespecials no " + names[k]); continue; }
                        Debug.Log($"FB-SHOTS tide {names[k]} {Time.realtimeSinceStartup - t0:0.0}");
                        var focus = new Vector3(x, 0, z);
                        float start = Time.realtimeSinceStartup;
                        float dur = k == 4 ? 14f : 6.5f; bool dove = false;   // the Swarm's flock: long enough to see it dive on the guns and the AA tear it
                        while (Time.realtimeSinceStartup - start < dur)
                        {
                            if (mireStrains.TryFirst(k, out x, out z)) focus = Vector3.Lerp(focus, new Vector3(x, 0, z), Mathf.Min(1f, Time.deltaTime * 3f));
                            float e = (Time.realtimeSinceStartup - start) / dur;
                            if (k == 4 && !dove && Time.realtimeSinceStartup - start > 7f) { dove = true; yield return shot("rc_tidespecials_swarm_dive"); }
                            cam(focus, dist[k] * (1.15f - .25f * e), outward + 150f + 40f * e + k * 25f, 18f + 6f * e);
                            yield return null;
                        }
                        yield return shot("rc_tidespecials_" + names[k] + "_close");
                        // the middle (tactical) zoom: does it stand out of the dense horde at a glance?
                        if (mireStrains.TryFirst(k, out x, out z)) focus = new Vector3(x, 0, z);
                        cam(focus, 5.5f, outward + 150f + k * 25f, 48f);
                        yield return settle(.5f);
                        yield return shot("rc_tidespecials_" + names[k] + "_mid");
                        if (k == 4) { cam(focus, 14f, outward + 150f + k * 25f, 55f); yield return settle(.5f); yield return shot("rc_tidespecials_swarm_far"); }
                    }
                    Debug.Log($"FB-SHOTS tide end {Time.realtimeSinceStartup - t0:0.0}");
                    yield break;
                }
                if (Has("tideopen"))
                {
                    // tactical zoom over the open ground: the front from the pour to the outworks, the camera drifting with it
                    yield return Move("open", 32f, 14f, 5.5f, 6.8f, 6.2f, 10f, 40f, 40f, 36f);
                    Debug.Log($"FB-SHOTS tide end {Time.realtimeSinceStartup - t0:0.0}");
                    yield return shot("rc_tideopen_end_" + tag);
                    yield break;
                }
                cam(wall + dir * 2.2f, 7.5f, outward, 38f); yield return settle(2f);
                // the tide comes in across the open ground, seen from behind the wall and the army (~15 s to reach the line)
                yield return Move("approach", 13f, 2.2f, 1.6f, 7.5f, 6.2f, -6f, 8f, 38f, 34f);
                // the army's line fires into it at the wall's foot
                yield return Move("line", 15f, 1.6f, .6f, 6.2f, 4.6f, 8f, 30f, 34f, 30f);
                // the tide piles on the wall: from the side, low along the wall
                yield return Move("wall", 28f, .6f, 0f, 4.6f, 3.4f, 30f, 78f, 30f, 22f);
                // the base holds: tactical zoom over the walled city with the tide round it
                yield return Move("base", 10f, 0f, -2f, 3.4f, 8.5f, 78f, 110f, 22f, 44f);
                Debug.Log($"FB-SHOTS tide end {Time.realtimeSinceStartup - t0:0.0}");
                cam(home, 8f, outward + 110f, -1f); yield return settle(1f);
                yield return shot("rc_tidewalls_end");
            }
        }
    }
}
