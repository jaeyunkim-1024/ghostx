using GhostX.GameServer.Net;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;

namespace GhostX.GameServer.World;

/// <summary>룸 안의 플레이어 개체. 로직 스레드만 읽고 쓴다.</summary>
public sealed class Player
{
    public GameSession Session { get; }
    public long CharId { get; }
    /// <summary>관리자 CHAR_RENAME 으로 바뀔 수 있음</summary>
    public string Name { get; set; }
    /// <summary>채팅 입력 중 「...」 (#43, GameWorld.Emote.cs) — 맵을 떠나면 false</summary>
    public bool ChatTyping { get; set; }
    /// <summary>마지막으로 「입력 중」을 중계한 시각 (연타 제한)</summary>
    public DateTime ChatTypingOnAt { get; set; } = DateTime.MinValue;
    public byte Gender { get; }
    public int AppearanceId { get; }
    public short Level { get; set; }
    public int FamilyId { get; set; }
    public int WeaponItemId { get; set; }
    public int Hp { get; set; }
    public int MaxHp { get; set; }
    public int Mp { get; set; }
    public int MaxMp { get; set; }
    /// <summary>현재 레벨에서 쌓인 경험치 (ExpRules)</summary>
    public long Exp { get; set; }
    /// <summary>최종 전투 스탯 (StatCalc, 레벨업·장비 변경 때 다시 계산)</summary>
    public PlayerStats Stats { get; set; } = new PlayerStats();
    /// <summary>장착 중인 아이템 id (무기·방어구·장신구) — 스탯 계산용 (Items 의 장비 칸에서 다시 만듦)</summary>
    public List<int> Equipped { get; } = new();
    /// <summary>가방·장비 (item_uid → 칸). DB 반영이 끝난 상태만 담는다</summary>
    public Dictionary<long, InvItem> Items { get; } = new();
    /// <summary>인벤 DB 작업이 진행 중이면 true — 그동안 다른 인벤 요청은 Busy (칸 계획이 겹치지 않게, 임시 단순화)</summary>
    public bool InvBusy { get; set; }
    /// <summary>소비 아이템 id → 다음 사용 가능 시각</summary>
    public Dictionary<int, DateTime> NextItemAt { get; } = new();
    public long Gold { get; set; }
    /// <summary>BP — 사냥으로 획득 (2026-11-25 결정, PvP 없음)</summary>
    public long Bp { get; set; }
    /// <summary>배운 스킬 id</summary>
    public HashSet<int> Skills { get; } = new();
    /// <summary>캐릭터 패시브 레벨 (패시브 INDEX → 레벨) · 효과 합 — GameWorld.PassiveTree.cs (29 문서)</summary>
    public Dictionary<int, int> Passives { get; } = new();
    public PassiveBonus PassiveBonus { get; set; } = PassiveBonus.Empty;
    /// <summary>정보 창 [스킬트리초기화] 쓴 횟수 (character.passive_reset_used — migration 023, GameWorld.PassiveTree.cs)</summary>
    public int PassiveResetUsed { get; set; }
    /// <summary>스탯 분배 · 초기화 횟수 · 명예칭호 (GameWorld.Equip.cs — 28 문서, migration 010)</summary>
    public EquipState Equip { get; set; } = new();
    /// <summary>스킬별 다음 사용 가능 시각</summary>
    public Dictionary<int, DateTime> NextSkillAt { get; } = new();
    public bool Dead { get; set; }
    /// <summary>마지막으로 때리거나 맞은 시각 (비전투 5초 뒤 자연 회복)</summary>
    public DateTime LastCombatAt { get; set; } = DateTime.MinValue;
    /// <summary>m/s (기본 × 계열 배율)</summary>
    public float MoveSpeed { get; set; }

    public Room Room { get; set; } = null!;
    /// <summary>들어가 있는 파티 (없으면 null)</summary>
    public Party? Party { get; set; }
    public float X { get; set; }
    public float Z { get; set; }
    /// <summary>마지막으로 받아 준 이동의 발 높이 (C2S_Move.Y, m) — 맵에 들어오면 NaN(아직 모름). 같은 맵 안 복귀 칸 판정용 (GameWorld.InMapHop, #40)</summary>
    public float FeetY { get; set; } = float.NaN;
    public short Dir { get; set; }
    public MoveState State { get; set; }
    /// <summary>요괴병기 소환 상태 (접속마다 합체 전 상태로 시작, 저장 안 함)</summary>
    public bool Armed { get; set; }
    /// <summary>퀘스트 기록 (GameWorld.Quest.cs — 접속 뒤 DB 에서 읽음, 중복 접속이면 이어받음)</summary>
    public QuestBook Quests { get; set; } = new();

    /// <summary>C2S_MapReady 를 받았는지. 받기 전에는 남에게 안 보이고 이동도 무시</summary>
    public bool Ready { get; set; }
    /// <summary>
    /// 미션 클리어 뒤 자동 나가기 중 (클리어 확정 → 미션 밖 맵에서 C2S_MapReady 까지, 사용자 결정 2026-11-30): 몬스터가 노리지 않고 피해 0, 이동 · 공격 · 스킬 요청 무시
    /// </summary>
    public bool MissionLeaving { get; set; }

    // ---- 퀘스트 대화 · 이벤트 장면 보호 (사용자 지정 2026-11-30, GameWorld.SafeState.cs · Shared SafeStateRules) ----
    /// <summary>NPC 대화 보호 끝 시각 (MinValue = 없음)</summary>
    public DateTime TalkSafeUntil { get; set; } = DateTime.MinValue;
    /// <summary>대화 보호를 연 NPC 번호</summary>
    public int TalkSafeNpc { get; set; }
    /// <summary>이벤트 장면 보호 끝 시각 (MinValue = 없음)</summary>
    public DateTime SceneSafeUntil { get; set; } = DateTime.MinValue;
    public int SceneSafeId { get; set; }
    /// <summary>서버 장면 계기 뒤 장면 시작을 인정하는 끝 시각 · 남은 장면 수</summary>
    public DateTime SceneGrantUntil { get; set; } = DateTime.MinValue;
    public int SceneGrantLeft { get; set; }
    /// <summary>앞 장면이 끝난 뒤 이어지는 장면을 인정하는 끝 시각</summary>
    public DateTime SceneChainUntil { get; set; } = DateTime.MinValue;

    /// <summary>
    /// 몬스터 상호작용 없음 = 미션 자동 나가기 중 · NPC 대화 보호 · 이벤트 장면 보호 · 전화 대화창 · 리포트 창. 몬스터가 노리지 않고 피해 0, 공격 · 스킬 요청 거절
    /// </summary>
    public bool Safe(DateTime now) => MissionLeaving || now < TalkSafeUntil || now < SceneSafeUntil || now < PhoneSafeUntil || now < ReportSafeUntil;
    /// <summary>인게임 [리포트] 창 보호 끝 시각 (MinValue = 없음, 사용자 지정 2026-12-04 — SafeKind.Report)</summary>
    public DateTime ReportSafeUntil { get; set; } = DateTime.MinValue;
    /// <summary>휴대폰 퀘스트 전화 창 보호 끝 시각 (서버가 전화를 건 순간부터 — 2026-11-30 사용자 「맵에서 전화 올 때도 상호작용 없어야」)</summary>
    public DateTime PhoneSafeUntil { get; set; } = DateTime.MinValue;
    public int PhoneSafeQuest { get; set; }
    /// <summary>전화 대화창이 열려 있다고 클라가 알렸고 서버가 인정함 (false = 전화가 울린 뒤 대화창 알림 전 — 피드백 #39 12-01)</summary>
    public bool PhoneTalking { get; set; }
    /// <summary>서버가 건 전화(수락 제안 · 보고 전화) 중 아직 대화창 보호에 안 쓴 퀘스트 — 맵을 떠나면 비움</summary>
    public HashSet<int> PhoneGrants { get; } = new();
    /// <summary>이번 틱에 움직였는지 (MoveBatch 대상)</summary>
    public bool Dirty { get; set; }
    public DateTime LastMoveAt { get; set; } = DateTime.UtcNow;
    public DateTime JoinedAt { get; } = DateTime.UtcNow;

    // ---- W11 저장 ----
    /// <summary>play_seconds 에 이미 더한 시점 (저장할 때마다 그 사이 시간만 더함 — 주기 저장으로 중복 누적되지 않게)</summary>
    public DateTime PlayAccountedAt { get; set; } = DateTime.UtcNow;
    public DateTime LastSavedAt { get; set; } = DateTime.UtcNow;
    /// <summary>마지막으로 저장한 값 — 주기 저장은 이것과 다를 때만</summary>
    public SaveSnapshot LastSaved { get; set; }

    public SaveSnapshot Snapshot(bool hasPosition) =>
        new(hasPosition, Room.MapId, X, Z, Dir, Level, Exp, Math.Max(0, Hp), Mp, Gold, Bp);

    /// <summary>채팅 속도 제한 (토큰 버킷: 최대 3개, 1초에 1개 충전)</summary>
    public double ChatTokens { get; set; } = 3;
    public DateTime ChatRefillAt { get; set; } = DateTime.UtcNow;

    public Player(GameSession session, CharacterInfo c)
    {
        Session = session;
        CharId = c.CharId;
        Name = c.Name;
        Gender = c.Gender;
        AppearanceId = c.AppearanceId;
        Level = c.Level;
        FamilyId = c.FamilyId;
        Hp = c.Hp;
        Mp = c.Mp;
        Exp = c.Exp;
        Gold = c.Gold;
        Bp = c.Bp;
        X = c.PosX;
        Z = c.PosZ;
        Dir = c.Dir;
    }

    public EntityInfo ToInfo() => new()
    {
        EntityId = CharId, Kind = EntityKind.Player, Name = Name, Gender = Gender, AppearanceId = AppearanceId,
        Level = Level, FamilyId = FamilyId, WeaponItemId = WeaponItemId, X = X, Z = Z, Dir = Dir, State = State,
        Hp = Hp, MaxHp = MaxHp, Dead = Dead, Armed = Armed, TitleId = Equip?.TitleId ?? 0,   // 머리 위 이름표 칭호 (피드백 5 후속)
        Costumes = CostumeIds(),   // 의상 겉모습 (2026-11-30)
    };

    /// <summary>입은 의상 아이템 번호 (EquipRules.CostumeSlots 순서, 빈 칸 0)</summary>
    public int[] CostumeIds() => GhostX.Shared.Rules.EquipRules.CostumeSlots.Select(s => EquippedAt(s)?.ItemId ?? 0).ToArray();

    /// <summary>같은 방에 마지막으로 알린 의상 (바뀌면 S2C_EntityCostume — GameWorld.AfterCharStatsChange)</summary>
    public string ShownCostumes = "";

    /// <summary>같은 방에 마지막으로 알린 칭호 (바뀌면 S2C_EntityTitle — GameWorld.AfterCharStatsChange)</summary>
    public int ShownTitleId;

    public EntityMove ToMove() => new() { EntityId = CharId, X = X, Z = Z, Dir = Dir, State = State };

    public IEnumerable<InvItem> Bag => Items.Values.Where(i => i.Container == 0);
    public InvItem? EquippedAt(int slot) => Items.Values.FirstOrDefault(i => i.Container == 1 && i.Slot == slot);
}

/// <summary>저장 대상 값 묶음 (같으면 주기 저장 생략)</summary>
public readonly record struct SaveSnapshot(bool HasPosition, int MapId, float X, float Z, short Dir, short Level, long Exp, int Hp, int Mp, long Gold, long Bp);

/// <summary>character_item 한 행 (메모리)</summary>
public sealed class InvItem
{
    public long Uid { get; set; }
    public int ItemId { get; set; }
    /// <summary>0 가방 1 장비</summary>
    public byte Container { get; set; }
    public short Slot { get; set; }
    public int Count { get; set; }
    public byte Enhance { get; set; }
    /// <summary>큐브 충전량 (큐브만, 14-큐브_요혼.md)</summary>
    public int Soul { get; set; }
    /// <summary>요괴병기 레벨·이번 레벨 경험치 (요괴병기만, 0 = 아직 안 정함 → base_level. 16-요괴병기_경험치_레벨.md)</summary>
    public short ArmLevel { get; set; }
    public long ArmExp { get; set; }
    /// <summary>요괴병기 이름 (빈 값 = 원래 이름, migration 008 · 18-요괴병기_메뉴.md)</summary>
    public string ArmName { get; set; } = "";
    /// <summary>요괴병기 스킬 칸 1~8 에 스킬 트리로 배운 스킬 (빈 배열 = 전부 기본, migration 009 · 21-요괴병기_스킬트리.md)</summary>
    public int[] ArmSkills { get; set; } = Array.Empty<int>();
    /// <summary>증폭옥 내구도 쓴 횟수 (증폭옥만, migration 033 · GameWorld.Jewel.cs)</summary>
    public int JewelUsed { get; set; }

    public ItemSlotInfo ToInfo() => new() { ItemUid = Uid, ItemId = ItemId, Container = Container, Slot = Slot, Count = Count, Enhance = Enhance, Soul = Soul, ArmLevel = ArmLevel, ArmExp = ArmExp, ArmName = ArmName, ArmSkills = ArmSkills, JewelUsed = JewelUsed };
    public static InvItem From(ItemSlotInfo i) => new() { Uid = i.ItemUid, ItemId = i.ItemId, Container = i.Container, Slot = i.Slot, Count = i.Count, Enhance = i.Enhance, Soul = i.Soul, ArmLevel = i.ArmLevel, ArmExp = i.ArmExp, ArmName = i.ArmName ?? "", ArmSkills = i.ArmSkills ?? Array.Empty<int>(), JewelUsed = i.JewelUsed };
}
