using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/terrainlook (2026-12-28) captures. Group 'terrainlook' of the feedback shots (any staging; tools/fb-shots.mjs
    /// --scenario=terrainlook runs it on 'fbveh', add --map=medium for the procedural generator):
    ///   tl_relief_&lt;k&gt;_cmd / _mid / _low   the open ground with the most relief at the command camera (zoom 30, the match's
    ///                                         opening zoom), at 16 and low at 9; tl_home_cmd your base at zoom 30
    ///   FB-SHOTS tlperf lines                 frame rate at the command camera with the relief shading on and off (A/B, one run)
    ///   tl_veh_&lt;type&gt;_close / _tactical      each vehicle of the 'fbveh' row beside its wreck (client-staged wrecks), close and
    ///                                         at tactical zoom; tl_veh_row_* the row with its wrecks
    /// Main menu: <c>-tl-menu &lt;dir&gt;</c> captures the title backdrop (tl_menu_view) and each of its wrecks close
    /// (tl_menu_wreck_&lt;k&gt;_close / _mid), then quits. Before frames: <c>-perf-off relief</c> / <c>unitwrecks</c> / <c>sitetrucks</c>.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        bool tlMenuStarted;

        IEnumerator TerrainLookShots(string dir, Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var w = session.World; var g = w.Grid;
            Debug.Log("FB-SHOTS terrainlook perf-off " + PerfFlags.DescribeOff());
            int start = session.Welcome.Start >= 0 ? session.Welcome.Start : g.N / 2;
            var home = new Vector3(g.CenterX(start), 0, g.CenterZ(start));
            // the open ground with the most relief: the spread of land heights within 7 hexes, three spots apart from each other
            // and from the levelled base apron
            var spots = new List<(Vector3 at, float score)>();
            for (int r = 8; r < g.H - 8; r += 3)
                for (int q = 8; q < g.W - 8; q += 3)
                {
                    int c = r * g.W + q;
                    var at = new Vector3(g.CenterX(c), 0, g.CenterZ(c));
                    if (Mathf.Abs(g.DxWrap(home.x, at.x)) < 20f && Mathf.Abs(at.z - home.z) < 20f) continue;
                    int land = 0, all = 0; double sum = 0, sq = 0;
                    for (int dr = -7; dr <= 7; dr++)
                        for (int dq = -7; dq <= 7; dq++)
                        {
                            if (dq * dq + dr * dr > 49) continue;
                            int t = (r + dr) * g.W + q + dq; all++;
                            if (w.Known[t] == 0 || w.IsSea(t) || w.IsLake(t) || w.IsRiver(t) || w.IsUrban(t)) continue;
                            float h = w.Height[t]; if (h > 1.14f) continue; land++; sum += h; sq += h * h;
                        }
                    if (land < all * .92f) continue;
                    double mean = sum / land;
                    spots.Add((at, (float)Math.Sqrt(Math.Max(0, sq / land - mean * mean))));
                }
            spots.Sort((a, b) => b.score.CompareTo(a.score));
            var picked = new List<Vector3>();
            foreach (var s in spots)
            {
                if (picked.Count >= 3) break;
                bool apart = true;
                foreach (var p in picked) if ((p - s.at).sqrMagnitude < 30f * 30f) apart = false;
                if (apart) { picked.Add(s.at); Debug.Log($"FB-SHOTS terrainlook relief spot {picked.Count - 1} at {s.at.x:0.0},{s.at.z:0.0} height std {s.score:0.000}"); }
            }
            cam(home, 30f, 30f, -1f); yield return settle(4f); cam(home, 30f, 30f, -1f); yield return shot("tl_home_cmd");
            for (int k = 0; k < picked.Count; k++)
            {
                cam(picked[k], 30f, 30f, -1f); yield return settle(3f); cam(picked[k], 30f, 30f, -1f); yield return shot("tl_relief_" + k + "_cmd");
                cam(picked[k], 16f, 30f, -1f); yield return settle(1.5f); yield return shot("tl_relief_" + k + "_mid");
                cam(picked[k], 9f, 75f, 30f); yield return settle(1.5f); yield return shot("tl_relief_" + k + "_low");
            }
            rts.PitchOverride = -1f;
            // the shading's cost at the command camera: frame rate over 3 s windows, on / off / on / off / on / off
            if (picked.Count > 0)
            {
                cam(picked[0], 30f, 30f, -1f); yield return settle(2f);
                bool was = PerfFlags.OffRelief;
                var fps = new float[2]; var n = new int[2];
                for (int k = 0; k < 6; k++)
                {
                    PerfFlags.OffRelief = (k & 1) != 0;
                    yield return null; yield return null;
                    float t0 = Time.realtimeSinceStartup; int frames = 0;
                    while (Time.realtimeSinceStartup - t0 < 3f) { frames++; yield return null; }
                    fps[k & 1] += frames / (Time.realtimeSinceStartup - t0); n[k & 1]++;
                }
                PerfFlags.OffRelief = was;
                Debug.Log($"FB-SHOTS tlperf command camera fps relief on {fps[0] / n[0]:0.0}, off {fps[1] / n[1]:0.0}");
            }

            // the 'fbveh' row: each vehicle with its wreck beside it (wrecks staged on the client, as the main menu does)
            var vehIds = fbStage?["veh"] as JArray; var vehTypes = fbStage?["vehTypes"] as JArray;
            if (vehIds == null || vehTypes == null) yield break;
            float face = fbStage?["yaw"] != null ? (float)fbStage["yaw"] : 0f;
            float fx = Mathf.Sin(face), fz = Mathf.Cos(face);
            var wrecks = new List<WreckRecord>();
            var pairs = new List<(string type, Vector3 live, Vector3 wreck)>();
            for (int i = 0; i < vehIds.Count && i < vehTypes.Count; i++)
            {
                string type = (string)vehTypes[i];
                if (!units.TryGetPosition(session.Units, (int)vehIds[i], out var xz)) continue;
                var live = new Vector3(xz.x, 0, xz.y);
                var at = live - new Vector3(fx, 0, fz) * .62f;   // behind it, facing the same way
                int t = g.TileAt(at.x, at.z);
                if (t < 0) continue;
                wrecks.Add(new WreckRecord { Tile = t, Owner = 1, Type = type, Burning = false, HasPosition = true, X = at.x, Z = at.z, Yaw = face + .25f });
                pairs.Add((type, live, at));
            }
            var staged = new BattlefieldState { Wrecks = wrecks.ToArray() };
            void Stage() { if (session.Battlefield != staged) { session.Battlefield = staged; session.BattlefieldRevision++; } }
            Stage(); yield return settle(2f);
            float front = Mathf.Atan2(-fx, fz) * Mathf.Rad2Deg;   // YawAlong(-sin, -cos): looking back along the row from its front
            foreach (var (type, live, wreck) in pairs)
            {
                var mid = (live + wreck) * .5f;
                Stage(); cam(mid, 1.25f, front - 70f, 24f); yield return settle(.6f); Stage(); cam(mid, 1.25f, front - 70f, 24f); yield return shot("tl_veh_" + type + "_close");
                cam(mid, 4f, front - 50f, -1f); yield return settle(.4f); yield return shot("tl_veh_" + type + "_tactical");
            }
            if (pairs.Count > 0)
            {
                var c = Vector3.zero; foreach (var p in pairs) c += p.live; c /= pairs.Count;
                Stage(); cam(c, 7f, front - 30f, 32f); yield return settle(1f); yield return shot("tl_veh_row_battle");
                cam(c, 16f, front - 30f, -1f); yield return settle(1f); yield return shot("tl_veh_row_command");
            }
            rts.PitchOverride = -1f;
        }

        /// <summary>-tl-menu &lt;dir&gt;: the title backdrop and its wrecks close, then quit. Each camera is set and rendered in the same
        /// coroutine step, after the menu's own camera animation for that frame.</summary>
        IEnumerator TerrainLookMenuShots()
        {
            string dir = opts.Get("tl-menu");
            if (string.IsNullOrEmpty(dir) || dir == "1") dir = Path.Combine(Application.persistentDataPath, "tl-menu");
            Directory.CreateDirectory(dir);
            Debug.Log("TL-MENU perf-off " + PerfFlags.DescribeOff());
            while (terrain.DirtyCount > 0) yield return null;
            yield return new WaitForSecondsRealtime(4f);
            void Save(string name)
            {
                int width = Mathf.Max(1600, Screen.width), height = Mathf.Max(900, Mathf.RoundToInt(width * Screen.height / (float)Mathf.Max(1, Screen.width)));
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.SetPixels32(RenderShot(width, height)); tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG());
                Destroy(tex);
                Debug.Log("TL-MENU " + name);
            }
            yield return null; Save("tl_menu_view");
            var wr = session.Battlefield?.Wrecks ?? Array.Empty<WreckRecord>();
            for (int k = 0; k < wr.Length; k++)
            {
                var at = new Vector3(wr[k].X, 0, wr[k].Z);
                foreach (var (tag, d, yawOff, pitch) in new[] { ("close", 1.3f, 40f, 24f), ("mid", 3.4f, 15f, 30f) })
                {
                    for (int f = 0; f < 20; f++) yield return null;   // the wreck batches and shadows settle at the new view
                    rts.PitchOverride = pitch;
                    rts.Focus = new Vector3(at.x, session.World.GroundHeight(at.x, at.z), at.z);
                    rts.Distance = rts.TargetDistance = d; rts.Yaw = wr[k].Yaw * Mathf.Rad2Deg + yawOff; rts.Apply();
                    yield return null;
                    rts.PitchOverride = pitch;
                    rts.Focus = new Vector3(at.x, session.World.GroundHeight(at.x, at.z), at.z);
                    rts.Distance = rts.TargetDistance = d; rts.Yaw = wr[k].Yaw * Mathf.Rad2Deg + yawOff; rts.Apply();
                    Save("tl_menu_wreck_" + k + "_" + wr[k].Type + "_" + tag);
                }
            }
            Debug.Log("TL-MENU done");
            Application.Quit();
        }
    }
}
