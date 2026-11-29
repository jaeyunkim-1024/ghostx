using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// NPC 대화 카메라 = 원작 경로 카메라 (중국판 hmzy.exe — 같은 엔진. 한국판 exe 는 보호되어 못 읽음).
    /// 근거: 01.Rebuild/03.원작_동작_분석/32-NPC_대화_카메라.md
    /// - NPC 갱신 0x538840 이 대화를 시작할 때 키 3개 경로 카메라를 만든다 (0x538c6c~0x539be3):
    ///   0초 = 그 순간 카메라 자리·각 → 1.5초 → 2.6초 (double 0x83a048 · 0x83a030). 모든 NPC 같은 시각.
    /// - 키 1·2 = NPC 발 + 원작 좌표 오프셋(0x40a8c0 = 단순 더하기 → 월드 고정, NPC 방향과 무관). 오프셋·각은 NPC 모델 번호(npcface, NPC +0x674)별 표.
    /// - 2.6초 뒤에는 마지막 키에 머묾 (경로 카메라 갱신 0x40b260 에 끝 처리 없음).
    /// - 끝 = 대화창 닫기·상자 이탈에서 0x43c260(1) 로 경로 카메라를 빼면 그 순간 평소 따라가는 카메라 (보간 없음).
    ///   리메이크: 그 NPC 와의 대화 세션(TownController.NpcSession.cs)이 끝날 때 빼고, 평소 카메라로 ReturnTime 동안 부드럽게 (QA #42 사용자 지정).
    /// 보간 규칙은 합체 카메라·장면 8888 과 같은 OriginalPathCamera (06-카메라.md §10-2).
    /// FollowCamera 가 매 프레임 Apply 를 먼저 부르고, 도는 동안은 따라가는 카메라를 갱신하지 않는다 (원작 카메라 목록 맨 위만 그림).
    /// </summary>
    public sealed class NpcTalkCamera
    {
        /// <summary>원작 표 한 줄: 키 1·2 오프셋(원작 좌표 x, y, z — NPC 발 기준)과 각(위아래, 좌우) 원작 단위</summary>
        readonly struct Shot
        {
            public readonly Vector3 Off1, Off2;
            public readonly int Pitch1, Yaw1, Pitch2, Yaw2;
            public readonly string Addr;
            public Shot(string addr, float x1, float y1, float z1, int p1, int w1, float x2, float y2, float z2, int p2, int w2)
            {
                Addr = addr; Off1 = new Vector3(x1, y1, z1); Off2 = new Vector3(x2, y2, z2);
                Pitch1 = p1; Yaw1 = w1; Pitch2 = p2; Yaw2 = w2;
            }
        }

        /// <summary>키 1 시각 (double 0x83a048)</summary>
        public const float Key1Time = 1.5f;
        /// <summary>키 2 시각 = 경로 끝 (double 0x83a030)</summary>
        public const float Key2Time = 2.6f;

        /// <summary>원작 모델 번호 → 표 (바이트 표 0x539cc8 → 점프 표 0x539c90). 없는 번호 = 기본 분기 0x539ac0</summary>
        static readonly Dictionary<int, Shot> Shots = new Dictionary<int, Shot>
        {
            { 1,  new Shot("0x538d75", -0.04f, 1.295f, -1.907f, 2400, 0,   -0.04f, 1.295f, -0.907f, 312, -2756) },
            { 2,  new Shot("0x538e8c",  0f,    1.0f,   -2.0f,   400,  0,    0f,    1.0f,   -1.0f,   1600, -2200) },
            { 3,  new Shot("0x538fa0",  0f,    1.4f,   -1.2f,   2400, 0,    0f,    1.4f,   -1.2f,   0,    -3000) },
            { 4,  new Shot("0x539094",  0.022f, 1.4f,  -2.009f, 2400, 0,    0.022f, 1.4f,  -1.009f, 3120, -2912) },
            { 5,  new Shot("0x5391ab", -0.04f, 1.295f, -2.1f,   2400, 0,   -0.04f, 1.295f, -1.1f,   1600, -2756) },
            { 6,  new Shot("0x5392c2",  0f,    1.1f,   -1.6f,   2400, 0,    0f,    1.1f,   -1.6f,   1200, -2400) },
            { 18, new Shot("0x5392c2",  0f,    1.1f,   -1.6f,   2400, 0,    0f,    1.1f,   -1.6f,   1200, -2400) },
            { 7,  new Shot("0x5393b9", -0.352f, 0.806f, -1.357f, 2400, 0,  -0.352f, 0.806f, -1.357f, 1093, 932) },
            { 9,  new Shot("0x5394b3",  0f,    1.2f,   -1.6f,   2400, 0,    0f,    1.2f,   -1.6f,   3800, -2400) },
            { 10, new Shot("0x5395aa", -0.2f,  0.62f,  -1.34f,  0,    0,   -0.2f,  0.62f,  -1.34f,  -208, -1153) },
            { 16, new Shot("0x5396a1",  0f,    1.21f,  -2.5f,   400,  0,    0f,    1.21f,  -1.5f,   1600, -2200) },
            { 20, new Shot("0x5397b5", -0.229f, 0.743f, -1.384f, 400, 0,   -0.229f, 0.743f, -1.384f, 2132, -1144) },
            { 21, new Shot("0x5398af", -0.034f, 1.002f, -1.259f, 400, 0,   -0.034f, 1.002f, -1.259f, 2496, -2334) },
            { 22, new Shot("0x5399a9", -0.352f, 0.806f, -1.957f, 2400, 0,  -0.352f, 0.806f, -1.357f, 2400, 932) },
            { 23, new Shot("0x5399a9", -0.352f, 0.806f, -1.957f, 2400, 0,  -0.352f, 0.806f, -1.357f, 2400, 932) },
        };
        /// <summary>그 밖의 모델 (8 · 11~15 · 17 · 19 · 24 이상 · 0) — 원작 기본 분기 (대체값 아님)</summary>
        static readonly Shot DefaultShot = new Shot("0x539ac0", 0f, 1.4f, -2.2f, 400, 0, 0f, 1.4f, -1.2f, 1600, -2200);

        readonly float[] _t = { 0f, Key1Time, Key2Time };
        readonly Vector3[] _pos = new Vector3[3];
        readonly Vector3[] _rot = new Vector3[3];
        int _seg;
        float _start;

        /// <summary>대화 카메라가 켜져 있는지 (원작: 카메라 목록에 이 경로 카메라가 있음)</summary>
        public bool Active { get; private set; }
        /// <summary>찍고 있는 NPC 번호 (로그·끝 판정용)</summary>
        public int NpcId { get; private set; }

        /// <summary>"n00004" → 4. 원작 모델 번호 = NPC +0x674 = 배치 표 npcface (n%05d, 0x536c91)</summary>
        public static bool TryModelNumber(string model, out int number)
        {
            number = 0;
            if (string.IsNullOrEmpty(model) || model.Length < 2 || (model[0] != 'n' && model[0] != 'N')) return false;
            return int.TryParse(model.Substring(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out number);
        }

        /// <summary>
        /// 대화 시작 (원작 0x538c03~0x539be3). cam = 지금 게임 카메라, npcFeet = NPC 발 위치(게임 좌표).
        /// 원작 좌표 → 게임 좌표는 x·z 부호 반대, 각은 OriginalPathCamera.GameRotation(좌우 + 180°).
        /// </summary>
        public bool Begin(Transform cam, int npcId, string npcName, string model, Vector3 npcFeet)
        {
            if (cam == null) { Debug.LogError($"[GhostX] NPC 대화 카메라: 게임 카메라가 없어 시작하지 못함 (NPC {npcId} {npcName})"); return false; }
            if (!TryModelNumber(model, out var number))
            {
                Debug.LogError($"[GhostX] NPC 대화 카메라: NPC {npcId} {npcName} 의 모델 \"{model}\" 에서 원작 모델 번호(n 번호)를 읽지 못함 → 대화 카메라 없이 대화만 함");
                return false;
            }
            var shot = Shots.TryGetValue(number, out var s) ? s : DefaultShot;

            // 키 0 = 그 순간 카메라 자리·각. 원작은 먼저 도는 경로 카메라를 모두 뺀 뒤(0x41e310) 읽음 → 혹시 대화 카메라가 이미 켜져 있으면
            // 지난번 키 0 = 그동안 멈춰 있던 따라가는 카메라 자리를 그대로 씀.
            // 원작 0x43d7e0 은 각 & 0xffff 만 함 — 리메이크는 부호 있는 각으로 넣음 (모드 0 의 10.5° 내려다봄 = +1911. 합체 카메라와 같게 — 32 문서 §4, 추정)
            if (!Active)
            {
                var e = cam.eulerAngles;
                _pos[0] = cam.position;
                _rot[0] = new Vector3((int)(Mathf.DeltaAngle(0f, e.x) * OriginalPathCamera.AngleUnit),
                                      (int)(Mathf.DeltaAngle(FollowCamera.OriginalYaw, e.y) * OriginalPathCamera.AngleUnit), 0f);
            }
            _pos[1] = npcFeet + new Vector3(-shot.Off1.x, shot.Off1.y, -shot.Off1.z);
            _rot[1] = new Vector3(shot.Pitch1, shot.Yaw1, 0f);
            _pos[2] = npcFeet + new Vector3(-shot.Off2.x, shot.Off2.y, -shot.Off2.z);
            _rot[2] = new Vector3(shot.Pitch2, shot.Yaw2, 0f);
            _seg = 0;
            _start = Time.time;
            _applied = false;
            Returning = false;   // 돌아가는 도중 다시 말 걸면 키 0 = 지금(돌아가던) 카메라 자리
            Active = true;
            NpcId = npcId;
            Debug.Log($"[GhostX] NPC 대화 카메라 시작: {npcName} (번호 {npcId}, 모델 {number}, 원작 표 {shot.Addr}) · 1.5초 뒤 ({_pos[1].x:0.00}, {_pos[1].y:0.00}, {_pos[1].z:0.00}) · 2.6초 뒤 ({_pos[2].x:0.00}, {_pos[2].y:0.00}, {_pos[2].z:0.00})");
            CheckInsideMap(npcId, npcName, npcFeet);
            return true;
        }

        /// <summary>
        /// 대화 카메라 → 평소 카메라로 돌아가는 시간 (QA #42, 2026-11-30 사용자 지정 "창을 다 닫으면 원래 카메라로 부드럽게").
        /// 원작은 0x43c260(1) 로 그 순간 바로 바꿈(보간 없음) — 원작 숫자 없음, 들어가는 경로(1.5초 + 1.1초)보다 짧게 정함
        /// </summary>
        public const float ReturnTime = 0.6f;

        Vector3 _lastPos;
        Quaternion _lastRot;
        bool _applied;
        float _returnStart = -10f;

        /// <summary>평소 카메라로 부드럽게 돌아가는 중 (End 뒤 ReturnTime 동안)</summary>
        public bool Returning { get; private set; }

        /// <summary>
        /// 끝 (원작 0x43c260(1) = 경로 카메라 빼기). 리메이크는 그 순간 자리에서 평소 따라가는 카메라 자리로 ReturnTime 동안 부드럽게 (QA #42 사용자 지정).
        /// 따라가는 카메라는 대화 동안 멈춰 있었으므로 돌아가는 곳 = 대화 전 자리
        /// </summary>
        public void End(string reason)
        {
            if (!Active) return;
            Active = false;
            Returning = _applied;
            _returnStart = Time.time;
            Debug.Log($"[GhostX] NPC 대화 카메라 끝 (NPC {NpcId}): {reason} → 평소 카메라로 {ReturnTime:0.0}초 동안 부드럽게 돌아감");
        }

        /// <summary>FollowCamera.LateUpdate 가 맨 먼저 부름. 켜져 있으면 카메라를 경로대로 두고 true</summary>
        public bool Apply(Transform cam)
        {
            if (!Active || cam == null) return false;
            // 원작: 2.6초 뒤에도 경로 카메라는 남아 마지막 키에 머묾 (구간 n−2, u ≤ 1)
            OriginalPathCamera.Sample(Time.time - _start, _t, _pos, _rot, ref _seg, out var p, out var r);
            var q = OriginalPathCamera.GameRotation(r);
            cam.SetPositionAndRotation(p, q);
            _lastPos = p; _lastRot = q; _applied = true;
            return true;
        }

        /// <summary>
        /// FollowCamera.LateUpdate 가 평소 카메라 자리를 정한 뒤 부름: 돌아가는 중이면 대화 카메라 마지막 자리 → 지금 평소 카메라 자리 사이로 둠
        /// (끝 자리는 매 프레임 평소 카메라를 따라가므로 도착하는 순간 이어짐, 부드러운 시작 · 끝 = smoothstep)
        /// </summary>
        public void ApplyReturn(Transform cam)
        {
            if (!Returning || cam == null) return;
            float u = (Time.time - _returnStart) / ReturnTime;
            if (u >= 1f) { Returning = false; return; }
            float s = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(u));
            cam.SetPositionAndRotation(Vector3.Lerp(_lastPos, cam.position, s), Quaternion.Slerp(_lastRot, cam.rotation, s));
        }

        /// <summary>다른 경로 카메라(이벤트 장면 · 합체)가 카메라를 잡으면 돌아가기를 그만둠</summary>
        public void CancelReturn() => Returning = false;

        /// <summary>
        /// 확인용: 원작 경로 카메라는 충돌 처리가 없어 값을 바꾸지 않는다. 키 자리가 맵 걷는 칸 밖이거나 바닥 아래면 알림
        /// (원작 배치에서는 키가 NPC 앞 대화 상자 = 플레이어가 서는 걷는 칸 위라 걸리지 않아야 함. 맵 벽에는 충돌체가 없어 걷는 칸으로 봄)
        /// </summary>
        void CheckInsideMap(int npcId, string npcName, Vector3 npcFeet)
        {
            var area = MapWalkArea.Current;
            for (int i = 1; i < 3; i++)
            {
                var k = _pos[i];
                float ground = GroundHeight.Sample(k.x, k.z, npcFeet.y);
                if (k.y <= ground + 0.05f)
                    Debug.LogError($"[GhostX] NPC 대화 카메라: {npcName} (번호 {npcId}) 키 {i} 자리 ({k.x:0.00}, {k.y:0.00}, {k.z:0.00}) 가 바닥 높이 {ground:0.00} 아래 — 원작 값 그대로 둠, NPC 배치 확인 필요");
                if (area != null && area.Rects.Count > 0 && !area.IsWalkable(k.x, k.z))
                    Debug.LogWarning($"[GhostX] NPC 대화 카메라: {npcName} (번호 {npcId}) 키 {i} 자리 ({k.x:0.00}, {k.z:0.00}) 가 맵 {area.MapId} 걷는 칸 밖 — 벽·물체 안일 수 있음 (원작 값 그대로 둠, NPC 위치·방향 확인 필요)");
            }
        }
    }
}
