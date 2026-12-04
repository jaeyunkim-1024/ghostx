using System.Collections.Generic;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 같은 맵 안 「D 이동한다」 복귀 칸 (GitHub #40, 2026-12-05 사용자 결정 — **원작에 없는 리메이크 추가**).
    /// 미션 9 빌딩 옥상 90149: 동쪽 지붕(바닥 44, 히든 퀘스트 200 트위너 91012 · 입장 자리)에서 서쪽(가운데 지붕 38.31 → 루나 91011 지붕 37.38)으로는 내려가기만 하면 되지만,
    /// 루나에게 195 를 받고 트위너로 돌아가는 길은 가운데 지붕 동쪽 난간 윗면(40.04)에서 2단 점프로 44 지붕까지 3.64m 이상이 필요 —
    /// 리메이크 점프 JumpHeightScale 0.90(2단 최대 ≈ 3.87m, 12-01 사용자 결정)으로는 여유 0.23m 라 빠듯함.
    /// 원작은 점프 1.0 배라 넉넉했을 것으로 봄(추정). NPC 자리는 원작 그대로 두고, 가운데 지붕 동쪽 끝(난간 근처)에서 D 로 트위너 근처로 옮겨 줌.
    /// 맵 이동이 아니라 같은 방 안 자리 이동 — 서버(GameWorld.InMapHop)가 자리를 바꾸고 S2C_MoveCorrect 로 알림, 클라(TownController.Exits)는 출구와 같은 D 안내 · 페이드.
    /// 길바닥(높이 0 · −4, 떨어진 자리)에서 올라오는 칸은 원작에 없어 만들지 않음 (사용자 결정 — 보고만).
    /// 표 검사: GhostX.Shared.Tests Issue40RoofHopTests (출발 칸이 가운데 지붕 칸 안 · 도착이 44 지붕 칸 안 · 걷는 곳 · 트위너 근처).
    /// </summary>
    public static class InMapHopRules
    {
        /// <summary>복귀 칸 하나: 맵 · 코드(C2S_UseExit 에 실어 보냄, 원작 출구 코드와 안 겹치게 9000 대) · 출발 사각형(x · z) · 출발 발 높이 하한 · 도착 자리</summary>
        public sealed class Hop
        {
            public int MapId;
            public int Code;
            public float X0, X1, Z0, Z1;
            /// <summary>출발 발 높이 하한 (m) — 같은 x · z 아래 길바닥(0 · −4)에서는 안 됨</summary>
            public float MinFeetY;
            public float ToX, ToZ;
            /// <summary>로그 · 문서용 한글 설명</summary>
            public string Note = "";

            public bool Contains(float x, float z, float slack) => x >= X0 - slack && x <= X1 + slack && z >= Z0 - slack && z <= Z1 + slack;
        }

        /// <summary>복귀 칸 코드 시작 (원작 출구 코드는 1000 · 2000 · 4000 대 + 맵 끝 세 자리 → 9000 대는 안 겹침)</summary>
        public const int CodeBase = 9000;

        /// <summary>안내 판정 여유 (m) — 출구 안내(TownController.Exits ExitPromptSlack)와 같음</summary>
        public const float PromptSlack = 0.3f;

        /// <summary>서버 판정 여유 (m) — 클라 위치 지연 대비 (GameWorld ExitSlack 과 같음)</summary>
        public const float ServerSlack = 1.5f;

        public static readonly IReadOnlyList<Hop> All = new[]
        {
            // 90149 가운데 지붕(칸 x −66.8 ~ −36.8, 바닥 38.31) 동쪽 끝 4m + 동쪽 난간(keepout x −38.881 ~ −36.281, 윗면 40.04) 위 →
            // 동쪽 지붕(칸 x −32.8 ~ 6, 바닥 44) 입장 자리(maps.csv spawn −8.5, −20.0) 서쪽 옆 = 트위너 91012 (−6.09, −20.79) 에서 약 3.6m
            new Hop
            {
                MapId = 90149, Code = 9001, X0 = -41f, X1 = -36.3f, Z0 = -21f, Z1 = 0f, MinFeetY = 37.8f,
                ToX = -9.5f, ToZ = -19.5f, Note = "미션 9 빌딩 옥상 가운데 지붕 동쪽 끝 → 동쪽 지붕 트위너 근처 (#40)",
            },
        };

        /// <summary>지금 자리 · 발 높이에서 쓸 수 있는 복귀 칸 (없으면 null)</summary>
        public static Hop? Near(int mapId, float x, float z, float feetY, float slack)
        {
            foreach (var h in All)
                if (h.MapId == mapId && feetY >= h.MinFeetY && h.Contains(x, z, slack)) return h;
            return null;
        }

        /// <summary>그 맵의 그 코드 복귀 칸 (없으면 null)</summary>
        public static Hop? Of(int mapId, int code)
        {
            foreach (var h in All)
                if (h.MapId == mapId && h.Code == code) return h;
            return null;
        }

        /// <summary>복귀 칸 코드인지 (출구 코드와 구분)</summary>
        public static bool IsHopCode(int code) => code >= CodeBase && code < CodeBase + 1000;
    }
}
