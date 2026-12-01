using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using Microsoft.Extensions.Logging;
using MySqlConnector;

namespace GhostX.GameServer.World;

/// <summary>
/// 얻은 요괴병기 도감 자동 등록 (이슈 #9 · 런처 피드백 #51 — **사용자 지정 2026-12-02, 원작 근거 없음**: 원작 자료로 확인된 도감 등록은 GX-Seed 뿐,
/// 18-요괴병기_메뉴.md §도감). 요괴병기 아이템이 캐릭터에게 들어오는 **모든 길**에서 character_arm_dogam 에 INSERT IGNORE.
///
/// 붙인 곳 = 아이템 지급 공통 지점 하나: 모든 지급은 같은 트랜잭션에서 item_log 에 +개수 줄을 남김(InsertLog, delta &gt; 0) → 거기서
/// 그 아이템이 요괴병기(items.csv type weapon)면 등록. 그래서 진화(10) · 합성(12) · 큐브 연성(7) · 드롭 줍기(1) · 관리자 지급(4) · 상점(5) ·
/// 거래(6) · 쪽지(41) · 마켓(43 · 44) · 교환(60) · 퀘스트 보상(70) · 미션 보상 · 튜토리얼 고르기 · 환원 보상 등 경로를 하나씩 고치지 않아도 빠짐 없음.
/// 생성(11)은 이미 등록된 것만 가능해 IGNORE 로 0줄.
///
/// 트랜잭션이 커밋된 뒤(로직 스레드) 메모리 도감 · 칭호 「N레벨에 요괴병기 M개 등록」(OnDogamRegistered) · 클라 S2C_ArmDogamAdded 를 한 번에 처리.
/// 문맥(어느 트랜잭션에서 새로 등록됐는지)은 RunDb · 운영 명령 Finish 가 AsyncLocal 로 넘김 — 그 밖의 DB 작업에서 +지급 로그를 쓰면 예외(롤백)로 알림.
/// </summary>
public sealed partial class GameWorld
{
    /// <summary>한 DB 작업(트랜잭션) 안에서 새로 도감에 들어간 요괴병기</summary>
    sealed class ArmDogamTx
    {
        public Func<int, bool> IsArm = _ => false;
        public readonly List<(long CharId, int Weapon)> Added = new();
    }

    static readonly AsyncLocal<ArmDogamTx?> s_armDogamTx = new();

    ArmDogamTx NewArmDogamTx() => new() { IsArm = id => _data.Items.TryGetValue(id, out var d) && d.Type == ItemType.Weapon };

    /// <summary>DB 작업을 감싸 그 안의 InsertLog(+지급)가 도감 등록 문맥을 보게 함 (RunDb · Finish)</summary>
    static Func<MySqlConnection, MySqlTransaction, Task<T>> WithArmDogam<T>(Func<MySqlConnection, MySqlTransaction, Task<T>> work, ArmDogamTx ctx) =>
        async (c, tx) =>
        {
            ctx.Added.Clear();
            s_armDogamTx.Value = ctx;
            try { return await work(c, tx); }
            finally { s_armDogamTx.Value = null; }
        };

    /// <summary>
    /// item_log +지급 줄을 쓸 때(InsertLog) 같은 트랜잭션에서 부름: 요괴병기면 도감에 INSERT IGNORE, 새로 들어갔으면 문맥에 적음.
    /// 문맥이 없으면 = RunDb/Finish 를 거치지 않은 지급 → 메모리 · 칭호 · 클라 반영이 빠지므로 예외로 막음 (몰래 넘어가지 않음)
    /// </summary>
    static async Task ArmDogamOnGain(MySqlConnection c, MySqlTransaction tx, long charId, int itemId)
    {
        var ctx = s_armDogamTx.Value
            ?? throw new InvalidOperationException($"요괴병기 도감 자동 등록 문맥 없음 — 아이템 지급 DB 작업은 RunDb 또는 운영 명령 Finish 로만 (캐릭터 {charId} 아이템 {itemId})");
        if (!ctx.IsArm(itemId)) return;
        int n = await c.ExecuteAsync("INSERT IGNORE INTO character_arm_dogam (char_id, weapon_id) VALUES (@charId, @itemId)", new { charId, itemId }, tx);
        if (n > 0) ctx.Added.Add((charId, itemId));
    }

    /// <summary>커밋 뒤 (로직 스레드): 메모리 도감 · 등록 수 칭호 · 클라 알림. 거래처럼 상대 캐릭터 몫도 같이 (접속 중일 때만 — 아니면 다음 접속 때 DB 에서 읽음)</summary>
    void AfterArmDogamRegistered(ArmDogamTx ctx)
    {
        if (ctx.Added.Count == 0) return;
        foreach (var g in ctx.Added.GroupBy(a => a.CharId))
        {
            var weapons = g.Select(a => a.Weapon).Distinct().ToList();
            if (!_players.TryGetValue(g.Key, out var p))
            {
                _log.LogInformation("요괴병기 도감 자동 등록: 캐릭터 {Char} (접속 중 아님) → {Weapons}", g.Key, string.Join(",", weapons));
                continue;
            }
            if (_armInfo.TryGetValue(p.CharId, out var info)) foreach (var w in weapons) info.Dogam.Add(w);
            foreach (var _ in weapons) OnDogamRegistered(p);   // 등록 수 +1 씩 · 칭호 "N레벨에 요괴병기 M개 등록" (GameWorld.Equip.cs)
            p.Session.Send(new S2C_ArmDogamAdded { Weapons = weapons });
            _log.LogInformation("요괴병기 도감 자동 등록: {Name} (캐릭터 {Char}) → {Weapons}", p.Name, p.CharId,
                string.Join(", ", weapons.Select(w => _data.Items.TryGetValue(w, out var d) ? $"{d.Name}({w})" : w.ToString())));
        }
    }
}
