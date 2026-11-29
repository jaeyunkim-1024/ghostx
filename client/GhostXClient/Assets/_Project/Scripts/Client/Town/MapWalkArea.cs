using System;
using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 원작 맵 판정 (설계 06 "맵 충돌: 원본 XML rangelist + keepoutlist 그대로, 안 A").
    /// 값은 메뉴 GhostX/Map/마을 조립 이 맵 xml 에서 채운다 — 서버용 data/maps/map_&lt;id&gt;_walk.json 과 같은 규칙·같은 좌표(게임 좌표 = 원작 x·z 부호 반대).
    /// - 걷는 곳 = rangelist 사각형 중 하나 안 (출구 사각형 포함) 이고 keepout 상자 안이 아님 (keepout 의미는 추정: 계단·단차 막기)
    /// 판정 자체는 서버(W10)와 같은 공용 GhostX.Shared.Data.WalkArea 를 쓴다 — 이 컴포넌트는 프리팹에 넣어 둔 재료 값.
    /// 내 캐릭터는 여기 맞춰 미리 막아서 서버 MoveCorrect 가 나오지 않게 한다.
    /// </summary>
    public sealed class MapWalkArea : MonoBehaviour
    {
        [Serializable]
        public struct Rect2
        {
            public float X0, X1, Z0, Z1;
            /// <summary>0 = 걷는 곳, 그 외 = 원작 출구 코드 (2000+맵 = 문, 4000+맵 = 시티맵 등 — 추정)</summary>
            public int Code;
            /// <summary>원작 rangelist 마지막 값 = 그 사각형의 원작 바닥 높이 (이름과 달리 기울기 아님 — 06-카메라.md §9, 중국판 exe 사각형 찾기의 바닥 높이 조건). 직렬화 이름이라 그대로 둠</summary>
            public float Slope;
            public bool Contains(float x, float z) => x >= X0 && x <= X1 && z >= Z0 && z <= Z1;
        }

        [Serializable]
        public struct Box
        {
            public Vector3 Min, Max;
            public bool ContainsXZ(float x, float z) => x >= Min.x && x <= Max.x && z >= Min.z && z <= Max.z;
        }

        public int MapId;
        public List<Rect2> Rects = new List<Rect2>();
        /// <summary>평면 판정용 상자 (C4: 겹친 사각형 바닥의 몸 높이와 겹치는 것만 사각형 안쪽으로 자름 — export_map_walk "keepouts")</summary>
        public List<Box> Keepouts = new List<Box>();
        /// <summary>
        /// 원작 keepout 상자 그대로 (자르지 않음 — export_map_walk "keepouts3d", QA-T 2026-11-29). 내 캐릭터 이동 높이 판정(원작 0x68adc0)은 이것으로.
        /// 비어 있으면 이 기능 전에 조립된 프리팹 → 잘린 상자로 대신하고 Error 한 번 (맵 다시 조립)
        /// </summary>
        public List<Box> Keepouts3D = new List<Box>();
        /// <summary>원작 bgcolor (참고)</summary>
        public Color BackgroundColor = Color.black;
        /// <summary>원작 caminfo 원문 (참고, 해석 추정)</summary>
        public List<string> CamInfo = new List<string>();

        public static MapWalkArea Current { get; private set; }

        /// <summary>판정은 서버와 같은 공용 클래스 (GhostX.Shared.Data.WalkArea) — 여기 값은 그 재료</summary>
        GhostX.Shared.Data.WalkArea _shared;

        void OnEnable() { Current = this; _shared = null; }
        void OnDisable() { if (Current == this) Current = null; }

        /// <summary>프리팹에 직렬화된 사각형·상자 → 공용 판정 객체 (처음 쓸 때 한 번)</summary>
        public GhostX.Shared.Data.WalkArea Shared
        {
            get
            {
                if (_shared != null) return _shared;
                var rects = new List<GhostX.Shared.Data.WalkArea.Rect>(Rects.Count);
                foreach (var r in Rects)
                    rects.Add(new GhostX.Shared.Data.WalkArea.Rect { X0 = r.X0, X1 = r.X1, Z0 = r.Z0, Z1 = r.Z1, Code = r.Code });
                // 튜토리얼 keepout 예외(C1)는 없앰 — 원작 keepout = 높이 있는 3D 상자 (QA-T 2026-11-29, 서버 Walkable 과 같은 Shared 규칙)
                var boxes = new List<GhostX.Shared.Data.WalkArea.Box>(Keepouts.Count);
                foreach (var b in Keepouts) boxes.Add(ToShared(b));
                _shared = new GhostX.Shared.Data.WalkArea(MapId, rects, boxes);
                foreach (var b in Keepouts3D) _shared.Keepouts3D.Add(ToShared(b));
                if (Keepouts3D.Count == 0 && Keepouts.Count > 0 && s_no3dLogged.Add(MapId))
                    Debug.LogError($"[GhostX] 맵 {MapId}: 원작 keepout 상자(Keepouts3D)가 프리팹에 없음 — 이 기능 전에 조립된 맵이라 높이 판정이 잘린 상자로 동작 (위층 밑 · 상자 위 서기가 원작과 다를 수 있음). "
                                   + "GhostX/Map/맵 일괄 조립 으로 이 맵을 다시 조립하세요.");
                return _shared;
            }
        }

        static readonly HashSet<int> s_no3dLogged = new HashSet<int>();

        static GhostX.Shared.Data.WalkArea.Box ToShared(Box b) => new GhostX.Shared.Data.WalkArea.Box
        {
            MinX = Mathf.Min(b.Min.x, b.Max.x), MaxX = Mathf.Max(b.Min.x, b.Max.x),
            MinY = Mathf.Min(b.Min.y, b.Max.y), MaxY = Mathf.Max(b.Min.y, b.Max.y),
            MinZ = Mathf.Min(b.Min.z, b.Max.z), MaxZ = Mathf.Max(b.Min.z, b.Max.z),
        };

        /// <summary>서버와 같은 평면 규칙: 사각형(출구 포함) 하나 안 && keepout 상자 밖. 판정 자료가 없는 맵은 어디든 허용</summary>
        public bool IsWalkable(float x, float z) => Rects.Count == 0 || Shared.IsWalkable(x, z);

        /// <summary>
        /// 서버 이동 검증과 같은 높이 규칙 (Shared WalkArea.IsWalkable(x, z, feetY) — 원작 0x68adc0): 발 높이가 keepout 상자 MinY − 0.8 ~ MaxY − 0.3 이면 벽.
        /// 턱은 땅에서 막히고 점프로 발이 윗면 − 0.3 을 넘으면 들어가 올라섬, 위층 건물 밑은 막힘
        /// </summary>
        public bool IsWalkable(float x, float z, float feetY) => Rects.Count == 0 || Shared.IsWalkable(x, z, feetY);

        /// <summary>keepout 상자 윗면 바닥 (발 높이 기준, 없으면 −∞) — Shared WalkArea.KeepoutFloor</summary>
        public float KeepoutFloor(float x, float z, float feetY) => Rects.Count == 0 ? float.NegativeInfinity : Shared.KeepoutFloor(x, z, feetY);

        /// <summary>입장 · 도착 자리에서 설 높이 (상자 안이면 그 윗면) — Shared WalkArea.StandHeight</summary>
        public float StandHeight(float x, float z, float groundY) => Rects.Count == 0 ? groundY : Shared.StandHeight(x, z, groundY);

        /// <summary>발 높이에서 벽인 상자 안이면 옆면 밖으로 (Shared WalkArea.PushOut — 원작 0x68adc0). 옮겼으면 true</summary>
        public bool PushOut(ref Vector3 p, float feetY)
        {
            if (Rects.Count == 0) return false;
            float x = p.x, z = p.z;
            if (!Shared.PushOut(ref x, ref z, feetY)) return false;
            p.x = x; p.z = z;
            return true;
        }

        /// <summary>from→to 이동을 걷는 곳 안으로 (평면 규칙): 막히면 x·z 축 하나씩 미끄러지기, 그래도 막히면 제자리</summary>
        public Vector3 Slide(Vector3 from, Vector3 to)
        {
            if (IsWalkable(to.x, to.z)) return to;
            if (IsWalkable(to.x, from.z)) return new Vector3(to.x, to.y, from.z);
            if (IsWalkable(from.x, to.z)) return new Vector3(from.x, to.y, to.z);
            return new Vector3(from.x, to.y, from.z);
        }

        /// <summary>from→to 이동을 높이 규칙(발 높이 feetY)으로 — 내 캐릭터 (LocalPlayer). 막히면 축 하나씩 미끄러지기</summary>
        public Vector3 Slide(Vector3 from, Vector3 to, float feetY)
        {
            if (IsWalkable(to.x, to.z, feetY)) return to;
            if (IsWalkable(to.x, from.z, feetY)) return new Vector3(to.x, to.y, from.z);
            if (IsWalkable(from.x, to.z, feetY)) return new Vector3(from.x, to.y, to.z);
            return new Vector3(from.x, to.y, from.z);
        }

        /// <summary>걷는 곳 밖이면 가장 가까운 걷는 사각형 안쪽 점 (입장 위치가 맵 밖일 때)</summary>
        public Vector3 NearestWalkable(Vector3 p)
        {
            if (IsWalkable(p.x, p.z) || Rects.Count == 0) return p;
            float best = float.MaxValue;
            Vector3 result = p;
            const float inset = 0.2f;
            foreach (var r in Rects)
            {
                if (r.Code != 0) continue;
                var x = Mathf.Clamp(p.x, Mathf.Min(r.X0 + inset, r.X1), Mathf.Max(r.X1 - inset, r.X0));
                var z = Mathf.Clamp(p.z, Mathf.Min(r.Z0 + inset, r.Z1), Mathf.Max(r.Z1 - inset, r.Z0));
                var d = (x - p.x) * (x - p.x) + (z - p.z) * (z - p.z);
                if (d < best && IsWalkable(x, z)) { best = d; result = new Vector3(x, p.y, z); }
            }
            return result;
        }
    }

    /// <summary>
    /// 지면 높이: 맵 바닥 조각(레이어 MapGround, 메시 콜라이더)에 위에서 아래로 레이를 쏜다. 맞는 게 없으면 0.
    /// 서버는 평면 x·z 만 보고 높이는 클라가 계산 (설계 §3-4 좌표).
    /// </summary>
    public static class GroundHeight
    {
        public const string LayerName = "MapGround";
        /// <summary>현재 높이보다 이만큼 위에서 쏜다 (천장·간판에 걸리지 않을 만큼 낮게, 턱은 넘을 만큼)</summary>
        public const float StepUp = 1.2f;
        static int s_mask = -2;

        static int Mask
        {
            get
            {
                if (s_mask == -2)
                {
                    var layer = LayerMask.NameToLayer(LayerName);
                    s_mask = layer >= 0 ? 1 << layer : 0;
                }
                return s_mask;
            }
        }

        /// <summary>진단용: Sample 과 같은 레이로 맞은 바닥 콜라이더 이름 (없으면 null → Sample 은 0 을 돌려줌)</summary>
        public static string ProbeName(float x, float z, float currentY)
        {
            if (Mask == 0) return "(MapGround 레이어 없음)";
            if (Physics.Raycast(new Vector3(x, currentY + StepUp, z), Vector3.down, out var hit, StepUp + 30f, Mask, QueryTriggerInteraction.Ignore)) return hit.collider.name;
            if (Physics.Raycast(new Vector3(x, currentY + 30f, z), Vector3.down, out hit, 60f, Mask, QueryTriggerInteraction.Ignore)) return hit.collider.name + " (위에서 다시)";
            return null;
        }

        /// <summary>
        /// originY 에서 아래로 maxDist 만큼 바닥 콜라이더를 찾음 (Error 없음). 공중(점프 · 낙하) 중 발 위 조금에서 쏴 발밑 바닥만 찾을 때 (LocalPlayer — QA-T).
        /// 맞으면 true
        /// </summary>
        public static bool TrySample(float x, float z, float originY, float maxDist, out float y)
        {
            y = 0f;
            if (Mask == 0) return false;
            if (!Physics.Raycast(new Vector3(x, originY, z), Vector3.down, out var hit, maxDist, Mask, QueryTriggerInteraction.Ignore)) return false;
            y = hit.point.y;
            return true;
        }

        public static float Sample(float x, float z, float currentY)
        {
            if (Mask != 0)
            {
                var origin = new Vector3(x, currentY + StepUp, z);
                if (Physics.Raycast(origin, Vector3.down, out var hit, StepUp + 30f, Mask, QueryTriggerInteraction.Ignore))
                    return hit.point.y;
                // 발밑에 바닥이 없으면(맵 가장자리) 높은 곳에서 한 번 더
                if (Physics.Raycast(new Vector3(x, currentY + 30f, z), Vector3.down, out hit, 60f, Mask, QueryTriggerInteraction.Ignore))
                    return hit.point.y;
            }
            // 바닥 콜라이더가 없음 = 맵 조립 결함 (2026-11-27 전 던전 10010004 가 전부 이랬음 → 보이는 바닥과 상관없이 0 에 섰음).
            // 몰래 0 을 쓰지 않고 오류를 남긴 뒤, 원작 판정 사각형의 바닥 높이(rangelist)로 세움
            float y = 0f;
            var area = MapWalkArea.Current;
            bool inRect = false;
            if (area != null)
                foreach (var r in area.Rects)
                    if (r.Contains(x, z) && (!inRect || r.Slope > y)) { y = r.Slope; inRect = true; }
            int mapId = area != null ? area.MapId : 0;
            if (inRect && s_noGroundLogged.Add(mapId))
                Debug.LogError($"[GhostX] 바닥 콜라이더 없음: 맵 {mapId} ({x:F2}, {z:F2}) — 원작 바닥 높이 {y:0.00}m 로 세움. "
                               + (Mask == 0 ? $"'{LayerName}' 레이어가 없음." : "GhostX/Map 조립 메뉴로 그 맵을 다시 조립하고 씬 만들기를 다시 실행하세요 (tools/maps/floor_check.py 로 확인)."));
            return y;
        }

        static readonly System.Collections.Generic.HashSet<int> s_noGroundLogged = new System.Collections.Generic.HashSet<int>();
    }
}
