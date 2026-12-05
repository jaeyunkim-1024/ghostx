using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// F-05 (게시판 #89, 2026-12-05): 원작 모델에 걷기 동작이 없는 몬스터는 제자리 (이동 0).
    /// 근거: 01.Rebuild/03.원작_동작_분석/03-몬스터_전투_UI.md — 수레바퀴 m00083 · m00118 · m00119, 빼마 대포 m00117, 피망치 로기통 m00116 은
    /// 한국판 · 중국판 sap 클립이 MA_STAND · MA_WARMODE · MA_ATKD · MA_KO 뿐 (걷기 · 달리기 없음). 리메이크 monsters.csv move_speed 3.0 은 추정값이라
    /// 미션 14 생명의 수레바퀴(140083)가 캐릭터를 따라다니다 하이잭 형제 범위 공격에 같이 죽었음.
    /// monsters.csv 는 검사기가 move_speed &gt; 0 을 요구하고 생성기로 다시 만들 수 없어(밸런스 후처리) 데이터 대신 서버 이동에서 0 으로 봄. 공격은 11-29 결정대로 그대로
    /// </summary>
    public static class MonsterMoveRules
    {
        /// <summary>걷기 동작이 없는 원작 몬스터 모델</summary>
        public static readonly HashSet<string> NoWalkModels = new HashSet<string> { "m00083", "m00116", "m00117", "m00118", "m00119" };

        /// <summary>서버 이동에 쓰는 속도 (걷기 동작 없는 모델 = 0)</summary>
        public static float Speed(MonsterDef m) => NoWalkModels.Contains(m.Model) ? 0f : m.MoveSpeed;
    }
}
