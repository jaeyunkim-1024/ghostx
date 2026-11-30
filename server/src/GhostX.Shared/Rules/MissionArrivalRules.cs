using System;
using System.Collections.Generic;
using System.Linq;
using GhostX.Shared.Data;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 미션 방 입장 위치 검사 · 고침 (피드백 22, 2026-11-30 — 미션 5 「루나 구출작전」 보스 방 1002 에 들어가면 루나 · 험비가 없는 칸에 갇힘).
    /// 원작: map_1002.xml rangelist = 두 칸 (게임 좌표 x −56.2 ~ −29.3 · x −100 ~ −60, 사이 3.8m x 틈 — 원작 사각형 찾기 0x558e60 은 x 여유가 없어 못 넘음).
    ///   보스 험비 · 몬스터 배치(list_mapmoblist)는 모두 앞 칸, 무대 방 첫 입장 장면 es24(원작 44)도 나를 앞 칸 끝 (−29, −1.8)에 세움 → 원작 입장 자리는 앞 칸.
    /// 리메이크: maps.csv 입장 위치(C3 입장 위치 통일 규칙 ③ 「보스에서 가장 먼 칸」)가 칸이 이어졌는지 보지 않고 맵 전체에서 골라 뒤 칸 구석 (−100, −7)이 됨 → 갇힘.
    /// 규칙(입장 위치 규칙 ③ 을 바로잡음 — 「보스에서 가장 먼 칸」은 보스와 이어진 칸 묶음 안에서): 입장 위치가 든 칸 묶음(WalkArea.Groups)에
    /// 그 방 내용(몬스터 배치 · 미션 NPC · 출구 사각형)이 하나도 없고 다른 묶음엔 있으면 결함 → 보스(없으면 내용이 가장 많은 묶음의 내용 무게중심)가 있는 묶음의
    /// 걷는 칸(출구 아닌 칸) 모서리에서 0.5m 안쪽 점 가운데 보스에서 가장 먼 점. 서버가 시작할 때 고쳐 쓰고 Error 로그(GameWorld.MissionArrival.cs) — maps.csv 를 고치면 Error 사라짐.
    /// </summary>
    public static class MissionArrivalRules
    {
        /// <summary>고친 자리를 칸 모서리에서 안쪽으로 (m) — 칸 끝에 딱 서지 않게 (원작 숫자 없음)</summary>
        public const float Inset = 0.5f;

        /// <summary>방 내용 점 (몬스터 배치 · 미션 NPC · 출구 사각형 가운데)</summary>
        public readonly struct Point
        {
            public Point(float x, float z, bool boss) { X = x; Z = z; Boss = boss; }
            public float X { get; }
            public float Z { get; }
            public bool Boss { get; }
        }

        /// <summary>
        /// 입장 위치 (x, z) 검사. 결함이면 true + 고친 자리. 칸 묶음이 하나뿐이거나 입장 묶음에 내용이 있거나 내용이 아예 없으면 false
        /// </summary>
        public static bool NeedsFix(WalkArea a, float x, float z, IReadOnlyList<Point> content, out float fx, out float fz)
        {
            fx = x; fz = z;
            if (a == null || a.Rects.Count == 0 || content.Count == 0) return false;
            var g = a.Groups();
            if (g.Distinct().Count() <= 1) return false;
            int here = a.GroupAt(g, x, z);
            var byGroup = content.GroupBy(c => a.GroupAt(g, c.X, c.Z)).ToDictionary(k => k.Key, k => k.ToList());
            if (byGroup.ContainsKey(here)) return false;
            // 보스가 있는 묶음 (보스가 여럿이면 첫 보스), 없으면 내용이 가장 많은 묶음 · 그 무게중심
            var boss = content.FirstOrDefault(c => c.Boss);
            int target;
            float bx, bz;
            if (content.Any(c => c.Boss)) { target = a.GroupAt(g, boss.X, boss.Z); bx = boss.X; bz = boss.Z; }
            else
            {
                var most = byGroup.OrderByDescending(k => k.Value.Count).ThenBy(k => k.Key).First();
                target = most.Key; bx = most.Value.Average(c => c.X); bz = most.Value.Average(c => c.Z);
            }
            float best = -1f;
            for (int i = 0; i < a.Rects.Count; i++)
            {
                var r = a.Rects[i];
                if (g[i] != target || r.Code != 0) continue;
                float ix0 = Math.Min(r.X0 + Inset, (r.X0 + r.X1) * 0.5f), ix1 = Math.Max(r.X1 - Inset, (r.X0 + r.X1) * 0.5f);
                float iz0 = Math.Min(r.Z0 + Inset, (r.Z0 + r.Z1) * 0.5f), iz1 = Math.Max(r.Z1 - Inset, (r.Z0 + r.Z1) * 0.5f);
                foreach (var (cx, cz) in new[] { (ix0, iz0), (ix0, iz1), (ix1, iz0), (ix1, iz1) })
                {
                    if (!a.IsWalkable(cx, cz)) continue;
                    float d = (cx - bx) * (cx - bx) + (cz - bz) * (cz - bz);
                    if (d > best) { best = d; fx = cx; fz = cz; }
                }
            }
            return best >= 0f;
        }
    }
}
