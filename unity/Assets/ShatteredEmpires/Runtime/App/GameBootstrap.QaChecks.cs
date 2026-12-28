using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using SE.Runtime.Input;
using SE.Runtime.Session;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/qamove (2026-12-28) in-player checks of the order and selection paths. They run with -fb-shots FOLDER -battle fbqa
    /// (server/sim/devQaScenario.js stageQa: 108 mixed units, 12 aircraft, the two free sites nearest the army). Each
    /// check goes through the code a click or key runs and writes FB-QA lines to the player log, plus a few window PNGs:
    ///   qatype   select one rifle squad and one tank, then select like units (the select_type action, Q in both schemes)
    ///            on screen and map-wide. Logged: the count of each type selected against the count the army holds, and
    ///            the keys both schemes bind to select_type and select_local.
    ///   qaqueue  the ground army right-clicks the first site (Commander.DevRightClick -> ActionContextOrder), then
    ///            Shift + right-clicks the second, as the player does (InputFacade.DevShift holds Shift for that click).
    ///            Logged: each order's kind and the server's answer, and when each site turns yours (up to 240 s).
    /// -fb-only qatype / qaqueue runs one of them.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator QaChecks(string dir, string only)
        {
            bool Want(string group) => only == ",," || only.Contains("," + group + ",");
            IEnumerator Shot(string name) { yield return null; ScreenCapture.CaptureScreenshot(Path.Combine(dir, name + ".png")); Debug.Log("FB-QA shot " + name); yield return null; yield return null; }
            IEnumerator WaitReal(float s) { float until = Time.realtimeSinceStartup + s; while (Time.realtimeSinceStartup < until) yield return null; }
            var army = new List<int>();
            if (fbStage?["army"] is JArray a) foreach (var t in a) army.Add((int)t);
            var st = session.Units;
            int TypeOf(int id) => st.SlotOf.TryGetValue(id, out int slot) && st.Records[slot].InUse ? st.Records[slot].TypeIndex : -1;
            float started = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - started < 20f && army.Count > 0 && TypeOf(army[0]) < 0) yield return null;
            rts.UserControl = true;
            var centre = fbStage?["centre"] is JObject c ? new Vector3((float)c["x"], 0, (float)c["z"]) : Vector3.zero;
            void Look(Vector3 f, float d) { rts.PitchOverride = 55f; f.y = session.World.GroundHeight(f.x, f.z); rts.Focus = f; rts.Distance = rts.TargetDistance = d; rts.Yaw = 20f; rts.Apply(); }

            if (Want("qatype"))
            {
                Look(centre, 14f);
                yield return WaitReal(1.5f);
                int rifle = st.Types.IndexOf("rifle_squad"), tank = st.Types.IndexOf("tank");
                int pickRifle = army.Find(id => TypeOf(id) == rifle), pickTank = army.Find(id => TypeOf(id) == tank);
                int haveRifle = 0, haveTank = 0, haveOther = 0;
                foreach (int id in army) { int k = TypeOf(id); if (k == rifle) haveRifle++; else if (k == tank) haveTank++; else if (k >= 0) haveOther++; }
                foreach (bool onScreen in new[] { true, false })
                {
                    units.Selected.Clear(); units.Selected.Add(pickRifle); units.Selected.Add(pickTank);
                    int n = commander.SelectSelectedTypes(onScreen);
                    int gotRifle = 0, gotTank = 0, gotOther = 0;
                    foreach (int id in units.Selected) { int k = TypeOf(id); if (k == rifle) gotRifle++; else if (k == tank) gotTank++; else gotOther++; }
                    Debug.Log($"FB-QA qatype {(onScreen ? "screen" : "map")}: selected {n} (rifle_squad {gotRifle}/{haveRifle}, tank {gotTank}/{haveTank}, other types {gotOther} of {haveOther})");
                    yield return Shot(onScreen ? "qatype_screen" : "qatype_map");
                }
                Debug.Log($"FB-QA qatype keys: scheme {(InputFacade.WasdScheme ? "WASD" : "Arrow")} select_type {InputFacade.KeyFor("select_type")} select_local {InputFacade.KeyFor("select_local")}");
                units.Selected.Clear();
            }

            if (Want("qaqueue"))
            {
                var sites = new List<int>();
                if (fbStage?["sites"] is JArray s) foreach (var t in s) sites.Add((int)t);
                var ground = army.FindAll(id => { int k = TypeOf(id); string n = k >= 0 ? st.Types.Name(k) : ""; return k >= 0 && n != "helicopter" && n != "jet_fighter"; });
                if (sites.Count < 2 || !session.Objectives.ContainsKey(sites[0]) || !session.Objectives.ContainsKey(sites[1])) Debug.Log("FB-QA qaqueue: no two free sites staged");
                else
                {
                    var A = session.Objectives[sites[0]]; var B = session.Objectives[sites[1]];
                    var pa = new Vector3(A.X, 0, A.Z); var pb = new Vector3(B.X, 0, B.Z);
                    Look(pa, 16f); yield return WaitReal(1f);
                    var first = commander.DevRightClick(ground, pa);
                    yield return WaitReal(.4f);
                    Look(pb, 16f); yield return WaitReal(.6f);
                    InputFacade.DevShift = true;
                    Commander.Order second;
                    try { second = commander.DevRightClick(ground, pb); } finally { InputFacade.DevShift = false; }
                    float issued = Time.realtimeSinceStartup;
                    yield return WaitReal(1.5f);
                    Debug.Log($"FB-QA qaqueue order 1: {first?.Kind} {first?.State} {first?.Reason} | order 2 (Shift): {second?.Kind} {second?.State} {second?.Reason} | {ground.Count} units, sites {A.Id} '{A.Name}' then {B.Id} '{B.Name}'");
                    Look((pa + pb) * .5f, 26f);
                    yield return Shot("qaqueue_0_issued");
                    float takenA = -1f, takenB = -1f;
                    while (Time.realtimeSinceStartup - issued < 240f && (takenA < 0 || takenB < 0))
                    {
                        if (takenA < 0 && session.Objectives.TryGetValue(A.Id, out var na) && na.Owner == session.CivId) { takenA = Time.realtimeSinceStartup - issued; yield return Shot("qaqueue_1_first_taken"); }
                        if (takenB < 0 && session.Objectives.TryGetValue(B.Id, out var nb) && nb.Owner == session.CivId) { takenB = Time.realtimeSinceStartup - issued; yield return Shot("qaqueue_2_second_taken"); }
                        yield return WaitReal(.5f);
                    }
                    Debug.Log($"FB-QA qaqueue result: first site taken at {(takenA < 0 ? "never" : takenA.ToString("0") + " s")}, second at {(takenB < 0 ? "never" : takenB.ToString("0") + " s")}, order {(takenA >= 0 && takenB >= 0 ? (takenA <= takenB ? "first then second" : "SECOND FIRST") : "incomplete")}");
                }
            }
            rts.PitchOverride = -1f;
        }
    }
}
