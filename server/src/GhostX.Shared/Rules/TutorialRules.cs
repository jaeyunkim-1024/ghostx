using System;
using System.Collections.Generic;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 튜토리얼 · 시작 스토리 (새 캐릭터 첫 접속 흐름, C1 2026-11-29) — 서버 · 클라 공용.
    /// 근거 01.Rebuild/00.설계/11-튜토리얼_시작_스토리.md (중국판 hmzy.exe 튜토리얼 이벤트 표 0x885258 · 실행 0x576430 / 0x5782bf~0x579ad9,
    /// 맵 12 몬스터 0x56f811, 통제구역 고르기 0x573a70, 튜토리얼 맵 이동 0x569f99, 한국판 문자열 s_02116~02128 · 이벤트 장면 es1~es5).
    /// 좌표: 원작 좌표 (x, y, z) → 게임 좌표 (−x, y, −z). 아래 상수는 게임 좌표로 바꿔 둠.
    /// </summary>
    public static class TutorialRules
    {
        /// <summary>11 돌연변이 1관 · 12 돌연변이 2관 · 13 옥상 · 14 통제구역 (master map_minimap)</summary>
        public const int Hall1 = 11, Hall2 = 12, Roof = 13, Control = 14;
        /// <summary>새 캐릭터 시작 맵 (원작 패킷 0x606 → 맵 11, 0x585f90)</summary>
        public const int StartMap = Hall1;
        /// <summary>튜토리얼이 끝나면 들어가는 미션 (미션 1 「상가를 구해라」 — 퀘스트 1 수락 NPC 루나 10011 이 있는 시작 방 10122, 추정)</summary>
        public const int NextMission = 1;

        public static bool IsTutorialMap(int mapId) => mapId >= Hall1 && mapId <= Control;

        // ------------------------------------------------------------------ 통제구역 요괴병기 고르기

        /// <summary>한국판 es2 배우 arms 10002 · 30001 · 50001 (중국판 exe 는 10009 · 30002 · 50001 — 한국판 원작 파일이 이김)</summary>
        public static readonly int[] ChoiceWeapons = { 10002, 30001, 50001 };
        /// <summary>셋의 자리 = es2 petpos 원작 (11,1,15) · (13,1,15) · (15,1,15) → 게임 (x, 높이, z)</summary>
        public static readonly float[][] ChoicePos = { new[] { -11f, 1f, -15f }, new[] { -13f, 1f, -15f }, new[] { -15f, 1f, -15f } };
        /// <summary>고르는 거리 (원작 숫자 없음 — D 안내 범위와 비슷하게, 결정 필요)</summary>
        public const float ChooseRange = 1.5f;
        /// <summary>서버가 받아 주는 여유 (클라 위치 지연)</summary>
        public const float ChooseSlack = 1.5f;

        /// <summary>요괴병기를 이미 골랐는지 = 장착 요괴병기가 셋 중 하나</summary>
        public static bool HasChosen(int weaponItemId) => Array.IndexOf(ChoiceWeapons, weaponItemId) >= 0;

        // ------------------------------------------------------------------ 맵 12 몬스터 (원작 0x56f811)

        /// <summary>
        /// 몬스터 62 블러디 탕 20마리 · x = rand()%30 + 30, z = rand()%6 − 3 (원작 좌표, 정수) · 방향 rand()%8 × 45°.
        /// 62 = 원작 몬스터 종류 번호(0x56f819 → 개체 +0x14 → 0x521d80 "m%05d" = 모델 m00062, 한국판 es4 배우 MOBINFO 62 와 같음) — 리메이크 62 블러디 탕과 같은 번호 공간 (확인).
        /// 단 원작 튜토리얼 몬스터는 클라 혼자 만든 몬스터라 list_mob 능력치(Lv23)를 안 씀: 0x56f820 · 0x56f82a 가 HP 10 / 최대 10 을 직접 넣음 (0x5226e0 → +0x5a4 · +0x5a8) (확인).
        /// → 리메이크(서버 몬스터)는 모습 · 이름 = 62 그대로, HP = 원작 10, 레벨 · 공격 · 방어 = Lv1 캐릭터 대상(미션 1 첫 몬스터 10001 모레 Lv1 값 — 추정, 원작 숫자 없음). (QA #20)
        /// </summary>
        public const int MonsterId = 62, MonsterCount = 20;
        /// <summary>원작 튜토리얼 몬스터 HP (0x56f820 [ebp−0x38] = 10 → 현재 · 최대 HP)</summary>
        public const int MonsterHp = 10;
        /// <summary>튜토리얼 몬스터 레벨 (원작 숫자 없음 — 새 캐릭터 Lv1 대상, 추정)</summary>
        public const int MonsterLevel = 1;
        /// <summary>공격 · 방어 · 공격 간격을 빌려 올 Lv1 몬스터 (10001 모레 — 튜토리얼 바로 다음 미션 1 방 10127 에 나옴, 추정)</summary>
        public const int MonsterStatRef = 10001;

        public static (float X, float Z, short Dir) MonsterSpot(Random rng)
        {
            int ox = rng.Next(30) + 30, oz = rng.Next(6) - 3;
            return (-ox, -oz, (short)(rng.Next(8) * 45));
        }

        // ------------------------------------------------------------------ 출구 (원작 rangelist 코드 → 0x421 처리 0x569f99)

        /// <summary>튜토리얼 출구 → 목적지 맵 (11 위층 2014 → 14 · 11 오른쪽 끝 2012 → 12 · 12 오른쪽 끝 2013 → 13 · 14 아래 1127 → 11). 아니면 0</summary>
        public static int ExitTarget(int mapId, int code)
        {
            if (mapId == Hall1 && code == 2014) return Control;
            if (mapId == Hall1 && code == 2012) return Hall2;
            if (mapId == Hall2 && code == 2013) return Roof;
            if (mapId == Control && code == 1127) return Hall1;
            return 0;
        }

        /// <summary>
        /// 출구를 지금 쓸 수 있는지 (원작 스크립트 단계): 2014 = 요괴병기 고르기 전(1104) · 2012 = 고른 뒤(1106) · 1127 = 고른 뒤(11902) · 2013 = 몬스터 다 처치(1204).
        /// 막히면 그 이유(한글), 되면 null
        /// </summary>
        public static string? ExitBlocked(int mapId, int code, bool chosen, int monstersAlive)
        {
            int to = ExitTarget(mapId, code);
            if (to == 0) return "갈 수 없는 출구";
            if (mapId == Hall1 && code == 2014 && chosen) return "이미 요괴병기를 고름";
            if ((code == 2012 || code == 1127) && !chosen) return "요괴병기를 아직 안 고름";
            if (code == 2013 && monstersAlive > 0) return $"몬스터가 {monstersAlive}마리 남음";
            return null;
        }

        /// <summary>도착 자리 (게임 좌표 · 방향). 14 → 11 = 위층 문(출구 2014 가운데), 그 밖 = 그 맵 입장 위치(maps.csv)</summary>
        public static bool ArrivalOverride(int fromMap, int toMap, out float x, out float z)
        {
            x = z = 0f;
            if (fromMap == Control && toMap == Hall1) { x = -35f; z = -4.5f; return true; }
            return false;
        }

        // ------------------------------------------------------------------ 사다리 (QA-T 2026-11-29 원작대로 다시 — 중국판 hmzy.exe)
        //   판정 개체 = 맵 11 개체 131 f_sadali_01 (tpglist 종류 2 · 투명도 0 = 안 보이는 판정 상자, 위치 (30.979, 0.993, 4.886) · 회전 y 16384 · 크기 (50, 32, 5)).
        //   보이는 사다리 = 개체 15 f_sadali_01 (원작 x 30.88~31.67 · z 3.97~5.14 · y 0.08~7.87) — 위층 건물(keepout x ≥ 30.72) 왼쪽 면에 붙어 원작 −x 쪽(화면 왼쪽)을 봄.
        //   (C1 은 뒷벽(+z)을 보고 x 29.5~30.5 에 매달려 사다리 메시와 어긋났음 — QA #3 그림)
        //   잡기 0x415010 → 0x558ab0 → 0x5450f0(위치, 방향, 탑승): 움직이다 판정 상자(회전 2 = 원작 −x 쪽으로 1m 늘림, 탑승 1.6m) 안에 들어가면 잡음 —
        //     x = 상자 maxX − 0.6 에 붙이고 방향 6(270° = 원작 +x, 사다리 쪽)을 봄. 상자 위쪽 절반에서 잡으면 y = maxY − 1.4 (위층에서 내려올 때).
        //   오르기 0x415d20: 위아래 입력(원작 이동 벡터 z = ↑ +1 · ↓ −1) × 1.0 m/초 (탑승 합체 2.4배). 입력이 없으면 그 자리에서 동작 멈춤 (0x422be0 두 번째 인자).
        //     오르는 중 판정: 위로면 상자 위 한도 = 정수(maxY, 0 쪽으로 자름) − 1.6, 아래로면 아래 한도 = minY + 0.5. 벗어나면
        //     위 = y 정수(maxY) · x maxX − 0.3 으로 옮기고 CA_HANG2JUMP(0x422030 — 위층에 올라섬) / 아래 = x 를 0.62 물러나 CA_FALL1 낙하(0x4223b0).
        //   동작 CA_CLIMBUP · CA_CLIMBDOWN (탑승 합체 _4), 옆 요괴병기 XA_CLIMBUP · XA_CLIMBDOWN (0x422be0).

        /// <summary>판정 상자 (원작 좌표 — 개체 131 모델 f_sadali_01.glb 를 원작 위치 · 회전 · 크기로 놓은 월드 상자, 0x532eb0)</summary>
        public const float LadderMinX = 30.881f, LadderMaxX = 31.077f, LadderMinY = 0.993f, LadderMaxY = 8.109f, LadderMinZ = 4.026f, LadderMaxZ = 5.011f;
        /// <summary>판정 개체 회전 y 16384 &gt;&gt; 13 = 2 (45° 단위)</summary>
        public static readonly int LadderRot = 2;   // const 면 다른 회전 갈래가 컴파일 경고(닿지 않는 코드) — 원작 0x5450f0 의 0 · 2 · 6 갈래를 그대로 둠
        /// <summary>오르기 속도 (원작 0x415d20: 이동 벡터 y = ±1 × dt) · 탑승 합체(계열 4) 배율 (fmul [0x838d60] = 2.4)</summary>
        public const float ClimbSpeed = 1.0f, ClimbMountScale = 2.4f;

        /// <summary>
        /// 원작 0x5450f0 그대로 (원작 좌표 ox · oy · oz). dir: 0 = 잡기 판정(잡히면 바라볼 방향 4 · 6 · 2 를 돌려줌), 1 = 오르는 중, −1 = 내리는 중.
        /// 상자 안이면 자리를 사다리에 붙이고 true, 밖이면 벗어난 자리(위 = 올라섬 · 아래 = 물러남)로 옮기고 false.
        /// </summary>
        public static bool LadderTest(ref float ox, ref float oy, ref float oz, ref int dir, bool mounted)
        {
            float x0 = LadderMinX, y0 = LadderMinY, z0 = LadderMinZ, x1 = LadderMaxX, y1 = LadderMaxY, z1 = LadderMaxZ;
            float cx = (x0 + x1) * 0.5f, cz = (z0 + z1) * 0.5f;
            if (Math.Abs(cx - ox) > 2f || Math.Abs(cz - oz) > 2f) return false;   // 0x545113~0x545151
            float e = mounted ? 1.6f : 1.0f;                                       // 0x545174~0x545183
            if (LadderRot == 0) z0 -= e; else if (LadderRot == 2) x0 -= e; else if (LadderRot == 6) x1 += e;
            if (dir == 1) y1 = (float)Math.Truncate(y1) - 1.6f;   // 0x5451ce (0x80039c = MSVC _ftol2, 0 쪽으로 자름)
            else if (dir == -1) y0 += 0.5f;                                                    // 0x5451f2
            bool inside = ox > x0 && ox < x1 && oy > y0 && oy < y1 && oz >= z0 && oz <= z1;
            if (inside)
            {
                if (dir == 0)
                {
                    if (LadderRot == 0) { oz = LadderMaxZ - 0.6f; dir = 4; }        // 0x54529c
                    else if (LadderRot == 2) { ox = LadderMaxX - 0.6f; dir = 6; }   // 0x5452b3
                    else if (LadderRot == 6) { ox = LadderMinX + 0.6f; dir = 2; }   // 0x5452c9
                    if ((y0 + y1) * 0.5f < oy) oy = y1 - 1.4f;                      // 0x5452dd 위쪽 절반에서 잡음
                }
                if (LadderRot == 2) ox = LadderMaxX - 0.6f; else if (LadderRot == 6) ox = LadderMinX + 0.6f;   // 0x545305
                return true;
            }
            if (dir == 1)
            {
                oy = (float)Math.Truncate(LadderMaxY);   // 자른 y1 + 1.6 (0x545349) = 8
                if (LadderRot == 0) oz += 0.3f; else if (LadderRot == 2) ox = LadderMaxX - 0.3f; else if (LadderRot == 6) ox -= 0.5f;
            }
            else if (dir == -1)
            {
                if (LadderRot == 0) oz -= 0.62f; else if (LadderRot == 2) ox -= 0.62f; else if (LadderRot == 6) ox += 0.62f;
            }
            return false;
        }

        // ------------------------------------------------------------------ 끝 (원작 1302: x ≥ 24 → 장면 es5)

        /// <summary>옥상 끝 판정 (원작 x ≥ 24 → 게임 x ≤ −24)</summary>
        public const float RoofEndX = -24f;
        /// <summary>서버가 받아 주는 여유 (m)</summary>
        public const float RoofEndSlack = 1.5f;

        // ------------------------------------------------------------------ 이벤트 스크립트 (원작 정적 표 0x885258 그대로)

        /// <summary>종류 4 = 입력 잠금 · 7 = 잠금 풀고 장면 es&lt;Value&gt; · 8 = 조건 이벤트 Code (Repeat 초마다 안내를 다시)</summary>
        public readonly struct Ev
        {
            public readonly int Type; public readonly float Time; public readonly float Repeat; public readonly int Value;
            public Ev(int type, float time, float repeat, int value) { Type = type; Time = time; Repeat = repeat; Value = value; }
        }

        static readonly Dictionary<int, Ev[]> s_script = new Dictionary<int, Ev[]>
        {
            [Hall1] = new[] { new Ev(4, 0, 0, 0), new Ev(7, 3, 0, 1), new Ev(8, 4, 5, 1101), new Ev(8, 4, 5, 1102), new Ev(8, 4, 5, 1103), new Ev(8, 4, 5, 1104), new Ev(8, 4, 5, 1105), new Ev(8, 4, 5, 1106) },
            [Control] = new[] { new Ev(4, 0, 0, 0), new Ev(7, 2, 0, 2), new Ev(8, 4, 5, 11901), new Ev(8, 4, 5, 11902) },
            [Hall2] = new[] { new Ev(4, 0, 0, 0), new Ev(7, 2, 0, 3), new Ev(8, 4, 8, 1201), new Ev(8, 4, 8, 1202), new Ev(8, 4, 20, 1203), new Ev(8, 4, 8, 1204) },
            [Roof] = new[] { new Ev(8, 2, 8, 1301), new Ev(8, 4, 8, 1302) },
        };

        public static IReadOnlyList<Ev> Script(int mapId) => s_script.TryGetValue(mapId, out var s) ? s : Array.Empty<Ev>();

        /// <summary>맵 11 두 번째 방문(요괴병기를 고름)은 1105 부터 (결정 T5 — 원작 표는 처음부터 다시 돌지만 1104 의 D 가 다시 14 로 보냄)</summary>
        public const int Hall1ReturnFrom = 1105;

        // ------------------------------------------------------------------ 한국판 문장 (StringTable s_021xx — 한국판 문자열)

        /// <summary>
        /// 안내 그림 번호(0x432520) → 문장. 한국판 문장(s_021xx)이 있으면 그것, 없으면(3 · 4 · 5) 중국판 안내 그림 tyro.png 의
        /// 같은 칸 글자를 한국어로 옮김 (메인 결정 2026-11-29 — 원작에 가장 가까움)
        /// </summary>
        public static string? GuideText(int guide)
        {
            switch (guide)
            {
                case 0: return "오른쪽으로~\n(이동:방향키, 점프:S)";   // s_02116
                case 1: return "S를 눌러 점프하세요.";                   // s_02120
                case 2: return "사다리로 올라오세요.";                   // s_02121
                case 3: return "위쪽(↑)으로 올라가세요.";               // 중국판 tyro.png 칸 3 "Move up ↑" 옮김
                case 4: return "오른쪽(→)으로 사다리에서 내리세요.";     // 중국판 tyro.png 칸 4 "Move right to leave ladder" 옮김
                case 5: return "요괴병기 가까이 가서 고르세요.";         // 중국판 tyro.png 칸 5 "Make choice by moving near Nanobot" 옮김 — 원작 한국판 용어 = 요괴병기 (QA #14, D 로 고름)
                case 6: return "TAB키를 누르세요.";                      // s_02124
                case 7: return "A키를 눌러 공격하세요.";                 // s_02125
                default: return null;
            }
        }

        public const string SayRight = "오른쪽으로...";              // s_02122 (1106)
        public const string SayGoOut = "여기서 나가요.";             // s_02123 (11902)
        public const string SayCleared = "다 처리된거 같아요.";      // s_02126 (1203)
        public const string SayRoof = "이제 옥상으로 나가요.";       // s_02127 (1204)
        public const string SayRun = "빨리 오른쪽으로 달려요.";      // s_02128 (1302)
    }
}
