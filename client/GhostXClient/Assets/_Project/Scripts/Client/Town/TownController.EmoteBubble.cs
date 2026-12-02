using System.Collections.Generic;
using GhostX.Client.UI;
using GhostX.Client.UI.Hud;
using GhostX.Client.View;
using GhostX.Shared.Net;
using UnityEngine;
using UnityEngine.UIElements;

namespace GhostX.Client.Town
{
    /// <summary>
    /// QA-27 감정 표현(F5~F8) 머리 위 말풍선. 근거 01.Rebuild/03.원작_동작_분석/37-조작법_키_대조.md §7 (중국판 hmzy.exe — 한국판과 같은 엔진).
    /// - 원작: S2C 감정(0xbd7)을 받은 클라 모두(보낸 사람 포함) 0x420fe0 → 0x420ba0(문구) → 0x482260 → 말풍선 관리자 0x72c930(캐릭터마다 한 개, 같은 칸에 새 글이면 바꿔 씀)
    ///   → 0x7f28d0: 보이는 시간 3.0초 ([+0x1820] = 3.0f, 글이 바뀔 때마다 다시). 채팅 말풍선(0x482638)과 같은 칸 · 같은 그림.
    /// - 그림: 원작 interface/bubble.png (128²) — 0x72c0c0: 9칸 몸통 16×16 (0,0)~(48,48) + 아래 꼬리 (18,48) 18×12 · (36,48) 18×12. 검은 판 + 흰 테두리.
    ///   그래픽 개선: 2026-11-30 사용자 지정 — 채팅창 기록과 같은 배경(검정 50%) · 같은 글씨(도현체 · 채팅 글자 크기 · 채널 색) (예전: 흰 상자 · 검은 글자 23px → 그 전: bubble.png 9칸 · 흰 글자 16px).
    /// - 자리: 원작은 머리 뼈(Bip01 Head) + 0.3 위. 리메이크는 그 자리에 이름표가 있어(요괴병기 말풍선을 옆으로 뺀 이유 — 사용자 2026-11-28) 이름표 바로 위에 둠.
    ///   이름표가 꺼져 있으면(설정) 머리 위.
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>원작 말풍선 보이는 시간 (0x7f294a mov [edi+0x1820], 3.0f)</summary>
        const float EmoteBubbleSeconds = 3f;
        /// <summary>
        /// 채팅 말풍선만 3.0 → 4.5초 (GitHub #43 사용자 요청 2026-12-03 「채팅창 말풍선이 너무 금방 사라져. 1.5초 정도 더 늦게」 — 리메이크 개선).
        /// 감정 표현(F5~F8) 말풍선은 원작 3초 그대로. 다음 말이 오면 같은 칸을 바로 바꿔 씀(원작 0x72c982 — 그대로)
        /// </summary>
        const float ChatBubbleSeconds = EmoteBubbleSeconds + 1.5f;
        const float BubbleGapPx = 2f;
        /// <summary>
        /// 말풍선 모양 = 왼쪽 아래 채팅창과 같은 배경 · 같은 글씨 (2026-11-30 사용자 「말풍선 혼자 너무 튐 — 채팅창과 같은 배경에 같은 글씨로」).
        /// 배경 = 채팅 기록 배경 그림(원작 chat.xml ID_CHAT_SPR_HISBACK, 검정 50%), 글자 = 채팅 기록 글꼴(도현체) · 크기(14px × 채팅창 배율) · 줄 색(채널 색), 외곽선 없음.
        /// 예전(같은 날 오전): 흰 둥근 상자 · 진회색 테두리 · 검은 글자 23px.
        /// </summary>
        static readonly Color BubbleFill = new Color(0f, 0f, 0f, 0.5f);   // 꼬리 색 = 채팅 기록 배경 그림 색 (petbank_02 그 칸 전부 0,0,0,128)
        const float BubbleMaxWidth = 300f;

        sealed class EmoteBubbleUi
        {
            public VisualElement Root, Box, Tail;
            public Label Text;
            public float Until;
            /// <summary>지금 보이는 글이 채팅 입력 중 「...」 (#43 — 시간 만료 없음)</summary>
            public bool Dots;
        }

        readonly Dictionary<CharacterView, EmoteBubbleUi> _emoteBubbles = new Dictionary<CharacterView, EmoteBubbleUi>();
        VisualElement _bubbleLayer;

        /// <summary>그 캐릭터 머리 위 말풍선에 글 (같은 캐릭터에 또 오면 바꿔 쓰고 시간을 다시 — 원작 0x72c982 같은 주인 찾기 → 0x7f28d0)</summary>
        void ShowEmoteBubble(CharacterView v, string text) => ShowEmoteBubble(v, text, UiKit.Text, EmoteBubbleSeconds);

        void ShowEmoteBubble(CharacterView v, string text, Color color, float seconds)
        {
            if (v == null || Hud == null || string.IsNullOrEmpty(text)) return;
            if (!_emoteBubbles.TryGetValue(v, out var b))
            {
                b = BuildEmoteBubble();
                if (b == null) return;
                _emoteBubbles[v] = b;
            }
            b.Text.text = text;
            b.Text.style.color = color;
            var oh = Hud.Original;
            if (oh != null) b.Text.style.fontSize = Mathf.Round(oh.ChatTextScreenPx);
            b.Until = Time.time + seconds;
            b.Dots = false;
            b.Root.style.display = DisplayStyle.Flex;
            b.Root.style.visibility = Visibility.Hidden;   // 첫 배치 전 한 프레임 (크기를 알아야 자리를 잡음)
        }

        /// <summary>채팅 말풍선 한 번에 보이는 글자 수 (넘으면 … — 전체는 채팅창에)</summary>
        const int ChatBubbleMaxChars = 60;

        /// <summary>
        /// 채팅 말풍선 (2026-11-30 사용자 요청 — 원작에도 있음: 채팅 0x482638 → 같은 말풍선 칸 0x72c930 · 같은 그림 · 3초).
        /// 보낸 캐릭터가 이 화면에 보이면(나 포함) 이름표 · HP 막대 위에 말풍선. 전체 · 파티 · 크루 채팅만 — 귓속말은 말풍선 없음(채팅창만).
        /// 감정 표현 말풍선과 같은 칸이라 새 글이 오면 바꿔 씀.
        /// </summary>
        void ShowChatBubble(S2C_ChatBroadcast c)
        {
            if (c == null || c.Channel == ChatChannel.Whisper || string.IsNullOrWhiteSpace(c.Text)) return;
            CharacterView view = null;
            if (S != null && c.SenderId == S.CharId) view = _meView;
            else if (_others.TryGetValue(c.SenderId, out var r)) view = r.View;
            if (view == null) return;   // 다른 맵 · 안 보이는 캐릭터 (채팅창에만)
            var text = c.Text.Trim();
            if (text.Length > ChatBubbleMaxChars) text = text.Substring(0, ChatBubbleMaxChars) + "…";
            ShowEmoteBubble(view, text, Hud.ChatColorOf(c), ChatBubbleSeconds);   // #43 채팅만 4.5초
        }

        EmoteBubbleUi BuildEmoteBubble()
        {
            if (_bubbleLayer == null)
            {
                _bubbleLayer = new VisualElement { name = "emote-bubbles", pickingMode = PickingMode.Ignore };
                _bubbleLayer.style.position = Position.Absolute;
                _bubbleLayer.style.left = 0; _bubbleLayer.style.top = 0; _bubbleLayer.style.right = 0; _bubbleLayer.style.bottom = 0;
                Hud.UiRoot.Add(_bubbleLayer);
                _bubbleLayer.SendToBack();   // 창 · HUD 보다 뒤 (이름표처럼 3D 화면 바로 위)
            }
            var b = new EmoteBubbleUi();
            b.Root = new VisualElement { pickingMode = PickingMode.Ignore };
            b.Root.style.position = Position.Absolute;
            b.Root.style.alignItems = Align.Center;
            b.Root.style.display = DisplayStyle.None;

            b.Box = new VisualElement { pickingMode = PickingMode.Ignore };
            var bs = b.Box.style;
            var back = GhostX.Client.UI.Hud.OriginalHud.ChatHistoryBack();
            if (back != null)
            {
                bs.backgroundImage = new StyleBackground(back);
                bs.backgroundSize = new BackgroundSize(Length.Percent(100), Length.Percent(100));
            }
            else
            {
                Debug.LogError("[GhostX] 말풍선: 채팅 기록 배경 그림(petbank_02)을 못 불러옴 → 같은 색 단색으로 그림");
                bs.backgroundColor = BubbleFill;
            }
            bs.paddingLeft = 8; bs.paddingRight = 8; bs.paddingTop = 4; bs.paddingBottom = 4;
            bs.minWidth = 30;
            bs.justifyContent = Justify.Center;

            b.Text = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            var fa = UiKit.KoreanFontAsset();   // 채팅창과 같은 글꼴 (OriginalPanel 공통 = 도현체)
            if (fa != null) b.Text.style.unityFontDefinition = FontDefinition.FromSDFFont(fa);
            b.Text.style.fontSize = 19;   // 실제 크기는 ShowEmoteBubble 에서 채팅창 글자 크기로
            b.Text.style.color = UiKit.Text;
            b.Text.style.unityTextAlign = TextAnchor.MiddleLeft;
            b.Text.style.whiteSpace = WhiteSpace.Normal;
            b.Text.style.maxWidth = BubbleMaxWidth;
            b.Text.style.marginLeft = 0; b.Text.style.marginRight = 0; b.Text.style.marginTop = 0; b.Text.style.marginBottom = 0;
            b.Text.style.paddingLeft = 0; b.Text.style.paddingRight = 0; b.Text.style.paddingTop = 0; b.Text.style.paddingBottom = 0;
            b.Box.Add(b.Text);
            b.Root.Add(b.Box);

            // 꼬리: 배경과 같은 색 아래 삼각형 (윗 테두리만 색 · 양옆 투명 = 아래를 가리키는 삼각형, 상자와 겹치지 않아 색이 진해지지 않음)
            b.Tail = new VisualElement { pickingMode = PickingMode.Ignore };
            var ts = b.Tail.style;
            ts.width = 0; ts.height = 0;
            ts.borderTopWidth = 8; ts.borderLeftWidth = 7; ts.borderRightWidth = 7; ts.borderBottomWidth = 0;
            ts.borderTopColor = BubbleFill;
            ts.borderLeftColor = ts.borderRightColor = Color.clear;
            b.Root.Add(b.Tail);
            _bubbleLayer.Add(b.Root);
            return b;
        }

        /// <summary>매 프레임 (TownController.Combat Update): 시간 끝 · 주인 사라짐 정리, 이름표 위 (없으면 머리 위) 자리</summary>
        void TickEmoteBubbles()
        {
            if (_emoteBubbles.Count == 0 || Hud == null) return;
            var cam = Hud.Cam;
            List<CharacterView> gone = null;
            foreach (var kv in _emoteBubbles)
            {
                var v = kv.Key; var b = kv.Value;
                if (v == null) { b.Root.RemoveFromHierarchy(); (gone ??= new List<CharacterView>()).Add(v); continue; }
                if (b.Root.style.display == DisplayStyle.None) continue;
                // #43: 채팅 · 감정 말풍선 시간이 끝났는데 아직 입력 중이면 다시 「...」 (채팅 전용 모드에서 보낸 뒤 계속 입력)
                if (Time.time >= b.Until && !b.Dots && _typingViews.Contains(v) && !v.IsDead) { ShowTypingDots(v); continue; }
                if (Time.time >= b.Until || v.IsDead || cam == null || _bubbleLayer.panel == null) { b.Root.style.display = DisplayStyle.None; continue; }
                float w = b.Root.resolvedStyle.width, h = b.Root.resolvedStyle.height;
                if (float.IsNaN(w) || float.IsNaN(h) || w <= 0f || h <= 0f) continue;   // 아직 배치 전 (다음 프레임)
                Vector2 anchor;   // 말풍선 꼬리 끝 (레이어 좌표)
                var plate = Hud.TagRect(v);
                if (plate.width > 0f)
                {
                    var tl = _bubbleLayer.WorldToLocal(new Vector2(plate.center.x, plate.yMin));
                    anchor = new Vector2(tl.x, tl.y - BubbleGapPx);
                }
                else
                {
                    var world = v.transform.position + Vector3.up * (v.BodyTop + 0.3f);   // 원작: 머리 뼈 + 0.3 (0x72c3d0)
                    if (Vector3.Dot(cam.transform.forward, world - cam.transform.position) <= 0f) { b.Root.style.visibility = Visibility.Hidden; continue; }
                    anchor = RuntimePanelUtils.CameraTransformWorldToPanel(_bubbleLayer.panel, world, cam);
                }
                var r = _bubbleLayer.layout;
                float x = Mathf.Round(anchor.x - w * 0.5f), y = Mathf.Round(anchor.y - h);
                if (!float.IsNaN(r.width) && r.width > 0f)
                {
                    if (anchor.x < -w || anchor.x > r.width + w || anchor.y < 0f || anchor.y > r.height + h) { b.Root.style.visibility = Visibility.Hidden; continue; }
                    x = Mathf.Clamp(x, 2f, Mathf.Max(2f, r.width - w - 2f));
                    y = Mathf.Max(2f, y);
                }
                b.Root.style.left = x; b.Root.style.top = y;
                b.Root.style.visibility = Visibility.Visible;
            }
            if (gone != null) foreach (var v in gone) _emoteBubbles.Remove(v);
            _typingViews.RemoveWhere(v => v == null);   // 사라진 캐릭터 (맵 이동 · 퇴장 — Despawn)
        }
    }
}
