using System;
using System.Collections.Generic;
using UnityEngine;

namespace GhostX.Client.UI.Hud
{
    /// <summary>
    /// 원작 인게임 HUD 그림·xml·표 (tools/ui/import_hud_assets.py 가 Resources/GhostXOriginalUI/hud 로 반입 — 원작 에셋, gitignore).
    /// 그림은 고해상도용으로 ×2 업스케일되어 있을 수 있음 → manifest.txt 의 원본 크기로 원작 좌표(px)를 맞춰 자름.
    /// 근거: 01.Rebuild/03.원작_동작_분석/09-인게임_HUD.md
    /// </summary>
    public static class HudArt
    {
        const string Dir = "GhostXOriginalUI/hud/";
        static readonly Dictionary<string, Texture2D> s_tex = new Dictionary<string, Texture2D>();
        static readonly Dictionary<string, Vector2Int> s_orig = new Dictionary<string, Vector2Int>();
        static readonly Dictionary<string, UnityEngine.Sprite> s_sprites = new Dictionary<string, UnityEngine.Sprite>();
        static bool s_loaded, s_warned;

        public struct MiniMap { public string Img; public int Col, Row; public string Name; }
        public static readonly Dictionary<int, MiniMap> Minimaps = new Dictionary<int, MiniMap>();

        /// <summary>반입이 되어 있는지 (manifest 존재)</summary>
        public static bool Available { get { Load(); return s_orig.Count > 0; } }

        static void Load()
        {
            if (s_loaded) return;
            s_loaded = true;
            foreach (var line in Lines("manifest"))
            {
                var p = line.Split(' ');
                if (p.Length >= 3 && int.TryParse(p[1], out var w) && int.TryParse(p[2], out var h)) s_orig[p[0]] = new Vector2Int(w, h);
            }
            foreach (var line in Lines("minimap"))
            {
                var p = line.Split('\t');
                if (p.Length >= 5 && int.TryParse(p[0], out var id))
                    Minimaps[id] = new MiniMap { Img = p[1], Col = int.Parse(p[2]), Row = int.Parse(p[3]), Name = p[4] };
            }
            if (s_orig.Count == 0 && !s_warned)
            {
                s_warned = true;
                Debug.LogWarning("[GhostX] 원작 HUD 그림이 반입되지 않음 → python -I tools/ui/import_hud_assets.py (03.Dev/ghostx 에서)");
            }
        }

        static IEnumerable<string> Lines(string name)
        {
            var ta = Resources.Load<TextAsset>(Dir + name);
            if (ta == null) yield break;
            foreach (var raw in ta.text.Split('\n'))
            {
                var l = raw.TrimEnd('\r');
                if (l.Length > 0) yield return l;
            }
        }

        /// <summary>원작 xml 본문 (utf-8 로 바꿔 반입된 것). 없으면 null</summary>
        public static string Xml(string name)
        {
            // Resources.Load 경로에는 확장자를 넣으면 안 됨 ("xml/userbar.xml" → 못 찾음 → 원작 HUD 가 조용히 빠졌던 원인, 2026-11-26)
            var key = name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name;
            var ta = Resources.Load<TextAsset>(Dir + "xml/" + key);
            if (ta == null) Debug.LogError($"[GhostX] 원작 HUD xml 없음: Resources/{Dir}xml/{key} → python -I tools/ui/import_hud_assets.py");
            return ta != null ? ta.text : null;
        }

        /// <summary>원작 xml 의 텍스처 이름 ("Ghost-x_main.png") → 반입 이름 ("ghost-x_main")</summary>
        public static string Key(string xmlTexture)
        {
            if (string.IsNullOrEmpty(xmlTexture)) return null;
            var n = xmlTexture.Trim().ToLowerInvariant();
            var dot = n.LastIndexOf('.');
            return dot > 0 ? n.Substring(0, dot) : n;
        }

        public static Texture2D Tex(string key)
        {
            Load();
            if (string.IsNullOrEmpty(key)) return null;
            if (s_tex.TryGetValue(key, out var t)) return t;
            t = Resources.Load<Texture2D>(Dir + key);
            s_tex[key] = t;
            // 조용히 빈칸으로 넘어가지 않게 (2026-11-26 원칙: 원작 자료 대체는 반드시 Error)
            if (t == null) Debug.LogError($"[GhostX] 원작 HUD 그림 없음: Resources/{Dir}{key} → tools/ui/import_hud_assets.py 의 TEXTURES 에 넣고 다시 실행");
            return t;
        }

        /// <summary>원작 좌표(x1,y1,x2,y2 — 위 기준, 원본 px) 를 잘라 Sprite. 업스케일 배율 자동 반영</summary>
        public static UnityEngine.Sprite Crop(string key, int x1, int y1, int x2, int y2)
        {
            var t = Tex(key);
            if (t == null || x2 <= x1 || y2 <= y1) return null;
            var cacheKey = $"{key}|{x1}|{y1}|{x2}|{y2}";
            if (s_sprites.TryGetValue(cacheKey, out var cached) && cached != null) return cached;
            float sx = 1f, sy = 1f;
            if (s_orig.TryGetValue(key, out var o) && o.x > 0 && o.y > 0) { sx = t.width / (float)o.x; sy = t.height / (float)o.y; }
            float px = x1 * sx, py = y1 * sy, w = (x2 - x1) * sx, h = (y2 - y1) * sy;
            // 원작 좌표가 텍스처 밖으로 조금 넘는 경우(원작 xml 에 있음)는 잘라 맞춤
            w = Mathf.Min(w, t.width - px); h = Mathf.Min(h, t.height - py);
            if (w <= 0 || h <= 0) return null;
            var sp = UnityEngine.Sprite.Create(t, new Rect(px, t.height - py - h, w, h), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect);
            s_sprites[cacheKey] = sp;
            return sp;
        }

        static readonly HashSet<int> s_noPortrait = new HashSet<int>();

        /// <summary>
        /// 요괴병기 초상 (128px 칸). 시트·칸은 에셋 매핑 표(ArmAssets, data/arm_assets.csv)가 정한다:
        /// 한국판 출신 = 한국판 pet_list1~2, 중국판 출신 = 중국판 pet_list1~5 (cn_pet_list1~5).
        /// 원작 list_arm.xml png="열 행" 의 행은 1024px 시트마다 10칸 단위 (시트 = 행/10+1, 시트 안 행 = 행%10, 8·9 는 비어 있음).
        /// 2026-11-26 이전엔 8줄 단위로 나눠 행 10 이상(해태 등)이 두 줄 아래 다른 요괴병기 초상으로 나왔음.
        /// </summary>
        public static UnityEngine.Sprite ArmPortrait(int weaponId)
        {
            Load();
            var e = GhostX.Client.View.ArmAssets.Get(weaponId);
            if (e == null) return null;   // ArmAssets 가 오류를 남김
            if (string.IsNullOrEmpty(e.PortraitSheet))
            {
                if (s_noPortrait.Add(weaponId))
                    Debug.LogError($"[GhostX] 요괴병기 {weaponId} {e.Name} 은 원작 list_arm 에 초상이 없음 (중국판 미등재) → 초상 칸을 비움");
                return null;
            }
            int c = e.PortraitCol, r = e.PortraitRow;
            return Crop(e.PortraitSheet, c * 128, r * 128, c * 128 + 128, r * 128 + 128);
        }

        static readonly HashSet<int> s_noSkillIcon = new HashSet<int>();

        /// <summary>
        /// 스킬 아이콘 (56×50 칸). 시트·칸은 에셋 매핑 표(SkillAssets, data/skill_assets.csv)가 정한다:
        /// 한국판 출신 = 한국판 skill_icon(_dark), 중국판 출신 = 중국판 cn_skill_icon(_dark)·cn_skill_icon1(_dark1) (시트당 20줄).
        /// 2026-11-26 이전엔 master png 를 한국판 skill_icon 에서만 잘라 중국판 출신 스킬이 다른 그림을 가리킬 수 있었음.
        /// </summary>
        public static UnityEngine.Sprite SkillIcon(int skillId, bool dark)
        {
            Load();
            var e = GhostX.Client.View.SkillAssets.Get(skillId);
            if (e == null) return null;   // SkillAssets 가 오류를 남김
            if (string.IsNullOrEmpty(e.Sheet))
            {
                if (s_noSkillIcon.Add(skillId))
                    Debug.LogError($"[GhostX] 스킬 {skillId} {e.Name} 은 원작 아이콘이 없음 ({e.Origin}) → 아이콘 칸을 비움");
                return null;
            }
            return Crop(dark ? e.DarkSheet : e.Sheet, e.Col * 56, e.Row * 50, e.Col * 56 + 56, e.Row * 50 + 50);
        }

        /// <summary>미니맵 그림 (minimap_picN 250×120 칸). 원작 list_minimap.xml</summary>
        public static UnityEngine.Sprite MinimapPic(int mapId, out string name)
        {
            Load();
            name = null;
            if (!Minimaps.TryGetValue(mapId, out var m)) return null;
            name = m.Name;
            return Crop(m.Img, m.Col * 250, m.Row * 120, m.Col * 250 + 250, m.Row * 120 + 120);
        }

        /// <summary>"ffRRGGBB" (원작 ARGB) → Color</summary>
        public static Color Argb(string hex, Color fallback)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length != 8) return fallback;
            try
            {
                uint v = Convert.ToUInt32(hex, 16);
                return new Color(((v >> 16) & 0xff) / 255f, ((v >> 8) & 0xff) / 255f, (v & 0xff) / 255f, ((v >> 24) & 0xff) / 255f);
            }
            catch (FormatException) { return fallback; }
        }
    }
}
