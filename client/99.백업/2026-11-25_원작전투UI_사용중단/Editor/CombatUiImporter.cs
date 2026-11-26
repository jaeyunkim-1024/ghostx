using System.IO;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// GhostX/Client/전투 UI 그림 반입 — 원작 전투 UI 그림을 02.Content raw 에서
    /// Assets/_Project/Art/CombatUI/Resources/GhostXCombatUI (리포 밖, gitignore) 로 복사한다.
    /// 클라 CombatArt 가 Resources 로 읽는다. 없으면 글자로 대신 그린다.
    /// - interface/combo.png : 콤보 숫자·COMBO·CRITICAL·MISS!! (원작 interface/combo.xml 이 쓰는 그림)
    /// - effect/atkd_num_{mob,skill,char,hp,gp}.png : 데미지 숫자 글꼴 5종 (320×32, 0~9)
    /// 근거: 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md §3·§4
    /// </summary>
    public static class CombatUiImporter
    {
        public const string Dir = LookdevSceneBuilder.Root + "/Art/CombatUI/Resources/GhostXCombatUI";
        const string RawRoot = "02.Content/00.Blender/00.원본모델/raw";

        static readonly string[] Files =
        {
            "interface/combo.png",
            "effect/atkd_num_mob.png",
            "effect/atkd_num_skill.png",
            "effect/atkd_num_char.png",
            "effect/atkd_num_hp.png",
            "effect/atkd_num_gp.png",
        };

        [MenuItem("GhostX/Client/전투 UI 그림 반입", priority = 4)]
        public static void Run() => Import(silent: false);

        public static bool UpToDate()
        {
            foreach (var f in Files)
                if (!File.Exists(LookdevSampleImporter.ToFull($"{Dir}/{Path.GetFileName(f)}"))) return false;
            return true;
        }

        public static void Import(bool silent)
        {
            var work = LookdevSampleImporter.FindWorkspaceRoot();
            if (work == null)
            {
                if (!silent) EditorUtility.DisplayDialog("GhostX 클라", "02.Content 폴더를 찾지 못했습니다.", "확인");
                return;
            }
            int n = 0;
            var missing = new System.Collections.Generic.List<string>();
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var f in Files)
                {
                    var src = Path.Combine(work, RawRoot, f);
                    if (!File.Exists(src)) { missing.Add(f); continue; }
                    LookdevSampleImporter.CopyIfChanged(src, LookdevSampleImporter.ToFull($"{Dir}/{Path.GetFileName(f)}"));
                    n++;
                }
            }
            finally { AssetDatabase.StopAssetEditing(); }
            AssetDatabase.Refresh();

            foreach (var f in Files)
            {
                var path = $"{Dir}/{Path.GetFileName(f)}";
                if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) continue;
                bool dirty = false;
                // UI 그림: 축소 단계·압축 없이 원본 그대로, 투명 가장자리 유지
                if (ti.textureType != TextureImporterType.Default) { ti.textureType = TextureImporterType.Default; dirty = true; }
                if (ti.mipmapEnabled) { ti.mipmapEnabled = false; dirty = true; }
                if (ti.npotScale != TextureImporterNPOTScale.None) { ti.npotScale = TextureImporterNPOTScale.None; dirty = true; }
                if (ti.textureCompression != TextureImporterCompression.Uncompressed) { ti.textureCompression = TextureImporterCompression.Uncompressed; dirty = true; }
                if (!ti.alphaIsTransparency) { ti.alphaIsTransparency = true; dirty = true; }
                if (ti.wrapMode != TextureWrapMode.Clamp) { ti.wrapMode = TextureWrapMode.Clamp; dirty = true; }
                if (dirty) ti.SaveAndReimport();
            }

            var msg = $"전투 UI 그림 {n}개 반입 → {Dir}" + (missing.Count > 0 ? $"\n없음: {string.Join(", ", missing)}" : "");
            Debug.Log("[GhostX] " + msg);
            if (!silent) EditorUtility.DisplayDialog("GhostX 클라", msg, "확인");
        }
    }

    /// <summary>스크립트가 컴파일되면 전투 UI 그림이 있는지 보고, 없으면 알아서 반입 (원작 에셋이 없는 PC 에서는 아무것도 안 함)</summary>
    [InitializeOnLoad]
    static class CombatUiAutoSync
    {
        static CombatUiAutoSync()
        {
            EditorApplication.delayCall += () =>
            {
                if (EditorApplication.isPlayingOrWillChangePlaymode || CombatUiImporter.UpToDate()) return;
                if (LookdevSampleImporter.FindWorkspaceRoot() == null) return;
                Debug.Log("[GhostX] 전투 UI 그림(콤보·데미지 숫자)이 없어 자동 반입합니다");
                CombatUiImporter.Import(silent: true);
            };
        }
    }
}
