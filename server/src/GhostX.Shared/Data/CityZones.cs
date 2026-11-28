using System.Collections.Generic;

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
            public Field(int index, string name, FieldKind kind, int mapId = 0) { Index = index; Name = name; Kind = kind; MapId = mapId; }
        }

        /// <summary>서울 필드 13개 (zone_seoul.xml FIELD1~13)</summary>
        public static readonly IReadOnlyList<Field> SeoulFields = new[]
        {
            new Field(1, "쇼핑타운", FieldKind.Map, 120),
            new Field(2, "지하수로", FieldKind.Map, 131),
            new Field(3, "시민의 숲", FieldKind.Map, 141),
            new Field(4, "강남역", FieldKind.Map, 101),
            new Field(5, "고스트 코퍼레이션", FieldKind.Map, 151),
            new Field(6, "알섬호수", FieldKind.Map, 160),
            new Field(7, "한강", FieldKind.Map, 170),
            new Field(8, "GX 크루져", FieldKind.Map, 175),
            new Field(9, "극장", FieldKind.Map, 190),
            new Field(10, "마천루 거리", FieldKind.Map, 144),
            new Field(11, "요괴왕의 탑", FieldKind.Tower),
            new Field(12, "비행장", FieldKind.Airport),
            new Field(13, "수련의 방", FieldKind.Map, 181),
        };

        /// <summary>티벳 필드 6개 (zone_tibet.xml FIELD1~6)</summary>
        public static readonly IReadOnlyList<Field> TibetFields = new[]
        {
            new Field(1, "빼마사원", FieldKind.Map, 210),
            new Field(2, "빼마거리", FieldKind.Map, 220),
            new Field(3, "남겔고성", FieldKind.Map, 225),
            new Field(4, "히말라야", FieldKind.Map, 232),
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
