namespace GhostX.Client.Town
{
    /// <summary>
    /// 점프 남발 요괴병기 말풍선 (JUMP2) — 근거 01.Rebuild/03.원작_동작_분석/33-2단_점프.md §4-1 (중국판 hmzy.exe).
    /// 원작: 점프 계수(+0x1fe8)가 40 을 넘으면 0x4145f0(0xd) → 0x413f00(3, 0xd) = list_armsay situation 40009,
    /// seq 는 rand() 홀짝으로 1·2 (0x414761). 문장의 %s = 캐릭터 이름 (0x4148d7 sprintf). 요괴병기가 없으면 말하지 않음 (0x41493f).
    /// 말풍선 칸은 LootFx 공용(이름표 옆 — 레벨업 · 가방 가득 · 진화와 같은 자리). 성격은 다른 말풍선과 같은 1011 기준
    /// (성격 값 +0xe84 출처 미확인 — 03 · 16 문서와 같은 사정)
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>list_armsay.xml arm type 1011 · situation 40009 (한국판 raw/interface, cp949 확인)</summary>
        static readonly string[] JumpSay1011 = { "윗 공기가 맑긴 하군요.", "%s님, 점프만 하실 겁니까?" };

        void HookJumpSay(LocalPlayer me)
        {
            if (me == null) return;
            me.HasArmPet = () => S != null && S.WeaponItemId != 0;
            me.JumpSpamSay = OnJumpSpamSay;
        }

        void OnJumpSpamSay(int seq)
        {
            if (_loot == null || S == null || S.WeaponItemId == 0) return;
            var text = JumpSay1011[seq == 2 ? 1 : 0].Replace("%s", S.Name);
            _loot.ArmSay(text);
        }
    }
}
