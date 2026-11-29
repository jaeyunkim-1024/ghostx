using System.Collections.Generic;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 단추를 눌린 그림(4상태 중 3번째 칸)으로 붙잡아 두기 — 원작 탭 단추처럼 지금 고른 단추가 눌린 채 남는 곳
    /// (QA-27 채팅 보기 탭: 중국판 exe 0x735718~0x73577e 이 지금 탭이 아닌 단추만 +0x9c = 0 으로 풀어 줌)
    /// </summary>
    public sealed partial class OriginalPanel
    {
        readonly HashSet<string> _held = new HashSet<string>();

        /// <summary>단추를 눌린 그림으로 둠 / 풂 (누름 처리는 그대로)</summary>
        public void SetHeld(string id, bool on)
        {
            if (on) _held.Add(id); else _held.Remove(id);
            if (_refresh.TryGetValue(id, out var r)) r();
        }
    }
}
