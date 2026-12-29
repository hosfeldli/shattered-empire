using Unity.Mathematics;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// fb/firelook (2026-12-29, user: flames must "only leave the direction the unit is facing and from the actual unit"): a
    /// flamethrower turret's jet leaves its nozzle along its barrel as drawn. The head slews at a limited rate toward its target
    /// (CityRenderer.Defenses mount Aim), and the muzzle used to be placed at the target's bearing, so a jet could leave a
    /// head still turning from its side. This gives the nozzle and the bore's bearing for the head as it is drawn now.
    /// </summary>
    public sealed partial class CityRenderer
    {
        /// <summary>The nozzle of a turret's head as drawn (its current aim, not the target's bearing), and that aim (map yaw).</summary>
        public bool TryMuzzleAsDrawn(int shooter, float3 target, out float3 muzzle, out float aim)
        {
            aim = 0f; muzzle = default;
            if (!mounts.TryGetValue(shooter, out var m)) return TryMuzzle(shooter, target, out muzzle);
            aim = m.Aim;
            float dx = world.Grid.DxWrap(m.Pivot.x, target.x), dz = target.z - m.Pivot.z;
            float d = math.max(.5f, math.sqrt(dx * dx + dz * dz));
            var along = new float3(m.Pivot.x + math.sin(aim) * d, target.y, m.Pivot.z + math.cos(aim) * d);
            return TryMuzzle(shooter, along, out muzzle);
        }
    }
}
