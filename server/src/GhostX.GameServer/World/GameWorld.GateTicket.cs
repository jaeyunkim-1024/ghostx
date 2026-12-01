using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 입장권 문 — 비샤포(16) [입장] 「차원의 문을 여는 데는 많은 자원이 들지」 → 700 요계섬입구 → 701 요천교 (사용자 결정 2026-12-01: 유료 입장이니까 BP 로).
/// 근거 01.Rebuild/03.원작_동작_분석/04-포털_맵_표지.md §7-5 · 25-NPC_기능.md §4-8.
/// - 원작 확인: 한국판 interface/16.xml dlg_1 [입장](페이지 없음 = 기능 선택지) · route 700 → 701 flag 0(닫힌 문, 서버가 0x585110 으로 열어 줌 — 중국판 exe) ·
///   비샤포 [대화] 「쓰러지면 섬 밖의 이 곳으로 튕겨져 나올거다 … 다시 차원의 문을 열어야 해 … 자금도 … 소모」.
/// - 원작에 없는 것(**추정** · 리메이크 정함): 비용(운영값 yocheon.entry.bp, 기본 500 BP) · [입장] 패킷 · 확인/결과 문구 · 걸어 나가도 열림 유지 ·
///   열림 기록은 서버 메모리(캐릭터별 — 재접속은 유지, 서버 재시작 때 닫힘).
/// - [입장] 은 문을 열기만 함(순간이동 아님): 원작 700 → 701 이 flag 0 route 라 「열린 문으로 걸어 들어감」이 원작 엔진 흐름과 맞음.
/// - 닫힘: 문 너머 구역(701~704) 에서 쓰러져 후송되면 섬 밖 700 으로 튕기고 닫힘 (원작 대사). 부활 아이템으로 그 자리에서 일어나면 그대로.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>캐릭터 → 열린 입장권 문(도착 맵). 재접속에도 남음(서버 메모리)</summary>
    readonly Dictionary<long, HashSet<int>> _gateTickets = new();

    /// <summary>그 캐릭터에게 열린 입장권 문 (RouteGateRules.Open tickets)</summary>
    ICollection<int> GateTicketsOf(Player p) => _gateTickets.TryGetValue(p.CharId, out var s) ? s : Array.Empty<int>();

    void SendGateTickets(Player p) =>
        p.Session.Send(new S2C_GateTickets { Open = _gateTickets.TryGetValue(p.CharId, out var s) ? s.OrderBy(x => x).ToList() : new List<int>() });

    /// <summary>[입장] (C2S_GateTicket). Buy false = 비용 물음, true = BP 를 내고 문 열기. 같은 맵 · 거리 · 그 NPC 의 [입장] 선택지가 지금 레벨에 보임을 다시 확인</summary>
    void OnGateTicket(Player p, C2S_GateTicket m)
    {
        var gate = RouteGateRules.TicketOfNpc(m.NpcId);
        long cost = Settings.YocheonEntryBp;
        void R(sbyte code) => p.Session.Send(new S2C_GateTicketResult { Code = code, Buy = m.Buy, NpcId = m.NpcId, ToMap = gate?.To ?? 0, Cost = cost, Bp = p.Bp });
        if (gate == null) { R(NpcFnCode.NoFunction); return; }
        var chk = CheckNpcFn(p, m.NpcId, m.Code, "enter", out var npc);
        if (chk != NpcFnCode.Ok)
        {
            _log.LogInformation("[입장] 거절({Why}): {Name} (캐릭터 {Char}) NPC {Npc} 선택지 {Code}", GateTicketCodeText(chk), p.Name, p.CharId, m.NpcId, m.Code);
            R(chk); return;
        }
        if (_gateTickets.TryGetValue(p.CharId, out var open) && open.Contains(gate.To)) { R(S2C_GateTicketResult.AlreadyOpen); return; }   // 이미 열림 — BP 안 씀
        if (!m.Buy) { R(NpcFnCode.Ok); return; }   // 확인 창용 비용 물음
        if (p.Bp < cost)
        {
            _log.LogInformation("[입장] BP 부족: {Name} (캐릭터 {Char}) BP {Bp} < {Cost} — {From} → {To} 안 엶", p.Name, p.CharId, p.Bp, cost, gate.From, gate.To);
            R(S2C_GateTicketResult.NoBp); return;
        }
        if (cost == 0) { OpenGateTicket(p, gate, npc, 0); R(NpcFnCode.Ok); return; }
        // 메모리에서 먼저 뺌 (상점과 같음 — DB 실패면 되돌림)
        p.Bp -= cost;
        long bpLeft = p.Bp; var charId = p.CharId;
        p.InvBusy = true;
        RunDb(p, "gate_ticket", async (c, tx) =>
        {
            await c.ExecuteAsync("UPDATE `character` SET bp = @bpLeft WHERE char_id = @charId", new { bpLeft, charId }, tx);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok)
            {
                p.Bp += cost;
                _log.LogError("[입장] DB 실패: 캐릭터 {Char} NPC {Npc} — BP {Cost} 되돌림, 문 안 엶", charId, m.NpcId, cost);
                R(NpcFnCode.DbError); return;
            }
            p.Session.Send(new S2C_BpDelta { Delta = -cost, Bp = p.Bp });   // 음수라 클라 콤보 밑 「BP +」 알림 없음
            OpenGateTicket(p, gate, npc, cost);
            R(NpcFnCode.Ok);
        });
    }

    void OpenGateTicket(Player p, RouteGateRules.TicketGate gate, NpcDef npc, long cost)
    {
        if (!_gateTickets.TryGetValue(p.CharId, out var set)) _gateTickets[p.CharId] = set = new HashSet<int>();
        set.Add(gate.To);
        SendGateTickets(p);
        _log.LogInformation("[입장] 차원의 문 열림: {Name} (캐릭터 {Char}) NPC {Npc} {NpcName} · {From} → {To} · {Cost} BP (남은 BP {Bp})",
            p.Name, p.CharId, npc.Id, npc.Name, gate.From, gate.To, cost, p.Bp);
    }

    /// <summary>
    /// 후송될 곳: 입장권 문 너머 구역(요계섬 701~704) 이면 그 문 앞 맵(700 — 비샤포 「섬 밖의 이 곳으로 튕겨져 나올거다」), 아니면 기본 마을.
    /// closeTicket = 그 문을 다시 닫음 (「그러면 다시 차원의 문을 열어야 해」)
    /// </summary>
    Room EvacuationRoom(Player? p, int mapId, bool closeTicket)
    {
        var gate = RouteGateRules.TicketRegionOf(mapId);
        if (gate == null) return DefaultTown();
        if (closeTicket && p != null && _gateTickets.TryGetValue(p.CharId, out var set) && set.Remove(gate.To))
        {
            _log.LogInformation("[입장] 차원의 문 닫힘: {Name} (캐릭터 {Char}) 맵 {Map} 에서 쓰러져 섬 밖 {From} 으로 — 다시 [입장] 필요", p.Name, p.CharId, mapId, gate.From);
            if (set.Count == 0) _gateTickets.Remove(p.CharId);
        }
        if (_rooms.TryGetValue(gate.From, out var r)) return r;
        _log.LogError("[입장] 후송: 문 앞 맵 {From} 이 조립된 맵에 없음 — 기본 마을로", gate.From);
        return DefaultTown();
    }

    static string GateTicketCodeText(sbyte c) => c switch
    {
        NpcFnCode.TooFar => "NPC 에서 너무 멂",
        NpcFnCode.NoFunction => "그 NPC 에 [입장] 없음·레벨 밖",
        NpcFnCode.Busy => "다른 가방 작업 중",
        NpcFnCode.Dead => "쓰러진 상태",
        _ => $"코드 {c}",
    };
}
