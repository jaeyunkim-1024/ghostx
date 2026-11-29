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

        /// <summary>몬스터 62 블러디 탕 20마리 · x = rand()%30 + 30, z = rand()%6 − 3 (원작 좌표, 정수) · 방향 rand()%8 × 45°</summary>
        public const int MonsterId = 62, MonsterCount = 20;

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

        // ------------------------------------------------------------------ 사다리 (맵 11 개체 131 f_sadali_01 = tpglist 종류 2, 원작 (30.98, 0.99, 4.89))

        /// <summary>
        /// 사다리 잡는 자리 = 원작 1102 조건 (29 ≤ x ≤ 31, z ≥ 3.36) → 게임 x −31~−29, z ≤ −3.36. 위층 높이 = rangelist 2014 높이 7.65.
        /// 오르내리기 속도 3.0 = 중국판 exe 사다리 시작 0x422be0 의 0x5fd360(0, 3.0) (속도로 봄 — 추정). 동작 CA_CLIMBUP · CA_CLIMBDOWN (0x422c21 · 0x422c3d)
        /// </summary>
        public const float LadderX0 = -31f, LadderX1 = -29f, LadderZMax = -3.36f, LadderTopY = 7.65f, ClimbSpeed = 3.0f;
        /// <summary>위층에 내리는 자리 (원작 1103 조건 x &gt; 31 쪽, 위층 칸 가장자리 — 추정)</summary>
        public const float LadderLeaveX = -32f;

        public static bool AtLadder(float x, float z) => x >= LadderX0 && x <= LadderX1 && z <= LadderZMax;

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
                case 5: return "나노봇 가까이 가서 고르세요.";           // 중국판 tyro.png 칸 5 "Make choice by moving near Nanobot" 옮김 (D 로 고름)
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
