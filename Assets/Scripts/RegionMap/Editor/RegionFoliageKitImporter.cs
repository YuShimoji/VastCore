using System;
using UnityEditor;
using UnityEngine;

namespace Vastcore.RegionMap.Editor
{
    /// <summary>葉束キットの読み込み設定。人が Inspector で直さなくても、焼き直すたびに同じ設定になる。</summary>
    internal sealed class RegionFoliageKitImporter : AssetPostprocessor
    {
        private const string Root = "Assets/Resources/" + RegionFoliageKit.Folder;

        private void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Root, StringComparison.Ordinal)) return;
            var importer = (TextureImporter)assetImporter;
            bool colour = assetPath.EndsWith("_rgba.png", StringComparison.Ordinal);
            importer.textureType = TextureImporterType.Default;
            importer.sRGBTexture = colour;
            importer.alphaIsTransparency = false;
            importer.wrapMode = TextureWrapMode.Clamp;
            importer.mipmapEnabled = true;
            // 遠くで葉が痩せないよう、縮小した絵でも切り抜きの割合を保つ。
            importer.mipMapsPreserveCoverage = colour;
            importer.alphaTestReferenceValue = 0.4f;
            importer.anisoLevel = 2;
            importer.maxTextureSize = 1024;
            importer.textureCompression = TextureImporterCompression.CompressedHQ;
        }

        private void OnPreprocessModel()
        {
            if (!assetPath.StartsWith(Root, StringComparison.Ordinal)) return;
            var importer = (ModelImporter)assetImporter;
            importer.importAnimation = false;
            importer.animationType = ModelImporterAnimationType.None;
            importer.importCameras = importer.importLights = importer.importBlendShapes = false;
            importer.importNormals = ModelImporterNormals.Import;
            importer.importTangents = ModelImporterTangents.CalculateMikk;
            importer.isReadable = false;
            importer.addCollider = false;
        }
    }
}
