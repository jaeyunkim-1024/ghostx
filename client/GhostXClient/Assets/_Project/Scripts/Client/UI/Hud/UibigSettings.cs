using UnityEngine;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// UIBIG — 인게임 팝업 창 가독성 개편 (사용자 지시 2026-11-29, 그래픽 개선 — 원작 배치 · 동작은 그대로).
    /// 사용자: "글씨가 너무 작고 노란 글씨/단추가 안 보인다 → 창 가로 세로를 키우고 글자 +2~3, 공통 글꼴, 넘치거나 겹치지 않게".
    /// 원작 xml 창(OriginalPanel)마다 한 곳에서 적용 — OriginalPanel.Uibig.cs. 근거 · 결정: 01.Rebuild/03.원작_동작_분석/23-원작_UI_창.md §10.
    /// **이 에셋 하나에서 조정** (Play 중 바꾸면 창을 다시 열 때 반영 — 글자 크기 · 단추 글자는 창을 만들 때라 Play 를 다시 켜야 함):
    ///   Assets/_Project/Data/Resources/GhostXSettings/UibigSettings.asset
    /// 값을 바꾸면 넘침 검사: 메뉴 GhostX/UI/팝업 창 글자 넘침 검사 (또는 python tools/ui/check_uibig_text_fit.py).
    /// HUD(상태바 · 퀵바 · 채팅 · 미니맵 · 퀘스트 진행창 · D 안내 판 등)는 대상 아님.
    /// </summary>
    [CreateAssetMenu(menuName = "GhostX/팝업 창 가독성 설정", fileName = "UibigSettings")]
    public sealed class UibigSettings : ScriptableObject
    {
        [Tooltip("끄면 원작 크기 · 글자 그대로 (비교용)")]
        public bool Enabled = true;

        [Header("창 크기")]
        [Tooltip("원작 창(가방 · 정보 · 휴대폰 · 상점 · NPC 기능 · 설정 · 확인 상자 …) 배율 — 화면 배율(높이 1080 기준)에 곱함. " +
                 "창 안 칸 · 단추 · 그림 · 글자가 같이 커짐. 원작 기준점(가운데 · 오른쪽 아래 등)을 중심으로 커져 가방↔정보 창 나란히 배치는 그대로")]
        [Range(1f, 1.6f)] public float WindowScale = 1.25f;

        [Header("글자")]
        [Tooltip("원작 xml 글자 크기에 더할 값 (px, 창 배율 전). 사용자 지시 +2~3")]
        [Range(0f, 6f)] public float FontDelta = 2f;
        [Tooltip("칸에 안 들어가 자동으로 줄일 때 최소 크기 (px)")]
        public float MinFontPx = 9f;
        [Tooltip("자동 축소 최소 = 원작 크기 × 이 비율 (MinFontPx 와 둘 중 큰 값)")]
        [Range(0.5f, 1f)] public float MinFontRatio = 0.8f;
        [Tooltip("글자 외곽선 두께 (px) — 밝은 바탕 위 노란 글자 대비")]
        [Range(0f, 3f)] public float OutlinePx = 1f;
        public Color OutlineColor = new Color(0f, 0f, 0f, 0.9f);
        [Tooltip("글자 아래 그림자 (px, 0 = 끔)")]
        [Range(0f, 3f)] public float ShadowOffsetY = 1f;
        public Color ShadowColor = new Color(0f, 0f, 0f, 0.6f);
        [Tooltip("이 밝기보다 어두운 글자색(검정 글자 등)은 외곽선 · 그림자를 넣지 않음")]
        [Range(0f, 1f)] public float DarkTextLuma = 0.35f;

        [Header("글자 모양 — 값 글씨를 원작 그림 라벨에 맞춤 (2026-11-29 사용자)")]
        [Tooltip("값 글씨 · 단추 글자 · 원/BP 를 굵게. 원작 창 틀 그림에 박힌 라벨(이름 : · 레벨 · HP : · 힘 · 물리공격 :)이 굵은 흰 글자 + 어두운 테두리라 같은 계열로")]
        public bool ValueBold = true;
        [Tooltip("굵기 (도현체는 굵기가 하나라 SDF 로 획을 두껍게 — TextCore 기본 0.75, 이름표 1.0)")]
        [Range(0f, 1.5f)] public float ValueBoldWeight = 0.75f;
        [Tooltip("굵게일 때 글자 사이 추가 간격 (글자 크기의 1/100 단위, TextCore 기본 7) — 작게 해 칸 폭을 덜 먹게")]
        [Range(0f, 10f)] public float ValueBoldSpacing = 2f;

        [Header("단추 글자 (원작 그림에 박힌 글자 → 도현체로 다시 씀)")]
        [Tooltip("검은 알약 단추의 글자를 다시 씀 (원작 업스케일 그림은 글자가 뭉개짐). 목록: Resources/GhostXSettings/uibig_button_captions.csv")]
        public bool ButtonCaptions = true;
        [Tooltip("단추 높이 대비 글자 크기")]
        [Range(0.3f, 0.8f)] public float CaptionHeightRatio = 0.5f;
        public float CaptionMinPx = 10f;
        public float CaptionMaxPx = 22f;
        [Tooltip("단추 글자 좌우 여백 (단추 폭 대비, 한쪽) — 글자가 이 안에 들어가게 줄임")]
        [Range(0f, 0.25f)] public float CaptionPadX = 0.11f;
        [Tooltip("단추 글자 위아래 여백 (단추 높이 대비, 한쪽)")]
        [Range(0f, 0.35f)] public float CaptionPadY = 0.2f;
        [Tooltip("원작 글자를 덮는 안쪽 판 색 (원작 단추 몸통 검정)")]
        public Color PlateColor = new Color(0.025f, 0.025f, 0.035f, 1f);
        [Tooltip("안쪽 판 위쪽 광택 (흰색 알파)")]
        [Range(0f, 0.4f)] public float PlateGloss = 0.1f;
        [Tooltip("안쪽 판을 단추 테두리 안으로 들이는 양 (단추 높이 대비) — 원작 은색 테두리 · 누름 빛은 그대로 보임")]
        [Range(0.05f, 0.35f)] public float PlateInset = 0.16f;
        [Tooltip("마우스를 올렸을 때 글자를 흰색 쪽으로 밝히는 양")]
        [Range(0f, 1f)] public float HoverBrighten = 0.35f;

        [Header("가방 원 · BP (리메이크 표시 — 원작은 숫자만)")]
        [Tooltip("가방 아래 두 숫자 앞에 \"원\" · \"BP\" 표시")]
        public bool MoneyLabels = true;
        public Color WonLabelColor = new Color(1f, 0.86f, 0.35f, 1f);
        public Color BpLabelColor = new Color(0.49f, 1f, 0.54f, 1f);

        [Header("ESC 메뉴 딤 (QA 47 — 리메이크 표시, 원작은 딤 없음)")]
        [Tooltip("ESC 메뉴 · 그 메뉴에서 연 창(옵션 · 도움말 · 확인) 뒤 게임 화면을 덮는 색 (알파 = 어두운 정도). 원작 단추 몸통 검정 계열")]
        public Color EscDimColor = new Color(0.025f, 0.025f, 0.035f, 0.6f);
        [Tooltip("딤이 깔리고 걷히는 시간 (초). 걷히는 동안까지 입력 잠금")]
        [Range(0f, 1f)] public float EscDimFadeSec = 0.25f;

        const string ResourcePath = "GhostXSettings/UibigSettings";
        static UibigSettings s_inst;

        /// <summary>설정 에셋 (Resources). 없으면 코드 기본값 + Warning 한 번</summary>
        public static UibigSettings S
        {
            get
            {
                if (s_inst != null) return s_inst;
                s_inst = Resources.Load<UibigSettings>(ResourcePath);
                if (s_inst == null)
                {
                    s_inst = CreateInstance<UibigSettings>();
                    Debug.LogWarning($"[GhostX] 팝업 창 가독성 설정 에셋이 없음 (Resources/{ResourcePath}) → 코드 기본값으로 그림. " +
                                     "Project 창 Assets/_Project/Data/Resources/GhostXSettings 에서 우클릭 Create/GhostX/팝업 창 가독성 설정 으로 만들면 조정 가능");
                }
                return s_inst;
            }
        }
    }
}
