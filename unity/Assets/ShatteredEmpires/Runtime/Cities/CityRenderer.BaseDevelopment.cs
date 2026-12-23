using SE.Core.Protocol;

namespace SE.Runtime.Cities
{
    /// <summary>
    /// Passive base development (2026-11-18 to 2026-12-22): a held base used to grow purely decorative lots outside its
    /// foundation as it upgraded and as its owner kept it. These were sheds and fuel tanks, transformer yards, tent camps and
    /// a water tower, with footpaths and greenery. None of them had a server record, a footprint or a selection.
    /// fb/cleanup (2026-12-22, user: "remove all the decorative buildings from the bases") removed them, along with the yard
    /// vignettes between the sockets (CityRenderer.BasePresentation.cs) and their models (Bld_decor_*, Bld_yard_*). A base now
    /// shows only its real buildings, walls and defences.
    /// What stays: the development stage by time held, which the base cache key (CityRenderer.BaseCache.cs) still folds in,
    /// and the reach past the foundation within which positioned buildings re-key the compound (its perimeter and
    /// accessories keep clear of them).
    /// </summary>
    public sealed unsafe partial class CityRenderer
    {
        /// <summary>How far past the foundation edge the compound's key covers positioned buildings (plus their size).</summary>
        const float DevelopmentReach = 1.6f;

        /// <summary>How long a base has been held, in development stages (0–4).</summary>
        internal static int DevelopmentStage(float tenure)
            => tenure < 60f ? 0 : tenure < 180f ? 1 : tenure < 360f ? 2 : tenure < 600f ? 3 : 4;

        /// <summary>Retired (fb/cleanup): the decorative development lots are gone. The compound compose (CityRenderer.Slicing.cs)
        /// still calls this stage. allruins: the unclaimed compound's old town square (RuinPlaza) went with the town ruins;
        /// a ruined city is a destroyed compound (CityRenderer.DestroyedBase.cs), so this draws nothing.</summary>
        void ComposeBaseDevelopment(in ObjectiveSite site, BaseParcel[] lots) { }
    }
}
