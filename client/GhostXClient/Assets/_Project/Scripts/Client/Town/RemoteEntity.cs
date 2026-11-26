using System.Collections.Generic;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 남의 개체(플레이어·몬스터): 받은 위치를 시간과 함께 쌓아 두고 100ms 늦게 따라가며 보간 (설계 §3-5 B).
    /// 서버는 20Hz 로 변경분만 보내므로, 멈춰 있으면 마지막 위치에 머문다. HP·레벨·사망도 들고 있다.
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
        public long Id;
        public EntityKind Kind;
        public string Name = "";
        public int Level;
        public int Hp, MaxHp;
        /// <summary>몬스터 정의 번호 (보스 이름표 색 등). 플레이어는 0</summary>
        public int MonsterId;
        public bool Dead;
        /// <summary>죽은 뒤 모델을 숨길 때까지 남은 시간 (사망 모션 보여주기)</summary>
        public float HideAfterDeath = -1f;
        readonly List<Snap> _snaps = new List<Snap>();

        public void Init(EntityInfo info)
        {
            Id = info.EntityId; Kind = info.Kind; Name = string.IsNullOrEmpty(info.Name) ? info.Model : info.Name;
            Level = info.Level; Hp = info.Hp; MaxHp = info.MaxHp; Dead = info.Dead;
            MonsterId = info.MonsterId;
            Teleport(info.X, info.Z, info.Dir, info.State);
        }

        /// <summary>보간 없이 그 자리로 (부활·리스폰)</summary>
        public void Teleport(float x, float z, float dir, MoveState state)
        {
            _snaps.Clear();
            transform.SetPositionAndRotation(new Vector3(x, GroundHeight.Sample(x, z, 0f), z), CharacterView.DirToRotation(dir));
            Push(x, z, dir, state);
        }

        public void Push(float x, float z, float dir, MoveState state)
        {
            _snaps.Add(new Snap { Time = Time.time, Pos = new Vector3(x, 0f, z), Dir = dir, State = state });
            if (_snaps.Count > 32) _snaps.RemoveRange(0, _snaps.Count - 32);
        }

        /// <summary>대상을 향해 돌기 (시전 연출)</summary>
        public void Face(Vector3 target)
        {
            var d = target - transform.position; d.y = 0f;
            if (d.sqrMagnitude > 0.001f) transform.rotation = Quaternion.LookRotation(d.normalized, Vector3.up);
        }

        void Update()
        {
            if (HideAfterDeath > 0f)
            {
                HideAfterDeath -= Time.deltaTime;
                if (HideAfterDeath <= 0f && Dead) View.SetModelVisible(false);
            }
            if (_snaps.Count == 0 || Dead) return;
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
