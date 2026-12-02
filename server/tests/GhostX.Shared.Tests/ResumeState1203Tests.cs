using GhostX.Shared.Rules;

namespace GhostX.Shared.Tests;

/// <summary>
/// 배포 안내 알림 · 10초 종료 · 접속 이어하기 (사용자 요청 2026-12-03) — Shared ResumeStateRules · ServerOpsNotice · ResumeStateCodec.
/// 게임 서버 쪽(찍기 · 다시 세우기)은 서버 테스트를 만들지 않는 규칙이라 여기선 저장 모양 왕복과 시간 계산만.
/// </summary>
public class ResumeState1203Tests
{
    static ResumeState Sample(DateTime now)
    {
        var rooms = new List<ResumeRoom>
        {
            new()
            {
                MapId = 60133, Cleared = false,
                Monsters =
                {
                    new() { MonsterId = 1001, SpawnIndex = 2, X = 1.5f, Z = -3.25f, HomeX = 1f, HomeZ = -3f, Dir = 90, Hp = 40, MaxHp = 120 },
                    new() { MonsterId = 1002, SpawnIndex = 3, Dead = true, Hp = 0, MaxHp = 80, RespawnMs = 12_500 },
                    new() { MonsterId = 1003, SpawnIndex = 4, Dead = true, Hp = 0, MaxHp = 80, RespawnMs = ResumeStateRules.None },
                },
                Drops = { new() { ItemId = 100010001, Count = 2, X = 3, Z = 4, SourceMonsterId = 1001, Owners = { 7, 8 }, OwnMs = 5000, ExpireMs = 55000 } },
            },
            new() { MapId = 60110, Cleared = true },
        };
        return new ResumeState
        {
            CharId = 7, SavedAtUtc = now, ServerVersion = "protocol 39 · data abc", Reason = "배포 종료",
            GateTickets = { 701 },
            QuestTimers = { new() { QuestId = 122, RemainMs = 95_000 } },
            ArmBuffs = new ResumeArmBuffs { CritMs = 3000, CritPct = 12.5f, WallMs = 800, ReadyAt = { new() { SkillId = 5001, RemainMs = 4000 } } },
            Mission = new ResumeMission
            {
                RunKey = "k1", MissionId = 6, ElapsedMs = 431_250, PartySize = 2, MapId = 60110, X = 10, Z = -2, Dir = 180,
                Rooms = rooms,
                Stats = { new() { CharId = 7, Kills = 31, BossKills = 1, Deaths = 1, Combo = 4, MaxCombo = 27 }, new() { CharId = 8, Kills = 12 } },
                BossKills = { 1003 },
                Replay = new ResumeReplay { Used = { 0, 2 }, Kills = { new() { MapId = 60133, MonsterId = 1001, Count = 5 } }, VisitNoticed = { 1 }, GroupNoticed = { new() { Route = 2, Group = 0 } } },
            },
        };
    }

    [Fact]
    public void JSON_왕복_미션_진행_전부_그대로()
    {
        var now = new DateTime(2026, 12, 3, 5, 0, 0, DateTimeKind.Utc);
        var json = ResumeStateCodec.Serialize(Sample(now));
        var back = ResumeStateCodec.Deserialize(json, out var why);
        Assert.NotNull(back);
        Assert.Equal("", why);
        Assert.Equal(json, ResumeStateCodec.Serialize(back!));   // 다시 써도 같은 문자열 = 빠진 칸 없음
        Assert.Equal(now, back!.SavedAtUtc.ToUniversalTime());
        var m = back.Mission!;
        Assert.Equal(6, m.MissionId);
        Assert.Equal(431_250, m.ElapsedMs);
        Assert.Equal(2, m.Rooms.Count);
        Assert.True(m.Rooms[1].Cleared);
        Assert.Equal(3, m.Rooms[0].Monsters.Count);
        Assert.Equal(12_500, m.Rooms[0].Monsters[1].RespawnMs);
        Assert.Equal(ResumeStateRules.None, m.Rooms[0].Monsters[2].RespawnMs);
        Assert.Equal(new long[] { 7, 8 }, m.Rooms[0].Drops[0].Owners);
        Assert.Equal(27, m.Stats[0].MaxCombo);
        Assert.Equal(new[] { 1003 }, m.BossKills);
        Assert.Equal(5, m.Replay!.Kills[0].Count);
        Assert.Equal(95_000, back.QuestTimers[0].RemainMs);
        Assert.Equal(12.5f, back.ArmBuffs!.CritPct);
        Assert.Equal(new[] { 701 }, back.GateTickets);
    }

    [Fact]
    public void 모양_번호가_다르거나_JSON_이_깨지면_버림()
    {
        var s = Sample(DateTime.UtcNow);
        s.Format = ResumeStateRules.Format + 1;
        Assert.Null(ResumeStateCodec.Deserialize(ResumeStateCodec.Serialize(s), out var why));
        Assert.Contains("모양 번호", why);
        Assert.Null(ResumeStateCodec.Deserialize("{\"Format\":", out why));
        Assert.Contains("JSON", why);
    }

    [Fact]
    public void 남은_시간은_꺼진_시간을_빼고_복원_시각부터()
    {
        var saved = new DateTime(2026, 12, 3, 5, 0, 0, DateTimeKind.Utc);
        var deadline = saved.AddSeconds(95);
        long remain = ResumeStateRules.Remain(deadline, saved);
        Assert.Equal(95_000, remain);
        // 서버가 7분 꺼졌다가 다시 접속 → 마감 = 접속 시각 + 95초 (7분이 빠짐)
        var join = saved.AddMinutes(7);
        Assert.Equal(join.AddSeconds(95), ResumeStateRules.Restore(remain, join, DateTime.MinValue));
        // 이미 지난 것은 0, 끝없음 · 없음은 None → fallback
        Assert.Equal(0, ResumeStateRules.Remain(saved.AddSeconds(-1), saved));
        Assert.Equal(ResumeStateRules.None, ResumeStateRules.Remain(DateTime.MaxValue, saved));
        Assert.Equal(ResumeStateRules.None, ResumeStateRules.Remain(DateTime.MinValue, saved));
        Assert.Equal(DateTime.MaxValue, ResumeStateRules.Restore(ResumeStateRules.None, join, DateTime.MaxValue));
    }

    [Fact]
    public void 이십사시간_넘은_상태는_버림()
    {
        var saved = new DateTime(2026, 12, 3, 5, 0, 0, DateTimeKind.Utc);
        Assert.False(ResumeStateRules.Expired(saved, saved.AddHours(23.9)));
        Assert.True(ResumeStateRules.Expired(saved, saved.AddHours(24.1)));
        Assert.True(ResumeStateRules.Expired(saved, saved.AddMinutes(-10)));   // 미래 시각(시계 이상)
    }

    [Fact]
    public void 배포_안내_머리_붙이고_떼기_오래된_명령()
    {
        var t = ServerOpsNotice.Wrap(ServerOpsNotice.ShutdownText);
        Assert.True(ServerOpsNotice.Is(t));
        Assert.Equal("잠시 후 서버 배포로 인해 10초 뒤 강제 종료됩니다.", ServerOpsNotice.Strip(t));
        Assert.False(ServerOpsNotice.Is("관리자가 삼각김밥 1개를 지급했습니다."));
        Assert.Equal(10, ServerOpsNotice.ShutdownDelaySeconds);
        Assert.False(ServerOpsNotice.Stale(1000, 1030));
        Assert.True(ServerOpsNotice.Stale(1000, 1000 + ServerOpsNotice.StaleSeconds + 1));
        Assert.True(ServerOpsNotice.Stale(0, 1000));
    }
}
