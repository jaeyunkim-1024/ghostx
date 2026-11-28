using Dapper;
using GhostX.GameServer.World;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using MySqlConnector;

namespace GhostX.GameServer.Tests;

/// <summary>
/// 필드 맵 (maps.csv kind = field, C7 2026-11-29): 서버 상시 공유 룸에 spawns.csv 몬스터가 서 있고, 처치하면 다시 나옴.
/// data/maps.csv 에 아직 필드 행이 없을 수 있어(지역 작업자가 넣는 중) 이 테스트만 따로 서버를 띄우고 시작 전에 시험용 필드 맵 하나를 데이터에 넣는다.
/// </summary>
[Collection("game")]
public class FieldMapTests
{
    readonly GameServerFixture _f;
    public FieldMapTests(GameServerFixture f) => _f = f;

    const int FieldId = 999001;

    [DbFact]
    public async Task Field_map_has_shared_monsters_that_respawn_after_kill()
    {
        var (host, err) = GameServerApp.Build(Array.Empty<string>(), b => b.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:GhostX"] = GameServerFixture.TestDb,
            ["Jwt:Key"] = GameServerFixture.JwtKey,
            ["GameServer:Bind"] = "127.0.0.1",
            ["GameServer:Port"] = "0",
            ["GameServer:IdleTimeoutSeconds"] = "10",
            ["GameServer:MaxMessagesPerSecond"] = "50",
            ["Redis:ChatChannel"] = $"ghostx:test:chat:{Guid.NewGuid():N}",
            ["Logging:LogLevel:Default"] = "Warning",
        }));
        Assert.True(host != null, err);
        // 시작 전에 시험용 필드 맵 (미글 1001 한 마리, 원작 리스폰 대신 운영값 1초)
        var data = host!.Services.GetRequiredService<GameData>();
        var map = new MapDef { Id = FieldId, Name = "필드 시험", Kind = MapKind.Field, MaxPlayers = 50, SpawnX = 0, SpawnZ = 0 };
        map.Spawns.Add(new SpawnDef { Id = 9990001, MapId = FieldId, MonsterId = 1001, Count = 1, X = 0, Z = 1.5f, Radius = 0 });
        data.Maps[FieldId] = map;
        await host.StartAsync();
        try
        {
            var world = host.Services.GetRequiredService<GameWorld>();
            var port = await host.Services.GetRequiredService<GhostX.GameServer.Net.TcpGameServer>().Started.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1, await world.InvokeAsync(() => world.DebugFieldAlive(FieldId)));   // 아무도 없어도 상시 배치
            await world.InvokeAsync(() => world.Settings.Apply("respawn.1001", 1));

            var (acc, ch) = await _f.SeedAsync();
            await using (var db = new MySqlConnection(GameServerFixture.TestDb))
                await db.ExecuteAsync("UPDATE `character` SET map_id = @FieldId, pos_x = 0, pos_z = 0 WHERE char_id = @ch", new { FieldId, ch });
            await using var c = await TestClient.ConnectAsync(port);
            await c.SendAsync(new C2S_Hello { ProtocolVersion = GhostX.Shared.GxVersion.Protocol, DataVersion = data.Version });
            await c.ReceiveAsync<S2C_HelloAck>();
            await c.SendAsync(new C2S_Auth { Ticket = _f.Tokens.IssueTicket(acc, ch) });
            await c.ReceiveAsync<S2C_AuthResult>();
            var enter = await c.ReceiveUntilAsync<S2C_EnterMap>();
            Assert.Equal(FieldId, enter.MapId);
            var mob = Assert.Single(enter.Entities, e => e.Kind == EntityKind.Monster && e.MonsterId == 1001);
            await c.SendAsync(new C2S_MapReady { MapId = FieldId });
            await c.SendAsync(new C2S_SetArmed { Armed = true });

            // 처치 → 같은 id 로 다시 나옴 (살아 있음 · HP 가득)
            uint seq = 100; bool dead = false;
            for (int i = 0; i < 12 && !dead; i++)
            {
                await c.SendAsync(new C2S_UseSkill { Seq = seq++, SkillId = 3001, TargetId = mob.EntityId });
                var end = DateTime.UtcNow.AddMilliseconds(850);
                while (!dead && DateTime.UtcNow < end)
                {
                    object? m;
                    try { m = await c.ReceiveAsync(Math.Max(1, (int)(end - DateTime.UtcNow).TotalMilliseconds)); } catch (OperationCanceledException) { break; }
                    if (m is S2C_EntityDie d && d.EntityId == mob.EntityId) dead = true;
                }
            }
            Assert.True(dead, "필드 몬스터가 죽지 않음");
            var sp = await c.ReceiveUntilAsync<S2C_EntitySpawn>(s => s.Entity.EntityId == mob.EntityId, timeoutMs: 5000);
            Assert.False(sp.Entity.Dead);
            Assert.Equal(sp.Entity.MaxHp, sp.Entity.Hp);
        }
        finally
        {
            await host.StopAsync();
            host.Dispose();
        }
    }
}
