using System.Collections;
using GhostX.Shared.Net;
using UnityEngine;

namespace GhostX.Client.Town
{
    /// <summary>
    /// 운영 메시지 (W14, 관리자 대시보드 → server_command → 게임 서버):
    /// S2C_ServerNotice = 화면 위 배너 (+ 카운트다운), S2C_EntityRenamed = 이름표·파티창·대상 창·내 정보 갱신.
    /// 관리자 아이템 지급(InventoryDelta reason Admin)은 TownController.Items, 관리자 킥은 NetPump.
    /// </summary>
    public sealed partial class TownController
    {
        static readonly Color NoticeColor = new Color(1f, 0.85f, 0.35f);
        Coroutine _countdown;

        void OnServerNotice(S2C_ServerNotice n)
        {
            // 배포 안내 (2026-12-03 사용자 요청 「맵 이동하는 것처럼」): 머리 ServerOpsNotice.Prefix → 맵 이동 알림 자리(화면 가운데 위)에만, 채팅 · 배너 X.
            // 종료 안내 뒤 서버가 S2C_Kick(ServerShutdown)으로 끊음 → NetPump 가 첫 화면에 사유 표시
            if (GhostX.Shared.Rules.ServerOpsNotice.Is(n.Text))
            {
                var text = GhostX.Shared.Rules.ServerOpsNotice.Strip(n.Text);
                Debug.Log($"[GhostX] 서버 배포 안내: {text}");
                Hud?.Toast(text, MapMoveToastColor, GhostX.Shared.Rules.ServerOpsNotice.ShowSeconds, TownHud.ToastMapFont);
                return;
            }
            Hud?.AddNotice("[운영] " + n.Text);
            if (_countdown != null) { StopCoroutine(_countdown); _countdown = null; }
            if (n.CountdownSeconds > 0) _countdown = StartCoroutine(Countdown(n.Text, n.CountdownSeconds));
            else Hud?.Banner(n.Text, NoticeColor, 4f);
        }

        IEnumerator Countdown(string text, int seconds)
        {
            for (int s = seconds; s > 0; s--)
            {
                Hud?.Banner($"{text}  ({s})", NoticeColor, 1.2f);
                yield return new WaitForSecondsRealtime(1f);
            }
            _countdown = null;
        }

        void OnRenamed(S2C_EntityRenamed r)
        {
            if (string.IsNullOrEmpty(r.Name)) return;

            if (r.EntityId == S.CharId)
            {
                var old = S.Name;
                S.Name = r.Name;
                if (_meView != null)
                {
                    _meView.DisplayName = r.Name;
                    Hud?.SetTagText(_meView, r.Name);
                }
                Hud?.SetSelf(S);
                Hud?.AddNotice($"캐릭터 이름이 바뀌었습니다: {old} → {r.Name}");
            }
            else if (_others.TryGetValue(r.EntityId, out var o))
            {
                o.Name = r.Name;
                if (o.View != null)
                {
                    o.View.DisplayName = r.Name;
                    Hud?.SetTagText(o.View, TagText(o));
                }
                // 대상 창은 Update 에서 o.Name 으로 매 프레임 다시 그림
            }

            // 파티창
            if (S.Party != null && S.Party.Members != null)
            {
                bool changed = false;
                foreach (var m in S.Party.Members)
                    if (m.CharId == r.EntityId && m.Name != r.Name) { m.Name = r.Name; changed = true; }
                if (changed) Hud?.SetParty(S, PartyHp);
            }
        }
    }
}
