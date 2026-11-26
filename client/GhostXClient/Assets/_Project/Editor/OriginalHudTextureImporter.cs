using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 원작 인게임 HUD 그림(Art/OriginalUI/Resources/GhostXOriginalUI/hud — tools/ui/import_hud_assets.py 가 ×2 업스케일해 넣음) 반입 품질.
    /// UI 는 화면에 평평하게 그려지므로 밉맵 없이 쌍선형, 고품질 압축(PC BC7), 알파 그대로, 크기 줄이지 않음(2048 그대로).
    /// 규칙을 바꾸면 GetVersion 을 올릴 것 → 이미 반입된 그림이 자동으로 다시 반입됨.
    /// </summary>
    public class OriginalHudTextureImporter : AssetPostprocessor
    {
        public const string HudFolder = "Assets/_Project/Art/OriginalUI/Resources/GhostXOriginalUI/hud/";

        public override uint GetVersion() => 1;

        private void OnPreprocessTexture()
        {
            if (!assetPath.Replace('\\', '/').StartsWith(HudFolder)) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.filterMode = FilterMode.Bilinear;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.maxTextureSize = 4096;
        }
    }
}
