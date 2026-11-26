using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 원작 이펙트 그림(Art/OriginalFx/Resources/GhostXFx — 합체·해제·스킬 이펙트 공용) 반입 품질.
    /// 렌더 기준 v2 "선명도만 올림, 색은 원본 그대로": 색 값은 손대지 않고 뭉개짐만 줄인다.
    /// - sRGB 켬: 셰이더(GX_FxAdditiveGamma)가 샘플을 다시 감마로 되돌려 원작 값 그대로 씀
    /// - 고품질 압축(PC BC7): 기본 압축(DXT)은 원작 가산 그라데이션에 띠·뭉개짐
    /// - 밉맵 + 트라이리니어 + 이방성 8: 바닥에 눕는 원판(합체 고리·문양)이 비스듬히 보여도 선명
    /// - 알파는 원작 그대로(직선 알파, 가산이라 투명 영역 색은 더해지지 않음)
    /// 규칙을 바꾸면 GetVersion 을 올릴 것 → 이미 반입된 그림이 자동으로 다시 반입됨.
    /// </summary>
    public class OriginalFxTextureImporter : AssetPostprocessor
    {
        public const string FxFolder = "Assets/_Project/Art/OriginalFx/Resources/GhostXFx/";

        public override uint GetVersion() => 1;

        private void OnPreprocessTexture()
        {
            if (!assetPath.Replace('\\', '/').StartsWith(FxFolder)) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = false;
            ti.mipmapEnabled = true;
            ti.filterMode = FilterMode.Trilinear;
            ti.anisoLevel = 8;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.npotScale = TextureImporterNPOTScale.ToNearest;
        }
    }
}
