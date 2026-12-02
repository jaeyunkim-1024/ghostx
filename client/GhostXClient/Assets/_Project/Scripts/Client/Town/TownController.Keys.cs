using System;
using System.Collections;
using System.IO;
using GhostX.Client.UI;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.InputSystem;

namespace GhostX.Client.Town
{
    /// <summary>
    /// QA-25 조작법(도움말 1-1 · 1-2) 키 중 다른 파일에 자리가 없던 것: F11 스크린샷 · F5~F8 감정 표현 · P 파티 수락 · J 요괴병기 도감.
    /// 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md (한국판 ghelp_2 · ghelp_3 그림 + 중국판 hmzy.exe 키 처리, 같은 엔진).
    /// 별칭 키(Page Up · Page Down · Delete · End · Insert · Home)와 Ctrl+L 은 각 창 키 줄에 같이 둠 (Items · MapUi · Bag · Quest · Social · WeaponExp).
    /// </summary>
    public sealed partial class TownController
    {
        // ---------------------------------------------------------------- 매 프레임 (TownController.Combat Update)
        void UpdateKeys()
        {
            TickEmoteBubbles();   // QA-27 감정 표현 머리 위 말풍선 (TownController.EmoteBubble.cs)
            TickChatTyping();     // #43 채팅 입력 중 「...」 말풍선 (TownController.ChatTyping.cs)
            LayoutDogam();        // QA-27 J 요괴병기 도감 창 배치 (TownController.Dogam.cs)
            var kb = Keyboard.current;
            if (kb == null || S == null) return;
            if (Hud != null && Hud.EnterTaken == null) Hud.EnterTaken = () => (_dlg != null && _dlg.Visible) || (_questDlg != null && _questDlg.Visible);   // 대화창이 Enter 를 받음
            // F11 = 스크린샷 (원작 keyinfo Key_ScreenShot 122 — 입력 중에도 찍힘: 0x472355 는 창 키 처리 맨 앞)
            if (kb.f11Key.wasPressedThisFrame) TakeScreenShot();
            bool typing = Hud != null && Hud.IsTyping;
            if (typing || LocalPlayer.CtrlAltHeld(kb)) return;
            // F5~F8 = 감정 표현 (원작 keyinfo key_motion1~4 116~119 → 0x4e99f0 → 0x41f01d → 0x431240(1~4))
            int emote = kb.f5Key.wasPressedThisFrame ? 1 : kb.f6Key.wasPressedThisFrame ? 2 : kb.f7Key.wasPressedThisFrame ? 3 : kb.f8Key.wasPressedThisFrame ? 4 : 0;
            if (emote > 0) RequestEmote(emote);
            // P = 파티 수락 (원작 0x47352f: 사용자 바 파티 신청 단추가 보이면 누름 → 확인 창). 「파티 창」 쪽은 원작 키 처리 없음 (37 문서 §1)
            if (kb.pKey.wasPressedThisFrame && Hud != null && Hud.KeyAcceptInvite()) Debug.Log("[GhostX] P — 파티 초대 수락");
            // J = 요괴병기 도감 (한국판 도움말 1-2 — 중국판 exe 엔 J 키 비교 없음). 원작 도감 창 pet_view.xml 81000 (QA-27, 37 문서 §8 — TownController.Dogam.cs)
            TickDogam();   // 도감 창 ESC
            if (kb.jKey.wasPressedThisFrame) ToggleDogam();
        }

        // ---------------------------------------------------------------- F11 스크린샷
        //   원작 0x472340 → 스레드 0x472560: 뮤텍스를 못 잡으면(1초 안에 또 누름) s_02111, 잡으면 0x472640 = 창 전체를 GDI+ JPEG 품질 100 으로
        //   「실행 폴더/ScreenShot/년_월_일_시_분_초.jpg」(%u — 앞 0 없음, GetLocalTime), 성공 s_02109 · 실패 s_02110 (0x4725ff · 0x472616), 그 뒤 1초 쉼(0x4725a0)
        float _shotBusyUntil;

        void TakeScreenShot()
        {
            if (Time.unscaledTime < _shotBusyUntil) { Hud?.AddNotice("스크린샷은 1초에 한번씩만 찍을 수 있습니다."); return; }   // s_02111
            _shotBusyUntil = Time.unscaledTime + 1f;
            StartCoroutine(ShotRoutine());
        }

        IEnumerator ShotRoutine()
        {
            yield return new WaitForEndOfFrame();
            var now = DateTime.Now;
            var name = $"{now.Year}_{now.Month}_{now.Day}_{now.Hour}_{now.Minute}_{now.Second}.jpg";
            Texture2D tex = null;
            try
            {
                // 실행 폴더 = exe 옆 (빌드: <게임>_Data 의 부모, 에디터: 프로젝트 폴더)
                var dir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "ScreenShot");
                Directory.CreateDirectory(dir);
                tex = ScreenCapture.CaptureScreenshotAsTexture();
                File.WriteAllBytes(Path.Combine(dir, name), tex.EncodeToJPG(100));
                Hud?.AddNotice($"{name} 스크린샷이 저장되었습니다.");   // s_02109
                Debug.Log($"[GhostX] 스크린샷 저장: {Path.Combine(dir, name)}");
            }
            catch (Exception e)
            {
                Hud?.AddNotice("스크린샷 저장 중 문제가 발생했습니다.");   // s_02110
                Debug.LogError($"[GhostX] 스크린샷 저장 실패: {e.Message}");
            }
            finally { if (tex != null) Destroy(tex); }
        }

        // ---------------------------------------------------------------- F5~F8 감정 표현
        //   원작 0x431240: 상태 대기(1) · 달리기(2)일 때만 0xbd7 송신 (장면 상태 0x88edb4 가 0xb~0xf 면 안 함 — 이벤트 장면 중으로 봄, 추정).
        //   받으면 0x420fe0: 동작 + 머리 위 말풍선(0x420ba0) + 채팅 줄(0x4826a0 이름 · 문구), 문구는 번호마다 두 개 중 rand() 홀수/짝수
        static readonly string[][] EmoteSay =
        {
            new[] { "하이!", "안녕하세요!" },          // s_01232 · s_01233 (F5 Hello)
            new[] { "님이 최고예요", "감사감사" },       // s_01234 · s_01235 (F6 Thank you)
            new[] { "좋았어!", "오예!" },              // s_01236 · s_01237 (F7 Cheer)
            new[] { "죄송해요.ㅠ.ㅠ", "죄송합니다." },   // s_01238 · s_01239 (F8 Sorry)
        };

        void RequestEmote(int no)
        {
            if (S.Dead || _meView == null || GhostX.Client.QuestFx.Busy || _evolveScene != null) return;
            if (_me != null && _me.InputBlocked != null && _me.InputBlocked()) return;   // 대화창 · 전체 화면 창 등 이동 잠금 중
            if (_meView.IsJumping || _meView.IsAttacking || _meView.IsTransforming || _meView.IsDashing || _meView.Climbing) return;   // 원작: 대기 · 달리기 상태만
            _pump.Send(new C2S_Emote { No = (byte)no });
        }

        /// <summary>서버 메시지 중 이 파일 몫 (Handle default 갈래). 처리하면 true</summary>
        bool HandleKeys(object msg)
        {
            if (!(msg is S2C_Emote e)) return false;
            if (e.No < 1 || e.No > 4) return true;
            CharacterView view = null; string name = null;
            if (S != null && e.EntityId == S.CharId) { view = _meView; name = S.Name; }
            else if (_others.TryGetValue(e.EntityId, out var r)) { view = r.View; name = r.Name; }
            if (view == null) return true;   // 안 보이는 개체
            view.PlayEmote(e.No);
            var say = EmoteSay[e.No - 1][UnityEngine.Random.value < 0.5f ? 0 : 1];
            Hud?.AddChatLine($"{name}: {say}", UiKit.Text);   // 원작 채팅 줄 (이름 · 문구, 0x4826a0)
            ShowEmoteBubble(view, say);                        // 원작 머리 위 말풍선 (0x420ba0 → 0x72c930, 3초 — QA-27 TownController.EmoteBubble.cs)
            return true;
        }
    }
}
