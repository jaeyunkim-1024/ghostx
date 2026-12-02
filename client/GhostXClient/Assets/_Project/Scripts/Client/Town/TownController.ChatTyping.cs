using System.Collections.Generic;
using GhostX.Client.UI;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// GitHub #43 B 채팅 입력 중 머리 위 「...」 말풍선 (사용자 요청 2026-12-03 — 원작엔 없음, 리메이크 개선. 프로토콜 38).
    /// - 채팅 칸에 포커스가 잡힌 순간(Enter 직후 포함)부터 입력 끝/취소(보내기 · Esc · 빈 Enter · 포커스 잃음)까지 내 머리 위 말풍선(감정 · 채팅과 같은 칸 · 같은 모양)에 「...」.
    /// - 같은 맵 다른 플레이어에게도: 상태가 바뀔 때만 C2S_ChatTyping → 서버가 같은 방에 S2C_ChatTyping 중계 (보낸 사람 제외 — 내 것은 바로 그림).
    /// - 실제 말이 오면 그 말로 바꿔 씀(채팅 말풍선 4.5초), 시간이 끝났는데 아직 입력 중이면 다시 「...」 (TickEmoteBubbles).
    /// - 연타 제한: 보내기는 0.3초에 한 번까지(마지막 상태는 반드시 보냄), 서버도 켜기 250ms 제한.
    /// - 맵 이동 · 퇴장: 그 캐릭터가 사라지면(Despawn) 말풍선도 정리, 서버는 방을 떠날 때 상태를 끔. 늦게 들어온 사람에게는 다음 상태 변화부터 보임.
    /// </summary>
    public sealed partial class TownController
    {
        const string ChatTypingDots = "...";
        /// <summary>입력 상태 보내기 최소 간격 (초) — 켬 · 끔 연타 제한</summary>
        const float ChatTypingSendGap = 0.3f;

        /// <summary>지금 입력 중인 캐릭터 (나 포함)</summary>
        readonly HashSet<CharacterView> _typingViews = new HashSet<CharacterView>();
        bool _typingSent;
        float _typingSentAt = -10f;

        /// <summary>매 프레임 (UpdateKeys): 내 입력 상태 → 내 말풍선 즉시 · 서버에는 바뀔 때만</summary>
        void TickChatTyping()
        {
            bool want = Hud != null && Hud.ChatInputTyping;
            if (_meView != null) SetTypingBubble(_meView, want);
            if (want == _typingSent || _pump == null) return;
            if (Time.unscaledTime - _typingSentAt < ChatTypingSendGap) return;   // 다음 프레임에 다시 (마지막 상태는 결국 보냄)
            _typingSent = want;
            _typingSentAt = Time.unscaledTime;
            _pump.Send(new C2S_ChatTyping { Typing = want });
        }

        /// <summary>서버 메시지 중 이 파일 몫 (Handle default 갈래). 처리하면 true</summary>
        bool HandleChatTyping(object msg)
        {
            if (!(msg is S2C_ChatTyping t)) return false;
            if (S != null && t.EntityId == S.CharId) return true;   // 서버는 보낸 사람에게 안 보냄 — 혹시 와도 내 것은 내가 그림
            if (_others.TryGetValue(t.EntityId, out var r) && r.View != null) SetTypingBubble(r.View, t.Typing);
            return true;   // 안 보이는 개체
        }

        void SetTypingBubble(CharacterView v, bool on)
        {
            if (on) { if (_typingViews.Add(v)) ShowTypingDots(v); }
            else if (_typingViews.Remove(v)) HideTypingDots(v);
        }

        /// <summary>「...」 표시 — 채팅 · 감정 말풍선이 아직 보이는 중이면 그것을 두고, 시간이 끝나면 TickEmoteBubbles 가 「...」 로 바꿈</summary>
        void ShowTypingDots(CharacterView v)
        {
            if (v == null || v.IsDead) return;
            if (_emoteBubbles.TryGetValue(v, out var cur) && !cur.Dots && cur.Root.style.display == DisplayStyle.Flex && Time.time < cur.Until) return;
            ShowEmoteBubble(v, ChatTypingDots, UiKit.Text, float.PositiveInfinity);
            if (_emoteBubbles.TryGetValue(v, out var b)) b.Dots = true;
        }

        /// <summary>입력 끝: 지금 보이는 게 「...」 일 때만 지움 (방금 온 채팅 말풍선은 4.5초 그대로)</summary>
        void HideTypingDots(CharacterView v)
        {
            if (v == null || !_emoteBubbles.TryGetValue(v, out var b) || !b.Dots) return;
            b.Dots = false;
            b.Root.style.display = DisplayStyle.None;
        }
    }
}
