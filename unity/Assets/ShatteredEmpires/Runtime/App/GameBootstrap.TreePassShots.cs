using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using SE.Runtime.Rendering;
using SE.Runtime.Landscape;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/treepass (2026-12-30) captures. Group 'treepass' of the feedback shots on the reference staging
    /// (tools/fb-shots.mjs --scenario=ref --biomes=temperate --only=treepass --vsync=0): on a cleared meadow near your base
    /// today's models (F3 on FoliageAtlas2) stand beside the new ones (F4 on the leaf sprays) at the same size, turn and tint, so
    /// each frame is its own comparison. Names tp_&lt;plot&gt;_&lt;zoom&gt;_&lt;light&gt;:
    ///   row    left to right: today's oak, the new oak, today's bush, the new bush
    ///   today / new   the same small wood (16 oaks, 26 bushes) with one or the other
    ///   zoom   close (2.3), combat (5.5), far (21); light: sun (sunlit side), shade (the shaded side toward the camera), night
    /// "FB-SHOTS perf treepass" lines: frame rate and GPU ms of the wood with today's models, the new ones and none, in turn.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        sealed class TreePassStage : MonoBehaviour
        {
            public readonly List<InstanceBatch> Show = new List<InstanceBatch>();
            void Update() { foreach (var b in Show) b.Draw(); }
        }

        /// <summary>
        /// Group 'treeseason' on the same staging: the real forest edge nearest your base in summer, autumn, a bare winter and the snowy
        /// north (ts_&lt;season&gt;_&lt;zoom&gt;: close 2.2, combat 5.5, far 18, high 45: the hi, Lo and impostor bands), summer also by night, and a
        /// selected squad under the crowns (ts_cutout). Run it with and without -perf-off treepass for the comparison set. With
        /// -tp-perfonly: the frame time over the wood at close, middle and far instead ("FB-SHOTS perf treeseason" lines).
        /// </summary>
        IEnumerator TreeSeasonShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var w = session.World; var g = w.Grid;
            Vector3 P(Newtonsoft.Json.Linq.JToken t) => t is Newtonsoft.Json.Linq.JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            var home = P(fbStage?["home"]);
            bool OpenNear(int t) { for (int d = 0; d < 6; d++) { int n = g.Nb[t * 6 + d]; if (n >= 0 && w.Known[n] != 0 && (w.Biome[n] == 2 || w.Biome[n] == 3)) return true; } return false; }
            int WoodsRound(int t) { int c = 0; for (int d = 0; d < 6; d++) { int n = g.Nb[t * 6 + d]; if (n >= 0 && w.Biome[n] == 4) c++; } return c; }
            int ft = -1; float best = float.MaxValue;
            for (int t = 0; t < g.N; t++)
            {
                if (w.Known[t] == 0 || w.Biome[t] != 4 || !OpenNear(t)) continue;
                float dx = g.DxWrap(home.x, g.CenterX(t)), dz = g.CenterZ(t) - home.z, dd = Mathf.Sqrt(dx * dx + dz * dz) - 4f * WoodsRound(t);
                if (dd < best) { best = dd; ft = t; }
            }
            if (ft < 0) { Debug.Log("FB-SHOTS treeseason: no forest edge"); yield break; }
            var at = new Vector3(g.CenterX(ft), 0, g.CenterZ(ft));
            Debug.Log($"FB-SHOTS treeseason forest edge hex {ft} at {at.x:0.0},{at.z:0.0}, sprays {FoliageSprays.On}");
            if (opts.Has("tp-perfonly"))
            {
                var timing = new FrameTiming[1];
                foreach (var (zoom, d) in new[] { ("close", 5.5f), ("middle", 18f), ("far", 60f), ("close", 5.5f), ("middle", 18f), ("far", 60f) })
                {
                    cam(at, d, 150f, -1f); yield return settle(1.2f);
                    float t0 = Time.realtimeSinceStartup; int frames = 0, timed = 0; double sum = 0;
                    while (Time.realtimeSinceStartup - t0 < 3f)
                    {
                        frames++; FrameTimingManager.CaptureFrameTimings();
                        if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0) { sum += timing[0].gpuFrameTime; timed++; }
                        yield return null;
                    }
                    Debug.Log($"FB-SHOTS perf treeseason {zoom}: gpu {(timed > 0 ? sum / timed : 0):0.00} ms, {frames / (Time.realtimeSinceStartup - t0):0.0} fps, trees {terrain.TreeInstancesDrawn}");
                }
                yield break;
            }
            int keepSeason = terrain.Season, keepLook = terrain.Look, keepTod = atmosphere.TimeOfDay;
            float keepHeight = terrain.TreeHeight;
            IEnumerator Zooms(string name)
            {
                foreach (var (zoom, d, pitch) in new[] { ("close", 2.2f, 24f), ("combat", 5.5f, -1f), ("far", 18f, -1f), ("high", 45f, -1f) })
                {
                    cam(at, d, 150f, pitch); yield return settle(1f); cam(at, d, 150f, pitch);
                    yield return shot("ts_" + name + "_" + zoom);
                }
            }
            string only = "," + opts.Get("ts-only", "") + ",";
            foreach (var (name, season, look) in new[] { ("summer", 0, BiomeLook.Temperate), ("autumn", 1, BiomeLook.Temperate), ("winter", 2, BiomeLook.Temperate), ("snow", 2, BiomeLook.Boreal) })
            {
                if (only != ",," && !only.Contains("," + name + ",")) continue;
                terrain.SetMapStyle(season, keepHeight, look);
                atmosphere.Biome = look; atmosphere.Season = season; atmosphere.GameplayMood();
                cam(at, 45f, 150f, -1f); yield return settle(2f); cam(at, 5.5f, 150f, -1f); yield return settle(3f);
                yield return Zooms(name);
                if (season == 0)
                {
                    atmosphere.TimeOfDay = 3; atmosphere.GameplayMood(); yield return settle(1.5f);
                    yield return Zooms("night");
                    atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                    yield return Cutouts();
                }
            }
            if (only.Contains(",cut,")) yield return Cutouts();
            IEnumerator Cutouts()
            {
                {
                    if (fbStage?["forestEdge"] is Newtonsoft.Json.Linq.JObject fe && fbStage?["edgeUnits"] is Newtonsoft.Json.Linq.JArray us && us.Count > 0)
                    {
                        var fp = new Vector3((float)fe["x"], 0, (float)fe["z"]); var op = new Vector3((float)fe["ox"], 0, (float)fe["oz"]);
                        float into = Mathf.Atan2(g.DxWrap(op.x, fp.x), op.z - fp.z) * Mathf.Rad2Deg;
                        for (int k = 0; k < 6; k++)
                        {
                            // from the wood's side: some of these look at the squad through broadleaf crowns; not selected (silhouettes), then selected (cutout)
                            cam(Vector3.Lerp(fp, op, .1f), 3.2f, into + 30f + k * 60f, 34f);
                            units.Selected.Clear(); yield return settle(1.5f); yield return shot("ts_xray" + k);
                            foreach (var id in us) units.Selected.Add((int)id);
                            yield return settle(1.5f); yield return shot("ts_cutout" + k);
                        }
                        units.Selected.Clear();
                    }
                }
            }
            terrain.SetMapStyle(keepSeason, keepHeight, keepLook);
            atmosphere.Biome = keepLook; atmosphere.Season = keepSeason; atmosphere.GameplayMood();
            rts.PitchOverride = -1f;
        }

        /// <summary>One clip: `seconds` of game time at 30 frames a second into dir/clip_name (f_000.jpg ..). lockstep: the client's clock waits for each
        /// frame (client-side things only); otherwise frames are taken as they come, on the server's clock (the log gives the real rate).</summary>
        IEnumerator TreeClip(string dir, string name, float seconds, bool lockstep, Action<float> eachFrame = null)
        {
            string cd = Path.Combine(dir, "clip_" + name);
            Directory.CreateDirectory(cd);
            const int Rate = 30, W = 1280, H = 720;
            int keep = Time.captureFramerate, n = Mathf.RoundToInt(seconds * Rate);
            if (lockstep) Time.captureFramerate = Rate;
            yield return null; yield return null;
            float t0 = Time.realtimeSinceStartup, g0 = Time.time;
            int k = 0;
            for (; k < n && (lockstep || Time.realtimeSinceStartup - t0 < seconds); k++)
            {
                eachFrame?.Invoke(Time.time - g0);
                var px = RenderShot(W, H);
                string path = Path.Combine(cd, $"f_{k:000}.jpg");
                System.Threading.Tasks.Task.Run(() => { try { File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(px, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, W, H, 0, 90)); } catch (Exception e) { Debug.Log("FB-SHOTS clip frame: " + e.Message); } });
                yield return null;
            }
            Debug.Log($"FB-SHOTS tree clip {name}: {k} frames in {Time.realtimeSinceStartup - t0:0.00} s");
            Time.captureFramerate = keep;
            yield return null;
        }

        /// <summary>
        /// --only=treefall (reference staging): one tree of every kind felled where it stands, from the side, as a hull's push fells it
        /// (TerrainRenderer.Fell), at 30 frames a second: clip_fall_&lt;kind&gt;; a charred one, one seen from the middle band (the Lo model), one
        /// from behind the vehicle, and bushes going under.
        /// </summary>
        IEnumerator TreeFallShots(Action<Vector3, float, float, float> cam, Func<float, IEnumerator> settle, string dir)
        {
            var home = fbStage?["home"] is Newtonsoft.Json.Linq.JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            string only = "," + opts.Get("tf-only", "") + ",";
            int keepSeason = terrain.Season, keepLook = terrain.Look;
            var kept = session.Battlefield;
            var runs = new (string name, int species, bool boreal, bool burnt, float d, float side, float pitch, bool bushes)[]
            {
                ("oak", 2, false, false, 1.5f, 90f, 14f, false), ("broadleaf", 0, false, false, 1.5f, 90f, 14f, false), ("poplar", 3, false, false, 1.6f, 90f, 14f, false),
                ("pine", 1, false, false, 1.5f, 90f, 14f, false), ("oak_combat", 2, false, false, 5.5f, 50f, -1f, false), ("oak_middle", 2, false, false, 15f, 90f, -1f, false),
                ("bushes", 0, false, false, 1.5f, 60f, 26f, true), ("burnt", 2, false, true, 1.5f, 90f, 14f, false), ("burnt2", 0, false, true, 1.6f, 90f, 14f, false), ("birch", 0, true, false, 1.5f, 90f, 14f, false),
            };
            var g = session.World.Grid;
            int keepTod = atmosphere.TimeOfDay;
            atmosphere.TimeOfDay = 1; atmosphere.GameplayMood();   // day
            foreach (var r in runs)
            {
                if (only != ",," && !only.Contains("," + r.name + ",")) continue;
                if (r.boreal && terrain.Look != BiomeLook.Boreal) { terrain.SetMapStyle(0, terrain.TreeHeight, BiomeLook.Boreal); atmosphere.Biome = BiomeLook.Boreal; atmosphere.GameplayMood(); cam(home, 45f, 150f, -1f); yield return settle(4f); }
                int thick = 0; SE.Runtime.Rendering.InstanceData tree;
                float away = r.bushes ? ((thick = terrain.BushNear(home.x, home.z, out tree)) > 0 ? 1f : -1f) : terrain.TreeNear(r.species, home.x, home.z, .42f, 2, out tree);
                // not beside a ruin (its walls stood before the camera): from further out all round until one stands clear
                bool ByRuin(in SE.Runtime.Rendering.InstanceData q) { int tq = g.TileAt(q.Row0.w, -q.Row2.w); if (city.Ruins.ContainsKey(tq)) return true; for (int d = 0; d < 6; d++) if (city.Ruins.ContainsKey(g.Neighbor(tq, d))) return true; return false; }
                for (int k = 0; k < 24 && !r.bushes && away >= 0f && ByRuin(tree); k++)
                    away = terrain.TreeNear(r.species, home.x + Mathf.Cos(k * .785f) * (6f + k * .5f), home.z + Mathf.Sin(k * .785f) * (6f + k * .5f), .42f, 2, out tree);
                if (away < 0f) { Debug.Log("FB-SHOTS treefall: no " + r.name); continue; }
                var at = new Vector3(tree.Row0.w, 0, -tree.Row2.w);
                if (r.burnt)
                {
                    int t = g.TileAt(at.x, at.z);
                    var rows = new List<SE.Core.Protocol.BurntRecord> { new SE.Core.Protocol.BurntRecord { Tile = t, Stage = 1, Dir = -1, Burnt = true } };
                    for (int d = 0; d < 6; d++) { int n = g.Neighbor(t, d); if (n >= 0) rows.Add(new SE.Core.Protocol.BurntRecord { Tile = n, Stage = 1, Dir = -1, Burnt = true }); }
                    var ash = new SE.Core.Protocol.BattlefieldState { Burnt = rows.ToArray() };
                    session.Battlefield = ash; session.BattlefieldRevision++;
                    // every tree burns first (its own clock, up to 8 + 34 s): wait until they stand black
                    cam(at, 3f, 150f, 30f);
                    for (float until = Time.time + 48f; Time.time < until;) { if (session.Battlefield != ash) { session.Battlefield = ash; session.BattlefieldRevision++; } yield return null; }
                }
                // it falls toward the open side: away from the nearest other trees
                float angle = 0f, score = float.MinValue;
                for (int k = 0; k < 12; k++)
                {
                    float a = k * Mathf.PI / 6f, s = 0f;
                    for (int q = 1; q <= 2; q++) { float px = at.x + Mathf.Cos(a) * .3f * q, pz = at.z + Mathf.Sin(a) * .3f * q; float near = float.MaxValue; for (int sp = 0; sp < 4; sp++) { float dn = terrain.TreeNear(sp, px, pz, .2f, 1, out var other); if (dn >= 0f && (Mathf.Abs(other.Row0.w - tree.Row0.w) > 1e-3f || Mathf.Abs(other.Row2.w - tree.Row2.w) > 1e-3f)) near = Mathf.Min(near, dn); } s += Mathf.Min(near, .6f); }
                    if (s > score) { score = s; angle = a; }
                }
                var mid = at + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * .22f;
                float yaw = Mathf.Atan2(Mathf.Cos(angle), -Mathf.Sin(angle)) * Mathf.Rad2Deg + r.side;
                {
                    // from the side with the clearer view: the ground between the camera and the tree, either way
                    float Clear(float yw)
                    {
                        // the camera stands at the end of its own line of sight: try the yaw, read where it is
                        cam(mid, r.d, yw, r.pitch);
                        var eye = rts.Cam.transform.position; float ex = eye.x - mid.x, ez = -eye.z - mid.z, l = Mathf.Max(.01f, Mathf.Sqrt(ex * ex + ez * ez)), c = float.MaxValue;
                        for (int q = 1; q <= 5; q++)
                        {
                            float px = mid.x + ex / l * q * .25f, pz = mid.z + ez / l * q * .25f;
                            for (int sp = 0; sp < 4; sp++) { float dn = terrain.TreeNear(sp, px, pz, .1f, 1, out var other); if (dn >= 0f && (Mathf.Abs(other.Row0.w - tree.Row0.w) > 1e-3f || Mathf.Abs(other.Row2.w - tree.Row2.w) > 1e-3f)) c = Mathf.Min(c, dn); }
                        }
                        return c;
                    }
                    float bestYaw = yaw, bestClear = -1f;
                    foreach (float turn in new[] { 0f, 180f, 30f, -30f, 150f, 210f }) { float c = Clear(yaw + turn); if (c > bestClear + .05f) { bestClear = c; bestYaw = yaw + turn; } }
                    yaw = bestYaw;
                }
                cam(mid, r.d, yaw, r.pitch); yield return settle(2.5f); cam(mid, r.d, yaw, r.pitch);
                Debug.Log($"FB-SHOTS treefall {r.name}: at {at.x:0.00},{at.z:0.00} height scale {tree.Row1.y:0.00} angle {angle * Mathf.Rad2Deg:0} bushes {thick}");
                bool felled = false;
                yield return TreeClip(dir, "fall_" + r.name, 5f, true, age =>
                {
                    if (r.bushes)
                    {
                        // a hull rolling along the wood's edge for the clip: the pusher bends and presses, the crushed cells stay flat
                        var p = mid + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * (age * .5f - 1.2f);
                        capturePush = new Vector4(p.x, p.z, .22f + .38f, 1f);
                        terrain.CrushShrubs(p.x, p.z, .21f);
                    }
                    else if (!felled && age > .5f) { felled = true; terrain.Fell(at.x, at.z, .05f, angle); }
                });
                capturePush = null;
                if (r.burnt) { session.Battlefield = kept; session.BattlefieldRevision++; yield return settle(1f); }
            }
            terrain.SetMapStyle(keepSeason, terrain.TreeHeight, keepLook);
            atmosphere.TimeOfDay = keepTod; atmosphere.Biome = keepLook; atmosphere.GameplayMood();
            rts.PitchOverride = -1f;
        }
        /// <summary>Captures only: one more pusher (map x, z, reach, strength), GameBootstrap.ForestDrive.UploadPushers.</summary>
        Vector4? capturePush;

        /// <summary>--only=treepush --scenario=forest: the lead tank of a column pushing through a wood, followed from the side, from behind and from the combat zoom (clips on the server's clock).</summary>
        IEnumerator TreePushShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle, string dir)
        {
            Vector3 P(Newtonsoft.Json.Linq.JToken t) => t is Newtonsoft.Json.Linq.JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            var start = P(fbStage?["start"]); var end = P(fbStage?["end"]); var along = (end - start).normalized;
            float yaw = Mathf.Atan2(along.x, -along.z) * Mathf.Rad2Deg;
            int Lead()
            {
                int id = -1; float best = float.MinValue; var store = session.Units;
                for (int slot = 0; slot < store.SlotCount; slot++)
                {
                    ref var u = ref store.Records[slot];
                    if (!u.InUse || !HeavyType(u.TypeIndex, out _) || !units.TryGetPosition(store, u.Id, out var xz)) continue;
                    float dx = session.World.Grid.DxWrap(start.x, xz.x), dz = xz.y - start.z, a = dx * along.x + dz * along.z, off = Mathf.Abs(dx * along.z - dz * along.x);
                    if (off < 3f && a > best) { best = a; id = u.Id; }
                }
                return id;
            }
            cam(start, 3f, yaw + 70f, 26f); yield return settle(1f);
            float t0 = Time.realtimeSinceStartup;
            int lead = Lead();
            while (Time.realtimeSinceStartup - t0 < 25f && terrain.TreesFelled < 1) { if (units.TryGetPosition(session.Units, lead, out var q)) cam(new Vector3(q.x, 0, q.y), 3f, yaw + 70f, 26f); yield return null; }
            Debug.Log($"FB-SHOTS treepush lead {lead}, first tree down after {Time.realtimeSinceStartup - t0:0.0} s, felled {terrain.TreesFelled}");
            foreach (var (name, d, off, pitch) in new[] { ("push_side", 2.0f, 75f, 20f), ("push_behind", 2.2f, 180f, 24f), ("push_combat", 5.5f, 60f, -1f) })
            {
                var at = start;
                yield return TreeClip(dir, name, 10f, false, age =>
                {
                    if (units.TryGetPosition(session.Units, lead, out var q)) at = new Vector3(q.x, 0, q.y) + along * .25f;
                    cam(at, d, yaw + off, pitch);
                });
                Debug.Log($"FB-SHOTS treepush {name}: felled {terrain.TreesFelled}, lying {fx.FallenTrees}");
            }
            // the lane behind it: what lies there, on the ground
            for (int k = 0; k < 3; k++) if (units.TryGetPosition(session.Units, lead, out var q)) { cam(new Vector3(q.x, 0, q.y) - along * (.7f + .6f * k), 1.3f, yaw + 60f + k * 90f, 18f); yield return settle(.4f); yield return shot("tp_lying" + k); }
            rts.PitchOverride = -1f;
        }

        /// <summary>
        /// --only=treeburn (reference staging, the fire staged on the client): seven hexes of wood round a tree of every kind burn at once
        /// and burn out. tb_&lt;kind&gt;_&lt;t&gt;: close, seconds after the start; then burnt out at close, combat, far (18) and high (45), by day and one night.
        /// </summary>
        IEnumerator TreeBurnShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle, string dir)
        {
            var home = fbStage?["home"] is Newtonsoft.Json.Linq.JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            var g = session.World.Grid; var w = session.World;
            var kept = session.Battlefield;
            SE.Core.Protocol.BattlefieldState now = null;
            void Stage(SE.Core.Protocol.BattlefieldState s) { now = s; session.Battlefield = s; session.BattlefieldRevision++; }
            void Keep() { if (now != null && session.Battlefield != now) { session.Battlefield = now; session.BattlefieldRevision++; } }
            IEnumerator Hold(float s) { float until = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < until || terrain.DirtyCount > 0) { Keep(); yield return null; } }
            string only = "," + opts.Get("tb-only", "") + ",";
            int keepSeason = terrain.Season, keepLook = terrain.Look, keepTod = atmosphere.TimeOfDay;
            foreach (var look in new[] { BiomeLook.Temperate, BiomeLook.Boreal })
            {
                bool boreal = look == BiomeLook.Boreal;
                if (only != ",," && !only.Contains(boreal ? ",birch," : ",temperate,")) continue;
                if (boreal) { terrain.SetMapStyle(0, terrain.TreeHeight, look); atmosphere.Biome = look; atmosphere.GameplayMood(); }
                cam(home, 45f, 150f, -1f); yield return settle(4f);
                var spots = new List<(string name, Vector3 at)>();
                var lit = new HashSet<int>();
                foreach (var (name, species) in boreal ? new[] { ("birch", 0) } : new[] { ("oak", 2), ("broadleaf", 0), ("poplar", 3), ("pine", 1) })
                {
                    float away = terrain.TreeNear(species, home.x + (boreal ? 24f : 0f), home.z, .40f, 6, out var tree);
                    if (away < 0f) { Debug.Log("FB-SHOTS treeburn: no " + name); continue; }
                    var at = new Vector3(tree.Row0.w, 0, -tree.Row2.w);
                    int t = g.TileAt(at.x, at.z);
                    lit.Add(t); for (int d = 0; d < 6; d++) { int n = g.Neighbor(t, d); if (n >= 0 && w.Known[n] != 0) lit.Add(n); }
                    spots.Add((name, at));
                    Debug.Log($"FB-SHOTS treeburn {name}: hex {t} at {at.x:0.0},{at.z:0.0}");
                }
                foreach (var s in spots) { cam(s.at, 1.9f, 150f, 22f); yield return settle(1.2f); yield return shot("tb_" + s.name + "_000"); }
                var burning = new List<SE.Core.Protocol.TileValue>(); var burnt = new List<SE.Core.Protocol.BurntRecord>();
                foreach (int t in lit) { burning.Add(new SE.Core.Protocol.TileValue { Tile = t, Value = 3 }); burnt.Add(new SE.Core.Protocol.BurntRecord { Tile = t, Stage = 1, Dir = -1, Burnt = true }); }
                Stage(new SE.Core.Protocol.BattlefieldState { Burning = burning.ToArray() });
                float t0 = Time.realtimeSinceStartup;
                foreach (int due in new[] { 6, 18, 30, 44, 60 })
                {
                    while (Time.realtimeSinceStartup - t0 < due) { Keep(); yield return null; }
                    foreach (var s in spots) { cam(s.at, 1.9f, 150f, 22f); yield return Hold(.7f); yield return shot($"tb_{s.name}_{due:000}"); }
                    if (due == 30 && spots.Count > 0) { cam(spots[0].at, 18f, 150f, -1f); yield return Hold(1f); yield return shot("tb_far_030" + (boreal ? "_birch" : "")); cam(spots[0].at, 45f, 150f, -1f); yield return Hold(1f); yield return shot("tb_high_030" + (boreal ? "_birch" : "")); }
                }
                // the moment it is burnt out: the frame before, and the frames after
                if (spots.Count > 0)
                {
                    cam(spots[0].at, 4.5f, 150f, -1f); yield return Hold(1f); yield return shot("tb_out_before" + (boreal ? "_birch" : ""));
                    Stage(new SE.Core.Protocol.BattlefieldState { Burnt = burnt.ToArray() }); yield return Hold(.3f); yield return shot("tb_out_after" + (boreal ? "_birch" : ""));
                    yield return Hold(6f);
                }
                foreach (var s in spots) foreach (var (zoom, d, pitch) in new[] { ("close", 1.9f, 22f), ("combat", 5.5f, -1f), ("far", 18f, -1f), ("high", 45f, -1f) })
                {
                    if (d > 6f && s.name != spots[0].name) continue;
                    cam(s.at, d, 150f, pitch); yield return Hold(1f); yield return shot($"tb_{s.name}_burnt_{zoom}");
                }
                if (!boreal)
                {
                    atmosphere.TimeOfDay = 3; atmosphere.GameplayMood(); yield return Hold(1.5f);
                    foreach (var (zoom, d, pitch) in new[] { ("close", 1.9f, 22f), ("combat", 5.5f, -1f), ("far", 18f, -1f) }) { cam(spots[0].at, d, 150f, pitch); yield return Hold(1f); yield return shot($"tb_{spots[0].name}_burnt_{zoom}_night"); }
                    atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
                    // minutes later the ash turns to scrub: most trunks come down one after another
                    for (int k = 0; k < burnt.Count; k++) { var b = burnt[k]; b.Stage = 2; burnt[k] = b; }
                    cam(spots[0].at, 3.2f, 150f, 24f); yield return Hold(1.5f);
                    Stage(new SE.Core.Protocol.BattlefieldState { Burnt = burnt.ToArray() });
                    yield return TreeClip(dir, "scrub", 12f, true, age => { Keep(); cam(spots[0].at, 3.2f, 150f, 24f); });
                    yield return Hold(22f); yield return shot("tb_scrub");
                }
                Stage(kept); now = null; yield return settle(1f);
            }
            terrain.SetMapStyle(keepSeason, terrain.TreeHeight, keepLook);
            atmosphere.Biome = keepLook; atmosphere.GameplayMood();
            rts.PitchOverride = -1f;
        }

        /// <summary>--only=treefire on the default staging: one burning wood on the server's clock, close and at combat zoom, as the front reaches its
        /// trees, torches crowns, chars them and burns out; then clip_burnout, a picture every half second at the combat zoom (-tf-lapse seconds), with the
        /// moments its hexes burn out in the log.</summary>
        IEnumerator TreeFireShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle, string dir)
        {
            if (!(fbStage?["fire"] is Newtonsoft.Json.Linq.JObject f)) { Debug.Log("FB-SHOTS treefire: no fire staged"); yield break; }
            var at = new Vector3((float)f["x"], 0, (float)f["z"]);
            float t0 = Time.realtimeSinceStartup;
            float lapse = opts.Float("tf-lapse", 0f);
            if (lapse > 0f)
            {
                string cd = Path.Combine(dir, "clip_burnout"); Directory.CreateDirectory(cd);
                cam(at, 4.5f, 20f, -1f); yield return settle(1f);
                var grid = session.World.Grid; var was = new HashSet<int>();
                for (int k = 0; Time.realtimeSinceStartup - t0 < lapse; k++)
                {
                    cam(at, 4.5f, 20f, -1f);
                    var px = RenderShot(1280, 720); string path = Path.Combine(cd, $"f_{k:000}.jpg");
                    System.Threading.Tasks.Task.Run(() => File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(px, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, 1280, 720, 0, 90)));
                    if (session.Battlefield != null)
                        foreach (var b in session.Battlefield.Burnt)
                            if (was.Add(b.Tile)) { float dx = grid.DxWrap(at.x, grid.CenterX(b.Tile)), dz = grid.CenterZ(b.Tile) - at.z; if (dx * dx + dz * dz < 9f) Debug.Log($"FB-SHOTS treefire burnt out hex {b.Tile} stage {b.Stage} at frame {k}, {dx:0.0},{dz:0.0} from the middle, standing {terrain.BurntStanding(b.Tile)}"); }
                    float next = Time.realtimeSinceStartup + .5f; while (Time.realtimeSinceStartup < next) yield return null;
                }
                yield break;
            }
            for (int k = 0; k < 6; k++)
            {
                cam(at, 1.8f, 20f, 26f); yield return settle(1.5f); yield return shot("tf_close_" + k);
                cam(at, 5.5f, 20f, -1f); yield return settle(1.5f); yield return shot("tf_combat_" + k);
                Debug.Log($"FB-SHOTS treefire {k}: {Time.realtimeSinceStartup - t0:0} s");
                yield return settle(17f);
            }
            rts.PitchOverride = -1f;
        }

        /// <summary>
        /// --only=treefront (--scenario=flames, whose second fire starts at one hex deep in a wood; -fx-clock 660 for the fire's clock late in a match): the
        /// front through the most mixed part of the wood within its reach. clip_front (-tf-clip seconds at 30 frames, combat zoom, on the server's
        /// clock), stills by day and night (tr_...), and all the while the count: every tree and bush within 5 of the spot that
        /// went black, and whether it had a crown flame or a glowing edge first ("FB-SHOTS treefront count" lines; the last number must be 0).
        /// </summary>
        IEnumerator TreeFrontShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle, string dir)
        {
            var f = (fbStage?["fire2"] ?? fbStage?["fire"]) as Newtonsoft.Json.Linq.JObject;
            if (f == null) { Debug.Log("FB-SHOTS treefront: no fire staged"); yield break; }
            var start = new Vector3((float)f["x"], 0, (float)f["z"]);
            int keepTod = atmosphere.TimeOfDay;
            atmosphere.TimeOfDay = 1; atmosphere.GameplayMood();
            cam(start, 9f, 20f, -1f); yield return settle(3f);
            // the most mixed wood 1.6 to 4.2 from where it starts: oaks, firs and bushes together
            var near = new List<(int kind, float x, float z, float tall, float alpha)>();
            var at = start; float best = -1f;
            for (int k = 0; k < 72; k++)
            {
                float a = k * Mathf.PI / 12f, r = 1.8f + (k / 24) * 1.1f, x = start.x + Mathf.Cos(a) * r, z = start.z + Mathf.Sin(a) * r;
                int oaks = 0, firs = 0, bushes = 0, others = 0;
                terrain.Plants(x, z, 1.6f, near);
                foreach (var q in near) { if (q.kind == 2) oaks++; else if (q.kind == 1) firs++; else if (q.kind == 4) bushes++; else others++; }
                float score = Mathf.Min(oaks + others * .5f, 14f) + Mathf.Min(firs * 1.5f, 14f) + Mathf.Min(bushes, 14f);
                if (score > best) { best = score; at = new Vector3(x, 0, z); }
            }
            terrain.Plants(at.x, at.z, 1.6f, near);
            var kinds = new int[5]; foreach (var q in near) kinds[q.kind]++;
            Debug.Log($"FB-SHOTS treefront: fire at {start.x:0.0},{start.z:0.0}, watching {at.x:0.0},{at.z:0.0}: broadleaf {kinds[0]} fir {kinds[1]} oak {kinds[2]} poplar {kinds[3]} bushes {kinds[4]} within 1.6; fire clock {fx.FireClock:0} s");
            // ---- the count, ten times a second
            const float Reach = 5f;
            var seen = new Dictionary<int, TreeFate>();
            int already = 0, gone = 0; float maxStep = 0f; var stepAt = Vector2.zero; float countAt = 0f, began = Time.time, lastBlack = 0f;
            void Count()
            {
                float dt = Time.time - countAt;
                if (dt < .1f) return;
                countAt = Time.time; dt = Mathf.Min(dt, .5f);
                terrain.Plants(at.x, at.z, Reach, near);
                foreach (var q in near)
                {
                    int key = q.kind == 4 ? 1 : 0; key = unchecked(((int)Mathf.Floor(q.x * 64f) * 73856093 ^ (int)Mathf.Floor(q.z * 64f) * 19349663) * 2 + key);
                    var fire = fx.PlantFire(q.x, q.z, q.alpha);
                    bool isNew = !seen.TryGetValue(key, out var e);
                    if (isNew) { e = new TreeFate { Kind = q.kind, Tall = q.tall, Char = fire.y, First = fire.y }; if (fire.y > .02f) already++; }
                    float step = Mathf.Abs(fire.y - e.Char);
                    if (step > maxStep && dt < .2f) { maxStep = step; stepAt = new Vector2(q.x, q.z); }
                    e.Char = fire.y;
                    // SE_BurnLine at the plant's foot, middle and top (its mean noise): the edge is on it while it has reached the foot and not left the top
                    float line = 1.5f * Mathf.Sqrt(Mathf.Max(0f, fire.y)) - .12f - .21f, top = q.kind == 4 ? .34f : .68f;
                    if (fire.x > .3f && line > -.05f && line - top < .11f) e.Glow += dt;
                    if (q.kind < 4 && fx.CrownHeat(q.x, q.z) > .15f) e.Flame += dt;
                    if (!e.Black && line - top * .6f > .30f) { e.Black = true; e.At = new Vector2(q.x, q.z); gone++; lastBlack = Time.time - began; e.Late = Mathf.Abs(q.alpha) > 50f; }
                    seen[key] = e;
                }
            }
            void Report(string when)
            {
                int trees = 0, tall = 0, tallFlame = 0, flame = 0, bushes = 0, none = 0, late = 0; float shortest = float.MaxValue;
                foreach (var e in seen.Values)
                {
                    if (!e.Black || e.First > .02f) continue;
                    if (e.Kind == 4) bushes++; else trees++;
                    if (e.Late) late++;
                    if (e.Kind < 4 && e.Tall > .45f) { tall++; if (e.Flame > 1f) tallFlame++; }
                    if (e.Flame > 1f) flame++;
                    shortest = Mathf.Min(shortest, Mathf.Max(e.Flame, e.Glow));
                    if (e.Flame < 1f && e.Glow < 1f) { none++; if (none < 6) Debug.Log($"FB-SHOTS treefront unburnt black: kind {e.Kind} at {e.At.x:0.00},{e.At.y:0.00} glow {e.Glow:0.0} flame {e.Flame:0.0} late {e.Late}"); }
                }
                Debug.Log($"FB-SHOTS treefront count {when}: {Time.time - began:0} s, followed {seen.Count} plants (already alight or black at first sight {already}); gone black {trees} trees, {bushes} bushes, {late} of them after their hex burnt out; crown flame {flame}, tall trees torched {tallFlame}/{tall}; shortest burn {(shortest < 1e6f ? shortest : 0f):0.0} s; largest char step {maxStep:0.000} at {stepAt.x:0.0},{stepAt.y:0.0}; WENT BLACK WITH NO FLAME OR GLOW {none}");
            }
            // until the front is a unit short of the middle of the picture
            float d = opts.Float("tf-dist", 5.5f), limit = Time.time + 240f;
            bool Close() { for (int k = 0; k < 12; k++) { float a = k * Mathf.PI / 6f; if (fx.PlantFire(at.x + Mathf.Cos(a) * 1.5f, at.z + Mathf.Sin(a) * 1.5f, 0f).y > .01f) return true; } return false; }
            while (Time.time < limit && !Close()) { cam(at, d, 20f, -1f); Count(); yield return null; }
            Debug.Log($"FB-SHOTS treefront: the front is here after {Time.time - began:0} s, fire clock {fx.FireClock:0} s");
            if (opts.Has("tp-perfonly"))
            {
                // cost of the burning (short, --vsync=0): the front in view, the trees' fire as it was and as it is now, in turn
                var timing = new FrameTiming[1];
                yield return settle(12f);
                foreach (var (zoom, dist) in new[] { ("combat", d), ("middle", 14f) })
                    for (int round = 0; round < 6; round++)
                    {
                        PerfFlags.OffTreeFire = round % 2 == 0;
                        cam(at, dist, 20f, -1f); yield return settle(5f);
                        float t0 = Time.realtimeSinceStartup; int frames = 0, timed = 0; double gpu = 0, cpu = 0;
                        while (Time.realtimeSinceStartup - t0 < 3f)
                        {
                            frames++; FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0) { gpu += timing[0].gpuFrameTime; cpu += timing[0].cpuMainThreadFrameTime; timed++; }
                            yield return null;
                        }
                        Debug.Log($"FB-SHOTS perf treefront {zoom} {(PerfFlags.OffTreeFire ? "before" : "now")}: gpu {gpu / Mathf.Max(1, timed):0.00} ms, main thread {cpu / Mathf.Max(1, timed):0.00} ms, {frames / (Time.realtimeSinceStartup - t0):0.0} fps");
                    }
                PerfFlags.OffTreeFire = false; atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood(); rts.PitchOverride = -1f;
                yield break;
            }
            yield return TreeClip(dir, "front", opts.Float("tf-clip", 75f), false, age => { cam(at, d, 20f, -1f); Count(); });
            Report("after the clip");
            // where it burns now: the plant nearest the middle whose edge is half way up
            Vector3 Burning()
            {
                var b = at; float bd = float.MaxValue;
                terrain.Plants(at.x, at.z, 9f, near);
                foreach (var q in near)
                {
                    if (q.kind == 4) continue;
                    var fire = fx.PlantFire(q.x, q.z, q.alpha);
                    if (fire.x < .5f || fire.y < .10f || fire.y > .40f) continue;
                    float dx = q.x - at.x, dz = q.z - at.z, dd = dx * dx + dz * dz;
                    if (dd < bd) { bd = dd; b = new Vector3(q.x, 0, q.z); }
                }
                return b;
            }
            IEnumerator Wait(float s) { float until = Time.time + s; while (Time.time < until) { Count(); yield return null; } }
            foreach (var (light, tod) in new[] { ("day", 1), ("night", 3) })
            {
                atmosphere.TimeOfDay = tod; atmosphere.GameplayMood(); yield return Wait(1.5f);
                foreach (var (zoom, dist, pitch) in new[] { ("close", 1.7f, 22f), ("combat", 4.5f, -1f), ("middle", 14f, -1f), ("far", 45f, -1f) })
                {
                    var b = Burning(); cam(b, dist, 20f, pitch); yield return Wait(1.6f); cam(b, dist, 20f, pitch); yield return shot($"tr_{zoom}_{light}");
                }
            }
            atmosphere.TimeOfDay = 1; atmosphere.GameplayMood();
            // the hexes round the spot burn out: what the front missed
            float end = Time.time + opts.Float("tf-after", 60f);
            while (Time.time < end) { cam(at, d, 20f, -1f); Count(); yield return null; }
            yield return shot("tr_after_day");
            Report("at the end");
            atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
            rts.PitchOverride = -1f;
        }
        struct TreeFate { public int Kind; public float Tall, Char, First, Glow, Flame; public bool Black, Late; public Vector2 At; }

        IEnumerator TreePassShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var w = session.World; var g = w.Grid;
            int start = session.Welcome.Start >= 0 ? session.Welcome.Start : g.N / 2;
            var home = new Vector3(g.CenterX(start), 0, g.CenterZ(start));
            // the flattest open hex whose six neighbours are open too, 5 to 40 from your base and clear of every site
            bool Open(int t) => t >= 0 && w.Known[t] != 0 && (w.Biome[t] == 2 || w.Biome[t] == 3) && !w.IsUrban(t) && !w.IsRiver(t) && !w.IsLake(t) && (t >= w.Road.Length || w.Road[t] == 0);
            int best = -1; float bestCost = float.MaxValue;
            for (int t = 0; t < g.N; t++)
            {
                if (!Open(t)) continue;
                float x = g.CenterX(t), z = g.CenterZ(t), h = w.GroundHeight(x, z), rough = 0f; int shut = 0;
                for (int d = 0; d < 6; d++) { int n = g.Nb[t * 6 + d]; if (!Open(n)) shut++; else rough = Mathf.Max(rough, Mathf.Abs(w.GroundHeight(g.CenterX(n), g.CenterZ(n)) - h)); }
                float near = float.MaxValue;
                foreach (var o in session.Objectives.Values) { float ox = g.DxWrap(o.X, x), oz = z - o.Z; near = Mathf.Min(near, ox * ox + oz * oz); }
                near = Mathf.Sqrt(near);
                float dx = g.DxWrap(home.x, x), dz = z - home.z, dist = Mathf.Sqrt(dx * dx + dz * dz);
                if (dist < 5f || dist > 60f) continue;
                float cost = rough * 60f + dist * .05f + shut * 6f + Mathf.Max(0f, 7f - near) * 4f;
                if (cost < bestCost) { bestCost = cost; best = t; }
            }
            var at = best >= 0 ? new Vector3(g.CenterX(best), 0, g.CenterZ(best)) : home + new Vector3(6f, 0, 0);
            Debug.Log($"FB-SHOTS treepass meadow hex {best} cost {bestCost:0.0} at {at.x:0.0},{at.z:0.0}");
            TerrainRenderer.CaptureClearing = new float3(at.x, at.z, 3.4f);

            var today = new Material(RenderResources.TreeFoliage) { name = "treepass today" };
            today.SetFloat("_TreePass", 0f);
            today.SetTexture("_LeavesTex", Resources.Load<Texture2D>("Textures/FoliageAtlas2"));
            var now = RenderResources.TreeFoliage;
            var stage = new GameObject("treepass stage").AddComponent<TreePassStage>();
            var made = new List<InstanceBatch>();
            InstanceBatch Batch(string model, Material m)
            {
                var mesh = ModelLibrary.Get(model);
                if (mesh == null) { Debug.LogWarning("FB-SHOTS treepass: no model " + model); return null; }
                var b = new InstanceBatch(mesh, m, 64) { Shadows = ShadowCastingMode.On, Bounds = new Bounds(MapSpace.ToUnity(new Vector3(at.x, w.GroundHeight(at.x, at.z), at.z)), new Vector3(12f, 6f, 12f)) };
                made.Add(b); return b;
            }
            // tree and bush tints as ChunkMeshJob.TreeColor / ShrubColor on a summer map
            float4 Oak(float k) => new float4(.36f + k * .07f, .44f + k * .06f, .29f + k * .025f, 0f);
            float4 Bush(float k) => new float4(.34f + k * .07f, .44f + k * .06f, .27f + k * .03f, 0f);
            void Put(InstanceBatch b, float x, float z, float yaw, float s, float sy, float4 c) => b?.Add(InstanceData.TRS(MapSpace.W(x, w.GroundHeight(x, z) - .006f, z), yaw, new float3(s, s * sy, s), c));
            void Fill(InstanceBatch oak, InstanceBatch bush, int oaks, int bushes, float radius)
            {
                var r = new Unity.Mathematics.Random(77);
                var spots = new List<float3>();
                void Scatter(InstanceBatch b, int n, float s0, float s1, bool tree)
                {
                    for (int k = 0, tries = 0; k < n && tries < 4000; tries++)
                    {
                        float a = r.NextFloat(6.283f), d = radius * math.sqrt(r.NextFloat()), s = r.NextFloat(s0, s1), k1 = r.NextFloat(), yaw = r.NextFloat(6.283f), sy = r.NextFloat(.9f, 1.15f);
                        var p = new float3(at.x + math.cos(a) * d, at.z + math.sin(a) * d, s * (tree ? .40f : .45f));
                        bool ok = true;
                        foreach (var q in spots) if (math.distance(q.xy, p.xy) < q.z + p.z) { ok = false; break; }
                        if (!ok) continue;
                        spots.Add(p); k++;
                        Put(b, p.x, p.y, yaw, s, sy, tree ? Oak(k1) : Bush(k1));
                    }
                }
                Scatter(oak, oaks, .40f, .60f, true); Scatter(bush, bushes, .16f, .27f, false);
            }

            float SunYaw() { var s = RenderSettings.sun != null ? RenderSettings.sun.transform : null; if (s == null) return -32f; var f = s.forward; return Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; }
            void RowFor(string lo, float yaw)
            {
                foreach (var b in made) b.Dispose();
                made.Clear(); stage.Show.Clear();
                // across the view: the screen's right on the map
                float rx = Mathf.Cos(yaw * Mathf.Deg2Rad), rz = Mathf.Sin(yaw * Mathf.Deg2Rad);
                var list = new (string model, Material m, float x, float s, bool tree)[]
                {
                    ("F3_TreeOak" + lo, today, -.90f, .5f, true), ("TreeOak" + lo, now, -.25f, .5f, true),
                    ("F3_Shrub" + lo, today, .33f, .24f, false), ("Shrub" + lo, now, .76f, .24f, false),
                };
                foreach (var q in list)
                {
                    var b = Batch(q.model, q.m);
                    if (b == null) continue;
                    Put(b, at.x + rx * q.x, at.z + rz * q.x, .6f, q.s, 1f, q.tree ? Oak(.5f) : Bush(.5f));
                    stage.Show.Add(b);
                }
            }
            void Wood(int which, string lo, int oaks, int bushes, float radius)   // 0 today, 1 new, 2 none
            {
                foreach (var b in made) b.Dispose();
                made.Clear(); stage.Show.Clear();
                if (which == 2) return;
                var o = Batch((which == 0 ? "F3_TreeOak" : "TreeOak") + lo, which == 0 ? today : now); var s = Batch((which == 0 ? "F3_Shrub" : "Shrub") + lo, which == 0 ? today : now);
                Fill(o, s, oaks, bushes, radius);
                if (o != null) stage.Show.Add(o);
                if (s != null) stage.Show.Add(s);
            }

            var zooms = new[] { ("close", 2.3f, 30f, ""), ("combat", 5.5f, -1f, ""), ("far", 21f, -1f, "Lo") };
            bool noPerf = opts.Has("tp-noperf");
            IEnumerator Views(string light, float yaw, bool wood)
            {
                foreach (var (zoom, d, pitch, lo) in zooms)
                {
                    RowFor(lo, yaw);
                    cam(at, d, yaw, pitch); yield return settle(zoom == "close" ? 1.5f : .8f); cam(at, d, yaw, pitch);
                    yield return shot($"tp_row_{zoom}_{light}");
                }
                if (!wood) yield break;
                foreach (var (zoom, d, pitch, lo) in zooms)
                    for (int which = 0; which < 2; which++)
                    {
                        Wood(which, lo, 16, 26, 1.9f);
                        cam(at, d, yaw, pitch); yield return settle(.6f); cam(at, d, yaw, pitch);
                        yield return shot($"tp_{(which == 0 ? "today" : "new")}_{zoom}_{light}");
                    }
            }
            cam(at, 5.5f, 0f, -1f); yield return settle(3f);
            // look development: -tp-tunes a,b shoots the row once per value file of the -treepass-dir folder (tune_a.txt, ...), nothing else
            string tunes = opts.Get("tp-tunes", "");
            if (tunes.Length > 0)
            {
                foreach (var t in tunes.Split(','))
                {
                    FoliageSprays.Tune(now, "tune_" + t + ".txt");
                    foreach (var (light, off) in new[] { ("sun", 35f), ("shade", 165f) })
                        foreach (var (zoom, d, pitch, lo) in new[] { zooms[0], zooms[1] })
                        {
                            float yaw = SunYaw() + off;
                            RowFor(lo, yaw); cam(at, d, yaw, pitch); yield return settle(.6f); cam(at, d, yaw, pitch);
                            yield return shot($"tp_{t}_{zoom}_{light}");
                        }
                }
                Destroy(stage.gameObject); TerrainRenderer.CaptureClearing = null; rts.PitchOverride = -1f;
                yield break;
            }
            bool perfOnly = opts.Has("tp-perfonly");   // the timings alone, uncapped (--vsync=0) and short; the pictures run at 30 fps
            if (!perfOnly)
            {
                yield return Views("sun", SunYaw() + 35f, true);
                yield return Views("shade", SunYaw() + 165f, true);
            }

            // cost: a wood that fills the view, today / new / none in turn, three rounds
            if (!noPerf)
            {
                var timing = new FrameTiming[1];
                foreach (var (zoom, d, pitch, lo) in new[] { zooms[1], zooms[0] })   // combat and close
                {
                    var gpu = new double[3]; var fps = new double[3]; int[] n = new int[3];
                    for (int k = 0; k < 9; k++)
                    {
                        int which = (k + k / 3) % 3;
                        Wood(which, lo, 60, 80, 3.2f);
                        cam(at, d, SunYaw() + 165f, pitch); yield return settle(.4f);
                        float t0 = Time.realtimeSinceStartup; int frames = 0, timed = 0; double sum = 0;
                        while (Time.realtimeSinceStartup - t0 < 1.6f)
                        {
                            frames++; FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0) { sum += timing[0].gpuFrameTime; timed++; }
                            yield return null;
                        }
                        gpu[which] += timed > 0 ? sum / timed : 0; fps[which] += frames / (Time.realtimeSinceStartup - t0); n[which]++;
                    }
                    Debug.Log($"FB-SHOTS perf treepass {zoom} (60 oaks, 80 bushes) gpu ms today {gpu[0] / n[0]:0.00} new {gpu[1] / n[1]:0.00} none {gpu[2] / n[2]:0.00} fps today {fps[0] / n[0]:0.0} new {fps[1] / n[1]:0.0} none {fps[2] / n[2]:0.0}");
                }
            }

            if (!perfOnly)
            {
                int keepTod = atmosphere.TimeOfDay;
                atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                yield return settle(2f);
                yield return Views("night", SunYaw() + 35f, false);
                yield return Views("nightshade", SunYaw() + 165f, false);
                atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
            }
            foreach (var b in made) b.Dispose();
            Destroy(stage.gameObject); Destroy(today);
            TerrainRenderer.CaptureClearing = null;
            rts.PitchOverride = -1f;
        }
    }
}
