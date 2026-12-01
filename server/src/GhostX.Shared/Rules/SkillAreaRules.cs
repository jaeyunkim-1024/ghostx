using System;
using System.Collections.Generic;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>요괴병기 스킬 판정 모양 (SkillAreaRules.AreaOf)</summary>
    public enum SkillArea : byte
    {
        /// <summary>캐릭터 앞 부채꼴 (반지름 range, 각도 = 기본 공격과 같은 basic.arc_deg)</summary>
        Fan = 0,
        /// <summary>캐릭터 둘레 원 (반지름)</summary>
        Circle = 1,
        /// <summary>앞 직선 (길이 range, 폭 radius)</summary>
        Line = 2,
    }

    /// <summary>
    /// 요괴병기 스킬 타격 범위 (피드백 #35, 2026-12-01 — 근거 01.Rebuild/03.원작_동작_분석/38-기본공격_타격범위.md §5). 서버 판정 · 클라 타격 예측 공용.
    /// <para>원작(중국판 hmzy.exe, 한국판과 같은 엔진): 스킬 키 0x420020 → 0x424bb0 → 내 캐릭터면 스킬 패킷 <b>0xc1f</b>(0x42fc60) =
    /// 캐릭터 번호 · 스킬 번호 · 위치(12) · 8방향(1) · 방향 벡터(12) — 기본 공격 0xbcd 처럼 <b>대상 목록 · 대상 번호가 없음</b> → 맞는 몬스터는 원작 서버가 범위로 판정.
    /// 원작 스킬 값(master/skill.csv 13칸 · skill_list.xml · list_skillinfo.xml)에 <b>최대 타격 수 칸이 없음</b> → tuning skill.max_targets(0 = 범위 안 전부, 원작 숫자 없음).</para>
    /// <para>예전 리메이크: shape single = "가장 가까운 1마리"(atktype 0x·1x 추정 분류) · line = 폭 1.5m 직선 → 회전 스킬(질풍도 등)도 1~2마리만 맞음.</para>
    /// <para>지금: circle = 둘레 원 그대로 · <b>캐릭터 몸이 한 바퀴 이상 도는 스킬 = 둘레 원</b>(반지름 rangemax) · single = 앞 반원(반지름 rangemax) · line = 앞 직선 그대로,
    /// 모두 범위 안 전부 + 몸 겹침(basic.overlap_cm) 안은 방향과 상관없이.</para>
    /// </summary>
    public static class SkillAreaRules
    {
        /// <summary>
        /// 원작 스킬 동작에서 캐릭터 몸(Bip01)이 수평으로 한 바퀴 이상 도는 동작 → 누적 회전(도, 남 · 여 세트 c1000N · c2000N 모두 같은 쪽 — 측정:
        /// 한국판 변환 모델 02.Content/00.Blender/00.원본모델/glb/Character/_assembled_male · female.glb 의 CA_X_&lt;anim&gt; Bip01 회전, 가장 수평인 축의 방향각 누적).
        /// 질풍도 B_GAIL −1083°(= 3바퀴, 타격 3번 · 바퀴마다 한 타), 돌개바람 N_DOLGAE 720°(2바퀴 · 2타) 처럼 타격 수와 바퀴 수가 맞음.
        /// 회전 없이 앞으로 베는 동작(W_HALFMOON −136° · N_STRAIGHT −37° 등)은 여기 없음. 남녀 값이 다른 것: N_8GYHS 남 −375 / 여 −360, N_DANCE 373 / 388, N_YONG 598 / 613.
        /// </summary>
        public static readonly IReadOnlyDictionary<string, int> SpinTurnDeg = new Dictionary<string, int>
        {
            // 세검
            ["W_UPPER"] = 360,
            // 이도
            ["2_FFRYU"] = 711, ["2_TORADO"] = 627, ["2_SSANGTO"] = 360, ["2_YSBEE"] = 360,
            // 대검
            ["B_GAIL"] = -1083, ["B_CUTEVIL"] = -422, ["B_FLYTIGER"] = -360, ["B_DIABLO"] = 1800,
            // 너클
            ["N_8GYHS"] = -375, ["N_CLOUD"] = 360, ["N_DANCE"] = 373, ["N_DGWIND"] = 1140, ["N_DOLGAE"] = 720,
            ["N_DRAGON"] = 966, ["N_THUNDER"] = -360, ["N_YHGAG"] = 360, ["N_YONG"] = 598,
        };

        /// <summary>한 바퀴로 보는 최소 누적 회전(도) — 측정 오차 여유 (한 바퀴 360 의 약 95%)</summary>
        public const int SpinMinDeg = 340;

        /// <summary>원작 동작이 한 바퀴 이상 도는 스킬인가 (anim = skills.csv anim, CA_X_ 뒤)</summary>
        public static bool IsSpin(string? anim) =>
            !string.IsNullOrEmpty(anim) && SpinTurnDeg.TryGetValue(anim!, out var d) && Math.Abs(d) >= SpinMinDeg;

        /// <summary>판정 모양: circle 또는 도는 동작 = 둘레 원, line = 앞 직선, 그 밖(single) = 앞 부채꼴</summary>
        public static SkillArea AreaOf(SkillDef sk)
        {
            if (sk.Shape == SkillShape.Circle || IsSpin(sk.Anim)) return SkillArea.Circle;
            return sk.Shape == SkillShape.Line ? SkillArea.Line : SkillArea.Fan;
        }

        /// <summary>판정 거리(m, 여유 빼고): 원 = circle 이면 radius, 도는 동작이면 rangemax(range) · 부채꼴 반지름 · 직선 길이 = range</summary>
        public static float Reach(SkillDef sk) => sk.Shape == SkillShape.Circle ? sk.Radius : sk.Range;

        /// <summary>
        /// #14 (2026-12-02 사용자 확정 — 원작 근거 없음, 사용자 지정 개선): 요괴병기 스킬 거리별 데미지 배율.
        /// 캐릭터 위치 1.0 → 범위 끝 skill.falloff_min_pct ÷ 100 (40 → 0.4) 까지 <b>직선으로 고르게</b> 감소: 1 − (1 − 끝) × d, d = 거리 ÷ 판정 거리(0~1 로 자름).
        /// 원 · 부채꼴 = 캐릭터 → 대상 직선 거리 ÷ 반지름(Reach), 직선 = 앞쪽 거리(직선 방향 성분) ÷ 길이 — 옆으로 벗어난 거리는 영향 없음.
        /// 몸 겹침(basic.overlap_cm) 안 = 1.0, 지연 여유(RangeSlack)로 범위 밖에서 맞은 것 = 끝 배율. 다단 타격은 타격 순간 위치로 부름(호출 쪽).
        /// 기본 공격 계열 · 몬스터 스킬 · 요괴병기 패시브 지속 피해에는 쓰지 않음
        /// </summary>
        public static float Falloff(SkillDef sk, float px, float pz, float dirDeg, float tx, float tz, TuningDef t)
        {
            int minPct = t.SkillFalloffMinPct;
            if (minPct < 0 || minPct >= 100) return 1f;   // 없음(검사기 오류) · 100 = 감소 없음
            float dx = tx - px, dz = tz - pz;
            float overlap = BasicAttackRules.Overlap(t);
            if (dx * dx + dz * dz <= overlap * overlap) return 1f;
            float reach = Reach(sk);
            if (reach <= 0f) return 1f;
            double dist;
            if (AreaOf(sk) == SkillArea.Line)
            {
                double rad = dirDeg * Math.PI / 180.0;
                dist = dx * Math.Sin(rad) + dz * Math.Cos(rad);   // 앞쪽 성분
            }
            else dist = Math.Sqrt(dx * dx + dz * dz);
            double d = Math.Max(0.0, Math.Min(1.0, dist / reach));
            return (float)(1.0 - (1.0 - minPct / 100.0) * d);
        }

        /// <summary>
        /// 스킬 한 타에 맞는 대상 번호(목록 인덱스) — 가까운 순, skill.max_targets &gt; 0 이면 그만큼만 (0 = 범위 안 전부).
        /// 캐릭터(px,pz · 방향 dirDeg — 0 = +Z, 시계 방향), 원 · 부채꼴은 반지름 + 지연 여유(RangeSlack), 직선은 InLine 이 여유를 더함.
        /// </summary>
        public static List<int> Pick(SkillDef sk, IReadOnlyList<(float X, float Z)> targets, float px, float pz, float dirDeg, TuningDef t)
        {
            var area = AreaOf(sk);
            float reach = Reach(sk), overlap = BasicAttackRules.Overlap(t);
            var hits = new List<(int I, float D2)>();
            for (int i = 0; i < targets.Count; i++)
            {
                var p = targets[i];
                bool inside = area switch
                {
                    SkillArea.Circle => BasicAttackRules.InFan(px, pz, dirDeg, p.X, p.Z, reach + BasicAttackRules.RangeSlack, 360f, overlap),
                    SkillArea.Line => BasicAttackRules.InLine(px, pz, dirDeg, p.X, p.Z, reach, sk.Radius, overlap),
                    _ => BasicAttackRules.InFan(px, pz, dirDeg, p.X, p.Z, reach + BasicAttackRules.RangeSlack, t.BasicArcDeg, overlap),
                };
                if (!inside) continue;
                float dx = p.X - px, dz = p.Z - pz;
                hits.Add((i, dx * dx + dz * dz));
            }
            hits.Sort((a, b) => a.D2.CompareTo(b.D2));
            var r = new List<int>(hits.Count);
            foreach (var h in hits)
            {
                if (t.SkillMaxTargets > 0 && r.Count >= t.SkillMaxTargets) break;
                r.Add(h.I);
            }
            return r;
        }
    }
}
