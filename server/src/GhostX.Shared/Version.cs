namespace GhostX.Shared
{
    /// <summary>
    /// 클라·서버 호환성 확인용 버전 (설계 06 §3-5: Hello/HelloAck 에서 비교, 다르면 Kick).
    /// </summary>
    public static class GxVersion
    {
        /// <summary>패킷 구조가 바뀔 때마다 올린다. 1 = W5 시스템 메시지, 2 = W6 필드·이동·채팅, 3 = W8 파티·던전, 4 = W9 전투·몬스터, 5 = W10 드롭·인벤·장비·퀵슬롯, 6 = W14 운영 알림·이름 변경, 7 = 점프 MoveState.Jump·합체, 8 = 몬스터 동작 S2C_MonsterAction (원작 SIGN→ATK), 9 = BP 사냥 S2C_BpDelta, 10 = 맵 출구 C2S_UseExit (원작 D 키 입장), 12 = 사망 원작화 C2S_Revive.UseItem (부활 아이템 / 후송), 13 = 기본 공격 타격 시각 C2S_UseSkill.HitDelayMs (원작 sap atk 시각에 판정), 14 = 큐브·요혼 연성 (ItemSlotInfo.Soul, C2S_CubeCharge·CubeMake·SoulConvert, S2C_CubeResult), 15 = 원작 드롭 상자 (DropInfo 출발점·착지까지 ms, C2S_Pickup 없앰 — 서버 근접 자동 줍기), 16 = NPC 상점 C2S_ShopBuy·S2C_ShopResult·InventoryReason.Buy (원작 제노바 상점), 17 = 요괴병기 경험치·레벨 (ItemSlotInfo.ArmLevel·ArmExp, S2C_WeaponExp 0x0320), 18 = 요괴병기 진화 (C2S_EvolveWeapon 0x0321·S2C_EvolveResult 0x0322), 19 = 요괴병기 메뉴 생성·합성·관리·창고 (0x0340~0x034B, ItemSlotInfo.ArmName, 창고 container 3), 20 = 스킬 띄우기 DamageHit.KnockHeight·KnockMs (원작 넉백 패킷, 영상 xcsyicgiPtw 3:09.3 기준), 21 = 2026-11-28 공통 통합 (요괴병기 스킬트리 ItemSlotInfo.ArmSkills·0x0350~52 · 캐릭터 패시브 0x0220~23 · 맵 UI 0x0110~11·SystemNotice.Color · 장비·스탯·칭호 0x0360~69·S2C_AuthResult.Equip · 가방 C2S_BagMove 0x0370 · 소셜 0x0510~·0x0800~ · 미션 0x0610~18·DungeonResultCode · NPC 기능 0x0710~25·InventoryReason 7·8 · 퀘스트 0x0900~0A · 2단 점프 MoveState.Jump2), 22 = 2026-11-28 결정 반영 (CharEquipInfo.ResetUsed · S2C_CharSheet.StartStat · InventoryReason.Mission 31 · 가방/창고 90칸 · 강화 내구력 · 요괴병기 패시브), 23 = 2026-11-29 (파티매칭 0x0A00~02 · PartyResultCode.Matching · S2C_QuestList.Offered · ContentPhase · SkillFailReason.InAir), 24 = 2026-11-29 (C2S_PassiveReset.ByCount · S2C_PassiveInfo.ResetsLeft · CharEquipInfo.PassiveResetUsed — 스킬트리 초기화 단추), 25 = 2026-11-29 1차 2단계 (튜토리얼 0x0605~0x0607 C2S/S2C 고르기 · 결과 · 끝), 26 = 2026-11-29 3-2 QA (C2S_Move.Y 발 높이 — 원작 3D keepout 판정), 27 = 2026-11-29 3-2 QA 25 · 27 (MoveState.Dash · 감정 표현 C2S/S2C_Emote · 대쉬 공격 스킬 3004~3007)</summary>
        public const int Protocol = 27;
    }
}
