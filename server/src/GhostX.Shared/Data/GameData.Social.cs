using System.Collections.Generic;

namespace GhostX.Shared.Data
{
    /// <summary>
    /// 금지어 (data/rejection_words.csv ← 원작 interface/list_rejection.xml, tools/data/gen_rejection_words.py).
    /// type 0 = 들어가면 안 되는 말, type 1 = NPC·요괴병기 이름 예약어. 원작에 "차단 목록" 기능은 없음 — 이 표는 금지어.
    /// 쓰는 곳: 크루 이름 (원작 s_00144). 근거 01.Rebuild/03.원작_동작_분석/26-거래_친구_마켓_크루.md §0
    /// </summary>
    public sealed partial class GameData
    {
        /// <summary>금지어 (type 0·1 모두 — 이름 검사에 같이 씀)</summary>
        public List<string> ForbiddenWords { get; } = new List<string>();

        static void LoadSocial(GameData d, Dictionary<string, string> texts)
        {
            foreach (var r in Table(texts, "rejection_words.csv").Rows)
            {
                var w = r.Str("word").Trim();
                if (w.Length > 0) d.ForbiddenWords.Add(w);
            }
        }
    }
}
