using System;
using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 원작 맵 판정 (설계 06 "맵 충돌: 원본 XML rangelist + keepoutlist 그대로, 안 A").
    /// 값은 메뉴 GhostX/Map/마을 조립 이 맵 xml 에서 채운다 — 서버용 data/maps/map_&lt;id&gt;_walk.json 과 같은 규칙·같은 좌표(게임 좌표 = 원작 x·z 부호 반대).
    /// - 걷는 곳 = rangelist 사각형 중 하나 안 (출구 사각형 포함) 이고 keepout 상자 안이 아님 (keepout 의미는 추정: 계단·단차 막기)
    /// 내 캐릭터는 여기 맞춰 미리 막아서 서버 MoveCorrect 가 나오지 않게 한다 (서버도 같은 판정을 쓸 예정).
    /// </summary>
    public sealed class MapWalkArea : MonoBehaviour
    {
        [Serializable]
        public struct Rect2
        {
            public float X0, X1, Z0, Z1;
            /// <summary>0 = 걷는 곳, 그 외 = 원작 출구 코드 (2000+맵 = 문, 4000+맵 = 시티맵 등 — 추정)</summary>
            public int Code;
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
        public List<Box> Keepouts = new List<Box>();
        /// <summary>원작 bgcolor (참고)</summary>
        public Color BackgroundColor = Color.black;
        /// <summary>원작 caminfo 원문 (참고, 해석 추정)</summary>
        public List<string> CamInfo = new List<string>();

        public static MapWalkArea Current { get; private set; }

        void OnEnable() => Current = this;
        void OnDisable() { if (Current == this) Current = null; }

        public bool IsWalkable(float x, float z)
        {
            if (Rects.Count == 0) return true;
            bool inside = false;
            for (int i = 0; i < Rects.Count; i++)
                if (Rects[i].Contains(x, z)) { inside = true; break; }
            if (!inside) return false;
            for (int i = 0; i < Keepouts.Count; i++)
                if (Keepouts[i].ContainsXZ(x, z)) return false;
            return true;
        }

        /// <summary>from→to 이동을 걷는 곳 안으로: 막히면 x·z 축 하나씩 미끄러지기, 그래도 막히면 제자리</summary>
        public Vector3 Slide(Vector3 from, Vector3 to)
        {
            if (IsWalkable(to.x, to.z)) return to;
            if (IsWalkable(to.x, from.z)) return new Vector3(to.x, to.y, from.z);
            if (IsWalkable(from.x, to.z)) return new Vector3(from.x, to.y, to.z);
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

        public static float Sample(float x, float z, float currentY)
        {
            if (Mask == 0) return 0f;
            var origin = new Vector3(x, currentY + StepUp, z);
            if (Physics.Raycast(origin, Vector3.down, out var hit, StepUp + 30f, Mask, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            // 발밑에 바닥이 없으면(맵 가장자리) 높은 곳에서 한 번 더
            if (Physics.Raycast(new Vector3(x, currentY + 30f, z), Vector3.down, out hit, 60f, Mask, QueryTriggerInteraction.Ignore))
                return hit.point.y;
            return 0f;
        }
    }
}
