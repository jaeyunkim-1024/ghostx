using System.IO;
using GhostX.Lookdev;
using GhostX.Rendering;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Lookdev/프로파일 내보내기 — 리포 루트 data/render_profile.json 을 쓰고 StreamingAssets/data/ 로 복사.
    /// 값의 출처: 플레이 중이면 화면에 적용 중인 값(패널에서 조절한 값), 아니면 RenderProfile_Standard 에셋, 없으면 기준값.
    /// </summary>
    public static class RenderProfileExporter
    {
        [MenuItem("GhostX/Lookdev/프로파일 내보내기", priority = 2)]
        public static void Export()
        {
            RenderProfileData data;
            string source;
            if (EditorApplication.isPlaying && RenderProfileApplier.Instance != null && RenderProfileApplier.Instance.Current != null)
            {
                data = RenderProfileApplier.Instance.Current.Clone();
                source = "플레이 중 적용값";
            }
            else
            {
                var asset = AssetDatabase.LoadAssetAtPath<RenderProfile>(LookdevSceneBuilder.StandardProfilePath);
                data = asset != null ? asset.data.Clone() : RenderProfileData.CreateStandard();
                source = asset != null ? LookdevSceneBuilder.StandardProfilePath : "기준값(코드)";
            }
            data.Sanitize();
            data.SaveFile(LookdevPaths.RepoProfileJson);
            data.SaveFile(LookdevPaths.StreamingProfileJson);
            AssetDatabase.Refresh();
            Debug.Log($"[GhostX] 프로파일 내보냄 ({source}, {data.presetName}):\n  {LookdevPaths.RepoProfileJson}\n  {LookdevPaths.StreamingProfileJson}");
            GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁",
                $"프로파일을 내보냈습니다 ({data.presetName}).\n출처: {source}\n\n{LookdevPaths.RepoProfileJson}\n→ git 커밋하면 확정.", "확인");
        }

        [MenuItem("GhostX/Lookdev/프로파일 가져오기 (JSON → 에셋)", priority = 3)]
        public static void ImportToAsset()
        {
            if (!RenderProfileData.TryLoadFile(LookdevPaths.RepoProfileJson, out var data))
            {
                GhostX.EditorTools.GxDialog.DisplayDialog("GhostX 룩뎁", $"파일이 없습니다: {LookdevPaths.RepoProfileJson}", "확인");
                return;
            }
            LookdevSceneBuilder.EnsureFolder(LookdevSceneBuilder.ProfileDir);
            var asset = AssetDatabase.LoadAssetAtPath<RenderProfile>(LookdevSceneBuilder.StandardProfilePath);
            if (asset == null)
            {
                asset = ScriptableObject.CreateInstance<RenderProfile>();
                AssetDatabase.CreateAsset(asset, LookdevSceneBuilder.StandardProfilePath);
            }
            asset.data = data;
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssets();
            Debug.Log($"[GhostX] {LookdevPaths.RepoProfileJson} → {LookdevSceneBuilder.StandardProfilePath}");
        }

        /// <summary>StreamingAssets 복사본이 없으면 리포 JSON(없으면 기준값)으로 만든다.</summary>
        public static void EnsureStreamingCopy()
        {
            var dst = LookdevPaths.StreamingProfileJson;
            if (File.Exists(dst)) return;
            if (File.Exists(LookdevPaths.RepoProfileJson))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(LookdevPaths.RepoProfileJson, dst, true);
            }
            else
            {
                RenderProfileData.CreateStandard().SaveFile(dst);
            }
        }
    }
}
