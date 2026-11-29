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
                _me.ExternalMove = () => _climbing;   // 사다리 중엔 이동 · 높이를 여기서 (UpdateLadder)
            }
            // 고르기 전에는 옆에 떠 있는 요괴병기가 없음 (원작: 통제구역에서 처음 데리고 나감 — es2)
            if (!TutChosen && _meView != null) _meView.SetWeapon(0, 0, WeaponCatalog);
            if (_mapId == TutorialRules.Control && !TutChosen) SpawnTutorialBots();
            ApplyTutorialBackground();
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
        /// 튜토리얼 실내 맵(11~14 — 11 #030015 · 12 · 13 #211818 · 14 #141410)만 원작 바탕색으로 (다른 맵은 룩뎁 그대로 — 전체 적용은 결정 필요)
        /// </summary>
        void ApplyTutorialBackground()
        {
            var area = MapWalkArea.Current;
            var cam = FollowCam != null ? FollowCam.Cam : Camera.main;
            if (area == null || cam == null) { Debug.LogError($"[GhostX] 튜토리얼 맵 {_mapId}: 이동 판정 또는 카메라가 없어 원작 바탕색을 못 넣음"); return; }
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = area.BackgroundColor;
            Debug.Log($"[GhostX] 튜토리얼 맵 {_mapId}: 카메라 바탕 = 원작 bgcolor #{ColorUtility.ToHtmlStringRGB(area.BackgroundColor)}");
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

        // ------------------------------------------------------------------ 사다리 (맵 11 — 원작 판정 개체 131 f_sadali_01, tpglist 종류 2. QA-T 2026-11-29 원작대로 다시)

        // 상태는 Shared LadderClimb (서버 시험 LadderDropTests 가 같은 코드로 사다리 → 꼭대기 → 위층 → 문 2014 를 시뮬레이션 — QA-M 2026-11-29, QA #11)
        readonly LadderClimb _ladder = new LadderClimb();
        /// <summary>사다리에 매달림 · 올라서는 동작 중 = LocalPlayer 이동 · 높이를 여기서 (ExternalMove)</summary>
        bool _climbing => _ladder.Busy;
        bool _ladderGuide3Shown;

        /// <summary>
        /// 원작 그대로 (중국판 exe — TutorialRules.LadderTest · LadderClimb 주석): 땅에서 움직이다 사다리 판정 상자(사다리 앞 1m 까지) 안에 들어가면 잡음 →
        /// 사다리 앞(원작 x maxX − 0.6)에 붙어 사다리 쪽(270°)을 봄. ↑ = 오름 · ↓ = 내림 1.0 m/초(입력 없으면 그 자세로 멈춤),
        /// 위 끝(정수(maxY) − 1.6 = 6.4)을 넘으면 y 8 · x maxX − 0.3 에서 CA_HANG2JUMP — **동작 동안은 이동 · 사다리 잡기 없음(원작 상태 0xa)**,
        /// 끝나면 바라보는 쪽으로 0.32m(원작 동작 끝 처리 0x41b3c0) = 원작 x 31.10 (잡기 상자 밖 · 위층 사각형 2014 안) → 위층 건물 상자 윗면 7.65 에 서고 대기.
        /// (QA #11: 예전엔 동작을 틀자마자 놓아 x 30.78 = 아직 잡기 상자 안 → → 를 누르면 다시 잡혀 허공에 매달림)
        /// 아래 끝(minY + 0.5)에서 0.62 물러나 낙하(CA_FALL1). 위층에서 사다리 쪽으로 걸어 들어가면 y = maxY − 1.4 에서 잡음(점프로 뛰어내리면 안 잡음 — QA #17).
        /// 안내: 오르기 시작 「위쪽(↑)으로 올라가세요」(3), 올라서면 「오른쪽(→)으로 사다리에서 내리세요」(4) (중국판 tyro.png 칸 3 · 4).
        /// 높이는 클라, 서버는 x·z + 발 높이(C2S_Move.Y)를 같은 keepout 높이 규칙으로 봄.
        /// </summary>
        void UpdateLadder(float dt)
        {
            if (_mapId != TutorialRules.Hall1 || _meView == null || _me == null) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return;
            var t = _meView.transform;
            var p = t.position;
            bool typing = _me.InputBlocked != null && _me.InputBlocked();   // 채팅 입력 · 대화창 등 이동 잠금이면 방향키를 사다리에도 안 씀
            bool up = !typing && kb.upArrowKey.isPressed, down = !typing && kb.downArrowKey.isPressed;
            bool mounted = _meView.WeaponFamily == 4 && _meView.Armed;
            float x = p.x, y = p.y, z = p.z;
            if (_ladder.State == LadderClimb.Phase.Top)
            {
                // 올라서는 동작(CA_HANG2JUMP) 중 — 원작 상태 0xa: 이동 · 잡기 없음. 끝나면 앞으로 0.32m 옮기고 놓음 (LocalPlayer 가 위층 바닥 7.65 에 세움)
                if (S.Dead || _meView.IsDead) { _ladder.Reset(); return; }
                if (!_ladder.TickTop(dt, ref x, ref z, mounted)) return;
                t.position = new Vector3(x, y, z);
                Debug.Log($"[GhostX] 튜토리얼 사다리 위 끝 — 올라서기 끝, 위층에 섬 ({x:0.00}, {y:0.00}, {z:0.00})");
                _me.QueueSync(0.05f);   // 바뀐 x·z · 발 높이를 바로 서버에
                return;
            }
            if (!_ladder.Busy)
            {
                // 원작 0x415010: 땅에서 움직일 때(0x1f78)만 판정 상자를 봄 — 점프 · 잠금 · 장면 · 죽음이면 안 잡음
                if (_tutLock || GhostX.Client.QuestFx.Busy || S.Dead || _meView.IsDead) return;
                bool moving = !typing && (up || down || kb.leftArrowKey.isPressed || kb.rightArrowKey.isPressed);
                if (!_ladder.TryGrab(ref x, ref y, ref z, moving, !_meView.IsJumping, mounted, down && !up ? -1 : 1, out float yaw)) return;
                _ladderGuide3Shown = false;
                t.SetPositionAndRotation(new Vector3(x, y, z), CharacterView.DirToRotation(yaw));   // 원작 방향 6 = 270° (사다리 쪽 = 원작 +x)
                _meView.PlayClimb(_ladder.Dir < 0, !(up || down));
                Debug.Log($"[GhostX] 튜토리얼 사다리 잡음 ({x:0.00}, {y:0.00}, {z:0.00}) · 방향 {yaw:0}°");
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
                if (!_ladderGuide3Shown && vy > 0f) { _ladderGuide3Shown = true; TutGuide(3); }
                return;
            }
            var at = new Vector3(x, y, z);
            if (step == LadderClimb.Step.ReachTop)
            {
                // 위 끝 (0x415f23 → 0x422030 CA_HANG2JUMP): y 8 · x maxX − 0.3 에서 올라서는 동작 — 끝날 때까지 Top (위 분기)
                t.position = at;
                float len = _meView.PlayClimbTop();
                _ladder.BeginTop(len);
                TutGuide(4);
                Debug.Log($"[GhostX] 튜토리얼 사다리 위 끝 — 올라서는 동작 {len:0.00}초 ({at.x:0.00}, {at.y:0.00}, {at.z:0.00})");
                return;
            }
            if (step == LadderClimb.Step.ReleaseBottom)
            {
                // 아래 끝 (0x415efa → 0x4223b0 CA_FALL1): 0.62 물러나 떨어짐 — 루트는 바닥에, 모델은 지금 높이에서 낙하
                float ground = GroundHeight.TrySample(at.x, at.z, at.y + 0.35f, 30f, out var gy) ? gy : at.y;
                var area = MapWalkArea.Current;
                if (area != null) ground = Mathf.Max(ground, area.KeepoutFloor(at.x, at.z, at.y));
                t.position = new Vector3(at.x, ground, at.z);
                _meView.EndClimb();
                _meView.StartDrop(at.y - ground);
                Debug.Log($"[GhostX] 튜토리얼 사다리 아래 끝 — 놓고 떨어짐 ({at.x:0.00}, {at.y:0.00} → {ground:0.00}, {at.z:0.00})");
            }
            _me.QueueSync(0.05f);   // 바뀐 x·z · 발 높이를 바로 서버에
        }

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
