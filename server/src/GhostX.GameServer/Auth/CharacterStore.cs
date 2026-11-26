using Dapper;
using GhostX.Server.Core.Db;
using GhostX.Shared.Data;
using GhostX.Shared.Net;

namespace GhostX.GameServer.Auth;

/// <summary>게임 서버의 캐릭터 DB 읽기·접속 기록 (설계 06 §2-3: 접속 중 캐릭터 갱신은 게임 서버 소유)</summary>
public sealed class CharacterStore
{
    readonly GxDb _db;
    readonly GameData _data;

    public CharacterStore(GxDb db, GameData data) { _db = db; _data = data; }

    public sealed record Loaded(int AccountStatus, S2C_AuthResult Result);

    sealed class CharRow
    {
        public long CharId { get; set; }
        public string Name { get; set; } = "";
        public int Gender { get; set; }
        public int AppearanceId { get; set; }
        public int Level { get; set; }
        public long Exp { get; set; }
        public long Gold { get; set; }
        public long Bp { get; set; }
        public int Hp { get; set; }
        public int Mp { get; set; }
        public int MapId { get; set; }
        public float PosX { get; set; }
        public float PosZ { get; set; }
        public int Dir { get; set; }
        public int AccountStatus { get; set; }
    }

    sealed class ItemRow
    {
        public long ItemUid { get; set; }
        public int ItemId { get; set; }
        public int Container { get; set; }
        public int Slot { get; set; }
        public int Count { get; set; }
        public int Enhance { get; set; }
        /// <summary>큐브 충전량 (migration 006)</summary>
        public int Soul { get; set; }
        /// <summary>요괴병기 레벨·경험치 (migration 007)</summary>
        public int ArmLevel { get; set; }
        public long ArmExp { get; set; }
        /// <summary>요괴병기 이름 (migration 008)</summary>
        public string? ArmName { get; set; }
    }

    /// <summary>계정 소유이고 삭제되지 않은 캐릭터 + 아이템·스킬. 없으면 null</summary>
    public async Task<Loaded?> LoadAsync(long accountId, long charId, CancellationToken ct = default)
    {
        await using var c = await _db.OpenAsync(ct);
        var ch = await c.QuerySingleOrDefaultAsync<CharRow>(
            """
            SELECT c.char_id AS CharId, c.name AS Name, c.gender AS Gender, c.appearance_id AS AppearanceId, c.level AS Level,
                   c.exp AS Exp, c.gold AS Gold, c.bp AS Bp, c.hp AS Hp, c.mp AS Mp, c.map_id AS MapId, c.pos_x AS PosX, c.pos_z AS PosZ,
                   c.dir AS Dir, a.status AS AccountStatus
            FROM `character` c JOIN account a ON a.account_id = c.account_id
            WHERE c.char_id = @charId AND c.account_id = @accountId AND c.deleted_at IS NULL
            """, new { accountId, charId });
        if (ch == null) return null;

        var items = (await c.QueryAsync<ItemRow>(
            "SELECT item_uid AS ItemUid, item_id AS ItemId, container AS Container, slot AS Slot, count AS Count, enhance AS Enhance, soul AS Soul, arm_level AS ArmLevel, arm_exp AS ArmExp, arm_name AS ArmName FROM character_item WHERE char_id = @charId ORDER BY container, slot",
            new { charId })).ToList();
        var skills = (await c.QueryAsync<(int SkillId, int Level)>(
            "SELECT skill_id, level FROM character_skill WHERE char_id = @charId ORDER BY skill_id", new { charId })).ToList();
        var quick = (await c.QueryAsync<(int Slot, int Kind, long RefId)>(
            "SELECT slot, kind, ref_id FROM character_quickslot WHERE char_id = @charId ORDER BY slot", new { charId })).ToList();

        var weapon = items.FirstOrDefault(i => i.Container == 1 && i.Slot == 0);
        int family = weapon != null && _data.Items.TryGetValue(weapon.ItemId, out var w) ? w.Family : 0;

        return new Loaded(ch.AccountStatus, new S2C_AuthResult
        {
            Character = new CharacterInfo
            {
                CharId = ch.CharId, Name = ch.Name, Gender = (byte)ch.Gender, AppearanceId = ch.AppearanceId,
                Level = (short)ch.Level, Exp = ch.Exp, Gold = ch.Gold, Hp = ch.Hp, Mp = ch.Mp, MapId = ch.MapId,
                PosX = ch.PosX, PosZ = ch.PosZ, Dir = (short)ch.Dir, FamilyId = family, Bp = ch.Bp,
            },
            Items = items.Select(i => new ItemSlotInfo
            {
                ItemUid = i.ItemUid, ItemId = i.ItemId, Container = (byte)i.Container, Slot = (short)i.Slot, Count = i.Count, Enhance = (byte)i.Enhance,
                Soul = i.Soul, ArmLevel = (short)i.ArmLevel, ArmExp = i.ArmExp, ArmName = i.ArmName ?? "",
            }).ToList(),
            Skills = skills.Select(s => new SkillInfo { SkillId = s.SkillId, Level = (byte)s.Level }).ToList(),
            Quickslots = quick.Select(q => new QuickslotInfo { Slot = (byte)q.Slot, Kind = (QuickslotKind)q.Kind, RefId = q.RefId }).ToList(),
        });
    }

    /// <summary>입장 기록 (API 가 접속 중 캐릭터 삭제를 거부하는 근거)</summary>
    public async Task SetOnlineAsync(long accountId, long charId)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("UPDATE account SET online_char_id = @charId WHERE account_id = @accountId", new { accountId, charId });
    }

    /// <summary>퇴장 기록 — 그 사이 다른 캐릭터로 다시 들어왔으면 건드리지 않음</summary>
    public async Task ClearOnlineAsync(long accountId, long charId)
    {
        await using var c = await _db.OpenAsync();
        await c.ExecuteAsync("UPDATE account SET online_char_id = NULL WHERE account_id = @accountId AND online_char_id = @charId", new { accountId, charId });
    }

    /// <summary>서버 시작 시: 이전 실행이 비정상 종료로 남긴 접속 기록 지우기 (게임 서버는 하나)</summary>
    public async Task<int> ClearAllOnlineAsync()
    {
        await using var c = await _db.OpenAsync();
        return await c.ExecuteAsync("UPDATE account SET online_char_id = NULL WHERE online_char_id IS NOT NULL");
    }
}
