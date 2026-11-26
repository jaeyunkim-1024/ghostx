using System.Collections.Generic;
using System.IO;
using GhostX.Shared.Data;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 스킬 에셋 매핑 — 리메이크 스킬 ID → 출처(KR/CN) → 원작 ID → 아이콘 시트·칸.
    /// 원본: data/skill_assets.csv (tools/data/gen_skill_assets.py 로 생성) → StreamingAssets/data (GhostX.Shared 빌드가 복사).
    /// 스킬 아이콘(HudArt.SkillIcon)은 이 표만 본다 — 리메이크 ID 로 원작 스킬 표·시트를 직접 찾지 말 것.
    /// 칸 56×50, 시트당 20줄 (한국판 skill_icon 1장, 중국판 cn_skill_icon·cn_skill_icon1).
    /// 규칙: 02.Content/02.중국판_컨텐츠/01-ID_재할당_내역.md「에셋 매핑 규칙」.
    /// </summary>
    public static class SkillAssets
    {
        public sealed class Entry
        {
            public int RemakeId;
            public string Name;
            /// <summary>KR / CN / REMAKE(원작에 없는 리메이크 전용 — 아이콘 없음)</summary>
            public string Origin;
            /// <summary>클라 시트 키 (skill_icon · cn_skill_icon · cn_skill_icon1). 빈 값 = 원작 아이콘 없음</summary>
            public string Sheet, DarkSheet;
            public int Col, Row;
        }

        const string FileName = "skill_assets.csv";
        static Dictionary<int, Entry> s_map;
        static readonly HashSet<int> s_warned = new HashSet<int>();

        static void Load()
        {
            if (s_map != null) return;
            s_map = new Dictionary<int, Entry>();
            var path = Path.Combine(Application.streamingAssetsPath, "data", FileName);
            if (!File.Exists(path))
            {
                Debug.LogError($"[GhostX] 스킬 에셋 매핑 표가 없음: {path} → python -I tools/data/gen_skill_assets.py 후 dotnet build server/src/GhostX.Shared. 스킬 아이콘이 안 나옴");
                return;
            }
            CsvTable t;
            try { t = CsvTable.Parse(FileName, File.ReadAllText(path)); }
            catch (System.Exception e)
            {
                Debug.LogError($"[GhostX] 스킬 에셋 매핑 표를 못 읽음: {e.Message}");
                return;
            }
            foreach (var r in t.Rows)
            {
                var e = new Entry
                {
                    RemakeId = r.Int("remake_id"),
                    Name = r.Str("name"),
                    Origin = r.Str("origin"),
                    Sheet = r.Str("sheet"),
                    DarkSheet = r.Str("dark_sheet"),
                };
                if (e.Sheet.Length > 0)
                {
                    e.Col = r.Int("col");
                    e.Row = r.Int("row");
                }
                s_map[e.RemakeId] = e;
            }
        }

        /// <summary>표 항목. 없으면 null + 오류 한 번 (다른 스킬 아이콘으로 대신하지 않음)</summary>
        public static Entry Get(int remakeId)
        {
            Load();
            if (remakeId <= 0) return null;
            if (s_map.TryGetValue(remakeId, out var e)) return e;
            if (s_warned.Add(remakeId))
                Debug.LogError($"[GhostX] 스킬 {remakeId} 이 에셋 매핑 표(data/{FileName})에 없음 → tools/data/gen_skill_assets.py 확인. 아이콘을 그리지 않음");
            return null;
        }
    }
}
