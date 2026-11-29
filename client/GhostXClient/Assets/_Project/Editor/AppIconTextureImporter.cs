using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 게임 exe 아이콘 = 원작 고스트X 클라이언트 아이콘 (QA 3-1 #1, QA-L 2026-11-29).
    /// 그림 = tools/dist/gen_icon.py 가 원작 exe 아이콘 리소스에서 옮긴 Art/OriginalUI/AppIcon/ghostx_icon_{256,128,64,48,32,16}.png
    /// (원작 자료라 gitignore). 아이콘은 픽셀 그대로 써야 하므로 압축 · 밉맵 없이, 크기 줄이지 않고 반입한다.
    /// PlayerSettings 에 넣는 것은 WindowsReleaseBuild(GhostX/Build/Windows 배포 빌드)가 빌드 직전에 한다.
    /// 규칙을 바꾸면 GetVersion 을 올릴 것.
    /// </summary>
    public class AppIconTextureImporter : AssetPostprocessor
    {
        public const string IconFolder = "Assets/_Project/Art/OriginalUI/AppIcon/";
        public static readonly int[] Sizes = { 256, 128, 64, 48, 32, 16 };
        public static string PathOf(int size) => $"{IconFolder}ghostx_icon_{size}.png";

        public override uint GetVersion() => 1;

        private void OnPreprocessTexture()
        {
            if (!assetPath.Replace('\\', '/').StartsWith(IconFolder)) return;
            var ti = (TextureImporter)assetImporter;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = true;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.filterMode = FilterMode.Bilinear;
            ti.wrapMode = TextureWrapMode.Clamp;
            ti.textureCompression = TextureImporterCompression.Uncompressed;
            ti.npotScale = TextureImporterNPOTScale.None;
            ti.maxTextureSize = 256;
            ti.isReadable = true;
        }
    }
}
