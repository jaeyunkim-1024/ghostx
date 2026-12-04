using GhostX.Client.Net;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 내 캐릭터: 방향키(원작 keyinfo, 화면 기준)로 바로 움직이고(예측), 이동 중 10Hz + 상태가 바뀌는 순간 C2S_Move.
    /// 서버가 거부하면 S2C_MoveCorrect 위치로 스냅 (설계 §3-5 B).
    /// 원작 맵이 있으면 걷는 영역(MapWalkArea) 밖으로는 미리 막고(벽에서 미끄러짐), 높이는 바닥을 따라간다.
    /// </summary>
    public sealed partial class LocalPlayer : MonoBehaviour   // partial: 자동 달리기 · Ctrl/Alt · 대쉬 = LocalPlayer.Keys.cs (QA-25)
    {
        public CharacterView View;
        public Transform CameraTransform;
        public float MoveSpeed = 5f;
        /// <summary>채팅 입력 중이면 이동 키 무시</summary>
        public System.Func<bool> InputBlocked;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>자동 테스트(AutoPlay)용: 방향키 대신 쓸 입력 (화면 기준 x·y, 없으면 null)</summary>
        public static System.Func<Vector2> DevInputOverride;
#endif

        uint _seq;
        float _sendTimer;
        MoveState _sentState = MoveState.Idle;
        bool _dirtySinceSend;
        float _syncTimer = -1f;
        bool _groundLogged;
        bool _wasLunging;

        /// <summary>delay 초 뒤 현재 위치를 한 번 보냄 (입장 위치를 걷는 영역 안으로 옮겼을 때 — 서버 이동 검증 여유가 쌓이도록 조금 기다림)</summary>
        public void QueueSync(float delay) => _syncTimer = delay;

        /// <summary>마지막으로 보낸 자리 · 발 높이 (서버가 받아 둔 값 — SendClimbState)</summary>
        float _sentX, _sentZ, _sentY;
        bool _sentAny;

        /// <summary>
        /// 피드백 #37: 사다리를 잡을 때 서버에 상태 Climb 만 알림 (TownController.Ladder). 사다리 중엔 이 컴포넌트가 이동을 안 보내므로(ExternalMove)
        /// 자리는 마지막으로 보낸 값 그대로(서버 이동 검증 통과) — 사다리를 놓으면 QueueSync 가 실제 자리 · 대기/달리기 상태를 보내 Climb 을 풂.
        /// 서버는 Climb 동안 기본 공격 · 스킬을 거절(SkillFailReason.Climbing — 원작 상태 9 · 0xb).
        /// </summary>
        public void SendClimbState()
        {
            if (NetPump.Instance == null) return;
            var p = transform.position;
            float x = _sentAny ? _sentX : p.x, z = _sentAny ? _sentZ : p.z, y = _sentAny ? _sentY : p.y;
            _sentState = MoveState.Climb;
            NetPump.Instance.Send(new C2S_Move { Seq = ++_seq, X = x, Z = z, Dir = _sentDir, State = MoveState.Climb, Y = y });
        }

        // ---- 점프 남발 요괴병기 말풍선 (원작 +0x1fe8 — 33-2단_점프.md §4-1, 중국판 exe)
        //   점프할 때마다(1단 · 2단 각각) +4 (0x4221d6~0x4221e8), 매 프레임 dt 만큼 줄어 0 에서 멈춤 (0x4149d5~0x414a0c),
        //   40 을 넘으면 말풍선 상황 0xd = list_armsay 40009 (seq 1·2 반반) 를 하고 0 으로 (0x414b77~0x414b9c → 0x4145f0 → 0x413f00(3, 0xd)).
        //   줄이고 검사하는 매 프레임 처리(0x414930)는 요괴병기가 있을 때만 돎(+0x1f04 검사 0x41493f) — 더하기는 늘 함
        public const float JumpSpamAdd = 4f, JumpSpamLimit = 40f;
        float _jumpSpam;
        /// <summary>점프 남발 말풍선을 할 때 (인자 = list_armsay seq 1·2). TownController.JumpSay 가 연결</summary>
        public System.Action<int> JumpSpamSay;
        /// <summary>요괴병기가 있는지 (원작 +0x1f04 ≠ 0) — 없으면 줄이기 · 검사를 안 함</summary>
        public System.Func<bool> HasArmPet;

        void CountJump() => _jumpSpam += JumpSpamAdd;

        void TickJumpSpam()
        {
            if (HasArmPet == null || !HasArmPet()) return;
            _jumpSpam = Mathf.Max(0f, _jumpSpam - Time.deltaTime);
            if (_jumpSpam <= JumpSpamLimit) return;
            _jumpSpam = 0f;
            JumpSpamSay?.Invoke(Random.value < 0.5f ? 1 : 2);   // 원작 rand() 홀수 → seq 1, 짝수 → seq 2 (0x414761~0x4147be)
        }

        // ---- MOVE360 (사용자 개편 2026-11-28, 35-360도_이동_개편.md — 원작에 없음, 수치 = Move360Settings 에셋)
        //   원작: 누르는 순간 몸이 그 방향으로 꺾이고(0x420740) 최고 속도, 떼면 바로 멈춤 (8방향 느낌).
        //   리메이크: 몸은 회전 속도로 돌고(RotateTowards), 땅에서는 가속·감속(속도 벡터), 대기 ↔ 달리기 동작을 섞고,
        //   패드 왼쪽 스틱은 360도 + 기울기 속도(느리면 달리기 클립을 느리게 — 원작에 걷기 클립 없음).
        //   그대로 두는 원작 규칙: 카메라 고정 각 · 공격 중 방향만(달리지 않음) · 공중 속도 상수와 "떼면 수평 0" · 합체/스킬/대화 잠금 · 2단 점프
        Vector3 _vel;            // 지금 땅 수평 속도 (m/s)
        float _lastYaw;
        bool _yawInit;
        short _sentDir;

        /// <summary>방향 입력 읽기 — 돌려줌: 방향(길이 1 또는 0)과 속도 비율(0~1). 키보드 · D패드 = 8방향 최고 속도, 스틱 = 360도 + 기울기</summary>
        static Vector2 ReadMove360(Keyboard kb, Gamepad gp, Move360Settings s, out float amount)
        {
            amount = 0f;
            Vector2 v = Vector2.zero;
            // 원작 keyinfo: 방향키 이동, S 점프 (A·S·D·Q·W·E 는 공격·스킬 등이라 WASD 이동 없음)
            if (kb != null)
            {
                if (kb.upArrowKey.isPressed) v.y += 1f;
                if (kb.downArrowKey.isPressed) v.y -= 1f;
                if (kb.rightArrowKey.isPressed) v.x += 1f;
                if (kb.leftArrowKey.isPressed) v.x -= 1f;
            }
            if (gp != null && s.DpadAsArrows)
            {
                if (gp.dpad.up.isPressed) v.y += 1f;
                if (gp.dpad.down.isPressed) v.y -= 1f;
                if (gp.dpad.right.isPressed) v.x += 1f;
                if (gp.dpad.left.isPressed) v.x -= 1f;
            }
            if (v.sqrMagnitude > 0.01f) { amount = 1f; return v.normalized; }
            if (gp == null) return Vector2.zero;
            // 스틱: Input System 기본 데드존 처리기를 거치지 않은 값에 우리 원형 데드존 (조정은 Move360Settings 한 곳)
            var raw = gp.leftStick.ReadUnprocessedValue();
            amount = s.StickAmount(raw.magnitude);
            return amount > 0f ? raw.normalized : Vector2.zero;
        }

        /// <summary>스킬 동작 잠금 중에 누르고 있던 방향키 (손을 뗄 때까지 스킬을 끊지 않음)</summary>
        bool _moveHeldFromSkill;

        /// <summary>
        /// 사용자 QA 2026-11-30 "스킬 타격 안 됨": 이동하며(방향키 누른 채) 스킬을 쓰면 잠금(skill.after_ms 0.5초)이 풀리는 순간
        /// 누르고 있던 방향키가 바로 달리기로 스킬을 끊었고(QA-54), 서버가 남은 타격을 취소함(GameWorld.SkillCancel.cs) →
        /// 첫 타격이 0.45초 넘는 스킬(플레이어 스킬 68개 중 49개)은 한 번도 안 맞음. 판정 위치는 원래 타격 순간 위치(UpdateSkillHits).
        /// 고침: 스킬 시전 · 잠금 동안 누르고 있던 방향키는 손을 뗄 때까지 무시(스킬 동작 끝나면 그대로 달림). 끊기는 손을 뗐다 새로 누를 때만.
        /// </summary>
        void HoldSkillAgainstHeldMove(Keyboard kb, Gamepad gp, Move360Settings mv, ref Vector2 input, ref float amount)
        {
            if (View == null || !View.IsSkillAnimating) { _moveHeldFromSkill = false; return; }
            if (View.IsSkillCasting)
            {
                ReadMove360(kb, gp, mv, out var held);
                if (held > 0f) _moveHeldFromSkill = true;
                return;
            }
            if (!_moveHeldFromSkill) return;
            if (amount > 0f) { input = Vector2.zero; amount = 0f; }
            else _moveHeldFromSkill = false;
        }

        /// <summary>true 면 이번 프레임 이동 · 높이를 다른 곳이 직접 함 (튜토리얼 사다리 오르내리기 — TownController.Tutorial.cs, C1)</summary>
        public System.Func<bool> ExternalMove;

        void Update()
        {
            if (ExternalMove != null && ExternalMove()) return;   // 사다리 중 (C1)
            var kb = Keyboard.current;
            var gp = Gamepad.current;
            var mv = Move360Settings.S;
            Vector2 input = Vector2.zero;
            float amount = 0f;
            // 합체·해제 동작 중에는 방향·점프 입력 무시 (원작 상태 0x1d — CharacterView.IsTransforming)
            // 스킬 동작 중에도 방향키·점프 무시 (사용자 지시 2026-11-26) — 방향도 바꾸지 않음
            bool transforming = View != null && (View.IsTransforming || View.IsSkillCasting);
            bool blocked = InputBlocked != null && InputBlocked();
            if (!transforming && !blocked) input = ReadMove360(kb, gp, mv, out amount);
            if (!transforming && !blocked) { input = KeyRules(kb, input, ref amount); transforming = View != null && (View.IsTransforming || View.IsSkillCasting); }   // QA-25 Ctrl/Alt · Shift 자동 달리기 · →→ 대쉬 (LocalPlayer.Keys.cs)
            HoldSkillAgainstHeldMove(kb, gp, mv, ref input, ref amount);
            if (kb != null && !transforming && !blocked && !CtrlAltHeld(kb))   // QA-25 왼쪽 Ctrl · Alt 중엔 점프 없음 (원작 0x4e9559)
            {
                // 공격 중 점프: combo 지점(마지막 타는 타격 시각) 이후면 공격을 끊고 바로 점프
                // (중국판 exe 0x4221ac: 땅 공격 상태 0xe 에서는 combo 플래그 0x88cd26 이 켜져 있어야 점프 — 확인). 그 전에는 무시
                if (kb.sKey.wasPressedThisFrame && View != null && !View.IsJumping && !View.IsDead
                    && (!View.IsAttacking || View.CanCancelAttack))
                {
                    if (View.IsAttacking) View.CancelAttack();
                    if (View.JumpPressed()) CountJump();
                }
                // 공중에서 S 한 번 더 = 원작 2단 점프 (1단 오름 중, 또는 1단 뒤 낙하 0.15초 안 — 중국판 exe 0x41f0e6~0x41f13f, 33-2단_점프.md)
                else if (kb.sKey.wasPressedThisFrame && View != null && View.CanSecondJump && View.JumpPressed()) CountJump();
            }
            TickJumpSpam();
#if UNITY_EDITOR || DEVELOPMENT_BUILD
            if (!transforming && DevInputOverride != null && amount <= 0f)
            {
                var dev = DevInputOverride();
                if (dev.sqrMagnitude > 0.01f) { input = dev.normalized; amount = 1f; }
            }
#endif
            bool hasInput = amount > 0f;

            bool airborne = View != null && View.IsJumping;
            // 기본 공격 중: 방향키로 달리지 않고 방향만 바꿈 (원작 중국판 exe 0x41f5dd~0x41f63c: 방향키 처리에서 방향 설정은 항상,
            // 달리기 시작(0x421c10)은 상태가 대기·전투 대기·0xc 일 때만 — 확인). 공격이 끝나면 누르고 있던 방향으로 다시 달림
            bool attacking = View != null && (View.IsAttacking || View.IsEmoting) && !airborne;   // 감정 동작 중도 방향만 (QA-25, 원작 0x41f618)
            // 공격 캔슬 → 달리기: combo 지점(마지막 타는 타격 시각) 이후 방향키를 누르면 남은 공격을 끊고 바로 달림.
            // 사용자 요구(2026-11-25). 원작(0x41f618)은 공격 상태 0xe 에서 달리기를 시작하지 않아 클립 끝까지 방향만 바뀜 — 원작과 다른 점.
            // 타격 전에는 지금처럼 방향만 바꿈
            if (attacking && hasInput && View.CanCancelAttack) { View.CancelAttack(); attacking = false; }
            var pos = transform.position;
            var area = MapWalkArea.Current;
            float dt = Time.deltaTime;
            // 발 높이 = 루트(땅) + 점프 높이 — 원작 keepout 높이 규칙(0x68adc0)은 이 높이로 봄 (서버도 C2S_Move.Y 로 같은 규칙, QA-T 2026-11-29)
            float feet = pos.y + (View != null ? View.HopHeight : 0f);
            // 탑승 합체(계열 4 · 합체 중) — 칸 높이 조건 한도 0.82 (원작 0x558e60 탑승 갈래, QA-21)
            bool ride = Riding;
            var moveFrom = pos;
            Vector3 wish = Vector3.zero;
            if (hasInput)
            {
                // 원작 방향키는 월드 고정 방향 (중국판 exe 0x420740 — 카메라를 읽지 않음). 원작 카메라도 방향이 고정이라
                // 화면 위 = 원작 +z. 카메라 실제 회전(합체 연출·흔들림)을 읽으면 방향이 튀므로 FollowCamera 의 고정 각을 씀
                var fc = CameraTransform != null ? CameraTransform.GetComponent<FollowCamera>() : null;
                var yaw = fc != null ? fc.InputYaw : CameraTransform != null ? CameraTransform.eulerAngles.y : FollowCamera.OriginalYaw;
                var rot = Quaternion.Euler(0f, yaw, 0f);
                wish = rot * new Vector3(input.x, 0f, input.y);
                wish.y = 0f;
                wish.Normalize();
                // MOVE360: 즉시 꺾지 않고 회전 속도로 (공격 중 방향만 바꿀 때는 더 빠르게 — 원작 규칙 "공격 중엔 방향만" 은 그대로)
                float turn = attacking ? mv.AttackTurnSpeedDeg : mv.TurnSpeedDeg;
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(wish, Vector3.up), turn * dt);
            }
            bool dead = View != null && View.IsDead;
            if (airborne)
            {
                // 공중 규칙은 원작 그대로(크기만 J1 로 키움): 수평 속도 = 원작 상수 비율 (1단 오름 3.2 · 2단 오름 2.6 · 낙하 3.6, 탑승 합체 3.6 · 3.0 · 3.6 — CharacterView.AirMoveSpeed)
                // × 스틱 기울기 비율. 원작도 공중에서 방향키로 방향을 바꾸고, 떼면 그 자리로 떨어짐 (0x41f526~0x41f5a6 · 0x42ac10)
                // 사용자 결정 J1 (2026-11-28): 원작 땅 속도를 몰라(서버 스탯) 공중이 임시 땅 속도보다 느려 어색 → 세 값의 비율은 지키고
                // 원작 공중 최고(낙하 3.6) = 땅 속도 × AirFallToGroundRatio(추정 1.0) 로 키움 (Move360Settings.AirSpeed)
                // 단, 탑승 합체 중엔 J1 을 쓰지 않고 원작 고정값 3.6 · 3.0 · 3.6 (땅 속도 × 1.6 과 무관 — 12-05 사용자 결정 원작처럼, Shared MountRules.AirSpeed)
                float air = GhostX.Shared.Rules.MountRules.AirSpeed(mv.AirSpeed(View.AirMoveSpeed, CharacterView.AirFallSpeed, MoveSpeed),
                                                                     View.AirPhase, View.WeaponFamily, View.Armed);
                _vel = hasInput ? wish * (air * amount) : Vector3.zero;
            }
            else if (attacking || transforming || blocked || dead)
            {
                // 원작: 공격 중엔 달리지 않음(0x41f618) · 합체/스킬 중 이동 없음 · 대화창 등 이동 잠금 → 미끄러지지 않고 바로 멈춤
                _vel = Vector3.zero;
            }
            else
            {
                // MOVE360 가속 · 감속은 "속력"에만. 이동 방향은 누른 방향을 바로 따름 (사용자 2026-11-29: 회전 때 키 입력과 이동이 어긋나 보임 —
                // 예전엔 속도 벡터째 MoveTowards 라 꺾을 때 0.3초쯤 옛 방향으로 미끄러졌음). 몸은 TurnSpeedDeg 로 따라 돔.
                // 반대쪽으로 꺾으면(내적 < 0) 남은 속력을 ReverseKeep 만큼만 남기고 다시 가속 (TurnAccel)
                var flat = new Vector3(_vel.x, 0f, _vel.z);
                float cur = flat.magnitude;
                float targetSpeed = hasInput ? MoveSpeed * amount : 0f;
                bool reverse = hasInput && cur > 1e-4f && Vector3.Dot(flat, wish) < 0f;
                if (reverse) cur *= mv.ReverseKeep;
                float rate = !hasInput ? mv.Decel : reverse ? mv.TurnAccel : mv.Accel;
                cur = Mathf.MoveTowards(cur, targetSpeed, rate * dt);
                var dir = hasInput ? wish : (cur > 1e-4f && flat.sqrMagnitude > 1e-8f ? flat.normalized : Vector3.zero);
                _vel = dir * cur;
            }
            if (_vel.sqrMagnitude > 1e-8f)
            {
                var next = pos + _vel * dt;
                if (area != null) next = area.Slide(pos, next, feet, ride);
                if ((next - pos).sqrMagnitude > 1e-8f) { pos = next; _dirtySinceSend = true; }
                // 피드백 #47 (12-01): 벽 · 건물 상자에 막혀 줄어든 실제 이동을 속도(_vel)로 되먹이지 않음.
                // 예전엔 미끄러진 만큼만 남겨 다음 프레임 가속이 거기서 다시 시작 → 비스듬히 대면 60fps 1.4 m/s · 144fps 0.6 m/s 로 굳고
                // 달리기 재생 배율도 최저 0.55 에 붙어 "걸음이 느려짐". 원작은 매 프레임 자리 += 방향 × 속도 뒤 keepout 상자 가까운 면
                // 한 축으로만 밀어냄(0x68adc0) · 걷는 칸은 축마다 자름(0x68b140) — 벽을 따라가는 성분은 제 속도 그대로, 정면이면 제자리 달리기,
                // 속도 · 상태는 안 바뀜 (35 문서 §9). 이동 방향은 늘 누른 방향(위)이라 막힌 쪽 속도가 쌓이지 않음 (크기는 MoveSpeed 상한)
            }
            float speedNow = airborne ? 0f : new Vector2(_vel.x, _vel.z).magnitude;
            bool moving = !attacking && (hasInput || speedNow > mv.StopSpeed);
            var state = airborne ? (View.DidSecondJump ? MoveState.Jump2 : MoveState.Jump)
                : View != null && View.IsDashing ? MoveState.Dash   // QA-25 대쉬 (원작 이동 패킷 종류 2)
                : moving ? MoveState.Run : MoveState.Idle;
            // 회전 기울기 · 느린 이동 재생 배율 (CharacterView — MOVE360)
            float yawNow = transform.eulerAngles.y;
            float yawRate = _yawInit && dt > 0f ? Mathf.DeltaAngle(_lastYaw, yawNow) / dt : 0f;
            if (!_yawInit) _sentDir = CharacterView.RotationToDir(transform.rotation);   // 입장 방향은 서버가 이미 앎
            _lastYaw = yawNow; _yawInit = true;
            float speed01 = MoveSpeed > 0f ? speedNow / MoveSpeed : 0f;
            if (View != null) View.SetTurnLean(yawRate, speed01);
            // 공격 중 내딛기: 원작 sap run→stop 구간 동안 캐릭터 앞으로 계열별 속도 (exe 0x42ade0 — ComboTiming.LungeSpeed)
            float lunge = View != null ? View.LungeSpeedNow : 0f;
            if (lunge > 0f)
            {
                var next = pos + transform.forward * (lunge * Time.deltaTime);
                if (area != null) next = area.Slide(pos, next, feet, ride);
                if ((next - pos).sqrMagnitude > 1e-8f) { pos = next; _dirtySinceSend = true; }
            }
            // 점프 · 계단으로 높은 칸 경계를 넘은 프레임 (QA-21) — 그 순간 자리 · 발 높이를 바로 보냄 (아래 SendMove).
            // 서버는 10Hz 묶음의 마지막 발 높이로 경계를 다시 보므로, 착지해 발이 낮아진 뒤에 보내면 원작 바닥 − 0.32 아래로 내려간 곳(104 다리 끝)에서 거절될 수 있음
            bool climbed = area != null && area.ClimbsInto(moveFrom, pos, ride);
            UpdateGround(ref pos, feet, airborne, area);
            transform.position = pos;
            _feetNow = Mathf.Max(feet, pos.y + (View != null ? View.HopHeight : 0f));   // 이동 판정에 쓴 발 높이 이상 (서버가 같은 규칙으로 다시 봄)
            if (!_groundLogged)
            {
                // 진단 (사용자: "발이 바닥에 잠김"): 서 있는 바닥 콜라이더와 높이를 한 번 남김. 콜라이더가 없으면 높이 0 으로 섬
                _groundLogged = true;
                var hitName = GroundHeight.ProbeName(pos.x, pos.z, pos.y);
                Debug.Log($"[GhostX] 바닥 진단: 위치 ({pos.x:F2}, {pos.y:F3}, {pos.z:F2}) · 바닥 콜라이더 {(hitName ?? "없음 → 높이 0 사용")} · 맵 {(MapWalkArea.Current != null ? MapWalkArea.Current.MapId.ToString() : "-")}");
            }
            if (!airborne)
            {
                View.SetState(state);
                // 느리게 움직일 때(스틱 조금 · 가속 · 감속) 달리기 클립을 느리게 — SetState 가 클립을 새로 틀면 배율 1 로 돌아가므로 그 뒤에
                if (moving) View.SetMoveAnimScale(Mathf.Clamp(speed01, mv.RunAnimMinPlayback, 1f));
            }

            if (_syncTimer >= 0f)
            {
                _syncTimer -= Time.deltaTime;
                if (_syncTimer < 0f) { SendMove(state); return; }
            }

            _sendTimer += Time.deltaTime;
            bool stateChanged = state != _sentState;
            bool lungeEnded = _wasLunging && lunge <= 0f && _dirtySinceSend;   // 내딛기가 끝난 자리를 바로 한 번 알림
            _wasLunging = lunge > 0f;
            // MOVE360: 몸이 천천히 도는 동안(멈춰서 · 공격 중 방향 바꾸기)에도 방향을 10Hz 로 알림 (예전엔 즉시 회전이라 위치와 같이 갔음)
            bool turned = Mathf.Abs(Mathf.DeltaAngle(_sentDir, CharacterView.RotationToDir(transform.rotation))) >= 3f;
            if (stateChanged || lungeEnded || climbed || ((state != MoveState.Idle || lunge > 0f || turned) && _sendTimer >= ClientConfig.MoveSendInterval && (_dirtySinceSend || turned)))
                SendMove(state);
        }

        void SendMove(MoveState state)
        {
            _sendTimer = 0f;
            _sentState = state;
            _dirtySinceSend = false;
            var p = transform.position;
            _sentDir = CharacterView.RotationToDir(transform.rotation);
            float y = Mathf.Max(_feetNow, p.y);   // 발 높이 (서버 keepout 높이 규칙 — QA-T)
            _sentX = p.x; _sentZ = p.z; _sentY = y; _sentAny = true;
            NetPump.Instance.Send(new C2S_Move
            {
                Seq = ++_seq, X = p.x, Z = p.z, Dir = _sentDir, State = state,
                Y = y,
            });
        }

        // ---- 높이 있는 바닥 (QA-T 2026-11-29 — 튜토리얼 턱 · 위층 · 시작 단, 원작 keepout = 3D 상자 0x68adc0 · 판정 상자 윗면 서기 0x544f40)
        float _feetNow;
        /// <summary>땅에서 이만큼 넘게 내려가면 바로 붙지 않고 낙하 (원작 낙하 상태 0x4223b0). 계단 한 칸(≤ 0.35)은 그대로 붙음 — MapAssembler.WalkStepMax 와 같은 0.6</summary>
        public const float DropFallMin = 0.6f;
        /// <summary>공중에서 발밑 바닥을 찾는 레이 시작 = 발 + 이 값 (머리 위 바닥을 밑에서 뚫고 올라서지 않게, 원작 판정 상자 윗면 ± 0.3 에 맞춤)</summary>
        public const float AirProbeUp = 0.35f;

        /// <summary>
        /// 서는 높이: 바닥 콜라이더 + keepout 상자 윗면(발이 윗면 − 0.3 위일 때 — 리메이크 콜라이더가 없는 12 시작 단 1.7 등) 중 높은 것.
        /// 공중이면 발 위 0.35m 에서 찾고 바뀐 만큼 점프 높이를 옮김(CharacterView.ShiftHop — 모델 높이는 그대로, 새 바닥 아래면 착지),
        /// 땅에서 0.6m 넘게 내려가면 낙하(StartDrop). 끝에 발 높이에서 벽인 상자 안이면 옆면 밖으로(원작 0x68adc0 밀어내기)
        /// </summary>
        void UpdateGround(ref Vector3 pos, float feet, bool airborne, MapWalkArea area)
        {
            ApplyGround(ref pos, GroundFor(pos, feet, airborne, area), airborne);
            if (area == null) return;
            feet = pos.y + (View != null ? View.HopHeight : 0f);
            if (!area.PushOut(ref pos, feet, Riding)) return;
            _dirtySinceSend = true;
            airborne = View != null && View.IsJumping;
            ApplyGround(ref pos, GroundFor(pos, feet, airborne, area), airborne);
        }

        float GroundFor(Vector3 pos, float feet, bool airborne, MapWalkArea area)
        {
            // 숨은 바닥 = keepout 상자 윗면 + 원작 tpglist 판정 개체(숨은 판정 상자 윗면 · 경사로 — QA-26, Shared WalkArea.HiddenFloor)
            float kf = area != null ? area.HiddenFloor(pos.x, pos.z, feet) : float.NegativeInfinity;
            bool hasKf = !float.IsNegativeInfinity(kf);
            float g;
            if (airborne)
            {
                if (GroundHeight.TrySample(pos.x, pos.z, feet + AirProbeUp, AirProbeUp + 60f, out var hit)) g = hit;
                else g = hasKf ? kf : AirNoColliderGround(pos, feet, area);   // 발밑에 콜라이더 없음 — 원작 칸 바닥으로 떨어짐 (QA-26)
            }
            else if (GroundHeight.TrySample(pos.x, pos.z, pos.y + GroundHeight.StepUp, GroundHeight.StepUp + 30f, out var hit)) g = hit;
            else g = hasKf ? kf : NoColliderGround(pos, feet, area);   // 콜라이더도 상자도 없으면 원작 칸 바닥 기준 (QA-21)
            // 숨은 바닥이 콜라이더 바닥보다 0.3m 넘게 높을 때만 그 높이에 섬 (= 땅에선 벽이라 점프 · 사다리로만 닿는 윗면 · 숨은 발판 · 숨은 경사로에 콜라이더가 없는 곳 — 11 위층 끝 · 12 시작 단 · 184 단 · 147 경사로).
            // 0.3m 이하 낮은 것(넘어가는 턱 · 보이는 바닥과 겹친 숨은 바닥 판)은 보이는 바닥 콜라이더 그대로 (발이 뜨지 않게)
            if (hasKf && kf > g + GhostX.Shared.Data.WalkArea.KeepoutTopMargin) g = kf;
            // 칸 바닥 받침 (QA-26, 원작 0x415b38): 땅이 0.6m 넘게 갑자기 낮고 아래에 그 높이 걷는 칸이 없으면(다리 홈 · 칸 끝 너머 허공) 지금 칸 바닥에 섬 — 아래 칸이 있으면 그대로 떨어짐 (QA 17)
            return area != null ? area.SupportFloor(pos.x, pos.z, feet, g, Riding) : g;
        }

        /// <summary>공중인데 발밑에 콜라이더가 없음 (QA-26): 원작은 낙하가 지금 칸 바닥에서 멈춤(0x415b38) → 발 높이로 설 원작 칸 바닥, 칸 밖이면 지금 땅 그대로</summary>
        float AirNoColliderGround(Vector3 pos, float feet, MapWalkArea area)
        {
            float sf = area != null ? area.StandFloor(pos.x, pos.z, feet, Riding) : float.NegativeInfinity;
            return float.IsNegativeInfinity(sf) ? pos.y : sf;
        }

        /// <summary>탑승 합체 중 (계열 4 · 합체) — 칸 높이 조건 한도 0.82 (원작 0x558e60 탑승 갈래 0x432460 · 0x446fe0 == 4, QA-21)</summary>
        bool Riding => View != null && View.WeaponFamily == 4 && View.Armed;

        static readonly System.Collections.Generic.HashSet<int> s_noColliderLogged = new System.Collections.Generic.HashSet<int>();

        /// <summary>
        /// 발밑(지금 높이 + 1.2m 아래)에 바닥 콜라이더가 없을 때 (QA-21): 예전엔 GroundHeight.Sample 이 30m 위에서 다시 쏴 맞은 지붕 · 다리 위로 올렸음
        /// (147 바닥 구멍 → 11.4m · 148/149 거리 → 지붕 31~44m — 점프 없이 높은 곳으로 올라감). 원작은 발이 그 칸 바닥 이상인 칸(0x558e60)의 바닥에 섬 →
        /// 30m 위 레이는 그 원작 칸 바닥(Shared WalkArea.StandFloor) + StepUp 안일 때만 쓰고, 아니면 칸 바닥에 세움 — 칸 바닥이 지금보다 0.6m 넘게 낮으면 원작처럼 그 칸 바닥으로 떨어짐
        /// (QA-26: 149 거리 동쪽 끝 — 원작 칸 −4 에 면이 없어도 원작 낙하는 칸 바닥 0x415b38 에서 멈춤, 원작 점프 4.3m 로 다시 올라옴. 예전 QA-21 은 지금 높이에 띄워 둠).
        /// Error 한 번 (바닥 콜라이더 빈 곳 — 원작 판 자체에 면이 없는 곳이면 그대로 둠, C4 남은 맵 목록)
        /// </summary>
        float NoColliderGround(Vector3 pos, float feet, MapWalkArea area)
        {
            float sf = area != null ? area.StandFloor(pos.x, pos.z, feet, Riding) : float.NegativeInfinity;
            if (float.IsNegativeInfinity(sf)) return GroundHeight.Sample(pos.x, pos.z, pos.y);   // 칸 밖 · 판정 자료 없음 — 기존 규칙
            bool hasHi = GroundHeight.TrySample(pos.x, pos.z, pos.y + 30f, 60f, out var hi);
            if (hasHi && hi <= sf + GroundHeight.StepUp) return hi;
            if (s_noColliderLogged.Add(area.MapId))
                Debug.LogError($"[GhostX] 바닥 콜라이더 없음: 맵 {area.MapId} ({pos.x:F2}, {pos.z:F2}) — 발밑에 바닥이 없어 원작 칸 바닥 {sf:0.00}m 에 세움 (원작 낙하 0x415b38)"
                               + (hasHi ? $" · 위 {hi:0.00}m 지붕 · 다리로는 올리지 않음 (원작 칸 높이 조건 0x558e60)" : "")
                               + ". 원작 판에 면이 있는 곳이면 GhostX/Map 조립 메뉴로 그 맵을 다시 조립하세요 (tools/maps/floor_check.py 로 확인).");
            return sf;
        }

        void ApplyGround(ref Vector3 pos, float g, bool airborne)
        {
            if (airborne) { if (View != null) View.ShiftHop(g - pos.y); }
            else if (pos.y - g > DropFallMin && View != null && !View.IsDead) View.StartDrop(pos.y - g);
            pos.y = g;
        }

        /// <summary>서버가 이동을 거부 → 서버 위치로</summary>
        public void Correct(S2C_MoveCorrect c)
        {
            var y = GroundHeight.Sample(c.X, c.Z, transform.position.y);
            transform.position = new Vector3(c.X, y, c.Z);
            _vel = Vector3.zero;   // MOVE360: 보정되면 남은 속도 버림
            Debug.Log($"[GhostX] 이동 보정 seq {c.Seq} → ({c.X:F2}, {c.Z:F2})");
        }
    }
}
