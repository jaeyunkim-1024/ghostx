using MemoryPack;

namespace GhostX.Shared.Net
{
    // 0x032x 요괴병기 경험치·레벨. 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md

    /// <summary>
    /// 요괴병기가 경험치를 받음 (처치 1회 = 1개). 원작 처치 구슬 패킷(중국판 exe 0x59de20: int 양, int 몬스터, byte 출발 종류) +
    /// 레벨업 패킷(0x58f140 종류 3: 칸, 새 레벨, 현재·최대 경험치, 진화 가능)을 하나로 묶음.
    /// 클라는 녹색 구슬을 몬스터 자리(FromMonster) 또는 내 자리에서 띄우고, 구슬이 닿을 때 경험치를 올려 보이며
    /// 레벨이 오르는 구슬이 닿는 순간 레벨업 연출을 한다. Level·Exp·Need 는 다 더한 뒤 서버 값.
    /// </summary>
    [MemoryPackable]
    public partial class S2C_WeaponExp
    {
        /// <summary>경험치를 받은 요괴병기 (장비 칸 0 = 활성 칸의 item_uid)</summary>
        public long ItemUid { get; set; }
        public int WeaponItemId { get; set; }
        /// <summary>이번에 받은 양</summary>
        public int Amount { get; set; }
        /// <summary>구슬이 출발할 몬스터 엔티티 (0 = 내 자리)</summary>
        public long MonsterEntityId { get; set; }
        /// <summary>받기 전 레벨·이번 레벨 쌓인 양·필요량 (구슬이 닿을 때마다 이 값에서 더해 보임)</summary>
        public short FromLevel { get; set; }
        public long FromExp { get; set; }
        public long FromNeed { get; set; }
        /// <summary>받은 뒤 값 (Need 0 = 최고 레벨)</summary>
        public short Level { get; set; }
        public long Exp { get; set; }
        public long Need { get; set; }
    }

    /// <summary>
    /// 진화 요청 — 원작 userbar 초록 원 단추(BTN_EVOLUTION) → 패킷 0x101b (int 1) (중국판 exe 0x745561 → 0x4a69e0).
    /// 활성 칸 요괴병기를 원작 진화 표(weapon_levels.csv evolve_to)대로 바꿈. 재료 없음, 확률 100%
    /// </summary>
    [MemoryPackable]
    public partial class C2S_EvolveWeapon { }

    public enum EvolveResult : byte
    {
        /// <summary>원작 결과 0 = 성공 (이벤트 장면 8888 + "요괴병기 진화 성공")</summary>
        Ok = 0,
        /// <summary>원작 결과 2 = "사망 시에는 진화가 불가능합니다."</summary>
        Dead = 2,
        NoWeapon = 3, NotEvolvable = 4, Busy = 5, DbError = 6,
    }

    /// <summary>진화 결과 (원작 0x591c40: byte 결과, 성공이면 int 진화 전·후 요괴병기 → 장면 8888 의 배우·문구 %E·%R). 가방 변화는 InventoryDelta(Equip)</summary>
    [MemoryPackable]
    public partial class S2C_EvolveResult
    {
        public EvolveResult Result { get; set; }
        public long ItemUid { get; set; }
        public int FromItemId { get; set; }
        public int ToItemId { get; set; }
    }
}
