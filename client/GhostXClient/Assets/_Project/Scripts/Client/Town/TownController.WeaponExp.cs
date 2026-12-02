using GhostX.Client.UI.Hud;
using GhostX.Client.View.Fx;
using GhostX.Shared.Net;
using GhostX.Shared.Rules;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 요괴병기 경험치·레벨 (원작). 근거 01.Rebuild/03.원작_동작_분석/16-요괴병기_경험치_레벨.md
    ///  - S2C_WeaponExp 를 받으면 가방 자료(ArmLevel·ArmExp)는 바로 서버 값으로, 화면(왼쪽 위 LV·고리)은 구슬이 닿을 때마다 오름
    ///    (원작: 레벨업 패킷 값을 구슬 관리자에 보관했다가 레벨을 넘기는 구슬이 닿을 때 적용 — 0x5ac9f0·0x448bce)
    ///  - 레벨을 넘기는 구슬이 닿으면: gx_levelup 을 오른손(이도는 양손)에 · c_levelup · 노란 시스템 메시지
    ///    "요괴병기 레벨이 [blue]N[/blue]이(가) 되었습니다." (s_01394) · 요괴병기 말풍선 40018 "레벨~ 업!!!" (0x448911~0x448bfd)
    ///  - 처치마다 나오는 다른 알림 문장은 없음 (원작 그대로 — 경험치 숫자 알림 없음)
    /// </summary>
    public sealed partial class TownController
    {
        WeaponExpFx _orbFx;
        WeaponExpHud _weaponHud;
        // 구슬이 아직 날아가는 동안 화면에 보이는 값 (uid 기준)
        long _shownUid;
        int _shownLevel;
        long _shownExp, _shownNeed;
        int _pendingBatches;
        static bool s_levelFxWarned;

        void InitWeaponExp()
        {
            _orbFx = new WeaponExpFx(_entityRoot)
            {
                OnArrive = OrbArrived,
                OnBatchDone = b => { if (--_pendingBatches <= 0) _pendingBatches = 0; SyncShown(b.Msg); },
            };
            var orig = Hud != null ? Hud.Original : null;
            if (_me != null)
            {
                var prev = _me.InputBlocked;   // 진화 장면 동안 이동·점프 막기
                _me.InputBlocked = () => _evolveScene != null || (prev != null && prev());
            }
            if (orig != null)
            {
                _weaponHud = new WeaponExpHud(orig.Userbar) { OnEvolveClick = RequestEvolve };
                // 요괴병기 속성 창: G (원작 keyinfo) · 휴대폰 메뉴 PETINFO
                _weaponInfo = new WeaponInfoPanel(Hud.UiRoot, slot => S?.Equipped(slot)) { OnPetView = ToggleDogam };   // [도감] 단추 = J 도감 창 (QA-27)
                orig.OnPetInfo = () => _weaponInfo.Toggle();   // 단추 등록은 OriginalHud 한 곳 (예전엔 "아직 없습니다" 알림도 같이 떴음)
                // 요괴병기 슬롯 = 증폭옥 3칸 (GitHub #17 — GameWorld.Jewel.cs): 가방에서 끌어 놓기 · 오른쪽/두 번 클릭 = 장착, 칸 오른쪽 클릭 = 해제
                _weaponInfo.Viewer = () => S;
                _weaponInfo.OnNotice = t => Hud?.AddNotice(t);
                _weaponInfo.OnJewelEquip = (uid, slot) => { Debug.Log($"[GhostX] 증폭옥 장착 요청: 아이템 {uid} 칸 {(slot < 0 ? "빈 칸" : (slot + 1).ToString())}"); _pump.Send(new C2S_JewelEquip { ItemUid = uid, Slot = slot }); };
                _weaponInfo.OnJewelUnequip = slot => { Debug.Log($"[GhostX] 증폭옥 해제 요청: 칸 {slot + 1}"); _pump.Send(new C2S_JewelUnequip { Slot = slot }); };
                if (_inv != null)
                {
                    var prevDrop = _inv.OnDropElsewhere;
                    _inv.OnDropElsewhere = (item, pos) => (prevDrop != null && prevDrop(item, pos)) || _weaponInfo.TryDrop(item, pos);
                    _inv.OnJewelEquip = uid => _weaponInfo.OnJewelEquip(uid, -1);
                }
                else Debug.LogError("[GhostX] 가방 창이 없어 증폭옥 장착(끌어 놓기 · 오른쪽 클릭)을 연결하지 못함");
            }
            else if (Hud != null) Debug.LogError("[GhostX] 원작 HUD 가 없어 요괴병기 LV·경험치 고리·속성 창을 못 그림");
            InitSkillTree();   // 요괴병기 스킬 트리 (TownController.SkillTree.cs) — 속성 창 [스킬트리] 단추
        }

        WeaponInfoPanel _weaponInfo;
        float _infoRefreshAt;

        void UpdateWeaponInfo()
        {
            if (_weaponInfo == null) return;
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb != null && ((kb.gKey.wasPressedThisFrame && !kb.ctrlKey.isPressed) || kb.homeKey.wasPressedThisFrame) && !(Hud != null && Hud.IsTyping)) _weaponInfo.Toggle();   // Ctrl+G = 채팅 크루 보기 탭 (QA-27)   // + Home (한국판 도움말 1-2 「요괴병기 정보 : G / Home」, QA-25)
            if (!_weaponInfo.Visible) return;
            var root = Hud.UiRoot;
            float w = root.layout.width, h = root.layout.height;
            if (!float.IsNaN(w) && w > 0 && h > 0) _weaponInfo.Layout(w, h, Mathf.Clamp(h / 1080f, 0.6f, 2f));   // OriginalHud 와 같은 배율
            if (Time.time >= _infoRefreshAt) { _infoRefreshAt = Time.time + 0.3f; _weaponInfo.Refresh(); }
        }

        /// <summary>활성 칸 요괴병기 레벨 (서버 값 — 스킬 개방 판정용)</summary>
        int ActiveWeaponLevel()
        {
            var w = S?.Equipped(GhostX.Shared.Rules.BagPlanner.EquipWeapon);
            return w == null ? 1 : WeaponExpRules.LevelOf(ClientData.Data, w.ItemId, w.ArmLevel);
        }

        // ------------------------------------------------------------------ 진화 (원작 초록 원 단추 → 0x101b → 결과 0x591c40 → 장면 8888)

        byte _selfGender;
        EvolveScene _evolveScene;
        float _evolveSentAt = -10f;

        /// <summary>활성 칸 요괴병기의 진화 결과 (없으면 0)</summary>
        int ActiveEvolveTarget()
        {
            var w = S?.Equipped(GhostX.Shared.Rules.BagPlanner.EquipWeapon);
            if (w == null) return 0;
            return WeaponExpRules.EvolveTarget(ClientData.Data, w.ItemId, WeaponExpRules.LevelOf(ClientData.Data, w.ItemId, w.ArmLevel));
        }

        void RequestEvolve()
        {
            if (_evolveScene != null || Time.time - _evolveSentAt < 1f) return;   // 연타 막기
            _evolveSentAt = Time.time;
            _pump.Send(new C2S_EvolveWeapon());
        }

        void OnEvolveResult(S2C_EvolveResult r)
        {
            _evolveSentAt = -10f;
            switch (r.Result)
            {
                case EvolveResult.Ok:
                {
                    // 원작: 노란 "요괴병기 진화 성공"(s_01921) + 진화 단추 끔 + 장면 8888(진화 전, 진화 후)
                    _loot?.System("요괴병기 진화 성공", new Color(1f, 1f, 0f));
                    ClientData.Data.WeaponLevels.TryGetValue(r.FromItemId, out var wl);
                    if (wl == null) Debug.LogError($"[GhostX] 진화 장면: {r.FromItemId} 가 weapon_levels.csv 에 없음 (대사 없이 진행)");
                    if (Hud == null) return;
                    _evolveScene = new EvolveScene(Hud.UiRoot, _selfGender, r.FromItemId, r.ToItemId, wl?.EvolveSay1, wl?.EvolveSay2,
                                                   MalePrefab, FemalePrefab, ToonShader, WeaponCatalog)
                    { OnFinished = () => _evolveScene = null };
                    _evolveScene.Me?.SetCostumes(SelfCostumes(), CostumeCatalog);   // 진화 장면 「나」도 입은 의상 (2026-11-30)
                    Debug.Log($"[GhostX] 요괴병기 진화: {r.FromItemId} → {r.ToItemId} (장면 8888)");
                    break;
                }
                case EvolveResult.Dead: _loot?.System("사망 시에는 진화가 불가능합니다.", Color.white); break;   // s_01923
                default:
                    // s_01902 "요괴병기 진화실패, 에러코드 : %d"
                    _loot?.System($"요괴병기 진화실패, 에러코드 : {(int)r.Result}", Color.red);
                    Debug.LogWarning($"[GhostX] 요괴병기 진화 거절: {EvolveText(r.Result)}");
                    break;
            }
        }

        static string EvolveText(EvolveResult r) => r switch
        {
            EvolveResult.NoWeapon => "활성 칸 요괴병기 없음",
            EvolveResult.NotEvolvable => "진화 레벨이 아니거나 진화 표 없음",
            EvolveResult.Busy => "가방 작업 중",
            EvolveResult.DbError => "DB 오류",
            _ => "알 수 없는 사유",
        };

        bool HandleWeaponExp(object msg)
        {
            if (msg is S2C_EvolveResult er) { OnEvolveResult(er); return true; }
            if (HandleSkillTree(msg)) return true;   // 요괴병기 스킬 트리 (TownController.SkillTree.cs)
            if (!(msg is S2C_WeaponExp w)) return false;
            // 가방 자료는 서버 값으로 바로 (스킬 개방·정보창)
            if (S.Items.TryGetValue(w.ItemUid, out var it)) { it.ArmLevel = w.Level; it.ArmExp = w.Exp; }
            else Debug.LogError($"[GhostX] 요괴병기 경험치를 받은 아이템 {w.ItemUid} 가 가방·장비에 없음");

            if (_pendingBatches == 0 || _shownUid != w.ItemUid)
            {
                _shownUid = w.ItemUid; _shownLevel = w.FromLevel; _shownExp = w.FromExp; _shownNeed = w.FromNeed;
            }
            // 출발점: 그 몬스터 자리 (원작 0x518430), 없으면 내 자리 (0x498c00)
            Vector3 from = _meView != null ? _meView.transform.position : Vector3.zero;
            if (w.MonsterEntityId != 0 && _others.TryGetValue(w.MonsterEntityId, out var mon) && mon != null) from = mon.transform.position;
            var b = _orbFx != null ? _orbFx.Spawn(w, from) : null;
            if (b == null || b.Left == 0) { SyncShown(w); return true; }   // 그릴 수 없으면(오류 로그는 Fx 가 남김) 값만 맞춤
            _pendingBatches++;
            return true;
        }

        void OrbArrived(WeaponExpFx.Batch b, int amount)
        {
            if (b.Msg.ItemUid != _shownUid || amount <= 0) return;
            _shownExp += amount;
            bool up = false;
            while (_shownNeed > 0 && _shownExp >= _shownNeed && _shownLevel < b.Msg.Level)
            {
                _shownExp -= _shownNeed;
                _shownLevel++;
                _shownNeed = System.Math.Max(0, ClientData.Data.WeaponExpToNext(_shownLevel));
                up = true;
            }
            if (up) WeaponLevelUpFx(_shownLevel);
        }

        void SyncShown(S2C_WeaponExp m)
        {
            if (m.ItemUid != _shownUid) return;
            if (_shownLevel < m.Level) WeaponLevelUpFx(m.Level);   // 나누기 끝 남은 몫이 레벨을 넘긴 경우 (원작 나머지 구슬 규칙상 드묾)
            _shownLevel = m.Level; _shownExp = m.Exp; _shownNeed = m.Need;
        }

        void WeaponLevelUpFx(int level)
        {
            if (_meView != null)
            {
                PlayOnHand("Bip01 R Hand");
                if (_meView.WeaponFamily == 2) PlayOnHand("Bip01 L Hand");   // 원작: 무기 계열(+0x1f0c) 2 = 이도면 왼손에도
            }
            GhostX.Client.Audio.GxAudio.Play("c_levelup");
            // s_01394 "요괴병기 레벨이 [blue]%d[/blue][subject2] 되었습니다." — 노랑(0xffffff00)
            if (_loot != null)
            {
                _loot.SystemWithBlue("요괴병기 레벨이 ", level.ToString(), $"{Josa(level)} 되었습니다.", new Color(1f, 1f, 0f));
                if (S.WeaponItemId != 0) _loot.ArmSay("레벨~ 업!!!");   // list_armsay 40018 (성격 1011 — LootFx 와 같은 기준)
                // 진화 레벨에 막 닿음 → 원작 0x494a30(1): 말풍선 40012 "진화 레벨에 도달했습니다!" + 초록 원 단추 (단추는 UpdateWeaponExp 가 켬)
                var act = S.Equipped(GhostX.Shared.Rules.BagPlanner.EquipWeapon);
                if (act != null && WeaponExpRules.EvolveTarget(ClientData.Data, act.ItemId, level) != 0
                    && WeaponExpRules.EvolveTarget(ClientData.Data, act.ItemId, level - 1) == 0)
                    _loot.ArmSay("진화 레벨에 도달했습니다!");
            }
            else Debug.LogError($"[GhostX] 시스템 메시지 칸(LootFx)이 없어 요괴병기 레벨업 문구를 못 띄움 (Lv {level})");
        }

        void PlayOnHand(string bone)
        {
            var t = _meView.FindBone(bone);
            if (t == null) t = _meView.transform;
            if (OriginalFx.Play("gx_levelup", t) == null && !s_levelFxWarned)
            {
                s_levelFxWarned = true;
                Debug.LogError("[GhostX] 원작 이펙트 gx_levelup 없음 → 메뉴 GhostX/Client/요괴병기 레벨업 이펙트 반입 (컴파일 뒤 자동)");
            }
        }

        /// <summary>[subject2] = 숫자 끝소리에 따라 이/가 (일·삼·육·칠·팔·십 → 이, 이·사·오·구 → 가)</summary>
        static string Josa(int n)
        {
            int d = n % 10;
            return d == 2 || d == 4 || d == 5 || d == 9 ? "가" : "이";
        }

        void UpdateWeaponExp()
        {
            _orbFx?.Tick(Time.deltaTime, _meView != null ? _meView.transform : null, FollowCam != null ? FollowCam.Cam : Camera.main);
            UpdateWeaponInfo();
            UpdateSkillTree();   // TownController.SkillTree.cs
            _evolveScene?.Tick(Time.deltaTime);
            if (_weaponHud == null || S == null) return;
            // 진화 단추: 활성 요괴병기가 진화 레벨이면 (구슬이 아직 날아가는 중이면 화면 레벨 기준 — 원작은 레벨업 구슬이 닿을 때 켬)
            bool evo = _evolveScene == null && !S.Dead && ActiveEvolveTarget() != 0;
            if (evo && _pendingBatches > 0)
            {
                var a = S.Equipped(GhostX.Shared.Rules.BagPlanner.EquipWeapon);
                evo = a != null && a.ItemUid == _shownUid && WeaponExpRules.EvolveTarget(ClientData.Data, a.ItemId, _shownLevel) != 0;
            }
            _weaponHud.SetEvolvable(evo);
            var act = S.Equipped(GhostX.Shared.Rules.BagPlanner.EquipWeapon);
            if (act == null) _weaponHud.SetActive(0, 0, 0, 0);
            else if (_pendingBatches > 0 && act.ItemUid == _shownUid) _weaponHud.SetActive(act.ItemId, _shownLevel, _shownExp, _shownNeed);
            else
            {
                int lv = WeaponExpRules.LevelOf(ClientData.Data, act.ItemId, act.ArmLevel);
                _weaponHud.SetActive(act.ItemId, lv, act.ArmLevel > 0 ? act.ArmExp : 0, System.Math.Max(0, ClientData.Data.WeaponExpToNext(lv)));
            }
            WaitBar(1, GhostX.Shared.Rules.BagPlanner.WeaponWait1);
            WaitBar(2, GhostX.Shared.Rules.BagPlanner.WeaponWait2);
            _weaponHud.Tick(Time.deltaTime);
        }

        void WaitBar(int n, int slot)
        {
            var w = S.Equipped(slot);
            if (w == null) { _weaponHud.SetWait(n, false, 0, 0); return; }
            int lv = WeaponExpRules.LevelOf(ClientData.Data, w.ItemId, w.ArmLevel);
            _weaponHud.SetWait(n, true, w.ArmLevel > 0 ? w.ArmExp : 0, System.Math.Max(0, ClientData.Data.WeaponExpToNext(lv)));
        }
    }
}
