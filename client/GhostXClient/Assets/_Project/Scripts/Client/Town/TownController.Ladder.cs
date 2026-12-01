using GhostX.Client.View;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 사다리 — 전 맵 (QA-26 2026-11-29: 튜토리얼 맵 11 에만 있던 사다리(QA-T · QA-M)를 맵마다 원작 사다리 전부로).
    /// 사다리 = 원작 tpglist 종류 2 판정 개체 (MapWalkArea.Ladders — 맵 조립이 원작 xml 에서 넣음, 서버 walk json "ladders" 와 같은 값).
    /// 게임 맵 24곳: 11 · 132 · 133 · 155 · 156(헬기착륙장) · 179 · 198 · 213 · 1015 · 20132 · 20133 · 60133 · 70133 · 90155 · 110011 · 110908 · 111908 · 140179 · 150198 · 170211 · 170213 · 200214 · 250213 · 251213.
    /// 규칙 = Shared LadderClimb (중국판 hmzy.exe 0x5450f0 잡기 · 0x415d20 오르기 · 0x422030 CA_HANG2JUMP · 0x41b3c0 앞으로 0.32m) — 서버 시험 LadderDropTests 와 같은 코드.
    /// </summary>
    public sealed partial class TownController
    {
        readonly LadderClimb _ladder = new LadderClimb();
        /// <summary>사다리에 매달림 · 올라서는 동작 중 = LocalPlayer 이동 · 높이를 여기서 (ExternalMove). 피드백 #37: 이 동안 A · 스킬 키 없음 (TownController.Combat TryUse)</summary>
        bool _climbing => _ladder.Busy;
        bool _ladderGuide3Shown;

        /// <summary>Start 에서 (튜토리얼 뒤): 이 맵에 원작 사다리가 있으면 매 프레임 사다리 처리를 붙임</summary>
        void InitLadder()
        {
            var area = MapWalkArea.Current;
            if (area == null || _me == null) return;
            int n = area.LadderList.Count;
            if (n == 0) return;
            var prev = _me.ExternalMove;
            _me.ExternalMove = () => _climbing || (prev != null && prev());   // 사다리 중엔 이동 · 높이를 여기서 (UpdateLadder)
            gameObject.AddComponent<LadderHost>().Tick = UpdateLadder;
            Debug.Log($"[GhostX] 맵 {_mapId}: 원작 사다리 {n}개 (tpglist 종류 2) — 걸어가 잡고 ↑↓ 로 오르내림");
        }

        /// <summary>
        /// 원작 그대로 (중국판 exe — LadderClimb 주석): 땅에서 움직이다 사다리 판정 상자(사다리 앞 1m 까지) 안에 들어가면 잡음 →
        /// 사다리 앞(사다리 쪽 끝 − 0.6)에 붙어 사다리 쪽을 봄. ↑ = 오름 · ↓ = 내림 1.0 m/초(탑승 합체 2.4배, 입력 없으면 그 자세로 멈춤),
        /// 위 끝(정수(maxY) − 1.6)을 넘으면 y 정수(maxY) 에서 CA_HANG2JUMP — **동작 동안은 이동 · 사다리 잡기 없음(원작 상태 0xa)**,
        /// 끝나면 바라보는 쪽으로 0.32m(탑승 0.5m, 원작 동작 끝 처리 0x41b3c0) → 위층 바닥에 서고 대기.
        /// 아래 끝(minY + 0.5)에서 0.62 물러나 낙하(CA_FALL1). 위층에서 사다리 쪽으로 걸어 들어가면 y = maxY − 1.4 에서 잡음(점프로 뛰어내리면 안 잡음 — QA #17).
        /// 튜토리얼 맵 11 은 안내 「위쪽(↑)으로 올라가세요」(3) · 「오른쪽(→)으로 사다리에서 내리세요」(4) (중국판 tyro.png 칸 3 · 4).
        /// 높이는 클라, 서버는 x·z + 발 높이(C2S_Move.Y)를 같은 keepout · 칸 높이 규칙으로 봄.
        /// </summary>
        void UpdateLadder(float dt)
        {
            if (_meView == null || _me == null || S == null) return;
            var area = MapWalkArea.Current;
            if (area == null) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            var t = _meView.transform;
            var p = t.position;
            bool typing = _me.InputBlocked != null && _me.InputBlocked();   // 채팅 입력 · 대화창 · 튜토리얼 잠금 등 이동 잠금이면 방향키를 사다리에도 안 씀
            bool up = !typing && kb.upArrowKey.isPressed, down = !typing && kb.downArrowKey.isPressed;
            bool mounted = _meView.WeaponFamily == 4 && _meView.Armed;
            float x = p.x, y = p.y, z = p.z;
            if (_ladder.State == LadderClimb.Phase.Top)
            {
                // 올라서는 동작(CA_HANG2JUMP) 중 — 원작 상태 0xa: 이동 · 잡기 없음. 끝나면 앞으로 0.32m 옮기고 놓음 (LocalPlayer 가 위층 바닥에 세움)
                if (S.Dead || _meView.IsDead) { _ladder.Reset(); return; }
                if (!_ladder.TickTop(dt, ref x, ref z, mounted)) return;
                t.position = new Vector3(x, y, z);
                Debug.Log($"[GhostX] 사다리 위 끝 — 올라서기 끝, 위층에 섬 ({x:0.00}, {y:0.00}, {z:0.00})");
                _me.QueueSync(0.05f);   // 바뀐 x·z · 발 높이를 바로 서버에
                return;
            }
            if (!_ladder.Busy)
            {
                // 원작 0x415010: 땅에서 움직일 때(0x1f78)만 판정 상자를 봄 — 점프 · 잠금 · 장면 · 죽음이면 안 잡음
                if (typing || GhostX.Client.QuestFx.Busy || S.Dead || _meView.IsDead) return;
                // 피드백 #37: 공격 · 스킬 · 대쉬 동작 중엔 안 잡음 — 원작은 그동안 달리기 상태가 아니라 이동 플래그(0x1f78)가 안 켜짐(0x41f618 · 스킬 0x11 키 처리 없음).
                // 스킬 이펙트 · 남은 타격이 사다리 위에서 이어지는 반쪽 상태 방지
                if (_meView.IsAttacking) return;
                bool moving = up || down || kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed;
                if (!_ladder.TryGrab(area.LadderList, ref x, ref y, ref z, moving, !_meView.IsJumping, mounted, down && !up ? -1 : 1, out float yaw)) return;
                _ladderGuide3Shown = false;
                t.SetPositionAndRotation(new Vector3(x, y, z), CharacterView.DirToRotation(yaw));   // 사다리 쪽 (원작 방향 4 · 6 · 2)
                _meView.PlayClimb(_ladder.Dir < 0, !(up || down));
                _me.SendClimbState();   // 피드백 #37: 서버에 사다리 상태(Climb) — 놓을 때 QueueSync 가 대기/달리기로 풂. 그동안 공격 · 스킬 서버 거절
                Debug.Log($"[GhostX] 사다리 잡음 ({x:0.00}, {y:0.00}, {z:0.00}) · 방향 {yaw:0}°");
                return;
            }
            if (S.Dead || _meView.IsDead) { _ladder.Reset(); _meView.EndClimb(); return; }
            // 원작 0x415d20: 이동 벡터 z(↑ +1 · ↓ −1)만 오르내림, 탑승 합체면 2.4배. 입력이 없으면 방향 값은 그대로 1 이고 자리 · 동작 멈춤
            float vy = up && !down ? 1f : down && !up ? -1f : 0f;
            var step = _ladder.Climb(ref x, ref y, ref z, vy, dt, mounted);
            if (step == LadderClimb.Step.Hold) { _meView.PlayClimb(_ladder.Dir < 0, true); return; }   // 0x415f01: 속도 0 이면 아무것도 안 함
            if (step == LadderClimb.Step.Climb)
            {
                t.position = new Vector3(x, y, z);
                _meView.PlayClimb(vy < 0f, false);
                if (_tut && !_ladderGuide3Shown && vy > 0f) { _ladderGuide3Shown = true; TutGuide(3); }
                return;
            }
            var at = new Vector3(x, y, z);
            if (step == LadderClimb.Step.ReachTop)
            {
                // 위 끝 (0x415f23 → 0x422030 CA_HANG2JUMP): y 정수(maxY) 에서 올라서는 동작 — 끝날 때까지 Top (위 분기)
                t.position = at;
                float len = _meView.PlayClimbTop();
                _ladder.BeginTop(len);
                if (_tut) TutGuide(4);
                Debug.Log($"[GhostX] 사다리 위 끝 — 올라서는 동작 {len:0.00}초 ({at.x:0.00}, {at.y:0.00}, {at.z:0.00})");
                return;
            }
            if (step == LadderClimb.Step.ReleaseBottom)
            {
                // 아래 끝 (0x415efa → 0x4223b0 CA_FALL1): 0.62 물러나 떨어짐 — 루트는 바닥에, 모델은 지금 높이에서 낙하
                float ground = GroundHeight.TrySample(at.x, at.z, at.y + 0.35f, 30f, out var gy) ? gy : at.y;
                ground = Mathf.Max(ground, area.HiddenFloor(at.x, at.z, at.y));
                t.position = new Vector3(at.x, ground, at.z);
                _meView.EndClimb();
                _meView.StartDrop(at.y - ground);
                Debug.Log($"[GhostX] 사다리 아래 끝 — 놓고 떨어짐 ({at.x:0.00}, {at.y:0.00} → {ground:0.00}, {at.z:0.00})");
            }
            _me.QueueSync(0.05f);   // 바뀐 x·z · 발 높이를 바로 서버에
        }
    }

    /// <summary>사다리 매 프레임 (Update 공용 줄을 건드리지 않게 따로 — TutorialHost 와 같은 방식)</summary>
    public sealed class LadderHost : MonoBehaviour
    {
        public System.Action<float> Tick;
        void Update() => Tick?.Invoke(Time.deltaTime);
    }
}
