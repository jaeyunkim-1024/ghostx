using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// UI 3D 무대(UiStage)용 자료 반입: 연성 결과 이펙트 eff_comp_02 (+ ppi·그림·dress 메시 sk_light01) — SkillFxImporter 와 같은 경로 (Resources/GhostXFx).
    /// 요괴병기 본체(xp) 업스케일 텍스처는 2026-11-26 부터 무기 모델 반입(WeaponModelImporter → ModelUpscale)이 무기 카탈로그에 짝으로 넣고
    /// CharacterView.ToToon 이 끼움 (필드·UI 무대·진화 장면 공통). 예전에는 여기서 "모델 이름.png" 로만 찾아 텍스처 이름이 다른
    /// xp10011(_00)·xp20001/xp20002/xp50002(_0000)·중국판 xp40003(한국판과 같은 원본 → 한국판 결과) 를 "없음"으로 잘못 냈음.
    /// 예전 반입본 Resources/GhostXUiStage/up 은 03.Dev/99.백업/2026-11-26_UiStage_up 으로 옮김.
    /// 연성 창 원작 마스코트(xp00000·xp00001)는 사용자 개선 결정(2026-11-26)으로 후보 요괴병기 본체로 바뀌어 반입하지 않음
    /// (예전 반입본은 03.Dev/99.백업/2026-11-26_연성_마스코트). 근거 01.Rebuild/03.원작_동작_분석/14-큐브_요혼.md §2-2. 컴파일 뒤 없으면 자동 반입.
    /// </summary>
    public static class UiStageImporter
    {
        public static readonly string[] Effects = { "eff_comp_02" };

        [MenuItem("GhostX/Client/UI 3D 무대 자료 반입 (연성 이펙트)", priority = 62)]
        public static void Menu() => Import(false);

        public static int Import(bool silent)
        {
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            if (ws == null) { if (!silent) Debug.LogWarning("[GhostX] 워크스페이스(02.Content)를 못 찾음"); return 0; }
            int n = SkillFxImporter.ImportWithMeshes(true, ws, new List<string>(Effects), "연성");
            if (!silent || n > 0) Debug.Log($"[GhostX] UI 3D 무대 자료 반입: 이펙트 {Effects.Length} (새 파일 {n}) — 요괴병기 본체 업스케일은 무기 모델 반입이 담당");
            return n;
        }

        public static bool UpToDate()
        {
            var fx = LookdevSampleImporter.ToFull("Assets/_Project/Art/OriginalFx/Resources/GhostXFx");
            foreach (var e in Effects) if (!File.Exists(Path.Combine(fx, e + ".pps.txt"))) return false;
            return true;
        }

        [InitializeOnLoad]
        static class Auto
        {
            static Auto()
            {
                EditorApplication.delayCall += () =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode || UpToDate()) return;
                    if (LookdevSampleImporter.FindWorkspaceRoot() == null) return;
                    Import(true);
                };
            }
        }
    }
}
