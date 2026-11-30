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
    ///   그래픽 개선: 반입 때 ×2 업스케일(import_hud_assets.py), 9칸 늘리기(UI Toolkit slice)로 선명하게, 글꼴 도현체 · 흰 글자 (판이 검정이라 — 원작 글자색 인자 0xff000000 의 뜻은 미확인).
    /// - 자리: 원작은 머리 뼈(Bip01 Head) + 0.3 위. 리메이크는 그 자리에 이름표가 있어(요괴병기 말풍선을 옆으로 뺀 이유 — 사용자 2026-11-28) 이름표 바로 위에 둠.
    ///   이름표가 꺼져 있으면(설정) 머리 위.
    /// </summary>
    public sealed partial class TownController
    {
        /// <summary>원작 말풍선 보이는 시간 (0x7f294a mov [edi+0x1820], 3.0f)</summary>
        const float EmoteBubbleSeconds = 3f;
        /// <summary>몸통 모서리 그림 칸 (원작 px) · 화면에서 그릴 모서리 크기 (UI px)</summary>
        const int BubbleCell = 16;
        const float BubbleCornerPx = 10f;
        const float BubbleGapPx = 2f;

        sealed class EmoteBubbleUi
        {
            public VisualElement Root, Box, Tail;
            public Label Text;
            public float Until;
        }

        readonly Dictionary<CharacterView, EmoteBubbleUi> _emoteBubbles = new Dictionary<CharacterView, EmoteBubbleUi>();
        VisualElement _bubbleLayer;
        bool _bubbleArtWarned;

        /// <summary>그 캐릭터 머리 위 말풍선에 글 (같은 캐릭터에 또 오면 바꿔 쓰고 시간을 다시 — 원작 0x72c982 같은 주인 찾기 → 0x7f28d0)</summary>
        void ShowEmoteBubble(CharacterView v, string text)
        {
            if (v == null || Hud == null || string.IsNullOrEmpty(text)) return;
            if (!_emoteBubbles.TryGetValue(v, out var b))
            {
                b = BuildEmoteBubble();
                if (b == null) return;
                _emoteBubbles[v] = b;
            }
            b.Text.text = text;
            b.Until = Time.time + EmoteBubbleSeconds;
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
            ShowEmoteBubble(view, text);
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
            var body = HudArt.Crop("bubble", 0, 0, BubbleCell * 3, BubbleCell * 3);
            var tail = HudArt.Crop("bubble", 18, 48, 36, 60);
            if (body == null || tail == null)
            {
                if (!_bubbleArtWarned) { _bubbleArtWarned = true; Debug.LogError("[GhostX] 감정 말풍선 원작 그림(bubble.png)이 없음 → python -I tools/ui/import_hud_assets.py — 말풍선 없이 채팅 줄만"); }
                return null;
            }
            var b = new EmoteBubbleUi();
            b.Root = new VisualElement { pickingMode = PickingMode.Ignore };
            b.Root.style.position = Position.Absolute;
            b.Root.style.alignItems = Align.Center;
            b.Root.style.display = DisplayStyle.None;

            b.Box = new VisualElement { pickingMode = PickingMode.Ignore };
            b.Box.style.backgroundImage = new StyleBackground(body);
            // 9칸 늘리기: 모서리 = 원작 16px 칸 (업스케일 배율만큼 그림 px), 화면에서는 BubbleCornerPx
            float sx = body.rect.width / (BubbleCell * 3f);
            int slice = Mathf.RoundToInt(BubbleCell * sx);
            b.Box.style.unitySliceLeft = slice; b.Box.style.unitySliceRight = slice;
            b.Box.style.unitySliceTop = slice; b.Box.style.unitySliceBottom = slice;
            b.Box.style.unitySliceScale = BubbleCornerPx / Mathf.Max(1f, slice);
            b.Box.style.paddingLeft = 9; b.Box.style.paddingRight = 9;
            b.Box.style.paddingTop = 4; b.Box.style.paddingBottom = 5;
            b.Box.style.minWidth = BubbleCornerPx * 2.5f; b.Box.style.minHeight = BubbleCornerPx * 2.2f;
            b.Box.style.justifyContent = Justify.Center;

            b.Text = new Label { pickingMode = PickingMode.Ignore, enableRichText = false };
            var fa = UiKit.KoreanFontAsset();
            if (fa != null) b.Text.style.unityFontDefinition = FontDefinition.FromSDFFont(fa);
            b.Text.style.fontSize = 16;
            b.Text.style.color = Color.white;
            b.Text.style.unityTextAlign = TextAnchor.MiddleCenter;
            b.Text.style.whiteSpace = WhiteSpace.Normal;
            b.Text.style.maxWidth = 200;
            b.Text.style.marginLeft = 0; b.Text.style.marginRight = 0; b.Text.style.marginTop = 0; b.Text.style.marginBottom = 0;
            b.Text.style.paddingLeft = 0; b.Text.style.paddingRight = 0; b.Text.style.paddingTop = 0; b.Text.style.paddingBottom = 0;
            b.Box.Add(b.Text);
            b.Root.Add(b.Box);

            // 꼬리 (원작 18×12 칸 — 몸통 아래 테두리와 1px 겹쳐 이어 보이게)
            b.Tail = new VisualElement { pickingMode = PickingMode.Ignore };
            b.Tail.style.backgroundImage = new StyleBackground(tail);
            b.Tail.style.width = 18 * BubbleCornerPx / BubbleCell; b.Tail.style.height = 12 * BubbleCornerPx / BubbleCell;
            b.Tail.style.marginTop = -1;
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
        }
    }
}
