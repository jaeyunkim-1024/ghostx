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
        // MOVE360 (사용자 개편 2026-11-28, 35-360도_이동_개편.md): 받은 방향으로 바로 돌리지 않고 회전 속도로 (Move360Settings).
        // 몬스터 서버 AI 는 이미 대상 쪽 연속 각(Atan2, 1도 단위)으로 움직임 — 끊겨 보이던 건 클라가 받은 방향을 그대로 꽂아서
        float _faceYaw, _faceUntil = -1f;
        float _lastYaw, _speedEst, _runTime;
        Vector3 _lastPos;
        bool _hasLast;
        float _groundX, _groundZ, _groundY;
        bool _groundValid;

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
            float g0 = GroundHeight.SampleArrival(x, z);   // #28: 도착 칸 원작 바닥 기준 (빌딩 지붕 몬스터가 건물 사이 아래에 서지 않게)
            transform.SetPositionAndRotation(new Vector3(x, GroundAt(x, z, g0, g0 + GroundHeight.StepUp), z), CharacterView.DirToRotation(dir));
            _hasLast = false; _faceUntil = -1f; _speedEst = 0f; _groundValid = false;
            Push(x, z, dir, state);
        }

        /// <summary>
        /// 몬스터 · 남의 캐릭터 높이 = 바닥 콜라이더 g, 단 원작 숨은 바닥(tpglist 경사로 · 숨은 판정 상자 · keepout 윗면 — Shared WalkArea.HiddenFloor)이
        /// 0.3m 넘게 높으면 그 높이 (내 캐릭터 LocalPlayer.GroundFor 와 같은 규칙). 피드백 6 (2026-11-30 지하수로2): 계단(w_wall_17 + 경사로 판정 sch_slope_01)
        /// 자리의 바닥 콜라이더는 칸 바닥 0 이라 몬스터가 계단 속에 묻혀 보였음
        /// </summary>
        static float GroundAt(float x, float z, float g, float feetY)
        {
            var area = MapWalkArea.Current;
            if (area == null) return g;
            float kf = area.HiddenFloor(x, z, feetY);
            return !float.IsNegativeInfinity(kf) && kf > g + GhostX.Shared.Data.WalkArea.KeepoutTopMargin ? kf : g;
        }

        public void Push(float x, float z, float dir, MoveState state)
        {
            _snaps.Add(new Snap { Time = Time.time, Pos = new Vector3(x, 0f, z), Dir = dir, State = state });
            if (_snaps.Count > 32) _snaps.RemoveRange(0, _snaps.Count - 32);
        }

        /// <summary>대상을 향해 돌기 (시전 연출). MOVE360: 바로 꽂지 않고 RemoteFaceHold 초 동안 빠른 회전 속도로 그쪽을 봄</summary>
        public void Face(Vector3 target)
        {
            var d = target - transform.position; d.y = 0f;
            if (d.sqrMagnitude <= 0.001f) return;
            _faceYaw = Quaternion.LookRotation(d.normalized, Vector3.up).eulerAngles.y;
            _faceUntil = Time.time + Move360Settings.S.RemoteFaceHold;
            // 플레이어 공격·스킬은 바로 (그 사람 화면에서도 공격 순간 대상 쪽으로 바로 돎 — TownController.Combat, 휘두름 이펙트 방향도 이 프레임에 정해짐).
            // 몬스터 예비 동작은 빠른 회전으로. Update 가 돌지 않을 때(사망 · 스냅 없음)도 바로
            if (Kind == EntityKind.Player || Dead || _snaps.Count == 0) transform.rotation = CharacterView.DirToRotation(_faceYaw);
        }

        void Update()
        {
            if (HideAfterDeath > 0f)
            {
                HideAfterDeath -= Time.deltaTime;
                if (HideAfterDeath <= 0f && Dead) View.SetModelVisible(false);
            }
            if (_snaps.Count == 0 || Dead) return;
            var mv = Move360Settings.S;
            // 보간 지연: 플레이어는 10Hz 로 보내서 0.1초면 다음 스냅이 늦게 와 멈칫함 → 0.15, 몬스터(서버 20Hz)는 예전 0.1 (ClientConfig.InterpolationDelay)
            var renderTime = Time.time - (Kind == EntityKind.Player ? mv.RemotePlayerInterpDelay : mv.MonsterInterpDelay);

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
            // 서버는 x·z 만 — 높이는 바닥을 따라감. QA-51: 서 있는 동안(x·z 그대로)은 바닥 레이를 다시 쏘지 않음 (몬스터마다 매 프레임 레이 1~2개)
            if (_groundValid && pos.x == _groundX && pos.z == _groundZ) pos.y = _groundY;
            else
            {
                pos.y = GroundAt(pos.x, pos.z, GroundHeight.Sample(pos.x, pos.z, transform.position.y), transform.position.y);
                _groundX = pos.x; _groundZ = pos.z; _groundY = pos.y; _groundValid = true;
            }
            // MOVE360: 받은 방향(또는 Face 대상)으로 회전 속도만큼만 돎
            float dt = Time.deltaTime;
            bool facing = Time.time < _faceUntil;
            var want = CharacterView.DirToRotation(facing ? _faceYaw : dir);
            var rot = Quaternion.RotateTowards(transform.rotation, want, (facing ? mv.RemoteFaceTurnSpeedDeg : mv.RemoteTurnSpeedDeg) * dt);
            transform.SetPositionAndRotation(pos, rot);
            var state = renderTime >= _snaps[_snaps.Count - 1].Time ? _snaps[_snaps.Count - 1].State : to.State;
            View.SetState(state);
            Move360Motion(pos, rot.eulerAngles.y, dt, mv, state);

            // 다 지나간 오래된 스냅 정리 (보간에 하나는 남김)
            while (_snaps.Count > 2 && _snaps[1].Time < renderTime) _snaps.RemoveAt(0);
        }

        /// <summary>
        /// MOVE360 — 남의 캐릭터: 화면에서 움직인 속도로 달리기 재생 배율(패드로 천천히 걷는 사람)과 회전 기울기.
        /// 몬스터는 원작 클립 속도 그대로(서버 속도 = 원작 몬스터 속도), 회전 보간만
        /// </summary>
        void Move360Motion(Vector3 pos, float yaw, float dt, Move360Settings mv, MoveState state)
        {
            if (!_hasLast || dt <= 0f) { _lastPos = pos; _lastYaw = yaw; _hasLast = true; return; }
            var d = pos - _lastPos; d.y = 0f;
            float inst = Mathf.Min(d.magnitude / dt, 20f);   // 순간이동 한 프레임이 튀지 않게
            _speedEst = Mathf.Lerp(_speedEst, inst, 1f - Mathf.Exp(-mv.RemoteSpeedSmooth * dt));
            float yawRate = Mathf.DeltaAngle(_lastYaw, yaw) / dt;
            _lastPos = pos; _lastYaw = yaw;
            if (Kind != EntityKind.Player || ClientData.Data == null) return;
            float full = ClientData.MoveSpeed(View.WeaponFamily, View.Armed);   // #59 남의 탑승 합체 = 기본 × 1.6
            float speed01 = full > 0f ? _speedEst / full : 0f;
            View.SetTurnLean(yawRate, speed01);
            // 피드백 #47: 달린 지 0.3초 넘었는데 거의 안 움직임 = 벽 · 건물에 정면으로 막힘 (스틱 최저 속도 StickMinSpeedRatio 의 절반 아래) →
            // 원작처럼 제자리 달리기를 제 배율로 (느린 재생으로 "걸음이 느려 보이지" 않게). 출발 직후 가속 구간은 그대로
            _runTime = state == MoveState.Run ? _runTime + dt : 0f;
            if (state == MoveState.Run)
                View.SetMoveAnimScale(_runTime > 0.3f && speed01 < mv.StickMinSpeedRatio * 0.5f ? 1f : Mathf.Clamp(speed01, mv.RunAnimMinPlayback, 1f));
        }
    }
}
