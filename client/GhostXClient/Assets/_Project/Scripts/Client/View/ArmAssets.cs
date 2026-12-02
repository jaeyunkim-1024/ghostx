using System.Collections.Generic;
using System.IO;
using GhostX.Shared.Data;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 요괴병기 에셋 매핑 — 리메이크 ID → 출처(KR/CN) → 원작 ID → 모델 파일·부착 표 항목·초상 시트·칸.
    /// 원본: data/arm_assets.csv (tools/data/gen_arm_assets.py 로 생성) → StreamingAssets/data (GhostX.Shared 빌드가 복사).
    /// 모델(WeaponLook·무기 모델 반입)·초상(HudArt)은 전부 이 표만 본다 — 리메이크 ID 로 원작 파일 이름을 직접 만들지 말 것.
    /// 규칙: 02.Content/02.중국판_컨텐츠/01-ID_재할당_내역.md「에셋 매핑 규칙」.
    /// </summary>
    public static class ArmAssets
    {
        public sealed class Entry
        {
            public int RemakeId;
            public string Name;
            /// <summary>KR / CN — 모델·초상을 어느 판 원본에서 가져오는지</summary>
            public string Origin;
            public int OrigId;
            /// <summary>모델 원본 판 (KR = 00.원본모델/glb/ARMS, CN = 02.중국판원본모델/glb/ARMS)</summary>
            public string ModelSrc;
            public string Xp, Xa, Xb, Xc;
            /// <summary>부착 표(list_armsinfo) · 원작 exe 요괴병기 번호 표를 찾을 때 쓰는 판 · 원작 번호 (arm_assets.csv attach_src · attach_id — 원작 에셋 조회 규칙)</summary>
            public string AttachSrc;
            public int AttachId;
            /// <summary>초상 시트 키 (pet_list1~2 = 한국판, cn_pet_list1~5 = 중국판). 빈 값 = 원작에 초상 없음</summary>
            public string PortraitSheet;
            public int PortraitCol, PortraitRow;

            /// <summary>무기 카탈로그 키 = "판/파일" (예: KR/xp20017). 두 판에 같은 이름 파일이 있어도 섞이지 않게</summary>
            public string ModelKey(string file) => string.IsNullOrEmpty(file) ? null : $"{ModelSrc}/{file}";
        }

        const string FileName = "arm_assets.csv";
        static Dictionary<int, Entry> s_map;
        static readonly HashSet<int> s_warned = new HashSet<int>();

        public static IReadOnlyDictionary<int, Entry> All { get { Load(); return s_map; } }

        static void Load()
        {
            if (s_map != null) return;
            s_map = new Dictionary<int, Entry>();
            var path = Path.Combine(Application.streamingAssetsPath, "data", FileName);
            if (!File.Exists(path))
            {
                Debug.LogError($"[GhostX] 요괴병기 에셋 매핑 표가 없음: {path} → python -I tools/data/gen_arm_assets.py 후 dotnet build server/src/GhostX.Shared. 요괴병기 모델·초상이 안 나옴");
                return;
            }
            CsvTable t;
            try { t = CsvTable.Parse(FileName, File.ReadAllText(path)); }
            catch (System.Exception e)
            {
                Debug.LogError($"[GhostX] 요괴병기 에셋 매핑 표를 못 읽음: {e.Message}");
                return;
            }
            foreach (var r in t.Rows)
            {
                var e = new Entry
                {
                    RemakeId = r.Int("remake_id"),
                    Name = r.Str("name"),
                    Origin = r.Str("origin"),
                    OrigId = r.Int("orig_id"),
                    ModelSrc = r.Str("model_src"),
                    Xp = r.Str("xp"), Xa = r.Str("xa"), Xb = r.Str("xb"), Xc = r.Str("xc"),
                    PortraitSheet = r.Str("portrait_sheet"),
                    AttachSrc = r.Str("attach_src"),
                    AttachId = int.TryParse(r.Str("attach_id"), out var aid) ? aid : 0,
                };
                if (e.PortraitSheet.Length > 0)
                {
                    e.PortraitCol = r.Int("portrait_col");
                    e.PortraitRow = r.Int("portrait_row");
                }
                s_map[e.RemakeId] = e;
            }
        }

        /// <summary>표 항목. 없으면 null + 오류 한 번 (다른 요괴병기로 대신하지 않음)</summary>
        public static Entry Get(int remakeId)
        {
            Load();
            if (remakeId <= 0) return null;
            if (s_map.TryGetValue(remakeId, out var e)) return e;
            if (s_warned.Add(remakeId))
                Debug.LogError($"[GhostX] 요괴병기 {remakeId} 이 에셋 매핑 표(data/{FileName})에 없음 → tools/data/gen_arm_assets.py 확인. 모델·초상을 그리지 않음");
            return null;
        }
    }
}
