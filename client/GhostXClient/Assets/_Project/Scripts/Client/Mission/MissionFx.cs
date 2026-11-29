using System;
using GhostX.Client.UI.Hud;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Mission
{
    /// <summary>
    /// 미션 제목 mission_title.xml (ID_PARTITION_MISSIONTITLE 72000) — 미션 첫 방에 들어오면 화면 가운데 띠 위에 제목 2.2초.
    /// 근거: 23-원작_UI_창.md §4-4 · 30-미션_진행.md §9 (중국판 exe 0x6bfb60 · 0x6c00f1~0x6c036b)
    /// - 그림: 미션 그림 한 장(512×256)에 칸 넷 — TITLE(0,0~512,68) · TITLEEFT 빛(0,70~512,145) · NUM(0,140~474,190) · NUMEFT 빛(0,203~475,253).
    ///   xml 의 mission_4 좌표는 코드가 덮어씀 → 자리는 xml 의 빈 칸 EMPTYNUM(68,302~543,355) · EMPTYTITLE(273,347~785,422) (크기가 칸과 같음 — 추정)
    /// - 시간: 띠 0~0.3초 · NUM 0.3~0.5초 · NUM 빛 0.5~2.0초 · TITLE 0.45~0.6초 · TITLE 빛 0.6~2.0초 · 2.0~2.2초 사라짐
    /// </summary>
    public sealed class MissionTitleFx
    {
        readonly VisualElement _root;
        readonly OriginalPanel _p;
        VisualElement _bgL, _bgR, _title, _titleEft, _num, _numEft;
        float _t = -1f;

        public bool Playing => _t >= 0f;

        public MissionTitleFx(VisualElement root)
        {
            _root = root;
            _p = new OriginalPanel(root, "mission_title.xml", new[] { "ID_MISSIONTITLE_SPR_EMPTYNUM", "ID_MISSIONTITLE_SPR_EMPTYTITLE" });
            _p.Root.pickingMode = PickingMode.Ignore;
            _p.Root.style.display = DisplayStyle.None;
            if (!_p.Loaded) { Debug.LogError("[GhostX] 미션 제목(mission_title.xml)을 만들지 못함 → python -I tools/ui/import_hud_assets.py"); return; }
            _bgL = _p.Get("ID_MISSIONTITLE_SPR_BGLEFT");
            _bgR = _p.Get("ID_MISSIONTITLE_SPR_BGRIGHT");
            _title = _p.Get("ID_MISSIONTITLE_SPR_TITLE");
            _titleEft = _p.Get("ID_MISSIONTITLE_SPR_TITLEEFT");
            _num = _p.Get("ID_MISSIONTITLE_SPR_NUM");
            _numEft = _p.Get("ID_MISSIONTITLE_SPR_NUMEFT");
            // 자리 = 빈 칸 EMPTYNUM · EMPTYTITLE (원작 xml target)
            MissionUiKit.Place(_num, 68, 302, 543, 355);
            MissionUiKit.Place(_numEft, 68, 302, 543, 355);
            MissionUiKit.Place(_title, 273, 347, 785, 422);
            MissionUiKit.Place(_titleEft, 273, 347, 785, 422);
        }

        public void Play(int missionId)
        {
            if (!_p.Loaded) return;
            var art = MissionUiKit.TitleArt(missionId);
            if (art == null) { Debug.LogError($"[GhostX] 미션 {missionId} 제목 그림이 정해지지 않음 (mission_N · migoong_N 반입 범위 밖) → 제목 연출 없이 진행"); return; }
            var title = HudArt.Crop(art, 0, 0, 512, 68);
            if (title == null) { Debug.LogError($"[GhostX] 미션 {missionId} 제목 그림 {art} 없음 → python -I tools/ui/import_hud_assets.py"); return; }
            _p.SetSprite("ID_MISSIONTITLE_SPR_TITLE", title);
            _p.SetSprite("ID_MISSIONTITLE_SPR_TITLEEFT", HudArt.Crop(art, 0, 70, 512, 145));
            // migoong_0(최종훈련코스)은 512×128 = 제목 줄만 (아래 "잊혀진 미궁" 줄 없음) → Crop 이 null → 숨김
            var num = HudArt.Crop(art, 0, 140, 474, 190);
            _p.SetSprite("ID_MISSIONTITLE_SPR_NUM", num);
            _p.SetSprite("ID_MISSIONTITLE_SPR_NUMEFT", num != null ? HudArt.Crop(art, 0, 203, 475, 253) : null);
            _p.Show("ID_MISSIONTITLE_SPR_NUM", num != null);
            _p.Show("ID_MISSIONTITLE_SPR_NUMEFT", num != null);
            _t = 0f;
            _p.Root.BringToFront();
            _p.Root.style.display = DisplayStyle.Flex;
            Apply();
        }

        public void Tick(float dt)
        {
            if (_t < 0f) return;
            _t += dt;
            if (_t >= MissionRules.TitleSeconds) { _t = -1f; _p.Root.style.display = DisplayStyle.None; return; }
            Apply();
        }

        static float K(float t, float a, float b) => Mathf.Clamp01((t - a) / (b - a));

        void Apply()
        {
            MissionUiKit.LayoutFull(_p, _root);
            float t = _t;
            // 띠: 0~0.3초 양쪽에서 들어옴 (원작 "띠 0~0.3초" — 들어오는 방향은 BGLEFT/BGRIGHT 이름으로 추정)
            float band = 1f - Mathf.Pow(1f - K(t, 0f, 0.3f), 3f);
            _bgL.style.translate = new Translate(-665f * (1f - band), 0f);
            _bgR.style.translate = new Translate(659f * (1f - band), 0f);
            float fadeOut = 1f - K(t, 2.0f, MissionRules.TitleSeconds);
            _bgL.style.opacity = fadeOut; _bgR.style.opacity = fadeOut;
            _num.style.opacity = K(t, 0.3f, 0.5f) * fadeOut;
            _numEft.style.opacity = (t < 0.5f ? 0f : 1f - K(t, 0.5f, 2.0f)) * fadeOut;
            _title.style.opacity = K(t, 0.45f, 0.6f) * fadeOut;
            _titleEft.style.opacity = (t < 0.6f ? 0f : 1f - K(t, 0.6f, 2.0f)) * fadeOut;
        }
    }

    /// <summary>
    /// 미션 결과 연출 missionscene_complete / fail / perfect.xml (ID_PARTITION_MSNSCENE 114100) — 결과 창 앞 전체 화면.
    /// 근거: 23-원작_UI_창.md §4-3 · 30-미션_진행.md §6 (중국판 exe 0x7c171f 종류 0 Fail · 1 Complete · 2 Perfect, 0x7c2780 · 0x7c1910~0x7c2570 단계)
    /// 단계: ① 0.5초 위아래 막(TOP · BOTTOM)이 닫힘 (t³) → BG · PIC · NPC ② 0.3초 페이드 ③ TITLE1 0.3초 → TITLE2 0.2초 ④ TITLE3 0.2초(퍼펙트만)
    ///       ⑤ 도장 STAMP 0.15초 → 도장 빛 STAMPEFT 알파 약 1초 ⑥ 0.2×4초 ⑦ 0.2×2초 (원작 이동 — 무엇이 움직이는지 못 읽어 멈춰 둠) ⑧ 1초 막 → 닫힘
    /// 소리: 원작 연출 소리는 확인 못 함 → 넣지 않음
    /// </summary>
    public sealed class MissionSceneFx
    {
        readonly VisualElement _root, _layer, _backdrop;
        readonly OriginalPanel[] _scenes = new OriginalPanel[3];
        OriginalPanel _cur;
        float _t = -1f;
        bool _perfect;
        Action _done;

        // 단계 경계 (초)
        const float Close1 = 0.5f, Fade = 0.8f, T1 = 1.1f, T2 = 1.3f, T3 = 1.5f, Stamp = 1.65f, StampEft = 2.65f, Hold = 3.85f, End = 4.85f;

        public bool Playing => _t >= 0f || _starting;

        // QA 37 (사용자 2026-11-29 — 화면 전환은 전부 공통 페이드): 시작 = 페이드아웃 → 연출 보이기 → 페이드인, 끝(시간 · 건너뛰기) = 페이드아웃 → 정리 · 결과 창 → 페이드인
        bool _starting, _ending;

        public MissionSceneFx(VisualElement root)
        {
            _root = root;
            _layer = MapUiKit.Layer(root, "mission-scene");
            _layer.style.display = DisplayStyle.None;
            _backdrop = MapUiKit.Backdrop(_layer);
            string[] files = { "missionscene_fail.xml", "missionscene_complete.xml", "missionscene_perfect.xml" };
            for (int i = 0; i < 3; i++)
            {
                var p = new OriginalPanel(_layer, files[i]);
                p.Root.style.display = DisplayStyle.None;
                if (!p.Loaded) Debug.LogError($"[GhostX] 미션 결과 연출({files[i]})을 만들지 못함 → python -I tools/ui/import_hud_assets.py");
                _scenes[i] = p;
            }
        }

        /// <summary>kind = MissionRules.Fail · Complete · Perfect. 끝나면 done</summary>
        public void Play(byte kind, Action done)
        {
            var p = kind < 3 ? _scenes[kind] : null;
            if (p == null || !p.Loaded)
            {
                Debug.LogError($"[GhostX] 미션 결과 연출 종류 {kind} 자료 없음 → 연출 없이 결과 창");
                done?.Invoke();
                return;
            }
            foreach (var s in _scenes) s.Root.style.display = DisplayStyle.None;
            _cur = p;
            _perfect = kind == MissionRules.Perfect;
            _done = done;
            _starting = true; _ending = false;
            GhostX.Client.UI.ScreenFade.Transition(() =>
            {
                if (!_starting) return;
                _starting = false;
                _t = 0f;
                _cur.Root.style.display = DisplayStyle.Flex;
                _layer.BringToFront();
                _layer.style.display = DisplayStyle.Flex;
                Apply();
            });
        }

        public void Tick(float dt)
        {
            if (_t < 0f || _ending) return;   // 끝 페이드아웃 동안 마지막 화면 그대로
            _t += dt;
            if (_t >= End) { EndFaded(); return; }
            Apply();
        }

        /// <summary>연출 건너뛰기 (클릭 · ESC — 원작 건너뛰기는 확인 못 함, 리메이크 편의)</summary>
        public void Skip() { if (_t >= 0f) EndFaded(); }

        void EndFaded()
        {
            if (_ending) return;
            _ending = true;
            GhostX.Client.UI.ScreenFade.Transition(Finish, 0.1f);
        }

        void Finish()
        {
            if (!_ending) return;
            _ending = false;
            _t = -1f;
            _layer.style.display = DisplayStyle.None;
            var d = _done; _done = null;
            d?.Invoke();
        }

        static float K(float t, float a, float b) => Mathf.Clamp01((t - a) / (b - a));

        void Op(string id, float a) { var e = _cur.Get("ID_MSNSCENE_SPR_" + id); if (e != null) e.style.opacity = a; }

        void Apply()
        {
            MissionUiKit.LayoutFull(_cur, _root);
            float t = _t;
            // 막: 처음 0.5초 닫힘(t³), 마지막 1초 다시 닫힘 → 그 사이엔 내용(BG · PIC · NPC)이 보이도록 막을 치움
            float shut = t < Close1 ? Mathf.Pow(K(t, 0f, Close1), 3f) : t >= Hold ? Mathf.Pow(K(t, Hold, End), 3f) : 0f;
            bool curtainOn = t < Close1 || t >= Hold;
            var top = _cur.Get("ID_MSNSCENE_SPR_TOP");
            var bottom = _cur.Get("ID_MSNSCENE_SPR_BOTTOM");
            if (top != null) { top.style.display = curtainOn ? DisplayStyle.Flex : DisplayStyle.None; top.style.translate = new Translate(0f, -384f * (1f - shut)); }
            if (bottom != null) { bottom.style.display = curtainOn ? DisplayStyle.Flex : DisplayStyle.None; bottom.style.translate = new Translate(0f, 384f * (1f - shut)); }
            // 뒤 검은 판은 막이 닫힌 뒤부터 (그 전엔 게임 화면이 막 사이로 보임)
            _backdrop.style.opacity = t < Close1 ? 0f : 1f;
            float content = t < Close1 ? 0f : K(t, Close1, Fade);
            if (t >= Hold) content = 1f - K(t, Hold, End);
            Op("BG", content); Op("PIC", content); Op("NPC", content);
            Op("TITLE1", K(t, Fade, T1) * content);
            Op("TITLE2", K(t, T1, T2) * content);
            Op("TITLE3", _perfect ? K(t, T2, T3) * content : 0f);
            float stamp = K(t, T3, Stamp);
            Op("STAMP", stamp * content);
            var st = _cur.Get("ID_MSNSCENE_SPR_STAMP");
            if (st != null) st.style.scale = new Scale(Vector3.one * Mathf.Lerp(2f, 1f, stamp));   // 도장 찍힘 (0.15초 — 크기 변화는 추정)
            Op("STAMPEFT", t < Stamp ? 0f : (1f - K(t, Stamp, StampEft)) * content);
        }
    }
}
