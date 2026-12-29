using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/wrecks (2026-12-28) captures, group 'wrecks' on the 'fbveh' staging (tools/fb-shots.mjs --scenario=wrecks; before:
    /// --perf-off=wreck2). Wrecks are staged on the client, as the main menu does:
    ///   wr_&lt;type&gt;_close / _tactical      each vehicle of the row beside its cold wreck, close and at tactical zoom
    ///   wr_row_battle / _tactical / _command / _strategic   the row of live vehicles each with its wreck behind it (zoom 7, 11, 16, 30)
    ///   wr_row_burning / wr_row_smoulder   the row with every wreck still burning, then smouldering (zoom 7)
    ///   wr_tank_burning_close              a burning tank wreck close
    ///   FB-SHOTS wreckperf lines           frame rate at tactical zoom over a field of 600 wrecks against the row's 14 alone (A/B)
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator WreckShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var g = session.World.Grid;
            Debug.Log("FB-SHOTS wrecks perf-off " + PerfFlags.DescribeOff());
            var vehIds = fbStage?["veh"] as JArray; var vehTypes = fbStage?["vehTypes"] as JArray;
            if (vehIds == null || vehTypes == null) { Debug.Log("FB-SHOTS wrecks: no 'fbveh' row"); yield break; }
            float face = fbStage?["yaw"] != null ? (float)fbStage["yaw"] : 0f;
            float fx = Mathf.Sin(face), fz = Mathf.Cos(face);
            var pairs = new List<(string type, Vector3 live, Vector3 wreck)>();
            for (int i = 0; i < vehIds.Count && i < vehTypes.Count; i++)
            {
                if (!units.TryGetPosition(session.Units, (int)vehIds[i], out var xz)) continue;
                var live = new Vector3(xz.x, 0, xz.y);
                pairs.Add(((string)vehTypes[i], live, live - new Vector3(fx, 0, fz) * .62f));   // behind it, facing the same way
            }
            BattlefieldState Staging(int burn, float behind)
            {
                var list = new List<WreckRecord>();
                foreach (var (type, live, _) in pairs)
                {
                    var at = live - new Vector3(fx, 0, fz) * behind;
                    int t = g.TileAt(at.x, at.z);
                    if (t >= 0) list.Add(new WreckRecord { Tile = t, Owner = 1, Type = type, Burning = burn == 1, Smoulder = burn == 2, HasPosition = true, X = at.x, Z = at.z, Yaw = face + .25f });
                }
                return new BattlefieldState { Wrecks = list.ToArray() };
            }
            BattlefieldState current = null;
            void Stage(BattlefieldState s) { current = s; if (session.Battlefield != s) { session.Battlefield = s; session.BattlefieldRevision++; } }
            void Keep() { if (current != null && session.Battlefield != current) { session.Battlefield = current; session.BattlefieldRevision++; } }

            var cold = Staging(0, .62f);
            Stage(cold); yield return settle(2f);
            float front = Mathf.Atan2(-fx, fz) * Mathf.Rad2Deg;   // looking back along the row from its front
            foreach (var (type, live, wreck) in pairs)
            {
                var mid = (live + wreck) * .5f;
                Keep(); cam(mid, 1.25f, front - 70f, 24f); yield return settle(.6f); Keep(); cam(mid, 1.25f, front - 70f, 24f); yield return shot("wr_" + type + "_close");
                cam(mid, 4f, front - 50f, -1f); yield return settle(.4f); yield return shot("wr_" + type + "_tactical");
            }
            if (pairs.Count == 0) yield break;
            var c = Vector3.zero; foreach (var p in pairs) c += p.live; c /= pairs.Count;
            Stage(Staging(0, 1f)); yield return settle(1f);
            foreach (var (tag, d, pitch) in new[] { ("battle", 7f, 32f), ("tactical", 11f, -1f), ("command", 16f, -1f), ("strategic", 30f, -1f) })
            {
                Keep(); cam(c, d, front - 30f, pitch); yield return settle(1.2f); Keep(); cam(c, d, front - 30f, pitch); yield return shot("wr_row_" + tag);
            }
            Stage(Staging(1, 1f)); cam(c, 7f, front - 30f, 32f); yield return settle(3f); yield return shot("wr_row_burning");
            Stage(Staging(2, 1f)); cam(c, 7f, front - 30f, 32f); yield return settle(3f); yield return shot("wr_row_smoulder");
            foreach (var (type, live, wreck) in pairs)
            {
                if (type != "tank") continue;
                Stage(Staging(1, .62f)); var mid = (live + wreck) * .5f;
                cam(mid, 1.25f, front - 70f, 24f); yield return settle(2f); Keep(); cam(mid, 1.25f, front - 70f, 24f); yield return shot("wr_tank_burning_close");
            }

            // the cost of many wrecks on screen: a field of 600 cold wrecks (every type) round the row against the row's own
            var field = new List<WreckRecord>();
            for (int k = 0; k < 600; k++)
            {
                float a = k * 2.39996f, r = .6f * Mathf.Sqrt(k + 4f);   // a sunflower spiral about .6 apart
                float x = c.x + Mathf.Cos(a) * r, z = c.z + Mathf.Sin(a) * r;
                int t = g.TileAt(x, z);
                if (t < 0) continue;
                field.Add(new WreckRecord { Tile = t, Owner = 1, Type = pairs[k % pairs.Count].type, HasPosition = true, X = x, Z = z, Yaw = k * 1.7f, Smoulder = false });
            }
            var many = new BattlefieldState { Wrecks = field.ToArray() };
            var few = Staging(0, 1f);
            Stage(many); cam(c, 11f, front - 30f, -1f); yield return settle(3f); yield return shot("wr_field_tactical");
            var fps = new float[2]; var n = new int[2];
            for (int k = 0; k < 6; k++)
            {
                Stage((k & 1) == 0 ? many : few);
                yield return settle(1f);
                float t0 = Time.realtimeSinceStartup; int frames = 0;
                while (Time.realtimeSinceStartup - t0 < 3f) { frames++; yield return null; }
                fps[k & 1] += frames / (Time.realtimeSinceStartup - t0); n[k & 1]++;
            }
            Debug.Log($"FB-SHOTS wreckperf tactical camera fps {field.Count} wrecks {fps[0] / n[0]:0.0}, {few.Wrecks.Length} wrecks {fps[1] / n[1]:0.0}");
            rts.PitchOverride = -1f;
        }
    }
}
