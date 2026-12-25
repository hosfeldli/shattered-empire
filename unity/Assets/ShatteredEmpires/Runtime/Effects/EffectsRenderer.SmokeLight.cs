using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// Trailer pass 4 smokelight: battle haze, which thickens the sun shafts (Atmosphere.ShaftBoost); the smoke's own fire
    /// light is in Billboard.shader (_SE_SmokeLight). -perf-off smokelight.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>smokelight: how much battle dust and smoke hangs in the air over the view (each blast in view adds to it;
        /// it settles over ~12 s). The sun shafts thicken with it.</summary>
        public float BattleHaze { get; private set; }
        public void SettleHaze(float dt) => BattleHaze *= math.exp(-dt / 12f);
    }
}
