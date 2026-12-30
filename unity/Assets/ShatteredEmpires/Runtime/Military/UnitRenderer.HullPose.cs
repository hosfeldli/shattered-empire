using SE.Core.Units;

namespace SE.Runtime.Military
{
    public sealed partial class UnitRenderer
    {
        /// <summary>fb/buildingfire (2026-12-29): a unit's drawn hull heading (map yaw, atan2(dx, dz)), so a burning vehicle's
        /// fire sits on its engine deck, hatches and cabin (EffectsRenderer.VehFx.cs). NaN when it is not drawn.</summary>
        public float HullYaw(UnitStore store, int id)
        {
            if (!store.SlotOf.TryGetValue(id, out int s) || s >= yaw.Length || s >= ids.Length || ids[s] != id) return float.NaN;
            return yaw[s];
        }
    }
}
