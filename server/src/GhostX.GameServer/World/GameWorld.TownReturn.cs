using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// ESC 메뉴 [쇼핑타운] (사용자 요청 2026-12-03 — 원작 syspop 에 없는 리메이크 단추). 근거 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §7-2.
/// - 자리 판정 = Shared TownReturnRules (클라 단추 밝기와 같은 규칙): 본편 미션 · 튜토리얼 · 이미 쇼핑타운이면 거절, 미션 밖 그 외 맵 · 추가 던전(미궁)이면 이동
/// - 기존 이동 제한: 쓰러짐 · 맵 진입 전(Ready 아님) · 거래 중 · NPC 대화 / 이벤트 장면 / 전화 대화창 보호 중 · 미션 클리어 뒤 자동 나가기 중 → 거절
/// - 도착 = 쇼핑타운(120) maps.csv 입장 위치 (미션 포기 · 후송 귀환과 같은 자리 — OnDungeonLeave). 혼자만 이동, 파티는 그대로(추천으로 정함)
/// - 추가 던전을 클리어 전에 떠나면 기존 규칙대로 포기(M6 — MissionOnLeave 가 실패 결과 · 기록 그대로)
/// </summary>
public sealed partial class GameWorld
{
    void OnTownReturn(Player p)
    {
        void Deny(string why, string text)
        {
            _log.LogInformation("쇼핑타운 이동 거절: {Name} (캐릭터 {Char}) 맵 {Map} — {Why}", p.Name, p.CharId, p.Room.MapId, why);
            p.Session.Send(new S2C_SystemNotice { Text = text });
        }
        var place = TownReturnRules.PlaceOf(_data, p.Room.MapId);
        if (!TownReturnRules.CanReturnTown(place)) { Deny(TownReturnRules.PlaceName(place), TownReturnRules.ReturnTownDenyText(place) ?? "쇼핑타운으로 이동할 수 없습니다."); return; }
        if (!p.Ready) { Deny("맵 진입 중", "지금은 쇼핑타운으로 이동할 수 없습니다."); return; }
        if (p.Dead) { Deny("쓰러진 상태", "쓰러진 상태에서는 쇼핑타운으로 이동할 수 없습니다."); return; }
        if (p.MissionLeaving) { Deny("미션 클리어 뒤 자동 나가기 중", "지금은 쇼핑타운으로 이동할 수 없습니다."); return; }
        if (_trades.ContainsKey(p.CharId)) { Deny("거래 중", "거래 중에는 쇼핑타운으로 이동할 수 없습니다."); return; }
        var now = DateTime.UtcNow;
        if (now < p.TalkSafeUntil || now < p.SceneSafeUntil || p.PhoneTalking) { Deny("대화 · 장면 중", "대화 중에는 쇼핑타운으로 이동할 수 없습니다."); return; }
        if (!_rooms.TryGetValue(TownReturnRules.ShoppingTownMapId, out var town))
        {
            _log.LogError("쇼핑타운 이동: 쇼핑타운 맵 {Town} 이 조립된 마을 룸에 없음 (maps.csv) — 이동하지 않음", TownReturnRules.ShoppingTownMapId);
            p.Session.Send(new S2C_SystemNotice { Text = "아직 갈 수 없는 곳입니다." });
            return;
        }
        _log.LogInformation("쇼핑타운 이동: {Name} (캐릭터 {Char}) 맵 {From} ({Place}) → {To}{Party}", p.Name, p.CharId, p.Room.MapId, TownReturnRules.PlaceName(place), town.MapId,
            p.Party != null ? " · 파티 유지(혼자만 이동)" : "");
        MovePlayerTo(p, town, town.Map.SpawnX, town.Map.SpawnZ, (short)town.Map.Dir);
        p.Party?.Send(p.Party.ToState());   // 파티원 맵 표시 갱신 (OnDungeonLeave 와 같음)
    }

    /// <summary>
    /// C2S_DungeonLeave(미션포기) 서버 판정 — 추가 던전(미궁) 안에서는 미션포기 불가(사용자 표 12-03, 나가기는 [쇼핑타운]).
    /// 클리어 뒤 자동 나가기(클라 SendAutoLeave · 서버 보증 OnDungeonLeave)는 그대로 통과. true = 거절함
    /// </summary>
    bool DungeonLeaveDenied(Player p)
    {
        if (TownReturnRules.PlaceOf(_data, p.Room.MapId) != EscPlace.ExtraDungeon) return false;
        if (p.MissionLeaving || MissionOf(p.Room) is { Cleared: true }) return false;
        _log.LogInformation("미션포기 거절: {Name} (캐릭터 {Char}) 추가 던전 맵 {Map} — 미션포기 불가(쇼핑타운으로 나가기)", p.Name, p.CharId, p.Room.MapId);
        p.Session.Send(new S2C_SystemNotice { Text = "미션을 포기할 수 없습니다." });   // s_01519
        return true;
    }
}
