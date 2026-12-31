using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Base kit (2026-12-30) captures, group 'faclook' of the feedback shots ('fbart' staging: tools/fb-shots.mjs --scenario=art
    /// --only=faclook): the whole base from the play camera from two sides, then each facility from the front and the back, and
    /// damaged and heavily damaged (health set on this client's copy only). Names faclook_&lt;what&gt;. The rules the
    /// buildings are judged by: docs/art/BASE_KIT.md.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator FacilityLookShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            var g = session.World.Grid;
            Vector3 P(JToken t) => t is JObject o ? new Vector3((float)o["x"], 0, (float)o["z"]) : Vector3.zero;
            float YawAlong(float dx, float dz) => Mathf.Atan2(dx, -dz) * Mathf.Rad2Deg;
            IEnumerator View(string name, Vector3 at, float d, float yaw, float pitch, float wait)
            {
                cam(at, d, yaw, pitch); yield return settle(wait); cam(at, d, yaw, pitch); yield return shot("faclook_" + name);
            }
            var home = P(fbStage?["home"]);
            yield return settle(3f);
            yield return View("base_a", home, 7.5f, 35f, -1f, 3f);
            yield return View("base_b", home, 7.5f, 215f, -1f, 2f);
            yield return View("base_far", home, 16f, 35f, -1f, 2f);
            if (!(fbStage?["facilities"] is JArray facs)) { Debug.Log("FB-SHOTS faclook: no facilities staged"); yield break; }
            foreach (var f in facs)
            {
                var at = P(f); string type = (string)f["type"] ?? "facility"; int id = (int)f["id"];
                if (!session.Structures.Buildings.TryGetValue(id, out var real)) { Debug.Log("FB-SHOTS faclook: not seen " + type); continue; }
                float yaw = real.HasYaw ? real.Yaw : Mathf.Atan2(g.DxWrap(at.x, home.x), home.z - at.z);
                float front = YawAlong(-Mathf.Sin(yaw), -Mathf.Cos(yaw));   // the camera looks at the front
                yield return View(type + "_front", at, 2.3f, front + 32f, 42f, 1.2f);
                yield return View(type + "_back", at, 2.3f, front + 212f, 42f, .8f);
                foreach (var (hp, look) in new[] { (50, "hurt"), (25, "wreck") })
                {
                    var b = real; b.Hp = hp; session.Structures.Buildings[id] = b; city.DirtyAll();
                    cam(at, 2.3f, front + 32f, 42f);
                    for (float until = Time.realtimeSinceStartup + 2.2f; Time.realtimeSinceStartup < until;)
                    {
                        if (session.Structures.Buildings.TryGetValue(id, out var now) && now.Hp != hp) { session.Structures.Buildings[id] = b; city.DirtyAll(); }
                        yield return null;
                    }
                    yield return shot("faclook_" + type + "_" + look);
                }
                session.Structures.Buildings[id] = real; city.DirtyAll();
            }
        }
    }
}
