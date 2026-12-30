using System;
using System.Collections;
using System.Reflection;
using Newtonsoft.Json.Linq;
using SE.Core.Units;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/infantryanim (2026-12-29) captures (server staging server/sim/devInfantryScenario.js; tools/fb-shots.mjs
    /// --scenario=infantry; the before frames with --perf-off=infantryanim,footmarks, same cameras; --extra=-ia-quick for the
    /// framing check alone). Real-speed clips for a window recording (the interface hidden), logged as "FB-SHOTS clip
    /// begin/end ia_name_tag utc ..." with every posture change and hit of the squad they frame as "FB-SHOTS event ia_name_tag
    /// posture|hit ... utc ..." (for frame-by-frame sheets): ia_walk_halt, ia_dig_in, ia_stance_front / _side (flat ground),
    /// ia_slope_side / _front (a slope), ia_stance_side_snow / ia_slope_side_snow (lying snow flattens the grass: the feet and
    /// knees show), ia_lane_grass / _mud / _snow (a squad, the repair drone team and an IFV crossing), ia_stance_night. Stills of
    /// the foxholes at close, combat, middle and far zoom in grass, mud, snow and sand, each posture front and side, flat and
    /// on the slope, and the lane; day and night. First the staging's candidate places are scored by the shrubs and trunks the
    /// client scattered on and round them (the server cannot see those) and the scene restaged on the clearest
    /// (fbinfantry@row,slope,sand; -ia-nopick keeps the first); close cameras turn (up to 90°, side views to either side) to
    /// the heading with the fewest trunks and shrubs in the line of sight. "FB-SHOTS perf infantry" lines give the frame time
    /// at each zoom.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        static FieldInfo iaChunks, iaUnderstory;   // the terrain's chunks and their shrub batches (ShrubPoints)

        IEnumerator InfantryShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            int Id(string k) => fbStage?[k]?.Type == JTokenType.Integer ? (int)fbStage[k] : -1;
            string tag = SE.Runtime.PerfFlags.OffInfantryAnim || SE.Runtime.PerfFlags.OffFootMarks ? "before" : "after";
            bool quick = opts.Has("ia-quick");
            var trees = new Unity.Mathematics.float3[512];
            var shrubs = new Unity.Mathematics.float4[1024];
            yield return PickClearest();
            var row = P(fbStage?["row"]);   // the heading the squads face (map x, z)
            float face = Mathf.Atan2(-row.x, row.z) * Mathf.Rad2Deg;     // the camera looking back at their faces
            float across = Mathf.Atan2(row.x, -row.z) * Mathf.Rad2Deg;   // looking along it: the lane runs across the frame
            var digAt = P(fbStage?["digAt"]); var stanceAt = P(fbStage?["stanceAt"]); var walkAt = P(fbStage?["walkAt"]); var laneAt = P(fbStage?["laneAt"]);
            var slope = fbStage?["slope"] as JObject; var sand = fbStage?["sand"] as JObject;
            int stance = Id("stance"), slopeSquad = Id("kneel");
            float t0 = Time.realtimeSinceStartup;
            // the heading near `want` (±90° in 15° steps; a side view also round the far side) whose line of sight to `at`
            // passes the fewest tree trunks and shrubs standing above it
            float Clear(Vector3 at, float want, float d, float pitch, bool mirror)
            {
                float eye = d * 1.34f, reach = Mathf.Min(4f, eye * Mathf.Cos(Mathf.Max(pitch, 5f) * Mathf.Deg2Rad));
                float tanP = Mathf.Tan(Mathf.Max(pitch, 3f) * Mathf.Deg2Rad);
                int n = terrain != null ? terrain.TreePoints(at.x, at.z, reach + .2f, trees) : 0;
                int ns = ShrubPoints(at, reach + .3f);
                float best = want, bestCost = float.MaxValue;
                for (int k = 0; k <= (mirror ? 25 : 12); k++)
                {
                    int kk = k % 13;
                    float off = (kk % 2 == 1 ? 1f : -1f) * ((kk + 1) / 2) * 15f, yaw = want + off + (k > 12 ? 180f : 0f);
                    float sx = Mathf.Sin(yaw * Mathf.Deg2Rad), sz = -Mathf.Cos(yaw * Mathf.Deg2Rad);   // the look direction on the map
                    float cost = Mathf.Abs(off) * .01f;
                    for (int i = 0; i < n; i++)
                    {
                        float tx = trees[i].x - at.x, tz = trees[i].y - at.z;
                        float along = -(tx * sx + tz * sz);   // toward the camera from the subject
                        if (along < -.12f || along > reach) continue;
                        float off2 = Mathf.Abs(tx * sz - tz * sx);
                        if (off2 < .1f + trees[i].z) cost += 1f + (along < .35f ? 2f : 0f);
                    }
                    for (int i = 0; i < ns; i++)
                    {
                        var b = shrubs[i];   // (x, z, radius, height)
                        float tx = b.x - at.x, tz = b.y - at.z;
                        float along = -(tx * sx + tz * sz);
                        if (along < -.1f - b.z || along > reach + b.z) continue;
                        if (Mathf.Abs(tx * sz - tz * sx) > .12f + b.z) continue;   // the squad's half width and the bush's
                        // over it at its near edge the line of sight to a man's chest stands this high
                        if (b.w > .035f + Mathf.Max(0f, along - b.z) * tanP) cost += 1f + (along < .35f ? 2f : 0f);
                    }
                    if (cost < bestCost) { bestCost = cost; best = yaw; }
                }
                return best;
            }
            void View(Vector3 at, float d, float want, float pitch, bool mirror = false) => cam(at, d, Clear(at, want, d, pitch, mirror), pitch);
            // the shrubs near `at` (x, z, radius, height): the terrain's understory batches, read by reflection (captures only)
            int ShrubPoints(Vector3 at, float r)
            {
                int n = 0;
                if (terrain == null || session?.World?.Grid == null) return 0;
                iaChunks ??= typeof(SE.Runtime.Landscape.TerrainRenderer).GetField("chunks", BindingFlags.Instance | BindingFlags.NonPublic);
                if (!(iaChunks?.GetValue(terrain) is Array all)) return 0;
                var g = session.World.Grid;
                foreach (var ch in all)
                {
                    if (ch == null) continue;
                    iaUnderstory ??= ch.GetType().GetField("Understory");
                    if (!(iaUnderstory?.GetValue(ch) is SE.Runtime.Rendering.InstanceBatch batch) || batch.Count == 0) continue;
                    var data = batch.Data;
                    for (int i = 0; i < batch.Count && n < shrubs.Length; i++)
                    {
                        var d = data[i];
                        float x = d.Row0.w, z = -d.Row2.w, dx = g.DxWrap(at.x, x), dz = z - at.z;
                        if (dx * dx + dz * dz > r * r) continue;
                        float width = Mathf.Sqrt(d.Row0.x * d.Row0.x + d.Row2.x * d.Row2.x), height = Mathf.Sqrt(d.Row0.y * d.Row0.y + d.Row1.y * d.Row1.y + d.Row2.y * d.Row2.y);
                        shrubs[n++] = new Unity.Mathematics.float4(at.x + dx, z, .45f * width, .75f * height);   // the shrub models stand about 1 across
                    }
                }
                return n;
            }
            int ShrubsNear(Vector3 at, float r)
            {
                int ns = ShrubPoints(at, r + .15f), k = 0;
                for (int i = 0; i < ns; i++) if (Vector2.Distance(new Vector2(shrubs[i].x, shrubs[i].y), new Vector2(at.x, at.z)) < r + shrubs[i].z) k++;
                return k;
            }
            // how cluttered a squad's place is: shrubs and trunks on or close round it (the nearer, the worse)
            float Clutter(Vector3 p)
            {
                float c = 0f;
                int ns = ShrubPoints(p, .9f);
                for (int i = 0; i < ns; i++)
                {
                    float dd = Mathf.Max(0f, Vector2.Distance(new Vector2(shrubs[i].x, shrubs[i].y), new Vector2(p.x, p.z)) - shrubs[i].z);
                    c += dd < .15f ? 3f : dd < .35f ? 1.5f : dd < .7f ? .4f : 0f;
                }
                int nt = terrain != null ? terrain.TreePoints(p.x, p.z, .8f, trees) : 0;
                for (int i = 0; i < nt; i++) c += Vector2.Distance(new Vector2(trees[i].x, trees[i].y), new Vector2(p.x, p.z)) < .3f ? 3f : 1f;
                return c;
            }
            // the staging's candidate places (cands: the row, the slope, the sand) scored by their clutter, and a restage on the
            // clearest (the server cannot see the scattered shrubs); off with -ia-nopick
            IEnumerator PickClearest()
            {
                if (!(fbStage?["cands"] is JObject cands) || !(fbStage?["picks"] is JArray picks) || opts.Has("ia-nopick")) yield break;
                float wait = Time.realtimeSinceStartup + 30f;
                while (terrain != null && terrain.DirtyCount > 0 && Time.realtimeSinceStartup < wait) yield return null;
                Vector3 Side(Vector3 c, Vector3 d, float s) => new Vector3(c.x - d.z * s, 0, c.z + d.x * s);
                var log = new System.Text.StringBuilder("FB-SHOTS infantry clutter (dirty chunks " + (terrain != null ? terrain.DirtyCount : -1) + ") row");
                int bestRow = 0; float bestCost = float.MaxValue;
                var rows = cands["row"] as JArray;
                for (int i = 0; rows != null && i < rows.Count; i++)
                {
                    Vector3 c = P(rows[i]), d = new Vector3((float)rows[i]["dx"], 0, (float)rows[i]["dz"]);
                    float cost = i * .25f;
                    foreach (float sd in new[] { -1f, 0f, 1.1f, 1.7f, 2.3f }) cost += Clutter(Side(c, d, sd)) * (sd == 0f ? 1.5f : 1f);
                    log.Append($" {cost:0.0}");
                    if (cost < bestCost) { bestCost = cost; bestRow = i; }
                }
                Vector3 rc = rows != null && rows.Count > 0 ? P(rows[bestRow]) : P(fbStage["field"]);
                int bestSlope = -1; bestCost = float.MaxValue; log.Append(" slope");
                var slopes = cands["slope"] as JArray;
                for (int i = 0; slopes != null && i < slopes.Count; i++)
                {
                    var sp = P(slopes[i]);
                    if (Vector3.Distance(sp, rc) < 3.5f) { log.Append(" near"); continue; }
                    float cost = Clutter(sp) * 1.5f - (float)slopes[i]["rise"] * 50f;   // a steeper slope is worth some clutter
                    log.Append($" {cost:0.0}");
                    if (cost < bestCost) { bestCost = cost; bestSlope = i; }
                }
                int bestSand = 0; bestCost = float.MaxValue; log.Append(" sand");
                var sands = cands["sand"] as JArray;
                for (int i = 0; sands != null && i < sands.Count; i++)
                {
                    float cost = Clutter(P(sands[i])) + i * .3f;
                    log.Append($" {cost:0.0}");
                    if (cost < bestCost) { bestCost = cost; bestSand = i; }
                }
                Debug.Log(log.ToString());
                if (bestRow == (int)picks[0] && bestSlope == (int)picks[1] && bestSand == (int)picks[2]) yield break;
                string key = $"fbinfantry@{bestRow},{Mathf.Max(0, bestSlope)},{bestSand}";
                bool done = false;
                net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = key }, r =>
                {
                    if (r.Raw?["scenario"]?["fb"] is JObject f) fbStage = f;
                    else Debug.Log("FB-SHOTS infantry restage " + key + ": " + r.Raw);
                    done = true;
                });
                wait = Time.realtimeSinceStartup + 10f;
                while (!done && Time.realtimeSinceStartup < wait) yield return null;
                Debug.Log("FB-SHOTS infantry restaged " + key);
                yield return settle(3f);
            }
            int TreesNear(Vector3 at, float r) => terrain != null ? terrain.TreePoints(at.x, at.z, r, trees) : 0;
            string Full(string name) => "ia_" + name + "_" + tag;
            void Mark(string name, bool begin) => Debug.Log($"FB-SHOTS clip {(begin ? "begin" : "end")} {Full(name)} utc {DateTime.UtcNow:O} t {Time.realtimeSinceStartup - t0:0.00}");
            // hold the camera s seconds (a clip); with a squad id, log its posture changes and hits as they show
            IEnumerator Hold(string name, float s, int watch = -1)
            {
                Mark(name, true);
                float until = Time.realtimeSinceStartup + s;
                int lastPosture = -1, lastHp = -1, frames = 0;
                while (Time.realtimeSinceStartup < until)
                {
                    if (watch >= 0 && session.Units.TryGet(watch, out var r))
                    {
                        int p = (int)UnitFlags.PostureOf(r.Flags);
                        if (lastPosture >= 0 && p != lastPosture) Debug.Log($"FB-SHOTS event {Full(name)} posture {(UnitFlags.Posture)lastPosture}>{(UnitFlags.Posture)p} utc {DateTime.UtcNow:O}");
                        if (lastHp >= 0 && r.Hp < lastHp) Debug.Log($"FB-SHOTS event {Full(name)} hit {lastHp - r.Hp} utc {DateTime.UtcNow:O}");
                        lastPosture = p; lastHp = r.Hp;
                    }
                    frames++;
                    yield return null;
                }
                Mark(name, false);
                Debug.Log($"FB-SHOTS clip fps {Full(name)} {frames / s:0.0}");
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
                View(at, .5f, yaw, 30f); yield return settle(1f); yield return Still(name + "_close"); if (perf) Perf("close");
                View(at, 1.2f, yaw, 36f); yield return settle(.5f); yield return Still(name + "_combat"); if (perf) Perf("combat");
                cam(at, 4f, yaw, -1f); yield return settle(1f); yield return Still(name + "_middle"); if (perf) Perf("middle");
                cam(at, 12f, yaw, -1f); yield return settle(1f); yield return Still(name + "_far"); if (perf) Perf("far");
            }
            // a squad on the stance round: each posture front-quarter and side, once it has settled in it
            IEnumerator Postures(string name, int id, Vector3 at, float faceYaw)
            {
                foreach (var (p, pname, held) in new[] { (UnitFlags.Posture.Cover, "kneel", 1.4f), (UnitFlags.Posture.Prone, "prone", 1.6f), (UnitFlags.Posture.Stand, "stand", 1.2f) })
                {
                    View(at, .5f, faceYaw + 35f, 20f);
                    yield return WhenPosture(id, p, held, 30f);
                    yield return Still(name + "_" + pname + "_front");
                    View(at, .42f, faceYaw + 90f, 8f, true); yield return settle(.2f); yield return Still(name + "_" + pname + "_side");
                }
            }
            // the interface off for the recording (the HUD's own F10 hide, Hud.Navigation.cs)
            void HideHud(bool on)
            {
                try { hud?.GetType().GetMethod("SetHudHidden", BindingFlags.Instance | BindingFlags.NonPublic)?.Invoke(hud, new object[] { on }); }
                catch (Exception e) { Debug.Log("FB-SHOTS infantry: hud " + e.Message); }
            }
            Debug.Log("FB-SHOTS infantry staged " + battleKey + " (" + tag + "): " + fbStage);
            Debug.Log("FB-SHOTS " + ShowcaseWeather("clear"));
            int keepTod = atmosphere.TimeOfDay;
            atmosphere.TimeOfDay = 1; atmosphere.GameplayMood();
            HideHud(true);
            float sface = face;
            Vector3 sp = stanceAt;
            if (slope != null) { sp = P(slope); float sf = (float)slope["facing"]; sface = Mathf.Atan2(-Mathf.Sin(sf), Mathf.Cos(sf)) * Mathf.Rad2Deg; }
            Debug.Log($"FB-SHOTS infantry trees within .5: dig {TreesNear(digAt, .5f)} stance {TreesNear(stanceAt, .5f)} walk {TreesNear(walkAt, .5f)} slope {TreesNear(sp, .5f)} lane {TreesNear(laneAt, 1.2f)}; shrubs within .3: dig {ShrubsNear(digAt, .3f)} stance {ShrubsNear(stanceAt, .3f)} walk {ShrubsNear(walkAt, .3f)} slope {ShrubsNear(sp, .3f)} sand {(sand != null ? ShrubsNear(P(sand), .3f) : -1)}");
            if (quick)
            {
                // the framing check: each subject at close and combat zoom
                foreach (var (n, at, y) in new[] { ("q_stance", stanceAt, face + 35f), ("q_dig", digAt, face + 25f), ("q_walk", walkAt, face + 20f), ("q_slope", sp, sface + 35f), ("q_lane", laneAt, across + 25f) })
                {
                    View(at, .5f, y, 20f); yield return settle(1.5f); yield return Still(n + "_close");
                    View(at, .42f, y + 55f, 8f, true); yield return settle(.3f); yield return Still(n + "_side");
                    View(at, 1.2f, y, 34f); yield return settle(.3f); yield return Still(n + "_combat");
                }
                if (sand != null) { var sa = P(sand); View(sa, 1.2f, face + 25f, 34f); yield return settle(2f); yield return Still("q_sand_combat"); }
                HideHud(false);
                yield break;
            }

            // a squad moving and halting, from the side (it walks 1.2 sideways and back every 8 s)
            View(walkAt, .85f, face + 20f, 14f); yield return settle(1.5f);
            yield return Hold("walk_halt", 17f);
            // the dig squad's first foxholes come about 18 s in: the men walk to their holes and dig
            View(digAt, .6f, face + 25f, 26f); yield return settle(.5f);
            yield return Hold("dig_in", 16f);
            // the stance squad on flat ground, one 24 s round front-quarter and one from the side
            View(stanceAt, .55f, face + 35f, 18f); yield return settle(.5f);
            yield return Hold("stance_front", 25f, stance);
            View(stanceAt, .42f, face + 90f, 8f, true); yield return settle(.3f);
            yield return Hold("stance_side", 25f, stance);
            // the same round on the slope
            if (slope != null)
            {
                Debug.Log($"FB-SHOTS infantry slope rise {(float)slope["rise"]:0.000} a hex");
                View(sp, .42f, sface + 90f, 8f, true); yield return settle(2f);
                yield return Hold("slope_side", 25f, slopeSquad);
                View(sp, .55f, sface + 35f, 18f); yield return settle(.3f);
                yield return Hold("slope_front", 25f, slopeSquad);
            }

            // stills: the grass foxholes (deeper since ~48 s) at four zooms and low, each posture flat and on the slope
            yield return Zooms("dig_grass", digAt, face + 25f, true);
            View(digAt, .4f, face + 70f, 12f); yield return settle(.5f); yield return Still("dig_grass_low");
            yield return Postures("flat", stance, stanceAt, face);
            if (slope != null) yield return Postures("slope", slopeSquad, sp, sface);
            if (sand != null)
            {
                var sa = P(sand);
                Debug.Log("FB-SHOTS infantry sand: " + (string)sand["kind"] + ", trees within .5: " + TreesNear(sa, .5f));
                View(sa, .5f, face + 25f, 30f); yield return settle(2f); yield return Still("dig_sand_close");
                View(sa, 1.2f, face + 25f, 36f); yield return settle(.5f); yield return Still("dig_sand_combat");
                View(sa, .4f, face + 70f, 12f); yield return settle(.5f); yield return Still("dig_sand_low");
            }

            // the foot-marks lane (a squad, the repair drone team, an IFV; 15 s a leg) and the foxholes on grass, mud and snow;
            // under the lying snow the stance round again from the side, flat and on the slope (the grass gives way: feet and knees show)
            foreach (var (weather, ground) in new[] { ("clear", "grass"), ("rain", "mud"), ("snowclear", "snow") })
            {
                Debug.Log("FB-SHOTS " + ShowcaseWeather(weather));
                View(laneAt, 1.6f, across + 25f, 30f); yield return settle(2f);
                yield return Hold("lane_" + ground, 16f);
                View(laneAt, .8f, across + 25f, 34f); yield return settle(.5f); yield return Still("lane_" + ground + "_close");
                View(laneAt, 1.6f, across + 25f, 30f); yield return settle(.5f); yield return Still("lane_" + ground + "_combat");
                if (ground != "grass")
                {
                    View(digAt, .5f, face + 25f, 30f); yield return settle(1f); yield return Still("dig_" + ground + "_close");
                    View(digAt, 1.2f, face + 25f, 36f); yield return settle(.5f); yield return Still("dig_" + ground + "_combat");
                }
                if (ground == "snow")
                {
                    View(stanceAt, .42f, face + 90f, 8f, true); yield return settle(1f);
                    yield return Hold("stance_side_snow", 25f, stance);
                    if (slope != null) { View(sp, .42f, sface + 90f, 8f, true); yield return settle(1f); yield return Hold("slope_side_snow", 25f, slopeSquad); }
                }
            }
            Debug.Log("FB-SHOTS " + ShowcaseWeather("clear"));

            // night
            atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
            View(stanceAt, .55f, face + 35f, 18f); yield return settle(2f);
            yield return Hold("stance_night", 25f, stance);
            yield return WhenPosture(stance, UnitFlags.Posture.Cover, 1.4f, 30f);
            yield return Still("flat_kneel_front_night");
            yield return Zooms("dig_grass_night", digAt, face + 25f, false);
            View(laneAt, .8f, across + 25f, 34f); yield return settle(.5f); yield return Still("lane_grass_close_night");
            atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
            HideHud(false);
        }
    }
}
