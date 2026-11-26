namespace GhostX.Shared
{
    /// <summary>
    /// 클라·서버 호환성 확인용 버전 (설계 06 §3-5: Hello/HelloAck 에서 비교, 다르면 Kick).
    /// </summary>
    public static class GxVersion
    {
        /// <summary>패킷 구조가 바뀔 때마다 올린다. 1 = W5 시스템 메시지, 2 = W6 필드·이동·채팅, 3 = W8 파티·던전, 4 = W9 전투·몬스터, 5 = W10 드롭·인벤·장비·퀵슬롯, 6 = W14 운영 알림·이름 변경, 7 = 점프 MoveState.Jump·합체, 8 = 몬스터 동작 S2C_MonsterAction (원작 SIGN→ATK), 9 = BP 사냥 S2C_BpDelta, 10 = 맵 출구 C2S_UseExit (원작 D 키 입장), 12 = 사망 원작화 C2S_Revive.UseItem (부활 아이템 / 후송), 13 = 기본 공격 타격 시각 C2S_UseSkill.HitDelayMs (원작 sap atk 시각에 판정), 14 = 큐브·요혼 연성 (ItemSlotInfo.Soul, C2S_CubeCharge·CubeMake·SoulConvert, S2C_CubeResult), 15 = 원작 드롭 상자 (DropInfo 출발점·착지까지 ms, C2S_Pickup 없앰 — 서버 근접 자동 줍기), 16 = NPC 상점 C2S_ShopBuy·S2C_ShopResult·InventoryReason.Buy (원작 제노바 상점), 17 = 요괴병기 경험치·레벨 (ItemSlotInfo.ArmLevel·ArmExp, S2C_WeaponExp 0x0320), 18 = 요괴병기 진화 (C2S_EvolveWeapon 0x0321·S2C_EvolveResult 0x0322), 19 = 요괴병기 메뉴 생성·합성·관리·창고 (0x0340~0x034B, ItemSlotInfo.ArmName, 창고 container 3), 20 = 스킬 띄우기 DamageHit.KnockHeight·KnockMs (원작 넉백 패킷, 영상 xcsyicgiPtw 3:09.3 기준)</summary>
        public const int Protocol = 20;
    }
}
