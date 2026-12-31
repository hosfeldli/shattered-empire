using UnityEngine;
using UnityEngine.Rendering;

namespace SE.Runtime.Rendering
{
    /// <summary>Shaders (shipped through Resources so builds include them) and the shared materials.</summary>
    public static class RenderResources
    {
        public static Material Instanced, InstancedGloss, Foliage, TreeFoliage, GroundCover, Terrain, Water, Additive, AlphaBlend;
        public static Material UnitInstanced, UnitInstancedGloss;
        /// <summary>Shoreline lane (2026-12-22): the in-game sea, lakes and rivers (WaterSurface.shader: depth colour, shore foam,
        /// flowing rivers). Water (Water.shader) stays for anything else that draws with it.</summary>
        public static Material WaterSurface;
        /// <summary>Foliage lane (2026-12-22): boulders, outcrops and scree (SE/Foliage with _Rock: the terrain's rock photo, triplanar).</summary>
        public static Material Rock;
        /// <summary>The materials whose shader reads instances through the GPU-cull visible list (SE/InstancedLit and SE/Foliage).</summary>
        public static bool ReadsVisibleList(Material m) => m != null && (Instanced != null && m.shader == Instanced.shader || TreeFoliage != null && m.shader == TreeFoliage.shader);
        static readonly Material[] SurfaceMaterials = new Material[(int)SurfaceKind.Count];

        public static Material Surface(SurfaceKind kind)
        {
            if (kind == SurfaceKind.Plain) return Instanced;
            int index = (int)kind;
            if (SurfaceMaterials[index] == null)
            {
                var material = new Material(Instanced) { name = "SE " + kind };
                material.SetFloat("_Surface", index);
                SurfaceMaterials[index] = material;
            }
            return SurfaceMaterials[index];
        }

        public static void Load()
        {
            if (Instanced != null) return;
            Shader.SetGlobalFloat("_SE_CityPower", 1);
            Shader.SetGlobalFloat("_SE_Glare", 1);
            MasterMaterials.Bind();   // artaudit 2026-12-23: the master-material library (SEMaterials.hlsl); Atmosphere binds it again after -perf-off
            GpuCulling.BindDefaults();   // client phase 3: InstancedLit reads _SE_Visible / _SE_VisibleParams; bound before any draw
            Instanced = Make("Shaders/InstancedLit", "SE Instanced");
            InstancedGloss = Make("Shaders/InstancedLit", "SE Instanced Gloss");
            InstancedGloss.SetFloat("_Gloss", 0.6f);
            // bodycam3: the units' copies, never faded at the body cam's lens (InstancedLit SE_LensClip: their own hull, turret
            // and gun sit right at a mounted camera)
            UnitInstanced = new Material(Instanced) { name = "SE Unit" };
            UnitInstanced.SetFloat("_KeepLens", 1f);
            UnitInstancedGloss = new Material(InstancedGloss) { name = "SE Unit Gloss" };
            UnitInstancedGloss.SetFloat("_KeepLens", 1f);
            Foliage = new Material(Instanced) { name = "SE Foliage" };
            Foliage.SetFloat("_Wind", 1f);
            Foliage.SetFloat("_Cull", 0f);
            Foliage.SetTexture("_LeavesTex", Tex("FoliageBranches"));
            // Blender trees map their leaf cards onto the painted atlas (left: broadleaf cluster, right: fir sprig).
            // Foliage lane (2026-12-22): trees, shrubs and rocks draw with their own shader (SE/Foliage: sharpened alpha-to-coverage
            // leaf cards, crown lighting with sun transmission, leaf flutter, triplanar terrain rock); the old InstancedLit copy if it is missing
            var atlas = Resources.Load<Texture2D>("Textures/FoliageAtlas");
            // foliage2 (2026-12-23): the second-generation atlas (tools/blender/build_foliage2.py) with the F2_ models
            // (ModelLibrary redirects Tree*/Shrub*/Grass*); -perf-off foliage2 keeps the first generation
            var atlas2 = PerfFlags.OffFoliage2 ? null : Resources.Load<Texture2D>("Textures/FoliageAtlas2");
            Foliage2 = atlas2 != null && Resources.Load<TextAsset>("Models/F2_TreeBroadleaf") != null;
            var foliageShader = Resources.Load<Shader>("Shaders/Foliage");
            if (foliageShader != null && atlas != null && ModelLibrary.Get("TreeBroadleaf") != null)
            {
                TreeFoliage = new Material(foliageShader) { name = "SE Tree foliage", enableInstancing = true };
                TreeFoliage.SetFloat("_Wind", 1f);
                TreeFoliage.SetFloat("_Cull", 0f);
                TreeFoliage.SetFloat("_Cutoff", .35f);   // the FoliageAtlas importer's coverage reference (Editor/FoliageImport.cs)
                TreeFoliage.SetFloat("_LeafMean", FoliageLeafMean);
                TreeFoliage.SetTexture("_LeavesTex", atlas);
                if (Foliage2)
                {
                    TreeFoliage.SetFloat("_Foliage2", 1f);
                    TreeFoliage.SetFloat("_LeafMean", FoliageLeafMean2);
                    TreeFoliage.SetTexture("_LeavesTex", atlas2);
                    TreeFoliage.SetFloat("_Broadleaf", PerfFlags.OffBroadleaf ? 0f : 1f);   // fb/broadleaf: edge-on card fade, soft crown terminator
                    if (!PerfFlags.OffTreePass && !PerfFlags.OffBroadleaf) FoliageSprays.Apply(TreeFoliage);   // fb/treepass: the leaf sprays (FoliageAtlas3, FoliageLeafN)
                }
                Rock = new Material(foliageShader) { name = "SE Rock", enableInstancing = true };
                Rock.SetFloat("_Rock", 1f);
                Rock.SetFloat("_Wind", 0f);
                Rock.SetFloat("_Cull", 2f);
                Rock.SetTexture("_RockTex", Tex("TerrainAtlas"));
                Rock.renderQueue = (int)RenderQueue.Geometry;
            }
            else
            {
                TreeFoliage = new Material(Foliage) { name = "SE Tree foliage" };
                if (atlas != null && ModelLibrary.Get("TreeBroadleaf") != null) TreeFoliage.SetTexture("_LeavesTex", atlas);
            }
            var grassAtlas = Foliage2 ? Resources.Load<Texture2D>("Textures/GrassAtlas") : null;
            if (grassAtlas != null && foliageShader != null && ModelLibrary.Get("GrassPatch") != null)
            {
                // foliage2: grass patches of fanned tuft cards and wildflower sprays on SE/Foliage (_Grass): tinted by the
                // ground under them, shrunk on the terrain's worn patches and with distance (see the shader)
                GroundCover = new Material(foliageShader) { name = "SE Meadow grass 2", enableInstancing = true };
                GroundCover.SetFloat("_Wind", 2f);
                GroundCover.SetFloat("_Grass", 1f);
                GroundCover.SetFloat("_Cull", 0f);
                GroundCover.SetFloat("_Cutoff", .35f);
                GroundCover.SetFloat("_LeafMean", GrassLeafMean);
                GroundCover.SetTexture("_LeavesTex", grassAtlas);
                Grass2 = true;
            }
            else
            {
                GroundCover = new Material(Foliage) { name = "SE Meadow grass" };
                GroundCover.SetFloat("_Wind", 2f);
                // Meadow cards use photographed grass blades when the workshop set is present.
                var grassCard = Resources.Load<Texture2D>("Workshop/Textures/GrassCard01");
                if (grassCard != null) GroundCover.SetTexture("_LeavesTex", grassCard);
            }
            Shader.SetGlobalTexture("_SE_SurfaceMaps", SurfaceTextures.Build());
            Shader.SetGlobalTexture("_SE_UnitFabric", Tex("UnitFabric"));
            Shader.SetGlobalTexture("_SE_UnitFabricRoughness", Tex("UnitFabricRoughness"));
            Shader.SetGlobalTexture("_SE_UnitArmor", Tex("UnitArmor"));
            Shader.SetGlobalTexture("_SE_UnitArmorRoughness", Tex("UnitArmorRoughness"));
            var architecture = Tex("ArchitectureAtlas");
            Shader.SetGlobalTexture("_SE_ArchitectureAtlas", architecture);
            if (architecture != null) Shader.SetGlobalVector("_SE_ArchitectureAtlas_TexelSize",
                new Vector4(1f / architecture.width, 1f / architecture.height, architecture.width, architecture.height));
            Terrain = Make("Shaders/Terrain", "SE Terrain");
            Terrain.SetTexture("_TerrainAtlas", Tex("TerrainAtlas"));
            Terrain.SetTexture("_GrassTex", Tex("GroundGrass"));
            Terrain.SetTexture("_GrassNormal", Tex("GroundGrassNormal"));
            Terrain.SetTexture("_EarthTex", Tex("GroundEarth"));
            Terrain.SetTexture("_EarthNormal", Tex("GroundEarthNormal"));
            // procedural multi-scale ground detail: colour drift, tussocks, worn patches, grain and their relief
            SE.Runtime.Landscape.GroundNoise.Build(out var groundNoise, out var groundDetail);
            Terrain.SetTexture("_GroundNoise", groundNoise);
            Terrain.SetTexture("_GroundDetail", groundDetail);
            Terrain.SetFloat("_Foliage2Ground", Foliage2 ? 1f : 0f);   // foliage round 2: the lush sward and the woods' floor and canopy (Terrain.shader)
            if (TreeFoliage != null && Foliage2) TreeFoliage.SetTexture("_GroundNoise", groundNoise);   // fb/treepass: crowns and bushes carry snow where the ground does
            if (Grass2) { GroundCover.SetTexture("_GroundNoise", groundNoise); GroundCover.SetTexture("_GroundDetail", groundDetail); }   // foliage2: the worn-patch and dry fields
            Water = Make("Shaders/Water", "SE Water");
            Water.renderQueue = (int)RenderQueue.Transparent - 50;
            WaterSurface = Make("Shaders/WaterSurface", "SE Water surface");
            WaterSurface.renderQueue = (int)RenderQueue.Transparent - 50;
            WaterSurface.SetTexture("_WaterTex", SE.Runtime.Landscape.GroundNoise.BuildWater());
            Additive = Make("Shaders/Billboard", "SE Additive");
            Additive.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            Additive.SetFloat("_DstBlend", (float)BlendMode.One);
            Additive.renderQueue = (int)RenderQueue.Transparent + 10;
            AlphaBlend = Make("Shaders/Billboard", "SE Smoke");
            AlphaBlend.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            AlphaBlend.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
            AlphaBlend.renderQueue = (int)RenderQueue.Transparent;
            MeshKit.Build();
        }

        /// <summary>
        /// A texture by name: the Asset Store photograph converted into Resources/Workshop when present
        /// (tools/ingest-workshop-assets.cjs; same name, luminance-matched), otherwise the committed one.
        /// </summary>
        public static Texture2D Tex(string name)
        {
            var workshop = Resources.Load<Texture2D>("Workshop/Textures/" + name);
            return workshop != null ? workshop : Resources.Load<Texture2D>("Textures/" + name);
        }

        /// <summary>Equirectangular sky photograph from the workshop set, or null (procedural sky only).</summary>
        public static Texture2D Sky(string name) => Resources.Load<Texture2D>("Workshop/Sky/" + name);

        /// <summary>The mean linear leaf detail of FoliageAtlas.png (printed by tools/blender/build_trees.py): SE/Foliage divides
        /// by it, so a textured crown, its impostor and the untextured far speck share one brightness.</summary>
        public const float FoliageLeafMean = .161f;
        /// <summary>foliage2: the same for FoliageAtlas2.png and GrassAtlas.png (tools/blender/build_foliage2.py prints LEAF_MEAN2 and GRASS_MEAN).</summary>
        public const float FoliageLeafMean2 = .205f, GrassLeafMean = .366f;
        /// <summary>foliage2 (2026-12-23): the second-generation trees and shrubs (FoliageAtlas2 and the F2_ models) / grass are drawn.</summary>
        public static bool Foliage2, Grass2;

        static Material Make(string path, string name)
        {
            var shader = Resources.Load<Shader>(path);
            if (shader == null)
            {
                Debug.LogError("Shattered Empires: missing shader " + path + "; falling back to URP Lit");
                shader = Shader.Find("Universal Render Pipeline/Lit");
            }
            return new Material(shader) { name = name, enableInstancing = true };
        }
    }
}
