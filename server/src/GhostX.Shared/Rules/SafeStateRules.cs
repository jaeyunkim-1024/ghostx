using System;

namespace GhostX.Shared.Rules
{
    /// <summary>
    /// 퀘스트 대화 · 이벤트 장면 동안 몬스터 상호작용 없음 (사용자 지정 2026-11-30 — 「퀘스트창 진행 중 · 컷신 나올 때 몬스터에 맞아서 죽음. 그때 상호작용 일어나선 안 됨」).
    /// 원작 근거: 중국판 hmzy.exe 의 장면(0x557580)·조사 성공 카메라는 클라 입력 잠금(0x4316e0(1))·정지만 하고 서버에 알리지 않음,
    /// NPC 대화창도 서버 패킷 없음(32-NPC_대화_카메라.md) → 원작은 그동안 몬스터가 계속 노리고 때림(ESC 메뉴와 같음, 23 문서 §7-1). 리메이크는 사용자 지정으로 보호.
    /// 문서 27-이벤트장면_트리거_연출.md §「장면 · 대화 중 보호」.
    ///
    /// 서버 판정 기준 (악용 방지):
    ///  - 대화(Talk): 그 NPC 가 같은 맵 · 말 거는 거리(talk_range + 여유) 안일 때만. 한 번 연 대화 세션 최대 TalkMaxSeconds, 같은 NPC 로 다시 켜도 늘지 않음(닫고 D 로 다시 말 걸어야).
    ///    NPC 에게서 멀어지면 · 맵 이동 · 끊김 · 닫힘이면 풀림.
    ///  - 장면(Scene): 서버가 장면 계기(퀘스트 수락 · 완료 성공, 조사 성공, 맵 입장, 보스 처치 · 미션 클리어 알림)를 보낸 뒤 SceneGrantSeconds 안에서만,
    ///    계기 하나에 장면 SceneGrantCount 개까지. 장면 하나 최대 SceneMaxSeconds(가장 긴 원작 장면 + 여유). 앞 장면이 끝난 뒤 SceneChainSeconds 안의 다음 장면(줄 선 장면)도 인정(개수는 같이 셈).
    ///  - 보호 중: 몬스터가 노리지 않음(쫓던 몬스터는 다른 대상 · 없으면 제자리 복귀), 몬스터 피해 0, 내 공격 · 스킬 요청 거절. 자연 회복 등 다른 규칙은 그대로.
    /// </summary>
    public static class SafeStateRules
    {
        /// <summary>NPC 대화 세션 한 번 상한 (초) — 원작 숫자 없음, 퀘스트 대사 여러 쪽 · 상점 둘러보기 여유</summary>
        public const float TalkMaxSeconds = 180f;
        /// <summary>장면 길이에 더하는 여유 (페이드 인 · 아웃 0.35 + 0.45 초 × 2 · 무대 맵 불러오기 · 패킷 지연)</summary>
        public const float SceneSlackSeconds = 5f;
        /// <summary>가장 긴 원작 장면 (event_scenes.csv scenetime 최대 72초 — Shared 테스트가 확인)</summary>
        public const float LongestSceneSeconds = 72f;
        /// <summary>장면 하나 보호 상한 = 가장 긴 장면 + 여유</summary>
        public const float SceneMaxSeconds = LongestSceneSeconds + SceneSlackSeconds;
        /// <summary>장면 번호 없는 잠금(맵 입장 장면 전 3초 · 조사 성공 카메라 · 장면 시작 페이드)의 최소 보호 (초)</summary>
        public const float LockMinSeconds = 3f;
        /// <summary>서버 장면 계기 뒤 장면 시작을 인정하는 시간 (초) — 맵 불러오기 · 페이드 · 맵 입장 3초 대기 여유</summary>
        public const float SceneGrantSeconds = 30f;
        /// <summary>계기 하나로 인정하는 장면 수 (수락 장면 + 맵 입장 장면 + 첫 입장 장면이 겹치는 경우)</summary>
        public const int SceneGrantCount = 3;
        /// <summary>앞 장면이 끝난 뒤 다음 장면(줄 선 장면)을 이어서 인정하는 시간 (초)</summary>
        public const float SceneChainSeconds = 5f;

        /// <summary>장면 번호 자리의 리메이크 연출 종류 (음수): −1 요괴병기 진화 장면(장면 8888, 21초 — 진화 성공 뒤에만) · −2 튜토리얼 입력 잠금(튜토리얼 방에서만) · −3 퀘스트 조사(서버가 직접)</summary>
        public const int EvolveSceneId = -1, TutorialLockId = -2, InvestigateId = -3;
        /// <summary>요괴병기 진화 장면 길이 (원작 장면 8888 scenetime 21 — 클라 EvolveScene.SceneSeconds 와 같음)</summary>
        public const float EvolveSceneSeconds = 21f;

        /// <summary>
        /// 휴대폰 전화가 울린 순간부터 대화창 알림(SafeKind.Phone)이 올 때까지의 보호 상한 (초, 2026-11-30 — 내 공격 · 스킬 요청이면 바로 풀림).
        /// 원작 숫자 없음 — 다른 창(NPC 대화 세션)이 닫힐 때까지 전화 대화가 미뤄지는 여유
        /// </summary>
        public const float PhoneRingSeconds = 30f;
        /// <summary>전화 대화창 한 번 보호 상한 (초, 피드백 #39 2026-12-01) — NPC 대화 세션과 같은 값 (원작 숫자 없음). 다시 알려도 늘지 않음</summary>
        public const float PhoneMaxSeconds = TalkMaxSeconds;

        /// <summary>
        /// 인게임 [리포트] 창 한 번 보호 상한 (초, 사용자 지정 2026-12-04 — 「리포트 보낼 땐 몬스터와 상호작용 · 공격 아무것도 없어야 해, NPC 와 대화할 때처럼」).
        /// 리포트는 원작에 없는 리메이크 기능이라 원작 숫자 없음 → NPC 대화 세션과 같은 값 (악용 방지도 대화 보호 수준). 다시 알려도 늘지 않음(닫고 다시 눌러야)
        /// </summary>
        public const float ReportMaxSeconds = TalkMaxSeconds;

        /// <summary>리포트 창 보호 인정: 쓰러짐 · 맵 준비 전이면 안 됨 (대화 보호와 같은 조건 — 거리 조건은 상대가 없어 없음)</summary>
        public static bool ReportAllowed(bool dead, bool ready) => !dead && ready;

        /// <summary>
        /// 서버가 보고 전화를 거는 퀘스트 (클라 QA-48: finish/phone = 1 이고 자동 완료가 아님 → 달성 1초 뒤 휴대폰 보고 대화). 이때 전화 대화창 보호를 인정
        /// </summary>
        public static bool PhoneReportRings(bool finishPhone, bool finishAuto) => finishPhone && !finishAuto;

        /// <summary>
        /// 전화 대화창 보호 인정 (피드백 #39): 서버가 건 전화(수락 제안 전화 · 보고 전화)로 연 대화만. 휴대폰 퀘스트 창(L)에서 직접 다시 연 대화는
        /// 언제든 열 수 있어 전투 중 「피하기 단추」가 되므로 인정 안 함 (휴대폰 퀘스트 창 자체도 메뉴라 보호 없음 — 27 문서 표)
        /// </summary>
        public static bool PhoneTalkAllowed(bool serverRang, bool questKnown, bool dead) => serverRang && questKnown && !dead;

        /// <summary>클라가 알린 남은 예상 초 → 서버 보호 초 (여유 더하고 상한으로 자름, 이상한 값은 상한)</summary>
        public static float SceneSeconds(float requested)
        {
            if (float.IsNaN(requested) || float.IsInfinity(requested) || requested <= 0f) return LockMinSeconds + SceneSlackSeconds;
            return Math.Min(Math.Max(requested, LockMinSeconds) + SceneSlackSeconds, SceneMaxSeconds);
        }
    }
}
