using System.Collections.Generic;
using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x034x 요괴병기 메뉴 (원작 pet_menu.xml 생성·연성·합성·관리 + NPC [요괴병기창고] + GX-Seed 도감 등록).
    // 근거 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md. 가방·창고 칸 변화는 따로 S2C_InventoryDelta 로 옴. 프로토콜 19.
    // 요괴병기 창고 = character_item container 3 (ArmMenuRules.BankContainer), 데리고 다니는 3칸 = 장비 칸 0(활성)·3·4(대기).

    /// <summary>요괴병기 메뉴를 염 (제노바 [요괴병기]) → S2C_ArmInfo. 메뉴 요청은 모두 그 NPC 곁에서만</summary>
    [MemoryPackable]
    public partial class C2S_ArmMenuOpen
    {
        public int NpcId { get; set; }
    }

    /// <summary>창고 열린 칸 수 + 도감에 등록한 요괴병기 (생성 탭 목록)</summary>
    [MemoryPackable]
    public partial class S2C_ArmInfo
    {
        public int BankSlots { get; set; }
        public List<int> Dogam { get; set; } = new List<int>();
    }

    /// <summary>
    /// 관리 창 칸 옮기기 (원작 petbank: 데리고 다니는 칸 ↔ 창고 칸, 창고 ↔ 창고 — 중국판 exe 결과 패킷 0x58fdb0 · 0x590100 · 0x5902f0).
    /// 대상 칸에 다른 요괴병기가 있으면 서로 바꿈. ToContainer 1 = 장비 칸(0·3·4), 3 = 창고 칸(0~7)
    /// </summary>
    [MemoryPackable]
    public partial class C2S_ArmMove
    {
        public int NpcId { get; set; }
        public long ItemUid { get; set; }
        public byte ToContainer { get; set; }
        public short ToSlot { get; set; }
    }

    /// <summary>생성 (원작 pet_create [생성] — 재료·요혼 소모, 결과는 창고 빈 칸)</summary>
    [MemoryPackable]
    public partial class C2S_ArmCreate
    {
        public int NpcId { get; set; }
        public int WeaponItemId { get; set; }
    }

    /// <summary>합성 미리보기 (원작: 재료 두 칸이 차면 결과를 물음 — exe 0x590c90 결과 int, 안 되면 s_01908)</summary>
    [MemoryPackable]
    public partial class C2S_ArmCombinePreview
    {
        public int NpcId { get; set; }
        public long UidA { get; set; }
        public long UidB { get; set; }
    }

    [MemoryPackable]
    public partial class S2C_ArmCombinePreview
    {
        public long UidA { get; set; }
        public long UidB { get; set; }
        /// <summary>0 = 합성할 수 없는 조합 (s_01908)</summary>
        public int ResultItemId { get; set; }
    }

    /// <summary>합성 (재료 두 요괴병기 사라짐 → 결과는 창고)</summary>
    [MemoryPackable]
    public partial class C2S_ArmCombine
    {
        public int NpcId { get; set; }
        public long UidA { get; set; }
        public long UidB { get; set; }
    }

    /// <summary>환원 (원작 관리 [환원] — 창고의 요괴병기를 요계로 돌려보내고 요혼 보상)</summary>
    [MemoryPackable]
    public partial class C2S_ArmRelease
    {
        public int NpcId { get; set; }
        public long ItemUid { get; set; }
    }

    /// <summary>이름 변경 (원작 관리 [이름변경] → pet_name.xml)</summary>
    [MemoryPackable]
    public partial class C2S_ArmRename
    {
        public int NpcId { get; set; }
        public long ItemUid { get; set; }
        public string Name { get; set; } = "";
    }

    /// <summary>요괴병기 창고 확장 (NPC [요괴병기창고] — 원작 패킷 0xfc9)</summary>
    [MemoryPackable]
    public partial class C2S_ArmBankExpand
    {
        public int NpcId { get; set; }
    }

    /// <summary>GX-Seed 도감 등록 (가방에서 시드 오른쪽 클릭 → s_01408 확인)</summary>
    [MemoryPackable]
    public partial class C2S_SeedRegister
    {
        public long ItemUid { get; set; }
    }

    public enum ArmAction : byte { Move = 1, Create = 2, Combine = 3, Release = 4, Rename = 5, Expand = 6, Seed = 7, Make = 8 }

    /// <summary>결과 코드. 음수 값은 원작 결과 패킷 값 그대로 (주석의 exe 주소·문자열)</summary>
    public enum ArmCode : sbyte
    {
        Ok = 0,
        /// <summary>창고 확장 완료 (exe 0x59d110 종류 1 → s_01975)</summary>
        Expanded = 1,
        /// <summary>창고 확장: 돈 모자람 (−1 s_02081)</summary>
        NoGold = -1,
        /// <summary>창고 확장: 더 못 늘림 (−2 s_01557)</summary>
        MaxSlots = -2,
        /// <summary>시드가 아님 (s_01560)</summary>
        NotSeed = -3,
        /// <summary>이미 등록된 시드 (s_02047)</summary>
        AlreadyRegistered = -4,
        /// <summary>장착한(활성) 요괴병기는 옮길 수 없음 (−7 s_01897 · 합성 s_01905)</summary>
        Equipped = -7,
        /// <summary>창고가 가득 (−8 s_01977 · 연성/합성 s_01604)</summary>
        BankFull = -8,
        /// <summary>창고에 있는 요괴병기만 (합성 s_01510 · 환원 s_00478)</summary>
        NotInBank = -9,
        /// <summary>데리고 다니는 칸이 다 참 (−11 s_01922)</summary>
        CarryFull = -11,
        /// <summary>요괴병기가 하나뿐이라 환원 불가 (s_00479)</summary>
        OnlyOne = -12,
        /// <summary>도감에 등록되지 않은 요괴병기 (−14 s_01980)</summary>
        NotRegistered = -14,
        /// <summary>재료 모자람 (−15 s_01978)</summary>
        Material = -15,
        /// <summary>레벨 (−16: 생성 s_01979 · 합성 s_01904 · 옮기기 s_01898)</summary>
        Level = -16,
        /// <summary>요혼 보상을 넣을 가방 칸 부족 (−17 s_01896)</summary>
        BagFull = -17,
        /// <summary>합성할 수 없는 조합 (s_01908)</summary>
        BadPair = -20,
        /// <summary>잠긴 창고 칸 (s_01900)</summary>
        Locked = -21,
        /// <summary>이름 규칙 위반 (s_00480~00487)</summary>
        BadName = -22,
        Busy = -100, TooFar = -101, DbError = -102, NotFound = -103, Dead = -104, BadRequest = -105,
    }

    /// <summary>요괴병기 메뉴 결과 (원작 문구·소리용)</summary>
    [MemoryPackable]
    public partial class S2C_ArmResult
    {
        public ArmAction Action { get; set; }
        public ArmCode Code { get; set; }
        /// <summary>대상·결과 요괴병기 칸</summary>
        public long ItemUid { get; set; }
        public int WeaponItemId { get; set; }
        /// <summary>환원 보상 요혼 개수 (원작 보상 창 순서: 100% · 10% · 1%)</summary>
        public int Soul100 { get; set; }
        public int Soul10 { get; set; }
        public int Soul1 { get; set; }
        /// <summary>창고 열린 칸 수 (확장 결과)</summary>
        public int BankSlots { get; set; }
        /// <summary>도감 등록·생성 목록 변화 (등록된 요괴병기)</summary>
        public int Registered { get; set; }
    }

    /// <summary>
    /// 요괴병기를 얻어 도감(character_arm_dogam)에 새로 등록됨 — 진화 · 합성 · 큐브 연성 · 드롭 · 퀘스트/미션 보상 · 상점 · 교환 · 거래 · 쪽지 · 마켓 · 관리자 지급 · 튜토리얼 고르기 등
    /// 요괴병기 아이템이 들어오는 모든 길 (서버 GameWorld.ArmDogam.cs). 클라는 메뉴를 다시 열지 않아도 J 도감 · 생성 목록에 바로 반영.
    /// 사용자 지정 2026-12-02 (이슈 #9 · 피드백 #51) — 원작 근거 없음 (원작 확인 경로는 GX-Seed 등록뿐). 프로토콜 36.
    /// </summary>
    [MemoryPackable]
    public partial class S2C_ArmDogamAdded
    {
        /// <summary>새로 등록된 요괴병기 item_id (이미 있던 것은 빠짐)</summary>
        public List<int> Weapons { get; set; } = new List<int>();
    }
}
