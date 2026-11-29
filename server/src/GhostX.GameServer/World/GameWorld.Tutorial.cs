using Dapper;
using GhostX.Shared.Data;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using Microsoft.Extensions.Logging;

namespace GhostX.GameServer.World;

/// <summary>
/// 튜토리얼 · 시작 스토리 (새 캐릭터 첫 접속, C1 2026-11-29). 근거 01.Rebuild/00.설계/11-튜토리얼_시작_스토리.md
/// - 새 캐릭터는 API 가 시작 맵 11 로 만든다 → 접속하면 혼자 쓰는 튜토리얼 인스턴스 방(maps.csv kind dungeon, 미션 아님).
///   위치는 저장하지 않으므로(인스턴스) 튜토리얼 중 끊기면 다시 11 처음부터 (원작은 클라 혼자 — 추정).
/// - 출구 = 원작 rangelist(11:2014→14 · 11:2012→12 · 12:2013→13 · 14:1127→11) + 원작 스크립트 단계 검사 (TutorialRules.ExitBlocked).
/// - 맵 12 = 몬스터 62 × 20 (원작 0x56f811 식, 다시 안 나옴) · 경험치 · 드롭 · BP 없음(원작 클라 몬스터) · 튜토리얼에서 HP 1 아래로 안 내려감 (추정).
/// - 통제구역 고르기 = 생성 때 받은 시작 요괴병기를 고른 것으로 바꿈 (아이템 행 item_id, 진화와 같은 방식) — item_log reason 80.
/// - 끝(C2S_TutorialFinish, 옥상 끝 es5 뒤) = 저장 맵을 기본 마을 입장 위치로 + 미션 1 인스턴스 시작 방으로.
/// </summary>
public sealed partial class GameWorld
{
    const int LogTutorialChoose = 80;

    static bool IsTutorialRoom(Room? r) => r != null && r.IsInstance && TutorialRules.IsTutorialMap(r.MapId);

    /// <summary>OnJoin: 저장 맵이 튜토리얼 맵이면 새 튜토리얼 방(늘 11 부터)을 만들어 돌려줌. 아니면 null (기존 캐릭터 영향 없음)</summary>
    Room? TutorialJoinRoom(CharacterInfo c)
    {
        if (!TutorialRules.IsTutorialMap(c.MapId)) return null;
        var room = NewTutorialRoom(TutorialRules.StartMap);
        if (room == null) return null;   // 맵 자료 없음 → OnJoin 이 기본 마을로 (Error 는 NewTutorialRoom 이 남김)
        c.MapId = room.MapId; c.PosX = room.Map.SpawnX; c.PosZ = room.Map.SpawnZ; c.Dir = (short)room.Map.Dir;
        _log.LogInformation("튜토리얼 시작: {Name} (캐릭터 {Char}) → 맵 {Map} 인스턴스 {Id}", c.Name, c.CharId, room.MapId, room.InstanceId);
        return room;
    }

    Room? NewTutorialRoom(int mapId)
    {
        if (!_data.Maps.TryGetValue(mapId, out var map) || map.Kind != MapKind.Dungeon)
        {
            _log.LogError("튜토리얼 맵 {Map} 이 data/maps.csv 에 dungeon 행으로 없음 — 튜토리얼을 열 수 없음", mapId);
            return null;
        }
        var room = new Room(map, ++_nextInstanceId);
        _instances[room.InstanceId] = room;
        if (mapId == TutorialRules.Hall2) SpawnTutorialMonsters(room);
        return room;
    }

    /// <summary>원작 0x56f811: 몬스터 62 를 20마리, x = rand()%30+30 · z = rand()%6−3 (원작 좌표) · 방향 rand()%8. 다시 안 나옴</summary>
    void SpawnTutorialMonsters(Room room)
    {
        if (!_data.Monsters.TryGetValue(TutorialRules.MonsterId, out var look))
        {
            _log.LogError("튜토리얼 몬스터 {Mob} 이 monsters.csv 에 없음 — 맵 12 몬스터 없이 진행 (출구 2013 은 바로 열림)", TutorialRules.MonsterId);
            return;
        }
        var def = TutorialMonsterDef(look);
        for (int i = 0; i < TutorialRules.MonsterCount; i++)
        {
            var (x, z, dir) = TutorialRules.MonsterSpot(room.Rng);
            var sp = new SpawnDef { Id = 0, MapId = room.MapId, MonsterId = def.Id, Count = 1, X = x, Z = z, Radius = 0, Respawn = 0 };
            room.AddMonster(new Monster(def, sp, room, x, z, def.Hp) { Dir = dir });
        }
    }

    /// <summary>
    /// 튜토리얼 몬스터 정의 (QA #20): 모습 · 이름 · 공격 동작(모델) = 원작 62 그대로, HP = 원작 10(0x56f820),
    /// 레벨 · 공격 · 방어 · 공격 간격 = Lv1 몬스터(TutorialRules.MonsterStatRef — 추정). 경험치 · 돈 · BP · 드롭 없음(원작 클라 몬스터 — 보상 처리도 튜토리얼 방은 건너뜀)
    /// </summary>
    MonsterDef TutorialMonsterDef(MonsterDef look)
    {
        if (!_data.Monsters.TryGetValue(TutorialRules.MonsterStatRef, out var lv1))
        {
            _log.LogError("튜토리얼 몬스터 능력치 기준 {Ref} 이 monsters.csv 에 없음 — 공격 · 방어는 {Mob} 값 그대로 (레벨 · HP 만 튜토리얼 값)", TutorialRules.MonsterStatRef, look.Id);
            lv1 = look;
        }
        return new MonsterDef
        {
            Id = look.Id, Name = look.Name, Model = look.Model, Size = look.Size, Origin = look.Origin, OrigId = look.OrigId, Phase = look.Phase,
            Level = TutorialRules.MonsterLevel, Hp = TutorialRules.MonsterHp,
            Atk = lv1.Atk, Def = lv1.Def, AttackInterval = lv1.AttackInterval,
            AttackRange = look.AttackRange, AggroRange = look.AggroRange, MoveSpeed = look.MoveSpeed,
            Exp = 0, GoldMin = 0, GoldMax = 0, BpMin = 0, BpMax = 0, Respawn = 0, Boss = false, SkillId = 0,
        };
    }

    static int AliveMonsters(Room r) => r.Monsters.Count(m => m.AiPhase != Monster.Phase.Dead);

    /// <summary>OnUseExit 첫머리: 튜토리얼 방이면 여기서 처리하고 true</summary>
    bool OnTutorialExit(Player p, int code)
    {
        if (!IsTutorialRoom(p.Room)) return false;
        void Notice(string text) => p.Session.Send(new S2C_SystemNotice { Text = text });
        if (p.Dead || !p.Ready) return true;
        if (!_walk.TryGetValue(p.Room.MapId, out var area)) { _log.LogError("튜토리얼 맵 {Map} 이동 판정(walk json) 없음", p.Room.MapId); return true; }
        var exit = area.ExitNear(p.X, p.Z, ExitSlack);
        if (exit == null || exit.Code != code) { Notice("출구에서 너무 멀리 있습니다."); return true; }
        bool chosen = TutorialRules.HasChosen(p.WeaponItemId);
        var why = TutorialRules.ExitBlocked(p.Room.MapId, code, chosen, AliveMonsters(p.Room));
        if (why != null)
        {
            _log.LogInformation("튜토리얼 출구 거절: {Name} 맵 {Map} 출구 {Code} — {Why}", p.Name, p.Room.MapId, code, why);
            return true;   // 원작은 단계가 안 되면 D 안내 자체가 안 뜸 (클라도 같은 판정으로 안내를 숨김)
        }
        int to = TutorialRules.ExitTarget(p.Room.MapId, code);
        var target = NewTutorialRoom(to);
        if (target == null) { Notice("아직 갈 수 없는 곳입니다."); return true; }
        float x = target.Map.SpawnX, z = target.Map.SpawnZ;
        if (TutorialRules.ArrivalOverride(p.Room.MapId, to, out var ax, out var az)) { x = ax; z = az; }
        _log.LogInformation("튜토리얼 이동: {Name} 맵 {From} → {To} (출구 {Code})", p.Name, p.Room.MapId, to, code);
        MovePlayerTo(p, target, x, z, (short)target.Map.Dir);
        return true;
    }

    /// <summary>OnMessage 첫머리: 튜토리얼 메시지면 처리하고 true</summary>
    bool OnTutorialMessage(Player p, object msg)
    {
        switch (msg)
        {
            case C2S_TutorialChoose ch: OnTutorialChoose(p, ch.Index); return true;
            case C2S_TutorialFinish: OnTutorialFinish(p); return true;
            default: return false;
        }
    }

    void TutorialResultTo(Player p, TutorialResultCode code, string message, int arm = 0)
    {
        if (code != TutorialResultCode.Ok) _log.LogInformation("튜토리얼 고르기 거절: {Name} — {Msg}", p.Name, message);
        p.Session.Send(new S2C_TutorialResult { Code = code, Message = message, ArmItemId = arm });
    }

    /// <summary>통제구역 요괴병기 고르기 (원작 0x573a70 상태 0x1b~0x1d · 한국판 es2 배우 10002 · 30001 · 50001)</summary>
    void OnTutorialChoose(Player p, byte index)
    {
        if (!IsTutorialRoom(p.Room) || p.Room.MapId != TutorialRules.Control) { TutorialResultTo(p, TutorialResultCode.NotHere, "통제구역에서만 고를 수 있습니다."); return; }
        if (index >= TutorialRules.ChoiceWeapons.Length) { TutorialResultTo(p, TutorialResultCode.NotHere, "없는 요괴병기입니다."); return; }
        if (TutorialRules.HasChosen(p.WeaponItemId)) { TutorialResultTo(p, TutorialResultCode.Already, "이미 요괴병기를 골랐습니다."); return; }
        var pos = TutorialRules.ChoicePos[index];
        if (Dist(p.X, p.Z, pos[0], pos[2]) > TutorialRules.ChooseRange + TutorialRules.ChooseSlack) { TutorialResultTo(p, TutorialResultCode.Far, "조금 더 가까이 가세요."); return; }
        if (p.InvBusy) { TutorialResultTo(p, TutorialResultCode.Busy, "잠시 후 다시 시도해 주세요."); return; }
        var w = p.EquippedAt(BagPlanner.EquipWeapon);
        if (w == null)
        {
            _log.LogError("튜토리얼 고르기: {Name} 에게 장착 요괴병기가 없음 (생성 지급 start_weapon 이 빠졌나?)", p.Name);
            TutorialResultTo(p, TutorialResultCode.NoWeapon, "장착한 요괴병기가 없습니다.");
            return;
        }
        int to = TutorialRules.ChoiceWeapons[index];
        if (!_data.Items.ContainsKey(to)) { _log.LogError("튜토리얼 고르기: 요괴병기 {Item} 이 items.csv 에 없음", to); TutorialResultTo(p, TutorialResultCode.DbError, "요괴병기 자료가 없습니다."); return; }
        long uid = w.Uid, charId = p.CharId; int from = w.ItemId;
        p.InvBusy = true;
        RunDb(p, "튜토리얼 요괴병기 고르기", async (c, tx) =>
        {
            int n = await c.ExecuteAsync("UPDATE character_item SET item_id = @to, arm_level = 0, arm_exp = 0, arm_skills = NULL WHERE item_uid = @uid AND char_id = @charId AND item_id = @from",
                new { to, uid, charId, from }, tx);
            if (n != 1) throw new InvalidOperationException($"고를 요괴병기 행 없음 ({uid})");
            await InsertLog(c, tx, charId, uid, from, -1, LogTutorialChoose, null);
            await InsertLog(c, tx, charId, uid, to, 1, LogTutorialChoose, null);
            return null;
        },
        (ok, _) =>
        {
            p.InvBusy = false;
            if (!ok) { TutorialResultTo(p, TutorialResultCode.DbError, "저장에 실패했습니다."); return; }
            if (!p.Items.TryGetValue(uid, out var item)) { _log.LogError("튜토리얼 고르기: DB 는 바뀌었는데 메모리에 아이템 {Uid} 없음", uid); return; }
            item.ItemId = to; item.ArmLevel = 0; item.ArmExp = 0; item.ArmSkills = Array.Empty<int>();
            _log.LogInformation("튜토리얼 요괴병기 고르기: {Name} {From} → {To}", p.Name, from, to);
            var delta = new S2C_InventoryDelta { Reason = InventoryReason.Equip };
            delta.Changed.Add(item.ToInfo());
            AfterEquipmentChange(p, delta);   // 스탯 · 계열 · 외형(EquipChanged)
            TutorialResultTo(p, TutorialResultCode.Ok, "", to);
        });
    }

    /// <summary>옥상 끝 장면 es5 뒤 → 튜토리얼 끝: 저장 맵 = 기본 마을 입장 위치 (끊겨도 다시 튜토리얼 안 함) → 미션 1 시작 방</summary>
    void OnTutorialFinish(Player p)
    {
        if (!IsTutorialRoom(p.Room) || p.Room.MapId != TutorialRules.Roof) { _log.LogWarning("튜토리얼 끝 요청 무시: {Name} 맵 {Map} (옥상 아님)", p.Name, p.Room.MapId); return; }
        if (p.X > TutorialRules.RoofEndX + TutorialRules.RoofEndSlack) { _log.LogWarning("튜토리얼 끝 요청 무시: {Name} 옥상 끝에 안 닿음 (x {X:0.0})", p.Name, p.X); return; }
        var town = DefaultTown();
        // 위치 저장 (인스턴스라 SaveCharacter 는 위치를 빼므로 직접): 기본 마을 입장 위치
        var snap = p.Snapshot(true);
        _save.Enqueue(new SaveWorker.CharacterSave(p.CharId, true, town.MapId, town.Map.SpawnX, town.Map.SpawnZ, (short)town.Map.Dir,
            0, snap.Level, snap.Exp, snap.Hp, snap.Mp, snap.Gold, snap.Bp));
        _log.LogInformation("튜토리얼 끝: {Name} — 저장 맵 {Town} · 미션 {Mission} 로", p.Name, town.MapId, TutorialRules.NextMission);

        if (_data.Missions.TryGetValue(TutorialRules.NextMission, out var m) && MissionEntryMap(m) is var entry and > 0
            && _data.Maps.TryGetValue(entry, out var map) && map.Kind == MapKind.Dungeon)
        {
            var room = new Room(map, ++_nextInstanceId);
            _instances[room.InstanceId] = room;
            SpawnMonsters(room, 1);
            DungeonResult(p, DungeonResultCode.Ok, "미션에 입장합니다.", map.Id, room.InstanceId);
            MovePlayerTo(p, room, map.SpawnX, map.SpawnZ, (short)map.Dir);
            OnMissionInstanceCreated(room, new List<Player> { p });
            return;
        }
        // 미션 1 시작 방이 아직 조립 안 됨 → 기지(121, 없으면 기본 마을)로 — 원작과 다름 (Error)
        var baseRoom = _rooms.TryGetValue(121, out var b) ? b : town;
        _log.LogError("튜토리얼 끝: 미션 {Mission} 시작 방이 아직 조립되지 않음(data/maps.csv) → 맵 {Map} 으로 보냄 (원작과 다름)", TutorialRules.NextMission, baseRoom.MapId);
        MovePlayerTo(p, baseRoom, baseRoom.Map.SpawnX, baseRoom.Map.SpawnZ, (short)baseRoom.Map.Dir);
    }

    /// <summary>튜토리얼에서는 HP 가 1 아래로 안 내려감 (원작 튜토리얼 몬스터는 클라 혼자라 서버 HP 를 못 줄임 — 추정). MonsterHit 이 부름</summary>
    static HitResult TutorialClampHit(Player p, HitResult hit) =>
        IsTutorialRoom(p.Room) && hit.Damage >= p.Hp ? new HitResult(Math.Max(0, p.Hp - 1), hit.Crit) : hit;
}
