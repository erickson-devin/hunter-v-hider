using UnityEditor;
using UnityEngine;

namespace HunterVsHider.EditorTools
{
    /// <summary>
    /// Imports every texture under Assets/_Project/Resources/Sprites as a single Sprite with the
    /// settings the game expects, so generated art (Tools/Art) works without touching the Inspector.
    /// Only applies on first import: tweak a sprite by hand afterwards and it sticks.
    /// Textures under Assets/_Project/Resources/Tiles are imported as repeating map tiles.
    /// </summary>
    public class SpriteImportSettings : AssetPostprocessor
    {
        private const string SpriteRoot = "Assets/_Project/Resources/Sprites/";
        private const string TileRoot = "Assets/_Project/Resources/Tiles/";

        /// <summary>512 px character art covers 1.6 world units: a little wider than the 1 m capsule.</summary>
        public const float PixelsPerUnit = 320f;

        private void OnPreprocessTexture()
        {
            bool isTile = assetPath.StartsWith(TileRoot);
            if (!isTile && !assetPath.StartsWith(SpriteRoot)) return;

            var importer = (TextureImporter)assetImporter;
            if (!importer.importSettingsMissing) return;

            if (isTile)
            {
                importer.textureType = TextureImporterType.Default;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.mipmapEnabled = true;
                importer.filterMode = FilterMode.Trilinear;
                importer.anisoLevel = 8; // The camera looks across the floor at an angle.
                importer.textureCompression = TextureImporterCompression.CompressedHQ;
                return;
            }

            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.spritePixelsPerUnit = PixelsPerUnit;
            importer.alphaIsTransparency = true;
            importer.mipmapEnabled = true; // The camera sits ~20 m away; without mips the outlines shimmer.
            importer.filterMode = FilterMode.Bilinear;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
        }
    }
}
