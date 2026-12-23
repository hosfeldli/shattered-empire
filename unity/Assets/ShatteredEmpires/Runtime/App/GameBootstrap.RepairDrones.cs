using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace SE.Runtime.App
{
    /// <summary>
    /// 2026-12-23: the Repair Drone Team's drones (server/sim/repairDrones.js) as the player sees and hears them. A drone
    /// that welds carries wire flag 256 (u.assisting): sparks spray from its torch tip under the airframe as it is drawn
    /// (EffectsRenderer.Weld.cs) with a burst of arc noise now and then; a drone seen for the first time lifts off with a
    /// motor spool-up. Its hover hum is the drone engine loop (AudioDirector.EngineClip).
    /// </summary>
    public sealed partial class GameBootstrap
    {
        int repairDroneType = -1;
        float weldClock;
        readonly HashSet<int> dronesSeen = new HashSet<int>();
        readonly Dictionary<int, float> weldSoundAt = new Dictionary<int, float>();
        readonly List<int> dronesGone = new List<int>();

        void RepairDroneFx(float dt)
        {
            if (fx == null || units == null || session?.Units == null || session.Paused) return;
            weldClock += dt;
            if (weldClock < .08f) return;
            weldClock = 0f;
            var store = session.Units;
            if (repairDroneType < 0) repairDroneType = store.Types.IndexOf("repair_drone");
            float now = Time.time, reach = Mathf.Max(40f, rts.Distance * 2.5f);
            float scale = Mathf.Clamp(rts.Distance / 14f, 1f, 2.6f);
            dronesGone.Clear();
            foreach (int id in dronesSeen) if (!store.SlotOf.ContainsKey(id)) dronesGone.Add(id);
            foreach (int id in dronesGone) { dronesSeen.Remove(id); weldSoundAt.Remove(id); }
            for (int s = 0; s < store.SlotCount; s++)
            {
                ref var r = ref store.Records[s];
                if (!r.InUse || r.TypeIndex != repairDroneType) continue;
                if (!units.TryGetAirPose(store, r.Id, out var pose, out float heading)) continue;
                float ground = session.World.GroundHeight(pose.x, pose.z);
                var at = new float3(pose.x, ground + pose.y, pose.z);
                if (!Near(at, reach)) continue;
                if (dronesSeen.Add(r.Id) && pose.y < .3f) audioDirector?.Play("drone_launch", at, .35f, 3f, 0, rts.Distance);
                if ((r.Flags & 256) == 0) continue;
                // the torch tip: under the nose (build_repair_drone.py: .3 m ahead, .28 m below the body, x QuadScale)
                var tip = at + new float3(Mathf.Sin(heading) * .035f, -.032f, Mathf.Cos(heading) * .035f);
                fx.WeldSparks(tip, scale);
                if (!weldSoundAt.TryGetValue(r.Id, out float next) || now >= next)
                {
                    audioDirector?.Play("weld", tip, .3f, 2.5f, 0, rts.Distance);
                    weldSoundAt[r.Id] = now + .9f + (r.Id % 5) * .1f;
                }
            }
        }
    }
}
