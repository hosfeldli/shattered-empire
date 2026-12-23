using UnityEditor;
using UnityEngine;

namespace SE.EditorTools
{
    /// <summary>
    /// Foliage lane (2026-12-22): the import of FoliageAtlas.png (tools/blender/build_trees.py). Alpha-tested leaf cards need
    /// mipmaps that keep their alpha coverage at the shader's cutoff (SE/Foliage _Cutoff = .35), or a crown thins out and
    /// sparkles as it shrinks on screen; 2048 so leaf edges hold up close; trilinear and some anisotropy for cards seen at a
    /// slant; transparent texels take their neighbours' colour (no dark fringes at a distance); high quality compression.
    /// </summary>
    sealed class FoliageImport : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            // foliage2 (2026-12-23): the second-generation leaf atlas and the grass atlas (tools/blender/build_foliage2.py) alike
            bool grass = assetPath.EndsWith("/Resources/Textures/GrassAtlas.png", System.StringComparison.Ordinal);
            if (!assetPath.EndsWith("/Resources/Textures/FoliageAtlas.png", System.StringComparison.Ordinal)
                && !assetPath.EndsWith("/Resources/Textures/FoliageAtlas2.png", System.StringComparison.Ordinal) && !grass) return;
            var texture = (TextureImporter)assetImporter;
            texture.textureType = TextureImporterType.Default;
            texture.sRGBTexture = true;
            texture.alphaSource = TextureImporterAlphaSource.FromInput;
            texture.alphaIsTransparency = true;
            texture.mipmapEnabled = true;
            texture.mipMapsPreserveCoverage = true;
            texture.alphaTestReferenceValue = .35f;
            texture.npotScale = TextureImporterNPOTScale.None;
            texture.wrapMode = TextureWrapMode.Clamp;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 4;
            texture.maxTextureSize = grass ? 1024 : 2048;
            texture.textureCompression = TextureImporterCompression.CompressedHQ;
            texture.isReadable = false;
            var standalone = texture.GetPlatformTextureSettings("Standalone");
            if (standalone.overridden) { standalone.maxTextureSize = grass ? 1024 : 2048; texture.SetPlatformTextureSettings(standalone); }
        }
    }
}
