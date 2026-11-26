using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 원작 소리 반입 설정 (Resources/GhostXSound, tools/ui/import_sounds.py 가 복사).
    /// BGM(bgm_*) 은 길어서 스트리밍, 효과음은 짧으니 읽을 때 풀어 둠 (지연 없이 바로 재생). 근거·규칙: 01.Rebuild/03.원작_동작_분석/10-사운드.md
    /// </summary>
    public sealed class OriginalSoundImporter : AssetPostprocessor
    {
        void OnPreprocessAudio()
        {
            if (!assetPath.Replace('\\', '/').Contains("/Resources/GhostXSound/")) return;
            var imp = (AudioImporter)assetImporter;
            var name = System.IO.Path.GetFileNameWithoutExtension(assetPath).ToLowerInvariant();
            var s = imp.defaultSampleSettings;
            if (name.StartsWith("bgm_"))
            {
                s.loadType = AudioClipLoadType.Streaming;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.8f;
                imp.loadInBackground = true;
            }
            else
            {
                s.loadType = AudioClipLoadType.DecompressOnLoad;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.9f;
                imp.loadInBackground = false;
            }
            imp.defaultSampleSettings = s;
        }
    }
}
