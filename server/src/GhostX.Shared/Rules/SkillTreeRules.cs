using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 요괴병기 스킬 배우기 결과 — 원작 결과 패킷 0xFD8 의 byte 결과 그대로 (중국판 exe 0x591310, 점프표 0x591a8c).
    /// 음수 = 원작 문구 (s_01911 ~ s_01920), 양수 = 리메이크 서버 사정
    /// </summary>
    public enum SkillTreeResult : sbyte
    {
        Ok = 0,
        /// <summary>s_01911 "요괴병기 스킬 시스템 에러"</summary>
        SystemError = -1,
        /// <summary>s_01912 "잘못된 요괴병기 슬롯 입니다."</summary>
        BadWeaponSlot = -2,
        /// <summary>s_01913 "해당 스킬을 개방하기 위한 레벨이 부족합니다."</summary>
        LowLevel = -16,
        /// <summary>s_01914 "잘못된 스킬번호 입니다."</summary>
        BadSkill = -21,
        /// <summary>s_01915 "선택한 스킬 슬롯에 해당되는 스킬이 없습니다."</summary>
        NoTree = -22,
        /// <summary>s_01916 "정의되지 않은 스킬입니다."</summary>
        Undefined = -23,
        /// <summary>s_01917 "이미 등록되어 있는 스킬입니다.."</summary>
        AlreadyHave = -24,
        /// <summary>s_01918 "포인트가 부족합니다."</summary>
        NoPoints = -25,
        /// <summary>s_01919 "업그레이드가 불가능 합니다."</summary>
        CannotUpgrade = -26,
        /// <summary>s_01920 "해당 마스터리가 습득되지 않았습니다"</summary>
        NoMastery = -27,
        /// <summary>리메이크: 다른 가방 작업 중</summary>
        Busy = 1,
        /// <summary>리메이크: DB 저장 실패</summary>
        DbError = 2,
        /// <summary>리메이크: 초기화 아이템(요괴병기 스킬의 재계약)이 가방에 없음</summary>
        NoResetItem = 3,
        /// <summary>리메이크: 사망 중</summary>
        Dead = 4,
    }

    /// <summary>
    /// 요괴병기 스킬 트리 규칙 (원작). 근거 01.Rebuild/03.원작_동작_분석/21-요괴병기_스킬트리.md
    /// - 스킬 칸 8개마다 트리 하나 (weapon_skill_trees.csv). 칸에는 스킬이 하나만 있고, 트리에서 배우면 그 칸 스킬이 새 스킬로 바뀜
    ///   (원작 0x6fb2a0 = [요괴병기 칸][스킬 칸] 에 스킬 번호 하나). 2Lv·3Lv·갈래 스킬은 별도 스킬 ID
    /// - 포인트: 요괴병기 레벨 ÷ 4 (나머지 버림) 가 전체 — 중국판 exe 0x6aff11·0x6ab46e "사용 포인트 = (레벨 &gt;&gt; 2) − 남은 포인트"
    /// - 기본 스킬(원작 VISIBLE 0 칸의 1번 칸 = list_arm skill)은 레벨이 되면 저절로 열림(포인트 안 씀 — 추정, 21 문서 §3)
    /// - 리메이크 저장 = 칸마다 배운 스킬 (0 = 기본). 쓴 포인트는 저장하지 않고 지금 스킬에서 선행 스킬을 따라 올라가며 소모 포인트를 더해 계산
    /// </summary>
    public static class SkillTreeRules
    {
        /// <summary>원작 아이템 「요괴병기 스킬의 재계약」(캐시 240000003, s_00694 "현재 장착중인 요괴병기의 스킬트리를 초기화")</summary>
        public const int ResetItemId = 240000003;
        public const int Slots = 8;

        /// <summary>전체 포인트 = 요괴병기 레벨 ÷ 4 (exe 0x6aff11 shr 2)</summary>
        public static int PointsTotal(int weaponLevel) => Math.Max(0, weaponLevel) / 4;

        /// <summary>칸마다 지금 스킬 (배운 스킬, 없으면 weapon_skills.csv 기본 스킬). 길이 8</summary>
        public static int[] Effective(GameData d, int weaponId, IReadOnlyList<int>? learned)
        {
            var r = new int[Slots];
            d.WeaponSkills.TryGetValue(weaponId, out var b);
            for (int i = 0; i < Slots; i++)
            {
                int l = learned != null && i < learned.Count ? learned[i] : 0;
                r[i] = l != 0 ? l : b != null ? b[i] : 0;
            }
            return r;
        }

        static int BaseOf(GameData d, int weaponId, int slot) =>
            d.WeaponSkills.TryGetValue(weaponId, out var b) ? b[slot] : 0;

        /// <summary>칸 하나에 쓴 포인트 = 지금 스킬부터 선행 스킬을 따라 기본 스킬(또는 빈 칸) 전까지의 소모 포인트 합</summary>
        public static int SpentInSlot(GameData d, int weaponId, IReadOnlyList<int>? learned, int slot)
        {
            var tree = d.TreeOf(weaponId, slot);
            if (tree == null) return 0;
            int cur = Effective(d, weaponId, learned)[slot], bas = BaseOf(d, weaponId, slot), sum = 0;
            for (int guard = 0; cur != 0 && cur != bas && guard < 16; guard++)
            {
                var n = tree.FirstOrDefault(x => x.SkillId == cur);
                if (n == null) break;
                sum += n.Cost;
                cur = n.ReqSkill;
            }
            return sum;
        }

        public static int Spent(GameData d, int weaponId, IReadOnlyList<int>? learned)
        {
            int s = 0;
            for (int i = 0; i < Slots; i++) s += SpentInSlot(d, weaponId, learned, i);
            return s;
        }

        /// <summary>남은 포인트 (원작 미사용 포인트). 음수가 되지 않게 0 아래는 0</summary>
        public static int Remaining(GameData d, int weaponId, int weaponLevel, IReadOnlyList<int>? learned) =>
            Math.Max(0, PointsTotal(weaponLevel) - Spent(d, weaponId, learned));

        /// <summary>그 칸에서 이 스킬을 이미 가졌는지 (지금 스킬이거나 그 선행 사슬 위)</summary>
        public static bool Owned(GameData d, int weaponId, IReadOnlyList<int>? learned, int slot, int skillId)
        {
            var tree = d.TreeOf(weaponId, slot);
            int cur = Effective(d, weaponId, learned)[slot];
            for (int guard = 0; cur != 0 && guard < 16; guard++)
            {
                if (cur == skillId) return true;
                var n = tree?.FirstOrDefault(x => x.SkillId == cur);
                if (n == null) break;
                cur = n.ReqSkill;
            }
            return false;
        }

        /// <summary>
        /// 배우기 검사 (원작 서버 결과 코드). 순서: 칸·트리 → 스킬 → 이미 가짐 → 선행(업그레이드) → 레벨 → 캐릭터 마스터리 → 포인트.
        /// 순서는 원작 클라 검사(0x6b1700: 레벨 → 캐릭터 스킬 → 포인트 → 선행)와 서버 결과 코드로 맞춘 것 (서버 순서 자체는 원작 자료 없음 — 추정)
        /// </summary>
        public static SkillTreeResult Check(GameData d, int weaponId, int weaponLevel, IReadOnlyList<int>? learned, int slot, int skillId,
                                            Func<int, bool> hasCharacterSkill, out SkillTreeNodeDef? node)
        {
            node = null;
            if (slot < 0 || slot >= Slots) return SkillTreeResult.NoTree;
            var tree = d.TreeOf(weaponId, slot);
            if (tree == null) return SkillTreeResult.NoTree;
            node = tree.FirstOrDefault(x => x.SkillId == skillId);
            if (node == null) return SkillTreeResult.BadSkill;
            if (!d.Skills.ContainsKey(skillId)) return SkillTreeResult.Undefined;
            if (Owned(d, weaponId, learned, slot, skillId)) return SkillTreeResult.AlreadyHave;
            int cur = Effective(d, weaponId, learned)[slot];
            if (node.ReqSkill != cur) return SkillTreeResult.CannotUpgrade;
            if (weaponLevel < node.ReqLevel) return SkillTreeResult.LowLevel;
            if (node.ReqPassive != 0 && !hasCharacterSkill(node.ReqPassive)) return SkillTreeResult.NoMastery;
            if (Remaining(d, weaponId, weaponLevel, learned) < node.Cost) return SkillTreeResult.NoPoints;
            return SkillTreeResult.Ok;
        }

        /// <summary>배운 뒤 저장할 칸 배열 (길이 8, 0 = 기본)</summary>
        public static int[] Learn(IReadOnlyList<int>? learned, int slot, int skillId)
        {
            var r = new int[Slots];
            for (int i = 0; i < Slots; i++) r[i] = learned != null && i < learned.Count ? learned[i] : 0;
            r[slot] = skillId;
            return r;
        }

        /// <summary>
        /// 진화로 요괴병기가 바뀔 때 배운 스킬 옮기기 (원작 진화 때 처리는 서버 값 — 자료 없음, 추정):
        /// 같은 칸 번호의 새 트리에 그 스킬이 있으면 그대로, 없으면 그 칸은 기본으로 (포인트는 계산식이라 저절로 돌아옴)
        /// </summary>
        public static int[]? CarryOver(GameData d, int toWeapon, IReadOnlyList<int>? learned, out List<int> dropped)
        {
            dropped = new List<int>();
            if (learned == null) return null;
            var r = new int[Slots];
            bool any = false;
            for (int i = 0; i < Slots && i < learned.Count; i++)
            {
                if (learned[i] == 0) continue;
                var t = d.TreeOf(toWeapon, i);
                if (t != null && t.Any(x => x.SkillId == learned[i])) { r[i] = learned[i]; any = true; }
                else dropped.Add(learned[i]);
            }
            return any ? r : null;
        }

        // ------------------------------------------------------------------ 저장 형식 (character_item.arm_skills, migration 009)

        /// <summary>"0 110030104 0 0 0 0 0 0" (8개). 다 0 이면 null (= 전부 기본)</summary>
        public static string? Encode(IReadOnlyList<int>? learned)
        {
            if (learned == null || learned.All(x => x == 0)) return null;
            var r = new int[Slots];
            for (int i = 0; i < Slots && i < learned.Count; i++) r[i] = learned[i];
            return string.Join(" ", r);
        }

        /// <summary>Encode 의 반대. 비었거나 형식이 틀리면 빈 배열 (형식 오류는 errors 에)</summary>
        public static int[] Decode(string? s, out string? error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(s)) return Array.Empty<int>();
            var p = s!.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var r = new int[Slots];
            if (p.Length != Slots) { error = $"arm_skills '{s}' 는 숫자 {Slots}개여야 함"; return Array.Empty<int>(); }
            for (int i = 0; i < Slots; i++)
                if (!int.TryParse(p[i], out r[i])) { error = $"arm_skills '{s}' 에 숫자가 아닌 값"; return Array.Empty<int>(); }
            return r.All(x => x == 0) ? Array.Empty<int>() : r;
        }

        // ------------------------------------------------------------------ 창 배치 (원작 pet_skill_tree.xml + 중국판 exe 0x6adb20 · 생성자 0x6b55b9)

        /// <summary>칸 위치 표: [배치 번호][칸 번호 − 1] = 판 안 (x, y) 원작 px (exe 생성자가 +0xba0 에 채우는 값, 칸 크기 62×62)</summary>
        static readonly (int X, int Y)[][] Pos =
        {
            new[] { (41, 7) },
            new[] { (41, 7), (41, 82) },
            new[] { (41, 7), (3, 82), (78, 82) },
            new[] { (41, 7), (41, 82), (41, 160) },
            new[] { (41, 7), (3, 82), (3, 160), (78, 82) },
            new[] { (41, 7), (41, 82), (3, 160), (78, 160) },
            new[] { (41, 7), (3, 82), (3, 160), (78, 82), (78, 160) },
            new[] { (3, 7), (78, 7) },
            new[] { (3, 7), (3, 82), (78, 7) },
            new[] { (3, 7), (3, 82), (78, 7), (78, 82) },
            new[] { (3, 7), (3, 82), (3, 160), (78, 7) },
            new[] { (3, 7), (3, 82), (3, 160), (78, 7), (78, 82) },
            new[] { (3, 7), (3, 82), (3, 160), (78, 7), (78, 82), (78, 160) },
        };
        /// <summary>판(칸 묶음) 원점: x = 14 + (칸 % 4) × (156 + 2), y = 78 + (칸 / 4) × (270 + 2) (exe +0xb88~+0xb9c = 14·78·2·2·156·270)</summary>
        public const int PanelX0 = 14, PanelY0 = 78, PanelStepX = 158, PanelStepY = 272, NodeSize = 62;

        /// <summary>
        /// 트리 모양 → 배치 번호 (원작 0x6adb20 그대로). 칸 수(뿌리 포함)와 선행 없는 칸 수·갈래로 고름. 13 = 칸 없음
        /// </summary>
        public static int LayoutCode(IReadOnlyList<SkillTreeNodeDef> nodes)
        {
            int count = nodes.Count + 1;   // 원작은 INDEX 0 뿌리까지 셈
            var tops = nodes.Where(n => n.ReqSkill == 0).ToList();
            int Children(int skill) => nodes.Count(n => n.ReqSkill == skill);
            switch (count)
            {
                case 0: case 1: return 13;
                case 2: return 0;
                case 3: return tops.Count == 2 ? 7 : 1;
                case 4:
                    if (tops.Count == 2) return 8;
                    return tops.Count > 0 && Children(tops[tops.Count - 1].SkillId) == 2 ? 2 : 3;
                case 5:
                    if (tops.Count == 2) return tops.Max(n => n.Node) == 3 ? 9 : 10;
                    return tops.Count > 0 && Children(tops[tops.Count - 1].SkillId) == 2 ? 4 : 5;
                case 6: return tops.Count == 2 ? 11 : 6;
                case 7: return 12;
                default: return 13;
            }
        }

        /// <summary>판 안 칸 위치 (원작 px, 왼쪽 위). 배치에 없는 칸이면 null</summary>
        public static (int X, int Y)? NodePos(int layout, int node)
        {
            if (layout < 0 || layout >= Pos.Length || node < 1 || node > Pos[layout].Length) return null;
            return Pos[layout][node - 1];
        }
    }
}
