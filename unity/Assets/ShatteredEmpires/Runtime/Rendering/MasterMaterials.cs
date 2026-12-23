using UnityEngine;

namespace SE.Runtime.Rendering
{
    /// <summary>
    /// The shared master-material library (artaudit, 2026-12-23; docs/art/ART_BIBLE.md §5). Seven master materials (painted
    /// metal, concrete, brick, wood, rubber, canvas, glass) and the other world surface kinds, each with one canonical albedo,
    /// a variant spread, a roughness range, a brightness band and its wear (grime from the ground, dust on the tops, broad
    /// stains). The same table drives three things, so bought-pack photos, Blender models and code-built geometry converge:
    ///  - the shader response (SEMaterials.hlsl, uploaded here as _SE_Master / _SE_MasterB) every SE/InstancedLit world draw
    ///    passes through, whatever made the mesh;
    ///  - <see cref="ColorOf"/> and <see cref="Kind"/>, the canonical vertex colour and surface kind for code-built geometry
    ///    (MeshKit, CityRenderer, WorldMeshes), in place of ad-hoc RGB literals;
    ///  - tools/blender/se_meshkit.py MASTER, the same values for Blender-authored models (keep the two tables in step).
    /// Units (ARMOR, FABRIC under the unit lift), foliage, skin and tread keep their own responses and are not touched.
    /// Cost: two uniform arrays and a few ALU per pixel; nothing per instance, no extra pass, instancing unchanged.
    /// </summary>
    public static class MasterMaterials
    {
        public enum Master { PaintedMetal, Concrete, Brick, Wood, Rubber, Canvas, Glass, Asphalt, RoofTile, Soil, Rock, Plain, Count }

        /// <summary>Surface kind 15 (SEMaterials.hlsl SE_SURFACE_WOOD): procedural grain, warm-neutral timber.</summary>
        public const SurfaceKind Wood = (SurfaceKind)15;

        public struct Def
        {
            public SurfaceKind Kind;
            public Color Albedo;        // canonical sRGB albedo (the vertex colour; the instance tint multiplies it)
            public float Spread;        // +- value variation allowed between variants of one asset class
            public float SmoothMin, SmoothMax;   // smoothness range = 1 - roughness
            public float LumMin, LumMax;         // albedo luminance band (sRGB), soft ceiling
            public float Grime, TopDust, Stain;  // wear strengths (0..1)
        }

        // Values: docs/art/ART_BIBLE.md §5 table. Roughness ranges are the bible's; luminance ceilings keep structures in the
        // terrain's mid band (0.18-0.45) to a little above it, below the units (x _SE_UnitLift) and far below the effects.
        public static readonly Def[] Defs =
        {
            new Def { Kind = SurfaceKind.SheetMetal, Albedo = new Color(.50f, .53f, .48f), Spread = .08f, SmoothMin = .22f, SmoothMax = .45f, LumMin = .07f, LumMax = .60f, Grime = .40f, TopDust = .14f, Stain = .10f },
            new Def { Kind = SurfaceKind.Concrete,   Albedo = new Color(.58f, .57f, .53f), Spread = .07f, SmoothMin = .04f, SmoothMax = .15f, LumMin = .10f, LumMax = .62f, Grime = .45f, TopDust = .10f, Stain = .16f },
            new Def { Kind = SurfaceKind.Brick,      Albedo = new Color(.55f, .40f, .32f), Spread = .07f, SmoothMin = .03f, SmoothMax = .12f, LumMin = .08f, LumMax = .55f, Grime = .40f, TopDust = .08f, Stain = .12f },
            new Def { Kind = Wood,                   Albedo = new Color(.45f, .36f, .26f), Spread = .08f, SmoothMin = .08f, SmoothMax = .24f, LumMin = .07f, LumMax = .50f, Grime = .45f, TopDust = .12f, Stain = .12f },
            new Def { Kind = SurfaceKind.Rubber,     Albedo = new Color(.15f, .15f, .14f), Spread = .03f, SmoothMin = .05f, SmoothMax = .16f, LumMin = .09f, LumMax = .24f, Grime = .25f, TopDust = .12f, Stain = .04f },
            new Def { Kind = SurfaceKind.Fabric,     Albedo = new Color(.56f, .54f, .43f), Spread = .08f, SmoothMin = .02f, SmoothMax = .10f, LumMin = .08f, LumMax = .58f, Grime = .35f, TopDust = .10f, Stain = .10f },
            new Def { Kind = SurfaceKind.Glass,      Albedo = new Color(.24f, .30f, .33f), Spread = .04f, SmoothMin = .70f, SmoothMax = .90f, LumMin = .10f, LumMax = .40f, Grime = .20f, TopDust = .00f, Stain = .06f },
            new Def { Kind = SurfaceKind.Asphalt,    Albedo = new Color(.33f, .33f, .32f), Spread = .04f, SmoothMin = .05f, SmoothMax = .16f, LumMin = .09f, LumMax = .42f, Grime = .00f, TopDust = .06f, Stain = .14f },
            new Def { Kind = SurfaceKind.RoofTile,   Albedo = new Color(.50f, .34f, .28f), Spread = .08f, SmoothMin = .08f, SmoothMax = .25f, LumMin = .08f, LumMax = .52f, Grime = .20f, TopDust = .06f, Stain = .14f },
            new Def { Kind = SurfaceKind.Soil,       Albedo = new Color(.44f, .38f, .30f), Spread = .06f, SmoothMin = .02f, SmoothMax = .14f, LumMin = .07f, LumMax = .50f, Grime = .00f, TopDust = .00f, Stain = .12f },
            new Def { Kind = SurfaceKind.Rock,       Albedo = new Color(.50f, .49f, .46f), Spread = .07f, SmoothMin = .03f, SmoothMax = .18f, LumMin = .08f, LumMax = .55f, Grime = .10f, TopDust = .06f, Stain = .12f },
            new Def { Kind = SurfaceKind.Plain,      Albedo = new Color(.55f, .55f, .52f), Spread = .10f, SmoothMin = .02f, SmoothMax = .55f, LumMin = .05f, LumMax = .64f, Grime = .30f, TopDust = .08f, Stain = .08f },
        };

        /// <summary>The definition of a master material.</summary>
        public static ref readonly Def Get(Master m) => ref Defs[(int)m];

        /// <summary>The surface kind a master material draws with (uv1.x).</summary>
        public static SurfaceKind Kind(Master m) => Defs[(int)m].Kind;

        /// <summary>
        /// The canonical vertex colour of a master material; <paramref name="shade"/> in -1..1 moves it within the class's
        /// variant spread (for a second tone or per-variant variety), keeping the hue.
        /// </summary>
        public static Color ColorOf(Master m, float shade = 0f)
        {
            var d = Defs[(int)m];
            float k = 1f + Mathf.Clamp(shade, -1f, 1f) * d.Spread / Mathf.Max(.05f, Luminance(d.Albedo));
            return new Color(d.Albedo.r * k, d.Albedo.g * k, d.Albedo.b * k, 1f);
        }

        /// <summary>Painted metal in a hue (hazard yellow, signal red, a faction's livery): the hue's chroma at the class's value.</summary>
        public static Color Painted(Color hue, float shade = 0f)
        {
            var baseC = ColorOf(Master.PaintedMetal, shade);
            float l = Mathf.Max(.02f, Luminance(hue)), target = Luminance(baseC) * 1.1f;
            // field paint, not toy colour: 70% of the hue's chroma (ART_BIBLE.md §2)
            var c = new Color(hue.r / l * target, hue.g / l * target, hue.b / l * target);
            float g = Luminance(c);
            return new Color(Mathf.Lerp(g, c.r, .7f), Mathf.Lerp(g, c.g, .7f), Mathf.Lerp(g, c.b, .7f), 1f);
        }

        public static float Luminance(Color c) => c.r * .299f + c.g * .587f + c.b * .114f;

        static readonly Vector4[] shaderA = new Vector4[16], shaderB = new Vector4[16];

        /// <summary>Uploads the response table (RenderResources.Load); -perf-off master turns the library off.</summary>
        public static void Bind()
        {
            for (int i = 0; i < 16; i++)
            {
                // kinds the library does not list keep a neutral response: any smoothness, no clamp, no wear
                shaderA[i] = new Vector4(0f, 1f, 0f, 0f);
                shaderB[i] = new Vector4(0f, 4f, 0f, 0f);
            }
            foreach (var d in Defs)
            {
                int k = (int)d.Kind;
                if (k <= 0 || k >= 16) continue;   // PLAIN keeps the neutral row (markers, rings, decals share it; SEMaterials.hlsl skips it)
                shaderA[k] = new Vector4(d.SmoothMin, d.SmoothMax, d.Grime, d.TopDust);
                shaderB[k] = new Vector4(d.LumMin, d.LumMax, d.Stain, 0f);
            }
            Shader.SetGlobalVectorArray("_SE_Master", shaderA);
            Shader.SetGlobalVectorArray("_SE_MasterB", shaderB);
            Shader.SetGlobalVector("_SE_MasterOn", new Vector4(PerfFlags.OffMaster ? 0f : 1f, 0f, 0f, 0f));
        }
    }
}
