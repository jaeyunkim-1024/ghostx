using System;
using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    /// <summary>
    /// 메시지 타입 ↔ msgId (설계 06 §3-4 대역). 새 메시지는 여기 한 줄 추가.
    /// 정적 목록이라 Unity IL2CPP 에서도 리플렉션 없이 동작.
    /// </summary>
    public static partial class MessageRegistry
    {
        // 0x00xx 시스템
        public const ushort Hello = 0x0001;
        public const ushort HelloAck = 0x0002;
        public const ushort Auth = 0x0003;
        public const ushort AuthResult = 0x0004;
        public const ushort Ping = 0x0005;
        public const ushort Pong = 0x0006;
        public const ushort Kick = 0x0007;

        // 0x01xx 필드·이동
        public const ushort EnterMap = 0x0101;
        public const ushort MapReady = 0x0102;
        public const ushort EntitySpawn = 0x0103;
        public const ushort EntityDespawn = 0x0104;
        public const ushort Move = 0x0105;
        public const ushort EntityMoveBatch = 0x0106;
        public const ushort MoveCorrect = 0x0107;
        public const ushort EntityRenamed = 0x0108;
        public const ushort UseExit = 0x0109;

        // 0x02xx 전투
        public const ushort UseSkill = 0x0201;
        public const ushort SkillCast = 0x0202;
        public const ushort DamageBatch = 0x0203;
        public const ushort EntityDie = 0x0204;
        public const ushort Revive = 0x0205;
        public const ushort Respawn = 0x0206;
        public const ushort ExpGain = 0x0207;
        public const ushort LevelUp = 0x0208;
        public const ushort SkillWarning = 0x0209;
        public const ushort SkillFail = 0x020A;
        public const ushort SelfStats = 0x020B;
        public const ushort MonsterAction = 0x020C;

        // 0x03xx 아이템
        public const ushort DropSpawn = 0x0301;
        public const ushort DropDespawn = 0x0302;
        // 0x0303 (C2S_Pickup) 은 프로토콜 15 에서 없앰 — 번호 재사용 금지
        public const ushort InventoryDelta = 0x0304;
        public const ushort Equip = 0x0305;
        public const ushort Unequip = 0x0306;
        public const ushort UseItem = 0x0307;
        public const ushort GoldDelta = 0x0308;
        public const ushort ItemResult = 0x0309;
        public const ushort DiscardItem = 0x030A;
        public const ushort SetQuickslot = 0x030B;
        public const ushort EquipChanged = 0x030C;
        public const ushort SetArmed = 0x030D;
        public const ushort ArmedChanged = 0x030E;
        public const ushort BpDelta = 0x030F;
        public const ushort SwapWeapon = 0x0310;
        public const ushort SetWaitWeapon = 0x0311;
        public const ushort CubeCharge = 0x0312;
        public const ushort CubeMake = 0x0313;
        public const ushort SoulConvert = 0x0314;
        public const ushort CubeResult = 0x0315;
        // 0x032x 요괴병기 경험치·레벨 (Messages.WeaponExp.cs)
        public const ushort WeaponExp = 0x0320;
        public const ushort EvolveWeapon = 0x0321;
        public const ushort EvolveResult = 0x0322;
        // 0x034x 요괴병기 메뉴 생성·합성·관리·창고·도감 (Messages.ArmMenu.cs, 프로토콜 19)
        public const ushort ArmMenuOpen = 0x0340;
        public const ushort ArmInfo = 0x0341;
        public const ushort ArmMove = 0x0342;
        public const ushort ArmCreate = 0x0343;
        public const ushort ArmCombinePreviewReq = 0x0344;
        public const ushort ArmCombinePreview = 0x0345;
        public const ushort ArmCombine = 0x0346;
        public const ushort ArmRelease = 0x0347;
        public const ushort ArmRename = 0x0348;
        public const ushort ArmBankExpand = 0x0349;
        public const ushort SeedRegister = 0x034A;
        public const ushort ArmResult = 0x034B;
        public const ushort ArmDogamAdded = 0x034C;   // 얻은 요괴병기 도감 자동 등록 (이슈 #9, 프로토콜 36)
        // 0x035x 요괴병기 스킬 트리 (Messages.SkillTree.cs)
        public const ushort ArmSkillLearn = 0x0350;
        public const ushort ArmSkillReset = 0x0351;
        public const ushort ArmSkillResult = 0x0352;
        // 0x037x 가방 창 끌어 옮기기 (Messages.Bag.cs — 31-가방_창.md)
        public const ushort BagMove = 0x0370;
        public const ushort BagSort = 0x0371;   // 가방 정렬 (게시판 #54 · GitHub #15, 원작 중국판 [정리] 0x241f)
        public const ushort JewelEquip = 0x0372;     // 증폭옥 → G 창 요괴병기 슬롯 (GitHub #17, 프로토콜 37)
        public const ushort JewelUnequip = 0x0373;   // 요괴병기 슬롯 증폭옥 → 가방

        // 0x04xx 파티
        public const ushort PartyInvite = 0x0401;
        public const ushort PartyInvited = 0x0402;
        public const ushort PartyAnswer = 0x0403;
        public const ushort PartyLeave = 0x0404;
        public const ushort PartyKick = 0x0405;
        public const ushort PartyState = 0x0406;
        public const ushort PartyResult = 0x0407;

        // 0x06xx 던전
        public const ushort DungeonEnterReq = 0x0601;
        public const ushort DungeonEnterResult = 0x0602;
        public const ushort DungeonClear = 0x0603;
        public const ushort DungeonLeave = 0x0604;

        // 0x05xx 채팅
        public const ushort Chat = 0x0501;
        public const ushort ChatBroadcast = 0x0502;
        public const ushort SystemNotice = 0x0503;

        // 0x07xx NPC (원작 상점 shop.xml — 프로토콜 16)
        public const ushort ShopBuy = 0x0701;
        public const ushort ShopResult = 0x0702;
        public const ushort ShopSell = 0x0703;   // 상점에 팔기 (피드백 14)
        // 0x0710~0x073F NPC 기능 교환·소마·증폭옥·강화·치유·창고 (Messages.NpcFn.cs · Messages.Storage.cs — 25-NPC_기능.md)
        public const ushort NpcExchange = 0x0710;
        public const ushort NpcExchangeResult = 0x0711;
        public const ushort SomaQuery = 0x0712;
        public const ushort SomaInfo = 0x0713;
        public const ushort SomaDetach = 0x0714;
        public const ushort SomaAttach = 0x0715;
        public const ushort SomaResult = 0x0716;
        public const ushort JewelMake = 0x0717;
        public const ushort JewelResult = 0x0718;
        public const ushort Enchant = 0x0719;
        public const ushort EnchantResult = 0x071A;
        public const ushort ItemOptionQuery = 0x071B;
        public const ushort ItemOptions = 0x071C;
        public const ushort NpcHeal = 0x071D;
        public const ushort NpcHealResult = 0x071E;
        public const ushort StorageOpen = 0x0720;
        public const ushort StorageInfo = 0x0721;
        public const ushort StorageContract = 0x0722;
        public const ushort StorageMove = 0x0723;
        public const ushort NpcExpand = 0x0724;
        public const ushort StorageResult = 0x0725;
        // 입장권 문 [입장] (비샤포 차원의 문 → 요천교 BP 입장, 프로토콜 34 — Messages.NpcFn.cs)
        public const ushort GateTicket = 0x0726;
        public const ushort GateTicketResult = 0x0727;
        public const ushort GateTickets = 0x0728;
        public const ushort StorageSort = 0x0729;   // 창고 정렬 (GitHub #18, 프로토콜 37 — 결과 S2C_StorageResult OpSort)

        // 0x7Fxx 운영 알림
        public const ushort ServerNotice = 0x7F01;

        static readonly Dictionary<ushort, Type> s_byId = new Dictionary<ushort, Type>();
        static readonly Dictionary<Type, ushort> s_byType = new Dictionary<Type, ushort>();

        static MessageRegistry()
        {
            Add<C2S_Hello>(Hello);
            Add<S2C_HelloAck>(HelloAck);
            Add<C2S_Auth>(Auth);
            Add<S2C_AuthResult>(AuthResult);
            Add<C2S_Ping>(Ping);
            Add<S2C_Pong>(Pong);
            Add<S2C_Kick>(Kick);

            Add<S2C_EnterMap>(EnterMap);
            Add<C2S_MapReady>(MapReady);
            Add<S2C_EntitySpawn>(EntitySpawn);
            Add<S2C_EntityDespawn>(EntityDespawn);
            Add<C2S_Move>(Move);
            Add<S2C_EntityMoveBatch>(EntityMoveBatch);
            Add<S2C_MoveCorrect>(MoveCorrect);
            Add<C2S_UseExit>(UseExit);

            Add<C2S_UseSkill>(UseSkill);
            Add<S2C_SkillCast>(SkillCast);
            Add<S2C_DamageBatch>(DamageBatch);
            Add<S2C_EntityDie>(EntityDie);
            Add<C2S_Revive>(Revive);
            Add<S2C_Respawn>(Respawn);
            Add<S2C_ExpGain>(ExpGain);
            Add<S2C_LevelUp>(LevelUp);
            Add<S2C_SkillWarning>(SkillWarning);
            Add<S2C_SkillFail>(SkillFail);
            Add<S2C_SelfStats>(SelfStats);
            Add<S2C_MonsterAction>(MonsterAction);

            Add<S2C_DropSpawn>(DropSpawn);
            Add<S2C_DropDespawn>(DropDespawn);
            Add<S2C_InventoryDelta>(InventoryDelta);
            Add<C2S_Equip>(Equip);
            Add<C2S_Unequip>(Unequip);
            Add<C2S_SwapWeapon>(SwapWeapon);
            Add<C2S_SetWaitWeapon>(SetWaitWeapon);
            Add<C2S_CubeCharge>(CubeCharge);
            Add<C2S_CubeMake>(CubeMake);
            Add<C2S_SoulConvert>(SoulConvert);
            Add<S2C_CubeResult>(CubeResult);
            Add<S2C_WeaponExp>(WeaponExp);
            Add<C2S_EvolveWeapon>(EvolveWeapon);
            Add<S2C_EvolveResult>(EvolveResult);
            Add<C2S_ArmMenuOpen>(ArmMenuOpen);
            Add<S2C_ArmInfo>(ArmInfo);
            Add<C2S_ArmMove>(ArmMove);
            Add<C2S_ArmCreate>(ArmCreate);
            Add<C2S_ArmCombinePreview>(ArmCombinePreviewReq);
            Add<S2C_ArmCombinePreview>(ArmCombinePreview);
            Add<C2S_ArmCombine>(ArmCombine);
            Add<C2S_ArmRelease>(ArmRelease);
            Add<C2S_ArmRename>(ArmRename);
            Add<C2S_ArmBankExpand>(ArmBankExpand);
            Add<C2S_SeedRegister>(SeedRegister);
            Add<S2C_ArmResult>(ArmResult);
            Add<S2C_ArmDogamAdded>(ArmDogamAdded);
            Add<C2S_ArmSkillLearn>(ArmSkillLearn);
            Add<C2S_ArmSkillReset>(ArmSkillReset);
            Add<S2C_ArmSkillResult>(ArmSkillResult);
            Add<C2S_UseItem>(UseItem);
            Add<S2C_GoldDelta>(GoldDelta);
            Add<S2C_BpDelta>(BpDelta);
            Add<S2C_ItemResult>(ItemResult);
            Add<C2S_DiscardItem>(DiscardItem);
            Add<C2S_BagMove>(BagMove);
            Add<C2S_BagSort>(BagSort);
            Add<C2S_JewelEquip>(JewelEquip);
            Add<C2S_JewelUnequip>(JewelUnequip);
            Add<C2S_SetQuickslot>(SetQuickslot);
            Add<S2C_EquipChanged>(EquipChanged);
            Add<C2S_SetArmed>(SetArmed);
            Add<S2C_ArmedChanged>(ArmedChanged);

            Add<C2S_PartyInvite>(PartyInvite);
            Add<S2C_PartyInvited>(PartyInvited);
            Add<C2S_PartyAnswer>(PartyAnswer);
            Add<C2S_PartyLeave>(PartyLeave);
            Add<C2S_PartyKick>(PartyKick);
            Add<S2C_PartyState>(PartyState);
            Add<S2C_PartyResult>(PartyResult);

            Add<C2S_DungeonEnterReq>(DungeonEnterReq);
            Add<S2C_DungeonEnterResult>(DungeonEnterResult);
            Add<S2C_DungeonClear>(DungeonClear);
            Add<C2S_DungeonLeave>(DungeonLeave);

            Add<S2C_EntityRenamed>(EntityRenamed);
            Add<S2C_ServerNotice>(ServerNotice);

            Add<C2S_Chat>(Chat);
            Add<S2C_ChatBroadcast>(ChatBroadcast);
            Add<S2C_SystemNotice>(SystemNotice);

            Add<C2S_ShopBuy>(ShopBuy);
            Add<S2C_ShopResult>(ShopResult);
            Add<C2S_ShopSell>(ShopSell);
            Add<C2S_NpcExchange>(NpcExchange);
            Add<S2C_NpcExchangeResult>(NpcExchangeResult);
            Add<C2S_SomaQuery>(SomaQuery);
            Add<S2C_SomaInfo>(SomaInfo);
            Add<C2S_SomaDetach>(SomaDetach);
            Add<C2S_SomaAttach>(SomaAttach);
            Add<S2C_SomaResult>(SomaResult);
            Add<C2S_JewelMake>(JewelMake);
            Add<S2C_JewelResult>(JewelResult);
            Add<C2S_Enchant>(Enchant);
            Add<S2C_EnchantResult>(EnchantResult);
            Add<C2S_ItemOptionQuery>(ItemOptionQuery);
            Add<S2C_ItemOptions>(ItemOptions);
            Add<C2S_NpcHeal>(NpcHeal);
            Add<S2C_NpcHealResult>(NpcHealResult);
            Add<C2S_StorageOpen>(StorageOpen);
            Add<S2C_StorageInfo>(StorageInfo);
            Add<C2S_StorageContract>(StorageContract);
            Add<C2S_StorageMove>(StorageMove);
            Add<C2S_NpcExpand>(NpcExpand);
            Add<S2C_StorageResult>(StorageResult);
            Add<C2S_GateTicket>(GateTicket);
            Add<S2C_GateTicketResult>(GateTicketResult);
            Add<S2C_GateTickets>(GateTickets);
            Add<C2S_StorageSort>(StorageSort);

            AddSocial();   // 0x0510~ 귓속말 · 0x08xx 거래·친구·쪽지·마켓·크루 (Messages.Social.cs)
            AddMission();   // 0x0610~0x063F 미션 · 파티원 부활 (Messages.Mission.cs)
            AddQuest();    // 0x0900~ 퀘스트 (Messages.Quest.cs)
            AddPassiveTree();   // 0x0220~ 캐릭터 패시브 트리 (Messages.PassiveTree.cs)
            AddMapUi();    // 0x0110~ 시티맵·월드맵 이동 (Messages.MapUi.cs)
            AddEquip();    // 0x0360~ 장비 10칸 · 스탯 포인트 · 명예칭호 (Messages.Equip.cs)
            AddPartyMatch();   // 0x0A00~0x0A0F 파티 찾기 (원작 파티매칭, Messages.PartyMatch.cs)
            AddTutorial();   // 0x0605~0x0607 튜토리얼 고르기 · 끝 (Messages.Tutorial.cs, C1)
            AddEmote();    // 0x010A~0x010B 감정 표현 F5~F8 (Messages.Emote.cs, QA-25) · 0x0112~0x0113 채팅 입력 중 「...」 (#43)
            AddPause();    // 0x010C ESC 메뉴 멈춤 — 나만 있는 인스턴스 방 (Messages.Pause.cs, QA 47)
            AddTitleShow(); // 0x010D 머리 위 이름표 칭호 (Messages.TitleShow.cs, 피드백 5 후속)
            AddScene();    // 0x0608~0x0609 이벤트 장면 본 기록 (Messages.Scene.cs, QA-40)
            AddSafeState(); // 0x010F 퀘스트 대화 · 이벤트 장면 보호 (Messages.SafeState.cs, 사용자 지정 2026-11-30)
            AddReport();    // 0x0115~0x0116 인게임 리포트용 API 토큰 (Messages.Report.cs, 사용자 요청 2026-12-04)
        }

        static void Add<T>(ushort id)
        {
            if (s_byId.ContainsKey(id)) throw new InvalidOperationException($"msgId 0x{id:X4} 중복");
            s_byId[id] = typeof(T);
            s_byType[typeof(T)] = id;
        }

        public static IReadOnlyDictionary<ushort, Type> All => s_byId;

        public static ushort IdOf(Type t) =>
            s_byType.TryGetValue(t, out var id) ? id : throw new InvalidOperationException($"등록 안 된 메시지 {t.Name}");

        public static bool TryGetType(ushort id, out Type type) => s_byId.TryGetValue(id, out type!);

        /// <summary>메시지 → (msgId, body)</summary>
        public static (ushort Id, byte[] Body) Serialize(object message)
        {
            var t = message.GetType();
            return (IdOf(t), MemoryPackSerializer.Serialize(t, message));
        }

        /// <summary>(msgId, body) → 메시지. 모르는 id 나 깨진 body 는 null</summary>
        public static object? Deserialize(ushort id, ReadOnlySpan<byte> body)
        {
            if (!s_byId.TryGetValue(id, out var t)) return null;
            try { return MemoryPackSerializer.Deserialize(t, body); }
            catch (MemoryPackSerializationException) { return null; }
        }
    }
}
