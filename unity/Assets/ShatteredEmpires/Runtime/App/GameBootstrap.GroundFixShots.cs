using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// fb/groundfix (2026-12-29, user: "near base walls when there is a crater tanks can sit in them and appear under the ground")
    /// captures (server staging server/sim/devGroundFixScenario.js 'fbcrater'; tools/fb-shots.mjs --scenario=crater): tanks
    /// parked on shell and bomb craters in the court beside a wall, in the yard, in a gate, on the approach road outside it and
    /// on open ground (gf_&lt;kind&gt;_close / _low), the base from above (gf_base_tactical, _night). An "FB-SHOTS groundfix audit"
    /// line per spot gives the ground height there, the crater's share of it and the hard-ground mask (0 under the base's
    /// paving). Before frames: --perf-off=groundfix.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        /// <summary>One audit line per staged spot (outside the capture coroutine: the terrain view holds pointers).</summary>
        void GroundFixAudit(JArray spots)
        {
            var view = session.World.View;
            foreach (var s in spots)
            {
                float x = (float)s["x"], z = (float)s["z"];
                int t = session.World.Grid.TileAt(x, z);
                float damage = t >= 0 ? view.DamageHeight(t, x, z) : 0f, mask = t >= 0 ? view.HardMask(t, x, z) : 1f;
                Debug.Log($"FB-SHOTS groundfix audit {s["kind"]}: ground {view.GroundHeight(x, z):0.000} crater {damage:0.000} hard mask {mask:0.00}");
            }
        }

        IEnumerator GroundFixShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            Debug.Log("FB-SHOTS groundfix staged " + battleKey + ": " + fbStage + " (off: " + SE.Runtime.PerfFlags.DescribeOff() + ")");
            var home = fbStage?["home"] is JObject h ? new Vector3((float)h["x"], 0, (float)h["z"]) : Vector3.zero;
            yield return settle(4f);
            if (fbStage?["spots"] is JArray spots)
            {
                GroundFixAudit(spots);
                foreach (var s in spots)
                {
                    var p = new Vector3((float)s["x"], 0, (float)s["z"]);
                    float yaw = (float)s["yaw"];
                    string kind = (string)s["kind"];
                    cam(p, 1.5f, yaw, 32f); yield return settle(.8f); yield return shot("gf_" + kind + "_close");
                    cam(p, 1.0f, yaw + 40f, 14f); yield return settle(.5f); yield return shot("gf_" + kind + "_low");
                }
            }
            cam(home, 7f, 150f, -1f); yield return settle(1f); yield return shot("gf_base_tactical");
            int keepTod = atmosphere.TimeOfDay;
            atmosphere.TimeOfDay = 3; atmosphere.GameplayMood();
            cam(home, 7f, 150f, -1f); yield return settle(2f); yield return shot("gf_base_tactical_night");
            atmosphere.TimeOfDay = keepTod; atmosphere.GameplayMood();
        }
    }
}
