using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// 원작 타격 이펙트 반입 (FIX-4): 기본 공격 휘두름 atk_*_sl(메시 포함) · 몬스터 피격 atkd_5_4 · 치명타 critical · 사망 mob_die.
    /// + (HITFX2 2026-11-26) 몬스터 공격 이펙트 m_atk_&lt;모델&gt;_&lt;n&gt;: data/monsters.csv 의 model(m00008 → 8)마다 원작 raw/effect 에 있는 것 전부.
    ///   반입한 이름 목록은 GhostXFx/m_atk_list.txt (런타임이 "원작에 없음"과 "반입 실패"를 가르는 데 씀).
    /// 목록 = GhostX.Client.View.Fx.HitFx.ImportNames(). 원작 에셋이라 gitignore (Art/OriginalFx/). 컴파일 뒤 자동 (이미 있는 파일은 건너뜀)
    /// </summary>
    public static class HitFxImporter
    {
        const string OutAsset = "Assets/_Project/Art/OriginalFx/Resources/GhostXFx";

        [MenuItem("GhostX/Client/원작 타격 이펙트 반입", priority = 62)]
        public static void ImportMenu() => Import(false);

        public static int Import(bool silent)
        {
            var ws = LookdevSampleImporter.FindWorkspaceRoot();
            if (ws == null) { Debug.LogError("[GhostX] 원작 타격 이펙트 반입: 워크스페이스를 못 찾음"); return 0; }
            var names = GhostX.Client.View.Fx.HitFx.ImportNames().ToList();
            names.AddRange(GhostX.Client.View.Fx.JumpFx.ImportNames());   // 점프 eff_char_jump · 착지 eff_char_footdust (JUMP2, 33-2단_점프.md)
            var mobAtk = MonsterAttackNames(ws);
            names.AddRange(mobAtk);
            int n = SkillFxImporter.ImportWithMeshes(silent, ws, names, "타격");
            n += WriteList(mobAtk);
            return n;
        }

        /// <summary>monsters.csv 의 model 번호마다 원작 raw/effect 의 m_atk_&lt;번호&gt;_&lt;n&gt;.pps 전부</summary>
        static List<string> MonsterAttackNames(string ws)
        {
            var list = new List<string>();
            var csv = Path.Combine(ws, "03.Dev", "ghostx", "data", "monsters.csv");
            var raw = Path.Combine(ws, "02.Content", "00.Blender", "00.원본모델", "raw", "effect");
            if (!File.Exists(csv) || !Directory.Exists(raw))
            {
                Debug.LogError($"[GhostX] 몬스터 공격 이펙트 반입: monsters.csv 또는 원작 effect 폴더 없음 ({csv} / {raw})");
                return list;
            }
            var models = new SortedSet<int>();
            int col = -1;
            foreach (var line in File.ReadAllLines(csv))
            {
                if (line.Length == 0 || line[0] == '#') continue;
                var c = line.Split(',');
                if (col < 0) { col = System.Array.IndexOf(c, "model"); if (col < 0) { Debug.LogError("[GhostX] monsters.csv 에 model 열 없음"); return list; } continue; }
                if (col >= c.Length) continue;
                var d = Regex.Match(c[col], @"\d+").Value;
                if (int.TryParse(d, out var id)) models.Add(id % 10000);
            }
            var files = Directory.GetFiles(raw, "m_atk_*.pps").Select(f => Path.GetFileNameWithoutExtension(f).ToLowerInvariant()).ToList();
            foreach (var m in models)
                list.AddRange(files.Where(f => Regex.IsMatch(f, $"^m_atk_{m}_\\d+$")).OrderBy(f => f));
            return list;
        }

        static int WriteList(List<string> names)
        {
            var path = Path.Combine(LookdevSampleImporter.ToFull(OutAsset), "m_atk_list.txt");
            var text = string.Join("\n", names) + "\n";
            if (File.Exists(path) && File.ReadAllText(path) == text) return 0;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
            AssetDatabase.Refresh();
            Debug.Log($"[GhostX] 몬스터 공격 이펙트 {names.Count}종 반입 목록 갱신: {string.Join(", ", names)}");
            return 1;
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
                    if (n > 0) Debug.Log($"[GhostX] 원작 타격 이펙트 자동 반입: 파일 {n}개");
                };
            }
        }
    }
}
