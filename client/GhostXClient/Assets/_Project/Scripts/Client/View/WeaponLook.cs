using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace GhostX.Client.View
{
    /// <summary>
    /// 장착한 요괴병기 ID → 그 요괴병기의 원작 모델과 붙이는 방법 (2026-11-26: 계열 대표 모델 → 요괴병기마다 실제 모델).
    /// - 옆에 떠 있는 본체 = xp (원작 xplist 의 xp scale)
    /// - 손 무기 = xa (+ xb·xc 부품) — 원작 부착 표의 bone·pos·scale, 회전 보정 없음
    /// 어느 원작 파일·항목인지는 ArmAssets (data/arm_assets.csv) 가 정한다 — 여기서 리메이크 ID 로 파일 이름을 만들지 않음.
    /// 모델 이름은 무기 카탈로그 키 "판/파일" (예: KR/xa20017).
    /// 근거: 원작 부착 표 list_armsinfo.xml (한국판은 실행 파일 안에 숨겨져 못 읽음 → 같은 엔진 중국판 Config 의 표,
    /// 02.Content/00.Blender/02-무기_부착_분석.md §4.3). 표 → Resources/GhostXData/armsinfo.txt (tools/data/gen_armsinfo.py).
    /// 모델은 메뉴 GhostX/Client/무기 모델 반입 이 Art/Weapons(리포 밖) 로 가져온다.
    /// 모델이나 표 항목이 없으면 다른 요괴병기 모델로 대신하지 않고 Console 에 오류를 남긴다.
    /// </summary>
    public static class WeaponLook
    {
        public sealed class Part
        {
            public string Model;
            /// <summary>캐릭터 뼈 이름 (빈 값 = 캐릭터 원점, 탑승)</summary>
            public string Bone;
            /// <summary>
            /// 뼈 로컬 위치 — **Unity 축 값** (표 생성 때 원작 D3D (x,y,z) → (-x,y,-z) 로 바꿔 둠, gen_armsinfo.py).
            /// 원작 값을 그대로 넣으면 x·z 가 반대로 감 (2026-11-27 ATTACH2: 켈베로스 날개가 등 뒤 대신 어깨·머리 위로)
            /// </summary>
            public Vector3 Pos;
            public Vector3 Scale = Vector3.one;
        }

        const string TablePath = "GhostXData/armsinfo";
        /// <summary>gen_armsinfo.py 가 Unity 축 pos 표 머리에 쓰는 표시</summary>
        const string UnityAxisMark = "# 좌표: pos = Unity 뼈 로컬";
        static Dictionary<int, List<Part>> s_parts;
        static Dictionary<int, Vector3> s_petScale;
        static readonly HashSet<int> s_warned = new HashSet<int>();

        static void Load()
        {
            if (s_parts != null) return;
            s_parts = new Dictionary<int, List<Part>>();
            s_petScale = new Dictionary<int, Vector3>();
            var ta = Resources.Load<TextAsset>(TablePath);
            if (ta == null)
            {
                Debug.LogError($"[GhostX] 요괴병기 부착 표가 없음: Resources/{TablePath}.txt → python -I tools/data/gen_armsinfo.py (03.Dev/ghostx 에서). 손 무기·옆 요괴병기가 안 그려짐");
                return;
            }
            // 2026-11-27 ATTACH2: pos 가 Unity 축으로 바뀐 표인지 (옛 표 = 원작 축 그대로라 x·z 가 반대 → 부품 위치가 틀림)
            if (!ta.text.Contains(UnityAxisMark))
            {
                Debug.LogError($"[GhostX] 요괴병기 부착 표가 옛 형식(원작 축 그대로)임: Resources/{TablePath}.txt → python -I tools/data/gen_armsinfo.py 다시 실행. 틀린 위치로 그리지 않으려고 손 무기를 안 그림");
                return;
            }
            foreach (var raw in ta.text.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var c = line.Split('|');
                // part|remake_id|model|bone|pos(Unity 축)|scale|orig_pos(원작 값, 안 읽음) (gen_armsinfo.py — arm_assets 의 attach_id·모델 이름으로 만든 표)
                if (c.Length < 6 || !int.TryParse(c[1], out var id))
                {
                    Debug.LogError($"[GhostX] 요괴병기 부착 표 형식이 다름: '{line}' → python -I tools/data/gen_armsinfo.py 다시 실행");
                    continue;
                }
                var pos = V3(c[4], Vector3.zero);
                var scale = V3(c[5], Vector3.one);
                if (c[0] == "xp") { s_petScale[id] = scale; continue; }
                var entry = ArmAssets.Get(id);
                if (entry == null) continue;
                if (!s_parts.TryGetValue(id, out var list)) s_parts[id] = list = new List<Part>();
                list.Add(new Part { Model = entry.ModelKey(c[2]), Bone = c[3], Pos = pos, Scale = scale });
            }
        }

        static Vector3 V3(string s, Vector3 def)
        {
            var p = s.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (p.Length != 3) return def;
            var inv = CultureInfo.InvariantCulture;
            return float.TryParse(p[0], NumberStyles.Float, inv, out var x) && float.TryParse(p[1], NumberStyles.Float, inv, out var y)
                && float.TryParse(p[2], NumberStyles.Float, inv, out var z) ? new Vector3(x, y, z) : def;
        }

        /// <summary>요괴병기 본체(합체 전 옆에 떠 있는 모습) 모델 카탈로그 키 — 에셋 매핑 표의 xp (예: KR/xp10010 = 마사무네)</summary>
        public static string PetModel(int weaponId) => ArmAssets.Get(weaponId)?.ModelKey(ArmAssets.Get(weaponId).Xp);

        /// <summary>본체 크기 (원작 xplist scale, 표에 없으면 1)</summary>
        public static Vector3 PetScale(int weaponId)
        {
            Load();
            return s_petScale.TryGetValue(weaponId, out var s) ? s : Vector3.one;
        }

        /// <summary>손 무기 부품 (xa·xb·xc). 표에 없으면 빈 목록 + 오류 한 번</summary>
        public static IReadOnlyList<Part> For(int weaponId)
        {
            Load();
            if (weaponId > 0 && s_parts.TryGetValue(weaponId, out var p)) return p;
            if (weaponId > 0 && s_warned.Add(weaponId))
                Debug.LogError($"[GhostX] 요괴병기 {weaponId} 이 원작 부착 표에 없음 → 손 무기를 그리지 않음 (tools/data/gen_armsinfo.py 확인)");
            return System.Array.Empty<Part>();
        }

        /// <summary>
        /// 반입 메뉴가 가져올 모델 카탈로그 키 목록 ("판/파일") — 게임 데이터(items.csv)의 요괴병기 전부의 본체 xp 와 손 무기 부품.
        /// </summary>
        public static IEnumerable<string> AllModels()
        {
            Load();
            foreach (var id in WeaponIdsInData())
            {
                var pet = PetModel(id);
                if (pet != null) yield return pet;
                if (s_parts.TryGetValue(id, out var parts))
                    foreach (var p in parts) yield return p.Model;
            }
        }

        /// <summary>StreamingAssets/data/items.csv 의 type = weapon 인 ID</summary>
        public static List<int> WeaponIdsInData()
        {
            var ids = new List<int>();
            var path = Path.Combine(Application.streamingAssetsPath, "data", "items.csv");
            if (!File.Exists(path))
            {
                Debug.LogError($"[GhostX] 아이템 데이터가 없음: {path} → dotnet build server/src/GhostX.Shared");
                return ids;
            }
            bool header = true;
            foreach (var raw in File.ReadAllLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                if (header) { header = false; continue; }
                var c = line.Split(',');
                if (c.Length > 2 && c[2].Trim() == "weapon" && int.TryParse(c[0], out var id)) ids.Add(id);
            }
            return ids;
        }
    }
}
