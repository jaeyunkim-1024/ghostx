using GhostX.Shared.Net;

namespace GhostX.GameServer.World;

/// <summary>
/// 바닥 드롭 상자 (원작 — 03-몬스터_전투_UI.md §6-1, 중국판 exe 드롭 관리자 0x88f38c).
/// 몬스터 자리에서 튀어나와(지연 거리/2 초 + 0.75초) 착지점에 떨어짐 → 튀어나오는 중(높이 ≤ 0.5)이든 착지 뒤든 상자 지금 위치가 캐릭터 반경 안이면 서버가 자동으로 주움
/// (원작 상태 ≤ 2 판정 exe 0x4ebdaa, 반경 = 사용자 지정 2.5m — 값은 data/tuning.csv drop.*, QA-35).
/// 소유: 막타 친 파티 10초 → 이후 아무나, 60초 뒤 사라짐 (설계 06 §6-6 값 — 원작 서버 값 미확인, 추정). 파티원 각자 따로 굴리지 않음(1회).
/// 로직 스레드만 만진다.
/// </summary>
public sealed class Drop
{
    public static readonly TimeSpan OwnTime = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan LifeTime = TimeSpan.FromSeconds(60);
    // 튀어나옴 시간 · 출발 지연 · 줍기 반경은 data/tuning.csv drop.* (QA-35 — Shared DropPickupRules)
    /// <summary>원작 자동 줍기 실패(가방 가득) 뒤 다시 시도까지 2초 (exe 상태 7, 0x4ec2ed)</summary>
    public static readonly TimeSpan RetryTime = TimeSpan.FromSeconds(2);
    static long s_seq;

    public long DropId { get; } = Interlocked.Increment(ref s_seq);
    public int ItemId { get; init; }
    public int Count { get; init; }
    /// <summary>착지점</summary>
    public float X { get; init; }
    public float Z { get; init; }
    /// <summary>튀어나오는 출발점 (몬스터 자리)</summary>
    public float FromX { get; init; }
    public float FromZ { get; init; }
    public long SourceEntityId { get; init; }
    /// <summary>튀어나오기 시작하는 시각 (처치 + 출발 지연) — 이 전에는 줍지 않음. 이 뒤로는 공중이어도 높이 조건만 맞으면 주움 (원작 상태 ≤ 2, QA-35)</summary>
    public DateTime PopAt { get; init; }
    /// <summary>바닥에 닿는 시각 (PopAt + 튀어나옴 시간)</summary>
    public DateTime LandAt { get; init; }
    /// <summary>캐릭터 → 다시 줍기 시도 가능한 시각 (가방 가득으로 실패한 뒤 2초)</summary>
    public Dictionary<long, DateTime> RetryAt { get; } = new();
    /// <summary>독점 캐릭터 (막타 파티 전원, 솔로면 본인)</summary>
    public HashSet<long> Owners { get; init; } = new();
    public DateTime OwnUntil { get; set; }
    public DateTime ExpireAt { get; set; }
    /// <summary>드롭한 몬스터 (item_log.ref)</summary>
    public int SourceMonsterId { get; init; }
    /// <summary>줍기 DB 작업 중인 플레이어 (그동안 남이 못 주움)</summary>
    public long PendingBy { get; set; }
    /// <summary>
    /// QA-45 즉시 줍기(tuning drop.instant_pick 1): 처치 순간 이 캐릭터 몫으로 정해 이미 "주움" 이벤트(DropDespawn)를 보낸 상자 — 0 = 아님.
    /// 가방 DB 는 그 캐릭터가 InvBusy 가 아닐 때 다음 틱에 (Committing = DB 중). PendingBy 도 같은 캐릭터라 남 · 늦게 온 사람 · 시간 지남 정리에서 빠짐
    /// </summary>
    public long InstantTo { get; set; }
    public bool Committing { get; set; }

    public bool CanTake(long charId, DateTime now) => now >= OwnUntil || Owners.Contains(charId);

    public DropInfo ToInfo(DateTime now) => new()
    {
        DropId = DropId, ItemId = ItemId, Count = Count, X = X, Z = Z,
        FromX = FromX, FromZ = FromZ, SourceEntityId = SourceEntityId,
        LandMsLeft = now < LandAt ? (int)Math.Ceiling((LandAt - now).TotalMilliseconds) : 0,
        OwnerIds = now < OwnUntil ? Owners.ToList() : new List<long>(),
        OwnMsLeft = now < OwnUntil ? (int)(OwnUntil - now).TotalMilliseconds : 0,
    };
}

/// <summary>
/// 운영값 (관리자 대시보드 live_override → W14 가 읽어 넣음). 키 규칙은 관리자 트랙과 같음:
/// drop.mult, drop.{몬스터}.g{그룹}, drop.{몬스터}.g{그룹}.w{아이템}(#29 아이템 weight), quest.drop.mult(퀘스트 목표 드롭), quest.exp.mult · mission.exp.mult · arm.exp.mult(경험치 항목별, 12-05), yocheon.entry.bp(요천교 입장 BP), gold.mult, exp.mult, respawn.mult, respawn.{몬스터}, bp.mult, bp.{몬스터}.min/max. 기본 = 원본 CSV 그대로.
/// 로직 스레드에서만 읽고 쓴다.
/// </summary>
public sealed class RuntimeSettings
{
    public float DropMult { get; set; } = 1f;
    public float GoldMult { get; set; } = 1f;
    public float ExpMult { get; set; } = 1f;
    public float RespawnMult { get; set; } = 1f;
    public float BpMult { get; set; } = 1f;
    /// <summary>퀘스트 진행 중에만 나오는 퀘스트 아이템(목표 종류 2 드롭 수집, 원작 prob 만분율) 확률 배율 — quest.drop.mult (사용자 결정 2026-11-30, drop.mult 와 따로)</summary>
    public float QuestDropMult { get; set; } = 1f;
    /// <summary>
    /// 경험치 항목별 배율 (사용자 결정 2026-12-05 「배율을 따로 둠」) — exp.mult(몬스터 처치)와 따로, 0~100:
    /// quest.exp.mult = 퀘스트 보상 경험치 · mission.exp.mult = 미션 클리어 · 퍼펙트 결과 경험치 · arm.exp.mult = 요괴병기 경험치(처치로 받는 양에 곱함 — exp.mult 다음)
    /// </summary>
    public float QuestExpMult { get; set; } = 1f;
    public float MissionExpMult { get; set; } = 1f;
    public float ArmExpMult { get; set; } = 1f;
    /// <summary>몬스터 id → 처치 BP 최소·최대 (CSV 대신 이 값, 그 위에 BpMult)</summary>
    public Dictionary<int, int> BpMin { get; } = new();
    public Dictionary<int, int> BpMax { get; } = new();
    /// <summary>(몬스터 id, 드롭 그룹) → 그 그룹 chance (CSV 대신 이 값, 그 위에 DropMult 가 곱해짐)</summary>
    public Dictionary<(int Monster, int Group), float> DropGroupChance { get; } = new();
    /// <summary>
    /// #29 (2026-12-02 관리자 「몬스터 드롭」 화면): (몬스터 id, 드롭 그룹, 아이템 id) → 그룹 안 weight (CSV weight 대신, 0 = 드롭 안 함).
    /// 운영값 drop.{몬스터}.g{그룹}.w{아이템} (0 이상 · 10억 이하). 그룹 아이템이 전부 0 이면 그룹 안 나옴 (Shared DropRoller.Roll itemWeight)
    /// </summary>
    public Dictionary<(int Monster, int Group, int Item), double> DropItemWeight { get; } = new();
    public const double DropItemWeightMax = 1_000_000_000;
    /// <summary>몬스터 id → 리스폰 초 (CSV 대신 이 값, 그 위에 RespawnMult 가 곱해짐)</summary>
    public Dictionary<int, float> RespawnSeconds { get; } = new();
    /// <summary>캐릭터 스탯 계수 "stat.{char_stats.csv 열}" (EQUIP 2026-11-28 사용자 결정 S1 — GameWorld.Equip.cs 가 csv 값 위에 덮어씀)</summary>
    public Dictionary<string, double> CharStat { get; } = new();
    /// <summary>
    /// #12 · #14 (2026-12-02): 데미지 배율 운영값 basic.dmg_pct(1~10000) · skill.dmg_pct(1~10000) · skill.falloff_min_pct(0~100) — tuning.csv 기본값 위에 덮어씀
    /// (GameWorld.DamageBalance.cs OnDamageTuningOverridesApplied, 정수 %)
    /// + #16 (2026-12-02): mission.overlevel_pct(0~100) · mission.overlevel_min_pct(0~100) — 미션 안 권장 레벨 초과 피해 감소
    /// + #25 (2026-12-02): combat.player_var_min_pct · max_pct · combat.mob_var_min_pct · max_pct(1~500) — 데미지 랜덤 범위
    /// </summary>
    public Dictionary<string, int> TuningPct { get; } = new();
    /// <summary>
    /// #16 (사용자 지정 2026-12-02): 능력치 제한 「보정 없음」 미션 번호 — 운영값 mission.overlevel.{미션} = 0. 키 없음 · 1 = 보정 있음(기본).
    /// 관리자 「미션 보정」 화면이 씀 (GameWorld.DamageBalance.cs MissionCapOf)
    /// </summary>
    public HashSet<int> MissionCapOff { get; } = new();
    /// <summary>
    /// 콘텐츠 단계 content.phase (배포 계획 확정: 1 = 1차 공통 + 한국판, 2 = 2차 중국판 전용까지). 기본 1.
    /// 단계보다 큰 phase 의 퀘스트(새 수락 · 전화 · NPC 목록) · 미션(입장)은 막음 — 이미 받은 퀘스트는 진행 유지 (QUEST, 22 §12)
    /// </summary>
    public int ContentPhase { get; set; } = 1;

    /// <summary>
    /// 요천교 입장 BP — 비샤포(16) [입장] 차원의 문 700 → 701 (사용자 결정 2026-12-01 「유료 입장이니까 BP 를 써서」). 원작 비용 자료 없음(한국판 exe 보호 · 중국판에 기능 없음).
    /// 기본 = YocheonEntryBpDefault (요계섬 몬스터 처치 BP 5~11, 평균 8 × 약 60마리 = 미션 한 판 사냥분 — 04 문서 §7-5). 운영값 yocheon.entry.bp (0~1,000,000 정수, 0 = 무료)
    /// </summary>
    public long YocheonEntryBp { get; set; } = YocheonEntryBpDefault;
    public const long YocheonEntryBpDefault = 500;

    public void Reset()
    {
        CharStat.Clear();
        TuningPct.Clear();   // #12 · #14 데미지 배율
        MissionCapOff.Clear();   // #16 미션별 보정 없음
        ContentPhase = 1;
        YocheonEntryBp = YocheonEntryBpDefault;
        DropMult = GoldMult = ExpMult = RespawnMult = BpMult = QuestDropMult = QuestExpMult = MissionExpMult = ArmExpMult = 1f;
        DropGroupChance.Clear();
        DropItemWeight.Clear();
        RespawnSeconds.Clear();
        BpMin.Clear();
        BpMax.Clear();
    }

    /// <summary>live_override 한 줄 적용. 모르는 키면 false</summary>
    public bool Apply(string key, double value)
    {
        var v = (float)value;
        switch (key)
        {
            case "drop.mult": DropMult = v; return true;
            case "gold.mult": GoldMult = v; return true;
            case "exp.mult": ExpMult = v; return true;
            case "respawn.mult": RespawnMult = v; return true;
            case "bp.mult": BpMult = v; return true;
            case "quest.drop.mult": QuestDropMult = v; return true;
            case "quest.exp.mult": QuestExpMult = v; return true;     // 12-05 경험치 항목별 배율
            case "mission.exp.mult": MissionExpMult = v; return true;
            case "arm.exp.mult": ArmExpMult = v; return true;
            case "yocheon.entry.bp":   // 요천교 입장 BP (2026-12-01) — 0~1,000,000 정수
                if (value < 0 || value > 1_000_000 || value != Math.Floor(value)) return false;
                YocheonEntryBp = (long)value; return true;
            case "content.phase":   // 1 또는 2 만 (QUEST)
                if (value != 1 && value != 2) return false;
                ContentPhase = (int)value; return true;
            case "basic.dmg_pct":   // #12 기본 공격 계열 배율 % — 1~10000 정수 (tuning.csv 검사 범위와 같음)
            case "skill.dmg_pct":   // 요괴병기 스킬 배율 %
                if (value < 1 || value > 10000 || value != Math.Floor(value)) return false;
                TuningPct[key] = (int)value; return true;
            case "skill.falloff_min_pct":   // #14 스킬 범위 끝 배율 % — 0~100 정수 (100 = 감소 없음)
            case "mission.overlevel_pct":   // #16 미션 안 권장 레벨 초과 1레벨마다 피해 감소 % — 0~100 정수 (0 = 감소 끔)
            case "mission.overlevel_min_pct":   // #16 위 감소의 바닥 % — 0~100 정수 (100 = 감소 끔)
                if (value < 0 || value > 100 || value != Math.Floor(value)) return false;
                TuningPct[key] = (int)value; return true;
            case "combat.player_var_min_pct":   // #25 플레이어 → 몬스터 피해 랜덤 범위 % — 1~500 정수 (최소 > 최대 검사는 GameWorld.DamageBalance.cs)
            case "combat.player_var_max_pct":
            case "combat.mob_var_min_pct":      // #25 몬스터 → 플레이어
            case "combat.mob_var_max_pct":
                if (value < GhostX.Shared.Rules.DamageVarianceRules.PctMin || value > GhostX.Shared.Rules.DamageVarianceRules.PctMax || value != Math.Floor(value)) return false;
                TuningPct[key] = (int)value; return true;
        }
        // stat.{열}: 모르는 열 · 범위 밖이면 false (모르는 키로 로그) — 범위 = Shared CharStatsDef.Spec
        if (key.StartsWith("stat.", StringComparison.Ordinal))
        {
            var col = key.Substring(5);
            if (!GhostX.Shared.Data.CharStatsDef.IsKey(col) || !new GhostX.Shared.Data.CharStatsDef().TrySet(col, value)) return false;
            CharStat[col] = value; return true;
        }
        var parts = key.Split('.');
        // #16 mission.overlevel.{미션}: 0 = 보정 없음 · 1 = 보정 있음 (그 밖 값은 모르는 키로 로그)
        if (parts.Length == 3 && parts[0] == "mission" && parts[1] == "overlevel" && int.TryParse(parts[2], out var mis))
        {
            if (value == 0) { MissionCapOff.Add(mis); return true; }
            if (value == 1) { MissionCapOff.Remove(mis); return true; }
            return false;
        }
        // #29 drop.{몬스터}.g{그룹}.w{아이템}: 아이템 weight (0 = 드롭 안 함). 범위 밖이면 모르는 키로 로그 (drops.csv 에 있는지는 GameWorld.ApplyOverrides 가 검사)
        if (parts.Length == 4 && parts[0] == "drop" && int.TryParse(parts[1], out var wm) && parts[2].Length > 1 && parts[2][0] == 'g'
            && int.TryParse(parts[2].Substring(1), out var wg) && parts[3].Length > 1 && parts[3][0] == 'w' && int.TryParse(parts[3].Substring(1), out var wi))
        {
            if (double.IsNaN(value) || value < 0 || value > DropItemWeightMax) return false;
            DropItemWeight[(wm, wg, wi)] = value; return true;
        }
        if (parts.Length == 3 && parts[0] == "drop" && int.TryParse(parts[1], out var mon) && parts[2].Length > 1 && parts[2][0] == 'g'
            && int.TryParse(parts[2].Substring(1), out var g))
        {
            DropGroupChance[(mon, g)] = v; return true;
        }
        if (parts.Length == 2 && parts[0] == "respawn" && int.TryParse(parts[1], out var rm))
        {
            RespawnSeconds[rm] = v; return true;
        }
        if (parts.Length == 3 && parts[0] == "bp" && int.TryParse(parts[1], out var bm) && (parts[2] == "min" || parts[2] == "max"))
        {
            var n = (int)Math.Max(0, Math.Round(value));
            if (parts[2] == "min") BpMin[bm] = n; else BpMax[bm] = n;
            return true;
        }
        return false;
    }

    /// <summary>#29 그 몬스터 · 그룹 · 아이템의 운영값 weight (없으면 null = CSV)</summary>
    public double? DropWeightFor(int monsterId, int group, int itemId) =>
        DropItemWeight.Count > 0 && DropItemWeight.TryGetValue((monsterId, group, itemId), out var w) ? w : null;

    /// <summary>처치 BP 범위: CSV → live_override(bp.{몬스터}.min/max, 한쪽만 있으면 다른 쪽은 CSV). min&gt;max 면 max 로 맞춤</summary>
    public (int Min, int Max) BpRangeFor(int monsterId, int csvMin, int csvMax)
    {
        var min = BpMin.TryGetValue(monsterId, out var a) ? a : csvMin;
        var max = BpMax.TryGetValue(monsterId, out var b) ? b : csvMax;
        return (Math.Min(min, max), max);
    }

    /// <summary>설계 06 §4-8 적용 순서: CSV → live_override(몬스터별) → 전체 배율</summary>
    public float RespawnFor(int monsterId, float csvSeconds) =>
        (RespawnSeconds.TryGetValue(monsterId, out var s) ? s : csvSeconds) * RespawnMult;
}
