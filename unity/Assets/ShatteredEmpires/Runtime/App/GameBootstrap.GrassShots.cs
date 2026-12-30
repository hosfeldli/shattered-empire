using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/grassgpu (2026-12-29) captures. Group 'grassgpu' of the feedback shots (any staging; best on the reference
    /// staging, once per biome: tools/fb-shots.mjs --scenario=ref --only=grassgpu --vsync=0). Names gg_&lt;biome&gt;_&lt;view&gt;:
    ///   meadow_close / _low / _combat / _combat10 / _fade / _far / _command   open grassland near your base, from a low close
    ///                                         look out to the command camera (the blades end into the ground's grass layer)
    ///   meadow_close_night / _combat_night   the same at night
    ///   edge_close / _combat                 your units at the reference wood's edge (trees, units and grass together)
    ///   plains_close / _combat               the nearest open plains (the drier grass), when there is one
    ///   FB-SHOTS perf grass lines            frame rate and blade counts at close, combat and far zoom, with the blade
    ///                                         field on and off in turn (one run; the old tuft cards: -perf-off grassgpu)
    ///   gg_&lt;biome&gt;_wind/f_NNN.jpg         a still camera on the meadow for 8 s (the gusts)
    ///   gg_&lt;biome&gt;_trample/f_NNN.jpg      your units at the wood's edge driven across the open ground, then the blades
    ///                                         growing back (about 30 s)
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator GrassShots(string dir, Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var w = session.World; var g = w.Grid;
            string tag = "gg_" + opts.Get("biome", "auto");
            Debug.Log($"FB-SHOTS grass perf-off {PerfFlags.DescribeOff()} supported {SE.Runtime.Rendering.GrassField.Supported} density {grassDensity:0.00}");
            int start = session.Welcome.Start >= 0 ? session.Welcome.Start : g.N / 2;
            var home = new Vector3(g.CenterX(start), 0, g.CenterZ(start));
            bool Open(int t) => t >= 0 && w.Known[t] != 0 && (w.Biome[t] == 2 || w.Biome[t] == 3) && !w.IsUrban(t) && !w.IsRiver(t) && !w.IsLake(t)
                                && (t >= w.Road.Length || w.Road[t] == 0);
            // open ground: the hex and its six neighbours open grass or plains, well away from every base, town and site,
            // nearest your base
            var sites = new List<Vector3>();
            foreach (var o in session.Objectives.Values) sites.Add(new Vector3(o.X, 0, o.Z));
            bool NearSite(Vector3 p) { foreach (var q in sites) { float sx = g.DxWrap(q.x, p.x), sz = p.z - q.z; if (sx * sx + sz * sz < 7f * 7f) return true; } return false; }
            int Meadow(int biome)
            {
                int best = -1; float bestD = float.MaxValue;
                for (int t = 0; t < g.N; t++)
                {
                    if (!Open(t) || (biome >= 0 && w.Biome[t] != biome)) continue;
                    if (NearSite(new Vector3(g.CenterX(t), 0, g.CenterZ(t)))) continue;
                    bool all = true;
                    for (int d = 0; d < 6 && all; d++) all = Open(g.Nb[t * 6 + d]);
                    if (!all) continue;
                    float dx = g.DxWrap(home.x, g.CenterX(t)), dz = g.CenterZ(t) - home.z, dd = dx * dx + dz * dz;
                    if (dd < 5f * 5f || dd > 40f * 40f || dd >= bestD) continue;
                    best = t; bestD = dd;
                }
                return best;
            }
            Vector3 At(int t) => new Vector3(g.CenterX(t), 0, g.CenterZ(t));
            float Toward(Vector3 from, Vector3 to) => Mathf.Atan2(g.DxWrap(from.x, to.x), -(to.z - from.z)) * Mathf.Rad2Deg;   // YawAlong
            string Counts()
            {
                var f = grassField;
                return f == null ? "field off" : $"blades {f.Counts[0]}/{f.Counts[1]}/{f.Counts[2]} tiles {f.TilesLast} ({string.Join(",", f.TilesByLevel)}) stamps {f.StampsLast} active {f.Active} map {f.MapSize:0} redraws {f.MapRenders} cpu ms {grassCpuMs:0.00} tiles ms {f.MsTiles:0.00} map ms {grassMapMs:0.00}"
                    + (f.Diag ? $" candidates {f.Stats[0]} offmap {f.Stats[1]} faded {f.Stats[2]} unseen {f.Stats[3]} bare {f.Stats[4]} short {f.Stats[5]} drawn {f.Stats[6]}" : "");
            }
            // frame rate over a window, and the GPU and main-thread ms a frame (FrameTimingManager)
            var timing = new FrameTiming[1];
            float gpuMs = 0f, cpuMs = 0f;
            IEnumerator Fps(string what, float seconds, Action<float> into)
            {
                yield return null; yield return null;
                float t0 = Time.realtimeSinceStartup; int frames = 0, timed = 0; double gpu = 0, cpu = 0;
                while (Time.realtimeSinceStartup - t0 < seconds)
                {
                    frames++;
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, timing) > 0 && timing[0].gpuFrameTime > 0) { gpu += timing[0].gpuFrameTime; cpu += timing[0].cpuMainThreadFrameTime; timed++; }
                    yield return null;
                }
                gpuMs = timed > 0 ? (float)(gpu / timed) : 0f; cpuMs = timed > 0 ? (float)(cpu / timed) : 0f;
                into(frames / Mathf.Max(1e-3f, Time.realtimeSinceStartup - t0));
            }
            // frame rate with the blades on and off in turn (on off off on on off: a drift does not favour either); only the
            // blades: the old cards are the -perf-off grassgpu run. Then a second with the candidate counters on.
            IEnumerator Perf(string zoom)
            {
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-grass-noperf") >= 0) yield break;
                float[] sum = new float[2], gpu = new float[2], cpu = new float[2]; int[] n = new int[2];
                for (int k = 0; k < 6; k++)
                {
                    bool off = k == 1 || k == 2 || k == 5;
                    if (grassField != null) grassField.Hidden = off;
                    yield return Fps(zoom, 2.5f, v => { int i = off ? 1 : 0; sum[i] += v; gpu[i] += gpuMs; cpu[i] += cpuMs; n[i]++; });
                    if (!off) Debug.Log($"FB-SHOTS perf grass {zoom} window {k / 2} {Counts()}");
                }
                if (grassField != null)
                {
                    grassField.Hidden = false; grassField.Diag = true;
                    yield return Fps(zoom, 1.2f, v => { });
                    Debug.Log($"FB-SHOTS perf grass {zoom} diag {Counts()}");
                    grassField.Diag = false;
                }
                Debug.Log($"FB-SHOTS perf grass {zoom} zoom {rts.Distance:0.0} fps on {sum[0] / Mathf.Max(1, n[0]):0.0} off {sum[1] / Mathf.Max(1, n[1]):0.0} gpu ms on {gpu[0] / Mathf.Max(1, n[0]):0.00} off {gpu[1] / Mathf.Max(1, n[1]):0.00} main ms on {cpu[0] / Mathf.Max(1, n[0]):0.00} off {cpu[1] / Mathf.Max(1, n[1]):0.00} (perf-off {PerfFlags.DescribeOff()}) {Counts()}");
            }
            // a paced frame sequence for a video (1280 x 720 JPEG, one every `every` seconds of real time)
            IEnumerator Video(string name, int frames, float every)
            {
                string sub = Path.Combine(dir, tag + "_" + name);
                Directory.CreateDirectory(sub);
                var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false);
                float next = Time.realtimeSinceStartup;
                for (int k = 0; k < frames; k++)
                {
                    while (Time.realtimeSinceStartup < next) yield return null;
                    next += every;
                    tex.SetPixels32(RenderShot(1280, 720)); tex.Apply();
                    File.WriteAllBytes(Path.Combine(sub, "f_" + k.ToString("000") + ".jpg"), tex.EncodeToJPG(92));
                    yield return null;
                }
                Destroy(tex);
                Debug.Log($"FB-SHOTS grass video {tag}_{name} {frames} frames every {every:0.00} s");
            }

            int meadowT = Meadow(-1);
            var meadow = meadowT >= 0 ? At(meadowT) : home + new Vector3(6f, 0, 0);
            float view = Toward(meadow, home) + 150f;   // looking across the meadow, the base off to one side
            Debug.Log($"FB-SHOTS grass meadow hex {meadowT} at {meadow.x:0.0},{meadow.z:0.0} biome {(meadowT >= 0 ? w.Biome[meadowT] : -1)}");

            cam(meadow, 2.4f, view, 26f); yield return settle(3f); cam(meadow, 2.4f, view, 26f); yield return shot(tag + "_meadow_close");
            yield return Perf("close");
            cam(meadow, 1.5f, view + 20f, 12f); yield return settle(1f); yield return shot(tag + "_meadow_low");
            cam(meadow, 4f, view, -1f); yield return settle(1.5f); yield return shot(tag + "_meadow_combat4");
            cam(meadow, 6f, view, -1f); yield return settle(1f); yield return shot(tag + "_meadow_combat");
            yield return Perf("combat");
            cam(meadow, 10f, view, -1f); yield return settle(1f); yield return shot(tag + "_meadow_combat10");
            cam(meadow, 16f, view, -1f); yield return settle(1f); yield return shot(tag + "_meadow_fade");
            cam(meadow, 20f, view, -1f); yield return settle(1f); yield return shot(tag + "_meadow_far");
            yield return Perf("far");
            cam(meadow, 30f, view, -1f); yield return settle(1.5f); yield return shot(tag + "_meadow_command");
            yield return Perf("command");
            {
                int keepTod = atmosphere.TimeOfDay;
                atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
                cam(meadow, 6f, view, -1f); yield return settle(2f); yield return shot(tag + "_meadow_combat_night");
                cam(meadow, 2.4f, view, 26f); yield return settle(1f); yield return shot(tag + "_meadow_close_night");
                atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
            }
            rts.PitchOverride = -1f;

            int plainsT = Meadow(3);
            if (plainsT >= 0 && plainsT != meadowT)
            {
                var plains = At(plainsT);
                cam(plains, 2.4f, view, 26f); yield return settle(2f); cam(plains, 2.4f, view, 26f); yield return shot(tag + "_plains_close");
                cam(plains, 6f, view, -1f); yield return settle(1f); yield return shot(tag + "_plains_combat");
            }

            // the wind: a still camera on the meadow
            cam(meadow, 2.2f, view, 22f); yield return settle(1.5f);
            yield return Video("wind", 64, .125f);

            // the reference staging's wood edge: your units in the open beside the trees
            var edgeJ = fbStage?["forestEdge"] as JObject;
            Vector3 edge = meadow, open = meadow;
            if (edgeJ != null) { edge = new Vector3((float)edgeJ["x"], 0, (float)edgeJ["z"]); open = new Vector3((float)edgeJ["ox"], 0, (float)edgeJ["oz"]); }
            var outward = new Vector3(g.DxWrap(edge.x, open.x), 0, open.z - edge.z);
            float side = Toward(edge, open) + 80f;
            var spot = edge + outward * .7f;
            cam(spot, 2.4f, side, 26f); yield return settle(2f); cam(spot, 2.4f, side, 26f); yield return shot(tag + "_edge_close");
            cam(spot, 6f, side, -1f); yield return settle(1f); yield return shot(tag + "_edge_combat");

            // trample: your ground units nearest the edge driven out across the open hex and back along it, then left to stand
            var mine = new List<int>();
            foreach (var id in session.Units.SlotOf.Keys)
                if (session.Units.TryGet(id, out var u) && u.Owner == session.CivId && units.TryGetPosition(session.Units, id, out var p)
                    && Mathf.Abs(g.DxWrap(spot.x, p.x)) < 2.5f && Mathf.Abs(p.y - spot.z) < 2.5f)
                    mine.Add(id);
            Debug.Log($"FB-SHOTS grass trample units {mine.Count} near {spot.x:0.0},{spot.z:0.0}");
            if (mine.Count > 0)
            {
                var outN = outward.normalized;
                var across = new Vector3(-outN.z, 0, outN.x);
                var to = spot + outN * 1.5f + across * .5f;   // out across the open hex, away from the trees
                void Move(Vector3 at) => net?.Command(new JObject { ["c"] = "move", ["units"] = new JArray(mine.ToArray()), ["point"] = new JObject { ["x"] = g.BaseX(at.x), ["z"] = at.z } }, r => { });
                var mid = (spot + to) * .5f;
                cam(mid, 2.4f, side, 32f); yield return settle(.5f);
                Move(to);
                yield return GrassWait(2f);
                Debug.Log("FB-SHOTS grass trample driving " + Counts());
                yield return Video("trample", 110, .15f);   // about 17 s: the drive out and the first of the growing back
                cam(mid, 1.8f, side, 30f); yield return shot(tag + "_trample_close");
                cam(mid, 5f, side, -1f); yield return shot(tag + "_trample_combat");
                cam(mid, 2.4f, side, 32f); yield return Video("springback", 40, .25f);   // 10 s more
                yield return shot(tag + "_trample_later");
            }
            rts.PitchOverride = -1f;
        }

        /// <summary>fb/grassfix: views filled with grass from edge to edge, the most blades a frame can hold: two meadows, close to
        /// combat zoom, toward the sun and away from it, with the blade counts against the lists' caps. Names gf_&lt;biome&gt;_...</summary>
        IEnumerator GrassFullShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var w = session.World; var g = w.Grid;
            string tag = "gf_" + opts.Get("biome", "auto");
            bool Grass(int t) => t >= 0 && w.Known[t] != 0 && w.Biome[t] == 2 && !w.IsUrban(t) && !w.IsRiver(t) && !w.IsLake(t) && (t >= w.Road.Length || w.Road[t] == 0);
            int start = session.Welcome.Start >= 0 ? session.Welcome.Start : g.N / 2;
            var picks = new List<int>();
            foreach (float apart in new[] { 0f, 12f })
            {
                int best = -1; float bestS = float.MinValue;
                for (int t = 0; t < g.N; t++)
                {
                    if (!Grass(t)) continue;
                    if (picks.Count > 0 && Mathf.Abs(g.DxWrap(g.CenterX(picks[0]), g.CenterX(t))) + Mathf.Abs(g.CenterZ(t) - g.CenterZ(picks[0])) < apart) continue;
                    int open = 0; float y0 = w.GroundHeight(g.CenterX(t), g.CenterZ(t)), rough = 0f;
                    for (int d = 0; d < 6; d++)
                    {
                        int n = g.Nb[t * 6 + d];
                        if (!Grass(n)) continue;
                        open++; rough += Mathf.Abs(w.GroundHeight(g.CenterX(n), g.CenterZ(n)) - y0);
                        for (int e = 0; e < 6; e++) if (Grass(g.Nb[n * 6 + e])) open++;
                    }
                    float far = Mathf.Abs(g.DxWrap(g.CenterX(start), g.CenterX(t))) + Mathf.Abs(g.CenterZ(t) - g.CenterZ(start));
                    float score = open - rough * 4f - far * .05f;
                    if (score > bestS) { bestS = score; best = t; }
                }
                if (best >= 0) picks.Add(best);
            }
            float sunYaw = sun != null ? Mathf.Atan2(-sun.transform.forward.x, -sun.transform.forward.z) * Mathf.Rad2Deg : 0f;
            for (int p = 0; p < picks.Count; p++)
            {
                var at = new Vector3(g.CenterX(picks[p]), 0, g.CenterZ(picks[p]));
                foreach (var (name, d, yaw, pitch) in new[] { ("close_sun", 3.2f, sunYaw, 40f), ("close_away", 3.2f, sunYaw + 180f, 40f), ("near", 2.2f, sunYaw + 60f, 45f),
                    ("combat4", 4.2f, sunYaw, -1f), ("combat", 6f, sunYaw + 180f, 50f), ("combat10", 10f, sunYaw + 45f, -1f), ("fade", 16f, sunYaw, -1f) })
                {
                    cam(at, d, yaw, pitch); yield return settle(1.2f); cam(at, d, yaw, pitch);
                    yield return GrassWait(.8f);
                    var f = grassField;
                    Debug.Log($"FB-SHOTS grassfull {p} {name} zoom {d:0.0} px {rts.Cam.pixelWidth}x{rts.Cam.pixelHeight} " + (f == null ? "field off" : $"blades {f.Counts[0]}/{f.Counts[1]}/{f.Counts[2]} spacing {f.SpacingPx:0.00} px tiles {f.TilesLast} map {f.MapSize:0}"));
                    yield return shot($"{tag}_{p}_{name}");
                    if (name != "near") continue;
                    bool ao = PerfFlags.OffSsao; PerfFlags.OffSsao = true;
                    yield return settle(.4f); yield return shot($"{tag}_{p}_{name}_noao");
                    PerfFlags.OffSsao = ao; yield return settle(.3f);
                }
                // a squad's zoom, toward the sun; then the same view without ambient occlusion and without the sun's shadows
                foreach (var (name, d, yaw, pitch) in new[] { ("closest", 1.6f, sunYaw, 34f), ("man", .5f, sunYaw + 35f, 20f) })
                {
                    cam(at, d, yaw, pitch); yield return settle(1.2f); cam(at, d, yaw, pitch);
                    yield return GrassWait(.8f);
                    var f = grassField;
                    if (f != null) Debug.Log($"FB-SHOTS grassfull {p} {name} zoom {d:0.0} blades {f.Counts[0]}/{f.Counts[1]}/{f.Counts[2]} spacing {f.SpacingPx:0.00} px tiles {f.TilesLast} map {f.MapSize:0}");
                    yield return shot($"{tag}_{p}_{name}");
                    if (p > 0) continue;
                    bool keepAo = PerfFlags.OffSsao; PerfFlags.OffSsao = true;
                    yield return settle(.4f); yield return shot($"{tag}_{p}_{name}_noao");
                    PerfFlags.OffSsao = keepAo;
                    if (sun == null) continue;
                    var keepShadows = sun.shadows; sun.shadows = LightShadows.None;
                    yield return settle(.4f); yield return shot($"{tag}_{p}_{name}_noshadow");
                    sun.shadows = keepShadows;
                }
            }
            rts.PitchOverride = -1f;
        }

        IEnumerator GrassWait(float s) { float until = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < until) yield return null; }
    }
}
