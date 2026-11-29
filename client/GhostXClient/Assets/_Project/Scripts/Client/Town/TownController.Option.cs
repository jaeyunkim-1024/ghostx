using System.Collections.Generic;
using GhostX.Client.UI.Hud;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// OPTHELP: ESC 시스템 메뉴(gstar_syspop) · 설정 창(option) · 도움말(ghelp_1~21) 연결 (23-원작_UI_창.md §7 · §3-4).
    /// - ESC: 위 창부터 닫음(확인 상자 → 설정 → 도움말 → 시스템 메뉴). 열린 창이 없고 대상도 없으면 시스템 메뉴를 엶.
    ///   다른 창들이 각자 ESC 로 닫히므로, "지난 프레임 끝에 열린 창 · 대상 · 입력 중 · 연출이 없었을 때"만 엶 (같은 ESC 로 창 닫기와 메뉴 열기가 겹치지 않게).
    ///   대상이 있으면 ESC 는 대상 해제만 (기존 TownController.Combat) — 원작 ESC 우선순위는 못 찾음(추정).
    /// - F1 = 원작 keyinfo key_help(112) 도움말 열기/닫기.
    /// </summary>
    public sealed partial class TownController
    {
        SysMenuPanel _sysMenu;
        OptionPanel _option;
        HelpPanel _help;
        ConfirmBox _optConfirm;
        bool _optEscBlocked = true;

        /// <summary>시스템 메뉴를 막는 열린 창으로 치지 않는 것 (자동으로 뜨는 표시 — HP 경고 · 보스 정보)</summary>
        static readonly HashSet<string> OptNotWindows = new HashSet<string> { "hpwarn", "bossinfo" };

        void InitOption()
        {
            OptHelpSettings.ApplyCameraOnce();   // 저장된 카메라 모드 (게임을 켠 뒤 처음 한 번)
            if (Hud == null) return;
            var root = Hud.UiRoot;
            _sysMenu = new SysMenuPanel(root)
            {
                OnQuit = () => _optConfirm.Ask("게임을 종료하시겠습니까?", QuitGame),   // s_00267
                OnGiveUpMission = GiveUpMission,
                OnChangeChar = () => _optConfirm.Ask("캐릭터 선택화면으로\n돌아가시겠습니까?", () =>   // s_01517
                {
                    Debug.Log("[GhostX] 캐릭터 변경: 화면 페이드아웃 뒤 연결을 끊고 캐릭터 선택 화면으로");
                    // 빈 사유 = 알림 없이 Boot → 토큰이 있으므로 캐릭터 선택 (BootUI). QA 53: 페이드아웃 뒤 → Boot 에서 페이드인(NetPump.GoToBoot)
                    var pump = _pump;
                    GhostX.Client.UI.ScreenFade.FadeOut(() => pump.Disconnect(""));
                }),
                OnKeyInfo = () => _help.Open(1),
                OnOption = () => _option.Open(),
            };
            _option = new OptionPanel(root);
            _help = new HelpPanel(root);
            _optConfirm = new ConfirmBox(root);   // 맨 위
            InitEscPause();   // ESC 메뉴 멈춤 딤 · 입력 잠금 (TownController.EscPause.cs, QA 47)
        }

        void GiveUpMission()
        {
            if (InDungeon && Hud != null && Hud.OnDungeonLeave != null) { Hud.OnDungeonLeave(); return; }   // 미션이면 s_00420 확인 (TownController.Mission)
            _optConfirm.Ask("미션을 포기할 수 없습니다.", null, null, okOnly: true);   // s_01519
        }

        static void QuitGame()
        {
            Debug.Log("[GhostX] 시스템 메뉴: 게임 종료");
            GhostX.Client.UI.ScreenFade.QuitFaded("ESC 메뉴 [게임 종료]");   // QA 53: 페이드아웃 → 로그아웃 → 종료
        }

        /// <summary>매 프레임 (TownController.Combat Update)</summary>
        void UpdateOption()
        {
            if (_sysMenu == null) return;
            var kb = Keyboard.current;
            bool typing = Hud != null && Hud.IsTyping && !EscPaused;   // ESC 멈춤 잠금(TypingSources)은 ESC 메뉴 자신의 ESC 를 막지 않음 (원작 0x472b74: ESC 만 통과)
            if (kb != null && !typing)
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    if (_optConfirm.Visible) _optConfirm.Close(false);
                    else if (_option.Visible) _option.Cancel();
                    else if (_help.Visible) _help.Close();
                    else if (_sysMenu.Visible) _sysMenu.Close();
                    else if (!_optEscBlocked) _sysMenu.Open();
                }
                if (kb.f1Key.wasPressedThisFrame)
                {
                    if (_help.Visible) _help.Close();
                    else { _sysMenu.Close(); _help.Open(1); }
                }
            }
            // 다음 프레임 ESC 판단용 (이 프레임 끝 상태)
            _optEscBlocked = typing || _targetId != 0 || GhostX.Client.QuestFx.Busy || _evolveScene != null || (S != null && S.Dead)
                             || OriginalPanel.OptHelpAnyWindowShown(OptNotWindows);
            UpdateEscPause();   // ESC 메뉴 멈춤 딤 · 잠금 · 서버 알림 (TownController.EscPause.cs, QA 47)
        }
    }
}
