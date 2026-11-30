using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 퀘스트 대화 · 이벤트 장면 동안 몬스터 상호작용 없음 (사용자 지정 2026-11-30 — 친구가 전투교장에서 퀘스트창 · 컷신 중 몬스터에 맞아 죽음).
/// 근거 · 기준 = Shared Rules/SafeStateRules.cs, 문서 01.Rebuild/03.원작_동작_분석/27-이벤트장면_트리거_연출.md §「장면 · 대화 중 보호」.
/// 원작(중국판 hmzy.exe)은 장면 · 대화를 서버에 알리지 않아 그동안도 몬스터가 때림 → 리메이크 개선 (사용자 지정이 원작보다 우선).
/// 보호 판정은 Player.Safe(now) 한 곳 (MissionLeaving 선례와 같은 자리 — GameWorld.Combat.cs Aggro · PickTarget · 어그로 후보 · UpdateSwing · MonsterHit · OnUseSkill · UpdateSkillHits).
///  - 대화: 클라 C2S_SafeState(Talk) → 같은 맵 · NPC 말 거는 거리 안일 때만, 최대 180초. 멀어짐 · 맵 이동 · 끊김 · 닫힘이면 풀림.
///  - 장면: 서버가 장면 계기를 보낸 뒤(SceneGrant) 30초 안 · 계기 하나에 3개까지, 장면 하나 최대 77초. 앞 장면 끝 뒤 5초 안 다음 장면도 인정.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>보호 중인 사람 (SafeTick 이 상한 · 거리 확인)</summary>
    readonly HashSet<Player> _safePlayers = new();

    /// <summary>서버가 장면 계기(퀘스트 수락 · 완료, 조사 성공, 맵 입장, 보스 처치 · 미션 클리어)를 보냄 → 그 뒤 장면 보호 인정</summary>
    void SceneGrant(Player p, string why)
    {
        p.SceneGrantUntil = DateTime.UtcNow.AddSeconds(SafeStateRules.SceneGrantSeconds);
        p.SceneGrantLeft = SafeStateRules.SceneGrantCount;
        _log.LogDebug("장면 보호 인정 창: {Name} {Why} — {Sec}초 안 장면 {N}개까지", p.Name, why, SafeStateRules.SceneGrantSeconds, SafeStateRules.SceneGrantCount);
    }

    void SceneGrantRoom(Room room, string why)
    {
        foreach (var p in room.Players) SceneGrant(p, why);
    }

    void OnSafeState(Player p, C2S_SafeState m)
    {
        var now = DateTime.UtcNow;
        switch (m.Kind)
        {
            case SafeKind.Talk:
                if (!m.On) { EndTalkSafe(p, "대화창 닫힘"); return; }
                if (now < p.TalkSafeUntil && p.TalkSafeNpc == m.Id) return;   // 이미 그 NPC 로 보호 중 — 늘리지 않음 (상한 유지)
                if (p.Dead || !p.Ready) { _log.LogWarning("대화 보호 거절: {Name} 쓰러짐 · 맵 준비 전 (NPC {Npc})", p.Name, m.Id); return; }
                var npc = _data.AnyNpc(m.Id);   // 마을 NPC + 미션 맵 NPC(mission_npcs.csv — 11-30 사용자 캡처: 전투교장 제노바 10010 대화 중 피격, 예전엔 마을 NPC 만 봐서 「없는 NPC」로 거절)
                if (npc == null) { _log.LogWarning("대화 보호 거절: {Name} 없는 NPC {Npc}", p.Name, m.Id); return; }
                if (!NearNpc(p, npc))
                {
                    _log.LogWarning("대화 보호 거절(NPC 와 멂): {Name} 맵 {Map} ({X:0.0}, {Z:0.0}) → NPC {Npc} {NpcName} 맵 {NpcMap} ({NX:0.0}, {NZ:0.0})",
                        p.Name, p.Room.MapId, p.X, p.Z, npc.Id, npc.Name, npc.MapId, npc.X, npc.Z);
                    return;
                }
                p.TalkSafeNpc = npc.Id;
                p.TalkSafeUntil = now.AddSeconds(SafeStateRules.TalkMaxSeconds);
                _safePlayers.Add(p);
                _log.LogInformation("대화 보호 시작: {Name} NPC {Npc} {NpcName} (맵 {Map}) — 최대 {Sec}초 몬스터 상호작용 없음", p.Name, npc.Id, npc.Name, p.Room.MapId, SafeStateRules.TalkMaxSeconds);
                return;

            case SafeKind.Scene:
                if (!m.On) { EndSceneSafe(p, now, "장면 끝"); return; }
                if (p.Dead) { _log.LogWarning("장면 보호 거절: {Name} 쓰러짐 (장면 {Scene})", p.Name, m.Id); return; }
                if (m.Id == SafeStateRules.TutorialLockId)
                {
                    // 튜토리얼 입력 잠금 (원작 줄 「4 0」): 튜토리얼 방 안에서만, 계기 수는 안 씀
                    if (!IsTutorialRoom(p.Room)) { _log.LogWarning("연출 보호 거절: {Name} 튜토리얼 잠금 알림인데 튜토리얼 방이 아님 (맵 {Map})", p.Name, p.Room.MapId); return; }
                }
                else
                {
                    bool window = now < p.SceneGrantUntil || now < p.SceneChainUntil || now < p.SceneSafeUntil;
                    if (!window || p.SceneGrantLeft <= 0)
                    {
                        _log.LogWarning("장면 보호 거절(서버 장면 계기 없음): {Name} {What} 맵 {Map} — 계기 창 {Window} · 남은 수 {Left}", p.Name, SafeWhat(m.Id), p.Room.MapId, window, p.SceneGrantLeft);
                        return;
                    }
                    p.SceneGrantLeft--;
                }
                var sec = SafeStateRules.SceneSeconds(m.Seconds);
                p.SceneSafeId = m.Id;
                p.SceneSafeUntil = now.AddSeconds(sec);
                p.SceneChainUntil = DateTime.MinValue;
                _safePlayers.Add(p);
                _log.LogInformation("장면 보호 시작: {Name} {What} (맵 {Map}) — 최대 {Sec:F1}초 몬스터 상호작용 없음", p.Name, SafeWhat(m.Id), p.Room.MapId, sec);
                return;

            default:
                _log.LogWarning("보호 알림 거절: {Name} 모르는 종류 {Kind}", p.Name, (int)m.Kind);
                return;
        }
    }

    static string SafeWhat(int id) => id switch
    {
        SafeStateRules.EvolveSceneId => "요괴병기 진화 장면",
        SafeStateRules.TutorialLockId => "튜토리얼 입력 잠금",
        SafeStateRules.InvestigateId => "퀘스트 조사",
        0 => "장면 잠금(맵 입장 대기 · 조사 성공 카메라 · 장면 시작 페이드)",
        _ => $"이벤트 장면 es{id}",
    };

    /// <summary>
    /// 퀘스트 조사(D 조사한다 — 원작 「조사중」 동안 그 자리에 있어야 함, 입력 잠금): 서버가 시작 · 끝을 아니까 클라 알림 없이 서버가 직접 보호.
    /// 상한 = 조사 시간 + 여유. 끝(성공 · 움직여 실패)에서 SafeInvestigateEnd
    /// </summary>
    void SafeInvestigateStart(Player p, int ms) =>
        SafeServerStart(p, SafeStateRules.InvestigateId, ms / 1000f + SafeStateRules.SceneSlackSeconds);

    void SafeInvestigateEnd(Player p) => SafeServerEnd(p, SafeStateRules.InvestigateId, "조사 끝");

    /// <summary>서버가 판정 순간에 직접 켜는 보호 (조사 · 요괴병기 진화) — 클라 알림을 기다리는 틈이 없게</summary>
    void SafeServerStart(Player p, int id, float seconds)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds);
        if (until <= p.SceneSafeUntil) return;
        p.SceneSafeId = id;
        p.SceneSafeUntil = until;
        _safePlayers.Add(p);
        _log.LogInformation("장면 보호 시작: {Name} {What} (맵 {Map}, 서버 판정) — 최대 {Sec:F1}초 몬스터 상호작용 없음", p.Name, SafeWhat(id), p.Room?.MapId, seconds);
    }

    void SafeServerEnd(Player p, int id, string reason)
    {
        if (p.SceneSafeId != id || p.SceneSafeUntil == DateTime.MinValue) return;
        p.SceneSafeUntil = DateTime.MinValue;
        _log.LogInformation("장면 보호 끝: {Name} {What} — {Reason}", p.Name, SafeWhat(id), reason);
    }

    /// <summary>
    /// 휴대폰 퀘스트 전화 보호 (2026-11-30 사용자 캡처 — 지하수로에서 「무엇이 다른 거지」 전화 창이 뜬 채 몬스터에게 맞음).
    /// 전화는 서버가 거는 것(S2C_QuestPhoneCall)이라 클라 알림 없이 서버가 바로 켬. 원작은 전화 창 동안 보호 없음 → 사용자 지정 개선.
    /// 풀림: 그 퀘스트 수락 · 내 공격/스킬 요청(창을 닫고 싸우는 것으로 봄) · 맵 이동 · 끊김 · 상한 PhoneSafeSeconds.
    /// </summary>
    const double PhoneSafeSeconds = 30;

    void BeginPhoneSafe(Player p, int questId)
    {
        p.PhoneSafeUntil = DateTime.UtcNow.AddSeconds(PhoneSafeSeconds);
        p.PhoneSafeQuest = questId;
        _safePlayers.Add(p);
        _log.LogInformation("전화 보호 시작: {Name} 퀘스트 {Quest} — 최대 {Sec}초 몬스터 상호작용 없음", p.Name, questId, PhoneSafeSeconds);
    }

    void EndPhoneSafe(Player p, string reason)
    {
        if (p.PhoneSafeUntil == DateTime.MinValue) return;
        p.PhoneSafeUntil = DateTime.MinValue;
        _log.LogInformation("전화 보호 끝: {Name} 퀘스트 {Quest} — {Reason}", p.Name, p.PhoneSafeQuest, reason);
        p.PhoneSafeQuest = 0;
    }

    void EndTalkSafe(Player p, string reason)
    {
        if (p.TalkSafeUntil == DateTime.MinValue) return;
        p.TalkSafeUntil = DateTime.MinValue;
        _log.LogInformation("대화 보호 끝: {Name} NPC {Npc} — {Reason}", p.Name, p.TalkSafeNpc, reason);
        p.TalkSafeNpc = 0;
    }

    void EndSceneSafe(Player p, DateTime now, string reason)
    {
        if (p.SceneSafeUntil == DateTime.MinValue) return;
        p.SceneSafeUntil = DateTime.MinValue;
        p.SceneChainUntil = now.AddSeconds(SafeStateRules.SceneChainSeconds);   // 줄 선 다음 장면
        _log.LogInformation("장면 보호 끝: {Name} 장면 {Scene} — {Reason}", p.Name, p.SceneSafeId, reason);
    }

    /// <summary>방을 떠남(맵 이동 · 끊김 — RemoveFromRoom): 보호 모두 풂</summary>
    void SafeOnLeaveRoom(Player p)
    {
        if (!_safePlayers.Remove(p)) return;
        EndTalkSafe(p, "맵 이동 · 접속 끊김");
        EndPhoneSafe(p, "맵 이동 · 접속 끊김");
        if (p.SceneSafeUntil != DateTime.MinValue) { p.SceneSafeUntil = DateTime.MinValue; _log.LogInformation("장면 보호 끝: {Name} 장면 {Scene} — 맵 이동 · 접속 끊김", p.Name, p.SceneSafeId); }
        p.SceneChainUntil = DateTime.MinValue;
    }

    /// <summary>RunTick 1초마다: 상한 넘음 · NPC 에게서 멀어짐 · 끊김 확인</summary>
    void SafeTick(DateTime now)
    {
        if (_safePlayers.Count == 0) return;
        foreach (var p in _safePlayers.ToList())
        {
            if (!_players.TryGetValue(p.CharId, out var cur) || cur != p) { _safePlayers.Remove(p); continue; }
            if (p.TalkSafeUntil != DateTime.MinValue)
            {
                if (now >= p.TalkSafeUntil) { _log.LogWarning("대화 보호 끝: {Name} NPC {Npc} — 상한 {Sec}초가 지남 (창은 열려 있어도 몬스터 상호작용 다시 생김)", p.Name, p.TalkSafeNpc, SafeStateRules.TalkMaxSeconds); p.TalkSafeUntil = DateTime.MinValue; p.TalkSafeNpc = 0; }
                else if (_data.AnyNpc(p.TalkSafeNpc) is not { } npc || !NearNpc(p, npc)) EndTalkSafe(p, "NPC 에게서 멀어짐");
            }
            if (p.SceneSafeUntil != DateTime.MinValue && now >= p.SceneSafeUntil)
            {
                _log.LogWarning("장면 보호 끝: {Name} 장면 {Scene} — 상한이 지남 (장면 끝 알림 없음)", p.Name, p.SceneSafeId);
                p.SceneSafeUntil = DateTime.MinValue;
            }
            if (p.PhoneSafeUntil != DateTime.MinValue && now >= p.PhoneSafeUntil) EndPhoneSafe(p, $"상한 {PhoneSafeSeconds}초가 지남");
            if (p.TalkSafeUntil == DateTime.MinValue && p.SceneSafeUntil == DateTime.MinValue && p.PhoneSafeUntil == DateTime.MinValue) _safePlayers.Remove(p);
        }
    }
}
