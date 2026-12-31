using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using SE.Runtime.Effects;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/firelook (2026-12-30) proof captures, group 'firelate' on the 'fbfirelate' staging (tools/fb-shots.mjs --scenario=firelate): the
    /// forest fire's flames once the match is over ten minutes old, filmed as the player sees them (the user, watching live: "clipping
    /// and flashing and jumping with some of the flames"; stills had not shown it). Every drawn frame of a clip is saved, on the real
    /// clock (clip_&lt;name&gt;/f_###.jpg, its frame times in times.csv):
    ///   front   the hottest open stretch, side on, close;  slope   the steepest burning ground;  trees   the front among the most trees
    ///   turn    the camera turning through the end-on view;  zoom   the camera pulling out from close to the operational zoom
    ///   night   the open stretch by night
    /// stills fl_&lt;day|night&gt;_yaw&lt;0-3&gt; (four turns of the camera) and _op; the strips' counters over 60 s ("FB-SHOTS firelate counters");
    /// and the frame's cost with the lane's switches on and off ("FB-SHOTS perf firelate"). -fl-part clips,stills,count,night,perf picks parts.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator FireLateShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle, string dir)
        {
            if (!(fbStage?["fire2"] is Newtonsoft.Json.Linq.JObject f2)) { Debug.Log("FB-SHOTS firelate: no second fire"); yield break; }
            var fire = new Vector3((float)f2["x"], 0, (float)f2["z"]);
            float late = fbStage["fireLate"] != null ? (float)fbStage["fireLate"] : 0f;
            string parts = opts.Get("fl-part", "");
            bool Part(string p) => parts.Length == 0 || ("," + parts + ",").Contains("," + p + ",");
            // the fire runs three minutes first; the whole proof in a match over ten minutes old (unless the fire was lit early on purpose)
            float from = Mathf.Max(late + 180f, late > 300f ? 610f : 0f), w0 = Time.realtimeSinceStartup;
            while (session.ServerTime < from && Time.realtimeSinceStartup - w0 < 900f) { cam(fire, 11f, 20f, -1f); yield return null; }
            Debug.Log($"FB-SHOTS firelate starts at match time {session.ServerTime:0} s");

            var pts = new List<float4>(); var before = new List<float4>(); var trees = new float3[256];
            float H(float x, float z) => session.World.GroundHeight(x, z);
            int Trees(float x, float z, float r) => terrain != null ? terrain.TreePoints(x, z, r, trees) : 0;
            // the camera's turn that sees a line running at angle a (map xz) from its side, or along it (yaw 0 looks along map -z)
            float Side(float a) => Mathf.Atan2(-Mathf.Sin(a), -Mathf.Cos(a)) * Mathf.Rad2Deg;
            float Along(float a) => Mathf.Atan2(Mathf.Cos(a), -Mathf.Sin(a)) * Mathf.Rad2Deg;
            Vector3 at = fire; float line = 0f;
            IEnumerator Pick(string what)
            {
                cam(fire, 13f, 20f, -1f); yield return settle(3f);
                // a stretch that burns on: not one that dies down (nothing left to burn) while it is filmed
                fx.FrontPoints(before); yield return settle(4f); fx.FrontPoints(pts);
                float best = float.MinValue; float info = 0f;
                foreach (var p in pts)
                {
                    if (p.z < .25f) continue;
                    float then = 0f; foreach (var q in before) if (math.distance(p.xy, q.xy) < .7f) then = math.max(then, q.z);
                    float near = 0f;
                    foreach (var q in pts) { float d = math.distance(p.xy, q.xy); if (d < 1.6f) near += q.z * (1f - d / 1.6f); }
                    const float e = .3f;
                    float sl = math.length(new float2(H(p.x + e, p.y) - H(p.x - e, p.y), H(p.x, p.y + e) - H(p.x, p.y - e)) / (2 * e));
                    int nt = Trees(p.x, p.y, .9f);
                    float s = what == "slope" ? sl * (1f + .3f * near) : what == "trees" ? nt + near * .5f : near - .35f * nt - sl;
                    if (p.z < then * .85f) s -= 50f;
                    if (s > best) { best = s; at = new Vector3(p.x, 0, p.y); line = p.w; info = what == "slope" ? sl : what == "trees" ? nt : near; }
                }
                Debug.Log($"FB-SHOTS firelate {what}: at {at.x:0.00},{at.z:0.00} line {line * Mathf.Rad2Deg:0} deg, {info:0.00} ({pts.Count} points), match time {session.ServerTime:0}");
            }
            IEnumerator Clip(string name, float seconds, Func<float, (float d, float yaw)> view)
            {
                string cd = Path.Combine(dir, "clip_" + name); Directory.CreateDirectory(cd);
                foreach (var old in Directory.GetFiles(cd, "f_*.jpg")) File.Delete(old);
                const int W = 1920, HH = 1080;
                var v = view(0f); cam(at, v.d, v.yaw, -1f); yield return settle(3f);
                var csv = new System.Text.StringBuilder("frame,dt,server\n");
                // 30 frames a second in real time: paced by the frame cap, read back without waiting for the GPU
                int sync0 = QualitySettings.vSyncCount, rate0 = Application.targetFrameRate;
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 30;
                int msaa = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp ? Mathf.Max(1, urp.msaaSampleCount) : 1;
                var target = new RenderTexture(W, HH, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB) { antiAliasing = msaa };
                var pool = new System.Collections.Concurrent.ConcurrentBag<byte[]>();
                for (int w = 0; w < 10; w++) yield return null;
                float t0 = Time.realtimeSinceStartup; int k = 0, open = 0;
                while (Time.realtimeSinceStartup - t0 < seconds)
                {
                    v = view((Time.realtimeSinceStartup - t0) / seconds); cam(at, v.d, v.yaw, -1f);
                    yield return null;
                    var done = RenderTexture.GetTemporary(W, HH, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB, 1);
                    float aspect = rts.Cam.aspect; rts.Cam.aspect = W / (float)HH;
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(rts.Cam, new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target });
                    rts.Cam.aspect = aspect;
                    Graphics.Blit(target, done);
                    string path = Path.Combine(cd, $"f_{k:000}.jpg");
                    csv.Append(k).Append(',').Append(Time.unscaledDeltaTime.ToString("0.0000")).Append(',').Append(session.ServerTime.ToString("0.000")).Append('\n');
                    System.Threading.Interlocked.Increment(ref open);
                    UnityEngine.Rendering.AsyncGPUReadback.Request(done, 0, TextureFormat.RGBA32, req =>
                    {
                        RenderTexture.ReleaseTemporary(done);
                        if (req.hasError) { Debug.Log("FB-SHOTS clip frame: no readback"); System.Threading.Interlocked.Decrement(ref open); return; }
                        var data = req.GetData<byte>(); if (!pool.TryTake(out var px)) px = new byte[W * HH * 4];
                        Unity.Collections.NativeArray<byte>.Copy(data, px, px.Length);
                        System.Threading.Tasks.Task.Run(() => { try { File.WriteAllBytes(path, ImageConversion.EncodeArrayToJPG(px, UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB, W, HH, 0, 92)); } catch (Exception e) { Debug.Log("FB-SHOTS clip frame: " + e.Message); } finally { pool.Add(px); System.Threading.Interlocked.Decrement(ref open); } });
                    });
                    k++;
                    if (open > 60) break;   // the encoders fell behind: never fill the memory with frames
                }
                float took = Time.realtimeSinceStartup - t0;
                QualitySettings.vSyncCount = sync0; Application.targetFrameRate = rate0;
                File.WriteAllText(Path.Combine(cd, "times.csv"), csv.ToString());
                while (open > 0) yield return null;
                target.Release(); Destroy(target);
                Debug.Log($"FB-SHOTS firelate clip {name}: {k} frames in {took:0.00} s ({k / took:0.0} a second), match time {session.ServerTime:0}");
            }
            IEnumerator Stills(string tod)
            {
                yield return Pick("front");
                float side = Side(line);
                for (int y = 0; y < 4; y++) { cam(at, 3f, side + y * 90f, -1f); yield return settle(1.5f); yield return shot($"fl_{tod}_yaw{y}"); }
                cam(at, 1.9f, side + 40f, -1f); yield return settle(1.5f); yield return shot($"fl_{tod}_close");
                cam(at, 14f, side, -1f); yield return settle(2f); yield return shot($"fl_{tod}_op");
            }

            if (Part("clips"))
            {
                yield return Pick("front"); { float y = Side(line); yield return Clip("front", 10f, _ => (2.4f, y)); }
                yield return Pick("slope"); { float y = Side(line); yield return Clip("slope", 10f, _ => (2.6f, y)); }
                yield return Pick("trees"); { float y = Side(line); yield return Clip("trees", 10f, _ => (2.8f, y)); }
                yield return Pick("front"); { float y = Along(line); yield return Clip("turn", 10f, u => (3f, y - 40f + 80f * u)); }
                { float y = Side(line); yield return Clip("zoom", 10f, u => (2.6f * Mathf.Pow(6f, u), y)); }
            }
            if (Part("stills")) yield return Stills("day");
            if (Part("count"))
            {
                yield return Pick("front"); cam(at, 3.5f, Along(line), -1f); yield return settle(3f);
                // by the frame cap, not the screen: a window behind another gets a few frames a second with vsync on
                int syncC = QualitySettings.vSyncCount, rateC = Application.targetFrameRate; QualitySettings.vSyncCount = 0; Application.targetFrameRate = 60; yield return settle(1f);
                EffectsRenderer.ResetStripStats(); EffectsRenderer.StripStats = true; FireMarkers.ResetStats();
                float t0 = Time.realtimeSinceStartup, m0 = session.ServerTime;
                while (Time.realtimeSinceStartup - t0 < 60f) yield return null;
                EffectsRenderer.StripStats = false; QualitySettings.vSyncCount = syncC; Application.targetFrameRate = rateC;
                Debug.Log($"FB-SHOTS firelate counters, match time {m0:0}-{session.ServerTime:0} s, {EffectsRenderer.StatStripFrames} frames: playback error max {EffectsRenderer.StatPhaseErr * 100f:0.000} % of dt x frame rate, smallest advance {EffectsRenderer.StatPhaseMin:0.0000}; "
                    + $"largest step a frame: strip end {EffectsRenderer.StatEndStep:0.0000}, middle foot {EffectsRenderer.StatRootStep:0.0000}, card height {EffectsRenderer.StatHStep:0.0000} unit, fade {EffectsRenderer.StatFadeStep:0.0000}; "
                    + $"order swaps between overlapping strips {EffectsRenderer.StatSwaps}; marker step max {FireMarkers.StatStep:0.0000} ({FireMarkers.StatOver} over .02); CPU strips {EffectsRenderer.StatTickMs:0.0000} ms a frame, flame splat {EffectsRenderer.StatSplatMs:0.0000} ms a refill x {EffectsRenderer.StatSplats}");
            }
            if (Part("night"))
            {
                int keep = atmosphere.TimeOfDay;
                atmosphere.TimeOfDay = 3; atmosphere.GameplayMood(); yield return settle(8f);
                yield return Stills("night");
                yield return Pick("front"); { float y = Side(line); yield return Clip("night", 10f, _ => (2.4f, y)); }
                atmosphere.TimeOfDay = keep; atmosphere.GameplayMood(); yield return settle(4f);
            }
            if (Part("perf"))
            {
                yield return Pick("front");
                string[] lane = { "OffFireGrade", "OffFlameFlow", "OffFireSmoke6", "OffBurnFront", "OffCrownBurn", "OffFireLightMap", "OffBurnStages", "OffFireFar", "OffBurnDeath", "OffFlameSpread", "OffFlameProc", "OffFlameTongue", "OffFireVolume", "OffFireBody", "OffFireSheet", "OffFireShape", "OffFireStrip", "OffFireField" };
                void Off(bool off) { foreach (var f in lane) typeof(PerfFlags).GetField(f)?.SetValue(null, off); }
                int keepSync = QualitySettings.vSyncCount, keepRate = Application.targetFrameRate;
                QualitySettings.vSyncCount = 0; Application.targetFrameRate = 1000;
                var timing = new FrameTiming[1];
                foreach (var (zoom, d) in new[] { ("close", 3.5f), ("middle", 14f), ("far", 40f) })
                {
                    var ms = new double[2]; var main = new double[2]; var gpu = new double[2];
                    for (int pass = 0; pass < 6; pass++)
                    {
                        int o = pass & 1; Off(o == 1); cam(at, d, 20f, -1f); yield return settle(2f);
                        double s = 0, c = 0, gp = 0; int n = 0, got = 0; float t0 = Time.realtimeSinceStartup;
                        while (Time.realtimeSinceStartup - t0 < 2.5f)
                        {
                            yield return null; s += Time.unscaledDeltaTime * 1000.0; n++;
                            FrameTimingManager.CaptureFrameTimings();
                            if (FrameTimingManager.GetLatestTimings(1, timing) > 0) { c += timing[0].cpuMainThreadFrameTime; gp += timing[0].gpuFrameTime; got++; }
                        }
                        ms[o] += s / n / 3; main[o] += c / Math.Max(got, 1) / 3; gpu[o] += gp / Math.Max(got, 1) / 3;
                    }
                    Debug.Log($"FB-SHOTS perf firelate {zoom}: lane on {ms[0]:0.00} ms (main {main[0]:0.00}, gpu {gpu[0]:0.00}), off {ms[1]:0.00} ms (main {main[1]:0.00}, gpu {gpu[1]:0.00}), match time {session.ServerTime:0}");
                }
                Off(false); QualitySettings.vSyncCount = keepSync; Application.targetFrameRate = keepRate;
            }
            rts.PitchOverride = -1f;
        }
    }
}
