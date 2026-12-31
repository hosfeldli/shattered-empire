using System;
using System.Collections;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Base kit (2026-12-30) captures, group 'silolaunch' of the feedback shots ('fbart' staging: tools/fb-shots.mjs
    /// --scenario=art --only=silolaunch): your missile silo armed (the sandbox scenario 'nuke' puts a missile in it), then one
    /// launch in lockstep, a frame every tenth of a second: the blast doors run apart on their rails, the missile leaves the
    /// shaft past the service tower, the doors shut again. Names silolaunch_shut, silolaunch_NN (tenths of a second after the
    /// launch), silolaunch_closing, silolaunch_after; FB-SHOTS silolaunch lines say what was launched and when.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        IEnumerator SiloLaunchShots(Action<Vector3, float, float, float> cam, Func<string, IEnumerator> shot, Func<float, IEnumerator> settle)
        {
            bool staged = false;
            net?.Command(new JObject { ["c"] = "sandbox", ["op"] = "scenario", ["key"] = "nuke" }, r => staged = true);
            int silo = 0; Vector3 at = default; float yaw = 0;
            for (float until = Time.realtimeSinceStartup + 20f; Time.realtimeSinceStartup < until && silo == 0;)
            {
                if (staged)
                    foreach (var b in session.Structures.Buildings.Values)
                        if (b.Type == "missile_silo" && b.Owner == session.CivId && b.Done && b.Missiles > 0 && b.HasPosition)
                        { silo = b.Id; at = new Vector3(b.X, 0, b.Z); yaw = b.HasYaw ? b.Yaw : 0f; break; }
                yield return null;
            }
            if (silo == 0) { Debug.Log("FB-SHOTS silolaunch: no armed silo"); yield break; }
            float front = Mathf.Atan2(-Mathf.Sin(yaw), Mathf.Cos(yaw)) * Mathf.Rad2Deg;   // the camera looks at the front
            void Aim() => cam(at, 2.6f, front + 32f, 38f);
            Aim(); yield return settle(3f); Aim(); yield return shot("silolaunch_shut");

            // a target in range: 20 away in one of eight directions (the first the server takes)
            bool sent = false;
            for (int k = 0; k < 8 && !sent; k++)
            {
                float a = yaw + Mathf.PI + k * Mathf.PI / 4; bool answered = false;
                float x = at.x + Mathf.Sin(a) * 20f, z = at.z + Mathf.Cos(a) * 20f;
                net?.Command(new JObject { ["c"] = "missileLaunch", ["id"] = silo, ["point"] = new JObject { ["x"] = session.World.Grid.BaseX(x), ["z"] = z } }, r =>
                {
                    answered = true; sent = string.IsNullOrEmpty(r.Error);
                    Debug.Log("FB-SHOTS silolaunch: silo " + silo + " toward " + x.ToString("0.0") + "," + z.ToString("0.0") + " " + (sent ? "launched" : r.Error));
                });
                for (float until = Time.realtimeSinceStartup + 5f; !answered && Time.realtimeSinceStartup < until;) yield return null;
            }
            for (float until = Time.realtimeSinceStartup + 5f; city.SiloLaunchAge(silo) < 0f && Time.realtimeSinceStartup < until;) yield return null;
            if (city.SiloLaunchAge(silo) < 0f) { Debug.Log("FB-SHOTS silolaunch: no launch seen"); yield break; }
            int keep = Time.captureFramerate;
            Time.captureFramerate = 30;   // lockstep: the pictures are evenly spaced however long each one takes to draw
            try
            {
                float next = 0f;
                for (int guard = 0; guard < 3000 && city.SiloLaunchAge(silo) is >= 0f and < 3.2f; guard++)
                {
                    Aim();
                    float age = city.SiloLaunchAge(silo);
                    if (age >= next) { next = Mathf.Floor(age * 10f) / 10f + .1f; yield return shot("silolaunch_" + Mathf.RoundToInt(age * 10f).ToString("00")); }
                    else yield return null;
                }
                foreach (var (when, name) in new[] { (8.4f, "closing"), (10.6f, "after") })
                {
                    while (city.SiloLaunchAge(silo) is >= 0f and var t && t < when) { Aim(); yield return null; }
                    yield return shot("silolaunch_" + name);
                }
            }
            finally { Time.captureFramerate = keep; }
        }
    }
}
