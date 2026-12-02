using Dapper;
using GhostX.Server.Core.Auth;
using GhostX.Server.Core.Db;
using GhostX.Shared.Api;
using GhostX.Shared.Data;
using GhostX.Shared.Rules;
using MySqlConnector;
using static GhostX.Api.ApiSupport;

namespace GhostX.Api;

/// <summary>
/// 캐릭터 목록·생성·삭제·입장 (설계 06 §3-2). 직업 없음 — 생성 시 성별·외형·시작 요괴병기 계열.
/// 소유권: API 는 생성·삭제·목록만, 접속 중 갱신은 게임 서버 (§2-3).
/// </summary>
public static class CharacterEndpoints
{
    public const int MaxSlots = 3;
    public const int NameHoldDays = 7;

    public static void Map(WebApplication app)
    {
        var g = app.MapGroup("/characters").RequireAuthorization();
        g.MapGet("", List);
        g.MapPost("", Create);
        g.MapDelete("/{id:long}", Delete);
        g.MapPost("/{id:long}/enter", Enter);
    }

    sealed class Row
    {
        public long Id { get; set; }
        public int Slot { get; set; }
        public string Name { get; set; } = "";
        public int Gender { get; set; }
        public int AppearanceId { get; set; }
        public int Level { get; set; }
        public int MapId { get; set; }
        public int? WeaponItemId { get; set; }
    }

    const string SelectSql =
        """
        SELECT c.char_id AS Id, c.slot AS Slot, c.name AS Name, c.gender AS Gender, c.appearance_id AS AppearanceId,
               c.level AS Level, c.map_id AS MapId, w.item_id AS WeaponItemId
        FROM `character` c
        LEFT JOIN character_item w ON w.char_id = c.char_id AND w.container = 1 AND w.slot = 0
        WHERE c.account_id = @acc AND c.deleted_at IS NULL
        """;

    static CharacterSummary ToSummary(Row r, GameData data, IReadOnlyDictionary<long, int[]>? costumes = null) => new()
    {
        Id = r.Id, Slot = r.Slot, Name = r.Name, Gender = r.Gender, AppearanceId = r.AppearanceId,
        Level = r.Level, MapId = r.MapId, WeaponItemId = r.WeaponItemId ?? 0,
        FamilyId = r.WeaponItemId is int w && data.Items.TryGetValue(w, out var it) ? it.Family : 0,
        Costumes = costumes != null && costumes.TryGetValue(r.Id, out var cs) ? cs.ToList() : EquipRules.CostumeSlots.Select(_ => 0).ToList(),
    };

    sealed class CostumeRow
    {
        public long CharId { get; set; }
        public int Slot { get; set; }
        public int ItemId { get; set; }
    }

    /// <summary>
    /// 캐릭터마다 입은 의상 (장비 container 1 · EquipRules.CostumeSlots 칸, 빈 칸 0) — 게임 서버 Player.CostumeIds() 와 같은 규칙 (2026-12-01).
    /// 원작 캐릭터 목록 패킷도 캐릭터마다 장비 11칸을 실어 로비 캐릭터에 같은 부위 모델을 입힘 (중국판 hmzy.exe 0x581a87 → 0x43f880 → 0x412540 · 0x4129d0)
    /// </summary>
    static async Task<Dictionary<long, int[]>> LoadCostumes(MySqlConnection c, IReadOnlyCollection<long> ids)
    {
        var map = new Dictionary<long, int[]>();
        if (ids.Count == 0) return map;
        var slots = EquipRules.CostumeSlots;
        foreach (var id in ids) map[id] = new int[slots.Length];
        var rows = await c.QueryAsync<CostumeRow>(
            "SELECT char_id AS CharId, slot AS Slot, item_id AS ItemId FROM character_item WHERE char_id IN @ids AND container = 1 AND slot IN @slots",
            new { ids, slots });
        foreach (var r in rows)
        {
            int k = Array.IndexOf(slots, r.Slot);
            if (k >= 0 && map.TryGetValue(r.CharId, out var arr)) arr[k] = r.ItemId;
        }
        return map;
    }

    static async Task<IResult> List(HttpContext http, GxDb db, GameData data, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        await using var c = await db.OpenAsync(ct);
        var rows = (await c.QueryAsync<Row>(SelectSql + " ORDER BY c.slot", new { acc })).ToList();
        var costumes = await LoadCostumes(c, rows.Select(r => r.Id).ToList());
        return Results.Ok(new CharacterListResponse { MaxSlots = MaxSlots, Characters = rows.Select(r => ToSummary(r, data, costumes)).ToList() });
    }

    static async Task<IResult> Create(CreateCharacterRequest req, HttpContext http, GxDb db, GameData data, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        var name = (req.Name ?? "").Trim();
        if (req.Slot is < 0 or >= MaxSlots) return Bad($"슬롯은 0~{MaxSlots - 1} 입니다.");
        if (CheckCharacterName(name) is { } e) return Bad(e);
        if (req.Gender is not (0 or 1)) return Bad("성별 값이 올바르지 않습니다.");
        if (req.AppearanceId is < 0 or > 99) return Bad("외형 값이 올바르지 않습니다.");

        var p = data.Player;
        var fam = data.Families[data.Items[p.StartWeapon].Family];   // 시작 무기의 계열 (HP 배율)
        var town = TownMap(data);
        // 새 캐릭터 = 튜토리얼 시작 맵 11 부터 (원작 패킷 0x606 → 맵 11 — 01.Rebuild/00.설계/11-튜토리얼_시작_스토리.md, C1). 맵 자료가 없으면 마을
        if (data.Maps.TryGetValue(GhostX.Shared.Rules.TutorialRules.StartMap, out var tut) && tut.Kind == MapKind.Dungeon) town = tut;
        int hp = (int)Math.Round(p.Hp(1) * fam.HpMul);
        int mp = (int)Math.Round(p.Mp(1));

        await using var c = await db.OpenAsync(ct);
        await using var tx = await c.BeginTransactionAsync(ct);

        // 삭제 후 7일 지난 캐릭터 이름 풀기 (설계: 이름은 7일 뒤 해제)
        await c.ExecuteAsync(
            "UPDATE `character` SET name = NULL WHERE deleted_at IS NOT NULL AND name IS NOT NULL AND deleted_at < NOW() - INTERVAL @days DAY",
            new { days = NameHoldDays }, tx);

        long id;
        try
        {
            id = await c.ExecuteScalarAsync<long>(
                """
                INSERT INTO `character` (account_id, slot, name, gender, appearance_id, hp, mp, map_id, pos_x, pos_z, dir, arm_bank_slots)
                VALUES (@acc, @slot, @name, @gender, @app, @hp, @mp, @map, @x, @z, @dir, @armBank);
                SELECT LAST_INSERT_ID();
                """,
                new { acc, slot = req.Slot, name, gender = req.Gender, app = req.AppearanceId, hp, mp,
                      map = town.Id, x = town.SpawnX, z = town.SpawnZ, dir = (int)town.Dir,
                      armBank = GhostX.Shared.Rules.ArmMenuRules.BankSlotsStart }, tx);   // 요괴병기 창고 처음부터 8칸 (사용자 결정 12-03, 원작 2 — migration 034 기본값과 같음)
        }
        catch (MySqlException ex) when (ex.ErrorCode == MySqlErrorCode.DuplicateKeyEntry)
        {
            return ex.Message.Contains("uq_character_slot")
                ? Error(409, ApiErrorCodes.SlotTaken, "이미 캐릭터가 있는 슬롯입니다.")
                : Error(409, ApiErrorCodes.NameTaken, "이미 쓰이는 캐릭터 이름입니다.");
        }

        // 시작 지급: 모두 같은 시작 요괴병기(player.csv start_weapon, 장착) + 공통 아이템(가방). 생성 지급은 item_log 에 남기지 않음 (드롭·사용·삭제·관리자 지급만 기록)
        await c.ExecuteAsync(
            "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@id, @item, 1, 0, 1)",
            new { id, item = p.StartWeapon }, tx);
        int bag = 0;
        foreach (var s in p.StartItems)
            await c.ExecuteAsync(
                "INSERT INTO character_item (char_id, item_id, container, slot, count) VALUES (@id, @item, 0, @slot, @count)",
                new { id, item = s.ItemId, slot = bag++, count = s.Count }, tx);

        // 캐릭터 고유 스킬만 1레벨 (공용 3001~3003). 원작 요괴병기 스킬(weapon_skills.csv)은 장착 무기에 따라 서버가 판단 — 캐릭터에 저장 안 함
        var weaponSkillIds = new HashSet<int>(data.WeaponSkills.Values.SelectMany(a => a));
        weaponSkillIds.UnionWith(data.SkillTrees.Values.SelectMany(t => t).Select(n => n.SkillId));   // 요괴병기 스킬 트리 스킬(2Lv·3Lv 등, skills_tree.csv)도 요괴병기 쪽
        foreach (var sk in data.Skills.Values.Where(s => s.User == SkillUser.Player && !weaponSkillIds.Contains(s.Id)).OrderBy(s => s.Id))
            await c.ExecuteAsync("INSERT INTO character_skill (char_id, skill_id, level) VALUES (@id, @sid, 1)", new { id, sid = sk.Id }, tx);

        await tx.CommitAsync(ct);

        var row = await c.QuerySingleAsync<Row>(SelectSql + " AND c.char_id = @id", new { acc, id });
        return Results.Json(ToSummary(row, data), statusCode: 201);
    }

    /// <summary>소프트 삭제: slot 비움(바로 재사용), 이름은 7일 유지. 접속 중인 캐릭터는 거부.</summary>
    static async Task<IResult> Delete(long id, HttpContext http, GxDb db, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        await using var c = await db.OpenAsync(ct);
        var online = await c.ExecuteScalarAsync<long?>(
            """
            SELECT a.online_char_id FROM `character` c JOIN account a ON a.account_id = c.account_id
            WHERE c.char_id = @id AND c.account_id = @acc AND c.deleted_at IS NULL
            """, new { id, acc });
        var exists = await c.ExecuteScalarAsync<int>(
            "SELECT COUNT(*) FROM `character` WHERE char_id = @id AND account_id = @acc AND deleted_at IS NULL", new { id, acc });
        if (exists == 0) return Error(404, ApiErrorCodes.NotFound, "캐릭터를 찾을 수 없습니다.");
        if (online == id) return Error(409, ApiErrorCodes.CharacterOnline, "접속 중인 캐릭터는 삭제할 수 없습니다.");
        // 원작 로그인 서버 1224: s_01798 (중국판 exe 0x582e10) — 26-거래_친구_마켓_크루.md §7
        if (await c.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM crew_member WHERE char_id = @id", new { id }) > 0)
            return Error(409, ApiErrorCodes.CrewMember, "크루에 소속된 캐릭터는 삭제할 수 없습니다.");

        await c.ExecuteAsync(
            "UPDATE `character` SET deleted_at = NOW(), slot = NULL WHERE char_id = @id AND account_id = @acc AND deleted_at IS NULL",
            new { id, acc });
        return Results.NoContent();
    }

    /// <summary>게임 서버 입장 티켓 (JWT 30초, 1회용) + 접속 주소</summary>
    static async Task<IResult> Enter(long id, HttpContext http, GxDb db, GxTokens tokens, IConfiguration cfg, CancellationToken ct)
    {
        var acc = GxTokens.AccountId(http.User);
        await using var c = await db.OpenAsync(ct);
        var status = await c.ExecuteScalarAsync<int?>(
            """
            SELECT a.status FROM `character` c JOIN account a ON a.account_id = c.account_id
            WHERE c.char_id = @id AND c.account_id = @acc AND c.deleted_at IS NULL
            """, new { id, acc });
        if (status == null) return Error(404, ApiErrorCodes.NotFound, "캐릭터를 찾을 수 없습니다.");
        if (status != 0) return Error(403, ApiErrorCodes.AccountDisabled, "비활성화된 계정입니다.");

        return Results.Ok(new EnterResponse
        {
            Ticket = tokens.IssueTicket(acc, id),
            Host = cfg["GameServer:PublicHost"] ?? "127.0.0.1",
            Port = int.TryParse(cfg["GameServer:Port"], out var port) ? port : 7777,
        });
    }
}
