using System;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// NPC 대화 상자 높이 (GitHub #53, 2026-12-03 — 미션 15 150202 모야군 6.59 발코니).
    /// 원작 (중국판 hmzy.exe NPC 갱신 0x538840, 0x538a1a~0x538af0 확인): 플레이어 발이 NPC 앞 x ±1.5 · z 0.2~2.5 · **높이 NPC y − 1 ~ NPC y + 4** 안이면 말 걸 NPC.
    /// NPC y 는 배치표 npcposy 그대로(바닥에 내리지 않음 0x596d60, 기본 갱신 0x5ff280 에도 중력 없음).
    /// 원작은 NPC 가 선 물건(tpglist 종류 1 · 4 판정 개체)에 플레이어도 설 수 있어 그 높이까지 올라가 말을 검:
    ///   150202 모야군 = 발코니 개체 20 e_westwood_01(윗면 6.60, tpglist 1) — 원작 길은 현관 단 22(0.15) → 2단 점프 4.30m 로 차양 141(4.58) → 발코니.
    /// 리메이크 차이: 보이는 판정 개체는 바닥 콜라이더가 받치는데 높은 물건 윗면(발코니 · 차양)엔 콜라이더가 없고,
    /// 점프도 사용자 결정 0.90(최고 약 3.87m)이라 차양 문턱 4.28m 에 못 닿음 → 원작 자리 그대로면 대화할 자리가 0.
    /// → 리메이크 규칙: NPC 원작 높이에 리메이크가 설 바닥이 없으면(콜라이더 · 원작 칸 바닥 · 숨은 바닥 모두 ± 0.3 밖) 상자 아래 끝을
    ///   NPC 발밑 걷는 바닥(칸 바닥 · 숨은 바닥 중 NPC 높이 아래 가장 높은 것) − 1 까지 넓힘. 위 끝(NPC y + 4) · 가로 상자 · 서버 거리(수평)는 그대로.
    ///   설 바닥이 있으면 원작 그대로(NPC y − 1) — 140179 트위너 8.33(y_stand_01 콜라이더 + 사다리) · 셰랍 9.0 등은 바뀌지 않음.
    /// 전수: tools/maps/npc_talk_check.py --col (1차 NPC — 넓어지는 NPC = 150202 모야군 · 120 히파히파(카운터 0.91, 이미 대화 됨)).
    /// </summary>
    public static class NpcTalkRules
    {
        /// <summary>원작 판정 상자 윗면 ± 0.3 에 섬 (WalkArea.TpgSnap, 0x544f40) — 「그 높이에 설 바닥이 있다」 허용 차</summary>
        public const float StandTol = WalkArea.TpgSnap;

        /// <summary>
        /// 대화 상자 높이 기준 (상자 아래 끝 = 이 값 − 1). npcY = 원작 NPC 높이, colliderAtNpc = 클라가 NPC 자리에서 NPC 높이 ± StandTol 안에 바닥 콜라이더를 찾았는지.
        /// 설 바닥이 있으면 npcY (원작 그대로), 없으면 NPC 발밑 걷는 바닥(칸 바닥 · 숨은 바닥 중 npcY + StandTol 이하 가장 높은 것), 칸 밖이면 npcY
        /// </summary>
        public static float TalkFloorY(WalkArea area, float x, float npcY, float z, bool colliderAtNpc)
        {
            if (colliderAtNpc || area == null || area.Rects.Count == 0) return npcY;
            float below = float.NegativeInfinity;
            foreach (var r in area.Rects)
            {
                if (!r.Contains(x, z)) continue;
                if (Math.Abs(r.Floor - npcY) <= StandTol) return npcY;
                if (r.Floor <= npcY && r.Floor > below) below = r.Floor;
            }
            float hidden = area.HiddenFloor(x, z, npcY);
            if (!float.IsNegativeInfinity(hidden))
            {
                if (Math.Abs(hidden - npcY) <= StandTol) return npcY;
                if (hidden > below) below = hidden;
            }
            return float.IsNegativeInfinity(below) ? npcY : below;
        }

        /// <summary>발 높이 feetY 가 대화 상자 높이 안인지 — 아래 끝 min(기준, NPC y) − 1 · 위 끝 NPC y + 4 (원작 0x838a4c · 0x838a40)</summary>
        public static bool InHeight(float feetY, float npcY, float talkFloorY) =>
            feetY >= Math.Min(talkFloorY, npcY) - 1f && feetY <= npcY + 4f;
    }
}
