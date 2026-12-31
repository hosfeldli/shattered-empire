using System;
using System.Collections;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using SE.Core.Protocol;
using SE.Runtime.Cities;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// The authored city wall (2026-12-30, CityRenderer.Walls2.cs), group 'walllook' of the feedback shots ('fbwalls' staging:
    /// tools/fb-shots.mjs --scenario=walllook). For each level: whole, from the play camera, outside and inside a gate, gate shut and
    /// held open, and close; in work (the pieces beside the gate and the gate itself); damaged (one piece in each band, the gate
    /// too); breached. Level, health, progress and the breach are set on this client's copy only. Names walllook_l&lt;level&gt;_&lt;what&gt;.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator WallLookShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var g = session.World.Grid;
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            var home = P(fbStage?["home"]);
            int siteId = fbStage?["home"]?["id"] != null ? (int)fbStage["home"]["id"] : 0;
            yield return settle(3f);
            if (!session.Objectives.TryGetValue(siteId, out var site0)) { Debug.Log("FB-SHOTS walllook: no base staged"); yield break; }
            var real = new List<BuildingRecord>();
            foreach (var b in session.Structures.Buildings.Values) if (b.IsWall && b.WallSite == siteId) real.Add(b);
            int gateAt = real.FindIndex(b => b.Type == "city_gate");
            if (gateAt < 0) { Debug.Log("FB-SHOTS walllook: no gate among " + real.Count + " pieces"); yield break; }
            var gate = real[gateAt];
            // the walls by their distance along the ring from the gate: 0 and 1 stand beside it
            float Off(BuildingRecord b) => Mathf.Abs(Mathf.DeltaAngle(b.WallAngle * Mathf.Rad2Deg, gate.WallAngle * Mathf.Rad2Deg));
            var walls = real.FindAll(b => b.Type == "city_wall");
            walls.Sort((p, q) => Off(p).CompareTo(Off(q)));
            Debug.Log($"FB-SHOTS walllook: {real.Count} pieces, {walls.Count} walls, radius {gate.WallRadius:0.00}");
            Vector3 OnRing(float bearing) => new Vector3(gate.WallCx + Mathf.Sin(bearing) * gate.WallRadius, 0, gate.WallCz + Mathf.Cos(bearing) * gate.WallRadius);
            var mouth = OnRing(gate.WallAngle);
            // the view yaw from outside the wall toward the base (map z is Unity -z)
            float inward = Mathf.Atan2(g.DxWrap(mouth.x, home.x), -(home.z - mouth.z)) * Mathf.Rad2Deg;
            float side = walls.Count > 0 && Mathf.DeltaAngle(gate.WallAngle * Mathf.Rad2Deg, walls[0].WallAngle * Mathf.Rad2Deg) < 0f ? -1f : 1f;
            var beside = OnRing(gate.WallAngle + side * (gate.WallHalf + .16f));   // the gate house and the first bays

            var shown = new List<BuildingRecord>();
            int gone = -1; float[] rubble = null;
            void Apply()
            {
                foreach (var b in shown) session.Structures.Buildings[b.Id] = b;
                if (gone >= 0) session.Structures.Buildings.Remove(gone);
                var s = session.Objectives[siteId]; s.WallRubble = rubble; s.WallR = gate.WallRadius; session.Objectives[siteId] = s;
                city.RefreshWalls();
            }
            bool Lost()
            {
                foreach (var b in shown)
                    if (!session.Structures.Buildings.TryGetValue(b.Id, out var now) || now.Hp != b.Hp || now.Level != b.Level || now.Done != b.Done || now.Progress != b.Progress) return true;
                if (gone >= 0 && session.Structures.Buildings.ContainsKey(gone)) return true;
                return session.Objectives.TryGetValue(siteId, out var s) && (s.WallRubble?.Length ?? 0) != (rubble?.Length ?? 0);
            }
            // wait, putting the look back whenever a server update of a piece or the site replaced it, and on until 1.5 quiet seconds
            IEnumerator Hold(float seconds)
            {
                float start = Time.realtimeSinceStartup, last = -1f;
                while (true)
                {
                    float now = Time.realtimeSinceStartup;
                    if (Lost()) { Apply(); last = now; }
                    if (now >= start + seconds && (last < 0f || now >= last + 1.5f) || now >= start + 25f) yield break;
                    yield return null;
                }
            }
            IEnumerator View(string name, Vector3 at, float d, float yaw, float pitch, float wait = 1.2f)
            {
                cam(at, d, yaw, pitch); yield return Hold(wait); cam(at, d, yaw, pitch); yield return shot("walllook_" + name);
            }
            void Look(int level, Action<List<BuildingRecord>> change)
            {
                shown.Clear(); gone = -1; rubble = null;
                foreach (var b in real) { var c = b; c.Level = level; c.Hp = 100; c.Done = true; c.Progress = 100; shown.Add(c); }
                change?.Invoke(shown);
                Apply();
            }
            void Set(List<BuildingRecord> list, int id, int hp, bool done = true, int progress = 100)
            {
                int i = list.FindIndex(b => b.Id == id); var c = list[i];
                c.Hp = hp; c.Done = done; c.Progress = progress; list[i] = c;
            }

            for (int level = 1; level <= 3; level++)
            {
                string l = "l" + level + "_";
                Look(level, null);
                yield return View(l + "play", home, 8f, inward + 20f, -1f, 3f);
                yield return View(l + "gate_shut", mouth, 3f, inward + 18f, 36f, 2f);
                yield return View(l + "close", beside, 1.5f, inward + side * 25f, 28f);
                yield return View(l + "inside", mouth, 3f, inward + 200f, 36f);
                CityRenderer.HoldGatesOpen = true;
                yield return View(l + "gate_open", mouth, 3f, inward + 18f, 36f, 2.2f);
                yield return View(l + "gate_open_inside", beside, 2f, inward + 205f, 34f);
                CityRenderer.HoldGatesOpen = false;
                // in work: the pieces beside the gate at a third and two thirds, the gate in its forms
                Look(level, list => { if (walls.Count > 0) Set(list, walls[0].Id, 100, false, 35); if (walls.Count > 1) Set(list, walls[1].Id, 100, false, 70); Set(list, gate.Id, 100, false, 60); });
                yield return View(l + "work_play", mouth, 5.5f, inward + 18f, -1f, 2.5f);
                yield return View(l + "work_close", beside, 2.2f, inward + side * 20f, 32f);
                // damaged: the gate heavily, the pieces about it chipped, heavily and critically
                int[] hps = { 45, 20, 70, 45 };
                Look(level, list => { Set(list, gate.Id, 45); for (int k = 0; k < hps.Length && k < walls.Count; k++) Set(list, walls[k].Id, hps[k]); });
                yield return View(l + "hurt_play", mouth, 5.5f, inward + 18f, -1f, 2.5f);
                yield return View(l + "hurt_close", beside, 2.2f, inward + side * 20f, 32f);
                // breached: a piece beside the gate destroyed
                if (walls.Count > 0)
                {
                    var lost = walls[0];
                    Look(level, list => { list.RemoveAll(b => b.Id == lost.Id); gone = lost.Id; rubble = new[] { lost.WallAngle, lost.WallHalf }; });
                    var gap = OnRing(lost.WallAngle);
                    float gapIn = Mathf.Atan2(g.DxWrap(gap.x, home.x), -(home.z - gap.z)) * Mathf.Rad2Deg;
                    yield return View(l + "breach_play", gap, 5.5f, gapIn + 18f, -1f, 2.5f);
                    yield return View(l + "breach_close", gap, 2.4f, gapIn + 20f, 32f);
                }
            }
            foreach (var b in real) session.Structures.Buildings[b.Id] = b;
            var back = session.Objectives[siteId]; back.WallRubble = site0.WallRubble; back.WallR = site0.WallR; session.Objectives[siteId] = back;
            city.RefreshWalls();
        }
    }
}
