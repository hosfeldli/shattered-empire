namespace SE.Runtime
{
    /// <summary>
    /// Diagnostic switches for A/B performance measurements (docs/performance). Each one restores the code path that
    /// an optimisation replaced, so one build can measure before and after under identical conditions. Set from the
    /// command line with -perf-legacy geometry,streets,spoil,territory,basekey,trees,unitcull,compose,decode,unitbounds,unitlod,turrets,unitui,
    /// cascades,gpucull,cityregions,unitjobs,unitemit,snapbin
    /// (or all); all off in normal play.
    /// </summary>
    public static class PerfFlags
    {
        /// <summary>Apply geometry updates immediately, blocking on running terrain jobs (ClientSession.Geometry).</summary>
        public static bool LegacyGeometry;
        /// <summary>Compose every cell's streets from scratch (no CityRenderer street cache).</summary>
        public static bool LegacyStreets;
        /// <summary>Re-place all crater spoil on every warzone rebuild (no per-tile cache).</summary>
        public static bool LegacySpoil;
        /// <summary>Rebuild the territory textures synchronously on the main thread.</summary>
        public static bool LegacyTerritory;
        /// <summary>Base compound cache keyed on the map-wide road revision and maturity; lanes always re-published.</summary>
        public static bool LegacyBaseKey;
        /// <summary>Pass 2: one shared no-tree flag for towns and battle wasteland, and trees re-derived from the current (capped) crater list (TerrainRenderer).</summary>
        public static bool LegacyTrees;
        /// <summary>Pass 2: build every unit's detailed model and figures across the whole map, not just those in view (UnitRenderer).</summary>
        public static bool LegacyUnitCull;
        /// <summary>Pass 2: compose each dirty city cell start to finish in one frame, coupled base cells together (no time slicing, CityRenderer.Slicing.cs).</summary>
        public static bool LegacyCompose;
        /// <summary>Scale phase 2: unit batches keep the fixed 1e5 bounds (drawn by the camera and every shadow cascade wherever they are).</summary>
        public static bool LegacyUnitBounds;
        /// <summary>Scale phase 2: no unit distance LOD (full figures and detailed vehicles across the tactical view), no unit shadow cut, no strategic badge culling.</summary>
        public static bool LegacyUnitLod;
        /// <summary>Scale phase 2: every defense turret head on the map built and drawn each frame with 1e5 bounds (CityRenderer.Defenses.cs).</summary>
        public static bool LegacyTurrets;
        /// <summary>Scale phase 2: per-unit UI loops (hover pick, health bars, cursor, engine sounds) walk every unit, off-screen ones included.</summary>
        public static bool LegacyUnitUi;
        /// <summary>Client phase 3: the URP asset's cascade splits as they are (not remapped past the telephoto offset; Atmosphere.FollowCascadeSplits), and 2 cascades on every tier.</summary>
        public static bool LegacyCascades;
        /// <summary>Client phase 3: batches marked GpuCull draw every instance with RenderMeshPrimitives (no compute frustum / distance cull, no GPU LOD lists; GpuCulling.cs).</summary>
        public static bool LegacyGpuCull;
        /// <summary>Client phase 3: city cells drawn one batch per part per cell (no merged region batches, CityRenderer.Regions.cs).</summary>
        public static bool LegacyCityRegions;
        /// <summary>Client phase 3: unit pass 1 (positions, phases, squad springs) on the main thread for every slot, no Burst job (UnitRenderer.Jobs.cs).</summary>
        public static bool LegacyUnitJobs;
        /// <summary>Client phase 3 (B1): unit pass 2 builds every instance on the main thread (ground heights, simple squad figures, hull + turret bodies and team rings; no Burst emission, UnitRenderer.Emit.cs).</summary>
        public static bool LegacyUnitEmit;

        public static void Parse(string list)
        {
            if (string.IsNullOrEmpty(list)) return;
            foreach (var raw in list.Split(','))
            {
                var k = raw.Trim().ToLowerInvariant();
                bool all = k == "all";
                if (all || k == "geometry") LegacyGeometry = true;
                if (all || k == "streets") LegacyStreets = true;
                if (all || k == "spoil") LegacySpoil = true;
                if (all || k == "territory") LegacyTerritory = true;
                if (all || k == "basekey") LegacyBaseKey = true;
                if (all || k == "trees") LegacyTrees = true;
                if (all || k == "unitcull") LegacyUnitCull = true;
                if (all || k == "compose") LegacyCompose = true;
                if (all || k == "unitbounds") LegacyUnitBounds = true;
                if (all || k == "unitlod") LegacyUnitLod = true;
                if (all || k == "turrets") LegacyTurrets = true;
                if (all || k == "unitui") LegacyUnitUi = true;
                if (all || k == "cascades") LegacyCascades = true;
                if (all || k == "gpucull") LegacyGpuCull = true;
                if (all || k == "cityregions") LegacyCityRegions = true;
                if (all || k == "unitjobs") LegacyUnitJobs = true;
                if (all || k == "unitemit") LegacyUnitEmit = true;
                if (all || k == "decode") SE.Core.Protocol.ProtocolDecoder.LegacyDecode = true;
                if (all || k == "snapbin")
                {
                    SE.Net.GameConnection.LegacyNoBinary = true;   // client phase 3: no snap-bin-v1 in the hello
                    SE.Core.Stress.StressScale.LegacyJsonUnits = true;   // B5: the stress scene's units as JSON-shaped arrays again
                }
            }
        }

        public static string Describe() =>
            (LegacyGeometry ? "geometry," : "") + (LegacyStreets ? "streets," : "") + (LegacySpoil ? "spoil," : "") +
            (LegacyTerritory ? "territory," : "") + (LegacyBaseKey ? "basekey," : "") +
            (LegacyTrees ? "trees," : "") + (LegacyUnitCull ? "unitcull," : "") +
            (LegacyCompose ? "compose," : "") +
            (LegacyUnitBounds ? "unitbounds," : "") + (LegacyUnitLod ? "unitlod," : "") +
            (LegacyTurrets ? "turrets," : "") + (LegacyUnitUi ? "unitui," : "") + (LegacyCascades ? "cascades," : "") + (LegacyGpuCull ? "gpucull," : "") + (LegacyCityRegions ? "cityregions," : "") + (LegacyUnitJobs ? "unitjobs," : "") + (LegacyUnitEmit ? "unitemit," : "") +
            (SE.Core.Protocol.ProtocolDecoder.LegacyDecode ? "decode," : "") + (SE.Net.GameConnection.LegacyNoBinary ? "snapbin," : "");
    }
}
