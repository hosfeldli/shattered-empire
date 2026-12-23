using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Military
{
    /// <summary>
    /// 2026-12-23: the Repair Drone Team (server/sim/repairDrones.js), which replaced the Support Truck. The team is an
    /// infantry squad of three (the engineer figures: tools and kit); while it stands still its open launch case and the
    /// controller's ground station (tablet on a stand, antenna mast) sit beside it. Its quadcopter is an aircraft of type
    /// 'repair_drone' (<see cref="Kind.Quad"/>): the airframe with four propellers spinning in opposite pairs, tilting with
    /// the flight model like the helicopters; the welding sparks under it come from GameBootstrap.RepairDrones.cs.
    /// Models: tools/blender/build_repair_drone.py (metres).
    /// </summary>
    public sealed partial class UnitRenderer
    {
        /// <summary>Metres to map units for the quadcopter: ~1.8x the figures' scale (a 1.2 m drone would vanish beside the
        /// hulls at play zoom), so it reads as a small, distinct aircraft.</summary>
        const float QuadScale = .11f;
        /// <summary>Metres to map units for the launch case: the soldier figures' scale (AddCrew's .062).</summary>
        const float CaseScale = .062f;
        static readonly float3[] QuadHubs = { new float3(.40f, .085f, .40f), new float3(-.40f, .085f, -.40f), new float3(.40f, .085f, -.40f), new float3(-.40f, .085f, .40f) };
        static readonly float4 PropColor = new float4(.26f, .27f, .25f, 0);

        void AddQuad(float3 pos, quaternion rot, float s, float time, float phase, float4 body)
        {
            var c = MapSpace.W(pos);
            float k = QuadScale * s;
            DetailPart(Detail.RepairDrone, c, rot, k, body);
            for (int i = 0; i < QuadHubs.Length; i++)
            {
                float dir = i < 2 ? 1f : -1f;   // diagonal pairs turn against each other
                var hub = c + math.rotate(rot, QuadHubs[i] * k);
                DetailPart(Detail.RepairRotor, hub, math.mul(rot, quaternion.RotateY(dir * (time * 61f + phase + i * 1.3f))), k, PropColor);
            }
        }

        void AddDroneCase(float x, float z, float facing, float4 body, SE.Core.World.TerrainView view)
        {
            math.sincos(facing, out float sn, out float cs);
            const float ox = .085f, oz = -.05f;   // beside and a little behind the team's centre
            float fx = x + ox * cs + oz * sn, fz = z - ox * sn + oz * cs;
            DetailPart(Detail.DroneCase, MapSpace.W(new float3(fx, view.GroundHeight(fx, fz), fz)), quaternion.RotateY(MapSpace.Yaw(facing + 2.6f)), CaseScale, body);
        }
    }
}
