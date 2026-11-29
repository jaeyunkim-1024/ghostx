using System;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 사다리 오르내리기 상태 (QA-M 2026-11-29 — 3-1 QA #11, 클라 TownController.Tutorial 과 서버 시험이 같이 씀). 좌표 = 게임 좌표 (원작 = (−x, y, −z)).
    /// 판정 상자 · 잡기 · 오르기 숫자는 TutorialRules.LadderTest (중국판 hmzy.exe 0x5450f0 · 0x415d20) 그대로.
    /// <para>
    /// QA #11 원인: 위 끝에서 CA_HANG2JUMP 를 틀자마자 사다리를 놓아(이동 판정 다시 켬) 올라선 자리(원작 x maxX − 0.3 = 30.78)가 아직 잡기 상자
    /// (사다리 앞 1m ~ maxX 31.08, 높이 ~8.11) 안이었음 → → 를 누르는 순간 "움직이며 상자 안" 이라 다시 잡혀(y = maxY − 1.4 = 6.71) 허공에 매달림 · 무한 반복.
    /// </para>
    /// <para>
    /// 원작 (중국판 exe 확인): 0x422030 = 상태 0xa + CA_HANG2JUMP(탑승 합체 _4). 상태 0xa 동안 땅 이동 처리 0x415010 은 아무것도 안 함(0x415041~0x415059 —
    /// 사다리 잡기도 안 봄). 동작이 끝나면(동작 끝 처리 0x41b1f4~0x41b466) 자리 += 바라보는 방향(+0x4f0) × 0.32 (CA_HANG2JUMP_4 면 0.5) 후 CA_STAND(상태 1).
    /// → 원작 x 30.78 + 0.32 = 31.10 (잡기 상자 maxX 31.08 밖 · 위층 걷는 사각형 2014 x ≥ 31 안) 에 섬 → 그다음 → 로 위층을 걸음.
    /// </para>
    /// </summary>
    public sealed class LadderClimb
    {
        public enum Phase { None, Climb, Top }

        /// <summary>한 번 처리의 결과</summary>
        public enum Step { None, Grab, Climb, Hold, ReachTop, TopDone, ReleaseBottom }

        /// <summary>원작 동작 끝 처리 0x41b3c0: CA_HANG2JUMP 끝 = 바라보는 방향으로 0.32m</summary>
        public const float Hang2JumpForward = 0.32f;
        /// <summary>원작 0x41b374: CA_HANG2JUMP_4(탑승 합체) 끝 = 0.5m</summary>
        public const float Hang2JumpForwardMount = 0.5f;

        public Phase State { get; private set; }
        /// <summary>원작 0x415d20 방향 값: 1 = 오름(입력이 없을 때도 1), −1 = 내림</summary>
        public int Dir { get; private set; } = 1;
        /// <summary>잡을 때 바라보게 된 원작 방향 (45° 단위 — 회전 2 사다리면 6 = 270° = 원작 +x)</summary>
        public int Facing { get; private set; }
        /// <summary>올라서는 동작(CA_HANG2JUMP) 남은 시간 (초)</summary>
        public float TopLeft { get; private set; }

        public bool Busy => State != Phase.None;

        public void Reset() { State = Phase.None; TopLeft = 0f; Dir = 1; }

        /// <summary>
        /// 잡기 (원작 0x415010 → 0x558ab0 → 0x5450f0): 땅에서 움직이는 중(점프 · 낙하 아님)일 때만, 판정 상자(사다리 앞 1m 까지) 안이면 사다리 앞에 붙이고 사다리 쪽을 봄.
        /// 잡혔으면 자리(x, y, z)를 옮기고 바라볼 각도(도)를 돌려줌. 올라서는 동작 중(Top)엔 안 잡음 (원작 상태 0xa).
        /// </summary>
        public bool TryGrab(ref float x, ref float y, ref float z, bool moving, bool grounded, bool mounted, int wantDir, out float yawDeg)
        {
            yawDeg = 0f;
            if (State != Phase.None || !moving || !grounded) return false;
            float ox = -x, oy = y, oz = -z;
            int dir = 0;
            if (!TutorialRules.LadderTest(ref ox, ref oy, ref oz, ref dir, mounted)) return false;
            x = -ox; y = oy; z = -oz;
            Facing = dir;
            yawDeg = dir * 45f;
            Dir = wantDir < 0 ? -1 : 1;
            State = Phase.Climb;
            return true;
        }

        /// <summary>
        /// 오르내리기 한 프레임 (원작 0x415d20): vy = ↑ +1 · ↓ −1 · 없음 0 (0 이면 자리 · 동작 멈춤 = Hold). 속도 1.0 m/초 (탑승 합체 2.4배).
        /// 위 끝을 넘으면 y 정수(maxY) · x maxX − 0.3 으로 옮기고 ReachTop(→ Top 상태, 부르는 쪽이 CA_HANG2JUMP 를 틀고 BeginTop),
        /// 아래 끝을 넘으면 0.62 물러난 자리로 ReleaseBottom(→ None, 부르는 쪽이 CA_FALL1 낙하).
        /// </summary>
        public Step Climb(ref float x, ref float y, ref float z, float vy, float dt, bool mounted)
        {
            if (State != Phase.Climb) return Step.None;
            if (vy == 0f) return Step.Hold;   // 0x415f01: 속도 0 이면 아무것도 안 함 (방향 값은 그대로)
            int d = vy > 0f ? 1 : -1;
            Dir = d;
            float speed = TutorialRules.ClimbSpeed * (mounted ? TutorialRules.ClimbMountScale : 1f);
            float ox = -x, oy = y + d * speed * dt, oz = -z;
            bool inside = TutorialRules.LadderTest(ref ox, ref oy, ref oz, ref d, mounted);
            x = -ox; y = oy; z = -oz;
            if (inside) return Step.Climb;
            if (Dir > 0) { State = Phase.Top; TopLeft = 0f; return Step.ReachTop; }
            State = Phase.None;
            return Step.ReleaseBottom;
        }

        /// <summary>올라서는 동작 길이(초)를 정함 — ReachTop 바로 뒤 (클립이 없으면 0 → 다음 TickTop 에서 바로 끝)</summary>
        public void BeginTop(float clipSeconds)
        {
            if (State != Phase.Top) return;
            TopLeft = Math.Max(0f, clipSeconds);
        }

        /// <summary>
        /// 올라서는 동작 중 한 프레임. 끝나면 원작처럼 바라보는 방향으로 0.32m(탑승 합체 0.5m) 옮기고 true (→ None, 부르는 쪽이 대기 동작 · 서버 알림).
        /// 동작 중엔 이동 · 잡기 없음 (원작 상태 0xa).
        /// </summary>
        public bool TickTop(float dt, ref float x, ref float z, bool mounted)
        {
            if (State != Phase.Top) return false;
            TopLeft -= dt;
            if (TopLeft > 0f) return false;
            float f = mounted ? Hang2JumpForwardMount : Hang2JumpForward;
            ForwardOrig(Facing, out float fx, out float fz);
            x -= fx * f;   // 원작 +x = 게임 −x
            z -= fz * f;
            State = Phase.None;
            TopLeft = 0f;
            return true;
        }

        /// <summary>원작 방향(45° 단위) → 원작 앞 벡터 (기본 앞 (0, 0, −1) 을 D3D Y 회전 — 원작 +0x4fc → +0x4f0, 0x687572 · 0x68705f)</summary>
        public static void ForwardOrig(int dir, out float fx, out float fz)
        {
            double a = dir * Math.PI / 4.0;
            fx = (float)-Math.Sin(a);   // x' = x·cos + z·sin, z = −1
            fz = (float)-Math.Cos(a);   // z' = −x·sin + z·cos
            if (Math.Abs(fx) < 1e-6f) fx = 0f;
            if (Math.Abs(fz) < 1e-6f) fz = 0f;
        }
    }
}
