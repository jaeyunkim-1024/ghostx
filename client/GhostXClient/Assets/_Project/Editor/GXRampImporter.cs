using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// Rendering/Ramps 안의 램프 텍스처 임포트 설정: 선형(sRGB 끔), 읽기 가능, 밉맵 없음, Clamp, Bilinear, 무압축.
    /// (원본 값 0.443/0.992 를 그대로 읽기 위함. 감마 처리는 셰이더의 "램프 곱 방식"이 담당)
    /// </summary>
    public class GXRampImporter : AssetPostprocessor
    {
        public const string RampFolder = "Assets/_Project/Rendering/Ramps/";

        private void OnPreprocessTexture()
        {
            if (!assetPath.Replace('\\', '/').StartsWith(RampFolder)) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = false;
            ti.isReadable = true;
            ti.mipmapEnabled = false;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.filterMode = FilterMode.Bilinear;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.alphaSource = TextureImporterAlphaSource.None;
        }
    }
}
