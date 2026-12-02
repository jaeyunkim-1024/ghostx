using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>ESC 메뉴 [미션포기] · [쇼핑타운] 판정용 지금 자리 (TownReturnRules.PlaceOf)</summary>
    public enum EscPlace : byte
    {
        /// <summary>쇼핑타운(120) 그 자체 — 둘 다 불가능</summary>
        ShoppingTown = 0,
        /// <summary>그 밖 마을 · 필드 · 실내(공용 맵) — 쇼핑타운만 가능</summary>
        Other = 1,
        /// <summary>본편 미션(missions.csv id 1~999) 안 — 미션포기만 가능</summary>
        Mission = 2,
        /// <summary>시티맵 왼쪽 위 추가 던전(missions.csv id ≥ 1000 — 최종훈련코스 · 악마의 발톱 등 미궁) 안 — 쇼핑타운만 가능</summary>
        ExtraDungeon = 3,
        /// <summary>튜토리얼 방 11~14 — 둘 다 불가능 (원작에 건너뛰기 없음, 서버 OnDungeonLeave 도 무시)</summary>
        Tutorial = 4,
    }

    /// <summary>
    /// ESC 메뉴 [쇼핑타운] 단추 (사용자 요청 2026-12-03, 원작 syspop 에 없는 리메이크 단추) · [미션포기] 활성 규칙 — 서버 · 클라 공용.
    /// 사용자 표: 미션 안 = 미션포기 O · 쇼핑타운 X / 미션 밖 그 외 맵 = 미션포기 X · 쇼핑타운 O / 좌측 상단 던전(악마의 발톱 · 최종훈련코스 등) = 미션포기 X · 쇼핑타운 O.
    /// 추천으로 정함: 이미 쇼핑타운이면 쇼핑타운 X · 튜토리얼은 둘 다 X.
    /// 미션 판정 = 미션 맵 표(mission_maps.csv → GameData.MissionOfMap), 본편/추가 던전 = MissionDef.IsDungeon(id ≥ 1000 — 시티맵 왼쪽 위 목록과 같은 기준, TownController.MapUi.OpenCityMap).
    /// 근거 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §7-2
    /// </summary>
    public static class TownReturnRules
    {
        /// <summary>쇼핑타운 = 원작 시작 마을 120 (maps.csv 기본 마을 — 서버 DefaultTown 과 같은 맵)</summary>
        public const int ShoppingTownMapId = 120;

        public static EscPlace PlaceOf(GameData d, int mapId)
        {
            if (TutorialRules.IsTutorialMap(mapId)) return EscPlace.Tutorial;
            if (mapId == ShoppingTownMapId) return EscPlace.ShoppingTown;
            var m = d.MissionOfMap(mapId);
            if (m == null) return EscPlace.Other;
            return m.IsDungeon ? EscPlace.ExtraDungeon : EscPlace.Mission;
        }

        /// <summary>[미션포기] 가능 = 본편 미션 안만 (원작 0x6bef40: 미션 상태일 때만 밝게, 아니면 흐림 0x64)</summary>
        public static bool CanGiveUpMission(EscPlace p) => p == EscPlace.Mission;

        /// <summary>[쇼핑타운] 가능 = 미션 밖 그 외 맵 · 추가 던전</summary>
        public static bool CanReturnTown(EscPlace p) => p == EscPlace.Other || p == EscPlace.ExtraDungeon;

        /// <summary>[쇼핑타운] 불가능 안내 (리메이크 문구 — 원작 단추가 아니라 원작 문구 없음). 가능이면 null</summary>
        public static string? ReturnTownDenyText(EscPlace p) => p switch
        {
            EscPlace.Mission => "미션 중에는 쇼핑타운으로 이동할 수 없습니다.",
            EscPlace.ShoppingTown => "이미 쇼핑타운에 있습니다.",
            EscPlace.Tutorial => "지금은 쇼핑타운으로 이동할 수 없습니다.",
            _ => null,
        };

        /// <summary>로그 · 표용 한글 이름</summary>
        public static string PlaceName(EscPlace p) => p switch
        {
            EscPlace.ShoppingTown => "쇼핑타운",
            EscPlace.Other => "미션 밖 맵",
            EscPlace.Mission => "본편 미션",
            EscPlace.ExtraDungeon => "추가 던전",
            EscPlace.Tutorial => "튜토리얼",
            _ => "알 수 없음",
        };
    }
}
