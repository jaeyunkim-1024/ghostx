using System.Collections.Generic;
using System.Text;
using System.Xml;
using GhostX.Client.UI.Hud;
using UnityEditor;
using UnityEngine;

namespace GhostX.EditorTools
{
    /// <summary>
    /// UIBIG (2026-11-29) — 팝업 창 글자 넘침 · 겹침 검사 (Play 없이). 메뉴 GhostX/UI/팝업 창 글자 넘침 검사 → Console 한 줄 요약 (+ 문제 목록).
    /// 원작 xml 글자 요소마다 (원작 크기 + FontDelta) × 도현체 글꼴 폭 vs 칸 폭(같은 줄 단추 앞까지) — 게임과 같은 규칙으로 넘치면 그 칸만 줄이고,
    /// 줄인 뒤에도 남는 넘침 · 새로 생긴 글자 겹침 · 단추 침범 · 단추 글자 넘침을 셈. 값 = UibigSettings 에셋. 같은 검사: tools/ui/check_uibig_text_fit.py.
    /// 견본 글 = 원작 xml content (실제 글은 실행 중 자동 축소가 한 번 더 지킴).
    /// </summary>
    public static class UibigTextFitCheck
    {
        const string XmlDir = "Assets/_Project/Art/OriginalUI/Resources/GhostXOriginalUI/hud/xml";
        const float Ink = 0.78f;   // 도현체 한글 획 높이 ≈ 글자 크기 × 0.78

        sealed class Txt { public string Id, T; public float NX0, NX1, NY0, NY1, OX0, OX1, OY0, OY1; }

        [MenuItem("GhostX/UI/팝업 창 글자 넘침 검사")]
        public static void Run()
        {
            var st = UibigSettings.S;
            var font = Resources.Load<Font>(UiKit_MainFont);
            if (font == null) { Debug.LogError($"[GhostX] 팝업 글자 검사: 도현체 글꼴 파일 없음 (Resources/{UiKit_MainFont})"); return; }
            var caps = OriginalPanel.UibigCaptionTexts();
            int total = 0, skipped = 0, multi = 0, multiShrunk = 0, multiOver = 0, rawOver = 0, shrunk = 0, over = 0, overlap = 0, intrude = 0;
            int capTotal = 0, capShrunk = 0, capOver = 0;
            var rows = new StringBuilder();
            float ol = st.OutlinePx, d = st.FontDelta;

            foreach (var guid in AssetDatabase.FindAssets("t:TextAsset", new[] { XmlDir }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!path.EndsWith(".xml")) continue;
                var name = System.IO.Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
                if (OriginalPanel.UibigIsHud(name)) continue;
                var doc = new XmlDocument();
                try { doc.LoadXml(AssetDatabase.LoadAssetAtPath<TextAsset>(path).text); }
                catch (XmlException e) { Debug.LogError($"[GhostX] 팝업 글자 검사: {name}.xml 읽기 실패 — {e.Message}"); continue; }
                var part = doc.SelectSingleNode("//partition");
                if (part == null) continue;
                var buttons = new List<(string id, RectInt r)>();
                var btnRects = new List<RectInt>();
                foreach (XmlNode n in part.ChildNodes)
                    if (n.Name == "button")
                    {
                        var r = Rect(n.SelectSingleNode("target/rect")?.InnerText);
                        if (r.width > 0 && r.height > 0) { buttons.Add((IdOf(n), r)); btnRects.Add(r); }
                    }
                var texts = new List<Txt>();
                foreach (XmlNode n in part.ChildNodes)
                {
                    if (n.Name != "textout") continue;
                    total++;
                    var r = Rect(n.SelectSingleNode("target/rect")?.InnerText);
                    var t = System.Text.RegularExpressions.Regex.Replace(n.SelectSingleNode("target/content")?.InnerText ?? "", @"\[/?[a-zA-Z]+\]", "").Trim();
                    if (r.width <= 2 || t.Length == 0) { skipped++; continue; }
                    float.TryParse(n.SelectSingleNode("source/size")?.InnerText, out var s0);
                    if (s0 <= 0) s0 = 12;
                    float.TryParse(n.SelectSingleNode("target/linegap")?.InnerText, out var gap);
                    int.TryParse(n.SelectSingleNode("target/align")?.InnerText, out var align);
                    float s1 = s0 + d, floor = Mathf.Min(s1, Mathf.Max(st.MinFontPx, s0 * st.MinFontRatio));
                    string id = IdOf(n);
                    if (t.Contains("\n") || (gap > 0 && r.height >= 2 * gap))
                    {
                        multi++;
                        float availM = r.width - 2 * ol, s = s1;
                        if (WrappedH(font, t, s, availM) > r.height + 0.5f) { multiShrunk++; while (s > floor && WrappedH(font, t, s, availM) > r.height + 0.5f) s = Mathf.Max(floor, s - 0.5f); }
                        if (WrappedH(font, t, s, availM) > r.height + 0.5f) { multiOver++; rows.AppendLine($"  여러 줄 넘침  {name}/{id}  칸 {r.width}×{r.height} · 크기 {s:0.0}"); }
                        continue;
                    }
                    var (a, b) = OriginalPanel.UibigLimitFor(r, align, OriginalPanel.UibigSampleWidth(t, s0), btnRects);
                    float avail = (b - a) - 2 * ol, w1 = W(font, t, s1), size = s1;
                    if (w1 > avail + 0.5f)
                    {
                        rawOver++; shrunk++;
                        size = Mathf.Max(floor, Mathf.Floor(s1 * avail / w1 * 2f) / 2f);
                        while (size > floor && W(font, t, size) > avail + 0.5f) size = Mathf.Max(floor, size - 0.5f);
                    }
                    float ws = W(font, t, size);
                    if (ws > avail + 0.5f) { over++; rows.AppendLine($"  넘침  {name}/{id} \"{t}\" 칸 {b - a}px · 글자 {ws:0.0}px (크기 {size:0.0})"); }
                    float cy = (r.y + r.yMax) * 0.5f, w0 = W(font, t, s0);
                    var x = new Txt { Id = id, T = t };
                    (x.NX0, x.NX1) = Extent(align, a, b, ws);
                    (x.OX0, x.OX1) = Extent(align, r.x, r.xMax, w0);
                    x.NY0 = cy - size * Ink / 2 - ol; x.NY1 = cy + size * Ink / 2 + ol;
                    x.OY0 = cy - s0 * Ink / 2; x.OY1 = cy + s0 * Ink / 2;
                    texts.Add(x);
                }
                for (int i = 0; i < texts.Count; i++)
                    for (int j = i + 1; j < texts.Count; j++)
                    {
                        var p = texts[i]; var q = texts[j];
                        if (Hit(p.NX0, p.NX1, p.NY0, p.NY1, q.NX0, q.NX1, q.NY0, q.NY1) && !Hit(p.OX0, p.OX1, p.OY0, p.OY1, q.OX0, q.OX1, q.OY0, q.OY1))
                        { overlap++; rows.AppendLine($"  겹침  {name}/{p.Id} \"{p.T}\" ↔ {q.Id} \"{q.T}\""); }
                    }
                foreach (var (bid, br) in buttons)
                {
                    foreach (var x in texts)
                        if (Hit(x.NX0, x.NX1, x.NY0, x.NY1, br.x, br.xMax, br.y, br.yMax) && !Hit(x.OX0, x.OX1, x.OY0, x.OY1, br.x, br.xMax, br.y, br.yMax))
                        { intrude++; rows.AppendLine($"  단추 침범  {name}/{x.Id} \"{x.T}\" → {bid}"); }
                    if (!caps.TryGetValue(bid, out var ct)) continue;
                    capTotal++;
                    float padX = br.width * st.CaptionPadX, padY = br.height * st.CaptionPadY;
                    float availC = br.width - 2 * padX - 2 * ol;   // 좌우 여백 안 (OriginalPanel.AddButtonCaption 과 같은 규칙)
                    float nominal = Mathf.Clamp(Mathf.Round(br.height * st.CaptionHeightRatio * 2f) / 2f, st.CaptionMinPx, st.CaptionMaxPx);
                    nominal = Mathf.Max(st.CaptionMinPx, Mathf.Min(nominal, Mathf.Floor((br.height - 2f * padY) / 0.78f * 2f) / 2f));
                    float floorC = Mathf.Min(nominal, st.CaptionMinPx), sc = nominal;
                    if (W(font, ct, sc) > availC + 0.5f)
                    {
                        capShrunk++;
                        sc = Mathf.Max(floorC, Mathf.Floor(nominal * availC / W(font, ct, nominal) * 2f) / 2f);
                        while (sc > floorC && W(font, ct, sc) > availC + 0.5f) sc = Mathf.Max(floorC, sc - 0.5f);
                    }
                    if (W(font, ct, sc) > availC + 0.5f) { capOver++; rows.AppendLine($"  단추 글자 넘침  {name}/{bid} \"{ct}\""); }
                }
            }
            int bad = over + multiOver + capOver + overlap + intrude;
            var msg = $"[GhostX] 팝업 창 글자 검사 (글자 +{d:0.#} · 창 ×{st.WindowScale:0.##} · 도현체): 글자 {total}개(빈 칸 {skipped} 제외 · 여러 줄 {multi}) — " +
                      $"키운 크기로 넘침 {rawOver} → 그 칸만 자동 축소 {shrunk} · 여러 줄 축소 {multiShrunk} · 단추 글자 {capTotal}개 중 축소 {capShrunk} → " +
                      $"넘침 {over + multiOver + capOver}개 · 겹침 {overlap}개 · 단추 침범 {intrude}개";
            if (bad == 0) Debug.Log(msg);
            else Debug.LogError(msg + "\n" + rows);
        }

        const string UiKit_MainFont = GhostX.Client.UI.UiKit.MainFont;

        static float W(Font f, string t, float size)
        {
            int px = Mathf.Max(1, Mathf.RoundToInt(size * 4f));   // 4배로 재고 나눔 (소수 크기)
            f.RequestCharactersInTexture(t, px, FontStyle.Normal);
            float w = 0f;
            foreach (var ch in t)
                if (f.GetCharacterInfo(ch, out var ci, px, FontStyle.Normal)) w += ci.advance;
            var st = UibigSettings.S;
            return w / 4f + (st.ValueBold ? t.Length * size * st.ValueBoldSpacing / 100f : 0f);   // 굵게 글자 사이 추가 간격 (TextCore boldStyleSpacing)
        }

        static float WrappedH(Font f, string t, float size, float avail)
        {
            int lines = 0;
            foreach (var para in t.Split('\n'))
            {
                lines++;
                var cur = "";
                foreach (var ch in para)
                {
                    if (cur.Length > 0 && W(f, cur + ch, size) > avail) { lines++; cur = ch.ToString(); }
                    else cur += ch;
                }
            }
            return lines * size * f.lineHeight / Mathf.Max(1, f.fontSize);
        }

        static (float, float) Extent(int align, float a, float b, float w)
        {
            if (align == 1) { float c = (a + b) * 0.5f; return (c - w / 2, c + w / 2); }
            if (align == 2) return (b - w, b);
            return (a, a + w);
        }

        static bool Hit(float ax0, float ax1, float ay0, float ay1, float bx0, float bx1, float by0, float by1) =>
            ax0 < bx1 - 0.5f && bx0 < ax1 - 0.5f && ay0 < by1 - 0.5f && by0 < ay1 - 0.5f;

        static string IdOf(XmlNode n)
        {
            var raw = n.SelectSingleNode("id")?.InnerText ?? "";
            int c = raw.IndexOf(':');
            return (c > 0 ? raw.Substring(0, c) : raw).Trim();
        }

        static RectInt Rect(string s)
        {
            var p = (s ?? "").Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 4) return new RectInt();
            int.TryParse(p[0], out var x1); int.TryParse(p[1], out var y1); int.TryParse(p[2], out var x2); int.TryParse(p[3], out var y2);
            return new RectInt(x1, y1, x2 - x1, y2 - y1);
        }
    }
}
