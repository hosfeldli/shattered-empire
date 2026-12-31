using System.Collections.Generic;
using SE.Core.Protocol;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// Strategic missile presentation driven by the econ snapshot (nuke pass, 2026-12-13; docs/balance/NUKE.md):
    /// - an inbound strike (econ `ms`, not ours) sounds the air-raid siren when it first appears, again at 10 s and in the
    ///   last 4 s (the ground marker and the countdown banner are Commander.Action / Hud.Shell);
    /// - fallout zones (`fz`) hang a thin sickly haze over the blast core while they last (near the view only);
    /// - our armed silos breathe steam from their vents (launch prep: a missile is ready).
    /// Nothing runs while there is no strike, zone or armed silo.
    /// </summary>
    public sealed partial class GameBootstrap
    {
        readonly Dictionary<int, int> nukeSirens = new Dictionary<int, int>();   // missile id -> warnings sounded (1 launch, 2 at 10 s, 3 final)
        float nukeHazeAt, nukeVentAt;

        void UpdateNuke(float dt)
        {
            if (session == null || fx == null) return;
            float since = Time.time - session.StrategicAt;
            var ms = session.StrategicMissiles;
            if (ms != null && ms.Count > 0)
                foreach (var m in ms)
                {
                    int id = ProtocolDecoder.Int(m["id"]);
                    if (ProtocolDecoder.Int(m["o"], -1) == session.CivId) continue;
                    float left = ProtocolDecoder.Float(m["left"]) - since;
                    nukeSirens.TryGetValue(id, out int sounded);
                    int due = left <= 4f ? 3 : left <= 10f ? 2 : 1;
                    if (left > 0f && due > sounded)
                    {
                        nukeSirens[id] = due;
                        audioDirector?.Siren(fx.ViewFocus, rts.Distance, due == 3 ? 1f : .85f);
                    }
                }
            else if (nukeSirens.Count > 0) nukeSirens.Clear();
            float now = Time.time;
            var fz = session.FalloutZones;
            if (fz != null && fz.Count > 0 && now >= nukeHazeAt)
            {
                nukeHazeAt = now + .5f;
                float radius = ProtocolDecoder.Float(session.Defs?["MISSILE"]?["falloutRadius"], 4.2f), life = ProtocolDecoder.Float(session.Defs?["MISSILE"]?["fallout"], 60f);
                foreach (var token in fz)
                    if (token is Newtonsoft.Json.Linq.JArray z && z.Count >= 3)
                    {
                        float left = ProtocolDecoder.Float(z[2]) - since;
                        var p = new float3(ProtocolDecoder.Float(z[0]), 0, ProtocolDecoder.Float(z[1]));
                        if (left > 0f && Near(p, Mathf.Max(40f, rts.Distance * 2f))) fx.FalloutHaze(p, radius, Mathf.Clamp01(left / life));
                    }
            }
            if (now >= nukeVentAt)
            {
                nukeVentAt = now + .9f;
                foreach (var b in session.Structures.Buildings.Values)
                    if (b.Type == "missile_silo" && b.Done && b.Missiles > 0 && b.HasPosition)
                    {
                        var p = new float3(b.X, session.World.GroundHeight(b.X, b.Z), b.Z);
                        if (!Near(p, Mathf.Max(30f, rts.Distance * 1.5f))) continue;
                        // out of the exhaust shafts, one and then the other (base kit, 2026-12-30: it came out of the air over the middle)
                        if (city != null && city.TrySiloExhaust(b.Id, (int)(now / .9f) + b.Id, out var mouth)) fx.SiloVent(mouth, .6f, true);
                        else fx.SiloVent(p, .9f);
                    }
            }
        }
    }
}
