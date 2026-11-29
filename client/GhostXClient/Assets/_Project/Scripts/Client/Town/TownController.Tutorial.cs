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
            // 14 → 11 도착 = 위층 문(출구 2014, 원작 높이 7.65) — 입장 높이는 바닥에서 재므로 위층으로 올림 (그 뒤 사다리로 내려감)
            if (_mapId == TutorialRules.Hall1 && _meView != null)
            {
                var sp = _meView.transform.position;
                if (sp.x < TutorialRules.LadderLeaveX + 0.5f && sp.x > -39f && sp.z <= -3f)
                    _meView.transform.position = new Vector3(sp.x, GroundHeight.Sample(sp.x, sp.z, TutorialRules.LadderTopY + 0.3f), sp.z);
            }
            if (_me != null)
            {
                var prev = _me.InputBlocked;
                _me.InputBlocked = () => _tutLock || (prev != null && prev());
                _me.ExternalMove = () => _climbing;   // 사다리 중엔 이동 · 높이를 여기서 (UpdateLadder)
            }
            // 고르기 전에는 옆에 떠 있는 요괴병기가 없음 (원작: 통제구역에서 처음 데리고 나감 — es2)
            if (!TutChosen && _meView != null) _meView.SetWeapon(0, 0, WeaponCatalog);
            if (_mapId == TutorialRules.Control && !TutChosen) SpawnTutorialBots();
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
            UpdateTutorialChoose();
            UpdateLadder(dt);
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

        /// <summary>반복 효과음 (원작 0x548d70 반복 플래그 1). 이미 돌고 있으면 음량만 (0x549040). 씬이 바뀌면 host 와 함께 꺼짐 (원작 장면 5 끝 0x557835 도 끔)</summary>
        void TutLoop(string name, float vol)
        {
            if (!_tutLoops.TryGetValue(name, out var src) || src == null)
            {
                if (!GxAudio.Has(name)) { Debug.LogError($"[GhostX] 튜토리얼: 소리 {name} 없음 (원작 Sound 목록)"); return; }
                var clip = Resources.Load<AudioClip>("GhostXSound/" + name);
                if (clip == null) { Debug.LogError($"[GhostX] 튜토리얼: 소리 파일 GhostXSound/{name} 을 못 읽음 → python -I tools/ui/import_sounds.py"); return; }
                src = gameObject.AddComponent<AudioSource>();
                src.clip = clip; src.loop = true; src.spatialBlend = 0f; src.playOnAwake = false;
                src.Play();
                _tutLoops[name] = src;
            }
            src.volume = vol * GxAudio.SfxVolume;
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

        // ------------------------------------------------------------------ 사다리 (맵 11 — 원작 개체 131 f_sadali_01, tpglist 종류 2)

        bool _climbing, _ladderTopGuideShown;
        float _ladderBottomY, _ladderGuideRep;
        string _climbClip;

        /// <summary>
        /// 원작 안내 「사다리로 올라오세요」(2) · 「위쪽으로」(3) · 「오른쪽으로 사다리에서 내리세요」(4) + 동작 CA_CLIMBUP · CA_CLIMBDOWN (중국판 exe 0x422be0~0x422c3d).
        /// 사다리 자리에서 ↑ = 잡고 오름, ↓ = 내림(바닥에 닿으면 놓음), 맨 위에서 → = 위층에 내림. 위층 가장자리에서 ↓ = 다시 잡고 내려감.
        /// 서버는 평면 x·z 만 봄(높이는 클라) — 오르내리는 동안 x·z 는 그대로.
        /// </summary>
        void UpdateLadder(float dt)
        {
            if (_mapId != TutorialRules.Hall1 || _meView == null) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            var t = _meView.transform;
            var p = t.position;
            bool up = kb.upArrowKey.isPressed, down = kb.downArrowKey.isPressed, right = kb.rightArrowKey.wasPressedThisFrame;
            if (!_climbing)
            {
                if (_tutLock || GhostX.Client.QuestFx.Busy || S.Dead || _meView.IsJumping) return;
                bool atBottom = TutorialRules.AtLadder(p.x, p.z) && p.y < 1.5f;
                bool atTopEdge = p.y > TutorialRules.LadderTopY - 0.5f && p.x >= TutorialRules.LadderLeaveX - 0.6f && p.z <= TutorialRules.LadderZMax;
                if (atBottom && up) { _ladderBottomY = p.y; StartClimb(new Vector3(Mathf.Clamp(p.x, TutorialRules.LadderX0 + 0.5f, TutorialRules.LadderX1 - 0.5f), p.y, p.z)); }
                else if (atTopEdge && down) { _ladderBottomY = GroundHeight.Sample(-30.5f, p.z, 0.5f); StartClimb(new Vector3(-30.5f, TutorialRules.LadderTopY, p.z)); }
                return;
            }
            float y = p.y;
            if (up) { y += TutorialRules.ClimbSpeed * dt; PlayClimb("CA_CLIMBUP", true); }
            else if (down) { y -= TutorialRules.ClimbSpeed * dt; PlayClimb("CA_CLIMBDOWN", true); }
            else PlayClimb(null, false);
            y = Mathf.Min(y, TutorialRules.LadderTopY);
            t.position = new Vector3(p.x, y, p.z);
            if (y >= TutorialRules.LadderTopY - 0.01f)
            {
                _ladderGuideRep -= dt;
                if (_ladderGuideRep <= 0f) { TutGuide(4); _ladderGuideRep = 5f; }   // 반복초 = 1102 와 같은 5초 (추정)
                if (right) { EndClimb(new Vector3(TutorialRules.LadderLeaveX, TutorialRules.LadderTopY, p.z)); return; }
            }
            else if (!_ladderTopGuideShown) { _ladderTopGuideShown = true; TutGuide(3); }
            if (y <= _ladderBottomY) EndClimb(new Vector3(p.x, _ladderBottomY, p.z));
        }

        void StartClimb(Vector3 at)
        {
            _climbing = true;
            _ladderTopGuideShown = false;
            _ladderGuideRep = 0f;
            _meView.transform.SetPositionAndRotation(at, CharacterView.DirToRotation(180f));   // 사다리 쪽(원작 +z = 게임 −z)을 봄
            PlayClimb("CA_CLIMBUP", false);
            Debug.Log($"[GhostX] 튜토리얼 사다리 잡음 ({at.x:0.0}, {at.y:0.00}, {at.z:0.0})");
        }

        void EndClimb(Vector3 at)
        {
            _climbing = false;
            _climbClip = null;
            at.y = GroundHeight.Sample(at.x, at.z, at.y + 0.3f);
            _meView.transform.SetPositionAndRotation(at, CharacterView.DirToRotation(270f));
            _meView.SetState(MoveState.Idle);
            _me?.QueueSync(0.05f);   // 위층에 내리면 바뀐 x·z 를 바로 서버에
            Debug.Log($"[GhostX] 튜토리얼 사다리 놓음 ({at.x:0.0}, {at.y:0.00}, {at.z:0.0})");
        }

        /// <summary>원작 동작 클립 재생 (내 캐릭터 모델의 "<세트>_CA_CLIMBUP" 등). 못 찾으면 Error 한 번</summary>
        void PlayClimb(string name, bool moving)
        {
            var anim = _meView.GetComponentInChildren<Animation>(true);
            if (anim == null) return;
            if (name == null) { if (_climbClip != null && anim[_climbClip] != null) anim[_climbClip].speed = 0f; return; }
            string clip = null;
            foreach (AnimationState s in anim)
                if (s.name.ToUpperInvariant().Split('+')[0].EndsWith("_" + name)) { clip = s.name; break; }
            if (clip == null) { if (s_climbErr.Add(name)) Debug.LogError($"[GhostX] 튜토리얼 사다리: 캐릭터 모델에 원작 동작 {name} 클립이 없음 (원작 sap 에는 있음 — 캐릭터 동작 반입 확인)"); return; }
            if (_climbClip != clip || !anim.IsPlaying(clip)) { anim[clip].wrapMode = WrapMode.Loop; anim.CrossFade(clip, 0.1f); _climbClip = clip; }
            anim[clip].speed = moving ? 1f : 1f;
        }

        static readonly HashSet<string> s_climbErr = new HashSet<string>();

        // ------------------------------------------------------------------ 통제구역 고르기

        /// <summary>「D 조사한다」 안내를 띄울지 (가까운 요괴병기)</summary>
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
    /// 원작 안내 그림 창 guideani (중국판 interface/guideani.xml ID_PARTITION_GUIDEANI 227000: posoption 3 · (25, −354) · 칸 197×99, tyro.png 키캡 그림 2장 번갈아)
    /// 한국판엔 이 창이 없고 같은 뜻의 한국어 문장(s_021xx)만 있음 → 그 자리에 흰 반투명 판 + 문장 (UIBIG ×1.25 · 도현체). 표시 4초 (0x6bcbf2 의 4.0 — 추정)
    /// </summary>
    public sealed class TutorialGuidePanel
    {
        const float Scale = 1.25f, ShowSeconds = 4f;
        readonly VisualElement _box;
        readonly Label _text;
        float _left;

        public TutorialGuidePanel(VisualElement root)
        {
            _box = new VisualElement { pickingMode = PickingMode.Ignore, name = "TutorialGuide" };
            var s = _box.style;
            s.position = Position.Absolute;
            s.left = 25 * Scale;
            s.bottom = (354 - 99) * Scale;
            s.width = 197 * Scale;
            s.minHeight = 99 * Scale;
            s.backgroundColor = new Color(1f, 1f, 1f, 0.88f);
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = 10;
            s.borderTopWidth = s.borderBottomWidth = s.borderLeftWidth = s.borderRightWidth = 2;
            s.borderTopColor = s.borderBottomColor = s.borderLeftColor = s.borderRightColor = new Color(1f, 0.55f, 0.15f, 1f);   // 원작 tyro 키캡 주황 테두리
            s.justifyContent = Justify.Center;
            s.alignItems = Align.Center;
            s.paddingLeft = s.paddingRight = 8;
            s.display = DisplayStyle.None;
            _text = new Label { pickingMode = PickingMode.Ignore };
            _text.style.fontSize = 14 + 2;   // UIBIG 글자 +2
            _text.style.color = new Color(0.08f, 0.08f, 0.1f);
            _text.style.unityTextAlign = TextAnchor.MiddleCenter;
            _text.style.whiteSpace = WhiteSpace.Normal;
            _box.Add(_text);
            GhostX.Client.UI.UiKit.SetKoreanFont(_box);
            root?.Add(_box);
        }

        public void Show(string text, int guide)
        {
            _text.text = text;
            _box.style.display = DisplayStyle.Flex;
            _left = ShowSeconds;
        }

        public void Tick(float dt)
        {
            if (_left <= 0f) return;
            _left -= dt;
            // 원작 그림 2장 번갈아(키 눌림) 대신 테두리 깜빡임 0.5초
            float a = Mathf.Repeat(_left, 1f) < 0.5f ? 1f : 0.45f;
            _box.style.borderTopColor = _box.style.borderBottomColor = _box.style.borderLeftColor = _box.style.borderRightColor = new Color(1f, 0.55f, 0.15f, a);
            if (_left <= 0f) _box.style.display = DisplayStyle.None;
        }
    }
}
