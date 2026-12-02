using GhostX.Client.UI.Hud;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// ESC 메뉴 멈춤 (QA 47, 2026-11-30 사용자 "ESC 누르면 게임 배경 딤 깔리고 멈춰야함") — 근거 23-원작_UI_창.md §7-1.
    /// 원작(중국판 hmzy.exe — 같은 엔진): ESC 시스템 메뉴 gstar_syspop(UI +0x12c)가 열려 있으면
    ///   - 키 처리 0x472b00 이 맨 앞(0x472b5f~0x472b7a)에서 ESC(0x1b) 말고 모든 키를 버림 → 이동 · 공격 · 단축키 없음 (확인)
    ///   - UI 명령 처리 0x47cb94~0x47cbb2 가 메뉴(55000) 말고 다른 창 클릭을 버림 (확인)
    ///   - 보이기 0x6bef40 은 단추 · 채널 글 · 미션포기 단추 밝기만 바꾸고 화면 딤 · 일시정지 · 서버 패킷은 없음 (확인) → 원작 세계는 계속 돎
    /// 리메이크(사용자 지정 — 원작보다 우선):
    ///   - 메뉴 뒤 게임 화면에 딤(UibigSettings.EscDimColor, EscDimFadeSec 동안 페이드) — 딤이 마우스도 받아 뒤 HUD 클릭 막음
    ///   - 입력 잠금 = Hud.TypingSources 에 넣음 → 키를 읽는 곳 전부(이동 · 점프 · 공격 · 스킬 · Tab · 단축키 — 모두 IsTyping 을 봄)가 멈춤,
    ///     이동 중이면 LocalPlayer 가 멈추고 멈춤 이동을 보냄(InputBlocked), 예약된 A 지움, 에디터 전용 카메라 키 F9 도 막음(FollowCamera.KeysLocked)
    ///   - 메뉴에서 연 창(옵션 · 도움말 · 확인 상자 · 미션포기 확인 등)이 떠 있는 동안 딤 · 잠금 유지, 다 닫히면 딤이 걷힌 뒤 입력 복귀
    ///   - 서버에 C2S_GamePause → **나만 있는 인스턴스 방(튜토리얼 · 미션 방)** 이면 몬스터 · 시간 멈춤 (GameWorld.Pause.cs).
    ///     공용 맵(마을 · 필드)은 서버 세계를 멈출 수 없어 몬스터는 계속 움직임(원작과 같음 — 결정은 보고)
    /// </summary>
    public sealed partial class TownController
    {
        VisualElement _escDim;
        /// <summary>ESC 메뉴 세션 (메뉴 열림 ~ 메뉴와 거기서 연 창이 모두 닫힘)</summary>
        bool _escPause;
        /// <summary>딤 진행 0~1 (걷히는 동안도 입력 잠금)</summary>
        float _escDimA;

        /// <summary>ESC 메뉴 멈춤 중 (입력 잠금 — 세션 중이거나 딤이 걷히는 중)</summary>
        bool EscPaused => _escPause || _escDimA > 0f;

        /// <summary>InitOption 끝에서</summary>
        void InitEscPause()
        {
            FollowCamera.KeysLocked = false;   // 씬이 바뀌면 새로
            if (Hud == null) return;
            _escDim = new VisualElement { name = "esc-pause-dim", pickingMode = PickingMode.Position };
            _escDim.style.position = Position.Absolute;
            _escDim.style.left = 0; _escDim.style.top = 0; _escDim.style.right = 0; _escDim.style.bottom = 0;
            _escDim.style.display = DisplayStyle.None;
            Hud.UiRoot.Add(_escDim);
            Hud.TypingSources.Add(() => EscPaused);   // 키를 읽는 곳 전부가 IsTyping 으로 멈춤 (원작 0x472b5f 와 같은 한 곳 잠금)
        }

        /// <summary>UpdateOption 끝에서 매 프레임</summary>
        void UpdateEscPause()
        {
            if (_sysMenu == null || _escDim == null) return;
            if (!_escPause && _sysMenu.Visible) StartEscPause();
            else if (_escPause && !_sysMenu.Visible && !(_optConfirm != null && _optConfirm.Visible) && !OriginalPanel.OptHelpAnyWindowShown(OptNotWindows))
                EndEscPause();

            var st = UibigSettings.S;
            float target = _escPause ? 1f : 0f;
            _escDimA = st.EscDimFadeSec <= 0f ? target : Mathf.MoveTowards(_escDimA, target, Time.unscaledDeltaTime / st.EscDimFadeSec);
            if (_escDimA > 0f)
            {
                var c = st.EscDimColor;
                _escDim.style.backgroundColor = new Color(c.r, c.g, c.b, c.a * _escDimA);
                _escDim.style.display = DisplayStyle.Flex;
            }
            else if (_escDim.style.display != DisplayStyle.None) _escDim.style.display = DisplayStyle.None;
            FollowCamera.KeysLocked = EscPaused;
        }

        void StartEscPause()
        {
            _escPause = true;
            if (_escDim.parent == _sysMenu.Layer.parent) _escDim.PlaceBehind(_sysMenu.Layer);   // 메뉴 바로 뒤 (나중에 여는 옵션 · 도움말 · 확인은 스스로 맨 앞으로)
            else { _escDim.BringToFront(); _sysMenu.Layer.BringToFront(); }
            _attackBufferedAt = -10f;   // 누르던 A 예약 버림
            _pump?.Send(new C2S_GamePause { On = true });
            Debug.Log($"[GhostX] ESC 메뉴 멈춤: 딤 · 입력 잠금 (맵 {_mapId}{(InDungeon ? " · 인스턴스 방 — 나만 있으면 서버도 멈춤" : " · 공용 맵 — 서버 세계는 계속")})");
        }

        void EndEscPause()
        {
            _escPause = false;
            _pump?.Send(new C2S_GamePause { On = false });
            Debug.Log("[GhostX] ESC 메뉴 멈춤 끝: 딤이 걷히면 입력 복귀");
        }
    }
}
