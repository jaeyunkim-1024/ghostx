using System.Collections.Generic;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 남의 캐릭터: 받은 위치를 시간과 함께 쌓아 두고 100ms 늦게 따라가며 보간 (설계 §3-5 B).
    /// 서버는 20Hz 로 변경분만 보내므로, 멈춰 있으면 마지막 위치에 머문다.
    /// </summary>
    public sealed class RemoteEntity : MonoBehaviour
    {
        struct Snap
        {
            public float Time;
            public Vector3 Pos;
            public float Dir;
            public MoveState State;
        }

        public CharacterView View;
        readonly List<Snap> _snaps = new List<Snap>();

        public void Init(EntityInfo info)
        {
            transform.SetPositionAndRotation(new Vector3(info.X, GroundHeight.Sample(info.X, info.Z, 0f), info.Z), CharacterView.DirToRotation(info.Dir));
            Push(info.X, info.Z, info.Dir, info.State);
        }

        public void Push(float x, float z, float dir, MoveState state)
        {
            _snaps.Add(new Snap { Time = Time.time, Pos = new Vector3(x, 0f, z), Dir = dir, State = state });
            if (_snaps.Count > 32) _snaps.RemoveRange(0, _snaps.Count - 32);
        }

        void Update()
        {
            if (_snaps.Count == 0) return;
            var renderTime = Time.time - ClientConfig.InterpolationDelay;

            // renderTime 을 감싸는 두 스냅 찾기
            int i = _snaps.Count - 1;
            while (i > 0 && _snaps[i - 1].Time > renderTime) i--;
            Snap to = _snaps[i];
            Snap from = i > 0 ? _snaps[i - 1] : to;

            Vector3 pos;
            float dir;
            if (renderTime >= to.Time || from.Time >= to.Time)
            {
                pos = to.Pos; dir = to.Dir;
            }
            else
            {
                var t = Mathf.InverseLerp(from.Time, to.Time, renderTime);
                pos = Vector3.Lerp(from.Pos, to.Pos, t);
                dir = Mathf.LerpAngle(from.Dir, to.Dir, t);
            }
            pos.y = GroundHeight.Sample(pos.x, pos.z, transform.position.y);   // 서버는 x·z 만 — 높이는 바닥을 따라감
            transform.SetPositionAndRotation(pos, CharacterView.DirToRotation(dir));
            View.SetState(renderTime >= _snaps[_snaps.Count - 1].Time ? _snaps[_snaps.Count - 1].State : to.State);

            // 다 지나간 오래된 스냅 정리 (보간에 하나는 남김)
            while (_snaps.Count > 2 && _snaps[1].Time < renderTime) _snaps.RemoveAt(0);
        }
    }
}
