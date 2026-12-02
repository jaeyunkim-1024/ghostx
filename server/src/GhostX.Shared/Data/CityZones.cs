using System;
using System.Collections.Generic;
using System.Linq;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 원작 시티맵(zone_seoul · zone_tibet)과 월드맵(worldzone) 표 — 서버(이동 판정)·클라(화면) 공용.
    /// 근거: 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §3-2·3-3
    /// - 필드 단추 → 맵: 중국판 hmzy.exe 0x76f040 표 (확인). 이름: 문자열 표 s_00621~00637 (확인, 「얼티 텍스트 모음」 한국어 열)
    /// - 서울 11 · 티벳 5 = 요괴왕의 탑 (패킷 0x5ef, 용도 미확인 → 리메이크는 막힘), 서울 12 · 티벳 6 = 비행장 (월드맵 열기 0x490870)
    /// - 지역 판정(맵 → 서울/티벳)과 월드맵 도착 맵은 원작 클라에 없음(서버 값) → 추정, 아래 주석
    /// </summary>
    public static class CityZones
    {
        public const int Seoul = 1, Tibet = 2;
        /// <summary>월드맵 지역 (worldzone WORLD1~3): 1 서울 · 2 빼마 · 3 요괴왕의 섬</summary>
        public const int WorldSeoul = 1, WorldPema = 2, WorldIsland = 3;
        /// <summary>항공 요금 (원작 s_00806 "이동 항공 요금 5000원 입니다.")</summary>
        public const long FlightFare = 5000;

        public enum FieldKind { Map, Tower, Airport }

        public sealed class Field
        {
            /// <summary>xml 단추 번호 (ID_ZONE_BTN_FIELDn 의 n)</summary>
            public int Index;
            public string Name = "";
            public FieldKind Kind;
            /// <summary>Kind == Map 일 때 갈 맵</summary>
            public int MapId;
            /// <summary>그 지역 필드 맵 번호 범위 [RegionFrom, RegionTo] — 지역 대표 레벨 계산용 (피드백 12, 맵 번호 묶음 = maps.csv 이름 기준, 추정). 0 = 지역 맵 없음(대표 레벨 1)</summary>
            public int RegionFrom, RegionTo;
            /// <summary>
            /// 시티맵 단추 몬스터 레벨 안내(#41)에만 덧붙이는 맵 범위 [ShowFrom, ShowTo] — 대표 레벨 · 열림 규칙엔 안 씀. 0 = 없음.
            /// 수련의 방: 181 입구엔 배치가 없고 레벨별 방 182~188 에 몬스터
            /// </summary>
            public int ShowFrom, ShowTo;
            public Field(int index, string name, FieldKind kind, int mapId = 0, int regionFrom = 0, int regionTo = 0)
            { Index = index; Name = name; Kind = kind; MapId = mapId; RegionFrom = regionFrom; RegionTo = regionTo; }
        }

        /// <summary>서울 필드 13개 (zone_seoul.xml FIELD1~13)</summary>
        public static readonly IReadOnlyList<Field> SeoulFields = new[]
        {
            new Field(1, "쇼핑타운", FieldKind.Map, 120, 120, 129),
            new Field(2, "지하수로", FieldKind.Map, 131, 131, 133),   // 지하수로 북 135~137(Lv40)은 따로 길 — 지역 레벨에서 뺌
            new Field(3, "시민의 숲", FieldKind.Map, 141, 141, 143),
            new Field(4, "강남역", FieldKind.Map, 101, 101, 108),
            new Field(5, "고스트 코퍼레이션", FieldKind.Map, 151, 150, 159),
            new Field(6, "알섬호수", FieldKind.Map, 160, 160, 163),
            new Field(7, "한강", FieldKind.Map, 170, 170, 174),
            new Field(8, "GX 크루져", FieldKind.Map, 175, 175, 179),
            new Field(9, "극장", FieldKind.Map, 190, 190, 203),
            new Field(10, "마천루 거리", FieldKind.Map, 144, 144, 149),
            new Field(11, "요괴왕의 탑", FieldKind.Tower),
            new Field(12, "비행장", FieldKind.Airport),
            new Field(13, "수련의 방", FieldKind.Map, 181) { ShowFrom = 182, ShowTo = 188 },   // 수련의 방 = 레벨별 방으로 들어가는 곳 → 늘 열림. 레벨 안내(#41)는 방 182~188
        };

        /// <summary>티벳 필드 6개 (zone_tibet.xml FIELD1~6)</summary>
        public static readonly IReadOnlyList<Field> TibetFields = new[]
        {
            new Field(1, "빼마사원", FieldKind.Map, 210, 210, 219),
            new Field(2, "빼마거리", FieldKind.Map, 220, 220, 224),
            new Field(3, "남겔고성", FieldKind.Map, 225, 225, 231),
            new Field(4, "히말라야", FieldKind.Map, 232, 232, 245),
            new Field(5, "요괴왕의 탑", FieldKind.Tower),
            new Field(6, "비행장", FieldKind.Airport),
        };

        public static IReadOnlyList<Field> FieldsOf(int zone) => zone == Tibet ? TibetFields : SeoulFields;

        /// <summary>
        /// 맵이 속한 시티맵 지역 (원작 exe 0x774f33 은 지역값 1·2·3 으로 zone_seoul·tibet·newworld 를 고름 — 지역값의 출처는 서버, 미확인).
        /// 추정: 티벳 필드 맵 번호가 모두 2xx 라서 2xx = 티벳, 그 밖 = 서울. 미션 맵(미션 × 10000 + 원래 번호)은 원래 번호로 봄
        /// </summary>
        public static int ZoneOf(int mapId)
        {
            int b = mapId % 10000;
            return b >= 200 && b < 300 ? Tibet : Seoul;
        }

        /// <summary>그 지역 시티맵에 그 맵 단추가 있는지 (시티맵 이동 허용 판정)</summary>
        public static bool IsFieldOf(int zone, int mapId)
        {
            foreach (var f in FieldsOf(zone)) if (f.Kind == FieldKind.Map && f.MapId == mapId) return true;
            return false;
        }

        /// <summary>지역 열림 = 캐릭터 레벨 ≥ 대표 레벨 − 이 값 (피드백 12, 2026-11-30 사용자 결정)</summary>
        public const int RegionOpenMargin = 5;

        static readonly Dictionary<GameData, Dictionary<int, int>> s_regionLevel = new Dictionary<GameData, Dictionary<int, int>>();

        /// <summary>
        /// 지역 대표 레벨 (피드백 12): 그 지역 필드 맵(RegionFrom~RegionTo) 배치 일반 몬스터 레벨의 가운데 값. 지역 맵 · 배치가 없으면 1.
        /// 원작 시티맵 열림 조건은 서버 값이라 클라에 없음 → 사용자 결정 규칙(대표 레벨 − 5). 원작 영상(쇼핑타운 · 지하수로 · 시민의 숲 · 강남역 · 고스트 · 수련의 방만 열림)과 맞음
        /// </summary>
        public static int RegionLevel(GameData data, Field f)
        {
            if (f.RegionFrom <= 0) return 1;
            lock (s_regionLevel)
            {
                if (!s_regionLevel.TryGetValue(data, out var cache)) s_regionLevel[data] = cache = new Dictionary<int, int>();
                int key = f.RegionFrom * 1000 + f.RegionTo;
                if (cache.TryGetValue(key, out var lv)) return lv;
                var levels = data.Spawns
                    .Where(s => s.MapId >= f.RegionFrom && s.MapId <= f.RegionTo && data.Monsters.TryGetValue(s.MonsterId, out var m) && !m.Boss)
                    .Select(s => data.Monsters[s.MonsterId].Level).OrderBy(x => x).ToList();
                lv = levels.Count == 0 ? 1 : levels[(levels.Count - 1) / 2];
                cache[key] = lv;
                return lv;
            }
        }

        static readonly Dictionary<GameData, Dictionary<int, (int Min, int Max)?>> s_regionRange = new Dictionary<GameData, Dictionary<int, (int Min, int Max)?>>();

        /// <summary>
        /// 시티맵 지역 단추 몬스터 레벨 범위 (GitHub #41 사용자 요청 2026-12-03, 원작엔 없음 — 원작 필드 단추는 이름 · 이동뿐, 23-원작_UI_창.md §3-2).
        /// 그 지역 필드 맵(RegionFrom~RegionTo) + 표시용 덧붙임(ShowFrom~ShowTo) 배치 일반 몬스터(보스 뺌, data/spawns.csv × monsters.csv level)의 최소 · 최대.
        /// 대표 레벨(RegionLevel)과 같은 자료 · 같은 맵 묶음이라 열림 규칙과 어긋나지 않음. 알섬공원 164~165 · 지하수로 북 135~137 은 넣지 않음
        /// (12-03 추천으로 정함: 지역 원래 맵 묶음 그대로 = 원작 묶음과 가장 비슷). 미션 · 미궁 방(미션 × 10000 + 번호)은 범위 밖이라 안 셈.
        /// 맵 단추가 아니거나(요괴왕의 탑 · 비행장) 배치가 하나도 없으면 null — 부르는 쪽이 Error 로그 (몰래 다른 값 금지)
        /// </summary>
        public static (int Min, int Max)? RegionLevelRange(GameData data, Field f)
        {
            if (f.Kind != FieldKind.Map) return null;
            lock (s_regionRange)
            {
                if (!s_regionRange.TryGetValue(data, out var cache)) s_regionRange[data] = cache = new Dictionary<int, (int Min, int Max)?>();
                int key = f.Index * 100 + ZoneOf(f.MapId);
                if (cache.TryGetValue(key, out var hit)) return hit;
                bool In(int map) => (f.RegionFrom > 0 && map >= f.RegionFrom && map <= f.RegionTo) || (f.ShowFrom > 0 && map >= f.ShowFrom && map <= f.ShowTo);
                int min = int.MaxValue, max = int.MinValue;
                foreach (var s in data.Spawns)
                {
                    if (!In(s.MapId) || !data.Monsters.TryGetValue(s.MonsterId, out var m) || m.Boss) continue;
                    if (m.Level < min) min = m.Level;
                    if (m.Level > max) max = m.Level;
                }
                (int Min, int Max)? r = min == int.MaxValue ? ((int, int)?)null : (min, max);
                cache[key] = r;
                return r;
            }
        }

        /// <summary>레벨 범위 글 — 미션 권장 레벨(#22 RecLevelText)과 같은 꼴: 「Lv. 12~14」, 같으면 「Lv. 3」</summary>
        public static string LevelRangeText(int min, int max) => min == max ? $"Lv. {min}" : $"Lv. {min}~{max}";

        /// <summary>그 지역이 이 레벨 캐릭터에게 열려 있는지 (지도 단추가 보이는지 · 시티맵 이동 허용)</summary>
        public static bool RegionOpen(GameData data, Field f, int charLevel) =>
            f.Kind != FieldKind.Map || charLevel >= RegionLevel(data, f) - RegionOpenMargin;

        /// <summary>맵 번호로 찾은 시티맵 필드 (없으면 null)</summary>
        public static Field? FieldOfMap(int mapId)
        {
            foreach (var f in SeoulFields) if (f.Kind == FieldKind.Map && f.MapId == mapId) return f;
            foreach (var f in TibetFields) if (f.Kind == FieldKind.Map && f.MapId == mapId) return f;
            return null;
        }

        /// <summary>월드맵 지역 이름 (worldzone 단추 글자 Seoul · Pema · The Island of Ghost Lord 의 한국어)</summary>
        public static string WorldName(int region) => region == WorldPema ? "빼마" : region == WorldIsland ? "요괴왕의 섬" : "서울";

        /// <summary>맵이 속한 월드맵 지역. 추정: 서울·티벳은 ZoneOf, 요계섬(7xx, 700 요계섬입구)은 섬</summary>
        public static int WorldOf(int mapId)
        {
            int b = mapId % 10000;
            if (b >= 700 && b < 800) return WorldIsland;
            return ZoneOf(mapId) == Tibet ? WorldPema : WorldSeoul;
        }

        /// <summary>
        /// 월드맵으로 그 지역에 내렸을 때 도착 맵 — 원작 서버 값이라 클라에 없음 (추정).
        /// 서울 = 시티맵 필드 1 쇼핑타운 120, 빼마 = 티벳 필드 1 빼마사원 210, 섬 = 700 요계섬입구 (map_minimap 이름)
        /// </summary>
        public static int WorldArrival(int region) => region == WorldPema ? 210 : region == WorldIsland ? 700 : 120;
    }
}
