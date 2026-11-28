using UnityEditor;
using UnityEngine;

namespace Vastcore.Voyage.Editor
{
    /// <summary>
    /// Resources/Voyage/UI の画像（ロゴ・印・話し相手の顔・キーの形）の取り込み設定。
    /// UI の Sprite として、縮小の段（mipmap）なし・圧縮なしで細い線を崩さない。キーの形は 9 分割で伸ばす。
    /// </summary>
    public sealed class VoyageUiImport : AssetPostprocessor
    {
        public override uint GetVersion()
        {
            return 1;
        }

        private void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            if (!path.Contains("/Resources/Voyage/UI/")) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.sRGBTexture = true;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.filterMode = FilterMode.Bilinear;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.spritePixelsPerUnit = 100f;
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            // keycap.png は 64 四方。角の丸みと下の厚い縁を伸ばさない
            importer.spriteBorder = name == "keycap" ? new Vector4(14f, 16f, 14f, 14f) : Vector4.zero;
        }
    }
}
