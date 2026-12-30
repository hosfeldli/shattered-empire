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
            float stagedAt = Time.realtimeSinceStartup;   // the staging's clock (the stance round, the dig, the walk legs run from it)
            string stageKey = "fbinfantry";
            yield return PickClearest();
            var row = P(fbStage?["row"]);   // the heading the squads face (map x, z)
            float face = Mathf.Atan2(-row.x, row.z) * Mathf.Rad2Deg;     // the camera looking back at their faces
            float across = Mathf.Atan2(row.x, -row.z) * Mathf.Rad2Deg;   // looking along it: the lane runs across the frame
            var digAt = P(fbStage?["digAt"]); var stanceAt = P(fbStage?["stanceAt"]); var walkAt = P(fbStage?["walkAt"]); var laneAt = P(fbStage?["laneAt"]);
            var slope = fbStage?["slope"] as JObject; var sand = fbStage?["sand"] as JObject;
            int stance = Id("stance"), slopeSquad = Id("kneel"), digSquad = Id("dig"), walkSquad = Id("walk");
            void Ids() { stance = Id("stance"); slopeSquad = Id("kneel"); digSquad = Id("dig"); walkSquad = Id("walk"); }
            float t0 = Time.realtimeSinceStartup;
            // the heading near `want` (±90° in 15° steps; a side view also round the far side) whose line of sight to `at`
            // passes the fewest tree trunks and shrubs standing above it
            float Clear(Vector3 at, float want, float d, float pitch, float alt = float.NaN)
            {
                float eye = d * 1.34f, reach = Mathf.Min(4f, eye * Mathf.Cos(Mathf.Max(pitch, 5f) * Mathf.Deg2Rad));
                float tanP = Mathf.Tan(Mathf.Max(pitch, 3f) * Mathf.Deg2Rad);
                int n = terrain != null ? terrain.TreePoints(at.x, at.z, reach + .2f, trees) : 0;
                int ns = ShrubPoints(at, reach + .3f);
                float best = want, bestCost = float.MaxValue;
                // with an alternative (the mirror view across the squad's facing) each is searched only ±45°
                bool two = !float.IsNaN(alt);
                int per = two ? 7 : 13;
                for (int k = 0; k < (two ? 2 * per : per); k++)
                {
                    int kk = k % per;
                    float off = (kk % 2 == 1 ? 1f : -1f) * ((kk + 1) / 2) * 15f, yaw = (k >= per ? alt : want) + off;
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
            void View(Vector3 at, float d, float want, float pitch, float alt = float.NaN) { float y = Clear(at, want, d, pitch, alt); cam(at, d, y, pitch); Light(y); }
            // the sun (the moon at night) from over the camera's shoulder, 40° to its right: the men lit from the front-side, never
            // against the light (the captures' own lighting; the cycle is off in captures)
            void Light(float camYaw) { if (atmosphere != null) atmosphere.SunAzimuth = camYaw + 40f; }
            // for the log: how the sun falls against the view (1: from straight behind the camera, 0: from the side, -1: into it)
            string LightNote()
            {
                var c = Camera.main;
                if (c == null || atmosphere == null) return "light ?";
                var sunF = Quaternion.Euler(Mathf.Max(0f, atmosphere.SunElevation), atmosphere.SunAzimuth, 0) * Vector3.forward;
                var a = new Vector2(c.transform.forward.x, c.transform.forward.z).normalized; var b = new Vector2(sunF.x, sunF.z).normalized;
                return $"sun azimuth {atmosphere.SunAzimuth:0} elevation {atmosphere.SunElevation:0}, behind-camera {Vector2.Dot(a, b):0.00}";
            }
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
                float chunksBy = Time.realtimeSinceStartup + 30f;
                while (terrain != null && terrain.DirtyCount > 0 && Time.realtimeSinceStartup < chunksBy) yield return null;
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
                // restaged even when the picks stand, so the clock here starts with the staging's
                stageKey = $"fbinfantry@{bestRow},{Mathf.Max(0, bestSlope)},{bestSand}";
                yield return Restage();
            }
            // the scene staged afresh on the picked places (every squad new: the dig, the walk legs and the round from the top)
            IEnumerator Restage()
            {
                bool done = false;
                string key = stageKey;
                net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = key }, r =>
                {
                    if (r.Raw?["scenario"]?["fb"] is JObject f) { fbStage = f; stagedAt = Time.realtimeSinceStartup; }
                    else Debug.Log("FB-SHOTS infantry restage " + key + ": " + r.Raw);
                    done = true;
                });
                float wait = Time.realtimeSinceStartup + 10f;
                while (!done && Time.realtimeSinceStartup < wait) yield return null;
                Debug.Log("FB-SHOTS infantry restaged " + key);
                yield return settle(3f);
            }
            float Since() => Time.realtimeSinceStartup - stagedAt;
            // until the staging's clock reads at least t
            IEnumerator Until(float t) { while (Since() < t) yield return null; }
            // until the 24 s stance round is at phase p (at most a round)
            IEnumerator AtPhase(float p) { float until = Time.realtimeSinceStartup + 24.5f; while (Mathf.Abs(Mathf.Repeat(Since() - p, 24f)) > .25f && Time.realtimeSinceStartup < until) yield return null; }
            int TreesNear(Vector3 at, float r) => terrain != null ? terrain.TreePoints(at.x, at.z, r, trees) : 0;
            string Full(string name) => "ia_" + name + "_" + tag;
            void Mark(string name, bool begin) => Debug.Log($"FB-SHOTS clip {(begin ? "begin" : "end")} {Full(name)} utc {DateTime.UtcNow:O} t {Time.realtimeSinceStartup - t0:0.00}");
            // hold the camera s seconds (a clip); with a squad id, log its posture changes and hits as they show
            // flame: the watched squad under a stand-in flame weapon, so a man it loses dies burning (UnitRenderer.CaptureFlame)
            IEnumerator Hold(string name, float s, int watch = -1, bool flame = false)
            {
                Mark(name, true);
                float until = Time.realtimeSinceStartup + s;
                int lastPosture = -1, lastHp = -1, lastDug = -1, frames = 0;
                while (Time.realtimeSinceStartup < until)
                {
                    if (flame && watch >= 0) units?.CaptureFlame(watch);
                    if (watch >= 0 && session.Units.TryGet(watch, out var r))
                    {
                        int p = (int)UnitFlags.PostureOf(r.Flags);
                        if (lastPosture >= 0 && p != lastPosture) Debug.Log($"FB-SHOTS event {Full(name)} posture {(UnitFlags.Posture)lastPosture}>{(UnitFlags.Posture)p} utc {DateTime.UtcNow:O}");
                        if (lastHp >= 0 && r.Hp < lastHp) Debug.Log($"FB-SHOTS event {Full(name)} hit {lastHp - r.Hp} utc {DateTime.UtcNow:O}");
                        int dug = UnitFlags.Dug(r.Flags);
                        if (lastDug >= 0 && dug != lastDug) Debug.Log($"FB-SHOTS event {Full(name)} dig {lastDug}>{dug} utc {DateTime.UtcNow:O}");
                        lastPosture = p; lastHp = r.Hp; lastDug = dug;
                    }
                    frames++;
                    yield return null;
                }
                Mark(name, false);
                Debug.Log($"FB-SHOTS clip fps {Full(name)} {frames / s:0.0}");
            }
            IEnumerator Still(string name) => shot(Full(name));
            // close on one man of squad id (the one nearest the camera) for s seconds, his middle on the view's axis: the camera
            // follows him (eased) and his own moments are logged as events for the per-event clips and sheets: the squad's
            // posture changes, hits and dig level, his flinch starting (with the stance he is in), his setting off and pulling up
            // side: the camera this many degrees off the squad's live front (either way, whichever is clearer), so he is seen
            // from the side-front whichever way the squad has turned
            IEnumerator Man(string name, int id, float s, float side, float d = .24f, float pitch = 15f, bool byHole = false)
            {
                if (units == null || !units.TryGetPosition(session.Units, id, out var c2)) { Debug.Log("FB-SHOTS infantry: no squad " + id + " for " + name); yield break; }
                var centre = new Vector3(c2.x, 0, c2.y);
                float front = face;
                if (units.TryGetFacing(session.Units, id, out float facing)) front = -facing * Mathf.Rad2Deg;
                float yaw = Clear(centre, front + side, d, pitch, front - side);
                float sx = Mathf.Sin(yaw * Mathf.Deg2Rad), sz = -Mathf.Cos(yaw * Mathf.Deg2Rad);   // the look direction on the map
                cam(centre, d, yaw, pitch); Light(yaw);
                yield return settle(.4f);   // in view, so its men are drawn (and placed) man for man
                // the man nearest the camera (byHole: the one whose foxhole-to-be is, the squad digging in where it stands, as
                // UnitRenderer.DugHole lays them out: nobody digs in between him and the camera)
                int man = -1; float best = float.MinValue;
                Vector2 hole = default;
                float fsn = Mathf.Sin(facing), fcs = Mathf.Cos(facing);
                for (int f = 0; f < 12; f++)
                {
                    if (!units.TryGetMan(session.Units, id, f, out var mf, out _)) continue;
                    var o = SE.Runtime.Military.UnitRenderer.DugSpot(f, 12, id);
                    var at = byHole ? new Vector2(c2.x + o.x * fcs + o.y * fsn, c2.y - o.x * fsn + o.y * fcs) : mf;
                    float toward = -((at.x - c2.x) * sx + (at.y - c2.y) * sz);
                    if (toward > best) { best = toward; man = f; hole = at; }
                }
                if (man < 0) { Debug.Log("FB-SHOTS infantry: no man drawn in " + id + " for " + name); yield break; }
                // the focus on the ground beyond his feet where the view ray passes his middle (.03 up), so his middle is mid-frame:
                // on a slope rising away the focus comes in closer (the camera is set on the ground height at the focus)
                float tanP = Mathf.Tan(pitch * Mathf.Deg2Rad);
                Vector3 Aim(Vector2 m)
                {
                    float aimA0 = .03f / tanP, aimRise = (session.World.GroundHeight(m.x + sx * aimA0, m.y + sz * aimA0) - session.World.GroundHeight(m.x, m.y)) / aimA0;
                    float aimA = Mathf.Clamp(.03f / Mathf.Max(.05f, tanP + aimRise), 0f, .3f);   // the ground taken as a plane rising `rise` along the view
                    return new Vector3(m.x + sx * aimA, 0, m.y + sz * aimA);
                }
                units.TryGetMan(session.Units, id, man, out var m0, out _);
                Vector3 focus = Aim(byHole ? hole : m0);
                cam(focus, d, yaw, pitch); Light(yaw);
                yield return settle(.3f);
                Debug.Log($"FB-SHOTS infantry {Full(name)}: man {man} of squad {id}, yaw {yaw:0} (front {front:0}, side {side:0}), {LightNote()}");
                Mark(name, true);
                float until = Time.realtimeSinceStartup + s, lastAge = 1e6f, still = 0f, moved = 0f;
                int lastPosture = -1, lastHp = -1, lastDug = -1;
                bool walking = false, chasing = false;
                Vector2 prev = m0;
                while (Time.realtimeSinceStartup < until)
                {
                    float dt = Mathf.Max(Time.unscaledDeltaTime, 1e-4f);
                    string utc = DateTime.UtcNow.ToString("O");
                    if (session.Units.TryGet(id, out var r))
                    {
                        int p = (int)UnitFlags.PostureOf(r.Flags), dug = UnitFlags.Dug(r.Flags);
                        if (lastPosture >= 0 && p != lastPosture) Debug.Log($"FB-SHOTS event {Full(name)} posture {(UnitFlags.Posture)lastPosture}>{(UnitFlags.Posture)p} utc {utc}");
                        if (lastHp >= 0 && r.Hp < lastHp) Debug.Log($"FB-SHOTS event {Full(name)} hit {lastHp - r.Hp} utc {utc}");
                        if (lastDug >= 0 && dug != lastDug) Debug.Log($"FB-SHOTS event {Full(name)} dig {lastDug}>{dug} utc {utc}");
                        lastPosture = p; lastHp = r.Hp; lastDug = dug;
                    }
                    if (units.TryGetMan(session.Units, id, man, out var m, out float age))
                    {
                        if (age < lastAge - .05f && age < .25f) Debug.Log($"FB-SHOTS event {Full(name)} flinch {PostureOf(id)} utc {utc}");
                        lastAge = age;
                        float speed = (m - prev).magnitude / dt; prev = m;
                        if (speed > .03f) { moved += dt; still = 0f; } else { still += dt; moved = 0f; }
                        if (!walking && moved > .15f) { walking = true; Debug.Log($"FB-SHOTS event {Full(name)} start utc {utc}"); }
                        else if (walking && still > .3f) { walking = false; Debug.Log($"FB-SHOTS event {Full(name)} stop utc {utc}"); }
                        // a lazy follow: the camera holds still while he shuffles within the middle of the frame (so the
                        // ground under his feet stays put and a slide would show), and eases after him once he walks off
                        var off = Aim(m) - focus; off.y = 0f;
                        if (!chasing && off.magnitude > d * .2f) chasing = true;
                        if (chasing)
                        {
                            focus = Vector3.Lerp(focus, Aim(m), 1f - Mathf.Exp(-dt / .3f));
                            if (off.magnitude < d * .03f && !walking) chasing = false;
                            cam(focus, d, yaw, pitch);
                        }
                    }
                    yield return null;
                }
                Mark(name, false);
            }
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
                Light(yaw); cam(at, 4f, yaw, -1f); yield return settle(1f); yield return Still(name + "_middle"); if (perf) Perf("middle");
                cam(at, 12f, yaw, -1f); yield return settle(1f); yield return Still(name + "_far"); if (perf) Perf("far");
            }
            // a squad on the stance round: each posture front-quarter and side, once it has settled in it
            IEnumerator Postures(string name, int id, Vector3 at, float faceYaw)
            {
                foreach (var (p, pname, held) in new[] { (UnitFlags.Posture.Cover, "kneel", 1.4f), (UnitFlags.Posture.Prone, "prone", 1.6f), (UnitFlags.Posture.Stand, "stand", 1.2f) })
                {
                    View(at, .42f, faceYaw + 35f, 20f);
                    yield return WhenPosture(id, p, held, 30f);
                    yield return Still(name + "_" + pname + "_front");
                    View(at, .3f, faceYaw + 65f, 8f, faceYaw - 65f); yield return settle(.2f); yield return Still(name + "_" + pname + "_side");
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
            if (opts.Has("ia-lighttest"))
            {
                // which way the sun's azimuth turns against the camera's yaw: four stills a quarter turn apart, with the vectors
                float y = Clear(stanceAt, face + 35f, .5f, 20f);
                cam(stanceAt, .5f, y, 20f);
                Light dir = null;
                foreach (var l in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None)) if (l.type == LightType.Directional) { dir = l; break; }
                foreach (int k in new[] { 0, 90, 180, 270 })
                {
                    atmosphere.SunAzimuth = y + k; yield return settle(.8f);
                    var cf = Camera.main != null ? Camera.main.transform.forward : Vector3.zero;
                    Debug.Log($"FB-SHOTS infantry light test yaw {y:0} +{k}: camera fwd {cf} sun fwd {(dir != null ? dir.transform.forward.ToString() : "none")} azimuth {atmosphere.SunAzimuth:0}");
                    yield return Still("lt_" + k);
                }
                foreach (float dd in new[] { .3f, .2f, .14f })
                {
                    yield return Man("lt_man_" + (int)(dd * 100), stance, 1f, 60f, dd);
                    var c = Camera.main;
                    if (c != null && units.TryGetMan(session.Units, stance, 0, out var m0, out _))
                        Debug.Log($"FB-SHOTS infantry light test d {dd}: rts {rts.Distance:0.000} fov {c.fieldOfView:0.0} near {c.nearClipPlane:0.000} eye {c.transform.position} man0 map {m0} ground {session.World.GroundHeight(m0.x, m0.y):0.000}");
                    yield return Still("lt_man_" + (int)(dd * 100));
                }
                HideHud(false);
                yield break;
            }
            if (quick)
            {
                // the framing check: each subject at close and combat zoom
                foreach (var (n, at, y) in new[] { ("q_stance", stanceAt, face + 35f), ("q_dig", digAt, face + 25f), ("q_walk", walkAt, face + 20f), ("q_slope", sp, sface + 35f), ("q_lane", laneAt, across + 25f) })
                {
                    View(at, .5f, y, 20f); yield return settle(1.5f); yield return Still(n + "_close");
                    View(at, .3f, y + 55f, 8f, y - 55f); yield return settle(.3f); yield return Still(n + "_side");
                    View(at, 1.2f, y, 34f); yield return settle(.3f); yield return Still(n + "_combat");
                }
                if (sand != null) { var sa = P(sand); View(sa, 1.2f, face + 25f, 34f); yield return settle(2f); yield return Still("q_sand_combat"); }
                yield return Man("q_man_stance", stance, 2f, 60f); yield return Still("q_man_stance");
                yield return Man("q_man_walk", walkSquad, 2f, 75f); yield return Still("q_man_walk");
                HideHud(false);
                yield break;
            }

            // one man close (the staging's clock: the dig squad's first holes about 18.5 s in, deeper about 48.5 s in; the walk
            // squad sets off every 8 s; the stance round every 24 s): digging in, setting off and pulling up
            yield return Man("man_dig", digSquad, Mathf.Max(20f, 31f - Since()), 60f, .24f, 15f, true);
            yield return Man("man_walk", walkSquad, 15f, 75f);
            // the dig squad's holes deepening (about 48.5 s), the squad at close zoom
            View(digAt, .55f, face + 25f, 24f); yield return settle(.3f);
            yield return Hold("dig_deepen", Mathf.Max(8f, 57f - Since()), digSquad);
            // the walk squad setting off and halting, the whole squad, until the next round begins
            View(walkAt, .85f, face + 20f, 14f); yield return settle(.3f);
            yield return Hold("walk_halt", Mathf.Max(9f, Mathf.Ceil(Since() / 24f) * 24f - .6f - Since()));
            // one man of the stance squad through two rounds (stand, kneel, prone, kneel, stand, a dive; two hits in each stance,
            // about half the men flinching at each), front-side; then the whole squad, front-quarter and side
            yield return Man("man_stance", stance, 48.5f, 65f);
            View(stanceAt, .45f, face + 35f, 18f); yield return settle(.3f);
            yield return Hold("stance_front", 25f, stance);
            View(stanceAt, .3f, face + 65f, 8f, face - 65f); yield return settle(.3f);
            yield return Hold("stance_side", 25f, stance);
            // the same round on the slope (its squad takes the small hits: a few men flinch at each)
            if (slope != null)
            {
                Debug.Log($"FB-SHOTS infantry slope rise {(float)slope["rise"]:0.000} a hex");
                yield return Man("man_slope", slopeSquad, 25f, 70f, .24f, 12f);
                View(sp, .3f, sface + 65f, 8f, sface - 65f); yield return settle(.3f);
                yield return Hold("slope_side", 25f, slopeSquad);
                View(sp, .45f, sface + 35f, 18f); yield return settle(.3f);
                yield return Hold("slope_front", 25f, slopeSquad);
            }

            // stills: the grass foxholes (deep by now) at four zooms and low, each posture flat and on the slope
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

            // the foot-marks lane (a squad, the repair drone team and an IFV crossing 3.2 and back, 15 s a leg: tracks behind the
            // IFV only) and the foxholes on grass, mud and snow; under the lying snow one man and the squad through the round
            // again (the grass gives way: the feet and the knee show)
            foreach (var (weather, ground) in new[] { ("clear", "grass"), ("rain", "mud"), ("snowclear", "snow") })
            {
                Debug.Log("FB-SHOTS " + ShowcaseWeather(weather));
                if (ground == "mud" && showcaseWeather != null)
                {
                    // just after the rain: the ground soaked (mud), the sky clearing, so the men and the ground are lit
                    for (int i = 0; i < showcaseWeather.Cloud.Length; i++) { showcaseWeather.Cloud[i] = 60; showcaseWeather.Rain[i] = 0; }
                    showcaseWeather.Version = ++showcaseWeatherVersion; session.Weather = showcaseWeather; session.WeatherRevision++;
                    Debug.Log("FB-SHOTS weather: after the rain (wet ground, clearing sky)");
                }
                View(laneAt, 1.8f, across + 25f, 30f); yield return settle(2f);
                yield return Hold("lane_" + ground, 20f);
                View(laneAt, .8f, across + 25f, 34f); yield return settle(.5f); yield return Still("lane_" + ground + "_close");
                View(laneAt, 1.6f, across + 25f, 30f); yield return settle(.5f); yield return Still("lane_" + ground + "_combat");
                if (ground != "grass")
                {
                    View(digAt, .5f, face + 25f, 30f); yield return settle(1f); yield return Still("dig_" + ground + "_close");
                    View(digAt, 1.2f, face + 25f, 36f); yield return settle(.5f); yield return Still("dig_" + ground + "_combat");
                }
                if (ground == "snow")
                {
                    yield return Man("man_stance_snow", stance, 25f, 75f, .24f, 12f);
                    View(stanceAt, .3f, face + 65f, 8f, face - 65f); yield return settle(.3f);
                    yield return Hold("stance_side_snow", 25f, stance);
                    if (slope != null) { View(sp, .3f, sface + 65f, 8f, sface - 65f); yield return settle(.3f); yield return Hold("slope_side_snow", 25f, slopeSquad); }
                }
            }
            Debug.Log("FB-SHOTS " + ShowcaseWeather("clear"));

            // the whole dig squad digging in (staged afresh: its first holes about 18.5 s in)
            yield return Restage(); Ids();
            View(digAt, .6f, face + 25f, 26f); yield return settle(.3f);
            yield return Hold("dig_in", Mathf.Max(20f, 34f - Since()), digSquad);
            // the burning death: the stance squad loses a man every third round, 19 s in (the first 67 s after the staging),
            // here under a stand-in flame weapon; front-side, close
            yield return Until(65f);
            float bfront = units.TryGetFacing(session.Units, stance, out float bfacing) ? -bfacing * Mathf.Rad2Deg : face;
            View(stanceAt, .4f, bfront + 40f, 16f, bfront - 40f); yield return settle(.3f);
            yield return Hold("burn_death", 6.5f, stance, true);

            // night
            atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
            View(stanceAt, .45f, face + 35f, 18f); yield return settle(2f);
            yield return Hold("stance_night", 25f, stance);
            yield return WhenPosture(stance, UnitFlags.Posture.Cover, 1.4f, 30f);
            yield return Still("flat_kneel_front_night");
            yield return Man("man_stance_night", stance, 25f, 60f);
            yield return Zooms("dig_grass_night", digAt, face + 25f, false);
            View(laneAt, .8f, across + 25f, 34f); yield return settle(.5f); yield return Still("lane_grass_close_night");
            atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
            HideHud(false);
        }
    }
}
