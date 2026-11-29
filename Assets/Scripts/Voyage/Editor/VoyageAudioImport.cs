using UnityEditor;
using UnityEngine;

namespace Vastcore.Voyage.Editor
{
    /// <summary>
    /// Resources/GameAudio と GameAudioLocal の音の取り込み設定。
    /// 曲は読み込みながら再生（メモリに全部展開しない）、環境音のループは圧縮のまま持ち、短い音は展開して即座に鳴らす。
    /// </summary>
    public sealed class VoyageAudioImport : AssetPostprocessor
    {
        public override uint GetVersion()
        {
            return 2;
        }

        private void OnPreprocessAudio()
        {
            string path = assetPath.Replace('\\', '/');
            if (!path.Contains("/Resources/GameAudio")) return;
            var importer = (AudioImporter)assetImporter;
            string name = System.IO.Path.GetFileNameWithoutExtension(path);
            AudioImporterSampleSettings s = importer.defaultSampleSettings;
            s.compressionFormat = AudioCompressionFormat.Vorbis;
            if (name.StartsWith("music_"))
            {
                s.loadType = AudioClipLoadType.Streaming;
                s.quality = 0.45f;
                s.preloadAudioData = false;
                importer.loadInBackground = true;
                importer.forceToMono = false;
            }
            else if (name.StartsWith("amb_") || name.EndsWith("_loop"))
            {
                s.loadType = AudioClipLoadType.CompressedInMemory;
                s.quality = 0.5f;
                // 途中の位置から鳴らし始めるので、読み込みを済ませておく。3D の _loop はモノラル化する
                s.preloadAudioData = true;
                importer.loadInBackground = false;
                importer.forceToMono = name.EndsWith("_loop");
            }
            else
            {
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                s.quality = 0.7f;
                s.preloadAudioData = true;
                importer.forceToMono = !name.StartsWith("ui_start");
            }
            importer.defaultSampleSettings = s;
        }
    }
}
