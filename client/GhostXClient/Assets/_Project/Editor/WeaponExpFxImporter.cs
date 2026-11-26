using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 요괴병기 레벨업·진화 원작 이펙트 반입: gx_levelup (중국판 exe 0x448911 — 구슬이 레벨을 넘길 때 양손에), 진화 장면 eff_comp_bg·eff_comp_03 (es8888).
    /// 한국판 raw/effect 의 pps·ppi·그림·메시. 원작 에셋이라 gitignore (Art/OriginalFx/). 컴파일 뒤 자동 (이미 있는 파일은 건너뜀).
    /// 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md
    /// </summary>
    public static class WeaponExpFxImporter
    {
        // gx_levelup = 레벨업(손), eff_comp_bg·eff_comp_03 = 진화 장면 es8888 (바탕 · 변신 섬광)
        static readonly List<string> Names = new List<string> { "gx_levelup", "eff_comp_bg", "eff_comp_03" };

        [MenuItem("GhostX/Client/요괴병기 레벨업 이펙트 반입", priority = 63)]
        public static void ImportMenu() => Import(false);

        public static int Import(bool silent)
        {
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            if (ws == null) { Debug.LogError("[GhostX] 요괴병기 레벨업 이펙트 반입: 워크스페이스를 못 찾음"); return 0; }
            return SkillFxImporter.ImportWithMeshes(silent, ws, new List<string>(Names), "요괴병기 레벨업");
        }

        [InitializeOnLoad]
        static class Auto
        {
            static Auto()
            {
                EditorApplication.delayCall += () =>
                {
                    if (EditorApplication.isPlayingOrWillChangePlaymode) return;
                    int n = Import(true);
                    if (n > 0) Debug.Log($"[GhostX] 요괴병기 레벨업 이펙트 자동 반입: 파일 {n}개");
                };
            }
        }
    }
}
