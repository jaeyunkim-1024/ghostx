using System.Collections.Generic;
using GhostX.Client.Audio;
using GhostX.Client.View;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 튜토리얼 · 시작 스토리 (새 캐릭터 첫 접속, C1 2026-11-29). 근거 01.Rebuild/00.설계/11-튜토리얼_시작_스토리.md
    /// 원작 중국판 hmzy.exe 의 맵별 이벤트 표(0x885258 — Shared TutorialRules.Script)를 원작처럼 차례로 돌린다:
    /// 종류 4 = 입력 잠금 · 7 = 잠금 풀고 장면 es&lt;n&gt; · 8 = 조건 이벤트(반복초마다 안내 · 말풍선을 다시, 조건이 되면 다음 줄).
    /// 안내 그림(원작 guideani 0x432520) = 한국판 문장 s_02116 · s_02120 · s_02121 · s_02124 · s_02125 를 원작 guideani 자리에 4초.
    /// 말풍선(원작 0x4324b0) = LootFx 공용 말풍선. 맵 이동 = 출구 D (서버 GameWorld.Tutorial 이 단계 검사). 통제구역 = 요괴병기 셋 중 하나 고르기.
    /// 좌표: 원작 = (−게임 x, 높이, −게임 z).
    /// </summary>
    public sealed partial class TownController
    {
        bool _tut;
        IReadOnlyList<TutorialRules.Ev> _tutScript;
        int _tutIdx;
        float _tutWait, _tutRep;
        bool _tutStarted, _tutLock, _tutFinishSent, _tutEs5Seen;
        float _tutEs5At = -1f;
        TutorialGuidePanel _tutGuide;
        readonly List<GameObject> _tutBots = new List<GameObject>();
        int _tutChooseIdx = -1;
        bool _tutChooseSent;

        bool TutChosen => S != null && TutorialRules.HasChosen(S.WeaponItemId);
        int TutCode => _tut && _tutIdx < _tutScript.Count && _tutScript[_tutIdx].Type == 8 ? _tutScript[_tutIdx].Value : 0;

        /// <summary>Start 에서 (가방 · 출구 · 퀘스트 연출 뒤)</summary>
        void InitTutorial()
        {
            _tut = TutorialRules.IsTutorialMap(_mapId);
            if (!_tut) return;
            _tutScript = TutorialRules.Script(_mapId);
            _tutIdx = 0;
            if (_mapId == TutorialRules.Hall1 && TutChosen)
            {
                // 결정 T5: 요괴병기를 고르고 돌아온 11 은 1105 부터 (원작 표는 처음부터 다시 돌지만 1104 의 D 가 다시 14 로 보내 막힘)
                for (int i = 0; i < _tutScript.Count; i++) if (_tutScript[i].Value == TutorialRules.Hall1ReturnFrom) { _tutIdx = i; break; }
            }
            if (Hud != null) _tutGuide = new TutorialGuidePanel(Hud.UiRoot);
            // 14 → 11 도착 = 위층 문(출구 2014, 원작 높이 7.65): TownController 입장이 원작 keepout 상자(위층 건물) 윗면에 세움 (MapWalkArea.StandHeight — QA-T)
            if (_me != null)
            {
                var prev = _me.InputBlocked;
                _me.InputBlocked = () => _tutLock || (prev != null && prev());
                // 사다리 중 이동 · 높이 = TownController.Ladder.cs InitLadder 가 ExternalMove 를 붙임 (QA-26 전 맵)
            }
            // 고르기 전에는 옆에 떠 있는 요괴병기가 없음 (원작: 통제구역에서 처음 데리고 나감 — es2)
            if (!TutChosen && _meView != null) _meView.SetWeapon(0, 0, WeaponCatalog);
            if (_mapId == TutorialRules.Control && !TutChosen) SpawnTutorialBots();
            ApplyMapBackground();
            Debug.Log($"[GhostX] 튜토리얼 맵 {_mapId} 시작 · 이벤트 {_tutScript.Count}줄 중 {_tutIdx + 1}번째부터 · 요괴병기 고름 {TutChosen}");
        }

        /// <summary>원작 0x573a70 상태 0x1a: 통제구역에 셋을 세움 (한국판 es2 배우 10002 · 30001 · 50001, 자리 = es2 petpos)</summary>
        void SpawnTutorialBots()
        {
            for (int i = 0; i < TutorialRules.ChoiceWeapons.Length; i++)
            {
                int w = TutorialRules.ChoiceWeapons[i];
                var key = WeaponLook.PetModel(w);
                var prefab = key != null && WeaponCatalog != null ? WeaponCatalog.Find(key) : null;
                if (prefab == null) { Debug.LogError($"[GhostX] 튜토리얼: 요괴병기 {w} 본체 모델({key}) 없음 → 메뉴 GhostX/Client/무기 모델 반입"); _tutBots.Add(null); continue; }
                var p = TutorialRules.ChoicePos[i];
                var go = Instantiate(prefab, _entityRoot);
                go.name = $"튜토리얼 요괴병기 {w}";
                go.transform.position = new Vector3(p[0], GroundHeight.Sample(p[0], p[2], 0f) + p[1], p[2]);
                go.transform.rotation = CharacterView.DirToRotation(0f);   // 들어오는 쪽(+z)을 봄
                go.transform.localScale = WeaponLook.PetScale(w);
                if (ToonShader != null) CharacterView.ToToon(go, ToonShader);
                foreach (var c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
                var anim = go.GetComponentInChildren<Animation>(true);
                if (anim != null)
                {
                    anim.playAutomatically = false;
                    foreach (AnimationState s in anim)
                        if (s.name.ToUpperInvariant().Split('+')[0].EndsWith("XA_STAND")) { s.wrapMode = WrapMode.Loop; anim.Play(s.name); break; }
                }
                _tutBots.Add(go);
            }
        }

        /// <summary>
        /// QA-T2 #16 참고: 통제구역 캡슐 벽 위 회색 = 리메이크 카메라 바탕(룩뎁 camera.background). 원작 맵 14 엔 천장 개체가 없고(한국판 47개체 = 캡슐 46 · 바닥 · 유리)
        /// 그 자리는 맵 xml 의 bgcolor(14 = #141410 거의 검정)로 칠해짐 — 중국판 exe 0x555554 "root/bgcolor/color" → 0x668ac0 렌더러 바탕색(+0x9c).
        /// 2026-11-30 피드백 6 후속(지하수로1 「흰색 부분」 = 벽 위 · 벽 틈으로 보이던 룩뎁 회색 바탕, 원작 지하수로 bgcolor #03050A 거의 검정)
        /// → **모든 맵** 원작 바탕색으로 (예전엔 튜토리얼 실내 맵 11~14 만). 맵 입장 때 TownController 가 부름
        /// </summary>
        void ApplyMapBackground()
        {
            var area = MapWalkArea.Current;
            var cam = FollowCam != null ? FollowCam.Cam : Camera.main;
            if (area == null || cam == null) { Debug.LogError($"[GhostX] 맵 {_mapId}: 이동 판정 또는 카메라가 없어 원작 바탕색을 못 넣음"); return; }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = area.BackgroundColor;
            s_bgArea = area;
            Debug.Log($"[GhostX] 맵 {_mapId}: 카메라 바탕 = 원작 bgcolor #{ColorUtility.ToHtmlStringRGB(area.BackgroundColor)}");
        }

        /// <summary>원작 바탕색을 넣은 맵 (맵이 내려가면 MapWalkArea.Current 가 바뀌어 더는 안 맞음)</summary>
        static MapWalkArea s_bgArea;

        /// <summary>
        /// 이슈 #20 ②: 설정 창 미리보기 · 취소 · 닫기(OptHelpSettings.ApplyGraphics)와 룩뎁 프로필 다시 적용이 RenderProfileApplier.ApplyCamera 로
        /// 카메라 바탕을 룩뎁 camera.background 로 덮음 → 맵 안이면(바탕색을 넣은 그 맵이 아직 떠 있으면) 원작 bgcolor 를 다시 넣음. 맵 밖(로비 등)은 손대지 않음
        /// </summary>
        public static void ReapplyMapBackground(Camera cam)
        {
            var area = MapWalkArea.Current;
            if (cam == null || area == null || area != s_bgArea) return;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = area.BackgroundColor;
        }

        void ClearTutorialBots()
        {
            foreach (var b in _tutBots) if (b != null) Destroy(b);
            _tutBots.Clear();
        }

        /// <summary>매 프레임 (TutorialHost)</summary>
        void UpdateTutorial(float dt)
        {
            if (!_tut || _me == null || S == null) return;
            _tutGuide?.Tick(dt);
            UpdateTutorialChoose();   // 사다리는 LadderHost (TownController.Ladder.cs — QA-26)
            if (_tutIdx >= _tutScript.Count) return;
            var ev = _tutScript[_tutIdx];
            if (!_tutStarted)
            {
                if (GhostX.Client.QuestFx.Busy) return;   // 장면 동안은 다음 줄 시간을 세지 않음 (원작: 장면 중엔 필드 갱신 0x576430 대신 장면 갱신)
                _tutWait += dt;
                if (_tutWait < ev.Time) return;
                _tutStarted = true;
                _tutRep = 0f;   // 첫 안내는 바로
            }
            switch (ev.Type)
            {
                case 4: _tutLock = true; NextTutorialEvent(); return;
                case 7:
                    _tutLock = false;
                    GhostX.Client.QuestFx.PlayScene(ev.Value);
                    NextTutorialEvent();
                    return;
                case 8:
                    if (RunTutorialCode(ev, dt)) NextTutorialEvent();
                    return;
                default:
                    Debug.LogError($"[GhostX] 튜토리얼 맵 {_mapId}: 모르는 이벤트 종류 {ev.Type}");
                    NextTutorialEvent();
                    return;
            }
        }

        void NextTutorialEvent()
        {
            _tutIdx++;
            _tutWait = 0f;
            _tutStarted = false;
        }

        /// <summary>반복초마다 한 번 (원작 +4 타이머)</summary>
        bool TutRepeat(TutorialRules.Ev ev, float dt)
        {
            _tutRep -= dt;
            if (_tutRep > 0f) return false;
            _tutRep = ev.Repeat;
            return true;
        }

        void TutGuide(int n)
        {
            var t = TutorialRules.GuideText(n);
            if (t != null) _tutGuide?.Show(t, n);
        }

        void TutSay(string text) => _loot?.ArmSay(text);

        readonly Dictionary<string, AudioSource> _tutLoops = new Dictionary<string, AudioSource>();

        /// <summary>
        /// 반복 효과음 (원작 0x548d70 반복 플래그 1). 이미 돌고 있으면 음량만 (0x549040). 씬이 바뀌면(이 TownController 가 없어지면) 꺼짐 (원작 장면 5 끝 0x557835 도 끔).
        /// 소스는 GxAudio.HostLoop 이 영구 소리 관리자 쪽에 두고 씬이 바뀌면 15 ms 줄여 끔 — 예전처럼 이 오브젝트에 달면 씬이 내려가는 순간 잘려 딸깍(이슈 #26)
        /// </summary>
        void TutLoop(string name, float vol)
        {
            if (!_tutLoops.TryGetValue(name, out var src) || src == null)
            {
                if (!GxAudio.Has(name)) { Debug.LogError($"[GhostX] 튜토리얼: 소리 {name} 없음 (원작 Sound 목록)"); return; }
                var clip = Resources.Load<AudioClip>("GhostXSound/" + name);
                if (clip == null) { Debug.LogError($"[GhostX] 튜토리얼: 소리 파일 GhostXSound/{name} 을 못 읽음 → python -I tools/ui/import_sounds.py"); return; }
                src = GxAudio.HostLoop(this, clip);
                if (src == null) { Debug.LogError($"[GhostX] 튜토리얼: 반복음 {name} 을 틀 소리 관리자(GxAudio)가 없음"); return; }
                src.volume = GxAudio.Gain(vol * GxAudio.SfxVolume);
                src.Play();
                _tutLoops[name] = src;
            }
            src.volume = GxAudio.Gain(vol * GxAudio.SfxVolume);   // 원작 0x5490f0 (× 효과음 옵션) → Miles 음량 곡선 (#23)
        }

        /// <summary>조건 이벤트 하나. 끝났으면 true (원작 0x57884d~0x579ad9 코드별)</summary>
        bool RunTutorialCode(TutorialRules.Ev ev, float dt)
        {
            var p = _meView.transform.position;
            float ox = -p.x, oy = p.y, oz = -p.z;
            switch (ev.Value)
            {
                case 1101:   // 오른쪽으로 · 점프
                    if (ox >= 22f) return true;
                    if (TutRepeat(ev, dt)) TutGuide(ox < 15f ? 0 : 1);
                    return false;
                case 1102:   // 사다리 자리 (29 ≤ x ≤ 31, z ≥ 3.36)
                    if (ox >= 29f && ox <= 31f && oz >= 3.36f) return true;
                    if (TutRepeat(ev, dt)) TutGuide(2);
                    return false;
                case 1103:   // 위층(원작 x > 33.5 · 높이 > 7.6) → 전기문 열림
                    if (ox > 33.5f && oy > 7.6f)
                    {
                        GxAudio.Play("elec_door");
                        Quest.QuestFxMap.Motion(112, "OB_OPEN", "튜토리얼 1103 전기문");
                        return true;
                    }
                    return false;
                case 1104:   // 위층 문(출구 2014) D → 14 (출구 안내는 TownController.Exits — TutorialExitUsable)
                    return false;
                case 1105:   // 돌아옴: 전기문 닫힘
                    GxAudio.Play("elec_door");
                    Quest.QuestFxMap.Motion(124, "OB_CLOSE", "튜토리얼 1105 전기문");
                    return true;
                case 1106:   // 오른쪽 끝(출구 2012)으로
                    if (ox < 60f && TutRepeat(ev, dt)) TutSay(TutorialRules.SayRight);
                    return false;
                case 11901:   // 요괴병기 고르기
                    if (TutChosen) return true;
                    if (TutRepeat(ev, dt)) TutGuide(5);
                    return false;
                case 11902:   // 여기서 나가요 (출구 1127)
                    if (oy <= 1.7f && TutRepeat(ev, dt)) TutSay(TutorialRules.SayGoOut);
                    return false;
                case 1201:   // Tab 합체
                    if (_meView.Armed) return true;
                    if (TutRepeat(ev, dt)) TutGuide(6);
                    return false;
                case 1202:   // 요괴 등장 장면
                    GhostX.Client.QuestFx.PlayScene(4);
                    return true;
                case 1203:   // A 공격 — 다 처치하면 「다 처리된거 같아요.」
                    if (TutAliveMonsters() == 0) { TutSay(TutorialRules.SayCleared); return true; }
                    if (TutRepeat(ev, dt)) TutGuide(7);
                    return false;
                case 1204:   // 옥상으로 (출구 2013)
                    if (ox < 60f && TutRepeat(ev, dt)) TutSay(TutorialRules.SayRoof);
                    return false;
                case 1301:   // 사이렌 · 헬기 반복 재생 (원작 0x548d70(이름, 반복 1, 1.0) → 0x549040 음량 siren 0.5 · helicop 0.8 — 메인 결정: 원작대로 반복)
                    TutLoop("helicop", 0.8f);
                    TutLoop("siren", 0.5f);
                    return true;
                case 1302:   // 오른쪽 끝까지 → 장면 es5 → 끝
                    if (_tutEs5At < 0f)
                    {
                        if (ox < 24f) { if (TutRepeat(ev, dt)) TutSay(TutorialRules.SayRun); return false; }
                        _tutEs5At = Time.time;
                        TutLoop("siren", 0.3f); TutLoop("helicop", 0.5f);   // 원작 0x579a80~0x579aa0 음량 낮춤
                        GhostX.Client.QuestFx.PlayScene(5);
                        return false;
                    }
                    if (GhostX.Client.QuestFx.Busy) { _tutEs5Seen = true; return false; }
                    if (!_tutEs5Seen && Time.time - _tutEs5At < 1f) return false;   // 장면이 아직 안 걸렸으면 잠깐 기다림
                    if (!_tutFinishSent)
                    {
                        _tutFinishSent = true;
                        Debug.Log("[GhostX] 튜토리얼 끝 (장면 es5 뒤) → 서버에 알림 · 미션 1 로");
                        _pump.Send(new C2S_TutorialFinish());
                        // QA 37: es5 끝 페이드로 덮인 화면을 서버 이동(13 → 미션 1)이 올 때까지 덮어 둠 → 장면 끝 · 맵 이동 페이드가 한 번으로 이어짐 (3초 안에 안 오면 걷힘)
                        GhostX.Client.UI.ScreenFade.HoldCovered(3f);
                    }
                    return true;
                default:
                    Debug.LogError($"[GhostX] 튜토리얼 맵 {_mapId}: 모르는 이벤트 코드 {ev.Value}");
                    return true;
            }
        }

        int TutAliveMonsters()
        {
            int n = 0;
            foreach (var r in _others.Values) if (r.Kind == EntityKind.Monster && !r.Dead && r.Hp > 0) n++;
            return n;
        }

        /// <summary>출구를 쓸 수 있는지: 서버와 같은 단계 검사 + 지금 스크립트 줄 (원작은 그 줄에서만 D 안내가 뜸)</summary>
        bool TutorialExitUsable(int code)
        {
            if (TutorialRules.ExitBlocked(_mapId, code, TutChosen, TutAliveMonsters()) != null) return false;
            int c = TutCode;
            if (_mapId == TutorialRules.Hall1 && code == 2014) return c == 1104;
            if (_mapId == TutorialRules.Hall1 && code == 2012) return c == 1106;
            if (_mapId == TutorialRules.Control && code == 1127) return c == 11902;
            if (_mapId == TutorialRules.Hall2 && code == 2013) return c == 1204;
            return false;
        }

        /// <summary>Tab 합체: 요괴병기를 고르기 전엔 없음</summary>
        bool TutorialArmBlocked() => _tut && !TutChosen;

        // ------------------------------------------------------------------ 사다리 → TownController.Ladder.cs (QA-26: 맵 11 만 보던 사다리를 전 맵 원작 사다리로 — 안내 3 · 4 는 거기서 _tut 일 때)

        // ------------------------------------------------------------------ 통제구역 고르기

        /// <summary>「D 데려간다」 안내를 띄울지 (가까운 요괴병기 — QA #16, KeyPrompt.ChooseVerb)</summary>
        bool TutorialChoosePrompt => _tutChooseIdx >= 0;

        void UpdateTutorialChoose()
        {
            _tutChooseIdx = -1;
            if (_mapId != TutorialRules.Control || TutChosen || _tutChooseSent || _meView == null) return;
            var p = _meView.transform.position;
            float best = TutorialRules.ChooseRange;
            for (int i = 0; i < TutorialRules.ChoicePos.Length; i++)
            {
                var c = TutorialRules.ChoicePos[i];
                float d = Vector2.Distance(new Vector2(p.x, p.z), new Vector2(c[0], c[2]));
                if (d <= best) { best = d; _tutChooseIdx = i; }
            }
        }

        /// <summary>D: 가까운 요괴병기를 고름 (출구 밖일 때 TryUseExit 이 부름)</summary>
        bool TryTutorialChoose()
        {
            if (_tutChooseIdx < 0) return false;
            _tutChooseSent = true;
            Debug.Log($"[GhostX] 튜토리얼: 요괴병기 {TutorialRules.ChoiceWeapons[_tutChooseIdx]} 고르기 요청");
            _pump.Send(new C2S_TutorialChoose { Index = (byte)_tutChooseIdx });
            return true;
        }

        bool HandleTutorial(object msg)
        {
            if (!(msg is S2C_TutorialResult r)) return false;
            _tutChooseSent = false;
            if (r.Code == TutorialResultCode.Ok)
            {
                Debug.Log($"[GhostX] 튜토리얼: 요괴병기 {r.ArmItemId} 를 데리고 나감");
                ClearTutorialBots();
            }
            else
            {
                Debug.LogWarning($"[GhostX] 튜토리얼 고르기 거절 ({r.Code}): {r.Message}");
                if (!string.IsNullOrEmpty(r.Message)) Hud?.AddNotice(r.Message);
            }
            return true;
        }
    }

    /// <summary>튜토리얼 매 프레임 (Update 공용 줄을 건드리지 않게 따로)</summary>
    public sealed class TutorialHost : MonoBehaviour
    {
        public System.Action<float> Tick;
        void Update() => Tick?.Invoke(Time.deltaTime);
    }

    /// <summary>
    /// 원작 안내 그림 창 guideani (중국판 interface/guideani.xml ID_PARTITION_GUIDEANI 227000: 칸 197×99, tyro.png 칸 2장(키 안 누름 · 누름) 번갈아 — 그림에 영어 글 박힘).
    /// 한국판엔 이 창 · 그림이 없고(한국판 interface 에 tyro · guideani 없음, ghelp_* 는 게임 도움말 창) 같은 뜻의 한국어 문장(s_021xx)만 있음.
    /// QA-T2 2026-11-29 (3-1 QA #15 — 흰 바탕 · 주황 테두리가 인게임 UI 와 동떨어짐): 인게임 HUD 와 같은 계열로 다시 —
    ///   어두운 반투명 판(퀘스트 진행창 · 장면 자막 띠와 같은 남색 0.78) + 왼쪽 청록 세로 줄 · 위아래 가는 청록 선(사이버펑크 HUD 질감),
    ///   글 = 도현체 흰색 + 외곽선(UIBIG 글자 +2 · 외곽선 규칙), 키 이름(S · TAB · A · ↑ · → · 방향키)은 원작 tyro 처럼 빨강 강조 → 원작 "키 누름" 두 장 번갈아 = 강조 색 0.5초 깜빡임.
    ///   자리 = 지금 자리(왼쪽 · 화면 높이 기준 위 스킬칸과 아래 채팅 사이, HUD 와 안 겹침 — qa16 캡처 확인), 크기 = 원작 칸 × 1.25(UIBIG).
    /// 표시 4초 (0x6bcbf2 의 4.0 — 추정), 나타날 때 0.15초 페이드.
    /// </summary>
    public sealed class TutorialGuidePanel
    {
        const float Scale = 1.25f, ShowSeconds = 4f, BlinkSeconds = 0.5f, FadeSeconds = 0.15f;
        static readonly Color PanelBg = new Color(0.02f, 0.05f, 0.09f, 0.78f);
        static readonly Color Neon = new Color(0.22f, 0.88f, 0.84f, 1f);
        const string KeyOn = "#FF4D3D", KeyOff = "#FFB0A6";   // 원작 tyro 강조 빨강 · 깜빡임 밝은 쪽
        static readonly System.Text.RegularExpressions.Regex KeyToken =
            new System.Text.RegularExpressions.Regex(@"(?<![A-Za-z])(TAB|S|A|D)(?![A-Za-z])|↑|→|←|↓|방향키");
        readonly VisualElement _box;
        readonly Label _text;
        string _on = "", _off = "";
        float _left, _shown;

        public TutorialGuidePanel(VisualElement root)
        {
            _box = new VisualElement { pickingMode = PickingMode.Ignore, name = "TutorialGuide" };
            var s = _box.style;
            s.position = Position.Absolute;
            s.left = 25 * Scale;
            s.bottom = (354 - 99) * Scale;
            s.width = 197 * Scale;
            s.minHeight = 99 * Scale * 0.8f;
            s.backgroundColor = PanelBg;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = 2;
            s.borderLeftWidth = 3; s.borderTopWidth = 1; s.borderBottomWidth = 1; s.borderRightWidth = 0;
            s.borderLeftColor = Neon;
            s.borderTopColor = new Color(Neon.r, Neon.g, Neon.b, 0.55f);
            s.borderBottomColor = new Color(Neon.r, Neon.g, Neon.b, 0.25f);
            s.justifyContent = Justify.Center;
            s.alignItems = Align.Center;
            s.paddingLeft = 14; s.paddingRight = 12; s.paddingTop = 8; s.paddingBottom = 8;
            s.display = DisplayStyle.None;
            s.opacity = 0f;
            _text = new Label { pickingMode = PickingMode.Ignore, enableRichText = true };
            _text.style.fontSize = 16 + 2;   // UIBIG 글자 +2
            _text.style.color = Color.white;
            _text.style.unityTextAlign = TextAnchor.MiddleCenter;
            _text.style.whiteSpace = WhiteSpace.Normal;
            _text.style.unityTextOutlineColor = new Color(0f, 0f, 0f, 0.85f);
            _text.style.unityTextOutlineWidth = 1f;
            _box.Add(_text);
            GhostX.Client.UI.UiKit.SetKoreanFont(_box);
            root?.Add(_box);
        }

        static string Mark(string text, string color) =>
            KeyToken.Replace((text ?? "").Replace("<", "‹"), m => $"<color={color}>{m.Value}</color>");   // 문장은 우리 상수(TutorialRules.GuideText) — 태그 글자만 막음

        public void Show(string text, int guide)
        {
            _on = Mark(text, KeyOn);
            _off = Mark(text, KeyOff);
            _text.text = _on;
            _box.style.display = DisplayStyle.Flex;
            _left = ShowSeconds;
            _shown = 0f;
        }

        public void Tick(float dt)
        {
            if (_left <= 0f) return;
            _left -= dt;
            _shown += dt;
            // 원작 tyro 칸 2장(키 안 누름 · 누름) 번갈아 → 키 강조 색 깜빡임
            _text.text = Mathf.Repeat(_shown, BlinkSeconds * 2f) < BlinkSeconds ? _on : _off;
            float a = Mathf.Min(Mathf.Clamp01(_shown / FadeSeconds), Mathf.Clamp01(_left / FadeSeconds));
            _box.style.opacity = a;
            if (_left <= 0f) _box.style.display = DisplayStyle.None;
        }
    }
}
