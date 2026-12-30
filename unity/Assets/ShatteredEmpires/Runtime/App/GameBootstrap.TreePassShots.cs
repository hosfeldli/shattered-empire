using System;
using System.Collections;
using System.Collections.Generic;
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
                    if (fbStage?["forestEdge"] is Newtonsoft.Json.Linq.JObject fe && fbStage?["edgeUnits"] is Newtonsoft.Json.Linq.JArray us && us.Count > 0)
                    {
                        var fp = new Vector3((float)fe["x"], 0, (float)fe["z"]); var op = new Vector3((float)fe["ox"], 0, (float)fe["oz"]);
                        float into = Mathf.Atan2(g.DxWrap(op.x, fp.x), op.z - fp.z) * Mathf.Rad2Deg;
                        units.Selected.Clear(); foreach (var id in us) units.Selected.Add((int)id);
                        for (int k = 0; k < 6; k++)
                        {
                            // from the wood's side: some of these look at the squad through broadleaf crowns
                            cam(Vector3.Lerp(fp, op, .1f), 3.2f, into + 30f + k * 60f, 34f); yield return settle(2f);
                            yield return shot("ts_cutout" + k);
                        }
                        units.Selected.Clear();
                    }
                }
            }
            terrain.SetMapStyle(keepSeason, keepHeight, keepLook);
            atmosphere.Biome = keepLook; atmosphere.Season = keepSeason; atmosphere.GameplayMood();
            rts.PitchOverride = -1f;
        }

        /// <summary>--only=treefire on the default staging: one burning wood, close and at combat zoom, as the front reaches its trees, torches crowns, chars them and burns out.</summary>
        IEnumerator TreeFireShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            if (!(fbStage?["fire"] is Newtonsoft.Json.Linq.JObject f)) { Debug.Log("FB-SHOTS treefire: no fire staged"); yield break; }
            var at = new Vector3((float)f["x"], 0, (float)f["z"]);
            float t0 = Time.realtimeSinceStartup;
            for (int k = 0; k < 6; k++)
            {
                cam(at, 1.8f, 20f, 26f); yield return settle(1.5f); yield return shot("tf_close_" + k);
                cam(at, 5.5f, 20f, -1f); yield return settle(1.5f); yield return shot("tf_combat_" + k);
                Debug.Log($"FB-SHOTS treefire {k}: {Time.realtimeSinceStartup - t0:0} s");
                yield return settle(17f);
            }
            rts.PitchOverride = -1f;
        }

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
