using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 요괴병기 메뉴 (원작 pet_menu.xml 생성·연성·합성·관리 + NPC [요괴병기창고]) 규칙. 서버·클라 공용.
    /// 근거·출처 표: 01.Rebuild/03.원작_동작_분석/18-요괴병기_메뉴.md
    /// </summary>
    public static class ArmMenuRules
    {
        /// <summary>요괴병기 창고 = character_item container 3 (0 가방 · 1 장비 · 2 캐릭터 창고 예약)</summary>
        public const byte BankContainer = 3;
        /// <summary>창고 칸 그림 수 (원작 petbank.xml BANKSLOT1~8)</summary>
        public const int BankSlotsMax = 8;
        /// <summary>
        /// 처음 열린 칸 = 8 (전부). 원작은 2 (q_08019 "요괴병기 보관은 2개까지 가능해") — 사용자 결정 2026-12-03 「프리서버라 요괴병기 칸 다 품」:
        /// 새 캐릭터도 처음부터 8칸 (DB 기본값 migration 034, 운영 DB 기존 캐릭터는 이미 8). 창고 NPC 확장은 칸 수 ≥ BankSlotsByGold 라 늘 「더이상 확장이 불가능합니다.」(s_01557).
        /// NPC 대사(q_08019 등)의 "2개까지" · "5개까지" 는 원작 대사 그대로 둠
        /// </summary>
        public const int BankSlotsStart = BankSlotsMax;
        /// <summary>돈으로 늘릴 수 있는 끝 (원작 q_08019 "보관함을 5개까지 늘려주실 거야") — 6~8 칸은 원작 캐시 아이템 「요괴병기 창고 3칸 증가」(기간제, s_00709)</summary>
        public const int BankSlotsByGold = 5;

        /// <summary>
        /// 창고 확장 값 (원) — 지금 칸 수 → 다음 한 칸. 원작 s_01972 1500 · s_01973 2만 · s_01974 10만 (2→3→4→5 순서는 금액 오름차순 — 추정).
        /// 더 늘릴 수 없으면 −1
        /// </summary>
        public static long ExpandCost(int slots) => slots switch { 2 => 1500, 3 => 20000, 4 => 100000, _ => -1 };

        /// <summary>원작 확인 문구 (s_01972~s_01974)</summary>
        public static string ExpandAsk(int slots) => slots switch
        {
            2 => "요괴병기창고 확장 시\n1500원이 삭감됩니다.\n확장 하시겠습니까?",
            3 => "요괴병기창고 확장 시\n2만원이 삭감됩니다.\n확장 하시겠습니까?",
            4 => "요괴병기창고 확장 시\n10만원이 삭감됩니다.\n확장 하시겠습니까?",
            _ => "더이상 확장이 불가능합니다.",   // s_01557
        };

        /// <summary>
        /// 창고 → 데리고 다니는 칸: 요괴병기 레벨이 캐릭터보다 5 이상 높으면 안 됨
        /// (원작 결과 −16 s_01898 "사용자 레벨이 낮아서 요괴병기를 사용할 수 없습니다." — 중국판 같은 문자열 「不能携带等级比角色等级高5级以上的幻魔」. 경계 5 는 그 문구)
        /// </summary>
        public static bool CanCarry(int charLevel, int armLevel) => armLevel < charLevel + 5;

        /// <summary>합성: 캐릭터 레벨이 결과 요괴병기보다 3 이상 낮으면 불가 (원작 −16 s_01904)</summary>
        public static bool CanCombine(int charLevel, int resultLevel) => charLevel > resultLevel - 3;

        /// <summary>생성: 캐릭터 레벨 ≥ 원작 list_arm level (중국판 exe 0x7a9e65 → s_00506)</summary>
        public static bool CanCreate(int charLevel, ArmCreateDef c) => charLevel >= c.ReqLevel;

        /// <summary>같은 재료의 결과 중 하나 (arm_combine.csv chance %, 무기 90 : 탑승 10 — 2026-11-25 사용자 결정)</summary>
        public static int PickCombine(IReadOnlyList<ArmCombineDef> results, Random rng)
        {
            if (results.Count == 0) return 0;
            double total = results.Sum(r => (double)r.Chance);
            double x = rng.NextDouble() * total;
            foreach (var r in results)
            {
                x -= r.Chance;
                if (x < 0) return r.Result;
            }
            return results[results.Count - 1].Result;
        }

        /// <summary>미리보기에 보일 결과 = 확률이 가장 높은 것 (원작 미리보기 패킷은 결과 하나 — 중국판 exe 0x590c90, 여럿일 때 고르는 법은 추정)</summary>
        public static int PreviewCombine(IReadOnlyList<ArmCombineDef> results) =>
            results.Count == 0 ? 0 : results.OrderByDescending(r => r.Chance).ThenBy(r => r.Result).First().Result;

        /// <summary>
        /// 환원(요계로 돌려보냄) 보상 요혼 양 (요혼 1% 단위). 원작은 서버가 정함(못 찾음 — 결과 패킷에 100%·10%·1% 개수 3바이트, exe 0x58f810) →
        /// **추정**: 그 요괴병기 생성 재료의 요혼 양 그대로, 생성 재료가 없으면 원작 레벨(base level)만큼
        /// </summary>
        public static int ReleaseSoulUnits(GameData d, int weaponId)
        {
            if (d.ArmCreates.TryGetValue(weaponId, out var c))
            {
                int u = 0;
                foreach (var (item, cnt) in c.Materials)
                    if (d.Souls.TryGetValue(item, out var s)) u += s.Units * cnt;
                if (u > 0) return u;
            }
            return d.WeaponLevels.TryGetValue(weaponId, out var w) ? Math.Max(1, w.BaseLevel) : 1;
        }

        /// <summary>요혼 양 → (100%, 10%, 1%) 개수 (원작 보상 창 rebatemsg 칸 순서). 큰 순도부터 채움 (추정)</summary>
        public static (int P100, int P10, int P1) SplitSouls(int units)
        {
            int a = units / 10000; units -= a * 10000;
            int b = units / 100; units -= b * 100;
            return (a, b, units);
        }

        public enum NameCheck { Ok, Empty, TooShort, TooLong, Space, BadChar }

        /// <summary>
        /// 요괴병기 이름 (원작 s_00480~00487): 완성된 한글·영어·숫자만, 띄어쓰기 불가, 영문 14자(한글 7자)까지 (한글 = 2).
        /// 최소 길이는 원작 값 못 찾음 → 2 (영문 2자 · 한글 1자, 추정). 금지어 목록은 원작 자료에 없음
        /// </summary>
        public static NameCheck CheckName(string? name)
        {
            if (string.IsNullOrEmpty(name)) return NameCheck.Empty;
            int w = 0;
            foreach (var ch in name)
            {
                if (ch == ' ' || ch == '\t' || ch == '　') return NameCheck.Space;
                if (ch >= '가' && ch <= '힣') w += 2;
                else if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) w += 1;
                else return NameCheck.BadChar;
            }
            if (w < 2) return NameCheck.TooShort;
            if (w > 14) return NameCheck.TooLong;
            return NameCheck.Ok;
        }

        public static string NameText(NameCheck c) => c switch
        {
            NameCheck.Empty => "요괴병기 이름을 지어주세요.",                            // s_00481
            NameCheck.TooShort => "요괴병기 이름이 너무 짧습니다.",                      // s_00482
            NameCheck.TooLong => "요괴병기 이름이 너무 깁니다.\n영문14자(한글7자)까지 만들수 있습니다.",   // s_00483 + s_00484
            NameCheck.Space => "요괴병기 이름에는 띄어쓰기를 넣을 수 없습니다.",         // s_00485
            NameCheck.BadChar => "요괴병기명에는 완성된 한글 및 영어, 숫자만 사용 가능합니다.",   // s_00480
            _ => "",
        };
    }
}
