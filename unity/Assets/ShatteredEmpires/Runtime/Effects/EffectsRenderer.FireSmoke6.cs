using SE.Runtime.Rendering;
using Unity.Mathematics;

namespace SE.Runtime.Effects
{
    /// <summary>
    /// fb/firelook (2026-12-29, research report "Procedural fire and RTS trees", fire item 3): every fire's smoke is six-way
    /// lit on every effects tier. Burning buildings' and wrecks' far smoke, forest fire columns and crown smoke, smouldering
    /// ground and burning men all used flat procedural puffs (only the detailed building fire's soot on Medium+ was a lit
    /// billow), so a wildfire read as a dark brown blanket. <see cref="FireSmoke6"/> draws a held blast-atlas billow instead
    /// (lit by the sun from six baked directions, Billboard.shader BlastFrag), its belly lit warm from the fire under it
    /// (<paramref name="glow"/>, carried as a negative heat: _SE_FireGrade.w). Low smoke is born narrow and widens as it
    /// climbs, so a fire's foot stays clear. -perf-off firesmoke6: the flat puffs as before.
    /// </summary>
    public sealed partial class EffectsRenderer
    {
        /// <summary>
        /// One fire smoke particle (map units; the puff-sized parameters a plain smoke Emit takes): a six-way lit billow, or
        /// the old puff under -perf-off firesmoke6. glow 0..1: how strongly the fire under it lights its belly.
        /// </summary>
        void FireSmoke6(float3 at, float3 v, float size, float grow, float life, float3 c0, float3 c1, float alpha, float drag, float rise,
            float glow, float groundY)
        {
            if (PerfFlags.OffFireSmoke6 || PerfFlags.OffExplosionFx)
            {
                Emit(at, v, size, grow, life, c0, c1, alpha, false, 0, drag, rise);
                return;
            }
            // a billow's coverage is softer than a puff's disc: a little larger and denser for the same mass of smoke; born
            // narrow (low smoke stays thin over the flames) and spreading as it rises
            EmitBlast(at, v, size * 1.25f, grow * 1.45f + size * .2f, life, c0, c1, math.min(1f, alpha * 1.2f), -math.saturate(glow),
                drag, rise, 24f + R() * 14f, false, .5f, groundY - .05f);
        }
    }
}
